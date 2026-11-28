#pragma once
#include <windows.h>
#include <cstdint>
#include <span>

namespace cameradock {
inline constexpr GUID CropPropertySet{0x92938cf4,0x30e6,0x4cf3,{0xaa,0xae,0x72,0x60,0xd7,0x50,0x5b,0xe4}};
inline constexpr GUID TransformClsid{0x26677dd4,0xc577,0x4f7a,{0x85,0x1e,0x87,0xd1,0x9a,0xd9,0xd1,0x78}};
struct CropSettings {
    uint32_t version = 1, size = 24;
    float zoom = 1, x = .5f, y = .5f;
    uint32_t reserved = 0;
};
static_assert(sizeof(CropSettings) == 24);
enum class PixelFormat { Bgra, Nv12, Yuy2 };
struct CropRectangle { uint32_t left, top, width, height; };
bool Valid(const CropSettings& settings) noexcept;
CropRectangle Rectangle(uint32_t width, uint32_t height, const CropSettings& settings);
HRESULT CropFrame(PixelFormat format, uint32_t width, uint32_t height, int32_t stride,
    std::span<const uint8_t> input, std::span<uint8_t> output, const CropSettings& settings) noexcept;
}
