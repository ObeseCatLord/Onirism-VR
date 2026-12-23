/* Native helpers for OnirismVR (built with MinGW-w64; works under Proton and on Windows).
 *
 * NVIDIA's NGX core (_nvngx.dll) looks up the module that called its init entry points (from the return address) to
 * find the application's folder; calls made from Mono's JIT code have no module, which crashes NGX. These thunks make
 * the calls from inside this DLL. Sibling-call optimisation is disabled so the return address really is in here. */
#include <stdint.h>
#include <wchar.h>
#include <stdio.h>

#define EXPORT __declspec(dllexport)
#define NO_TAIL __attribute__((noinline, optimize("no-optimize-sibling-calls")))

typedef uint32_t (*Fn5)(uint64_t, const wchar_t *, void *, int32_t, const void *);
typedef uint32_t (*Fn5b)(uint64_t, const wchar_t *, void *, const void *, int32_t);
typedef uint32_t (*Fn7)(const char *, int32_t, const char *, const wchar_t *, void *, const void *, int32_t);

static volatile uint32_t g_last;

/* NVSDK_NGX_D3D11_Init_Ext(appId, dataPath, device, sdkVersion, featureInfo) */
EXPORT NO_TAIL uint32_t OVR_NgxInitExt(void *fn, uint64_t appId, const wchar_t *path, void *device, int32_t version, const void *info)
{
    uint32_t r = ((Fn5)fn)(appId, path, device, version, info);
    g_last = r;
    return r;
}

/* NVSDK_NGX_D3D11_Init(appId, dataPath, device, featureInfo, sdkVersion) */
EXPORT NO_TAIL uint32_t OVR_NgxInit(void *fn, uint64_t appId, const wchar_t *path, void *device, const void *info, int32_t version)
{
    uint32_t r = ((Fn5b)fn)(appId, path, device, info, version);
    g_last = r;
    return r;
}

/* NVSDK_NGX_D3D11_Init_ProjectID(projectId, engineType, engineVersion, dataPath, device, featureInfo, sdkVersion) */
EXPORT NO_TAIL uint32_t OVR_NgxInitProject(void *fn, const char *project, int32_t engine, const char *engineVersion,
                                          const wchar_t *path, void *device, const void *info, int32_t version)
{
    uint32_t r = ((Fn7)fn)(project, engine, engineVersion, path, device, info, version);
    g_last = r;
    return r;
}

EXPORT uint32_t OVR_NativeVersion(void) { return 1; }

/* ------------------------------------------------------------------------------------------------------------------
 * Camera motion vectors for DLSS. Unity's built-in motion vectors are wrong when one camera renders both eyes with
 * custom per-eye projections (its "previous" matrix is the camera's flat-screen projection), so each eye's camera motion
 * is computed here from its depth and its exact current and previous view-projection: for every pixel the world point is
 * reprojected into the previous frame; the output is the pixel offset to that previous position (what DLSS expects with
 * MV.Scale = 1). Compute shader compiled at runtime with D3DCompile (d3dcompiler_47, present on Windows and in Proton).
 * Runs on Unity's render thread; the compute-stage state it touches is saved and restored. */
#define COBJMACROS
#include <windows.h>
#include <d3d11.h>
#include <d3dcompiler.h>

static const char g_motionHlsl[] =
"Texture2D<float> Depth : register(t0);\n"
"Texture2D<float2> UnityMotion : register(t1);\n"
"RWTexture2D<float2> Motion : register(u0);\n"
"cbuffer C : register(b0) { float4x4 CurToPrev; float4x4 CurToPrevUnity; float4 Size; float4 Opt; };\n"
"[numthreads(8, 8, 1)]\n"
"void main(uint3 tid : SV_DispatchThreadID) {\n"
"  if (tid.x >= (uint)Size.x || tid.y >= (uint)Size.y) return;\n"
"  float depthValue = Depth.Load(int3(tid.xy, 0));\n"
   /* via int: Wine's HLSL compiler (vkd3d-shader) turns a uint -> float conversion into a bit cast */
"  int2 ipix = int2(tid.xy);\n"
"  float pixX = (float)ipix.x + 0.5;\n"
"  float pixY = (float)ipix.y + 0.5;\n"
"  float4 ndc = float4(pixX * Size.z * 2.0 - 1.0, 1.0 - pixY * Size.w * 2.0, depthValue, 1.0);\n"
"  float4 pa = mul(CurToPrev, ndc);\n"
"  float wa = abs(pa.w) > 1e-6 ? pa.w : 1e-6;\n"
"  float2 cam = float2((pa.x / wa * 0.5 + 0.5) * Size.x - pixX, (0.5 - pa.y / wa * 0.5) * Size.y - pixY);\n"
"  float2 result = cam;\n"
"  if (Opt.x > 0.5) {\n"
     /* Unity's motion (current - previous, UV) as a pixel offset to the previous position, minus Unity's own camera
        term (its previous matrix): what is left is the object's own motion */
"    float2 um = UnityMotion.Load(int3(tid.xy, 0));\n"
"    float2 u = float2(-um.x * Size.x, Opt.y * um.y * Size.y);\n"
"    float4 pb = mul(CurToPrevUnity, ndc);\n"
"    float wb = abs(pb.w) > 1e-6 ? pb.w : 1e-6;\n"
"    float2 camU = float2((pb.x / wb * 0.5 + 0.5) * Size.x - pixX, (0.5 - pb.y / wb * 0.5) * Size.y - pixY);\n"
"    float2 obj = u - camU;\n"
"    if (dot(obj, obj) < Opt.z * Opt.z) obj = float2(0.0, 0.0);\n"
"    result = cam + obj;\n"
"    if (Opt.w > 0.5) result = obj;\n"
"    if (Opt.w > 1.5) result = camU;\n"
"    if (Opt.w > 2.5) result = u;\n"
"    if (Opt.w > 3.5) result = Size.zw * 10000.0;\n"
"    if (Opt.w > 4.5) result = float2(pixX, pixY) * 0.1;\n"
"  }\n"
"  Motion[tid.xy] = result;\n"
"}\n";

