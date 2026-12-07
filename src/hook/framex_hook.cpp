// =====================================================================
// framex_hook.dll — FRAMEX 1.2
//
// Инжектится в игру при эксклюзивном fullscreen и рисует панель FRAMEX
// прямо поверх кадра: перехватывает IDXGISwapChain::Present (и Present1)
// подменой указателей в vtable, рисует текстуру с прозрачностью поверх
// backbuffer через ID3D11DeviceContext.
//
// Данные (пиксели панели, позиция, флаг активности) приходят из
// FRAMEX.exe через named shared memory. Здесь нет логики настроек —
// только отрисовка.
//
// Сборка (MinGW-w64, x64): см. build.bat
// =====================================================================
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <d3d11.h>
#include <dxgi.h>
#include <dxgi1_2.h>
#include <d3dcompiler.h>

// ---------------------------------------------------------------------
// Shared memory layout — ДОЛЖЕН совпадать с HookShm в FRAMEX.cs
//   header:  magic(0) version(4) published(8) active(12) heartbeat(16) pad(20)
//   slot:    frame(0) x(4) y(8) w(12) h(16) scrW(20) scrH(24) pad(28) pixels(32..)
// ---------------------------------------------------------------------
#define SHM_NAME        "Local\\framex_hook_v1"
#define SHM_MAGIC       0x46525831u        // 'FRX1'
#define SHM_VERSION     1u
#define SHM_HDR         24u
#define SLOT_HDR        32u
#define SLOT_MAX_W      1920
#define SLOT_MAX_H      1080
#define SLOT_PIXELS     ((unsigned)SLOT_MAX_W * SLOT_MAX_H * 4)
#define SLOT_STRIDE     (SLOT_HDR + SLOT_PIXELS)
#define SHM_SIZE        (SHM_HDR + 2u * SLOT_STRIDE)

#define HEARTBEAT_TIMEOUT_MS 2500u         // FRAMEX молчит дольше — не рисуем

// vtable-индексы (x64, ABI стабилен для IDXGISwapChain)
#define IDX_PRESENT     8    // IDXGISwapChain::Present
#define IDX_PRESENT1    22   // IDXGISwapChain1::Present1

typedef HRESULT (WINAPI *PFN_PRESENT)(IDXGISwapChain *, UINT, UINT);
typedef HRESULT (WINAPI *PFN_PRESENT1)(IDXGISwapChain1 *, UINT, UINT,
                                       const DXGI_PRESENT_PARAMETERS *);

static HMODULE       g_module;
static PFN_PRESENT   g_origPresent  = NULL;
static PFN_PRESENT1  g_origPresent1 = NULL;
static CRITICAL_SECTION g_cs;
static volatile LONG g_csState = 0;        // 0 = нет, 1 = создаётся, 2 = готово

// ресурсы рендера (лениво, под критической секцией)
static ID3D11Device           *g_dev = NULL;
static ID3D11DeviceContext    *g_ctx = NULL;
static ID3D11RenderTargetView *g_rtv = NULL;
static ID3D11Texture2D       *g_rtvTex = NULL;   // backbuffer под g_rtv
static ID3D11Texture2D       *g_tex = NULL;      // текстура панели
static ID3D11ShaderResourceView *g_srv = NULL;
static ID3D11VertexShader    *g_vs = NULL;
static ID3D11PixelShader     *g_ps = NULL;
static ID3D11InputLayout     *g_il = NULL;
static ID3D11Buffer          *g_vb = NULL;
static ID3D11Buffer          *g_cb = NULL;
static ID3D11BlendState      *g_blend = NULL;
static ID3D11SamplerState    *g_smp = NULL;
static int   g_vbW = -1, g_vbH = -1;
static int   g_texW = -1, g_texH = -1;
static BYTE *g_copy = NULL;
static DWORD g_copyCap = 0;
static DWORD g_lastFrame = 0xFFFFFFFFu;

// constant buffer: 2x float4 (32 байта)
//   A = (bbW, bbH, panelX, panelY)  — в пикселях backbuffer
//   B = (panelW, panelH, 0, 0)
struct CBData { float a[4]; float b[4]; };

