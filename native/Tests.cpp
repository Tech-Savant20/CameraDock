#include "Transform.h"
#include <future>
#include <iostream>
#include <stdexcept>
#include <limits>
#include <chrono>
#include <cstring>
using namespace cameradock;
static void Require(bool value,const char* message) { if(!value) throw std::runtime_error(message); }
static void Check(HRESULT hr) { if(FAILED(hr)) { std::cerr<<"HRESULT 0x"<<std::hex<<static_cast<unsigned long>(hr)<<std::dec<<"\n"; throw std::runtime_error("COM operation failed"); } }
static ComPtr<IMFMediaType> Type(GUID subtype=MFVideoFormat_RGB32) {
    ComPtr<IMFMediaType> type; Check(MFCreateMediaType(&type));
    Check(type->SetGUID(MF_MT_MAJOR_TYPE,MFMediaType_Video)); Check(type->SetGUID(MF_MT_SUBTYPE,subtype));
    Check(MFSetAttributeSize(type.Get(),MF_MT_FRAME_SIZE,8,8));
    Check(MFSetAttributeRatio(type.Get(),MF_MT_FRAME_RATE,30,1)); return type;
}
// A fake upstream camera. The real DLL is activated through its COM factory,
// with no COM registration, INF install, camera binding, or privileged changes.
class Source final : public RuntimeClass<RuntimeClassFlags<ClassicCom>,IMFTransform,IKsControl> {
public:
    ComPtr<IMFMediaType> type=Type();
    int forwarded=0;
    STDMETHODIMP GetStreamCount(DWORD* a,DWORD* b) override { *a=0; *b=1; return S_OK; }
    STDMETHODIMP GetStreamIDs(DWORD,DWORD*,DWORD n,DWORD* ids) override { if(n<1) return E_INVALIDARG; ids[0]=7; return S_OK; }
    STDMETHODIMP GetOutputAvailableType(DWORD id,DWORD i,IMFMediaType** t) override { if(id!=7) return MF_E_INVALIDSTREAMNUMBER; return i==0 ? type.CopyTo(t) : MF_E_NO_MORE_TYPES; }
    STDMETHODIMP GetOutputStreamAttributes(DWORD id,IMFAttributes** a) override { if(id!=7) return MF_E_INVALIDSTREAMNUMBER; return MFCreateAttributes(a,1); }
    STDMETHODIMP KsProperty(PKSPROPERTY,ULONG,LPVOID,ULONG,ULONG* r) override { ++forwarded; if(r) *r=0; return S_FALSE; }
    STDMETHODIMP KsMethod(PKSMETHOD,ULONG,LPVOID,ULONG,ULONG*) override { return E_NOTIMPL; }
    STDMETHODIMP KsEvent(PKSEVENT,ULONG,LPVOID,ULONG,ULONG*) override { return E_NOTIMPL; }
    STDMETHODIMP GetStreamLimits(DWORD*,DWORD*,DWORD*,DWORD*) override { return E_NOTIMPL; }
    STDMETHODIMP GetInputStreamInfo(DWORD,MFT_INPUT_STREAM_INFO*) override { return E_NOTIMPL; }
    STDMETHODIMP GetOutputStreamInfo(DWORD,MFT_OUTPUT_STREAM_INFO*) override { return E_NOTIMPL; }
    STDMETHODIMP GetAttributes(IMFAttributes**) override { return E_NOTIMPL; }
    STDMETHODIMP GetInputStreamAttributes(DWORD,IMFAttributes**) override { return E_NOTIMPL; }
    STDMETHODIMP DeleteInputStream(DWORD) override { return E_NOTIMPL; }
    STDMETHODIMP AddInputStreams(DWORD,DWORD*) override { return E_NOTIMPL; }
    STDMETHODIMP GetInputAvailableType(DWORD,DWORD,IMFMediaType**) override { return E_NOTIMPL; }
    STDMETHODIMP SetInputType(DWORD,IMFMediaType*,DWORD) override { return E_NOTIMPL; }
    STDMETHODIMP SetOutputType(DWORD,IMFMediaType*,DWORD) override { return E_NOTIMPL; }
    STDMETHODIMP GetInputCurrentType(DWORD,IMFMediaType**) override { return E_NOTIMPL; }
    STDMETHODIMP GetOutputCurrentType(DWORD,IMFMediaType**) override { return E_NOTIMPL; }
    STDMETHODIMP GetInputStatus(DWORD,DWORD*) override { return E_NOTIMPL; }
    STDMETHODIMP GetOutputStatus(DWORD*) override { return E_NOTIMPL; }
    STDMETHODIMP SetOutputBounds(LONGLONG,LONGLONG) override { return E_NOTIMPL; }
    STDMETHODIMP ProcessEvent(DWORD,IMFMediaEvent*) override { return E_NOTIMPL; }
    STDMETHODIMP ProcessMessage(MFT_MESSAGE_TYPE,ULONG_PTR) override { return E_NOTIMPL; }
    STDMETHODIMP ProcessInput(DWORD,IMFSample*,DWORD) override { return E_NOTIMPL; }
    STDMETHODIMP ProcessOutput(DWORD,DWORD,MFT_OUTPUT_DATA_BUFFER*,DWORD*) override { return E_NOTIMPL; }
};
// Modern chained camera DMFTs (including the target Lenovo component) can expose
// IMFDeviceTransform without the optional classic IMFTransform interface.
class DeviceOnlySource final : public RuntimeClass<RuntimeClassFlags<ClassicCom>,IMFDeviceTransform,IKsControl> {
public:
    ComPtr<Source> source=Microsoft::WRL::Make<Source>();
    STDMETHODIMP GetStreamCount(DWORD* a,DWORD* b) override { return source->GetStreamCount(a,b); }
    STDMETHODIMP GetStreamIDs(DWORD a,DWORD* b,DWORD c,DWORD* d) override { return source->GetStreamIDs(a,b,c,d); }
    STDMETHODIMP GetOutputAvailableType(DWORD a,DWORD b,IMFMediaType** c) override { return source->GetOutputAvailableType(a,b,c); }
    STDMETHODIMP GetOutputStreamAttributes(DWORD a,IMFAttributes** b) override { return source->GetOutputStreamAttributes(a,b); }
    STDMETHODIMP KsProperty(PKSPROPERTY a,ULONG b,LPVOID c,ULONG d,ULONG* e) override { return source->KsProperty(a,b,c,d,e); }
    STDMETHODIMP KsMethod(PKSMETHOD a,ULONG b,LPVOID c,ULONG d,ULONG* e) override { return source->KsMethod(a,b,c,d,e); }
    STDMETHODIMP KsEvent(PKSEVENT a,ULONG b,LPVOID c,ULONG d,ULONG* e) override { return source->KsEvent(a,b,c,d,e); }
    STDMETHODIMP InitializeTransform(IMFAttributes*) override { return E_NOTIMPL; }
    STDMETHODIMP GetInputAvailableType(DWORD,DWORD,IMFMediaType**) override { return E_NOTIMPL; }
    STDMETHODIMP GetInputCurrentType(DWORD,IMFMediaType**) override { return E_NOTIMPL; }
    STDMETHODIMP GetInputStreamAttributes(DWORD,IMFAttributes**) override { return E_NOTIMPL; }
    STDMETHODIMP GetOutputCurrentType(DWORD,IMFMediaType**) override { return E_NOTIMPL; }
    STDMETHODIMP ProcessEvent(DWORD,IMFMediaEvent*) override { return E_NOTIMPL; }
    STDMETHODIMP ProcessInput(DWORD,IMFSample*,DWORD) override { return E_NOTIMPL; }
    STDMETHODIMP ProcessMessage(MFT_MESSAGE_TYPE,ULONG_PTR) override { return E_NOTIMPL; }
    STDMETHODIMP ProcessOutput(DWORD,DWORD,MFT_OUTPUT_DATA_BUFFER*,DWORD*) override { return E_NOTIMPL; }
    STDMETHODIMP SetInputStreamState(DWORD,IMFMediaType*,DeviceStreamState,DWORD) override { return E_NOTIMPL; }
    STDMETHODIMP GetInputStreamState(DWORD,DeviceStreamState*) override { return E_NOTIMPL; }
    STDMETHODIMP SetOutputStreamState(DWORD,IMFMediaType*,DeviceStreamState,DWORD) override { return E_NOTIMPL; }
    STDMETHODIMP GetOutputStreamState(DWORD,DeviceStreamState*) override { return E_NOTIMPL; }
    STDMETHODIMP GetInputStreamPreferredState(DWORD,DeviceStreamState*,IMFMediaType**) override { return E_NOTIMPL; }
    STDMETHODIMP FlushInputStream(DWORD,DWORD) override { return E_NOTIMPL; }
    STDMETHODIMP FlushOutputStream(DWORD,DWORD) override { return E_NOTIMPL; }
};
static void Drain(IMFMediaEventGenerator* events) {
    ComPtr<IMFMediaEvent> e;
    while(events->GetEvent(MF_EVENT_FLAG_NO_WAIT,e.ReleaseAndGetAddressOf())==S_OK) {}
}
int main() {
    try {
        Check(CoInitializeEx(nullptr,COINIT_MULTITHREADED)); Check(MFStartup(MF_VERSION));
        CropSettings crop;
        std::vector<uint8_t> input(8*8*4),output(input.size());
        for(uint32_t y=0;y<8;++y) for(uint32_t x=0;x<8;++x) {
            auto i=(y*8+x)*4; input[i]=static_cast<uint8_t>(x); input[i+1]=static_cast<uint8_t>(y); input[i+3]=255;
        }
        Check(CropFrame(PixelFormat::Bgra,8,8,32,input,output,crop)); Require(input==output,"1x altered pixels");
        crop.zoom=2; Check(CropFrame(PixelFormat::Bgra,8,8,32,input,output,crop));
        Require(output[0]==2 && output[1]==2 && output[(8*8-1)*4]==5,"2x center crop incorrect");
        crop.x=1; crop.y=0; Check(CropFrame(PixelFormat::Bgra,8,8,32,input,output,crop));
        Require(output[0]==4&&output[1]==0,"edge pan incorrect");
        crop.zoom=std::numeric_limits<float>::quiet_NaN(); Require(!Valid(crop),"NaN accepted");
        crop.zoom=5; Require(!Valid(crop),"excessive zoom accepted"); crop.zoom=2;
        Require(FAILED(CropFrame(PixelFormat::Bgra,8,8,32,input,{output.data(),4},crop)),"short buffer accepted");
        Require(FAILED(CropFrame(PixelFormat::Bgra,8,8,-32,input,output,crop)),"negative stride accepted");
        Require(FAILED(CropFrame(PixelFormat::Bgra,8,8,32,input,input,crop)),"in-place buffer accepted");
        crop={};crop.zoom=4;crop.x=1;crop.y=1;
        Check(CropFrame(PixelFormat::Bgra,8,8,32,input,output,crop));
        Require(output[0]==6&&output[1]==6&&output[(8*8-1)*4]==7,"4x bottom-right crop incorrect");
        crop={}; Check(CropFrame(PixelFormat::Bgra,8,8,32,input,output,crop)); Require(output==input,"reset did not restore the original frame");
        std::cout<<"PASS BGRA identity, center crop, edge pan, and invalid input\n";
        std::vector<uint8_t> nv12(96),cropped(96);
        for(size_t i=0;i<64;++i) nv12[i]=static_cast<uint8_t>(i);
        for(size_t i=64;i<96;i+=2) {nv12[i]=static_cast<uint8_t>(i);nv12[i+1]=201;}
        crop={};crop.zoom=2;Check(CropFrame(PixelFormat::Nv12,8,8,8,nv12,cropped,crop));
        Require(cropped[0]==18&&cropped[64]==74&&cropped[65]==201,"NV12 chroma layout incorrect");
        std::vector<uint8_t> yuy2(128),yout(128);
        for(size_t i=0;i<128;i+=4) {yuy2[i]=static_cast<uint8_t>(i);yuy2[i+1]=110;yuy2[i+2]=static_cast<uint8_t>(i+2);yuy2[i+3]=220;}
        Check(CropFrame(PixelFormat::Yuy2,8,8,16,yuy2,yout,crop));
        Require(yout[0]==36&&yout[1]==110&&yout[2]==36&&yout[3]==220,"YUY2 chroma layout incorrect");
        std::cout<<"PASS NV12 and YUY2 preserve chroma pairing\n";

        HMODULE dll=LoadLibraryW(L"CameraDock.Transform.dll"); Require(dll!=nullptr,"DLL load failed");
        auto get=reinterpret_cast<HRESULT(__stdcall*)(REFCLSID,REFIID,void**)>(GetProcAddress(dll,"DllGetClassObject"));
        auto canUnload=reinterpret_cast<HRESULT(__stdcall*)()>(GetProcAddress(dll,"DllCanUnloadNow"));
        Require(get&&canUnload,"COM exports missing");
        {
            ComPtr<IClassFactory> factory;Check(get(TransformClsid,IID_PPV_ARGS(&factory)));
            ComPtr<IMFDeviceTransform> transform;Check(factory->CreateInstance(nullptr,IID_PPV_ARGS(&transform)));
            auto source=Microsoft::WRL::Make<DeviceOnlySource>();
            ComPtr<IMFTransform> unavailable;
            Require(source.As(&unavailable)==E_NOINTERFACE,"Regression fixture unexpectedly exposes IMFTransform");
            ComPtr<IMFAttributes> init;Check(MFCreateAttributes(&init,1));
            Check(init->SetUnknown(MF_DEVICEMFT_CONNECTED_FILTER_KSCONTROL,static_cast<IMFDeviceTransform*>(source.Get())));
            std::cout<<"Testing IMFDeviceTransform-only upstream (Lenovo chain contract)\n";
            Check(transform->InitializeTransform(init.Get()));
            DWORD inputs=0,outputs=0;Check(transform->GetStreamCount(&inputs,&outputs));
            Require(inputs==1&&outputs==1,"Device-only upstream streams were not preserved");
            std::cout<<"PASS chained IMFDeviceTransform-only upstream initializes\n";
        }
        {
            ComPtr<IClassFactory> factory; Check(get(TransformClsid,IID_PPV_ARGS(&factory)));
            ComPtr<IMFDeviceTransform> transform; Check(factory->CreateInstance(nullptr,IID_PPV_ARGS(&transform)));
            ComPtr<IMFMediaEventGenerator> events;Check(transform.As(&events));
            ComPtr<IMFShutdown> shutdown;Check(transform.As(&shutdown));
            ComPtr<IKsControl> control;Check(transform.As(&control));
            ComPtr<IMFTransform> mft;Check(transform.As(&mft));
            ComPtr<IMFSampleAllocatorControl> allocator;Check(transform.As(&allocator));
            ComPtr<IMFRealTimeClientEx> realtime;Check(transform.As(&realtime));
            auto source=Microsoft::WRL::Make<Source>();
            ComPtr<IMFAttributes> init;Check(MFCreateAttributes(&init,1));
            Check(init->SetUnknown(MF_DEVICEMFT_CONNECTED_FILTER_KSCONTROL,static_cast<IMFTransform*>(source.Get())));
            Check(transform->InitializeTransform(init.Get()));
            DWORD n=0,m=0;Check(transform->GetStreamCount(&n,&m));Require(n==1&&m==1,"stream counts changed");
            DWORD in=0,out=0;Check(transform->GetStreamIDs(1,&in,1,&out));Require(in==7&&out==7,"stream IDs changed");
            auto transition=std::async(std::launch::async,[&] {return transform->SetOutputStreamState(7,source->type.Get(),DeviceStreamState_Run,0);});
            ComPtr<IMFMediaEvent> event; Check(events->GetEvent(0,&event));
            MediaEventType eventType;Check(event->GetType(&eventType));Require(eventType==METransformInputStreamStateChanged,"missing DTM state event");
            DeviceStreamState state;ComPtr<IMFMediaType> preferred;
            Check(transform->GetInputStreamPreferredState(7,&state,&preferred));
            Check(transform->SetInputStreamState(7,preferred.Get(),state,0));Check(transition.get());Drain(events.Get());
            std::cout<<"PASS COM activation, required interfaces, stream identity, and DTM state handshake\n";
            ComPtr<IMFSample> sample;ComPtr<IMFMediaBuffer> buffer;Check(MFCreateSample(&sample));Check(MFCreateMemoryBuffer(256,&buffer));
            BYTE* data=nullptr;Check(buffer->Lock(&data,nullptr,nullptr));std::memcpy(data,input.data(),256);Check(buffer->Unlock());Check(buffer->SetCurrentLength(256));
            Check(sample->AddBuffer(buffer.Get()));Check(sample->SetSampleTime(123));Check(sample->SetSampleDuration(333333));Check(sample->SetSampleFlags(1));
            Check(transform->ProcessInput(7,sample.Get(),0));
            Require(transform->ProcessInput(7,sample.Get(),0)==MF_E_NOTACCEPTING,"backpressure missing");
            MFT_OUTPUT_DATA_BUFFER result{};result.dwStreamID=7;DWORD status=0;
            Check(transform->ProcessOutput(0,1,&result,&status));Require(result.pSample==sample.Get(),"identity didn't pass original sample");result.pSample->Release();Drain(events.Get());
            KSPROPERTY property{CropPropertySet,0,KSPROPERTY_TYPE_SET};ULONG returned=0;
            Check(control->KsProperty(&property,sizeof(property),&crop,sizeof(crop),&returned));
            auto invalid=crop;invalid.zoom=8;
            Require(control->KsProperty(&property,sizeof(property),&invalid,sizeof(invalid),&returned)==E_INVALIDARG,"invalid KS payload accepted");
            Check(transform->ProcessInput(7,sample.Get(),0));result.pSample=nullptr;Check(transform->ProcessOutput(0,1,&result,&status));
            ComPtr<IMFSample> processed;processed.Attach(result.pSample);
            LONGLONG time=0;Check(processed->GetSampleTime(&time));Require(time==123,"timestamp changed");
            Check(processed->GetSampleDuration(&time));Require(time==333333,"duration changed");
            ComPtr<IMFMediaBuffer> processedBuffer;Check(processed->ConvertToContiguousBuffer(&processedBuffer));
            Check(processedBuffer->Lock(&data,nullptr,nullptr));Require(data[0]==2&&data[1]==2,"actual DLL didn't crop sample");Check(processedBuffer->Unlock());
            property.Flags=KSPROPERTY_TYPE_GET;CropSettings actual;Check(control->KsProperty(&property,sizeof(property),&actual,sizeof(actual),&returned));Require(actual.zoom==2,"crop state not read back");
            property.Set=GUID_NULL;Require(control->KsProperty(&property,sizeof(property),&actual,sizeof(actual),&returned)==S_FALSE&&source->forwarded==1,"OEM properties weren't forwarded");
            std::cout<<"PASS actual DLL crop, sample metadata, backpressure, and OEM control forwarding\n";
            Check(transform->ProcessInput(7,sample.Get(),0));Check(transform->FlushInputStream(7,0));result.pSample=nullptr;
            Require(transform->ProcessOutput(0,1,&result,&status)==MF_E_TRANSFORM_NEED_MORE_INPUT,"flush retained a frame");
            Check(shutdown->Shutdown());Require(transform->ProcessInput(7,sample.Get(),0)==MF_E_SHUTDOWN,"shutdown still accepts frames");
            std::cout<<"PASS flush and shutdown discard queued frames\n";
        }
        for(auto subtype : {MFVideoFormat_NV12,MFVideoFormat_YUY2}) {
            ComPtr<IClassFactory> factory;Check(get(TransformClsid,IID_PPV_ARGS(&factory)));
            ComPtr<IMFDeviceTransform> transform;Check(factory->CreateInstance(nullptr,IID_PPV_ARGS(&transform)));
            ComPtr<IMFMediaEventGenerator> events;Check(transform.As(&events));
            ComPtr<IKsControl> control;Check(transform.As(&control));
            ComPtr<IMFShutdown> shutdown;Check(transform.As(&shutdown));
            auto source=Microsoft::WRL::Make<Source>();source->type=Type(subtype);
            ComPtr<IMFAttributes> init;Check(MFCreateAttributes(&init,1));
            Check(init->SetUnknown(MF_DEVICEMFT_CONNECTED_FILTER_KSCONTROL,static_cast<IMFTransform*>(source.Get())));
            Check(transform->InitializeTransform(init.Get()));
            auto transition=std::async(std::launch::async,[&] {return transform->SetOutputStreamState(7,source->type.Get(),DeviceStreamState_Run,0);});
            ComPtr<IMFMediaEvent> event;Check(events->GetEvent(0,&event));
            Check(transform->SetInputStreamState(7,source->type.Get(),DeviceStreamState_Run,0));Check(transition.get());
            KSPROPERTY property{CropPropertySet,0,KSPROPERTY_TYPE_SET};ULONG returned=0;
            Check(control->KsProperty(&property,sizeof(property),&crop,sizeof(crop),&returned));
            ComPtr<IMFMediaBuffer> buffer;
            bool nv=subtype==MFVideoFormat_NV12;
            if(nv) {
                Check(MFCreate2DMediaBuffer(8,8,subtype.Data1,FALSE,&buffer));
                ComPtr<IMF2DBuffer> twoD;Check(buffer.As(&twoD));Check(twoD->ContiguousCopyFrom(nv12.data(),96));
            } else {
                Check(MFCreateMemoryBuffer(128,&buffer));BYTE* p=nullptr;Check(buffer->Lock(&p,nullptr,nullptr));
                std::memcpy(p,yuy2.data(),128);Check(buffer->Unlock());Check(buffer->SetCurrentLength(128));
            }
            ComPtr<IMFSample> sample;Check(MFCreateSample(&sample));Check(sample->AddBuffer(buffer.Get()));
            Check(transform->ProcessInput(7,sample.Get(),0));
            MFT_OUTPUT_DATA_BUFFER result{};result.dwStreamID=7;DWORD status=0;Check(transform->ProcessOutput(0,1,&result,&status));
            ComPtr<IMFSample> processed;processed.Attach(result.pSample);ComPtr<IMFMediaBuffer> outputBuffer;Check(processed->ConvertToContiguousBuffer(&outputBuffer));
            BYTE* p=nullptr;DWORD length=0;Check(outputBuffer->Lock(&p,nullptr,&length));
            bool correct=nv ? (length==96&&p[0]==18&&p[64]==74&&p[65]==201) : (length==128&&p[0]==36&&p[1]==110&&p[3]==220);
            Check(outputBuffer->Unlock());Require(correct,"actual camera-format DLL processing failed");Check(shutdown->Shutdown());
        }
        std::cout<<"PASS actual DLL NV12 padded 2D-buffer and YUY2 processing\n";
        Require(canUnload()==S_OK,"DLL leaked COM objects");FreeLibrary(dll);
        // A conservative 720p CPU benchmark of the actual crop kernel.
        std::vector<uint8_t> big(1280*720*3/2),resized(big.size());
        auto start=std::chrono::steady_clock::now();
        for(int i=0;i<60;++i) Check(CropFrame(PixelFormat::Nv12,1280,720,1280,big,resized,crop));
        double ms=std::chrono::duration<double,std::milli>(std::chrono::steady_clock::now()-start).count()/60;
        std::cout<<"720p NV12 CPU crop: "<<ms<<" ms/frame\nAll native checks passed. No driver was installed.\n";
        MFShutdown();CoUninitialize();return 0;
    } catch(const std::exception& e) { std::cerr<<e.what()<<"\n";return 1; }
}
