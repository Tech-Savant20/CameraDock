#include "Transform.h"
#include <algorithm>
#include <chrono>
#include <cstring>
#include <atomic>

#define TRY(call) do { HRESULT hr_=(call); if(FAILED(hr_)) return hr_; } while(0)
namespace cameradock {
std::atomic<long> liveObjects{0};
static bool Raw(IMFMediaType* type) {
    GUID sub{};
    return type && SUCCEEDED(type->GetGUID(MF_MT_SUBTYPE,&sub)) &&
        (sub==MFVideoFormat_NV12 || sub==MFVideoFormat_YUY2 || sub==MFVideoFormat_RGB32 || sub==MFVideoFormat_ARGB32);
}
static bool Video(IMFMediaType* type) {
    GUID major{}; return type && SUCCEEDED(type->GetGUID(MF_MT_MAJOR_TYPE,&major)) && major==MFMediaType_Video;
}
Transform::Transform() { ++liveObjects; }
Transform::~Transform() { Shutdown(); --liveObjects; }
HRESULT Transform::RuntimeClassInitialize() {
    TRY(MFCreateEventQueue(&events)); TRY(MFCreateAttributes(&attributes,4));
    TRY(attributes->SetUINT32(MF_TRANSFORM_ASYNC,TRUE));
    return attributes->SetUINT32(MF_TRANSFORM_ASYNC_UNLOCK,TRUE);
}
Transform::Stream* Transform::Find(DWORD id) {
    for (auto& stream:streams) if(stream.id==id) return &stream;
    return nullptr;
}
HRESULT Transform::Emit(MediaEventType event,DWORD id,REFGUID extended) {
    ComPtr<IMFMediaEvent> e;
    TRY(MFCreateMediaEvent(event,extended,S_OK,nullptr,&e));
    TRY(e->SetUINT32(MF_EVENT_MFT_INPUT_STREAM_ID,id));
    return events->QueueEvent(e.Get());
}
STDMETHODIMP Transform::InitializeTransform(IMFAttributes* init) try {
    std::lock_guard lock(mutex);
    if(shutdown) return MF_E_SHUTDOWN;
    if(!init) return E_POINTER;
    if(!streams.empty()) return MF_E_INVALIDREQUEST;
    ComPtr<IUnknown> connected;
    TRY(init->GetUnknown(MF_DEVICEMFT_CONNECTED_FILTER_KSCONTROL,IID_PPV_ARGS(&connected)));
    TRY(connected.As(&upstream));
    ComPtr<IMFDeviceTransform> deviceSource;
    ComPtr<IMFTransform> classicSource;
    auto sourceResult=connected.As(&deviceSource);
    if(sourceResult==E_NOINTERFACE) TRY(connected.As(&classicSource));
    else if(FAILED(sourceResult)) return sourceResult;
    // Chained OEM DMFTs need not implement IMFTransform. DevProxy and older
    // sources may implement only IMFTransform, so retain that fallback.
    auto querySource=[&](auto&& operation) {
        return deviceSource ? operation(deviceSource.Get()) : operation(classicSource.Get());
    };
    DWORD inputs=0,outputs=0;
    TRY(querySource([&](auto source) { return source->GetStreamCount(&inputs,&outputs); }));
    if(outputs==0 || outputs>16) return MF_E_INVALIDSTREAMNUMBER;
    std::vector<DWORD> inIds(inputs),outIds(outputs);
    auto hr=querySource([&](auto source) { return source->GetStreamIDs(inputs,inIds.data(),outputs,outIds.data()); });
    if(hr==E_NOTIMPL) for(DWORD i=0;i<outputs;++i) outIds[i]=i;
    else if(FAILED(hr)) return hr;
    std::vector<Stream> created;
    for(auto id:outIds) {
        Stream s{}; s.id=id;
        TRY(MFCreateAttributes(&s.attributes,8));
        ComPtr<IMFAttributes> upstreamAttributes;
        if(SUCCEEDED(querySource([&](auto source) { return source->GetOutputStreamAttributes(id,&upstreamAttributes); })))
            TRY(upstreamAttributes->CopyAllItems(s.attributes.Get()));
        for(DWORD i=0;i<256;++i) {
            ComPtr<IMFMediaType> type;
            hr=querySource([&](auto source) { return source->GetOutputAvailableType(id,i,&type); });
            if(hr==MF_E_NO_MORE_TYPES) break;
            if(FAILED(hr)) return hr;
            ComPtr<IMFMediaType> copy;
            TRY(MFCreateMediaType(&copy)); TRY(type->CopyAllItems(copy.Get()));
            s.types.push_back(copy);
        }
        if(s.types.empty()) return MF_E_INVALIDMEDIATYPE;
        created.push_back(std::move(s));
    }
    streams=std::move(created);
    return S_OK;
} catch(const std::bad_alloc&) { return E_OUTOFMEMORY; } catch(...) { return E_FAIL; }
STDMETHODIMP Transform::GetStreamCount(DWORD* in,DWORD* out) {
    std::lock_guard lock(mutex); if(!in||!out) return E_POINTER;
    if(shutdown) return MF_E_SHUTDOWN; *in=*out=static_cast<DWORD>(streams.size()); return S_OK;
}
STDMETHODIMP Transform::GetStreamIDs(DWORD ni,DWORD* in,DWORD no,DWORD* out) {
    std::lock_guard lock(mutex); if(!in||!out) return E_POINTER;
    if(ni<streams.size()||no<streams.size()) return MF_E_BUFFERTOOSMALL;
    for(size_t i=0;i<streams.size();++i) in[i]=out[i]=streams[i].id; return S_OK;
}
STDMETHODIMP Transform::GetInputAvailableType(DWORD id,DWORD i,IMFMediaType** result) {
    std::lock_guard lock(mutex); if(!result) return E_POINTER; *result=nullptr;
    if(shutdown) return MF_E_SHUTDOWN;
    auto s=Find(id); if(!s) return MF_E_INVALIDSTREAMNUMBER;
    return i<s->types.size() ? s->types[i].CopyTo(result) : MF_E_NO_MORE_TYPES;
}
STDMETHODIMP Transform::GetOutputAvailableType(DWORD id,DWORD i,IMFMediaType** result) { return GetInputAvailableType(id,i,result); }
STDMETHODIMP Transform::GetInputCurrentType(DWORD id,IMFMediaType** result) {
    std::lock_guard lock(mutex); if(!result) return E_POINTER; *result=nullptr;
    auto s=Find(id); if(!s) return MF_E_INVALIDSTREAMNUMBER;
    return s->inputType ? s->inputType.CopyTo(result) : MF_E_TRANSFORM_TYPE_NOT_SET;
}
STDMETHODIMP Transform::GetOutputCurrentType(DWORD id,IMFMediaType** result) {
    std::lock_guard lock(mutex); if(!result) return E_POINTER; *result=nullptr;
    auto s=Find(id); if(!s) return MF_E_INVALIDSTREAMNUMBER;
    return s->outputType ? s->outputType.CopyTo(result) : MF_E_TRANSFORM_TYPE_NOT_SET;
}
STDMETHODIMP Transform::GetInputStreamAttributes(DWORD id,IMFAttributes** result) {
    std::lock_guard lock(mutex); if(!result) return E_POINTER; *result=nullptr;
    auto s=Find(id); return s ? s->attributes.CopyTo(result) : MF_E_INVALIDSTREAMNUMBER;
}
STDMETHODIMP Transform::GetOutputStreamAttributes(DWORD id,IMFAttributes** result) { return GetInputStreamAttributes(id,result); }
STDMETHODIMP Transform::SetInputStreamState(DWORD id,IMFMediaType* type,DeviceStreamState state,DWORD flags) {
    std::lock_guard lock(mutex); auto s=Find(id); if(!s) return MF_E_INVALIDSTREAMNUMBER;
    if(shutdown) return MF_E_SHUTDOWN;
    TRY(SetInputType(id,type,flags)); s->inputState=state; changed.notify_all(); return S_OK;
}
STDMETHODIMP Transform::SetOutputStreamState(DWORD id,IMFMediaType* type,DeviceStreamState state,DWORD flags) {
    std::unique_lock lock(mutex); auto s=Find(id); if(!s) return MF_E_INVALIDSTREAMNUMBER;
    if(shutdown) return MF_E_SHUTDOWN;
    TRY(SetOutputType(id,type,flags|MFT_SET_TYPE_TEST_ONLY));
    s->preferredType=type; s->preferredState=state; s->pending.Reset();
    TRY(Emit(METransformInputStreamStateChanged,id));
    if(!changed.wait_for(lock,std::chrono::seconds(5),[&] {
        if(shutdown) return true;
        DWORD equal=0;
        return s->inputState==state && ((!type&&!s->inputType) || (type&&s->inputType&&type->IsEqual(s->inputType.Get(),&equal)==S_OK));
    })) return HRESULT_FROM_WIN32(ERROR_TIMEOUT);
    if(shutdown) return MF_E_SHUTDOWN;
    s->outputType=type; s->outputState=state;
    return Emit(MEUnknown,id,MEDeviceStreamCreated);
}
STDMETHODIMP Transform::GetInputStreamState(DWORD id,DeviceStreamState* state) {
    std::lock_guard lock(mutex); if(!state) return E_POINTER; auto s=Find(id);
    if(!s) return MF_E_INVALIDSTREAMNUMBER; *state=s->inputState; return S_OK;
}
STDMETHODIMP Transform::GetOutputStreamState(DWORD id,DeviceStreamState* state) {
    std::lock_guard lock(mutex); if(!state) return E_POINTER; auto s=Find(id);
    if(!s) return MF_E_INVALIDSTREAMNUMBER; *state=s->outputState; return S_OK;
}
STDMETHODIMP Transform::GetInputStreamPreferredState(DWORD id,DeviceStreamState* state,IMFMediaType** type) {
    std::lock_guard lock(mutex); if(!state||!type) return E_POINTER; *type=nullptr;
    auto s=Find(id); if(!s) return MF_E_INVALIDSTREAMNUMBER;
    *state=s->preferredState; return s->preferredType.CopyTo(type);
}
STDMETHODIMP Transform::SetInputType(DWORD id,IMFMediaType* type,DWORD flags) {
    std::lock_guard lock(mutex); auto s=Find(id); if(!s) return MF_E_INVALIDSTREAMNUMBER;
    if(type) {
        bool found=false;
        for(auto& t:s->types) { DWORD equal=0; if(t->IsEqual(type,&equal)==S_OK) { found=true; break; } }
        if(!found) return MF_E_INVALIDMEDIATYPE;
    }
    if(!(flags&MFT_SET_TYPE_TEST_ONLY)) s->inputType=type;
    return S_OK;
}
STDMETHODIMP Transform::SetOutputType(DWORD id,IMFMediaType* type,DWORD flags) {
    std::lock_guard lock(mutex); auto s=Find(id); if(!s) return MF_E_INVALIDSTREAMNUMBER;
    if(Video(type)&&crop.zoom>1&&!Raw(type)) return MF_E_INVALIDMEDIATYPE;
    TRY(SetInputType(id,type,MFT_SET_TYPE_TEST_ONLY));
    if(!(flags&MFT_SET_TYPE_TEST_ONLY)) s->outputType=type;
    return S_OK;
}
HRESULT Transform::ProcessFrame(Stream& stream,IMFSample* input,IMFSample** result) {
    if(crop.zoom==1 || !Video(stream.outputType.Get())) { *result=input; input->AddRef(); return S_OK; }
    auto type=stream.outputType.Get(); if(!Raw(type)) return MF_E_INVALIDMEDIATYPE;
    GUID sub{}; UINT32 w=0,h=0;
    TRY(type->GetGUID(MF_MT_SUBTYPE,&sub)); TRY(MFGetAttributeSize(type,MF_MT_FRAME_SIZE,&w,&h));
    PixelFormat format=sub==MFVideoFormat_NV12 ? PixelFormat::Nv12 : sub==MFVideoFormat_YUY2 ? PixelFormat::Yuy2 : PixelFormat::Bgra;
    auto packedStride=w*(format==PixelFormat::Nv12 ? 1u : format==PixelFormat::Yuy2 ? 2u : 4u);
    LONG stride=static_cast<LONG>(MFGetAttributeUINT32(type,MF_MT_DEFAULT_STRIDE,packedStride));
    ComPtr<IMFMediaBuffer> source,destination;
    TRY(input->ConvertToContiguousBuffer(&source));
    ComPtr<IMF2DBuffer> twoD;
    std::vector<uint8_t> packed;
    BYTE* pixels=nullptr; DWORD length=0;
    bool locked=false;
    if(SUCCEEDED(source.As(&twoD))) {
        TRY(twoD->GetContiguousLength(&length)); packed.resize(length);
        TRY(twoD->ContiguousCopyTo(packed.data(),length)); pixels=packed.data(); stride=packedStride;
    } else { TRY(source->Lock(&pixels,nullptr,&length)); locked=true; }
    HRESULT hr=MFCreateMemoryBuffer(length,&destination);
    if(SUCCEEDED(hr)) {
        BYTE* output=nullptr; hr=destination->Lock(&output,nullptr,nullptr);
        if(SUCCEEDED(hr)) {
            hr=CropFrame(format,w,h,stride,{pixels,length},{output,length},crop);
            destination->Unlock();
        }
    }
    if(locked) source->Unlock();
    if(FAILED(hr)) return hr;
    TRY(destination->SetCurrentLength(length));
    ComPtr<IMFSample> sample; TRY(MFCreateSample(&sample));
    TRY(input->CopyAllItems(sample.Get())); TRY(sample->AddBuffer(destination.Get()));
    LONGLONG time=0; DWORD flags=0;
    if(SUCCEEDED(input->GetSampleTime(&time))) TRY(sample->SetSampleTime(time));
    if(SUCCEEDED(input->GetSampleDuration(&time))) TRY(sample->SetSampleDuration(time));
    if(SUCCEEDED(input->GetSampleFlags(&flags))) TRY(sample->SetSampleFlags(flags));
    return sample.CopyTo(result);
}
STDMETHODIMP Transform::ProcessInput(DWORD id,IMFSample* sample,DWORD flags) try {
    std::lock_guard lock(mutex); if(shutdown) return MF_E_SHUTDOWN;
    if(!sample) return E_POINTER; if(flags) return E_INVALIDARG;
    auto s=Find(id); if(!s) return MF_E_INVALIDSTREAMNUMBER;
    if(s->pending) return MF_E_NOTACCEPTING;
    if(s->inputState!=DeviceStreamState_Run||s->outputState!=DeviceStreamState_Run) return MF_E_NOTACCEPTING;
    TRY(ProcessFrame(*s,sample,s->pending.ReleaseAndGetAddressOf()));
    return Emit(METransformHaveOutput,id);
} catch(const std::bad_alloc&) { return E_OUTOFMEMORY; } catch(...) { return E_FAIL; }
STDMETHODIMP Transform::ProcessOutput(DWORD flags,DWORD count,MFT_OUTPUT_DATA_BUFFER* output,DWORD* status) {
    std::lock_guard lock(mutex); if(shutdown) return MF_E_SHUTDOWN;
    if(!output||!status) return E_POINTER; *status=0; if(flags) return E_INVALIDARG;
    bool any=false;
    for(DWORD i=0;i<count;++i) {
        auto s=Find(output[i].dwStreamID); if(!s) return MF_E_INVALIDSTREAMNUMBER;
        if(output[i].pSample) return E_INVALIDARG;
        output[i].pEvents=nullptr;
        if(s->pending) {
            output[i].pSample=s->pending.Detach(); output[i].dwStatus=0; any=true;
            TRY(Emit(METransformNeedInput,s->id));
        } else output[i].dwStatus=MFT_OUTPUT_DATA_BUFFER_NO_SAMPLE;
    }
    return any ? S_OK : MF_E_TRANSFORM_NEED_MORE_INPUT;
}
STDMETHODIMP Transform::ProcessMessage(MFT_MESSAGE_TYPE message,ULONG_PTR) {
    std::lock_guard lock(mutex); if(shutdown) return MF_E_SHUTDOWN;
    if(message==MFT_MESSAGE_COMMAND_FLUSH || message==MFT_MESSAGE_NOTIFY_END_STREAMING)
        for(auto& s:streams) s.pending.Reset();
    if(message==MFT_MESSAGE_NOTIFY_START_OF_STREAM)
        for(auto& s:streams) if(s.inputState==DeviceStreamState_Run) TRY(Emit(METransformNeedInput,s.id));
    return S_OK;
}
STDMETHODIMP Transform::ProcessEvent(DWORD,IMFMediaEvent* event) { return event ? events->QueueEvent(event) : E_POINTER; }
STDMETHODIMP Transform::FlushInputStream(DWORD id,DWORD) {
    std::lock_guard lock(mutex); auto s=Find(id); if(!s) return MF_E_INVALIDSTREAMNUMBER;
    s->pending.Reset(); return S_OK;
}
STDMETHODIMP Transform::FlushOutputStream(DWORD id,DWORD flags) { return FlushInputStream(id,flags); }
STDMETHODIMP Transform::GetStreamLimits(DWORD* a,DWORD* b,DWORD* c,DWORD* d) {
    std::lock_guard lock(mutex); if(!a||!b||!c||!d) return E_POINTER;
    *a=*b=*c=*d=static_cast<DWORD>(streams.size()); return S_OK;
}
STDMETHODIMP Transform::GetInputStreamInfo(DWORD id,MFT_INPUT_STREAM_INFO* info) {
    std::lock_guard lock(mutex); if(!info) return E_POINTER; if(!Find(id)) return MF_E_INVALIDSTREAMNUMBER;
    *info={}; info->dwFlags=MFT_INPUT_STREAM_WHOLE_SAMPLES|MFT_INPUT_STREAM_SINGLE_SAMPLE_PER_BUFFER; return S_OK;
}
STDMETHODIMP Transform::GetOutputStreamInfo(DWORD id,MFT_OUTPUT_STREAM_INFO* info) {
    std::lock_guard lock(mutex); if(!info) return E_POINTER; if(!Find(id)) return MF_E_INVALIDSTREAMNUMBER;
    *info={}; info->dwFlags=MFT_OUTPUT_STREAM_WHOLE_SAMPLES|MFT_OUTPUT_STREAM_SINGLE_SAMPLE_PER_BUFFER|MFT_OUTPUT_STREAM_PROVIDES_SAMPLES; return S_OK;
}
STDMETHODIMP Transform::GetAttributes(IMFAttributes** a) { return attributes.CopyTo(a); }
STDMETHODIMP Transform::GetInputStatus(DWORD id,DWORD* status) {
    std::lock_guard lock(mutex); if(!status) return E_POINTER; auto s=Find(id); if(!s) return MF_E_INVALIDSTREAMNUMBER;
    *status=!s->pending&&s->inputState==DeviceStreamState_Run ? MFT_INPUT_STATUS_ACCEPT_DATA : 0; return S_OK;
}
STDMETHODIMP Transform::GetOutputStatus(DWORD* status) {
    std::lock_guard lock(mutex); if(!status) return E_POINTER; *status=0;
    for(auto& s:streams) if(s.pending) *status=MFT_OUTPUT_STATUS_SAMPLE_READY; return S_OK;
}
STDMETHODIMP Transform::GetEvent(DWORD flags,IMFMediaEvent** event) { return events->GetEvent(flags,event); }
STDMETHODIMP Transform::BeginGetEvent(IMFAsyncCallback* cb,IUnknown* state) { return events->BeginGetEvent(cb,state); }
STDMETHODIMP Transform::EndGetEvent(IMFAsyncResult* result,IMFMediaEvent** event) { return events->EndGetEvent(result,event); }
STDMETHODIMP Transform::QueueEvent(MediaEventType t,REFGUID g,HRESULT hr,const PROPVARIANT* eventValue) { return events->QueueEventParamVar(t,g,hr,eventValue); }
STDMETHODIMP Transform::Shutdown() {
    std::lock_guard lock(mutex); if(shutdown) return S_OK; shutdown=true;
    for(auto& s:streams) s.pending.Reset(); upstream.Reset(); changed.notify_all();
    return events ? events->Shutdown() : S_OK;
}
STDMETHODIMP Transform::GetShutdownStatus(MFSHUTDOWN_STATUS* status) {
    std::lock_guard lock(mutex); if(!status) return E_POINTER;
    if(!shutdown) return MF_E_INVALIDREQUEST; *status=MFSHUTDOWN_COMPLETED; return S_OK;
}
STDMETHODIMP Transform::KsProperty(PKSPROPERTY property,ULONG propertySize,LPVOID data,ULONG size,ULONG* returned) {
    std::lock_guard lock(mutex); if(shutdown) return MF_E_SHUTDOWN;
    if(!returned) return E_POINTER; *returned=0;
    if(!property||propertySize<sizeof(KSPROPERTY)) return E_INVALIDARG;
    if(property->Set!=CropPropertySet) return upstream ? upstream->KsProperty(property,propertySize,data,size,returned) : HRESULT_FROM_WIN32(ERROR_NOT_SUPPORTED);
    if(property->Id!=0) return HRESULT_FROM_WIN32(ERROR_NOT_SUPPORTED);
    if(property->Flags==KSPROPERTY_TYPE_BASICSUPPORT) {
        *returned=sizeof(ULONG); if(size<sizeof(ULONG)||!data) return HRESULT_FROM_WIN32(ERROR_MORE_DATA);
        *static_cast<ULONG*>(data)=KSPROPERTY_TYPE_GET|KSPROPERTY_TYPE_SET; return S_OK;
    }
    *returned=sizeof(CropSettings);
    if(!data||size<sizeof(CropSettings)) return HRESULT_FROM_WIN32(ERROR_MORE_DATA);
    if(property->Flags==KSPROPERTY_TYPE_GET) { std::memcpy(data,&crop,sizeof(crop)); return S_OK; }
    if(property->Flags!=KSPROPERTY_TYPE_SET || size!=sizeof(CropSettings)) return E_INVALIDARG;
    CropSettings requested; std::memcpy(&requested,data,sizeof(requested));
    if(!Valid(requested)) return E_INVALIDARG;
    if(requested.zoom>1) for(auto& s:streams)
        if(Video(s.outputType.Get())&&!Raw(s.outputType.Get())) return HRESULT_FROM_WIN32(ERROR_NOT_SUPPORTED);
    crop=requested; return S_OK;
}
STDMETHODIMP Transform::KsMethod(PKSMETHOD p,ULONG n,LPVOID d,ULONG s,ULONG* r) {
    std::lock_guard lock(mutex); return upstream ? upstream->KsMethod(p,n,d,s,r) : HRESULT_FROM_WIN32(ERROR_NOT_SUPPORTED);
}
STDMETHODIMP Transform::KsEvent(PKSEVENT p,ULONG n,LPVOID d,ULONG s,ULONG* r) {
    std::lock_guard lock(mutex); return upstream ? upstream->KsEvent(p,n,d,s,r) : HRESULT_FROM_WIN32(ERROR_NOT_SUPPORTED);
}
STDMETHODIMP Transform::GetAllocatorUsage(DWORD id,DWORD* input,MFSampleAllocatorUsage* usage) {
    std::lock_guard lock(mutex); if(!input||!usage) return E_POINTER;
    if(!Find(id)) return MF_E_INVALIDSTREAMNUMBER;
    *input=id; *usage=MFSampleAllocatorUsage_UsesCustomAllocator; return S_OK;
}
}