// ---------------------------------------------------------------------
template <typename T> static void SafeRelease(T *&p)
{
    if (p) { p->Release(); p = NULL; }
}

static void EnsureCs()
{
    if (InterlockedCompareExchange(&g_csState, 1, 0) == 0)
    {
        InitializeCriticalSection(&g_cs);
        InterlockedExchange(&g_csState, 2);
    }
    else
    {
        while (g_csState != 2) Sleep(0);
    }
}

// принадлежит ли указатель образу модуля (для проверки валидности vtable)
static bool InModule(void *p, const char *name)
{
    HMODULE m = GetModuleHandleA(name);
    if (!m || !p) return false;
    MEMORY_BASIC_INFORMATION mbi;
    if (!VirtualQuery(p, &mbi, sizeof(mbi))) return false;
    return mbi.AllocationBase == (PVOID)m;
}

// ---------------------------------------------------------------------
// Shared memory
// ---------------------------------------------------------------------
static HANDLE g_shmH = NULL;
static BYTE  *g_shm = NULL;

static bool ShmOpen()
{
    if (g_shm) return true;

    // сначала открываем (FRAMEX уже создал), иначе создаём сами
    HANDLE h = OpenFileMappingA(FILE_MAP_READ | FILE_MAP_WRITE, FALSE, SHM_NAME);
    if (!h)
        h = CreateFileMappingA(INVALID_HANDLE_VALUE, NULL, PAGE_READWRITE,
                               0, SHM_SIZE, SHM_NAME);
    if (!h) return false;

    void *v = MapViewOfFile(h, FILE_MAP_READ | FILE_MAP_WRITE, 0, 0, SHM_SIZE);
    if (!v) { CloseHandle(h); return false; }

    if (*(DWORD *)v != SHM_MAGIC || *((DWORD *)v + 1) != SHM_VERSION)
    {
        UnmapViewOfFile(v);
        CloseHandle(h);
        return false;
    }
    g_shmH = h;
    g_shm = (BYTE *)v;
    return true;
}

// ---------------------------------------------------------------------
// Шейдеры (компилируем в рантайме через d3dcompiler_47.dll)
// ---------------------------------------------------------------------
static const char *VS_SRC =
    "cbuffer CB : register(b0)\n"
    "{\n"
    "    float4 A;   // bbW, bbH, panelX, panelY\n"
    "    float4 B;   // panelW, panelH, 0, 0\n"
    "};\n"
    "struct VSIn  { float2 pos : POSITION; float2 uv : TEXCOORD0; };\n"
    "struct VSOut { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };\n"
    "VSOut main(VSIn i)\n"
    "{\n"
    "    VSOut o;\n"
    "    float2 px = A.zw + i.pos * B.xy;      // пиксели backbuffer\n"
    "    float2 ndc;\n"
    "    ndc.x = px.x / A.x * 2.0 - 1.0;\n"
    "    ndc.y = 1.0 - px.y / A.y * 2.0;\n"
    "    o.pos = float4(ndc, 0.0, 1.0);\n"
    "    o.uv  = i.uv;\n"
    "    return o;\n"
    "}\n";

static const char *PS_SRC =
    "Texture2D    tex : register(t0);\n"
    "SamplerState smp : register(s0);\n"
    "struct VSOut { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };\n"
    "float4 main(VSOut i) : SV_TARGET\n"
    "{\n"
    "    return tex.Sample(smp, i.uv);\n"
    "}\n";

typedef HRESULT (WINAPI *PFN_D3DCOMPILE)(
    LPCVOID pSrcData, SIZE_T SrcDataSize, LPCSTR pSourceName,
    const D3D_SHADER_MACRO *pDefines, ID3DInclude *pInclude,
    LPCSTR pEntrypoint, LPCSTR pTarget, UINT Flags1, UINT Flags2,
    ID3DBlob **ppCode, ID3DBlob **ppErrorMsgs);

