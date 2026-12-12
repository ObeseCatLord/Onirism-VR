// FSR 3.1 upscaling for OnirismVR's D3D11 eye images, through AMD's FidelityFX API (amd_fidelityfx_dx12.dll, MIT
// licensed SDK, headers in native/ffx). The FidelityFX runtime needs D3D12 (or Vulkan), so a D3D12 device is created on
// the game's adapter and the inputs/outputs are D3D11 textures shared with it (NT handles), synchronised with a fence
// shared between the two APIs: D3D11 copies the eye's color/depth/motion in and signals, the D3D12 queue waits, FSR runs,
// the queue signals, D3D11 waits and copies the result into the eye image. Works on Windows and under Proton (DXVK +
// vkd3d-proton share resources and fences). One FSR context per eye (each keeps its own history).
#define COBJMACROS

#include <windows.h>
#include <d3d11_4.h>
#include <d3d12.h>
#include <dxgi1_6.h>
#include <stdio.h>
#include "ffx/ffx_api.h"
#include "ffx/ffx_api_types.h"
#include "ffx/ffx_upscale.h"
#include "ffx/dx12/ffx_api_dx12.h"

#define EXPORT extern "C" __declspec(dllexport)

static char g_fsrErr[1024];
static void Err(const char *fmt, ...)
{
    va_list a; va_start(a, fmt); vsnprintf(g_fsrErr, sizeof g_fsrErr, fmt, a); va_end(a);
}
EXPORT const char *OVR_FsrLastError() { return g_fsrErr; }

static PfnFfxCreateContext s_create; static PfnFfxDestroyContext s_destroy; static PfnFfxDispatch s_dispatch; static PfnFfxQuery s_query;
static ID3D11Device *s_dev11; static ID3D11Device5 *s_dev5; static ID3D11DeviceContext4 *s_ctx4;
static ID3D12Device *s_dev12; static ID3D12CommandQueue *s_queue;
static ID3D11Fence *s_fence11; static ID3D12Fence *s_fence12; static UINT64 s_fenceValue;
static char s_version[128];

struct Shared { ID3D11Texture2D *t11 = nullptr; ID3D12Resource *t12 = nullptr; UINT w = 0, h = 0; DXGI_FORMAT fmt = DXGI_FORMAT_UNKNOWN; };
struct Eye
{
    ffxContext ctx = nullptr; UINT rw = 0, rh = 0, ow = 0, oh = 0; uint32_t flags = 0;
    Shared color, depth, mv, out, reactive;
    ID3D12CommandAllocator *alloc[3] = {}; UINT64 allocFence[3] = {}; int allocIdx = 0;
    ID3D12GraphicsCommandList *list = nullptr;
};
static Eye s_eye[2];

template <class T> static void Rel(T *&p) { if (p) { p->Release(); p = nullptr; } }

static void FreeShared(Shared &s) { Rel(s.t11); Rel(s.t12); s.w = s.h = 0; }

static bool MakeShared(Shared &s, UINT w, UINT h, DXGI_FORMAT fmt, bool uav)
{
    if (s.t11 && s.w == w && s.h == h && s.fmt == fmt) return true;
    FreeShared(s);
    D3D11_TEXTURE2D_DESC td = {};
    td.Width = w; td.Height = h; td.MipLevels = 1; td.ArraySize = 1; td.Format = fmt; td.SampleDesc.Count = 1;
    td.Usage = D3D11_USAGE_DEFAULT; td.BindFlags = D3D11_BIND_SHADER_RESOURCE | (uav ? D3D11_BIND_UNORDERED_ACCESS : 0);
    td.MiscFlags = D3D11_RESOURCE_MISC_SHARED | D3D11_RESOURCE_MISC_SHARED_NTHANDLE;
    HRESULT hr = s_dev11->CreateTexture2D(&td, nullptr, &s.t11);
    if (FAILED(hr)) { Err("shared texture %ux%u fmt %d: 0x%08lx", w, h, fmt, hr); return false; }
    IDXGIResource1 *r1 = nullptr; HANDLE handle = nullptr;
    hr = s.t11->QueryInterface(IID_IDXGIResource1, (void **)&r1);
    if (SUCCEEDED(hr)) hr = r1->CreateSharedHandle(nullptr, DXGI_SHARED_RESOURCE_READ | DXGI_SHARED_RESOURCE_WRITE, nullptr, &handle);
    Rel(r1);
    if (FAILED(hr)) { Err("CreateSharedHandle 0x%08lx", hr); FreeShared(s); return false; }
    hr = s_dev12->OpenSharedHandle(handle, IID_ID3D12Resource, (void **)&s.t12);
    CloseHandle(handle);
    if (FAILED(hr)) { Err("OpenSharedHandle 0x%08lx", hr); FreeShared(s); return false; }
    s.w = w; s.h = h; s.fmt = fmt;
    return true;
}

