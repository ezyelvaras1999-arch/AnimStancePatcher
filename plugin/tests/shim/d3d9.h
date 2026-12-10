// Host-side fake IDirect3DDevice9 that records what render.cpp draws (test harness only).
#pragma once
#include "windows.h"
#include <vector>
#include <cstring>
#define D3DFVF_XYZRHW 0x004
#define D3DFVF_DIFFUSE 0x040
#define D3DFVF_TEX1 0x100
enum D3DFORMAT { D3DFMT_A8R8G8B8 = 21 };
enum D3DPOOL { D3DPOOL_MANAGED = 1 };
enum D3DSTATEBLOCKTYPE { D3DSBT_ALL = 1 };
enum D3DPRIMITIVETYPE { D3DPT_TRIANGLELIST = 4 };
enum { D3DTSS_COLOROP = 1, D3DTSS_COLORARG1 = 2, D3DTSS_COLORARG2 = 3, D3DTSS_ALPHAOP = 4, D3DTSS_ALPHAARG1 = 5, D3DTSS_ALPHAARG2 = 6 };
enum { D3DTOP_DISABLE = 1, D3DTOP_MODULATE = 4 };
enum { D3DTA_DIFFUSE = 0, D3DTA_TEXTURE = 2 };
enum { D3DSAMP_ADDRESSU = 1, D3DSAMP_ADDRESSV = 2, D3DSAMP_MAGFILTER = 5, D3DSAMP_MINFILTER = 6, D3DSAMP_MIPFILTER = 7 };
enum { D3DTEXF_NONE = 0, D3DTEXF_LINEAR = 2 };
enum { D3DTADDRESS_CLAMP = 3 };
enum { D3DRS_ZENABLE = 7, D3DRS_FILLMODE, D3DRS_SHADEMODE, D3DRS_ZWRITEENABLE, D3DRS_ALPHATESTENABLE, D3DRS_SRCBLEND, D3DRS_DESTBLEND, D3DRS_CULLMODE, D3DRS_ALPHABLENDENABLE,
       D3DRS_FOGENABLE, D3DRS_SPECULARENABLE, D3DRS_STENCILENABLE, D3DRS_COLORWRITEENABLE, D3DRS_LIGHTING, D3DRS_SCISSORTESTENABLE, D3DRS_SRGBWRITEENABLE, D3DRS_BLENDOP, D3DRS_SEPARATEALPHABLENDENABLE };
enum { D3DZB_FALSE = 0, D3DCULL_NONE = 1, D3DBLEND_SRCALPHA = 5, D3DBLEND_INVSRCALPHA = 6, D3DBLENDOP_ADD = 1, D3DFILL_SOLID = 3, D3DSHADE_GOURAUD = 2 };
struct D3DLOCKED_RECT { int Pitch; void* pBits; };
struct D3DVIEWPORT9 { DWORD X, Y, Width, Height; float MinZ, MaxZ; };
struct IDirect3DTexture9 {
    std::vector<uint8_t> mem;
    HRESULT LockRect(UINT, D3DLOCKED_RECT* lr, const void*, DWORD) { lr->Pitch = 512 * 4; lr->pBits = mem.data(); return 0; }
    HRESULT UnlockRect(UINT) { return 0; }
    void Release() { delete this; }
};
struct IDirect3DDevice9;
struct IDirect3DStateBlock9 { IDirect3DDevice9* dev = nullptr; HRESULT Capture() { return 0; } HRESULT Apply(); void Release() { delete this; } };
struct IDirect3DDevice9 {
    std::vector<float> dump;       // x y u v color(as float bits) per vertex
    std::vector<uint32_t> colors;
    int draws = 0, begins = 0, ends = 0, stateBlocks = 0, applies = 0;
    bool inScene = false, failStateBlock = false, failDraw = false;   // knobs to reproduce device behaviour
    HRESULT CreateTexture(UINT, UINT, UINT, DWORD, D3DFORMAT, D3DPOOL, IDirect3DTexture9** t, void*) { *t = new IDirect3DTexture9(); (*t)->mem.assign(512 * 512 * 4, 0); return 0; }
    HRESULT CreateStateBlock(D3DSTATEBLOCKTYPE, IDirect3DStateBlock9** s) { if (failStateBlock) { *s = nullptr; return (HRESULT)0x8876086C; } *s = new IDirect3DStateBlock9(); (*s)->dev = this; ++stateBlocks; return 0; }
    HRESULT BeginScene() { ++begins; if (inScene) return (HRESULT)0x8876086C; inScene = true; return 0; }   // D3DERR_INVALIDCALL when a scene is already open
    HRESULT EndScene() { ++ends; inScene = false; return 0; }
    HRESULT SetVertexShader(void*) { return 0; } HRESULT SetPixelShader(void*) { return 0; } HRESULT SetFVF(DWORD) { return 0; }
    HRESULT SetTexture(DWORD, void*) { return 0; }
    HRESULT SetTextureStageState(DWORD, DWORD, DWORD) { return 0; } HRESULT SetSamplerState(DWORD, DWORD, DWORD) { return 0; } HRESULT SetRenderState(DWORD, DWORD) { return 0; }
    HRESULT SetViewport(const D3DVIEWPORT9*) { return 0; }
    HRESULT DrawPrimitiveUP(D3DPRIMITIVETYPE, UINT primCount, const void* data, UINT stride) {
        if (failDraw) return (HRESULT)0x88760868;
        ++draws;
        const uint8_t* p = (const uint8_t*)data;
        for (UINT i = 0; i < primCount * 3; ++i) {
            const float* f = (const float*)(p + (size_t)i * stride);
            dump.push_back(f[0]); dump.push_back(f[1]); dump.push_back(f[5]); dump.push_back(f[6]);
            uint32_t c; std::memcpy(&c, p + (size_t)i * stride + 16, 4); colors.push_back(c);
        }
        return 0;
    }
};
inline HRESULT IDirect3DStateBlock9::Apply() { if (dev) ++dev->applies; return 0; }