static HRESULT CompileShader(const char *src, const char *entry,
                             const char *target, ID3DBlob **blob)
{
    static PFN_D3DCOMPILE fn = NULL;
    static LONG tried = 0;
    if (InterlockedCompareExchange(&tried, 1, 0) == 0)
    {
        HMODULE m = LoadLibraryA("d3dcompiler_47.dll");
        if (m) fn = (PFN_D3DCOMPILE)GetProcAddress(m, "D3DCompile");
    }
    else
    {
        while (tried != 2) Sleep(0);
    }
    if (!fn) return E_FAIL;
    HRESULT hr = fn(src, lstrlenA(src), NULL, NULL, NULL, entry, target,
                    D3DCOMPILE_ENABLE_STRICTNESS, 0, blob, NULL);
    InterlockedExchange(&tried, 2);
    return hr;
}

// ---------------------------------------------------------------------
// Ресурсы (сбрасываются при смене device)
// ---------------------------------------------------------------------
static void DropDevice()
{
    SafeRelease(g_vb);  SafeRelease(g_cb);
    SafeRelease(g_il);  SafeRelease(g_vs);
    SafeRelease(g_ps);  SafeRelease(g_blend);
    SafeRelease(g_smp);
    SafeRelease(g_srv); SafeRelease(g_tex);
    SafeRelease(g_rtv); SafeRelease(g_rtvTex);
    SafeRelease(g_ctx); SafeRelease(g_dev);
    g_texW = g_texH = g_vbW = g_vbH = -1;
    g_lastFrame = 0xFFFFFFFFu;
}

static bool BuildResources(ID3D11Device *dev)
{
    // --- шейдеры ---
    ID3DBlob *vsb = NULL, *psb = NULL;
    if (FAILED(CompileShader(VS_SRC, "main", "vs_4_0", &vsb))) return false;
    if (FAILED(CompileShader(PS_SRC, "main", "ps_4_0", &psb)))
    {
        vsb->Release();
        return false;
    }
    bool ok = true;
    if (FAILED(dev->CreateVertexShader(vsb->GetBufferPointer(),
                                       vsb->GetBufferSize(), NULL, &g_vs)))
        ok = false;
    if (ok && FAILED(dev->CreatePixelShader(psb->GetBufferPointer(),
                                            psb->GetBufferSize(), NULL, &g_ps)))
        ok = false;
    if (ok)
    {
        D3D11_INPUT_ELEMENT_DESC il[2] =
        {
            { "POSITION", 0, DXGI_FORMAT_R32G32_FLOAT, 0, 0,
              D3D11_INPUT_PER_VERTEX_DATA, 0 },
            { "TEXCOORD", 0, DXGI_FORMAT_R32G32_FLOAT, 0, 8,
              D3D11_INPUT_PER_VERTEX_DATA, 0 },
        };
        if (FAILED(dev->CreateInputLayout(il, 2, vsb->GetBufferPointer(),
                                          vsb->GetBufferSize(), &g_il)))
            ok = false;
    }
    vsb->Release();
    psb->Release();
    if (!ok) return false;

    // --- blend: premultiplied alpha -> ONE / INV_SRC_ALPHA ---
    D3D11_BLEND_DESC bd;
    ZeroMemory(&bd, sizeof(bd));
    bd.RenderTarget[0].BlendEnable = TRUE;
    bd.RenderTarget[0].SrcBlend = D3D11_BLEND_ONE;
    bd.RenderTarget[0].DestBlend = D3D11_BLEND_INV_SRC_ALPHA;
    bd.RenderTarget[0].BlendOp = D3D11_BLEND_OP_ADD;
    bd.RenderTarget[0].SrcBlendAlpha = D3D11_BLEND_ONE;
    bd.RenderTarget[0].DestBlendAlpha = D3D11_BLEND_INV_SRC_ALPHA;
    bd.RenderTarget[0].BlendOpAlpha = D3D11_BLEND_OP_ADD;
    bd.RenderTarget[0].RenderTargetWriteMask = D3D11_COLOR_WRITE_ENABLE_ALL;
    if (FAILED(dev->CreateBlendState(&bd, &g_blend))) return false;

    // --- сэмплер ---
    D3D11_SAMPLER_DESC sd;
    ZeroMemory(&sd, sizeof(sd));
    sd.Filter = D3D11_FILTER_MIN_MAG_MIP_LINEAR;
    sd.AddressU = D3D11_TEXTURE_ADDRESS_CLAMP;
    sd.AddressV = D3D11_TEXTURE_ADDRESS_CLAMP;
    sd.AddressW = D3D11_TEXTURE_ADDRESS_CLAMP;
    sd.MaxLOD = D3D11_FLOAT32_MAX;
    if (FAILED(dev->CreateSamplerState(&sd, &g_smp))) return false;

    // --- constant buffer ---
    D3D11_BUFFER_DESC cbd;
    ZeroMemory(&cbd, sizeof(cbd));
    cbd.ByteWidth = sizeof(CBData);
    cbd.Usage = D3D11_USAGE_DYNAMIC;
    cbd.BindFlags = D3D11_BIND_CONSTANT_BUFFER;
    cbd.CPUAccessFlags = D3D11_CPU_ACCESS_WRITE;
    if (FAILED(dev->CreateBuffer(&cbd, NULL, &g_cb))) return false;

    return true;
}