static uint32_t FfxFormat(DXGI_FORMAT f)
{
    switch (f)
    {
    case DXGI_FORMAT_R8G8B8A8_UNORM: return FFX_API_SURFACE_FORMAT_R8G8B8A8_UNORM;
    case DXGI_FORMAT_B8G8R8A8_UNORM: return FFX_API_SURFACE_FORMAT_B8G8R8A8_UNORM;
    case DXGI_FORMAT_R16G16B16A16_FLOAT: return FFX_API_SURFACE_FORMAT_R16G16B16A16_FLOAT;
    case DXGI_FORMAT_R32_FLOAT: return FFX_API_SURFACE_FORMAT_R32_FLOAT;
    case DXGI_FORMAT_R16G16_FLOAT: return FFX_API_SURFACE_FORMAT_R16G16_FLOAT;
    case DXGI_FORMAT_R8_UNORM: return FFX_API_SURFACE_FORMAT_R8_UNORM;
    case DXGI_FORMAT_R10G10B10A2_UNORM: return FFX_API_SURFACE_FORMAT_R10G10B10A2_UNORM;
    default: return FFX_API_SURFACE_FORMAT_UNKNOWN;
    }
}

static FfxApiResource Res(Shared &s, uint32_t state)
{
    FfxApiResource r = {};
    r.resource = s.t12;
    r.description.type = FFX_API_RESOURCE_TYPE_TEXTURE2D;
    r.description.format = FfxFormat(s.fmt);
    r.description.width = s.w; r.description.height = s.h; r.description.depth = 1; r.description.mipCount = 1;
    r.description.flags = FFX_API_RESOURCE_FLAGS_NONE;
    r.description.usage = state == FFX_API_RESOURCE_STATE_UNORDERED_ACCESS ? FFX_API_RESOURCE_USAGE_UAV : FFX_API_RESOURCE_USAGE_READ_ONLY;
    r.state = state;
    return r;
}

// the typed format a (possibly typeless) Unity texture's data is copied into
static DXGI_FORMAT Typed(DXGI_FORMAT f)
{
    switch (f)
    {
    case DXGI_FORMAT_R8G8B8A8_TYPELESS: case DXGI_FORMAT_R8G8B8A8_UNORM_SRGB: return DXGI_FORMAT_R8G8B8A8_UNORM;
    case DXGI_FORMAT_B8G8R8A8_TYPELESS: case DXGI_FORMAT_B8G8R8A8_UNORM_SRGB: return DXGI_FORMAT_B8G8R8A8_UNORM;
    case DXGI_FORMAT_R16G16B16A16_TYPELESS: return DXGI_FORMAT_R16G16B16A16_FLOAT;
    case DXGI_FORMAT_R32_TYPELESS: return DXGI_FORMAT_R32_FLOAT;
    case DXGI_FORMAT_R16G16_TYPELESS: return DXGI_FORMAT_R16G16_FLOAT;
    case DXGI_FORMAT_R10G10B10A2_TYPELESS: return DXGI_FORMAT_R10G10B10A2_UNORM;
    default: return f;
    }
}

static DXGI_FORMAT FormatOf(ID3D11Texture2D *t) { D3D11_TEXTURE2D_DESC d; t->GetDesc(&d); return Typed(d.Format); }

typedef HRESULT (WINAPI *PFN_Create12)(IUnknown *, D3D_FEATURE_LEVEL, REFIID, void **);