typedef HRESULT (WINAPI *PFN_Compile)(LPCVOID, SIZE_T, LPCSTR, const D3D_SHADER_MACRO *, ID3DInclude *, LPCSTR, LPCSTR, UINT, UINT, ID3DBlob **, ID3DBlob **);

static ID3D11Device *g_dev;
static ID3D11ComputeShader *g_cs;
static ID3D11Buffer *g_cb;
static char g_err[512];

EXPORT const char *OVR_LastError(void) { return g_err; }

EXPORT void OVR_MotionFlush(void);

EXPORT int OVR_MotionInit(ID3D11Device *dev)
{
    if (g_cs && g_dev == dev) return 1;
    OVR_MotionFlush();   /* views of another device's textures */
    g_dev = dev;
    HMODULE comp = LoadLibraryW(L"d3dcompiler_47.dll");
    if (!comp) { lstrcpynA(g_err, "d3dcompiler_47.dll not found", sizeof g_err); return 0; }
    PFN_Compile compile = (PFN_Compile)GetProcAddress(comp, "D3DCompile");
    if (!compile) { lstrcpynA(g_err, "D3DCompile missing", sizeof g_err); return 0; }
    ID3DBlob *code = NULL, *errors = NULL;
    HRESULT hr = compile(g_motionHlsl, sizeof g_motionHlsl - 1, "OnirismVR_Motion", NULL, NULL, "main", "cs_5_0", D3DCOMPILE_OPTIMIZATION_LEVEL3, 0, &code, &errors);
    if (FAILED(hr))
    {
        if (errors) { lstrcpynA(g_err, (const char *)ID3D10Blob_GetBufferPointer(errors), sizeof g_err); ID3D10Blob_Release(errors); }
        else wsprintfA(g_err, "D3DCompile failed 0x%08lx", hr);
        return 0;
    }
    if (errors) ID3D10Blob_Release(errors);
    hr = ID3D11Device_CreateComputeShader(dev, ID3D10Blob_GetBufferPointer(code), ID3D10Blob_GetBufferSize(code), NULL, &g_cs);
    ID3D10Blob_Release(code);
    if (FAILED(hr)) { wsprintfA(g_err, "CreateComputeShader 0x%08lx", hr); return 0; }
    D3D11_BUFFER_DESC bd = { 160, D3D11_USAGE_DEFAULT, D3D11_BIND_CONSTANT_BUFFER, 0, 0, 0 };
    hr = ID3D11Device_CreateBuffer(dev, &bd, NULL, &g_cb);
    if (FAILED(hr)) { wsprintfA(g_err, "CreateBuffer 0x%08lx", hr); return 0; }
    return 1;
}

/* Views of the textures a dispatch reads and writes, made once per texture (two eyes x three textures every frame was a
 * view object, and under DXVK a Vulkan image view, created and destroyed each time). A cached view keeps its texture
 * alive, so a texture pointer can't be reused while it is cached; the least recently used entry makes room, and
 * OVR_MotionFlush (render thread) drops them all when the textures are replaced. */
#define VIEW_CACHE 24   /* motion (2 eyes x 3) + flip copy (2 sources + the swapchains' images) */
typedef struct { ID3D11Resource *res; int uav; DXGI_FORMAT fmt; IUnknown *view; unsigned age; } ViewEntry;
static ViewEntry g_views[VIEW_CACHE];
static unsigned g_viewClock;

static void *CachedView(ID3D11Resource *res, int uav, DXGI_FORMAT fmt, HRESULT *hr)
{
    int i, victim = -1;
    for (i = 0; i < VIEW_CACHE; i++)
        if (g_views[i].view && g_views[i].res == res && g_views[i].uav == uav && g_views[i].fmt == fmt)
        { g_views[i].age = ++g_viewClock; *hr = S_OK; return g_views[i].view; }
    for (i = 0; i < VIEW_CACHE && victim < 0; i++) if (!g_views[i].view) victim = i;
    if (victim < 0) { victim = 0; for (i = 1; i < VIEW_CACHE; i++) if (g_views[i].age < g_views[victim].age) victim = i; }
    void *view = NULL;
    if (uav == 2)
    {
        D3D11_RENDER_TARGET_VIEW_DESC d; ZeroMemory(&d, sizeof d);
        d.Format = fmt; d.ViewDimension = D3D11_RTV_DIMENSION_TEXTURE2D;
        *hr = ID3D11Device_CreateRenderTargetView(g_dev, res, &d, (ID3D11RenderTargetView **)&view);
    }
    else if (uav)
    {
        D3D11_UNORDERED_ACCESS_VIEW_DESC d; ZeroMemory(&d, sizeof d);
        d.Format = fmt; d.ViewDimension = D3D11_UAV_DIMENSION_TEXTURE2D;
        *hr = ID3D11Device_CreateUnorderedAccessView(g_dev, res, &d, (ID3D11UnorderedAccessView **)&view);
    }
    else
    {
        D3D11_SHADER_RESOURCE_VIEW_DESC d; ZeroMemory(&d, sizeof d);
        d.Format = fmt; d.ViewDimension = D3D11_SRV_DIMENSION_TEXTURE2D; d.Texture2D.MipLevels = 1;
        *hr = ID3D11Device_CreateShaderResourceView(g_dev, res, &d, (ID3D11ShaderResourceView **)&view);
    }
    if (FAILED(*hr)) return NULL;
    if (g_views[victim].view) IUnknown_Release(g_views[victim].view);
    g_views[victim].res = res; g_views[victim].uav = uav; g_views[victim].fmt = fmt;
    g_views[victim].view = (IUnknown *)view; g_views[victim].age = ++g_viewClock;
    return view;
}

