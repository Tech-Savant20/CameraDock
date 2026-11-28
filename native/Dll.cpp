#include "Transform.h"
#include <atomic>
using namespace cameradock;
class Factory final : public RuntimeClass<RuntimeClassFlags<ClassicCom>,IClassFactory> {
public:
    Factory() { ++liveObjects; } ~Factory() { --liveObjects; }
    STDMETHODIMP CreateInstance(IUnknown* outer,REFIID iid,void** result) override {
        if(!result) return E_POINTER; *result=nullptr;
        if(outer) return CLASS_E_NOAGGREGATION;
        auto transform=Microsoft::WRL::Make<Transform>(); if(!transform) return E_OUTOFMEMORY;
        auto hr=transform->RuntimeClassInitialize();
        return FAILED(hr) ? hr : transform->QueryInterface(iid,result);
    }
    STDMETHODIMP LockServer(BOOL lock) override { if(lock) ++liveObjects; else --liveObjects; return S_OK; }
};
STDAPI DllGetClassObject(REFCLSID clsid,REFIID iid,void** result) {
    if(!result) return E_POINTER; *result=nullptr;
    if(clsid!=TransformClsid) return CLASS_E_CLASSNOTAVAILABLE;
    auto factory=Microsoft::WRL::Make<Factory>();
    return factory ? factory->QueryInterface(iid,result) : E_OUTOFMEMORY;
}
STDAPI DllCanUnloadNow() { return liveObjects==0 ? S_OK : S_FALSE; }
