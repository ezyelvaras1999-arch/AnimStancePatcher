#include "render.h"
#include "log.h"
#include <d3d9.h>
#include <windows.h>
#include <algorithm>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <vector>

namespace ui {
namespace {

constexpr int    kCell = 32, kGrid = 16, kTex = kCell * kGrid;     // 16x16 cells of 32px: Latin-1
constexpr int    kFontPx = 24;                                      // pixel height the atlas is rendered at
constexpr float  kMinPx = 11.f;
constexpr int    kSolid = 0x80;                                     // an unused Latin-1 control slot: a solid white cell for rectangles
constexpr DWORD  kFVF = D3DFVF_XYZRHW | D3DFVF_DIFFUSE | D3DFVF_TEX1;

struct V { float x, y, z, rhw; DWORD c; float u, v; };

IDirect3DTexture9* g_tex = nullptr;
IDirect3DDevice9*  g_texDev = nullptr;
float              g_adv[256];
bool               g_fontTried = false;

const DWORD kPanel = 0xF2131920, kPanelEdge = 0xFFB89A5A, kGold = 0xFFD9BE7F, kText = 0xFFEDE7D6, kDim = 0xFF9AA3AD;
const DWORD kRow = 0xB01E2733, kRowSel = 0xE02E4256, kRowHover = 0xD0263446, kGreen = 0xFF8FD18F, kRed = 0xFFE58A8A, kBlue = 0xFF9CC4EA;

bool build_font(IDirect3DDevice9* dev) {
    HDC dc = CreateCompatibleDC(nullptr);
    if (!dc) return false;
    BITMAPINFO bi; std::memset(&bi, 0, sizeof bi);
    bi.bmiHeader.biSize = sizeof(BITMAPINFOHEADER); bi.bmiHeader.biWidth = kTex; bi.bmiHeader.biHeight = -kTex;
    bi.bmiHeader.biPlanes = 1; bi.bmiHeader.biBitCount = 32; bi.bmiHeader.biCompression = BI_RGB;
    void* bits = nullptr;
    HBITMAP bmp = CreateDIBSection(dc, &bi, DIB_RGB_COLORS, &bits, nullptr, 0);
    if (!bmp || !bits) { DeleteDC(dc); return false; }
    HGDIOBJ oldBmp = SelectObject(dc, bmp);
    const wchar_t* faces[] = { L"Segoe UI", L"Arial", L"Tahoma" };
    HFONT font = nullptr;
    for (const wchar_t* f : faces) {
        font = CreateFontW(-kFontPx, 0, 0, 0, FW_NORMAL, 0, 0, 0, DEFAULT_CHARSET, OUT_TT_PRECIS, CLIP_DEFAULT_PRECIS, ANTIALIASED_QUALITY, DEFAULT_PITCH | FF_DONTCARE, f);
        if (font) break;
    }
    HGDIOBJ oldFont = font ? SelectObject(dc, font) : nullptr;
    SetBkMode(dc, TRANSPARENT);
    SetTextColor(dc, RGB(255, 255, 255));
    std::memset(bits, 0, (size_t)kTex * kTex * 4);
    for (int ch = 0x20; ch < 256; ++ch) {
        if (ch == kSolid || (ch >= 0x7F && ch < 0xA0)) { g_adv[ch] = 0; continue; }
        const int cx = (ch % kGrid) * kCell, cy = (ch / kGrid) * kCell;
        wchar_t wc = (wchar_t)ch;
        TextOutW(dc, cx + 4, cy + 2, &wc, 1);
        ABC abc;
        if (GetCharABCWidthsW(dc, wc, wc, &abc)) g_adv[ch] = (float)(abc.abcA + (int)abc.abcB + abc.abcC);
        else { SIZE sz; GetTextExtentPoint32W(dc, &wc, 1, &sz); g_adv[ch] = (float)sz.cx; }
    }
    GdiFlush();
    bool ok = SUCCEEDED(dev->CreateTexture(kTex, kTex, 1, 0, D3DFMT_A8R8G8B8, D3DPOOL_MANAGED, &g_tex, nullptr)) && g_tex;
    if (ok) {
        D3DLOCKED_RECT lr;
        if (SUCCEEDED(g_tex->LockRect(0, &lr, nullptr, 0))) {
            const uint32_t* src = (const uint32_t*)bits;
            for (int y = 0; y < kTex; ++y) {
                uint32_t* dst = (uint32_t*)((uint8_t*)lr.pBits + (size_t)y * lr.Pitch);
                for (int x = 0; x < kTex; ++x) {
                    const uint32_t p = src[(size_t)y * kTex + x];
                    unsigned a = ((p >> 16) & 255); a = std::max<unsigned>(a, (p >> 8) & 255); a = std::max<unsigned>(a, p & 255);
                    dst[x] = (a << 24) | 0x00FFFFFFu;
                }
            }
            const int sx = (kSolid % kGrid) * kCell, sy = (kSolid / kGrid) * kCell;      // solid cell, fully opaque
            for (int y = 0; y < kCell; ++y) {
                uint32_t* dst = (uint32_t*)((uint8_t*)lr.pBits + (size_t)(sy + y) * lr.Pitch) + sx;
                for (int x = 0; x < kCell; ++x) dst[x] = 0xFFFFFFFFu;
            }
            g_tex->UnlockRect(0);
        } else ok = false;
    }
    if (oldFont) SelectObject(dc, oldFont);
    if (font) DeleteObject(font);
    SelectObject(dc, oldBmp); DeleteObject(bmp); DeleteDC(dc);
    if (!ok && g_tex) { g_tex->Release(); g_tex = nullptr; }
    return ok;
}

struct Batch {
    std::vector<V> v;
    void tri(float x0, float y0, float x1, float y1, float x2, float y2, DWORD c) {
        const float u = ((kSolid % kGrid) * kCell + kCell * .5f) / kTex, w = ((kSolid / kGrid) * kCell + kCell * .5f) / kTex;
        const float px[3] = { x0, x1, x2 }, py[3] = { y0, y1, y2 };
        for (int i = 0; i < 3; ++i) v.push_back({ px[i] - .5f, py[i] - .5f, 0.f, 1.f, c, u, w });
    }
    void quad(float x0, float y0, float x1, float y1, float u0, float v0, float u1, float v1, DWORD c) {
        x0 -= .5f; y0 -= .5f; x1 -= .5f; y1 -= .5f;
        v.push_back({ x0, y0, 0.f, 1.f, c, u0, v0 }); v.push_back({ x1, y0, 0.f, 1.f, c, u1, v0 }); v.push_back({ x1, y1, 0.f, 1.f, c, u1, v1 });
        v.push_back({ x0, y0, 0.f, 1.f, c, u0, v0 }); v.push_back({ x1, y1, 0.f, 1.f, c, u1, v1 }); v.push_back({ x0, y1, 0.f, 1.f, c, u0, v1 });
    }
    void rect(float x, float y, float w, float h, DWORD c) {
        const float u = ((kSolid % kGrid) * kCell + kCell * .5f) / kTex, w2 = ((kSolid / kGrid) * kCell + kCell * .5f) / kTex;
        quad(x, y, x + w, y + h, u, w2, u, w2, c);
    }
    void frame(float x, float y, float w, float h, float t, DWORD c) {
        rect(x, y, w, t, c); rect(x, y + h - t, w, t, c); rect(x, y, t, h, c); rect(x + w - t, y, t, h, c);
    }
    float measure(const std::string& s, float px) {
        px = std::max(px, kMinPx);
        float w = 0; const float k = px / kFontPx;
        for (uint32_t ch : as::utf8_to_latin1(s)) w += g_adv[(ch < 0x20 || ch > 255) ? '?' : ch] * k;
        return w;
    }
    // Draws UTF-8 text with its top-left at (x, y); trims with "..." beyond maxW. Returns the drawn width.
    float text(float x, float y, float px, DWORD c, const std::string& s, float maxW = 1e9f) {
        px = std::max(px, kMinPx);                           // never smaller than readable, even on small screens
        std::vector<uint32_t> cps = as::utf8_to_latin1(s);
        const float k = px / kFontPx;
        float total = 0; for (uint32_t ch : cps) total += g_adv[(ch < 0x20 || ch > 255) ? '?' : ch] * k;
        bool cut = total > maxW;
        const float dotsW = 3 * g_adv['.'] * k;
        float cx = x;
        for (uint32_t ch : cps) {
            if (ch < 0x20 || ch > 255) ch = '?';
            if (ch == kSolid || (ch >= 0x7F && ch < 0xA0)) ch = '?';
            const float adv = g_adv[ch] * k;
            if (cut && cx + adv + dotsW > x + maxW) { for (int i = 0; i < 3; ++i) { glyph('.', cx, y, k, c); cx += g_adv['.'] * k; } return cx - x; }
            glyph(ch, cx, y, k, c);
            cx += adv;
        }
        return cx - x;
    }
    void glyph(uint32_t ch, float x, float y, float k, DWORD c) {
        if (ch == ' ') return;
        const float u0 = (float)((ch % kGrid) * kCell) / kTex, v0 = (float)((ch / kGrid) * kCell) / kTex, d = (float)kCell / kTex;
        quad(x - 4 * k, y - 2 * k, x - 4 * k + kCell * k, y - 2 * k + kCell * k, u0, v0, u0 + d, v0 + d, c);
    }
};

DWORD with_alpha(DWORD c, unsigned a) { return (c & 0x00FFFFFFu) | (a << 24); }

char g_err[112] = "";
void set_err(const char* stage, long hr) { std::snprintf(g_err, sizeof g_err, "%s failed (hr=0x%08lX)", stage, (unsigned long)hr & 0xFFFFFFFFul); }

void compose(Batch& b, const Model& m, const as::Layout& L) {
    const float s = L.scale;
    const as::Config& cfg = *m.cfg;
    // panel
    b.rect(L.panel.x - 6 * s, L.panel.y - 6 * s, L.panel.w + 12 * s, L.panel.h + 12 * s, 0x66000000);
    b.rect(L.panel.x, L.panel.y, L.panel.w, L.panel.h, kPanel);
    b.frame(L.panel.x, L.panel.y, L.panel.w, L.panel.h, 2 * s, kPanelEdge);
    b.rect(L.panel.x + 24 * s, L.header.y + L.header.h - 2 * s, L.panel.w - 48 * s, 1.5f * s, with_alpha(kPanelEdge, 0x90));
    b.text(L.panel.x + 28 * s, L.panel.y + 14 * s, 30 * s, kGold, "ANIMSTANCE");
    b.text(L.panel.x + 30 * s, L.panel.y + 48 * s, 15 * s, kDim, "Animation style per weapon type");
    // close button
    const bool closeHot = m.hover.kind == as::HitKind::Close;
    b.rect(L.closeBtn.x, L.closeBtn.y, L.closeBtn.w, L.closeBtn.h, closeHot ? 0xE0803030 : kRow);
    b.frame(L.closeBtn.x, L.closeBtn.y, L.closeBtn.w, L.closeBtn.h, 1.5f * s, closeHot ? kRed : kPanelEdge);
    b.text(L.closeBtn.x + (L.closeBtn.w - b.measure("X", 20 * s)) * .5f, L.closeBtn.y + 5 * s, 20 * s, kText, "X");
    auto draw_scrollbar = [&](const as::Rect& sb, int total, int vis, int scroll) {
        if (total <= vis || vis <= 0) return;
        b.rect(sb.x, sb.y, sb.w, sb.h, 0x601E2733);
        const float frac = (float)vis / (float)total;
        const float thumbH = std::max(24.f * s, sb.h * frac);
        const float maxScroll = (float)std::max(1, total - vis);
        const float thumbY = sb.y + (sb.h - thumbH) * ((float)scroll / maxScroll);
        b.rect(sb.x + 1.f * s, thumbY, sb.w - 2.f * s, thumbH, with_alpha(kGold, 0xD0));
    };

    // categories (scrolled)
    b.text(L.catList.x + 4 * s, L.catList.y - 24 * s, 14 * s, kDim, "WEAPON");
    for (size_t i = 0; i < L.catRows.size(); ++i) {
        const int idx = L.catScroll + (int)i;
        if (idx < 0 || idx >= (int)cfg.categories.size()) break;
        const as::Rect& r = L.catRows[i];
        const bool sel = idx == m.nav.cat, hot = m.hover.kind == as::HitKind::Category && m.hover.index == idx;
        b.rect(r.x, r.y, r.w, r.h, sel ? kRowSel : (hot ? kRowHover : kRow));
        if (sel) b.rect(r.x, r.y, 4 * s, r.h, kGold);
        const std::string& label = cfg.categories[idx].label;
        const bool inHand = idx == m.equippedCat;
        const float tagW = inHand ? b.measure("IN HAND", 12 * s) + 16 * s : 0.f;
        b.text(r.x + 16 * s, r.y + 9 * s, 21 * s, sel ? kText : 0xFFCBC6B8, label, r.w - 28 * s - tagW);
        if (inHand) {
            b.rect(r.x + r.w - tagW - 8 * s, r.y + 12 * s, tagW, 22 * s, 0xFF1F6F37);
            b.text(r.x + r.w - tagW, r.y + 15 * s, 12 * s, 0xFFFFFFFF, "IN HAND");
        }
    }
    draw_scrollbar(L.catScrollBar, L.catTotal, L.catVisible, L.catScroll);

    // styles of the selected category (scrolled)
    const as::Category& cat = cfg.categories[std::max(0, std::min(m.nav.cat, (int)cfg.categories.size() - 1))];
    const bool stateKnown = m.nativesOk && m.pluginLoaded;
    const int cur = (m.nav.cat < (int)m.current.size()) ? m.current[m.nav.cat] : 0;
    b.text(L.styleList.x + 4 * s, L.styleList.y - 24 * s, 14 * s, kDim, "STYLE");
    for (size_t i = 0; i < L.styleRows.size(); ++i) {
        const int idx = L.styleScroll + (int)i;
        if (idx < 0 || idx >= (int)cat.styles.size()) break;
        const as::Rect& r = L.styleRows[i];
        const bool sel = idx == m.nav.style, hot = m.hover.kind == as::HitKind::Style && m.hover.index == idx, active = stateKnown && idx == cur;
        b.rect(r.x, r.y, r.w, r.h, sel ? kRowSel : (hot ? kRowHover : kRow));
        if (sel) b.frame(r.x, r.y, r.w, r.h, 1.5f * s, with_alpha(kGold, 0xB0));
        const float cx = r.x + 28 * s, cy = r.y + r.h * .5f, rad = 9 * s;
        b.rect(cx - rad, cy - rad, 2 * rad, 2 * rad, active ? kGold : 0xFF4A5666);
        b.rect(cx - rad + 3 * s, cy - rad + 3 * s, 2 * rad - 6 * s, 2 * rad - 6 * s, active ? 0xFF2A2210 : kRow);
        if (active) b.rect(cx - rad + 6 * s, cy - rad + 6 * s, 2 * rad - 12 * s, 2 * rad - 12 * s, kGold);
        const float tagW = active ? b.measure("ACTIVE", 13 * s) + 6 * s : 0.f;
        b.text(r.x + 54 * s, r.y + 9 * s, 22 * s, active ? kText : 0xFFCBC6B8, cat.styles[idx].name, r.w - 70 * s - tagW);
        if (active) b.text(r.x + r.w - tagW - 14 * s, r.y + 14 * s, 13 * s, kGreen, "ACTIVE");
    }
    draw_scrollbar(L.styleScrollBar, L.styleTotal, L.styleVisible, L.styleScroll);
    // footer
    DWORD sc = kDim;
    switch (m.statusKind) { case StatusKind::Ok: sc = kGreen; break; case StatusKind::Error: sc = kRed; break; case StatusKind::Pending: sc = kBlue; break; default: break; }
    std::string status = m.status;
    if (!m.nativesOk) status = "Game functions did not match this Skyrim build; switching is disabled (see AnimStance.log)";
    else if (!m.pluginLoaded) status = "The selector plugin '" + cfg.plugin + "' is not loaded";
    DWORD stc = (!m.nativesOk || !m.pluginLoaded) ? kRed : sc;
    b.rect(L.footer.x, L.footer.y, L.footer.w, 1.5f * s, with_alpha(kPanelEdge, 0x90));
    b.text(L.footer.x + 4 * s, L.footer.y + 10 * s, 18 * s, stc, status, L.footer.w - 8 * s);
    b.text(L.footer.x + 4 * s, L.footer.y + 38 * s, 15 * s, kDim, "Click/Wheel: select & scroll   |   Drag title/corner: move/resize   |   Esc: close", L.footer.w - 8 * s);
    // resize grip
    const DWORD gripCol = (m.hover.kind == as::HitKind::ResizeGrip) ? kGold : with_alpha(kPanelEdge, 0xB0);
    b.tri(L.resizeGrip.x + L.resizeGrip.w - 2 * s, L.resizeGrip.y + 4 * s, L.resizeGrip.x + 4 * s, L.resizeGrip.y + L.resizeGrip.h - 2 * s, L.resizeGrip.x + L.resizeGrip.w - 2 * s, L.resizeGrip.y + L.resizeGrip.h - 2 * s, gripCol);
    b.text(L.footer.x + 4 * s, L.footer.y + 58 * s, 14 * s, kDim, "If a change does not show, sheathe and draw the weapon again.", L.footer.w - 8 * s);
    // pointer (only when the OS cursor is hidden)
    if (m.drawPointer && m.pointerX >= 0) {
        const float x = m.pointerX, y = m.pointerY;
        b.tri(x - 1 * s, y - 1 * s, x - 1 * s, y + 24 * s, x + 17 * s, y + 17 * s, 0xFF000000);
        b.tri(x, y, x, y + 21 * s, x + 14 * s, y + 15 * s, 0xFFFFFFFF);
    }
}

void set_states(IDirect3DDevice9* d, int w, int h) {
    d->SetVertexShader(nullptr); d->SetPixelShader(nullptr); d->SetFVF(kFVF);
    d->SetTexture(0, g_tex); d->SetTexture(1, nullptr);
    d->SetTextureStageState(0, D3DTSS_COLOROP, D3DTOP_MODULATE); d->SetTextureStageState(0, D3DTSS_COLORARG1, D3DTA_TEXTURE); d->SetTextureStageState(0, D3DTSS_COLORARG2, D3DTA_DIFFUSE);
    d->SetTextureStageState(0, D3DTSS_ALPHAOP, D3DTOP_MODULATE); d->SetTextureStageState(0, D3DTSS_ALPHAARG1, D3DTA_TEXTURE); d->SetTextureStageState(0, D3DTSS_ALPHAARG2, D3DTA_DIFFUSE);
    d->SetTextureStageState(1, D3DTSS_COLOROP, D3DTOP_DISABLE); d->SetTextureStageState(1, D3DTSS_ALPHAOP, D3DTOP_DISABLE);
    d->SetSamplerState(0, D3DSAMP_MINFILTER, D3DTEXF_LINEAR); d->SetSamplerState(0, D3DSAMP_MAGFILTER, D3DTEXF_LINEAR); d->SetSamplerState(0, D3DSAMP_MIPFILTER, D3DTEXF_NONE);
    d->SetSamplerState(0, D3DSAMP_ADDRESSU, D3DTADDRESS_CLAMP); d->SetSamplerState(0, D3DSAMP_ADDRESSV, D3DTADDRESS_CLAMP);
    d->SetRenderState(D3DRS_ZENABLE, D3DZB_FALSE); d->SetRenderState(D3DRS_ZWRITEENABLE, FALSE); d->SetRenderState(D3DRS_CULLMODE, D3DCULL_NONE);
    d->SetRenderState(D3DRS_ALPHABLENDENABLE, TRUE); d->SetRenderState(D3DRS_SRCBLEND, D3DBLEND_SRCALPHA); d->SetRenderState(D3DRS_DESTBLEND, D3DBLEND_INVSRCALPHA);
    d->SetRenderState(D3DRS_SEPARATEALPHABLENDENABLE, FALSE); d->SetRenderState(D3DRS_BLENDOP, D3DBLENDOP_ADD);
    d->SetRenderState(D3DRS_ALPHATESTENABLE, FALSE); d->SetRenderState(D3DRS_STENCILENABLE, FALSE); d->SetRenderState(D3DRS_SCISSORTESTENABLE, FALSE);
    d->SetRenderState(D3DRS_FOGENABLE, FALSE); d->SetRenderState(D3DRS_LIGHTING, FALSE); d->SetRenderState(D3DRS_SPECULARENABLE, FALSE);
    d->SetRenderState(D3DRS_FILLMODE, D3DFILL_SOLID); d->SetRenderState(D3DRS_SHADEMODE, D3DSHADE_GOURAUD);
    d->SetRenderState(D3DRS_SRGBWRITEENABLE, FALSE); d->SetRenderState(D3DRS_COLORWRITEENABLE, 0xF);
    D3DVIEWPORT9 vp = { 0, 0, (DWORD)w, (DWORD)h, 0.f, 1.f };
    d->SetViewport(&vp);
}

} // namespace

bool draw(IDirect3DDevice9* dev, int width, int height, const Model& m, const as::Layout& layout) {
    if (!dev || !m.cfg || m.cfg->categories.empty()) return false;
    if (g_texDev != dev) { release(); g_fontTried = false; g_texDev = dev; }
    if (!g_tex) {
        if (g_fontTried) return false;                       // do not retry the atlas every frame
        g_fontTried = true;
        if (!build_font(dev)) { std::snprintf(g_err, sizeof g_err, "font atlas could not be built"); aslog("ui: font atlas could not be built"); return false; }
        aslog("ui: font atlas built");
    }
    Batch b; b.v.reserve(4096);
    compose(b, m, layout);
    if (b.v.empty()) return true;
    IDirect3DStateBlock9* sb = nullptr;
    HRESULT hr = dev->CreateStateBlock(D3DSBT_ALL, &sb);
    if (FAILED(hr) || !sb) { set_err("CreateStateBlock", hr); return false; }
    sb->Capture();
    // The host may call us from inside its own scene (BeginScene then answers D3DERR_INVALIDCALL). That is fine:
    // draw inside it and leave the EndScene to its owner. Only end a scene that we began ourselves.
    const bool began = SUCCEEDED(dev->BeginScene());
    set_states(dev, width, height);
    hr = dev->DrawPrimitiveUP(D3DPT_TRIANGLELIST, (UINT)(b.v.size() / 3), b.v.data(), sizeof(V));
    const bool ok = SUCCEEDED(hr);
    if (!ok) set_err("DrawPrimitiveUP", hr);
    if (began) dev->EndScene();
    sb->Apply();                                            // always restore the game's state, even after a failure
    sb->Release();
    return ok;
}

const char* last_error() { return g_err; }

void release() {
    if (g_tex) { g_tex->Release(); g_tex = nullptr; }
    g_texDev = nullptr;
}

} // namespace ui