/* Render thread. dllPath: amd_fidelityfx_dx12.dll. */
EXPORT int OVR_FsrInit(ID3D11Device *dev11, const wchar_t *dllPath)
{
    if (s_dispatch) return 1;
    HMODULE ffx = LoadLibraryW(dllPath);
    if (!ffx) { Err("amd_fidelityfx_dx12.dll not found"); return 0; }
    s_create = (PfnFfxCreateContext)GetProcAddress(ffx, "ffxCreateContext");
    s_destroy = (PfnFfxDestroyContext)GetProcAddress(ffx, "ffxDestroyContext");
    s_dispatch = (PfnFfxDispatch)GetProcAddress(ffx, "ffxDispatch");
    s_query = (PfnFfxQuery)GetProcAddress(ffx, "ffxQuery");
    if (!s_create || !s_dispatch) { Err("FidelityFX entry points missing"); s_dispatch = nullptr; return 0; }

    s_dev11 = dev11;
    HRESULT hr = dev11->QueryInterface(IID_ID3D11Device5, (void **)&s_dev5);
    if (FAILED(hr)) { Err("ID3D11Device5 0x%08lx (needs Windows 10 1703+ / DXVK)", hr); s_dispatch = nullptr; return 0; }
    ID3D11DeviceContext *ctx = nullptr; dev11->GetImmediateContext(&ctx);
    hr = ctx->QueryInterface(IID_ID3D11DeviceContext4, (void **)&s_ctx4); Rel(ctx);
    if (FAILED(hr)) { Err("ID3D11DeviceContext4 0x%08lx", hr); s_dispatch = nullptr; return 0; }

    IDXGIDevice *dxgi = nullptr; IDXGIAdapter *ad = nullptr;
    dev11->QueryInterface(IID_IDXGIDevice, (void **)&dxgi); dxgi->GetAdapter(&ad); Rel(dxgi);
    HMODULE m12 = LoadLibraryW(L"d3d12.dll");
    PFN_Create12 create12 = m12 ? (PFN_Create12)GetProcAddress(m12, "D3D12CreateDevice") : nullptr;
    hr = create12 ? create12(ad, D3D_FEATURE_LEVEL_11_0, IID_ID3D12Device, (void **)&s_dev12) : E_FAIL;
    Rel(ad);
    if (FAILED(hr)) { Err("D3D12CreateDevice 0x%08lx", hr); s_dispatch = nullptr; return 0; }
    D3D12_COMMAND_QUEUE_DESC qd = {}; qd.Type = D3D12_COMMAND_LIST_TYPE_DIRECT;
    hr = s_dev12->CreateCommandQueue(&qd, IID_ID3D12CommandQueue, (void **)&s_queue);
    if (FAILED(hr)) { Err("CreateCommandQueue 0x%08lx", hr); s_dispatch = nullptr; return 0; }

    HANDLE fh = nullptr;
    hr = s_dev5->CreateFence(0, D3D11_FENCE_FLAG_SHARED, IID_ID3D11Fence, (void **)&s_fence11);
    if (SUCCEEDED(hr)) hr = s_fence11->CreateSharedHandle(nullptr, GENERIC_ALL, nullptr, &fh);
    if (SUCCEEDED(hr)) { hr = s_dev12->OpenSharedHandle(fh, IID_ID3D12Fence, (void **)&s_fence12); CloseHandle(fh); }
    if (FAILED(hr)) { Err("shared fence 0x%08lx", hr); s_dispatch = nullptr; return 0; }

    // runtime version (for the log)
    snprintf(s_version, sizeof s_version, "FidelityFX API");
    return 1;
}

EXPORT const char *OVR_FsrVersion() { return s_version; }

static void DestroyEye(Eye &e)
{
    if (e.ctx && s_destroy) s_destroy(&e.ctx, nullptr);
    e.ctx = nullptr;
    FreeShared(e.color); FreeShared(e.depth); FreeShared(e.mv); FreeShared(e.out); FreeShared(e.reactive);
    for (auto &a : e.alloc) Rel(a);
    Rel(e.list);
    e.rw = e.rh = e.ow = e.oh = 0;
}

static bool s_fenceFailed;

static bool WaitFence12(UINT64 v)
{
    UINT64 completed = s_fence12->GetCompletedValue();
    if (completed != UINT64_MAX && completed >= v) return true;
    HANDLE ev = CreateEventW(nullptr, FALSE, FALSE, nullptr);
    bool ok = ev && SUCCEEDED(s_fence12->SetEventOnCompletion(v, ev))
                 && WaitForSingleObject(ev, 2000) == WAIT_OBJECT_0;
    if (ev) CloseHandle(ev);
    completed = s_fence12->GetCompletedValue();
    if (ok && completed != UINT64_MAX && completed >= v) return true;
    // Keep in-flight resources alive and stop dispatches until a safe shutdown.
    s_fenceFailed = true;
    Err("FSR GPU fence did not complete");
    return false;
}

