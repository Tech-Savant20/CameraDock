#include "Crop.h"
#include <algorithm>
#include <cmath>
#include <cstring>
#include <limits>

namespace cameradock {
bool Valid(const CropSettings& s) noexcept {
    return s.version == 1 && s.size == sizeof(s) && s.reserved == 0 &&
        std::isfinite(s.zoom) && s.zoom >= 1 && s.zoom <= 4 &&
        std::isfinite(s.x) && s.x >= 0 && s.x <= 1 &&
        std::isfinite(s.y) && s.y >= 0 && s.y <= 1;
}
CropRectangle Rectangle(uint32_t w, uint32_t h, const CropSettings& s) {
    // Even alignment keeps both 4:2:0 and 4:2:2 chroma samples on their original grid.
    auto cw = std::max(2u, static_cast<uint32_t>(w / s.zoom) & ~1u);
    auto ch = std::max(2u, static_cast<uint32_t>(h / s.zoom) & ~1u);
    return {static_cast<uint32_t>((w-cw)*s.x) & ~1u,
        static_cast<uint32_t>((h-ch)*s.y) & ~1u, cw, ch};
}
static void Scale(const uint8_t* src, uint8_t* dst, uint32_t width, uint32_t height,
    uint32_t stride, uint32_t unit, CropRectangle r) {
    // Nearest-neighbour is deliberate in this feasibility prototype: deterministic,
    // bounded CPU use, with no codec dependencies or changes to frame dimensions.
    for (uint32_t y=0; y<height; ++y) {
        auto sy = r.top + static_cast<uint32_t>(static_cast<uint64_t>(y)*r.height/height);
        for (uint32_t x=0; x<width; ++x) {
            auto sx = r.left + static_cast<uint32_t>(static_cast<uint64_t>(x)*r.width/width);
            std::memcpy(dst+static_cast<size_t>(y)*stride+x*unit, src+static_cast<size_t>(sy)*stride+sx*unit, unit);
        }
    }
}
HRESULT CropFrame(PixelFormat format, uint32_t w, uint32_t h, int32_t stride,
    std::span<const uint8_t> input, std::span<uint8_t> output, const CropSettings& s) noexcept {
    if (!Valid(s) || w<2 || h<2 || (w&1) || (h&1) || w>16384 || h>16384 || stride<=0) return E_INVALIDARG;
    uint32_t unit = format==PixelFormat::Bgra ? 4 : format==PixelFormat::Yuy2 ? 2 : 1;
    if (static_cast<uint64_t>(stride)<static_cast<uint64_t>(w)*unit) return E_INVALIDARG;
    uint64_t needed = static_cast<uint64_t>(stride)*h;
    if (format==PixelFormat::Nv12) needed += static_cast<uint64_t>(stride)*(h/2);
    if (needed>input.size() || needed>output.size() || input.data()==output.data()) return E_INVALIDARG;
    // Initialize row padding and preserve all bytes for the identity transform.
    std::memcpy(output.data(), input.data(), static_cast<size_t>(needed));
    if (s.zoom==1) return S_OK;
    auto r = Rectangle(w,h,s);
    if (format==PixelFormat::Bgra) Scale(input.data(),output.data(),w,h,stride,4,r);
    else if (format==PixelFormat::Nv12) {
        Scale(input.data(),output.data(),w,h,stride,1,r);
        auto offset = static_cast<size_t>(stride)*h;
        Scale(input.data()+offset,output.data()+offset,w/2,h/2,stride,2,
            {r.left/2,r.top/2,r.width/2,r.height/2});
    } else {
        // Each YUY2 macropixel is Y0 U Y1 V. Scale luminance independently while
        // keeping a U/V pair for each pair of destination pixels.
        for (uint32_t y=0;y<h;++y) {
            uint32_t sy=r.top+static_cast<uint32_t>(static_cast<uint64_t>(y)*r.height/h);
            auto src=input.data()+static_cast<size_t>(sy)*stride;
            auto dst=output.data()+static_cast<size_t>(y)*stride;
            for (uint32_t x=0;x<w;x+=2) {
                uint32_t sx0=r.left+static_cast<uint32_t>(static_cast<uint64_t>(x)*r.width/w);
                uint32_t sx1=r.left+static_cast<uint32_t>(static_cast<uint64_t>(x+1)*r.width/w);
                dst[2*x]=src[2*sx0]; dst[2*x+2]=src[2*sx1];
                dst[2*x+1]=src[2*(sx0&~1u)+1]; dst[2*x+3]=src[2*(sx0&~1u)+3];
            }
        }
    }
    return S_OK;
}
}
