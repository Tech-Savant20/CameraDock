#include "Transform.h"
#include <iostream>
#include <iomanip>
#include <string>
using namespace cameradock;
static void Result(const char* name,HRESULT hr) {
    std::cout<<name<<": 0x"<<std::hex<<static_cast<unsigned long>(hr)<<std::dec<<"\n";
}
int wmain() {
    CoInitializeEx(nullptr,COINIT_MULTITHREADED); MFStartup(MF_VERSION);
    wchar_t system[MAX_PATH]{};GetSystemDirectoryW(system,MAX_PATH);
    struct Candidate {const wchar_t* file;const wchar_t* clsid;};
    Candidate candidates[]={
        {L"LnvDmft64.dll",L"{D8AF2BBF-356C-4079-AEA7-2D80D7904E8E}"},
        {L"SpITDevMft64.dll",L"{55DF2DA5-6817-486F-933B-2324858CAE30}"}
    };
    for(auto candidate:candidates) {
        std::wstring path=std::wstring(system)+L"\\"+candidate.file;
        std::wcout<<L"Inspecting "<<candidate.file<<L" (no registration or camera activation)\n";
        HMODULE module=LoadLibraryW(path.c_str());
        if(!module) {Result("LoadLibrary",HRESULT_FROM_WIN32(GetLastError()));continue;}
        auto get=reinterpret_cast<HRESULT(__stdcall*)(REFCLSID,REFIID,void**)>(GetProcAddress(module,"DllGetClassObject"));
        if(!get) {Result("DllGetClassObject",E_NOTIMPL);continue;}
        GUID clsid{};CLSIDFromString(candidate.clsid,&clsid);
        ComPtr<IClassFactory> factory;auto hr=get(clsid,IID_PPV_ARGS(&factory));Result("Class factory",hr);if(FAILED(hr))continue;
        ComPtr<IUnknown> object;hr=factory->CreateInstance(nullptr,IID_PPV_ARGS(&object));Result("CreateInstance",hr);if(FAILED(hr))continue;
        ComPtr<IMFTransform> classic;Result("IMFTransform",object.As(&classic));
        ComPtr<IMFDeviceTransform> device;Result("IMFDeviceTransform",object.As(&device));
        if(device) {
            DWORD inputs=0,outputs=0;
            hr=device->GetStreamCount(&inputs,&outputs);Result("GetStreamCount before initialization",hr);
            if(SUCCEEDED(hr) && inputs<=16 && outputs<=16) {
                std::cout<<"Streams before initialization: input="<<inputs<<", output="<<outputs<<"\n";
                std::vector<DWORD> inIds(inputs ? inputs : 1),outIds(outputs ? outputs : 1);
                Result("GetStreamIDs with non-null arrays",device->GetStreamIDs(inputs,inIds.data(),outputs,outIds.data()));
                if(inputs==0) Result("GetStreamIDs with null zero-input array",device->GetStreamIDs(0,nullptr,outputs,outIds.data()));
            }
        }
        ComPtr<IKsControl> control;Result("IKsControl",object.As(&control));
        ComPtr<IMFMediaEventGenerator> events;Result("IMFMediaEventGenerator",object.As(&events));
        ComPtr<IMFShutdown> shutdown;Result("IMFShutdown",object.As(&shutdown));
        ComPtr<IMFRealTimeClientEx> realtime;Result("IMFRealTimeClientEx",object.As(&realtime));
        ComPtr<IMFSampleAllocatorControl> allocator;Result("IMFSampleAllocatorControl",object.As(&allocator));
        if(shutdown) shutdown->Shutdown();
        // Vendor DLLs may retain background COM resources; let process teardown
        // unload them after all interfaces rather than forcing an early unload.
    }
    MFShutdown();CoUninitialize();return 0;
}