static void Barrier(ID3D12GraphicsCommandList *l, ID3D12Resource *r, D3D12_RESOURCE_STATES from, D3D12_RESOURCE_STATES to)
{
    D3D12_RESOURCE_BARRIER b = {};
    b.Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION; b.Transition.pResource = r;
    b.Transition.Subresource = D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES; b.Transition.StateBefore = from; b.Transition.StateAfter = to;
    l->ResourceBarrier(1, &b);
}

struct FsrParams
{
    float jitterX, jitterY, sharpness, frameTimeMs, cameraNear, cameraFar, fovY;
    int reset, sharpen;
};

/* Render thread: upscales one eye. color/depth/mv at render size (D3D11 textures), output at display size. */
EXPORT int OVR_FsrEvaluate(int eyeIdx, ID3D11Texture2D *color, ID3D11Texture2D *depth, ID3D11Texture2D *mv, ID3D11Texture2D *reactive, ID3D11Texture2D *output,
                           const FsrParams *p)
{
    if (s_fenceFailed || !s_dispatch || eyeIdx < 0 || eyeIdx > 1) return 0;
    Eye &e = s_eye[eyeIdx];
    D3D11_TEXTURE2D_DESC cd, od; color->GetDesc(&cd); output->GetDesc(&od);
    uint32_t flags = FFX_UPSCALE_ENABLE_DEPTH_INVERTED | FFX_UPSCALE_ENABLE_AUTO_EXPOSURE | FFX_UPSCALE_ENABLE_NON_LINEAR_COLORSPACE;
    bool recreate = !e.ctx || e.rw != cd.Width || e.rh != cd.Height || e.ow != od.Width || e.oh != od.Height || e.flags != flags;
    if (recreate)
    {
        if (!WaitFence12(s_fenceValue)) return 0;
        DestroyEye(e);
        ffxCreateBackendDX12Desc be = {};
        be.header.type = FFX_API_CREATE_CONTEXT_DESC_TYPE_BACKEND_DX12; be.device = s_dev12;
        ffxCreateContextDescUpscale cdsc = {};
        cdsc.header.type = FFX_API_CREATE_CONTEXT_DESC_TYPE_UPSCALE; cdsc.header.pNext = &be.header;
        cdsc.flags = flags;
        cdsc.maxRenderSize.width = cd.Width; cdsc.maxRenderSize.height = cd.Height;
        cdsc.maxUpscaleSize.width = od.Width; cdsc.maxUpscaleSize.height = od.Height;
        ffxReturnCode_t rc = s_create(&e.ctx, &cdsc.header, nullptr);
        if (rc != FFX_API_RETURN_OK) { Err("ffxCreateContext(upscale) failed %u", rc); e.ctx = nullptr; return 0; }
        for (auto &a : e.alloc)
            if (FAILED(s_dev12->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT, IID_ID3D12CommandAllocator, (void **)&a))) { Err("CreateCommandAllocator"); return 0; }
        if (FAILED(s_dev12->CreateCommandList(0, D3D12_COMMAND_LIST_TYPE_DIRECT, e.alloc[0], nullptr, IID_ID3D12GraphicsCommandList, (void **)&e.list))) { Err("CreateCommandList"); return 0; }
        e.list->Close();
        e.rw = cd.Width; e.rh = cd.Height; e.ow = od.Width; e.oh = od.Height; e.flags = flags;
    }
    if (!MakeShared(e.color, cd.Width, cd.Height, FormatOf(color), false)) return 0;
    if (!MakeShared(e.depth, cd.Width, cd.Height, FormatOf(depth), false)) return 0;
    if (!MakeShared(e.mv, cd.Width, cd.Height, FormatOf(mv), false)) return 0;
    if (!MakeShared(e.out, od.Width, od.Height, FormatOf(output), true)) return 0;
    bool hasReactive = reactive && MakeShared(e.reactive, cd.Width, cd.Height, DXGI_FORMAT_R8_UNORM, false);

    // D3D11: inputs into the shared textures, then hand over to the D3D12 queue
    s_ctx4->CopyResource(e.color.t11, color);
    s_ctx4->CopyResource(e.depth.t11, depth);
    s_ctx4->CopyResource(e.mv.t11, mv);
    if (hasReactive) s_ctx4->CopyResource(e.reactive.t11, reactive);
    UINT64 ready = ++s_fenceValue;
    s_ctx4->Signal(s_fence11, ready);
    s_ctx4->Flush();

    // D3D12: FSR
    int ai = e.allocIdx = (e.allocIdx + 1) % 3;
    if (!WaitFence12(e.allocFence[ai])) return 0;
    e.alloc[ai]->Reset();
    e.list->Reset(e.alloc[ai], nullptr);
    const D3D12_RESOURCE_STATES SRV = D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE;
    Barrier(e.list, e.color.t12, D3D12_RESOURCE_STATE_COMMON, SRV);
    Barrier(e.list, e.depth.t12, D3D12_RESOURCE_STATE_COMMON, SRV);
    Barrier(e.list, e.mv.t12, D3D12_RESOURCE_STATE_COMMON, SRV);
    if (hasReactive) Barrier(e.list, e.reactive.t12, D3D12_RESOURCE_STATE_COMMON, SRV);
    Barrier(e.list, e.out.t12, D3D12_RESOURCE_STATE_COMMON, D3D12_RESOURCE_STATE_UNORDERED_ACCESS);

    ffxDispatchDescUpscale d = {};
    d.header.type = FFX_API_DISPATCH_DESC_TYPE_UPSCALE;
    d.commandList = e.list;
    d.color = Res(e.color, FFX_API_RESOURCE_STATE_COMPUTE_READ);
    d.depth = Res(e.depth, FFX_API_RESOURCE_STATE_COMPUTE_READ);
    d.motionVectors = Res(e.mv, FFX_API_RESOURCE_STATE_COMPUTE_READ);
    d.output = Res(e.out, FFX_API_RESOURCE_STATE_UNORDERED_ACCESS);
    if (hasReactive) d.reactive = Res(e.reactive, FFX_API_RESOURCE_STATE_COMPUTE_READ);
    d.jitterOffset.x = p->jitterX; d.jitterOffset.y = p->jitterY;
    d.motionVectorScale.x = 1.0f; d.motionVectorScale.y = 1.0f;   // already pixels, current -> previous
    d.renderSize.width = cd.Width; d.renderSize.height = cd.Height;
    d.upscaleSize.width = od.Width; d.upscaleSize.height = od.Height;
    d.enableSharpening = p->sharpen != 0; d.sharpness = p->sharpness;
    d.frameTimeDelta = p->frameTimeMs; d.preExposure = 1.0f;
    d.reset = p->reset != 0;
    d.cameraNear = p->cameraNear; d.cameraFar = p->cameraFar; d.cameraFovAngleVertical = p->fovY;
    d.viewSpaceToMetersFactor = 1.0f;
    d.flags = 0;
    ffxReturnCode_t rc = s_dispatch(&e.ctx, &d.header);

    Barrier(e.list, e.color.t12, SRV, D3D12_RESOURCE_STATE_COMMON);
    Barrier(e.list, e.depth.t12, SRV, D3D12_RESOURCE_STATE_COMMON);
    Barrier(e.list, e.mv.t12, SRV, D3D12_RESOURCE_STATE_COMMON);
    if (hasReactive) Barrier(e.list, e.reactive.t12, SRV, D3D12_RESOURCE_STATE_COMMON);
    Barrier(e.list, e.out.t12, D3D12_RESOURCE_STATE_UNORDERED_ACCESS, D3D12_RESOURCE_STATE_COMMON);
    e.list->Close();
    s_queue->Wait(s_fence12, ready);
    ID3D12CommandList *lists[] = { e.list };
    s_queue->ExecuteCommandLists(1, lists);
    UINT64 done = ++s_fenceValue;
    s_queue->Signal(s_fence12, done);
    e.allocFence[ai] = done;

    // D3D11: wait for FSR (GPU-side), then the result into the eye image
    s_ctx4->Wait(s_fence11, done);
    s_ctx4->CopyResource(output, e.out.t11);
    if (rc != FFX_API_RETURN_OK) { Err("ffxDispatch(upscale) failed %u", rc); return 0; }
    return 1;
}

EXPORT void OVR_FsrShutdown()
{
    if (s_fence12 && !WaitFence12(s_fenceValue)) return;
    s_fenceFailed = false;
    for (auto &e : s_eye) DestroyEye(e);
}