// ---------------------------------------------------------------------
// Отрисовка поверх backbuffer
// ---------------------------------------------------------------------
static void DrawOverlay(IDXGISwapChain *sc)
{
    if (!ShmOpen()) return;
    BYTE *base = g_shm;

    // жив ли FRAMEX? (heartbeat пишется при каждой перерисовке панели)
    DWORD hb = *(volatile DWORD *)(base + 16);
    if (hb == 0 || (DWORD)(GetTickCount() - hb) > HEARTBEAT_TIMEOUT_MS) return;

    if (*(volatile DWORD *)(base + 12) == 0) return;      // active = 0

    DWORD pub = *(volatile DWORD *)(base + 8);
    if (pub > 1) return;
    BYTE *slot = base + SHM_HDR + pub * SLOT_STRIDE;

    LONG x  = *(LONG *)(slot + 4);
    LONG y  = *(LONG *)(slot + 8);
    LONG w  = *(LONG *)(slot + 12);
    LONG h  = *(LONG *)(slot + 16);
    LONG sw = *(LONG *)(slot + 20);
    LONG sh = *(LONG *)(slot + 24);
    DWORD frame = *(volatile DWORD *)(slot + 0);
    if (w <= 0 || h <= 0 || w > SLOT_MAX_W || h > SLOT_MAX_H) return;
    if (sw <= 0 || sh <= 0) { sw = w; sh = h; }

    // локальная копия пикселей (writer пишет только в неопубликованный слот,
    // но успевает переключиться во время нашего чтения — проверяем повторно)
    DWORD need = (DWORD)(w * h * 4);
    if (need > g_copyCap)
    {
        if (g_copy) { HeapFree(GetProcessHeap(), 0, g_copy); g_copy = NULL; }
        g_copy = (BYTE *)HeapAlloc(GetProcessHeap(), 0, need);
        if (!g_copy) return;
        g_copyCap = need;
    }
    __sync_synchronize();
    CopyMemory(g_copy, slot + SLOT_HDR, need);
    __sync_synchronize();
    // seqlock: кадр чётный = стабилен; не совпал с начальным — writer успел
    // перезаписать слот, кадр рваный — пропускаем
    DWORD frame2 = *(volatile DWORD *)(slot + 0);
    if (frame2 != frame || (frame2 & 1)) return;
    if (*(volatile DWORD *)(base + 8) != pub) return;    // слот ушёл — пропускаем

    // --- device / context ---
    ID3D11Device *dev = NULL;
    if (FAILED(sc->GetDevice(IID_ID3D11Device, (void **)&dev)) || !dev)
        return;                                          // не D3D11 (например D3D12)
    ID3D11DeviceContext *ctx = NULL;
    dev->GetImmediateContext(&ctx);

    if (dev != g_dev)
    {
        DropDevice();
        g_dev = dev; g_dev->AddRef();
        if (ctx) { g_ctx = ctx; g_ctx->AddRef(); }
        bool built = g_ctx && BuildResources(g_dev);
        if (!built)
        {
            DropDevice();
            if (ctx) ctx->Release();
            dev->Release();
            return;
        }
    }
    if (ctx) ctx->Release();
    dev->Release();
    ctx = g_ctx;
    if (!ctx) return;

    // --- backbuffer -> RTV (кэш по указателю текстуры) ---
    ID3D11Texture2D *bb = NULL;
    if (FAILED(sc->GetBuffer(0, IID_ID3D11Texture2D, (void **)&bb)) || !bb)
        return;
    if (bb != g_rtvTex)
    {
        SafeRelease(g_rtv);
        SafeRelease(g_rtvTex);
        if (FAILED(g_dev->CreateRenderTargetView(bb, NULL, &g_rtv)))
        {
            bb->Release();
            return;
        }
        g_rtvTex = bb;                                   // владение уходит в кэш
    }
    else
    {
        bb->Release();
    }

    D3D11_TEXTURE2D_DESC bbDesc;
    g_rtvTex->GetDesc(&bbDesc);

    // --- текстура панели ---
    bool texNew = false;
    if (!g_tex || g_texW != w || g_texH != h)
    {
        SafeRelease(g_srv);
        SafeRelease(g_tex);
        D3D11_TEXTURE2D_DESC td;
        ZeroMemory(&td, sizeof(td));
        td.Width = w;
        td.Height = h;
        td.MipLevels = 1;
        td.ArraySize = 1;
        td.Format = DXGI_FORMAT_B8G8R8A8_UNORM;           // порядок байт GDI (BGRA)
        td.SampleDesc.Count = 1;
        td.Usage = D3D11_USAGE_DEFAULT;
        td.BindFlags = D3D11_BIND_SHADER_RESOURCE;
        if (FAILED(g_dev->CreateTexture2D(&td, NULL, &g_tex))) return;
        g_texW = w;
        g_texH = h;
        g_dev->CreateShaderResourceView(g_tex, NULL, &g_srv);
        if (!g_srv) { SafeRelease(g_tex); return; }
        texNew = true;
    }
    if (texNew || frame != g_lastFrame)
    {
        ctx->UpdateSubresource(g_tex, 0, NULL, g_copy, w * 4, 0);
        g_lastFrame = frame;
    }

    // --- вершинный буфер (triangle strip, UV 0..1) ---
    if (!g_vb || g_vbW != w || g_vbH != h)
    {
        SafeRelease(g_vb);
        struct V { float u, v, tu, tv; };
        V quad[4] =
        {
            { 0.f, 0.f, 0.f, 0.f },
            { 1.f, 0.f, 1.f, 0.f },
            { 0.f, 1.f, 0.f, 1.f },
            { 1.f, 1.f, 1.f, 1.f },
        };
        D3D11_BUFFER_DESC bd;
        ZeroMemory(&bd, sizeof(bd));
        bd.ByteWidth = sizeof(quad);
        bd.Usage = D3D11_USAGE_IMMUTABLE;
        bd.BindFlags = D3D11_BIND_VERTEX_BUFFER;
        D3D11_SUBRESOURCE_DATA sd;
        sd.pSysMem = quad;
        sd.SysMemPitch = 0;
        sd.SysMemSlicePitch = 0;
        if (FAILED(g_dev->CreateBuffer(&bd, &sd, &g_vb))) return;
        g_vbW = w;
        g_vbH = h;
    }

    // --- constant buffer: панель пересчитывается в пиксели backbuffer ---
    // (в эксклюзивном fullscreen размер экрана == размеру backbuffer,
    //  но при разном разрешении игры и монитора масштабируем)
    float sx = (float)bbDesc.Width  / (float)sw;
    float sy = (float)bbDesc.Height / (float)sh;

    D3D11_MAPPED_SUBRESOURCE mp;
    if (FAILED(ctx->Map(g_cb, 0, D3D11_MAP_WRITE_DISCARD, 0, &mp))) return;
    CBData *cb = (CBData *)mp.pData;
    cb->a[0] = (float)bbDesc.Width;
    cb->a[1] = (float)bbDesc.Height;
    cb->a[2] = (float)x * sx;
    cb->a[3] = (float)y * sy;
    cb->b[0] = (float)w * sx;
    cb->b[1] = (float)h * sy;
    cb->b[2] = 0.f;
    cb->b[3] = 0.f;
    ctx->Unmap(g_cb, 0);

    // ---- сохраняем state игры ----
    ID3D11RenderTargetView *oldRTV = NULL;
    ID3D11DepthStencilView *oldDS = NULL;
    ctx->OMGetRenderTargets(1, &oldRTV, &oldDS);

    ID3D11BlendState *oldBlend = NULL;
    FLOAT oldFactor[4];
    UINT oldMask = 0;
    ctx->OMGetBlendState(&oldBlend, oldFactor, &oldMask);

    ID3D11DepthStencilState *oldDepth = NULL;
    UINT oldStencilRef = 0;
    ctx->OMGetDepthStencilState(&oldDepth, &oldStencilRef);

    ID3D11RasterizerState *oldRS = NULL;
    ctx->RSGetState(&oldRS);

    ID3D11VertexShader *oldVS = NULL;
    ID3D11ClassInstance *oldVSI[8];
    UINT oldVSICount = 8;
    ZeroMemory(oldVSI, sizeof(oldVSI));
    ctx->VSGetShader(&oldVS, oldVSI, &oldVSICount);

    ID3D11PixelShader *oldPS = NULL;
    ID3D11ClassInstance *oldPSI[8];
    UINT oldPSICount = 8;
    ZeroMemory(oldPSI, sizeof(oldPSI));
    ctx->PSGetShader(&oldPS, oldPSI, &oldPSICount);

    ID3D11ShaderResourceView *oldSRV = NULL;
    ctx->PSGetShaderResources(0, 1, &oldSRV);

    ID3D11SamplerState *oldSmp = NULL;
    ctx->PSGetSamplers(0, 1, &oldSmp);

    ID3D11InputLayout *oldIL = NULL;
    ctx->IAGetInputLayout(&oldIL);

    D3D11_PRIMITIVE_TOPOLOGY oldTopo = D3D11_PRIMITIVE_TOPOLOGY_UNDEFINED;
    ctx->IAGetPrimitiveTopology(&oldTopo);

    D3D11_VIEWPORT oldVp[16];
    UINT oldVpCount = 16;
    ZeroMemory(oldVp, sizeof(oldVp));
    ctx->RSGetViewports(&oldVpCount, oldVp);

    // ---- рисуем ----
    ctx->OMSetRenderTargets(1, &g_rtv, NULL);

    D3D11_VIEWPORT vp;
    vp.TopLeftX = 0;
    vp.TopLeftY = 0;
    vp.Width = (FLOAT)bbDesc.Width;
    vp.Height = (FLOAT)bbDesc.Height;
    vp.MinDepth = 0.f;
    vp.MaxDepth = 1.f;
    ctx->RSSetViewports(1, &vp);

    FLOAT blendFactor[4] = { 0, 0, 0, 0 };
    ctx->OMSetBlendState(g_blend, blendFactor, 0xffffffff);
    ctx->OMSetDepthStencilState(NULL, 0);
    ctx->VSSetShader(g_vs, NULL, 0);
    ctx->PSSetShader(g_ps, NULL, 0);
    ctx->VSSetConstantBuffers(0, 1, &g_cb);
    ctx->PSSetShaderResources(0, 1, &g_srv);
    ctx->PSSetSamplers(0, 1, &g_smp);
    ctx->IASetInputLayout(g_il);
    ctx->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLESTRIP);
    UINT stride = sizeof(float) * 4, offset = 0;
    ctx->IASetVertexBuffers(0, 1, &g_vb, &stride, &offset);
    ctx->Draw(4, 0);

    // ---- возвращаем state игры ----
    ctx->OMSetRenderTargets(1, &oldRTV, oldDS);
    if (oldVpCount > 0 && oldVpCount <= 16) ctx->RSSetViewports(oldVpCount, oldVp);
    ctx->OMSetBlendState(oldBlend, oldFactor, oldMask);
    ctx->OMSetDepthStencilState(oldDepth, oldStencilRef);
    ctx->VSSetShader(oldVS, oldVSI, oldVSICount);
    ctx->PSSetShader(oldPS, oldPSI, oldPSICount);
    ctx->PSSetShaderResources(0, 1, &oldSRV);
    ctx->PSSetSamplers(0, 1, &oldSmp);
    ctx->IASetInputLayout(oldIL);
    if (oldTopo != D3D11_PRIMITIVE_TOPOLOGY_UNDEFINED)
        ctx->IASetPrimitiveTopology(oldTopo);
    ctx->RSSetState(oldRS);

    SafeRelease(oldRTV);   SafeRelease(oldDS);
    SafeRelease(oldBlend); SafeRelease(oldDepth);
    SafeRelease(oldRS);
    for (UINT i = 0; i < oldVSICount && i < 8; i++) SafeRelease(oldVSI[i]);
    for (UINT i = 0; i < oldPSICount && i < 8; i++) SafeRelease(oldPSI[i]);
    SafeRelease(oldVS);    SafeRelease(oldPS);
    SafeRelease(oldSRV);   SafeRelease(oldSmp);
    SafeRelease(oldIL);
}

