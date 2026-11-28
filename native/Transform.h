#pragma once
#include "Crop.h"
#include <mfapi.h>
#include <mfidl.h>
#include <mftransform.h>
#include <mferror.h>
#include <ks.h>
#include <ksproxy.h>
#include <wrl.h>
#include <condition_variable>
#include <mutex>
#include <vector>
#include <atomic>

namespace cameradock {
using Microsoft::WRL::ComPtr;
using Microsoft::WRL::RuntimeClass;
using Microsoft::WRL::RuntimeClassFlags;
using Microsoft::WRL::ClassicCom;
class Transform final : public RuntimeClass<RuntimeClassFlags<ClassicCom>, IMFDeviceTransform,
    IMFTransform, IMFMediaEventGenerator, IMFShutdown, IMFRealTimeClientEx, IKsControl, IMFSampleAllocatorControl> {
    struct Stream {
        DWORD id;
        ComPtr<IMFAttributes> attributes;
        std::vector<ComPtr<IMFMediaType>> types;
        ComPtr<IMFMediaType> inputType, outputType, preferredType;
        DeviceStreamState inputState=DeviceStreamState_Stop, outputState=DeviceStreamState_Stop, preferredState=DeviceStreamState_Stop;
        ComPtr<IMFSample> pending;
    };
    std::recursive_mutex mutex;
    std::condition_variable_any changed;
    std::vector<Stream> streams;
    ComPtr<IKsControl> upstream;
    ComPtr<IMFMediaEventQueue> events;
    ComPtr<IMFAttributes> attributes;
    CropSettings crop;
    bool shutdown=false;
    Stream* Find(DWORD id);
    HRESULT Emit(MediaEventType event, DWORD id, REFGUID extended=GUID_NULL);
    HRESULT ProcessFrame(Stream&, IMFSample*, IMFSample**);
public:
    Transform();
    ~Transform();
    HRESULT RuntimeClassInitialize();
    STDMETHODIMP InitializeTransform(IMFAttributes*) override;
    STDMETHODIMP GetStreamCount(DWORD*,DWORD*) override;
    STDMETHODIMP GetStreamIDs(DWORD,DWORD*,DWORD,DWORD*) override;
    STDMETHODIMP GetInputAvailableType(DWORD,DWORD,IMFMediaType**) override;
    STDMETHODIMP GetOutputAvailableType(DWORD,DWORD,IMFMediaType**) override;
    STDMETHODIMP GetInputCurrentType(DWORD,IMFMediaType**) override;
    STDMETHODIMP GetOutputCurrentType(DWORD,IMFMediaType**) override;
    STDMETHODIMP GetInputStreamAttributes(DWORD,IMFAttributes**) override;
    STDMETHODIMP GetOutputStreamAttributes(DWORD,IMFAttributes**) override;
    STDMETHODIMP ProcessEvent(DWORD,IMFMediaEvent*) override;
    STDMETHODIMP ProcessInput(DWORD,IMFSample*,DWORD) override;
    STDMETHODIMP ProcessOutput(DWORD,DWORD,MFT_OUTPUT_DATA_BUFFER*,DWORD*) override;
    STDMETHODIMP ProcessMessage(MFT_MESSAGE_TYPE,ULONG_PTR) override;
    STDMETHODIMP SetInputStreamState(DWORD,IMFMediaType*,DeviceStreamState,DWORD) override;
    STDMETHODIMP SetOutputStreamState(DWORD,IMFMediaType*,DeviceStreamState,DWORD) override;
    STDMETHODIMP GetInputStreamState(DWORD,DeviceStreamState*) override;
    STDMETHODIMP GetOutputStreamState(DWORD,DeviceStreamState*) override;
    STDMETHODIMP GetInputStreamPreferredState(DWORD,DeviceStreamState*,IMFMediaType**) override;
    STDMETHODIMP FlushInputStream(DWORD,DWORD) override;
    STDMETHODIMP FlushOutputStream(DWORD,DWORD) override;
    STDMETHODIMP GetStreamLimits(DWORD*,DWORD*,DWORD*,DWORD*) override;
    STDMETHODIMP GetInputStreamInfo(DWORD,MFT_INPUT_STREAM_INFO*) override;
    STDMETHODIMP GetOutputStreamInfo(DWORD,MFT_OUTPUT_STREAM_INFO*) override;
    STDMETHODIMP GetAttributes(IMFAttributes**) override;
    STDMETHODIMP DeleteInputStream(DWORD) override { return E_NOTIMPL; }
    STDMETHODIMP AddInputStreams(DWORD,DWORD*) override { return E_NOTIMPL; }
    STDMETHODIMP SetInputType(DWORD,IMFMediaType*,DWORD) override;
    STDMETHODIMP SetOutputType(DWORD,IMFMediaType*,DWORD) override;
    STDMETHODIMP GetInputStatus(DWORD,DWORD*) override;
    STDMETHODIMP GetOutputStatus(DWORD*) override;
    STDMETHODIMP SetOutputBounds(LONGLONG,LONGLONG) override { return E_NOTIMPL; }
    STDMETHODIMP GetEvent(DWORD,IMFMediaEvent**) override;
    STDMETHODIMP BeginGetEvent(IMFAsyncCallback*,IUnknown*) override;
    STDMETHODIMP EndGetEvent(IMFAsyncResult*,IMFMediaEvent**) override;
    STDMETHODIMP QueueEvent(MediaEventType,REFGUID,HRESULT,const PROPVARIANT*) override;
    STDMETHODIMP Shutdown() override;
    STDMETHODIMP GetShutdownStatus(MFSHUTDOWN_STATUS*) override;
    STDMETHODIMP RegisterThreadsEx(DWORD*,LPCWSTR,LONG) override { return S_OK; }
    STDMETHODIMP UnregisterThreads() override { return S_OK; }
    STDMETHODIMP SetWorkQueueEx(DWORD,LONG) override { return S_OK; }
    STDMETHODIMP KsProperty(PKSPROPERTY,ULONG,LPVOID,ULONG,ULONG*) override;
    STDMETHODIMP KsMethod(PKSMETHOD,ULONG,LPVOID,ULONG,ULONG*) override;
    STDMETHODIMP KsEvent(PKSEVENT,ULONG,LPVOID,ULONG,ULONG*) override;
    STDMETHODIMP SetDefaultAllocator(DWORD,IUnknown*) override { return S_OK; }
    STDMETHODIMP GetAllocatorUsage(DWORD,DWORD*,MFSampleAllocatorUsage*) override;
};
extern std::atomic<long> liveObjects;
}