/* Render thread: releases the cached views (and with them the textures they keep alive). */
EXPORT void OVR_MotionFlush(void)
{
    for (int i = 0; i < VIEW_CACHE; i++) { if (g_views[i].view) IUnknown_Release(g_views[i].view); g_views[i].view = NULL; g_views[i].res = NULL; }
}

/* ---- flip copy: the eye image into a swapchain image, upside down, in one draw. Unity's render textures are bottom-up,
 * OpenXR's images top-down: this replaces a flip blit into an extra texture plus a CopyResource per eye. */
static const char g_flipVs[] =
"float4 main(uint id : SV_VertexID) : SV_Position {\n"
"  float2 uv = float2((id << 1) & 2, id & 2);\n"
"  return float4(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0, 0.0, 1.0);\n"
"}\n";
static const char g_flipPs[] =
"Texture2D<float4> Src : register(t0);\n"
"float4 main(float4 pos : SV_Position) : SV_Target {\n"
"  uint w, h; Src.GetDimensions(w, h);\n"
"  int2 p = int2(pos.xy);\n"
"  return Src.Load(int3(p.x, (int)h - 1 - p.y, 0));\n"
"}\n";
static ID3D11VertexShader *g_flipVsObj; static ID3D11PixelShader *g_flipPsObj; static ID3D11RasterizerState *g_flipRs;

static int Compile(PFN_Compile compile, const char *src, size_t len, const char *profile, ID3DBlob **code)
{
    ID3DBlob *errors = NULL;
    HRESULT hr = compile(src, len, "OnirismVR_Flip", NULL, NULL, "main", profile, D3DCOMPILE_OPTIMIZATION_LEVEL3, 0, code, &errors);
    if (FAILED(hr))
    {
        if (errors) { lstrcpynA(g_err, (const char *)ID3D10Blob_GetBufferPointer(errors), sizeof g_err); ID3D10Blob_Release(errors); }
        else wsprintfA(g_err, "D3DCompile %s failed 0x%08lx", profile, hr);
        return 0;
    }
    if (errors) ID3D10Blob_Release(errors);
    return 1;
}

EXPORT int OVR_FlipInit(ID3D11Device *dev)
{
    if (g_flipPsObj) return 1;
    if (!g_dev) g_dev = dev;
    HMODULE comp = LoadLibraryW(L"d3dcompiler_47.dll");
    if (!comp) { lstrcpynA(g_err, "d3dcompiler_47.dll not found", sizeof g_err); return 0; }
    PFN_Compile compile = (PFN_Compile)GetProcAddress(comp, "D3DCompile");
    if (!compile) { lstrcpynA(g_err, "D3DCompile missing", sizeof g_err); return 0; }
    ID3DBlob *vs = NULL, *ps = NULL;
    if (!Compile(compile, g_flipVs, sizeof g_flipVs - 1, "vs_5_0", &vs)) return 0;
    if (!Compile(compile, g_flipPs, sizeof g_flipPs - 1, "ps_5_0", &ps)) { ID3D10Blob_Release(vs); return 0; }
    HRESULT hr = ID3D11Device_CreateVertexShader(dev, ID3D10Blob_GetBufferPointer(vs), ID3D10Blob_GetBufferSize(vs), NULL, &g_flipVsObj);
    if (SUCCEEDED(hr)) hr = ID3D11Device_CreatePixelShader(dev, ID3D10Blob_GetBufferPointer(ps), ID3D10Blob_GetBufferSize(ps), NULL, &g_flipPsObj);
    ID3D10Blob_Release(vs); ID3D10Blob_Release(ps);
    if (FAILED(hr)) { wsprintfA(g_err, "flip shaders 0x%08lx", hr); return 0; }
    D3D11_RASTERIZER_DESC rd; ZeroMemory(&rd, sizeof rd);
    rd.FillMode = D3D11_FILL_SOLID; rd.CullMode = D3D11_CULL_NONE; rd.DepthClipEnable = TRUE;
    hr = ID3D11Device_CreateRasterizerState(dev, &rd, &g_flipRs);
    if (FAILED(hr)) { wsprintfA(g_err, "flip rasterizer 0x%08lx", hr); return 0; }
    return 1;
}

/* a typeless texture gets the typed view of its family (sRGB if asked), a typed one keeps its own format */
static DXGI_FORMAT Typed(DXGI_FORMAT f, int srgb)
{
    if (f == DXGI_FORMAT_R8G8B8A8_TYPELESS) return srgb ? DXGI_FORMAT_R8G8B8A8_UNORM_SRGB : DXGI_FORMAT_R8G8B8A8_UNORM;
    if (f == DXGI_FORMAT_B8G8R8A8_TYPELESS) return srgb ? DXGI_FORMAT_B8G8R8A8_UNORM_SRGB : DXGI_FORMAT_B8G8R8A8_UNORM;
    return f;
}
static int IsSrgb(DXGI_FORMAT f) { return f == DXGI_FORMAT_R8G8B8A8_UNORM_SRGB || f == DXGI_FORMAT_B8G8R8A8_UNORM_SRGB; }

/* Render thread. Both views use the same colour space (sRGB both ways, or raw both ways), so the copy is bit-exact
 * apart from the flip. The pipeline state it touches is put back afterwards. */