// ---------------------------------------------------------------------
// Хуки
//
// SEH-защита: любая ошибка в оверлее НИКОГДА не должна ронять игру.
// На MinGW x64 используется примитив __try1/__except1 (excpt.h);
// обработчик обязан быть extern "C", а функция — без оптимизации
// (иначе GCC переставляет инструкции через seh-блок и защита ломается).
// ---------------------------------------------------------------------
extern "C" EXCEPTION_DISPOSITION NTAPI SehFilter(struct _EXCEPTION_RECORD *r,
                                                 void *f, struct _CONTEXT *c,
                                                 void *d)
{
    return (EXCEPTION_DISPOSITION)1;      // != ExceptionContinueSearch -> unwind
}

__attribute__((noinline, optimize("O0")))
static void GuardedDraw(IDXGISwapChain *sc)
{
    // лейблы __try1 уникальны на весь файл — одна защищённая функция на все хуки
    __try1(SehFilter);
    DrawOverlay(sc);
    __except1;
}

static HRESULT WINAPI HookPresent(IDXGISwapChain *sc, UINT sync, UINT flags)
{
    if (sc)
    {
        EnsureCs();
        EnterCriticalSection(&g_cs);
        GuardedDraw(sc);
        LeaveCriticalSection(&g_cs);
    }
    return g_origPresent(sc, sync, flags);
}

