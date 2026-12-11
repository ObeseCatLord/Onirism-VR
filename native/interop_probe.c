/* D3D11 <-> D3D12 interop probe (FSR backend feasibility): shared texture + shared fence between the game's D3D11 device
 * and a D3D12 device on the same adapter. Linked into OnirismVRNative.dll. */
#define COBJMACROS
#define INITGUID
#include <windows.h>
#include <d3d11_4.h>
#include <d3d12.h>
#include <dxgi1_6.h>
#include <stdio.h>

#define EXPORT __declspec(dllexport)
static char g_probe[1024];

typedef HRESULT (WINAPI *PFN_D3D12CreateDevice_)(IUnknown *, D3D_FEATURE_LEVEL, REFIID, void **);

EXPORT const char *OVR_ProbeInterop(ID3D11Device *dev11)
{
    char *s = g_probe; int n = sizeof g_probe; int k;
#define OUT(...) do { k = snprintf(s, n, __VA_ARGS__); if (k > 0 && k < n) { s += k; n -= k; } } while (0)
    IDXGIDevice *dxgi = NULL; IDXGIAdapter *ad = NULL; DXGI_ADAPTER_DESC desc;
    HRESULT hr = ID3D11Device_QueryInterface(dev11, &IID_IDXGIDevice, (void **)&dxgi);
    if (FAILED(hr)) { OUT("no IDXGIDevice %08lx", hr); return g_probe; }
    IDXGIDevice_GetAdapter(dxgi, &ad);
    IDXGIAdapter_GetDesc(ad, &desc);
    OUT("adapter %ls LUID %lx:%lx; ", desc.Description, desc.AdapterLuid.HighPart, desc.AdapterLuid.LowPart);

    HMODULE m12 = LoadLibraryW(L"d3d12.dll");
    PFN_D3D12CreateDevice_ create = m12 ? (PFN_D3D12CreateDevice_)GetProcAddress(m12, "D3D12CreateDevice") : NULL;
    if (!create) { OUT("no d3d12.dll"); return g_probe; }
    ID3D12Device *dev12 = NULL;
    hr = create((IUnknown *)ad, D3D_FEATURE_LEVEL_11_0, &IID_ID3D12Device, (void **)&dev12);
    OUT("D3D12CreateDevice %08lx; ", hr);
    if (FAILED(hr)) return g_probe;

    /* shared texture */
    D3D11_TEXTURE2D_DESC td; ZeroMemory(&td, sizeof td);
    td.Width = 64; td.Height = 64; td.MipLevels = 1; td.ArraySize = 1; td.Format = DXGI_FORMAT_R8G8B8A8_UNORM;
    td.SampleDesc.Count = 1; td.Usage = D3D11_USAGE_DEFAULT; td.BindFlags = D3D11_BIND_SHADER_RESOURCE | D3D11_BIND_UNORDERED_ACCESS;
    td.MiscFlags = D3D11_RESOURCE_MISC_SHARED | D3D11_RESOURCE_MISC_SHARED_NTHANDLE;
    ID3D11Texture2D *tex = NULL;
    hr = ID3D11Device_CreateTexture2D(dev11, &td, NULL, &tex);
    OUT("shared tex %08lx; ", hr);
    if (SUCCEEDED(hr))
    {
        IDXGIResource1 *res1 = NULL; HANDLE h = NULL;
        hr = ID3D11Texture2D_QueryInterface(tex, &IID_IDXGIResource1, (void **)&res1);
        if (SUCCEEDED(hr)) hr = IDXGIResource1_CreateSharedHandle(res1, NULL, DXGI_SHARED_RESOURCE_READ | DXGI_SHARED_RESOURCE_WRITE, NULL, &h);
        OUT("CreateSharedHandle %08lx; ", hr);
        if (SUCCEEDED(hr))
        {
            ID3D12Resource *r12 = NULL;
            hr = ID3D12Device_OpenSharedHandle(dev12, h, &IID_ID3D12Resource, (void **)&r12);
            OUT("D3D12 OpenSharedHandle(tex) %08lx; ", hr);
            if (r12) ID3D12Resource_Release(r12);
            CloseHandle(h);
        }
        if (res1) IDXGIResource1_Release(res1);
        ID3D11Texture2D_Release(tex);
    }

    /* shared fence */
    ID3D11Device5 *dev5 = NULL;
    hr = ID3D11Device_QueryInterface(dev11, &IID_ID3D11Device5, (void **)&dev5);
    OUT("ID3D11Device5 %08lx; ", hr);
    if (SUCCEEDED(hr))
    {
        ID3D11Fence *f = NULL; HANDLE fh = NULL;
        hr = ID3D11Device5_CreateFence(dev5, 0, D3D11_FENCE_FLAG_SHARED, &IID_ID3D11Fence, (void **)&f);
        OUT("CreateFence(shared) %08lx; ", hr);
        if (SUCCEEDED(hr))
        {
            hr = ID3D11Fence_CreateSharedHandle(f, NULL, GENERIC_ALL, NULL, &fh);
            OUT("fence handle %08lx; ", hr);
            if (SUCCEEDED(hr))
            {
                ID3D12Fence *f12 = NULL;
                hr = ID3D12Device_OpenSharedHandle(dev12, fh, &IID_ID3D12Fence, (void **)&f12);
                OUT("D3D12 OpenSharedHandle(fence) %08lx", hr);
                if (f12) ID3D12Fence_Release(f12);
                CloseHandle(fh);
            }
            ID3D11Fence_Release(f);
        }
        ID3D11Device5_Release(dev5);
    }
    ID3D12Device_Release(dev12);
    IDXGIAdapter_Release(ad); IDXGIDevice_Release(dxgi);
    return g_probe;
}