EXPORT int OVR_FlipCopy(ID3D11Texture2D *dst, ID3D11Texture2D *src)
{
    if (!g_flipPsObj || !dst || !src) return 0;
    D3D11_TEXTURE2D_DESC dd, sd;
    ID3D11Texture2D_GetDesc(dst, &dd); ID3D11Texture2D_GetDesc(src, &sd);
    if (dd.SampleDesc.Count > 1 || sd.SampleDesc.Count > 1) return 0;
    DXGI_FORMAT rtvFmt = Typed(dd.Format, 1);
    DXGI_FORMAT srvFmt = Typed(sd.Format, IsSrgb(rtvFmt));
    if (IsSrgb(rtvFmt) != IsSrgb(srvFmt)) { lstrcpynA(g_err, "flip copy: source and swapchain differ in colour space", sizeof g_err); return 0; }
    HRESULT hr;
    ID3D11RenderTargetView *rtv = (ID3D11RenderTargetView *)CachedView((ID3D11Resource *)dst, 2, rtvFmt, &hr);
    if (!rtv) { wsprintfA(g_err, "flip RTV 0x%08lx", hr); return 0; }
    ID3D11ShaderResourceView *srv = (ID3D11ShaderResourceView *)CachedView((ID3D11Resource *)src, 0, srvFmt, &hr);
    if (!srv) { wsprintfA(g_err, "flip SRV 0x%08lx", hr); return 0; }
    ID3D11DeviceContext *c = NULL; ID3D11Device_GetImmediateContext(g_dev, &c);
    if (!c) return 0;

    /* save */
    ID3D11RenderTargetView *oRtv[D3D11_SIMULTANEOUS_RENDER_TARGET_COUNT] = {0}; ID3D11DepthStencilView *oDsv = NULL;
    ID3D11DeviceContext_OMGetRenderTargets(c, D3D11_SIMULTANEOUS_RENDER_TARGET_COUNT, oRtv, &oDsv);
    UINT nvp = D3D11_VIEWPORT_AND_SCISSORRECT_OBJECT_COUNT_PER_PIPELINE; D3D11_VIEWPORT oVp[D3D11_VIEWPORT_AND_SCISSORRECT_OBJECT_COUNT_PER_PIPELINE];
    ID3D11DeviceContext_RSGetViewports(c, &nvp, oVp);
    ID3D11RasterizerState *oRs = NULL; ID3D11DeviceContext_RSGetState(c, &oRs);
    ID3D11BlendState *oBs = NULL; FLOAT oBf[4]; UINT oMask; ID3D11DeviceContext_OMGetBlendState(c, &oBs, oBf, &oMask);
    ID3D11DepthStencilState *oDs = NULL; UINT oRef; ID3D11DeviceContext_OMGetDepthStencilState(c, &oDs, &oRef);
    ID3D11VertexShader *oVs = NULL; ID3D11PixelShader *oPs = NULL; ID3D11GeometryShader *oGs = NULL;
    ID3D11DeviceContext_VSGetShader(c, &oVs, NULL, NULL); ID3D11DeviceContext_PSGetShader(c, &oPs, NULL, NULL); ID3D11DeviceContext_GSGetShader(c, &oGs, NULL, NULL);
    ID3D11HullShader *oHs = NULL; ID3D11DomainShader *oDsh = NULL;
    ID3D11DeviceContext_HSGetShader(c, &oHs, NULL, NULL); ID3D11DeviceContext_DSGetShader(c, &oDsh, NULL, NULL);
    ID3D11ShaderResourceView *oSrv = NULL; ID3D11DeviceContext_PSGetShaderResources(c, 0, 1, &oSrv);
    ID3D11InputLayout *oIl = NULL; ID3D11DeviceContext_IAGetInputLayout(c, &oIl);
    D3D11_PRIMITIVE_TOPOLOGY oTopo; ID3D11DeviceContext_IAGetPrimitiveTopology(c, &oTopo);

    /* draw: one triangle over the swapchain image */
    D3D11_VIEWPORT vp = { 0, 0, (FLOAT)dd.Width, (FLOAT)dd.Height, 0, 1 };
    ID3D11DeviceContext_OMSetRenderTargets(c, 1, &rtv, NULL);
    ID3D11DeviceContext_RSSetViewports(c, 1, &vp);
    ID3D11DeviceContext_RSSetState(c, g_flipRs);
    ID3D11DeviceContext_OMSetBlendState(c, NULL, NULL, 0xffffffff);
    ID3D11DeviceContext_OMSetDepthStencilState(c, NULL, 0);
    ID3D11DeviceContext_IASetInputLayout(c, NULL);
    ID3D11DeviceContext_IASetPrimitiveTopology(c, D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
    ID3D11DeviceContext_VSSetShader(c, g_flipVsObj, NULL, 0); ID3D11DeviceContext_PSSetShader(c, g_flipPsObj, NULL, 0);
    ID3D11DeviceContext_GSSetShader(c, NULL, NULL, 0); ID3D11DeviceContext_HSSetShader(c, NULL, NULL, 0); ID3D11DeviceContext_DSSetShader(c, NULL, NULL, 0);
    ID3D11DeviceContext_PSSetShaderResources(c, 0, 1, &srv);
    ID3D11DeviceContext_Draw(c, 3, 0);
    ID3D11ShaderResourceView *none = NULL; ID3D11DeviceContext_PSSetShaderResources(c, 0, 1, &none);

    /* restore */
    ID3D11DeviceContext_OMSetRenderTargets(c, D3D11_SIMULTANEOUS_RENDER_TARGET_COUNT, oRtv, oDsv);
    ID3D11DeviceContext_RSSetViewports(c, nvp, oVp);
    ID3D11DeviceContext_RSSetState(c, oRs);
    ID3D11DeviceContext_OMSetBlendState(c, oBs, oBf, oMask);
    ID3D11DeviceContext_OMSetDepthStencilState(c, oDs, oRef);
    ID3D11DeviceContext_VSSetShader(c, oVs, NULL, 0); ID3D11DeviceContext_PSSetShader(c, oPs, NULL, 0); ID3D11DeviceContext_GSSetShader(c, oGs, NULL, 0);
    ID3D11DeviceContext_HSSetShader(c, oHs, NULL, 0); ID3D11DeviceContext_DSSetShader(c, oDsh, NULL, 0);
    ID3D11DeviceContext_PSSetShaderResources(c, 0, 1, &oSrv);
    ID3D11DeviceContext_IASetInputLayout(c, oIl);
    ID3D11DeviceContext_IASetPrimitiveTopology(c, oTopo);
    for (int i = 0; i < D3D11_SIMULTANEOUS_RENDER_TARGET_COUNT; i++) if (oRtv[i]) ID3D11RenderTargetView_Release(oRtv[i]);
    if (oDsv) ID3D11DepthStencilView_Release(oDsv);
    if (oRs) ID3D11RasterizerState_Release(oRs);
    if (oBs) ID3D11BlendState_Release(oBs);
    if (oDs) ID3D11DepthStencilState_Release(oDs);
    if (oVs) ID3D11VertexShader_Release(oVs);
    if (oPs) ID3D11PixelShader_Release(oPs);
    if (oGs) ID3D11GeometryShader_Release(oGs);
    if (oHs) ID3D11HullShader_Release(oHs);
    if (oDsh) ID3D11DomainShader_Release(oDsh);
    if (oSrv) ID3D11ShaderResourceView_Release(oSrv);
    if (oIl) ID3D11InputLayout_Release(oIl);
    ID3D11DeviceContext_Release(c);
    return 1;
}

/* depth: R32 texture (typeless or float) with the eye's depth; motion: R16G16 float texture with UAV binding.
 * curToPrev: row-major 4x4 taking this frame's NDC (D3D, y down = row 0 at top... see shader) to the previous frame's clip. */
/* unityMotion: Unity's motion vectors (may be NULL); opt: [useUnity, unityYSign, deadzone px, debug objectOnly] */
EXPORT int OVR_MotionDispatch2(ID3D11Texture2D *depth, ID3D11Texture2D *unityMotion, ID3D11Texture2D *motion, const float *curToPrev, const float *curToPrevUnity, const float *opt, int w, int h);
EXPORT int OVR_MotionDispatch(ID3D11Texture2D *depth, ID3D11Texture2D *motion, const float *curToPrev, int w, int h)
{
    float o[4] = { 0, 1, 0, 0 };
    return OVR_MotionDispatch2(depth, NULL, motion, curToPrev, curToPrev, o, w, h);
}

EXPORT int OVR_MotionDispatch2(ID3D11Texture2D *depth, ID3D11Texture2D *unityMotion, ID3D11Texture2D *motion, const float *curToPrev, const float *curToPrevUnity, const float *opt, int w, int h)
{
    if (!g_cs) return 0;
    HRESULT hr;
    ID3D11ShaderResourceView *srv = (ID3D11ShaderResourceView *)CachedView((ID3D11Resource *)depth, 0, DXGI_FORMAT_R32_FLOAT, &hr);
    if (!srv) { wsprintfA(g_err, "depth SRV 0x%08lx", hr); return 0; }
    ID3D11ShaderResourceView *usrv = NULL;
    if (unityMotion)
    {
        usrv = (ID3D11ShaderResourceView *)CachedView((ID3D11Resource *)unityMotion, 0, DXGI_FORMAT_R16G16_FLOAT, &hr);
        if (!usrv) wsprintfA(g_err, "unity motion SRV 0x%08lx", hr);
    }
    ID3D11UnorderedAccessView *uav = (ID3D11UnorderedAccessView *)CachedView((ID3D11Resource *)motion, 1, DXGI_FORMAT_R16G16_FLOAT, &hr);
    if (!uav) { wsprintfA(g_err, "motion UAV 0x%08lx", hr); return 0; }
    ID3D11DeviceContext *ctx = NULL;
    ID3D11Device_GetImmediateContext(g_dev, &ctx);

    /* constants: matrix transposed for HLSL's column-major default, then size and 1/size */
    float cb[40];
    for (int r = 0; r < 4; r++) for (int c = 0; c < 4; c++) { cb[c * 4 + r] = curToPrev[r * 4 + c]; cb[16 + c * 4 + r] = curToPrevUnity[r * 4 + c]; }
    cb[32] = (float)w; cb[33] = (float)h; cb[34] = 1.0f / w; cb[35] = 1.0f / h;
    cb[36] = usrv ? opt[0] : 0.0f; cb[37] = opt[1]; cb[38] = opt[2]; cb[39] = opt[3];
    ID3D11DeviceContext_UpdateSubresource(ctx, (ID3D11Resource *)g_cb, 0, NULL, cb, 0, 0);

    /* save the compute state we touch */
    ID3D11ComputeShader *oldCs = NULL; ID3D11ClassInstance *oldInst[8]; UINT oldInstN = 8;
    ID3D11ShaderResourceView *oldSrv[2] = { NULL, NULL }; ID3D11UnorderedAccessView *oldUav = NULL; ID3D11Buffer *oldCb = NULL;
    ID3D11DeviceContext_CSGetShader(ctx, &oldCs, oldInst, &oldInstN);
    ID3D11DeviceContext_CSGetShaderResources(ctx, 0, 2, oldSrv);
    ID3D11DeviceContext_CSGetUnorderedAccessViews(ctx, 0, 1, &oldUav);
    ID3D11DeviceContext_CSGetConstantBuffers(ctx, 0, 1, &oldCb);

    ID3D11DeviceContext_CSSetShader(ctx, g_cs, NULL, 0);
    ID3D11ShaderResourceView *srvs[2] = { srv, usrv };
    ID3D11DeviceContext_CSSetShaderResources(ctx, 0, 2, srvs);
    ID3D11DeviceContext_CSSetUnorderedAccessViews(ctx, 0, 1, &uav, NULL);
    ID3D11DeviceContext_CSSetConstantBuffers(ctx, 0, 1, &g_cb);
    ID3D11DeviceContext_Dispatch(ctx, (w + 7) / 8, (h + 7) / 8, 1);

    ID3D11ShaderResourceView *nullSrv[2] = { NULL, NULL }; ID3D11UnorderedAccessView *nullUav = NULL;
    ID3D11DeviceContext_CSSetShaderResources(ctx, 0, 2, nullSrv);
    ID3D11DeviceContext_CSSetUnorderedAccessViews(ctx, 0, 1, &nullUav, NULL);
    ID3D11DeviceContext_CSSetShader(ctx, oldCs, oldInstN ? oldInst : NULL, oldInstN);
    ID3D11DeviceContext_CSSetShaderResources(ctx, 0, 2, oldSrv);
    ID3D11DeviceContext_CSSetUnorderedAccessViews(ctx, 0, 1, &oldUav, NULL);
    ID3D11DeviceContext_CSSetConstantBuffers(ctx, 0, 1, &oldCb);
    if (oldCs) ID3D11ComputeShader_Release(oldCs);
    for (UINT i = 0; i < oldInstN; i++) if (oldInst[i]) ID3D11ClassInstance_Release(oldInst[i]);
    for (int i = 0; i < 2; i++) if (oldSrv[i]) ID3D11ShaderResourceView_Release(oldSrv[i]);
    if (oldUav) ID3D11UnorderedAccessView_Release(oldUav);
    if (oldCb) ID3D11Buffer_Release(oldCb);

    ID3D11DeviceContext_Release(ctx);   /* the views stay cached */
    return 1;
}

/* ---------------------------------------------------------------- frame timing (render thread + GPU)
 * Two render events bracket the frame's rendering: the render thread's time between them, and the GPU's (D3D11
 * timestamp queries, read back a few frames later without stalling). */
#define TQ 6
static struct { ID3D11Query *disj, *t0, *t1; int pending; } g_tq[TQ];
static ID3D11Device *g_tdev; static ID3D11DeviceContext *g_tctx;
static int g_tqi; static LARGE_INTEGER g_tc0, g_tfreq;
static double g_gpuSum, g_gpuMax, g_rtSum; static int g_gpuN, g_rtN; static volatile LONG g_counter;

EXPORT int OVR_TimingInit(ID3D11Device *dev)
{
    if (g_tdev) return 1;
    D3D11_QUERY_DESC dj = { D3D11_QUERY_TIMESTAMP_DISJOINT, 0 }, ts = { D3D11_QUERY_TIMESTAMP, 0 };
    for (int i = 0; i < TQ; i++)
        if (FAILED(dev->lpVtbl->CreateQuery(dev, &dj, &g_tq[i].disj)) || FAILED(dev->lpVtbl->CreateQuery(dev, &ts, &g_tq[i].t0)) ||
            FAILED(dev->lpVtbl->CreateQuery(dev, &ts, &g_tq[i].t1))) return 0;
    dev->lpVtbl->AddRef(dev); g_tdev = dev;
    dev->lpVtbl->GetImmediateContext(dev, &g_tctx);
    QueryPerformanceFrequency(&g_tfreq);
    return 1;
}

static void TimingCollect(int i)
{
    if (g_tq[i].pending != 1) return;
    D3D11_QUERY_DATA_TIMESTAMP_DISJOINT dj; UINT64 a, b;
    ID3D11DeviceContext *c = g_tctx;
    if (c->lpVtbl->GetData(c, (ID3D11Asynchronous *)g_tq[i].disj, &dj, sizeof(dj), D3D11_ASYNC_GETDATA_DONOTFLUSH) != S_OK) return;
    g_tq[i].pending = 0;
    if (dj.Disjoint || dj.Frequency == 0) return;
    if (c->lpVtbl->GetData(c, (ID3D11Asynchronous *)g_tq[i].t0, &a, sizeof(a), D3D11_ASYNC_GETDATA_DONOTFLUSH) != S_OK) return;
    if (c->lpVtbl->GetData(c, (ID3D11Asynchronous *)g_tq[i].t1, &b, sizeof(b), D3D11_ASYNC_GETDATA_DONOTFLUSH) != S_OK) return;
    double ms = (double)(b - a) * 1000.0 / (double)dj.Frequency;
    if (ms >= 0 && ms < 1000) { g_gpuSum += ms; g_gpuN++; if (ms > g_gpuMax) g_gpuMax = ms; }
}

/* segment timing (dev): events 30 / 31 bracket a part of a camera render (command buffers at two camera events) */
static struct { ID3D11Query *disj, *t0, *t1; int pending; } g_sq[TQ];
static int g_sqi; static double g_segSum; static int g_segN;
static void SegmentCollect(void)
{
    ID3D11DeviceContext *c = g_tctx;
    for (int i = 0; i < TQ; i++)
    {
        if (g_sq[i].pending != 1) continue;
        D3D11_QUERY_DATA_TIMESTAMP_DISJOINT dj; UINT64 a, b;
        if (c->lpVtbl->GetData(c, (ID3D11Asynchronous *)g_sq[i].disj, &dj, sizeof(dj), D3D11_ASYNC_GETDATA_DONOTFLUSH) != S_OK) continue;
        g_sq[i].pending = 0;
        if (dj.Disjoint || !dj.Frequency) continue;
        if (c->lpVtbl->GetData(c, (ID3D11Asynchronous *)g_sq[i].t0, &a, sizeof(a), D3D11_ASYNC_GETDATA_DONOTFLUSH) != S_OK) continue;
        if (c->lpVtbl->GetData(c, (ID3D11Asynchronous *)g_sq[i].t1, &b, sizeof(b), D3D11_ASYNC_GETDATA_DONOTFLUSH) != S_OK) continue;
        double ms = (double)(b - a) * 1000.0 / (double)dj.Frequency;
        if (ms >= 0 && ms < 1000) { g_segSum += ms; g_segN++; }
    }
}
static void SegmentEvent(int id)
{
    ID3D11DeviceContext *c = g_tctx;
    if (!g_sq[0].disj)
    {
        D3D11_QUERY_DESC dj = { D3D11_QUERY_TIMESTAMP_DISJOINT, 0 }, ts = { D3D11_QUERY_TIMESTAMP, 0 };
        for (int i = 0; i < TQ; i++)
            if (FAILED(g_tdev->lpVtbl->CreateQuery(g_tdev, &dj, &g_sq[i].disj)) || FAILED(g_tdev->lpVtbl->CreateQuery(g_tdev, &ts, &g_sq[i].t0)) ||
                FAILED(g_tdev->lpVtbl->CreateQuery(g_tdev, &ts, &g_sq[i].t1))) return;
    }
    if (id == 30)
    {
        SegmentCollect();
        if (g_sq[g_sqi].pending) return;
        c->lpVtbl->Begin(c, (ID3D11Asynchronous *)g_sq[g_sqi].disj);
        c->lpVtbl->End(c, (ID3D11Asynchronous *)g_sq[g_sqi].t0);
        g_sq[g_sqi].pending = -1;
    }
    else if (g_sq[g_sqi].pending == -1)
    {
        c->lpVtbl->End(c, (ID3D11Asynchronous *)g_sq[g_sqi].t1);
        c->lpVtbl->End(c, (ID3D11Asynchronous *)g_sq[g_sqi].disj);
        g_sq[g_sqi].pending = 1;
        g_sqi = (g_sqi + 1) % TQ;
    }
}
EXPORT double OVR_SegmentRead(int *count) { *count = g_segN; double s = g_segSum; g_segSum = 0; g_segN = 0; return s; }

static ID3D11Texture2D *g_shadowCache;
static int g_shadowFresh;   /* the shared shadow map below was captured this frame */

/* event 1: frame rendering begins, 2: it ends */
static void __stdcall TimingEvent(int id)
{
    if (id == 3) { InterlockedIncrement(&g_counter); return; }   /* dev counter (shadow map renders...) */
    if (!g_tctx) return;
    if (id == 30 || id == 31) { SegmentEvent(id); return; }
    ID3D11DeviceContext *c = g_tctx;
    if (id == 1)
    {
        g_shadowFresh = 0;
        for (int i = 0; i < TQ; i++) TimingCollect(i);
        if (g_tq[g_tqi].pending) return;            /* GPU far behind: skip this frame */
        c->lpVtbl->Begin(c, (ID3D11Asynchronous *)g_tq[g_tqi].disj);
        c->lpVtbl->End(c, (ID3D11Asynchronous *)g_tq[g_tqi].t0);
        QueryPerformanceCounter(&g_tc0);
        g_tq[g_tqi].pending = -1;                   /* open */
    }
    else if (id == 2 && g_tq[g_tqi].pending == -1)
    {
        LARGE_INTEGER t1; QueryPerformanceCounter(&t1);
        g_rtSum += (double)(t1.QuadPart - g_tc0.QuadPart) * 1000.0 / (double)g_tfreq.QuadPart; g_rtN++;
        c->lpVtbl->End(c, (ID3D11Asynchronous *)g_tq[g_tqi].t1);
        c->lpVtbl->End(c, (ID3D11Asynchronous *)g_tq[g_tqi].disj);
        g_tq[g_tqi].pending = 1;
        g_tqi = (g_tqi + 1) % TQ;
    }
}

EXPORT void *OVR_TimingEventFunc(void) { return (void *)TimingEvent; }

/* [gpu ms sum, gpu frames, gpu worst ms, render-thread ms sum, render-thread frames, dev counter]; resets the sums */
EXPORT void OVR_TimingRead(double *out)
{
    out[0] = g_gpuSum; out[1] = g_gpuN; out[2] = g_gpuMax; out[3] = g_rtSum; out[4] = g_rtN; out[5] = InterlockedExchange(&g_counter, 0);
    g_gpuSum = g_gpuMax = g_rtSum = 0; g_gpuN = g_rtN = 0;
}

/* ---------------------------------------------------------------- shared shadow map
 * The sun's cascaded shadow map is rendered by the first eye and reused by the second: a command buffer at the sun's
 * LightEvent.AfterShadowMap issues event 10 in the first eye's render (copy the bound shadow map aside) and event 11 in
 * the second's (whose shadow casters are culled away; the copy is put back before the screen-space shadow pass). */
static D3D11_TEXTURE2D_DESC g_shadowDesc;
static volatile LONG g_shadowCaptures, g_shadowInjects, g_shadowMisses;
static char g_shadowInfo[256], g_shadowMissInfo[160], g_shadowAll[420];

static ID3D11Texture2D *BoundDepthTexture(ID3D11DeviceContext *c, D3D11_TEXTURE2D_DESC *d)
{
    ID3D11DepthStencilView *dsv = NULL;
    c->lpVtbl->OMGetRenderTargets(c, 0, NULL, &dsv);
    if (!dsv) return NULL;
    ID3D11Resource *res = NULL; dsv->lpVtbl->GetResource(dsv, &res); dsv->lpVtbl->Release(dsv);
    if (!res) return NULL;
    ID3D11Texture2D *tex = NULL;
    res->lpVtbl->QueryInterface(res, &IID_ID3D11Texture2D, (void **)&tex); res->lpVtbl->Release(res);
    if (tex) tex->lpVtbl->GetDesc(tex, d);
    return tex;
}

EXPORT void OVR_ShadowRelease(void);

static void __stdcall ShadowEvent(int id)
{
    if (id == 12) { OVR_ShadowRelease(); return; }   /* VR stopped */
    if (!g_tctx) return;
    ID3D11DeviceContext *c = g_tctx;
    D3D11_TEXTURE2D_DESC d;
    ID3D11Texture2D *sm = BoundDepthTexture(c, &d);
    if (!sm)
    {
        ID3D11RenderTargetView *rtv = NULL; c->lpVtbl->OMGetRenderTargets(c, 1, &rtv, NULL);
        D3D11_TEXTURE2D_DESC rd; memset(&rd, 0, sizeof(rd));
        if (rtv) { ID3D11Resource *r = NULL; rtv->lpVtbl->GetResource(rtv, &r); rtv->lpVtbl->Release(rtv);
                   if (r) { ID3D11Texture2D *t2 = NULL; r->lpVtbl->QueryInterface(r, &IID_ID3D11Texture2D, (void **)&t2); r->lpVtbl->Release(r); if (t2) { t2->lpVtbl->GetDesc(t2, &rd); t2->lpVtbl->Release(t2); } } }
        snprintf(g_shadowMissInfo, sizeof(g_shadowMissInfo), "last miss: event %d, no depth bound, colour target %ux%u format %u", id, rd.Width, rd.Height, rd.Format);
        InterlockedIncrement(&g_shadowMisses); return;
    }
    if (id == 10)
    {
        if (!g_shadowCache || d.Width != g_shadowDesc.Width || d.Height != g_shadowDesc.Height || d.Format != g_shadowDesc.Format || d.SampleDesc.Count != g_shadowDesc.SampleDesc.Count)
        {
            if (g_shadowCache) { g_shadowCache->lpVtbl->Release(g_shadowCache); g_shadowCache = NULL; }
            D3D11_TEXTURE2D_DESC cd = d; cd.BindFlags = 0; cd.MiscFlags = 0; cd.CPUAccessFlags = 0; cd.Usage = D3D11_USAGE_DEFAULT;
            if (FAILED(g_tdev->lpVtbl->CreateTexture2D(g_tdev, &cd, NULL, &g_shadowCache))) { g_shadowCache = NULL; sm->lpVtbl->Release(sm); InterlockedIncrement(&g_shadowMisses); return; }
            g_shadowDesc = d;
            snprintf(g_shadowInfo, sizeof(g_shadowInfo), "shadow map %ux%u format %u samples %u bind 0x%X", d.Width, d.Height, d.Format, d.SampleDesc.Count, d.BindFlags);
        }
        c->lpVtbl->CopyResource(c, (ID3D11Resource *)g_shadowCache, (ID3D11Resource *)sm);
        g_shadowFresh = 1;
        InterlockedIncrement(&g_shadowCaptures);
    }
    else if (id == 11 && !g_shadowFresh)
    {
        /* the first eye had no casters, so Unity drew no shadow map: an older frame's must not appear in the second eye only */
        snprintf(g_shadowMissInfo, sizeof(g_shadowMissInfo), "last miss: event 11, nothing kept this frame"); InterlockedIncrement(&g_shadowMisses);
    }
    else if (id == 11)
    {
        if (g_shadowCache && d.Width == g_shadowDesc.Width && d.Height == g_shadowDesc.Height && d.Format == g_shadowDesc.Format)
        {
            c->lpVtbl->CopyResource(c, (ID3D11Resource *)sm, (ID3D11Resource *)g_shadowCache);
            InterlockedIncrement(&g_shadowInjects);
        }
        else { snprintf(g_shadowMissInfo, sizeof(g_shadowMissInfo), "last miss: event 11, depth %ux%u format %u differs", d.Width, d.Height, d.Format); InterlockedIncrement(&g_shadowMisses); }
    }
    sm->lpVtbl->Release(sm);
}

EXPORT void *OVR_ShadowEventFunc(void) { return (void *)ShadowEvent; }

/* [captures, injects, misses] since the last call, and a description of the shadow map */
EXPORT const char *OVR_ShadowStats(int *out3)
{
    out3[0] = InterlockedExchange(&g_shadowCaptures, 0); out3[1] = InterlockedExchange(&g_shadowInjects, 0); out3[2] = InterlockedExchange(&g_shadowMisses, 0);
    snprintf(g_shadowAll, sizeof(g_shadowAll), "%s; %s", g_shadowInfo, g_shadowMissInfo);
    return g_shadowAll;
}

EXPORT void OVR_ShadowRelease(void)
{
    if (g_shadowCache) { g_shadowCache->lpVtbl->Release(g_shadowCache); g_shadowCache = NULL; }
    memset(&g_shadowDesc, 0, sizeof(g_shadowDesc));
}