static HRESULT WINAPI HookPresent1(IDXGISwapChain1 *sc, UINT sync, UINT flags,
                                   const DXGI_PRESENT_PARAMETERS *p)
{
    if (sc)
    {
        EnsureCs();
        EnterCriticalSection(&g_cs);
        GuardedDraw((IDXGISwapChain *)sc);   // IDXGISwapChain1 : IDXGISwapChain
        LeaveCriticalSection(&g_cs);
    }
    return g_origPresent1(sc, sync, flags, p);
}

// ---------------------------------------------------------------------
// Установка: создаём свой dummy swapchain, берём у него vtable
// (она общая для всех swapchain'ов DXGI в процессе) и подменяем
// Present / Present1.
// ---------------------------------------------------------------------
static LRESULT CALLBACK DummyWndProc(HWND h, UINT m, WPARAM w, LPARAM l)
{
    return DefWindowProcW(h, m, w, l);
}

static bool InstallHook()
{
    WNDCLASSEXW wc;
    ZeroMemory(&wc, sizeof(wc));
    wc.cbSize = sizeof(wc);
    wc.lpfnWndProc = DummyWndProc;
    wc.hInstance = g_module;
    wc.lpszClassName = L"framex_hook_dummy";
    if (!RegisterClassExW(&wc)) return false;

    HWND hwnd = CreateWindowExW(0, wc.lpszClassName, L"", WS_OVERLAPPEDWINDOW,
                                0, 0, 100, 100, NULL, NULL, g_module, NULL);
    if (!hwnd) { UnregisterClassW(wc.lpszClassName, g_module); return false; }

    DXGI_SWAP_CHAIN_DESC sd;
    ZeroMemory(&sd, sizeof(sd));
    sd.BufferCount = 1;
    sd.BufferDesc.Width = 2;
    sd.BufferDesc.Height = 2;
    sd.BufferDesc.Format = DXGI_FORMAT_R8G8B8A8_UNORM;
    sd.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
    sd.OutputWindow = hwnd;
    sd.SampleDesc.Count = 1;
    sd.Windowed = TRUE;
    sd.SwapEffect = DXGI_SWAP_EFFECT_DISCARD;

    ID3D11Device *dev = NULL;
    ID3D11DeviceContext *ctx = NULL;
    IDXGISwapChain *sc = NULL;
    D3D_FEATURE_LEVEL fl;

    HRESULT hr = D3D11CreateDeviceAndSwapChain(
        NULL, D3D_DRIVER_TYPE_HARDWARE, NULL, 0, NULL, 0,
        D3D11_SDK_VERSION, &sd, &sc, &dev, &fl, &ctx);
    if (FAILED(hr) || !sc)
    {
        hr = D3D11CreateDeviceAndSwapChain(
            NULL, D3D_DRIVER_TYPE_WARP, NULL, 0, NULL, 0,
            D3D11_SDK_VERSION, &sd, &sc, &dev, &fl, &ctx);
    }

    bool ok = false;
    if (SUCCEEDED(hr) && sc)
    {
        void **vt = *(void ***)sc;
        PFN_PRESENT  op = (PFN_PRESENT)vt[IDX_PRESENT];
        PFN_PRESENT1 op1 = (PFN_PRESENT1)vt[IDX_PRESENT1];

        // Present обязан быть в dxgi.dll; Present1 хукаем только если он
        // тоже оттуда (иначе индекс 22 может указывать не на ту функцию)
        if (op && InModule((void *)op, "dxgi.dll"))
        {
            bool hook1 = op1 && InModule((void *)op1, "dxgi.dll");

            DWORD old = 0;
            if (VirtualProtect(&vt[IDX_PRESENT], sizeof(void *) * (hook1 ? 24 : 9),
                               PAGE_EXECUTE_READWRITE, &old))
            {
                g_origPresent = op;
                InterlockedExchangePointer((volatile PVOID *)&vt[IDX_PRESENT],
                                           (PVOID)HookPresent);
                if (hook1)
                {
                    g_origPresent1 = op1;
                    InterlockedExchangePointer(
                        (volatile PVOID *)&vt[IDX_PRESENT1],
                        (PVOID)HookPresent1);
                }
                VirtualProtect(&vt[IDX_PRESENT],
                               sizeof(void *) * (hook1 ? 24 : 9), old, &old);
                FlushInstructionCache(GetCurrentProcess(), NULL, 0);
                ok = true;
            }
        }
    }

    SafeRelease(sc);
    SafeRelease(ctx);
    SafeRelease(dev);
    DestroyWindow(hwnd);
    UnregisterClassW(wc.lpszClassName, g_module);
    return ok;
}

static DWORD WINAPI InitThread(LPVOID)
{
    EnsureCs();
    InstallHook();
    return 0;
}

// ---------------------------------------------------------------------
BOOL WINAPI DllMain(HINSTANCE h, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH)
    {
        g_module = h;
        DisableThreadLibraryCalls(h);
        // создавать D3D-устройство внутри DllMain нельзя (loader lock) —
        // инициализацию вешаем на отдельный поток
        HANDLE t = CreateThread(NULL, 0, InitThread, NULL, 0, NULL);
        if (t) CloseHandle(t);
    }
    else if (reason == DLL_PROCESS_DETACH)
    {
        DropDevice();
        if (g_copy) { HeapFree(GetProcessHeap(), 0, g_copy); g_copy = NULL; g_copyCap = 0; }
        if (g_shm) { UnmapViewOfFile(g_shm); g_shm = NULL; }
        if (g_shmH) { CloseHandle(g_shmH); g_shmH = NULL; }
    }
    return TRUE;
}
