#include "render.h"
#include "log.h"
#include <d3d9.h>
#include <windows.h>
#include <algorithm>
#include <cstdint>
#include <cstdio>
#include <cmath>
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
IDirect3DTexture9* g_listTex = nullptr;
IDirect3DDevice9*  g_texDev = nullptr;
float              g_adv[256];
float              g_listAdv[256];
bool               g_fontTried = false;

const DWORD kPanel = 0xF2131920, kPanelEdge = 0xFFB89A5A, kGold = 0xFFD9BE7F, kText = 0xFFEDE7D6, kDim = 0xFF9AA3AD;
const DWORD kRow = 0xB01E2733, kRowSel = 0xE02E4256, kRowHover = 0xD0263446, kGreen = 0xFF8FD18F, kRed = 0xFFE58A8A, kBlue = 0xFF9CC4EA;

bool build_font_atlas(IDirect3DDevice9* dev, const wchar_t* const* faces, int faceCount, int weight,
                      IDirect3DTexture9** outTex, float outAdv[256]) {
    HDC dc = CreateCompatibleDC(nullptr);
    if (!dc) return false;
    BITMAPINFO bi; std::memset(&bi, 0, sizeof bi);
    bi.bmiHeader.biSize = sizeof(BITMAPINFOHEADER); bi.bmiHeader.biWidth = kTex; bi.bmiHeader.biHeight = -kTex;
    bi.bmiHeader.biPlanes = 1; bi.bmiHeader.biBitCount = 32; bi.bmiHeader.biCompression = BI_RGB;
    void* bits = nullptr;
    HBITMAP bmp = CreateDIBSection(dc, &bi, DIB_RGB_COLORS, &bits, nullptr, 0);
    if (!bmp || !bits) { DeleteDC(dc); return false; }
    HGDIOBJ oldBmp = SelectObject(dc, bmp);
    HFONT font = nullptr;
    for (int i = 0; i < faceCount; ++i) {
        font = CreateFontW(-kFontPx, 0, 0, 0, weight, 0, 0, 0, DEFAULT_CHARSET, OUT_TT_PRECIS,
                           CLIP_DEFAULT_PRECIS, ANTIALIASED_QUALITY, DEFAULT_PITCH | FF_DONTCARE, faces[i]);
        if (font) break;
    }
    HGDIOBJ oldFont = font ? SelectObject(dc, font) : nullptr;
    SetBkMode(dc, TRANSPARENT);
    SetTextColor(dc, RGB(255, 255, 255));
    std::memset(bits, 0, (size_t)kTex * kTex * 4);
    for (int ch = 0x20; ch < 256; ++ch) {
        if (ch == kSolid || (ch >= 0x7F && ch < 0xA0)) { outAdv[ch] = 0; continue; }
        const int cx = (ch % kGrid) * kCell, cy = (ch / kGrid) * kCell;
        wchar_t wc = (wchar_t)ch;
        TextOutW(dc, cx + 4, cy + 2, &wc, 1);
        ABC abc;
        if (GetCharABCWidthsW(dc, wc, wc, &abc)) outAdv[ch] = (float)(abc.abcA + (int)abc.abcB + abc.abcC);
        else { SIZE sz; GetTextExtentPoint32W(dc, &wc, 1, &sz); outAdv[ch] = (float)sz.cx; }
    }
    GdiFlush();
    IDirect3DTexture9* tex = nullptr;
    bool ok = SUCCEEDED(dev->CreateTexture(kTex, kTex, 1, 0, D3DFMT_A8R8G8B8, D3DPOOL_MANAGED, &tex, nullptr)) && tex;
    if (ok) {
        D3DLOCKED_RECT lr;
        if (SUCCEEDED(tex->LockRect(0, &lr, nullptr, 0))) {
            const uint32_t* src = (const uint32_t*)bits;
            for (int y = 0; y < kTex; ++y) {
                uint32_t* dst = (uint32_t*)((uint8_t*)lr.pBits + (size_t)y * lr.Pitch);
                for (int x = 0; x < kTex; ++x) {
                    const uint32_t p = src[(size_t)y * kTex + x];
                    unsigned a = ((p >> 16) & 255); a = std::max<unsigned>(a, (p >> 8) & 255); a = std::max<unsigned>(a, p & 255);
                    dst[x] = (a << 24) | 0x00FFFFFFu;
                }
            }
            const int sx = (kSolid % kGrid) * kCell, sy = (kSolid / kGrid) * kCell;
            for (int y = 0; y < kCell; ++y) {
                uint32_t* dst = (uint32_t*)((uint8_t*)lr.pBits + (size_t)(sy + y) * lr.Pitch) + sx;
                for (int x = 0; x < kCell; ++x) dst[x] = 0xFFFFFFFFu;
            }
            tex->UnlockRect(0);
        } else ok = false;
    }
    if (oldFont) SelectObject(dc, oldFont);
    if (font) DeleteObject(font);
    SelectObject(dc, oldBmp); DeleteObject(bmp); DeleteDC(dc);
    if (!ok && tex) { tex->Release(); tex = nullptr; }
    *outTex = tex;
    return ok;
}

bool build_font(IDirect3DDevice9* dev) {
    const wchar_t* titleFaces[] = { L"Georgia", L"Palatino Linotype", L"Book Antiqua", L"Times New Roman", L"Segoe UI" };
    const wchar_t* listFaces[]  = { L"Trebuchet MS", L"Calibri", L"Verdana", L"Segoe UI", L"Arial" };
    if (!build_font_atlas(dev, titleFaces, 5, 600, &g_tex, g_adv)) return false;
    if (!build_font_atlas(dev, listFaces, 5, FW_NORMAL, &g_listTex, g_listAdv)) {
        g_listTex = g_tex;
        std::memcpy(g_listAdv, g_adv, sizeof(g_adv));
    }
    return true;
}

struct Batch {
    std::vector<V> v;
    const float* fontAdv = g_adv;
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
        for (uint32_t ch : as::utf8_to_latin1(s)) w += fontAdv[(ch < 0x20 || ch > 255) ? '?' : ch] * k;
        return w;
    }
    // Draws UTF-8 text with its top-left at (x, y); trims with "..." beyond maxW. Returns the drawn width.
    float text(float x, float y, float px, DWORD c, const std::string& s, float maxW = 1e9f) {
        px = std::max(px, kMinPx);                           // never smaller than readable, even on small screens
        std::vector<uint32_t> cps = as::utf8_to_latin1(s);
        const float k = px / kFontPx;
        float total = 0; for (uint32_t ch : cps) total += fontAdv[(ch < 0x20 || ch > 255) ? '?' : ch] * k;
        bool cut = total > maxW;
        const float dotsW = 3 * fontAdv['.'] * k;
        float cx = x;
        for (uint32_t ch : cps) {
            if (ch < 0x20 || ch > 255) ch = '?';
            if (ch == kSolid || (ch >= 0x7F && ch < 0xA0)) ch = '?';
            const float adv = fontAdv[ch] * k;
            if (cut && cx + adv + dotsW > x + maxW) { for (int i = 0; i < 3; ++i) { glyph('.', cx, y, k, c); cx += fontAdv['.'] * k; } return cx - x; }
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

std::string dik_label(int scan) {
    if (scan <= 0) return "None";
    if (scan >= 0x1000) {
        int m = scan - 0x1000;
        switch (m) {
            case 0x0001: return "Pad Up"; case 0x0002: return "Pad Down";
            case 0x0004: return "Pad Left"; case 0x0008: return "Pad Right";
            case 0x0010: return "Pad Start"; case 0x0020: return "Pad Back";
            case 0x0040: return "Pad L3"; case 0x0080: return "Pad R3";
            case 0x0100: return "Pad LB"; case 0x0200: return "Pad RB";
            case 0x1000: return "Pad A"; case 0x2000: return "Pad B";
            case 0x4000: return "Pad X"; case 0x8000: return "Pad Y";
            default: { char buf[24]; std::snprintf(buf, sizeof buf, "Pad 0x%X", m); return buf; }
        }
    }
    if (scan >= 256) return "Mouse" + std::to_string(scan - 256);
    if (scan >= 59 && scan <= 68) return "F" + std::to_string(scan - 58);
    if (scan == 87) return "F11";
    if (scan == 88) return "F12";
    switch (scan) {
        case 2: return "1"; case 3: return "2"; case 4: return "3"; case 5: return "4"; case 6: return "5";
        case 7: return "6"; case 8: return "7"; case 9: return "8"; case 10: return "9"; case 11: return "0";
        case 12: return "-"; case 13: return "="; case 15: return "Tab";
        case 16: return "Q"; case 17: return "W"; case 18: return "E"; case 19: return "R"; case 20: return "T";
        case 21: return "Y"; case 22: return "U"; case 23: return "I"; case 24: return "O"; case 25: return "P";
        case 30: return "A"; case 31: return "S"; case 32: return "D"; case 33: return "F"; case 34: return "G";
        case 35: return "H"; case 36: return "J"; case 37: return "K"; case 38: return "L";
        case 41: return "~"; case 42: return "LShift"; case 43: return "\\";
        case 44: return "Z"; case 45: return "X"; case 46: return "C"; case 47: return "V"; case 48: return "B";
        case 49: return "N"; case 50: return "M"; case 54: return "RShift";
        case 56: return "LAlt"; case 57: return "Space"; case 58: return "Caps";
        case 156: return "NumEnter"; case 184: return "RAlt"; case 199: return "Home";
        case 201: return "PgUp"; case 207: return "End"; case 209: return "PgDn";
        case 210: return "Ins"; case 211: return "Del";
        default: return "DIK_" + std::to_string(scan);
    }
}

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
    // Header Tabs: MAIN (0) | SETTINGS (1)
    const char* tabLabels[2] = { "MAIN", "SETTINGS" };
    for (int i = 0; i < 2; ++i) {
        const as::Rect& tb = L.tabBtns[i];
        const bool tAct = (m.activeTab == i);
        const bool tHot = (m.hover.kind == as::HitKind::TabBtn && m.hover.index == i);
        b.rect(tb.x, tb.y, tb.w, tb.h, tAct ? kRowSel : (tHot ? kRowHover : kRow));
        b.frame(tb.x, tb.y, tb.w, tb.h, tAct ? 1.8f * s : 1.f * s, tAct ? kGold : with_alpha(kPanelEdge, 0x80));
        const float tw = b.measure(tabLabels[i], 14 * s);
        b.text(tb.x + (tb.w - tw) * .5f, tb.y + 7 * s, 14 * s, tAct ? kGold : kText, tabLabels[i]);
    }

    auto draw_scrollbar = [&](const as::Rect& sb, int total, int vis, int scroll) {
        if (total <= vis || vis <= 0) return;
        b.rect(sb.x, sb.y, sb.w, sb.h, 0x601E2733);
        const float frac = (float)vis / (float)total;
        const float thumbH = std::max(24.f * s, sb.h * frac);
        const float maxScroll = (float)std::max(1, total - vis);
        const float thumbY = sb.y + (sb.h - thumbH) * ((float)scroll / maxScroll);
        b.rect(sb.x + 1.f * s, thumbY, sb.w - 2.f * s, thumbH, with_alpha(kGold, 0xD0));
    };

    if (m.activeTab == 0) {
        // Tab 0: MAIN (clean 2-column WEAPON | STYLE)
        b.text(L.catList.x + 4 * s, L.catList.y - 24 * s, 14 * s, m.nav.focusCol == 0 ? kGold : kDim, "WEAPON");
        for (size_t i = 0; i < L.catRows.size(); ++i) {
            const int idx = L.catScroll + (int)i;
            if (idx < 0 || idx >= (int)cfg.categories.size()) break;
            const as::Rect& r = L.catRows[i];
            const bool sel = idx == m.nav.cat, hot = m.hover.kind == as::HitKind::Category && m.hover.index == idx;
            b.rect(r.x, r.y, r.w, r.h, sel ? kRowSel : (hot ? kRowHover : kRow));
            if (sel) b.rect(r.x, r.y, 4 * s, r.h, kGold);
            if (sel && m.nav.focusCol == 0) b.frame(r.x, r.y, r.w, r.h, 1.5f * s, with_alpha(kGold, 0xB0));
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

        const as::Category& cat = cfg.categories[std::max(0, std::min(m.nav.cat, (int)cfg.categories.size() - 1))];
        const bool stateKnown = m.nativesOk && m.pluginLoaded;
        const int cur = (m.nav.cat < (int)m.current.size()) ? m.current[m.nav.cat] : 0;
        b.text(L.styleList.x + 4 * s, L.styleList.y - 24 * s, 14 * s, m.nav.focusCol == 1 ? kGold : kDim, "STYLE");
        for (size_t i = 0; i < L.styleRows.size(); ++i) {
            const int idx = L.styleScroll + (int)i;
            if (idx < 0 || idx >= (int)cat.styles.size()) break;
            const as::Rect& r = L.styleRows[i];
            const bool sel = idx == m.nav.style, hot = m.hover.kind == as::HitKind::Style && m.hover.index == idx, active = stateKnown && idx == cur;
            b.rect(r.x, r.y, r.w, r.h, sel ? kRowSel : (hot ? kRowHover : kRow));
            if (sel && m.nav.focusCol == 1) b.frame(r.x, r.y, r.w, r.h, 1.5f * s, with_alpha(kGold, 0xB0));
            const float cx = r.x + 28 * s, cy = r.y + r.h * .5f, rad = 9 * s;
            b.rect(cx - rad, cy - rad, 2 * rad, 2 * rad, active ? kGold : 0xFF4A5666);
            b.rect(cx - rad + 3 * s, cy - rad + 3 * s, 2 * rad - 6 * s, 2 * rad - 6 * s, active ? 0xFF2A2210 : kRow);
            if (active) b.rect(cx - rad + 6 * s, cy - rad + 6 * s, 2 * rad - 12 * s, 2 * rad - 12 * s, kGold);
            const float tagW = active ? b.measure("ACTIVE", 13 * s) + 6 * s : 0.f;
            b.text(r.x + 54 * s, r.y + 9 * s, 22 * s, active ? kText : 0xFFCBC6B8, cat.styles[idx].name, r.w - 70 * s - tagW);
            if (active) b.text(r.x + r.w - tagW - 14 * s, r.y + 14 * s, 13 * s, kGreen, "ACTIVE");
        }
        draw_scrollbar(L.styleScrollBar, L.styleTotal, L.styleVisible, L.styleScroll);
    } else {
        // Tab 1: SETTINGS (Quick Key + Modifier + Hold Mode + HUD Style + Edit HUD)
        const float sx0 = L.panel.x + 36.f * s;
        b.text(sx0, L.settingsKeyBtn.y + 9 * s, 17 * s, kText, "Quick Key:");
        const bool kHot = (m.hover.kind == as::HitKind::QuickKeyBtn);
        b.rect(L.settingsKeyBtn.x, L.settingsKeyBtn.y, L.settingsKeyBtn.w, L.settingsKeyBtn.h, m.capturingQuickKey ? kRowSel : (kHot ? kRowHover : kRow));
        b.frame(L.settingsKeyBtn.x, L.settingsKeyBtn.y, L.settingsKeyBtn.w, L.settingsKeyBtn.h, 1.5f * s, m.capturingQuickKey ? kGold : kPanelEdge);
        b.text(L.settingsKeyBtn.x + 14 * s, L.settingsKeyBtn.y + 9 * s, 16 * s, m.capturingQuickKey ? kGold : kText,
               m.capturingQuickKey ? "Press any input..." : dik_label(cfg.quickHotkeyScan), L.settingsKeyBtn.w - 20 * s);

        b.text(sx0, L.settingsModBtn.y + 9 * s, 17 * s, kText, "Modifier (optional):");
        const bool mHot = (m.hover.kind == as::HitKind::SettingsModBtn);
        b.rect(L.settingsModBtn.x, L.settingsModBtn.y, L.settingsModBtn.w, L.settingsModBtn.h, m.capturingModKey ? kRowSel : (mHot ? kRowHover : kRow));
        b.frame(L.settingsModBtn.x, L.settingsModBtn.y, L.settingsModBtn.w, L.settingsModBtn.h, 1.5f * s, m.capturingModKey ? kGold : kPanelEdge);
        b.text(L.settingsModBtn.x + 14 * s, L.settingsModBtn.y + 9 * s, 16 * s, m.capturingModKey ? kGold : kText,
               m.capturingModKey ? "Press modifier (Esc=None)" : dik_label(cfg.quickHotkeyMod), L.settingsModBtn.w - 20 * s);

        b.text(sx0, L.settingsHoldBtn.y + 9 * s, 17 * s, kText, "Trigger Mode:");
        const bool hHot = (m.hover.kind == as::HitKind::SettingsHoldBtn);
        b.rect(L.settingsHoldBtn.x, L.settingsHoldBtn.y, L.settingsHoldBtn.w, L.settingsHoldBtn.h, hHot ? kRowHover : kRow);
        b.frame(L.settingsHoldBtn.x, L.settingsHoldBtn.y, L.settingsHoldBtn.w, L.settingsHoldBtn.h, 1.5f * s, kPanelEdge);
        b.text(L.settingsHoldBtn.x + 14 * s, L.settingsHoldBtn.y + 9 * s, 16 * s, kGold,
               cfg.quickHotkeyHold ? "Hold (2 seconds)" : "Tap / Click", L.settingsHoldBtn.w - 20 * s);

        b.text(sx0, L.quickModeBtns[0].y + 9 * s, 17 * s, kText, "HUD Style:");
        const char* qLabels[3] = { "Showcase", "Bar", "Wheel" };
        const int curQ = (int)cfg.quickMode;
        for (int i = 0; i < 3; ++i) {
            const as::Rect& qb = L.quickModeBtns[i];
            const bool qAct = (curQ == i);
            const bool qHot = (m.hover.kind == as::HitKind::QuickModeBtn && m.hover.index == i);
            b.rect(qb.x, qb.y, qb.w, qb.h, qAct ? kRowSel : (qHot ? kRowHover : kRow));
            b.frame(qb.x, qb.y, qb.w, qb.h, qAct ? 1.8f * s : 1.f * s, qAct ? kGold : with_alpha(kPanelEdge, 0x80));
            const float tw = b.measure(qLabels[i], 15 * s);
            b.text(qb.x + (qb.w - tw) * .5f, qb.y + 9 * s, 15 * s, qAct ? kGold : kText, qLabels[i]);
        }

        const bool eHot = (m.hover.kind == as::HitKind::SettingsEditHudBtn);
        b.rect(L.settingsEditHudBtn.x, L.settingsEditHudBtn.y, L.settingsEditHudBtn.w, L.settingsEditHudBtn.h, eHot ? kRowSel : 0xE01F3247);
        b.frame(L.settingsEditHudBtn.x, L.settingsEditHudBtn.y, L.settingsEditHudBtn.w, L.settingsEditHudBtn.h, 2.f * s, kGold);
        const char* eTxt = "Edit HUD Position & Scale";
        const float ew = b.measure(eTxt, 17 * s);
        b.text(L.settingsEditHudBtn.x + (L.settingsEditHudBtn.w - ew) * .5f, L.settingsEditHudBtn.y + 12 * s, 17 * s, kGold, eTxt);
    }

    // footer
    DWORD sc = kDim;
    switch (m.statusKind) { case StatusKind::Ok: sc = kGreen; break; case StatusKind::Error: sc = kRed; break; case StatusKind::Pending: sc = kBlue; break; default: break; }
    std::string status = m.status;
    if (!m.nativesOk) status = "Game functions did not match this Skyrim build; switching is disabled (see AnimStance.log)";
    else if (!m.pluginLoaded) status = "The selector plugin '" + cfg.plugin + "' is not loaded";
    DWORD stc = (!m.nativesOk || !m.pluginLoaded) ? kRed : sc;
    b.rect(L.footer.x, L.footer.y, L.footer.w, 1.5f * s, with_alpha(kPanelEdge, 0x90));
    b.text(L.footer.x + 4 * s, L.footer.y + 10 * s, 18 * s, stc, status, L.footer.w - 8 * s);
    b.text(L.footer.x + 4 * s, L.footer.y + 38 * s, 15 * s, kDim, "Arrows: Left/Right column, Up/Down move   |   Wheel: scroll   |   Drag title/corner", L.footer.w - 8 * s);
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


float ui_scale(int height) {
    float s = (float)height / 1080.f;
    if (s < 0.6f) s = 0.6f;
    if (s > 2.0f) s = 2.0f;
    return s;
}


void draw_rot_rect(Batch& b, float cx, float cy, float len, float wid, float ang, DWORD c) {
    const float ca = std::cos(ang), sa = std::sin(ang);
    const float hl = len * 0.5f, hw = wid * 0.5f;
    const float dxL = ca * hl, dyL = sa * hl;
    const float dxW = -sa * hw, dyW = ca * hw;
    const float x0 = cx - dxL - dxW, y0 = cy - dyL - dyW;
    const float x1 = cx + dxL - dxW, y1 = cy + dyL - dyW;
    const float x2 = cx + dxL + dxW, y2 = cy + dyL + dyW;
    const float x3 = cx - dxL + dxW, y3 = cy - dyL + dyW;
    b.tri(x0, y0, x1, y1, x2, y2, c);
    b.tri(x0, y0, x2, y2, x3, y3, c);
}

void draw_disc(Batch& b, float cx, float cy, float r, DWORD col, int segs = 20) {
    const float twoPi = 6.28318530718f;
    for (int k = 0; k < segs; ++k) {
        float a0 = twoPi * k / segs, a1 = twoPi * (k + 1) / segs;
        b.tri(cx, cy, cx + std::cos(a0) * r, cy + std::sin(a0) * r,
              cx + std::cos(a1) * r, cy + std::sin(a1) * r, col);
    }
}

void draw_sword_shape(Batch& b, float cx, float cy, float s, float scaleLen, float ang, bool thin) {
    const DWORD shadow = 0x55000000;
    const DWORD bladeDark = 0xFF8C97A4, bladeMid = 0xFFD2DBE4, bladeHi = 0xFFF7FBFF, fuller = 0xFF6B7786;
    const DWORD guardDark = 0xFF8C6B2D, guardGold = 0xFFE3C479, grip = 0xFF4D2E18, gripWrap = 0xFF7B4E2D;
    const float ca = std::cos(ang), sa = std::sin(ang);
    const float nx = -sa, ny = ca;
    const float bw = (thin ? 8.5f : 15.5f) * s;
    const float bl = 128.f * s * scaleLen;
    const float bcx = cx + ca * 20.f * s, bcy = cy + sa * 20.f * s;

    // Soft drop shadow
    draw_rot_rect(b, bcx + 3 * s, bcy + 4 * s, bl + 16 * s, bw + 3 * s, ang, shadow);
    // Blade halves (beveled lighting)
    draw_rot_rect(b, bcx - nx * bw * 0.25f, bcy - ny * bw * 0.25f, bl, bw * 0.5f, ang, bladeDark);
    draw_rot_rect(b, bcx + nx * bw * 0.25f, bcy + ny * bw * 0.25f, bl, bw * 0.5f, ang, bladeMid);
    draw_rot_rect(b, bcx + nx * bw * 0.42f, bcy + ny * bw * 0.42f, bl * 0.98f, bw * 0.14f, ang, bladeHi);
    // Central fuller groove
    draw_rot_rect(b, bcx - ca * bl * 0.06f, bcy - sa * bl * 0.06f, bl * 0.68f, bw * 0.18f, ang, fuller);
    // Tapered spear point
    const float tipBX = bcx + ca * bl * 0.5f, tipBY = bcy + sa * bl * 0.5f;
    const float tipLen = (thin ? 28.f : 26.f) * s;
    b.tri(tipBX - nx * bw * 0.5f, tipBY - ny * bw * 0.5f, tipBX, tipBY, tipBX + ca * tipLen, tipBY + sa * tipLen, bladeDark);
    b.tri(tipBX, tipBY, tipBX + nx * bw * 0.5f, tipBY + ny * bw * 0.5f, tipBX + ca * tipLen, tipBY + sa * tipLen, bladeHi);
    // Ornate crossguard
    const float gx = bcx - ca * bl * 0.5f, gy = bcy - sa * bl * 0.5f;
    const float gw = (thin ? 30.f : 50.f) * s;
    draw_rot_rect(b, gx + 2 * s, gy + 3 * s, 9.f * s, gw + 4 * s, ang, shadow);
    draw_rot_rect(b, gx, gy, 8.5f * s, gw, ang, guardDark);
    draw_rot_rect(b, gx + ca * 1.5f * s, gy + sa * 1.5f * s, 4.5f * s, gw * 0.94f, ang, guardGold);
    draw_disc(b, gx + nx * gw * 0.52f, gy + ny * gw * 0.52f, 4.5f * s, guardGold, 10);
    draw_disc(b, gx - nx * gw * 0.52f, gy - ny * gw * 0.52f, 4.5f * s, guardGold, 10);
    // Leather-wrapped grip
    const float hx = gx - ca * 19.f * s, hy = gy - sa * 19.f * s;
    draw_rot_rect(b, hx, hy, 31.f * s, 8.5f * s, ang, grip);
    for (int i = -2; i <= 2; ++i)
        draw_rot_rect(b, hx + ca * (i * 6.f * s), hy + sa * (i * 6.f * s), 2.5f * s, 9.2f * s, ang, gripWrap);
    // Diamond/round pommel
    const float px = gx - ca * 38.f * s, py = gy - sa * 38.f * s;
    draw_disc(b, px + 2 * s, py + 2 * s, 8.f * s, shadow, 12);
    draw_disc(b, px, py, 7.5f * s, guardDark, 12);
    draw_disc(b, px, py, 5.2f * s, guardGold, 12);
}

void draw_weapon_render(Batch& b, float cx, float cy, float s, const std::string& catId) {
    const DWORD steelDark = 0xFF7D8896, steel = 0xFFD0DAE4, steelHi = 0xFFFFFFFF;
    const DWORD woodDark = 0xFF472A14, wood = 0xFF7A4C2A, gold = 0xFFE3C479, goldDark = 0xFF8C6B2D;
    const bool isDual = catId.find("Dual") != std::string::npos;
    const bool hasShield = catId.find("Shield") != std::string::npos;
    const bool hasMagic = catId.find("Magic") != std::string::npos;
    const float wCX = (hasShield || hasMagic) ? (cx + 42.f * s) : cx;
    const float wCY = (hasShield || hasMagic) ? (cy - 4.f * s) : cy;

    // Subtle radial halo behind the weapon silhouette (no box/square!)
    draw_disc(b, cx, cy, 102.f * s, 0x22D9BE7F, 32);
    draw_disc(b, cx, cy, 72.f * s, 0x181B2C46, 28);

    if (catId == "Unarmed" || catId == "AAClaw") {
        // Armored gauntlet / claw with bevels
        b.rect(cx - 32 * s + 3 * s, cy - 18 * s + 4 * s, 64 * s, 54 * s, 0x55000000);
        b.rect(cx - 32 * s, cy - 18 * s, 64 * s, 54 * s, steelDark);
        b.rect(cx - 28 * s, cy - 14 * s, 56 * s, 46 * s, 0xFF56606D);
        b.frame(cx - 32 * s, cy - 18 * s, 64 * s, 54 * s, 2.5f * s, gold);
        b.rect(cx - 26 * s, cy + 16 * s, 52 * s, 6 * s, goldDark);
        for (int i = 0; i < 4; ++i) {
            float fx = cx - 26 * s + i * 14 * s;
            b.rect(fx, cy - 38 * s, 10 * s, 22 * s, steel);
            b.rect(fx + 2 * s, cy - 36 * s, 3 * s, 18 * s, steelHi);
            if (catId == "AAClaw") {
                b.tri(fx, cy - 38 * s, fx + 10 * s, cy - 38 * s, fx + 7 * s, cy - 78 * s, steel);
                b.tri(fx + 4 * s, cy - 38 * s, fx + 10 * s, cy - 38 * s, fx + 7 * s, cy - 78 * s, steelHi);
            }
        }
        return;
    }
    if (catId == "Bow") {
        // Elegant recurve bow with shadowed limbs, wrapped riser, string and nocked feathered arrow
        const float br = 82.f * s, bx = cx - 28 * s;
        for (int k = -11; k < 11; ++k) {
            float a0 = k * 0.115f, a1 = (k + 1) * 0.115f;
            float t = (k < 0 ? -k : k) / 11.f;
            float w = (8.5f - t * 3.5f) * s;
            float x0 = bx + std::cos(a0) * br, y0 = cy + std::sin(a0) * br;
            float x1 = bx + std::cos(a1) * br, y1 = cy + std::sin(a1) * br;
            float ix0 = bx + std::cos(a0) * (br - w), iy0 = cy + std::sin(a0) * (br - w);
            float ix1 = bx + std::cos(a1) * (br - w), iy1 = cy + std::sin(a1) * (br - w);
            b.tri(x0 + 3 * s, y0 + 3 * s, ix0 + 3 * s, iy0 + 3 * s, x1 + 3 * s, y1 + 3 * s, 0x44000000);
            b.tri(x0, y0, ix0, iy0, x1, y1, (k < 0) ? wood : woodDark);
            b.tri(ix0, iy0, ix1, iy1, x1, y1, wood);
        }
        // Riser gold grip
        b.rect(bx + br - 10 * s, cy - 18 * s, 12 * s, 36 * s, goldDark);
        b.rect(bx + br - 8 * s, cy - 14 * s, 8 * s, 28 * s, gold);
        // Bowstring
        const float sx = bx + std::cos(1.26f) * (br - 3 * s);
        const float syTop = cy - std::sin(1.26f) * (br - 3 * s), syBot = cy + std::sin(1.26f) * (br - 3 * s);
        b.tri(sx, syTop, sx + 2.5f * s, syTop, sx, syBot, 0xFFE5DFD0);
        b.tri(sx + 2.5f * s, syTop, sx + 2.5f * s, syBot, sx, syBot, 0xFFE5DFD0);
        // Arrow shaft, broadhead tip and fletching
        draw_rot_rect(b, cx + 8 * s, cy + 2 * s, 126 * s, 5 * s, 0.f, 0x55000000);
        draw_rot_rect(b, cx + 8 * s, cy, 126 * s, 4.5f * s, 0.f, wood);
        b.tri(cx + 68 * s, cy - 9 * s, cx + 68 * s, cy + 9 * s, cx + 88 * s, cy, steelHi);
        b.tri(cx + 68 * s, cy, cx + 68 * s, cy + 9 * s, cx + 88 * s, cy, steelDark);
        // Fletching feathers
        b.tri(cx - 56 * s, cy, cx - 42 * s, cy - 9 * s, cx - 32 * s, cy, 0xFFE58A8A);
        b.tri(cx - 56 * s, cy, cx - 42 * s, cy + 9 * s, cx - 32 * s, cy, 0xFFC05656);
        return;
    }
    if (catId == "Crossbow") {
        draw_rot_rect(b, cx + 3 * s, cy + 4 * s, 128 * s, 12 * s, -0.35f, 0x55000000);
        draw_rot_rect(b, cx, cy, 126 * s, 12 * s, -0.35f, woodDark);
        draw_rot_rect(b, cx, cy - 1 * s, 122 * s, 6 * s, -0.35f, wood);
        draw_rot_rect(b, cx + 26 * s, cy - 14 * s, 11 * s, 102 * s, -0.35f, steelDark);
        draw_rot_rect(b, cx + 28 * s, cy - 15 * s, 5 * s, 96 * s, -0.35f, steelHi);
        draw_disc(b, cx + 27 * s, cy - 14 * s, 7 * s, gold, 12);
        return;
    }
    if (catId == "Staff" || catId == "AAQtrStaff") {
        draw_rot_rect(b, cx + 3 * s, cy + 4 * s, 174 * s, 10 * s, -0.78f, 0x55000000);
        draw_rot_rect(b, cx, cy, 174 * s, 10 * s, -0.78f, woodDark);
        draw_rot_rect(b, cx, cy, 170 * s, 5 * s, -0.78f, wood);
        draw_rot_rect(b, cx + 34 * s, cy - 34 * s, 10 * s, 16 * s, -0.78f, gold);
        draw_rot_rect(b, cx - 34 * s, cy + 34 * s, 10 * s, 16 * s, -0.78f, goldDark);
        if (catId == "Staff") {
            const float ox = cx + 64 * s, oy = cy - 64 * s;
            draw_disc(b, ox, oy, 28 * s, 0x4468B4FF, 20);
            draw_disc(b, ox, oy, 18 * s, 0xFF5CA8F8, 18);
            draw_disc(b, ox - 3 * s, oy - 3 * s, 8 * s, 0xFFEAF6FF, 12);
        }
        return;
    }
    if (catId.find("Axe") != std::string::npos || catId == "AAHalberd") {
        const bool twoH = (catId == "TwoHandAxe" || catId == "AAHalberd");
        draw_rot_rect(b, wCX + 3 * s, wCY + 4 * s, (twoH ? 168.f : 128.f) * s, 9 * s, -0.78f, 0x55000000);
        draw_rot_rect(b, wCX, wCY, (twoH ? 168.f : 128.f) * s, 9 * s, -0.78f, woodDark);
        draw_rot_rect(b, wCX, wCY, (twoH ? 164.f : 124.f) * s, 4.5f * s, -0.78f, wood);
        const float hx = wCX + (twoH ? 42.f : 32.f) * s, hy = wCY - (twoH ? 42.f : 32.f) * s;
        // Bearded curved axe head
        b.tri(hx, hy, hx + 38 * s, hy - 18 * s, hx + 28 * s, hy + 28 * s, steelDark);
        b.tri(hx + 22 * s, hy - 12 * s, hx + 40 * s, hy - 20 * s, hx + 30 * s, hy + 30 * s, steelHi);
        draw_disc(b, hx, hy, 7 * s, gold, 10);
        if (isDual) {
            draw_rot_rect(b, cx - 18 * s, cy + 12 * s, 106 * s, 8 * s, -2.35f, wood);
            b.tri(cx - 46 * s, cy - 16 * s, cx - 74 * s, cy + 6 * s, cx - 50 * s, cy + 28 * s, steel);
        }
    } else if (catId.find("Mace") != std::string::npos || catId == "TwoHandWarhammer") {
        const bool twoH = (catId == "TwoHandWarhammer");
        draw_rot_rect(b, wCX + 3 * s, wCY + 4 * s, (twoH ? 168.f : 122.f) * s, 9 * s, -0.78f, 0x55000000);
        draw_rot_rect(b, wCX, wCY, (twoH ? 168.f : 122.f) * s, 9 * s, -0.78f, woodDark);
        draw_rot_rect(b, wCX, wCY, (twoH ? 164.f : 118.f) * s, 4.5f * s, -0.78f, wood);
        const float hx = wCX + (twoH ? 40.f : 34.f) * s, hy = wCY - (twoH ? 40.f : 34.f) * s;
        draw_rot_rect(b, hx, hy, twoH ? 56 * s : 36 * s, twoH ? 28 * s : 24 * s, -0.78f + 1.57f, steelDark);
        draw_rot_rect(b, hx + 1 * s, hy - 1 * s, twoH ? 46 * s : 28 * s, twoH ? 16 * s : 14 * s, -0.78f + 1.57f, steel);
        draw_disc(b, hx, hy, 6.5f * s, gold, 10);
        if (isDual) {
            draw_rot_rect(b, cx - 18 * s, cy + 12 * s, 104 * s, 7.5f * s, -2.35f, wood);
            draw_rot_rect(b, cx - 50 * s, cy - 20 * s, 30 * s, 20 * s, -2.35f + 1.57f, steel);
        }
    } else if (catId == "AAPike") {
        draw_rot_rect(b, cx - 6 * s, cy + 6 * s, 174 * s, 8 * s, -0.78f, woodDark);
        draw_rot_rect(b, cx - 6 * s, cy + 6 * s, 170 * s, 4 * s, -0.78f, wood);
        b.tri(cx + 42 * s, cy - 52 * s, cx + 52 * s, cy - 42 * s, cx + 82 * s, cy - 82 * s, steelHi);
        b.tri(cx + 46 * s, cy - 46 * s, cx + 52 * s, cy - 42 * s, cx + 82 * s, cy - 82 * s, steelDark);
        draw_disc(b, cx + 47 * s, cy - 47 * s, 5.5f * s, gold, 10);
    } else if (catId.find("Dagger") != std::string::npos) {
        draw_sword_shape(b, wCX, wCY, s, 0.62f, -0.78f, true);
        if (isDual) draw_sword_shape(b, cx - 18 * s, cy + 10 * s, s, 0.58f, -2.35f, true);
    } else {
        const bool twoH = (catId == "TwoHandSword");
        const bool thin = (catId.find("Rapier") != std::string::npos);
        draw_sword_shape(b, wCX, wCY, s, twoH ? 1.22f : 0.96f, -0.78f, thin);
        if (isDual) draw_sword_shape(b, cx - 18 * s, cy + 10 * s, s, 0.90f, -2.35f, thin);
    }

    if (hasShield) {
        // Skyrim Nordic-style round banded shield placed cleanly on the left (no overlap with weapon)
        const float sx = cx - 58.f * s, sy = cy + 6.f * s;
        const float rOuter = 44.f * s, rRim = 38.f * s;
        draw_disc(b, sx + 4.f * s, sy + 5.f * s, rOuter + 2.f * s, 0x66000000, 24);
        draw_disc(b, sx, sy, rOuter, 0xFF5A6572, 24);
        draw_disc(b, sx, sy, rOuter - 2.f * s, steel, 24);
        draw_disc(b, sx, sy, rRim, woodDark, 24);
        for (int p = -1; p <= 1; ++p)
            b.rect(sx + (p * 18.f - 1.2f) * s, sy - rRim + 4.f * s, 2.4f * s, (rRim - 4.f * s) * 2.f, 0xFF311C0D);
        b.rect(sx - rRim, sy - 4.f * s, rRim * 2.f, 8.f * s, 0xFF28476E);
        b.rect(sx - 4.f * s, sy - rRim, 8.f * s, rRim * 2.f, 0xFF28476E);
        for (int k = 0; k < 8; ++k) {
            const float a = k * 0.785398f;
            draw_disc(b, sx + std::cos(a) * (rOuter - 3.f * s), sy + std::sin(a) * (rOuter - 3.f * s), 2.3f * s, gold, 8);
        }
        draw_disc(b, sx, sy, 13.f * s, steelDark, 16);
        draw_disc(b, sx, sy, 10.f * s, steel, 16);
        draw_disc(b, sx - 2.f * s, sy - 2.f * s, 5.f * s, gold, 12);
    } else if (hasMagic) {
        // Skyrim arcane rune & flame sigil placed cleanly on the left (no overlap with weapon)
        const float mx = cx - 58.f * s, my = cy + 4.f * s;
        draw_disc(b, mx, my, 46.f * s, 0x223DA5FF, 24);
        draw_disc(b, mx, my, 32.f * s, 0x4460B8FF, 24);
        draw_rot_rect(b, mx, my, 44.f * s, 44.f * s, 0.f, 0x4480D4FF);
        draw_rot_rect(b, mx, my, 44.f * s, 44.f * s, 0.785398f, 0x55A8E4FF);
        draw_rot_rect(b, mx, my, 36.f * s, 36.f * s, 0.f, 0xFF0E1D33);
        draw_rot_rect(b, mx, my, 36.f * s, 36.f * s, 0.785398f, 0xFF0E1D33);
        draw_disc(b, mx, my, 15.f * s, 0xFF4CA8FF, 18);
        draw_disc(b, mx, my, 9.f * s, 0xFFC8EEFF, 14);
        draw_disc(b, mx, my, 4.5f * s, 0xFFFFFFFF, 10);
        draw_disc(b, mx - 24.f * s, my - 28.f * s, 3.2f * s, 0xFFD9BE7F, 8);
        draw_disc(b, mx + 22.f * s, my - 24.f * s, 2.6f * s, 0xFF80D8FF, 8);
        draw_disc(b, mx - 18.f * s, my + 26.f * s, 2.4f * s, 0xFF80D8FF, 8);
    }
}

void compose_quick(Batch& b, Batch& bList, int width, int height, const QuickModel& qm) {
    const float s = ui_scale(height);
    if (qm.kind == QuickOverlayKind::Showcase) {
        const float ts = std::max(0.6f, std::min(1.8f, (float)qm.textScale / 100.f));
        const float ws = std::max(0.6f, std::min(2.0f, (float)qm.weaponScale / 100.f));
        const float wx = (float)qm.weaponOffX * s, wy = (float)qm.weaponOffY * s;
        const float lx = (float)qm.listOffX * s, ly = (float)qm.listOffY * s;

        auto shadow_text = [&](float x, float y, float px, DWORD col, const std::string& str, float maxW = 1e9f) {
            b.text(x + 1.5f * s, y + 1.5f * s, px, 0xE0000000, str, maxW);
            return b.text(x, y, px, col, str, maxW);
        };
        auto hgrad_band = [&](float x, float y, float w, float h, DWORD rgb, unsigned maxA) {
            const float fadeW = std::min(72.f * s * ts, w * 0.22f);
            const float midX0 = x + fadeW, midX1 = x + w - fadeW;
            const DWORD c0 = rgb & 0x00FFFFFFu;
            const DWORD c1 = (maxA << 24) | (rgb & 0x00FFFFFFu);
            auto quad_h = [&](float x0, float x1, DWORD leftC, DWORD rightC) {
                const float u = ((kSolid % kGrid) * kCell + kCell * .5f) / kTex;
                const float v = ((kSolid / kGrid) * kCell + kCell * .5f) / kTex;
                b.v.push_back({ x0 - .5f, y - .5f, 0.f, 1.f, leftC, u, v });
                b.v.push_back({ x1 - .5f, y - .5f, 0.f, 1.f, rightC, u, v });
                b.v.push_back({ x1 - .5f, y + h - .5f, 0.f, 1.f, rightC, u, v });
                b.v.push_back({ x0 - .5f, y - .5f, 0.f, 1.f, leftC, u, v });
                b.v.push_back({ x1 - .5f, y + h - .5f, 0.f, 1.f, rightC, u, v });
                b.v.push_back({ x0 - .5f, y + h - .5f, 0.f, 1.f, leftC, u, v });
            };
            if (fadeW > 1.f) {
                quad_h(x, midX0, c0, c1);
                quad_h(midX0, midX1, c1, c1);
                quad_h(midX1, x + w, c1, c0);
            } else {
                b.rect(x, y, w, h, c1);
            }
        };

        // Left: Borderless floating weapon header with soft gradient fade + weapon render
        const float leftCX = (float)width * 0.30f + wx;
        const float titleY = (float)height * 0.16f + wy;
        const bool hasExactName = !qm.weaponName.empty() && qm.weaponName != qm.catLabel;
        const std::string wTitle = hasExactName ? qm.weaponName : qm.catLabel;
        const float titlePx = 34.f * s * ts;
        const float twTitle = std::min(460.f * s * ts, b.measure(wTitle, titlePx));
        const float stripW = std::max(280.f * s * ts, twTitle + 96.f * s * ts);
        const float stripH = hasExactName ? (84.f * s * ts) : (56.f * s * ts);
        hgrad_band(leftCX - stripW * 0.5f, titleY - 10.f * s * ts, stripW, stripH, 0x090E16u, 0x9C);

        shadow_text(leftCX - twTitle * 0.5f, titleY - 2.f * s * ts, titlePx, 0xFFF7E9C6, wTitle, 460.f * s * ts);

        // Thin ornamental gold underline + center diamond
        const float lineW = std::max(120.f * s * ts, std::min(stripW - 88.f * s * ts, twTitle + 28.f * s * ts));
        const float lineY = titleY + 37.f * s * ts;
        b.rect(leftCX - lineW * 0.5f, lineY, lineW, 1.4f * s, with_alpha(kGold, 0xC8));
        draw_disc(b, leftCX, lineY + 0.7f * s, 3.6f * s, kGold, 4);

        if (hasExactName) {
            const float catPx = 14.5f * s * ts;
            const float clW = std::min(420.f * s * ts, b.measure(qm.catLabel, catPx));
            shadow_text(leftCX - clW * 0.5f, lineY + 8.f * s * ts, catPx, kBlue, qm.catLabel, 420.f * s * ts);
        }
        if (qm.specificWeaponLocked) {
            const std::string badge = "SPECIFIC WEAPON";
            const float bw = b.measure(badge, 11.5f * s * ts) + 18.f * s * ts;
            const float bx = leftCX - bw * 0.5f, by = lineY + (hasExactName ? 30.f : 12.f) * s * ts;
            b.rect(bx, by, bw, 20.f * s * ts, 0xCC3B2E12);
            b.frame(bx, by, bw, 20.f * s * ts, 1.f * s, kGold);
            b.text(bx + 9.f * s * ts, by + 3.5f * s * ts, 11.5f * s * ts, kGold, badge);
        }

        if (!qm.previewTex) {
            const float weapCY = titleY + 86.f * s * ts + 145.f * s * ws;
            draw_weapon_render(b, leftCX, weapCY, s * 1.35f * ws, qm.catId);
        }

        // Right: Sleek QuickLoot-inspired borderless fading list (no heavy box or redundant header)
        const int total = (int)qm.styles.size();
        const int vis = quick_bar_visible_rows(total);
        const float stepH = 40.f * s * ts;
        const float rowAreaW = 450.f * s * ts;
        const float listX = (float)width * 0.58f + lx;

        if (qm.specificWeaponLocked) {
            const float cardH = 112.f * s * ts;
            const float cardTop = ((float)height - cardH) * 0.5f + ly;
            const float bgX = listX - 48.f * s * ts, bgW = rowAreaW + 96.f * s * ts;
            hgrad_band(bgX, cardTop, bgW, cardH, 0x0A0F18u, 0xC4);
            b.rect(listX, cardTop + 14.f * s * ts, 3.f * s, cardH - 28.f * s * ts, kGold);
            shadow_text(listX + 18.f * s * ts, cardTop + 20.f * s * ts, 22.f * s * ts, kGold, "Specific Weapon Active", rowAreaW - 24.f * s * ts);
            shadow_text(listX + 18.f * s * ts, cardTop + 52.f * s * ts, 14.5f * s * ts, 0xFFE5DFCE,
                        "Native animation is protected for immersion.", rowAreaW - 24.f * s * ts);
            const std::string closeHint = qm.usingGamepad ? "[B] Close" : "[Tab / Esc] Close";
            shadow_text(listX + 18.f * s * ts, cardTop + 80.f * s * ts, 12.5f * s * ts, kDim, closeHint, rowAreaW - 24.f * s * ts);
        } else {
            const float listH = std::max(44.f * s * ts, vis * stepH);
            const float listTop = ((float)height - listH) * 0.5f + ly;
            const int scroll = std::max(0, std::min(qm.scroll, std::max(0, total - vis)));
            const float bgX = listX - 54.f * s * ts, bgW = rowAreaW + 108.f * s * ts;
            const float bgY = listTop - 22.f * s * ts, bgH = listH + 56.f * s * ts;

            // Soft horizontal gradient fade behind the list (no outer frame box)
            hgrad_band(bgX, bgY, bgW, bgH, 0x0A0F18u, 0xB8);
            // Subtle top & bottom hairline rules
            b.rect(listX - 6.f * s * ts, listTop - 6.f * s * ts, rowAreaW + 12.f * s * ts, 1.f * s, 0x55D9BE7F);
            b.rect(listX - 6.f * s * ts, listTop + listH + 2.f * s * ts, rowAreaW + 12.f * s * ts, 1.f * s, 0x55D9BE7F);

            if (scroll > 0) {
                const float ux = listX + rowAreaW * 0.5f - 5.f * s * ts, uy = listTop - 16.f * s * ts;
                b.tri(ux, uy + 6.f * s * ts, ux + 4.5f * s * ts, uy, ux + 9.f * s * ts, uy + 6.f * s * ts, with_alpha(kGold, 0xC8));
            }

            const float itemPx = 19.f * s * ts;
            const float rowH = stepH - 3.f * s * ts;
            for (int i = 0; i < vis && scroll + i < total; ++i) {
                const int idx = scroll + i;
                const float ry = listTop + i * stepH;
                const bool sel = (idx == qm.selectedIndex), act = (idx == qm.activeStyle);
                if (sel) {
                    hgrad_band(listX - 18.f * s * ts, ry, rowAreaW + 32.f * s * ts, rowH, 0x203652u, 0xD8);
                    b.rect(listX - 4.f * s * ts, ry + 2.f * s * ts, 2.5f * s, rowH - 4.f * s * ts, kGold);
                    const float dx = listX + 7.f * s * ts, dy = ry + rowH * 0.5f, r = 5.f * s * ts;
                    b.tri(dx, dy - r, dx + r, dy, dx, dy + r, kGold);
                    b.tri(dx, dy - r, dx - r, dy, dx, dy + r, kGold);
                } else if (i > 0) {
                    b.rect(listX + 6.f * s * ts, ry - 1.5f * s, rowAreaW - 12.f * s * ts, 1.f * s, 0x2AFFFFFF);
                }

                const float textX = listX + (sel ? 20.f : 10.f) * s * ts;
                const float tagW = act ? 62.f * s * ts : 0.f;
                const float maxNmW = rowAreaW - (sel ? 26.f : 16.f) * s * ts - tagW;
                DWORD col = sel ? 0xFFFCEBC0 : (act ? 0xFFAEF0B5 : 0xFFEEE8DA);
                const std::string& nm = qm.styles[idx].name;
                bList.text(textX + 1.3f * s, ry + (rowH - itemPx) * 0.5f + 1.3f * s, itemPx, 0xE0000000, nm, maxNmW);
                bList.text(textX, ry + (rowH - itemPx) * 0.5f, itemPx, col, nm, maxNmW);
                if (act) {
                    const float bx = listX + rowAreaW - 56.f * s * ts, by = ry + (rowH - 17.f * s * ts) * 0.5f;
                    b.rect(bx, by, 52.f * s * ts, 17.f * s * ts, 0xB81E4A2E);
                    b.frame(bx, by, 52.f * s * ts, 17.f * s * ts, 1.f * s, kGreen);
                    bList.text(bx + 6.f * s * ts, by + 2.f * s * ts, 10.5f * s * ts, 0xFFC8FFD0, "ACTIVE");
                }
            }

            if (total > vis && vis > 0) {
                const float sbX = listX + rowAreaW + 10.f * s * ts, sbW = 4.5f * s * ts, sbH = listH - 4.f * s * ts;
                b.rect(sbX, listTop, sbW, sbH, 0x452A3648);
                const float thumbH = std::max(20.f * s * ts, sbH * ((float)vis / (float)total));
                const float thumbY = listTop + (sbH - thumbH) * ((float)scroll / (float)std::max(1, total - vis));
                b.rect(sbX, thumbY, sbW, thumbH, with_alpha(kGold, 0xD0));
            }

            // Dynamic single-device hint line (never clipped)
            const std::string hint = qm.usingGamepad
                ? "[A] Equip   [D-Pad] Nav   [X] Native   [B] Close"
                : "[E] Equip   [Scroll/W/S] Nav   [R] Native   [Tab/Esc] Close";
            float hintPx = 12.f * s * ts;
            float hw = b.measure(hint, hintPx);
            if (hw > rowAreaW && hw > 1.f) { hintPx *= (rowAreaW / hw); hw = rowAreaW; }
            shadow_text(listX + (rowAreaW - hw) * 0.5f, listTop + listH + 10.f * s * ts, hintPx, kDim, hint, rowAreaW);
        }
    }

    if (qm.kind == QuickOverlayKind::QuickBar) {
        const int total = (int)qm.styles.size();
        const int vis = quick_bar_visible_rows(total);
        const as::Rect p = quick_bar_panel_rect(width, height, total);
        b.rect(p.x - 6 * s, p.y - 6 * s, p.w + 12 * s, p.h + 12 * s, 0x66000000);
        b.rect(p.x, p.y, p.w, p.h, kPanel);
        b.frame(p.x, p.y, p.w, p.h, 2 * s, kPanelEdge);
        b.text(p.x + 20 * s, p.y + 14 * s, 22 * s, kGold, qm.catLabel, p.w - 40 * s);
        b.rect(p.x + 18 * s, p.y + 48 * s, p.w - 36 * s, 1.5f * s, with_alpha(kPanelEdge, 0x80));

        if (qm.specificWeaponLocked) {
            const float cyMid = p.y + 58.f * s;
            b.rect(p.x + 18 * s, cyMid + 4 * s, 3 * s, 72 * s, kGold);
            b.text(p.x + 30 * s, cyMid + 6 * s, 18 * s, kGold, "SPECIFIC WEAPON ACTIVE", p.w - 48 * s);
            b.text(p.x + 30 * s, cyMid + 34 * s, 14 * s, 0xFFE5DFCE, "Native animation is protected for immersion.", p.w - 48 * s);
            const std::string closeHint = qm.usingGamepad ? "[B] Close" : "[Tab / Esc] Close";
            b.text(p.x + 18 * s, p.y + p.h - 28 * s, 13 * s, kDim, closeHint, p.w - 36 * s);
            return;
        }

        const float listTop = p.y + 58.f * s;
        const float rowH = 44.f * s, stepH = 48.f * s;
        const float rowW = (total > vis) ? (p.w - 50.f * s) : (p.w - 36.f * s);
        const int scroll = std::max(0, std::min(qm.scroll, std::max(0, total - vis)));
        for (int i = 0; i < vis && scroll + i < total; ++i) {
            const int idx = scroll + i;
            const float rx = p.x + 18.f * s, ry = listTop + i * stepH;
            const bool sel = (idx == qm.selectedIndex), act = (idx == qm.activeStyle);
            b.rect(rx, ry, rowW, rowH, sel ? kRowSel : kRow);
            if (sel) b.frame(rx, ry, rowW, rowH, 1.5f * s, kGold);
            const float tagW = act ? b.measure("ACTIVE", 12 * s) + 8 * s : 0.f;
            b.text(rx + 14 * s, ry + 10 * s, 19 * s, act ? kText : 0xFFCBC6B8, qm.styles[idx].name, rowW - 26 * s - tagW);
            if (act) b.text(rx + rowW - tagW - 8 * s, ry + 14 * s, 12 * s, kGreen, "ACTIVE");
        }
        if (total > vis && vis > 0) {
            const float sbX = p.x + p.w - 24.f * s, sbW = 7.f * s, sbH = vis * stepH - 4.f * s;
            b.rect(sbX, listTop, sbW, sbH, 0x601E2733);
            const float thumbH = std::max(20.f * s, sbH * ((float)vis / (float)total));
            const float thumbY = listTop + (sbH - thumbH) * ((float)scroll / (float)std::max(1, total - vis));
            b.rect(sbX + 1.f * s, thumbY, sbW - 2.f * s, thumbH, with_alpha(kGold, 0xD0));
        }
        b.text(p.x + 18 * s, p.y + p.h - 28 * s, 13 * s, kDim, "Wheel/Arrows: select  |  Click/Enter: apply  |  Esc: close", p.w - 36 * s);
    }

    if (qm.kind == QuickOverlayKind::QuickWheel) {
        const int n = (int)qm.styles.size();
        const float cx = (float)width * 0.5f, cy = (float)height * 0.5f;
        const float innerR = 78.f * s, outerR = 240.f * s;
        const float twoPi = 6.28318530718f;
        const int segsPerSlice = std::max(6, 48 / std::max(1, n));

        if (qm.specificWeaponLocked) {
            const float cardW = 420.f * s, cardH = 122.f * s;
            const float bx = cx - cardW * 0.5f, by = cy - cardH * 0.5f;
            b.rect(bx, by, cardW, cardH, 0xE60B1018);
            b.frame(bx, by, cardW, cardH, 1.5f * s, kGold);
            b.rect(bx + 14.f * s, by + 16.f * s, 3.f * s, cardH - 32.f * s, kGold);
            b.text(bx + 30.f * s, by + 22.f * s, 21.f * s, kGold, "SPECIFIC WEAPON ACTIVE", cardW - 44.f * s);
            b.text(bx + 30.f * s, by + 56.f * s, 14.f * s, 0xFFE5DFCE, "Native animation is protected for immersion.", cardW - 44.f * s);
            const std::string closeHint = qm.usingGamepad ? "[B] Close" : "[Tab / Esc] Close";
            b.text(bx + 30.f * s, by + 88.f * s, 12.5f * s, kDim, closeHint, cardW - 44.f * s);
            return;
        }

        // Subtle backdrop circle
        const int bgSegs = 48;
        for (int k = 0; k < bgSegs; ++k) {
            float a0 = twoPi * k / bgSegs, a1 = twoPi * (k + 1) / bgSegs;
            b.tri(cx, cy, cx + std::cos(a0) * (outerR + 8 * s), cy + std::sin(a0) * (outerR + 8 * s),
                  cx + std::cos(a1) * (outerR + 8 * s), cy + std::sin(a1) * (outerR + 8 * s), 0x88000000);
        }

        for (int i = 0; i < n; ++i) {
            const float startA = -twoPi * 0.25f + (twoPi * i / n) - (twoPi / (2 * n));
            const float endA   = startA + (twoPi / n);
            const bool sel = (i == qm.selectedIndex);
            const bool act = (i == qm.activeStyle);
            const DWORD fill = sel ? kRowSel : (act ? 0xD01C3328 : kPanel);
            const float rOut = sel ? (outerR + 8.f * s) : outerR;
            const float gap = (n > 1) ? 0.015f : 0.f;
            const float aStart = startA + gap, aEnd = endA - gap;

            for (int k = 0; k < segsPerSlice; ++k) {
                const float t0 = aStart + (aEnd - aStart) * ((float)k / segsPerSlice);
                const float t1 = aStart + (aEnd - aStart) * ((float)(k + 1) / segsPerSlice);
                const float ix0 = cx + std::cos(t0) * innerR, iy0 = cy + std::sin(t0) * innerR;
                const float ix1 = cx + std::cos(t1) * innerR, iy1 = cy + std::sin(t1) * innerR;
                const float ox0 = cx + std::cos(t0) * rOut,   oy0 = cy + std::sin(t0) * rOut;
                const float ox1 = cx + std::cos(t1) * rOut,   oy1 = cy + std::sin(t1) * rOut;
                b.tri(ix0, iy0, ox0, oy0, ox1, oy1, fill);
                b.tri(ix0, iy0, ox1, oy1, ix1, iy1, fill);
            }
            if (sel) {
                for (int k = 0; k < segsPerSlice; ++k) {
                    const float t0 = aStart + (aEnd - aStart) * ((float)k / segsPerSlice);
                    const float t1 = aStart + (aEnd - aStart) * ((float)(k + 1) / segsPerSlice);
                    const float r0 = rOut - 3.f * s, r1 = rOut;
                    b.tri(cx + std::cos(t0) * r0, cy + std::sin(t0) * r0, cx + std::cos(t0) * r1, cy + std::sin(t0) * r1,
                          cx + std::cos(t1) * r1, cy + std::sin(t1) * r1, kGold);
                    b.tri(cx + std::cos(t0) * r0, cy + std::sin(t0) * r0, cx + std::cos(t1) * r1, cy + std::sin(t1) * r1,
                          cx + std::cos(t1) * r0, cy + std::sin(t1) * r0, kGold);
                }
            }
        }

        // Center hub
        for (int k = 0; k < 36; ++k) {
            float a0 = twoPi * k / 36, a1 = twoPi * (k + 1) / 36;
            b.tri(cx, cy, cx + std::cos(a0) * (innerR - 4 * s), cy + std::sin(a0) * (innerR - 4 * s),
                  cx + std::cos(a1) * (innerR - 4 * s), cy + std::sin(a1) * (innerR - 4 * s), kPanel);
        }
        const float cw = b.measure(qm.catLabel, 13 * s);
        b.text(cx - std::min(cw, innerR * 1.6f) * 0.5f, cy - 20 * s, 13 * s, kGold, qm.catLabel, innerR * 1.6f);
        if (qm.selectedIndex >= 0 && qm.selectedIndex < n) {
            const std::string& sn = qm.styles[qm.selectedIndex].name;
            const float sw = b.measure(sn, 15 * s);
            b.text(cx - std::min(sw, innerR * 1.7f) * 0.5f, cy + 2 * s, 15 * s, kText, sn, innerR * 1.7f);
        }

        // Slice labels
        const float labelR = (innerR + outerR) * 0.52f;
        const float maxLabelW = (n <= 4) ? 130.f * s : 105.f * s;
        for (int i = 0; i < n; ++i) {
            const float midA = -twoPi * 0.25f + (twoPi * i / n);
            const float lx = cx + std::cos(midA) * labelR;
            const float ly = cy + std::sin(midA) * labelR;
            const std::string& nm = qm.styles[i].name;
            const float tw = std::min(maxLabelW, b.measure(nm, 14 * s));
            const bool sel = (i == qm.selectedIndex), act = (i == qm.activeStyle);
            b.text(lx - tw * 0.5f, ly - 8 * s, 14 * s, sel ? kGold : (act ? kGreen : kText), nm, maxLabelW);
        }
    }

    if (qm.editing) {
        const std::string tgt = qm.editTarget == 0 ? "WEAPON RENDER" : "PACK LIST";
        char hudBuf[160];
        std::snprintf(hudBuf, sizeof hudBuf, "HUD EDIT MODE  |  Target: %s  |  Text: %d%%  Weapon: %d%%  Wpn(%d,%d)  List(%d,%d)",
                      tgt.c_str(), qm.textScale, qm.weaponScale, qm.weaponOffX, qm.weaponOffY, qm.listOffX, qm.listOffY);
        const float bw = std::min((float)width - 40.f, 880.f * s), bh = 62.f * s;
        const float bx = ((float)width - bw) * 0.5f, by = 22.f * s;
        b.rect(bx, by, bw, bh, 0xE8101620);
        b.frame(bx, by, bw, bh, 2.f * s, kGold);
        const float tw1 = std::min(bw - 24 * s, b.measure(hudBuf, 15 * s));
        b.text(bx + (bw - tw1) * 0.5f, by + 10 * s, 15 * s, kGold, hudBuf, bw - 24 * s);
        const std::string hint = "WASD/Arrows/D-Pad: Move   |   Tab/Y: Switch Target   |   Wheel/LB-RB: Scale   |   E/Space/A: Save   |   R/X: Reset   |   Esc/B: Cancel";
        const float tw2 = std::min(bw - 24 * s, b.measure(hint, 12.5f * s));
        b.text(bx + (bw - tw2) * 0.5f, by + 36 * s, 12.5f * s, kText, hint, bw - 24 * s);
    }

    if (qm.drawPointer && qm.pointerX >= 0) {
        const float x = qm.pointerX, y = qm.pointerY;
        b.tri(x - 1 * s, y - 1 * s, x - 1 * s, y + 24 * s, x + 17 * s, y + 17 * s, 0xFF000000);
        b.tri(x, y, x, y + 21 * s, x + 14 * s, y + 15 * s, 0xFFFFFFFF);
    }
}

} // namespace

int quick_bar_visible_rows(int totalStyles) {
    return std::max(1, std::min(7, totalStyles));
}

as::Rect quick_bar_panel_rect(int width, int height, int totalStyles) {
    const float s = ui_scale(height);
    const int vis = quick_bar_visible_rows(totalStyles);
    const float w = std::min(440.f * s, (float)width - 32.f);
    const float h = 96.f * s + vis * 48.f * s;
    return { ((float)width - w) * 0.5f, ((float)height - h) * 0.5f, w, h };
}


int showcase_hit_test(int width, int height, int totalStyles, int scroll, float px, float py,
                      int textScale, int listOffX, int listOffY) {
    const float s = ui_scale(height);
    const float ts = std::max(0.6f, std::min(1.8f, (float)textScale / 100.f));
    const int vis = quick_bar_visible_rows(totalStyles);
    const float stepH = 40.f * s * ts;
    const float listH = std::max(180.f * s * ts, vis * stepH);
    const float listX = (float)width * 0.58f + (float)listOffX * s;
    const float listTop = ((float)height - listH) * 0.5f + (float)listOffY * s;
    const float rowW = 450.f * s * ts;
    for (int i = 0; i < vis && scroll + i < totalStyles; ++i) {
        const as::Rect r = { listX - 6.f * s * ts, listTop + i * stepH, rowW + 6.f * s * ts, stepH };
        if (r.contains(px, py)) return scroll + i;
    }
    return -1;
}

int quick_bar_hit_test(int width, int height, int totalStyles, int scroll, float px, float py) {
    const float s = ui_scale(height);
    const int vis = quick_bar_visible_rows(totalStyles);
    const as::Rect p = quick_bar_panel_rect(width, height, totalStyles);
    if (!p.contains(px, py)) return -1;
    const float listTop = p.y + 58.f * s;
    const float rowH = 44.f * s, stepH = 48.f * s;
    const float rowW = (totalStyles > vis) ? (p.w - 50.f * s) : (p.w - 36.f * s);
    for (int i = 0; i < vis && scroll + i < totalStyles; ++i) {
        const as::Rect r = { p.x + 18.f * s, listTop + i * stepH, rowW, rowH };
        if (r.contains(px, py)) return scroll + i;
    }
    return -1;
}

int quick_wheel_hit_test(int width, int height, int totalStyles, float px, float py) {
    if (totalStyles <= 0) return -1;
    const float s = ui_scale(height);
    const float cx = (float)width * 0.5f, cy = (float)height * 0.5f;
    const float dx = px - cx, dy = py - cy;
    const float dist = std::sqrt(dx * dx + dy * dy);
    if (dist < 40.f * s) return -1;
    const float twoPi = 6.28318530718f;
    float ang = std::atan2(dy, dx) + twoPi * 0.25f + (twoPi / (2 * totalStyles));
    while (ang < 0.f) ang += twoPi;
    while (ang >= twoPi) ang -= twoPi;
    int idx = (int)(ang / (twoPi / totalStyles));
    if (idx < 0) idx = 0;
    if (idx >= totalStyles) idx = totalStyles - 1;
    return idx;
}

bool draw_quick(IDirect3DDevice9* dev, int width, int height, const QuickModel& qm) {
    if (!dev || qm.kind == QuickOverlayKind::None) return false;
    if (g_texDev != dev) { release(); g_fontTried = false; g_texDev = dev; }
    if (!g_tex) {
        if (g_fontTried) return false;
        g_fontTried = true;
        if (!build_font(dev)) { std::snprintf(g_err, sizeof g_err, "font atlas could not be built"); return false; }
    }
    Batch b; b.v.reserve(2048); b.fontAdv = g_adv;
    Batch bList; bList.v.reserve(1024); bList.fontAdv = g_listAdv;
    compose_quick(b, bList, width, height, qm);
    if (b.v.empty() && bList.v.empty()) return true;
    IDirect3DStateBlock9* sb = nullptr;
    HRESULT hr = dev->CreateStateBlock(D3DSBT_ALL, &sb);
    if (FAILED(hr) || !sb) { set_err("CreateStateBlock", hr); return false; }
    sb->Capture();
    const bool began = SUCCEEDED(dev->BeginScene());
    set_states(dev, width, height);
    bool ok = true;
    if (!b.v.empty()) {
        hr = dev->DrawPrimitiveUP(D3DPT_TRIANGLELIST, (UINT)(b.v.size() / 3), b.v.data(), sizeof(V));
        ok = SUCCEEDED(hr);
        if (!ok) set_err("DrawPrimitiveUP", hr);
    }
    if (ok && !bList.v.empty()) {
        dev->SetTexture(0, g_listTex ? g_listTex : g_tex);
        hr = dev->DrawPrimitiveUP(D3DPT_TRIANGLELIST, (UINT)(bList.v.size() / 3), bList.v.data(), sizeof(V));
        ok = SUCCEEDED(hr);
        if (!ok) set_err("DrawPrimitiveUP(list)", hr);
    }
    if (ok && qm.kind == QuickOverlayKind::Showcase && qm.previewTex) {
        const float s = ui_scale(height);
        const float ts = std::max(0.6f, std::min(1.8f, (float)qm.textScale / 100.f));
        const float ws = std::max(0.6f, std::min(2.0f, (float)qm.weaponScale / 100.f));
        const float leftCX = (float)width * 0.30f + (float)qm.weaponOffX * s;
        const float titleY = (float)height * 0.16f + (float)qm.weaponOffY * s;
        const float side = 290.f * s * ws;
        const float weapCY = titleY + 86.f * s * ts + side * 0.52f;
        const float px0 = leftCX - side * 0.5f - .5f;
        const float py0 = weapCY - side * 0.5f - .5f;
        const float px1 = px0 + side, py1 = py0 + side;
        const V pv[6] = {
            { px0, py0, 0.f, 1.f, 0xFFFFFFFFu, 0.f, 0.f },
            { px1, py0, 0.f, 1.f, 0xFFFFFFFFu, 1.f, 0.f },
            { px1, py1, 0.f, 1.f, 0xFFFFFFFFu, 1.f, 1.f },
            { px0, py0, 0.f, 1.f, 0xFFFFFFFFu, 0.f, 0.f },
            { px1, py1, 0.f, 1.f, 0xFFFFFFFFu, 1.f, 1.f },
            { px0, py1, 0.f, 1.f, 0xFFFFFFFFu, 0.f, 1.f },
        };
        dev->SetTexture(0, qm.previewTex);
        hr = dev->DrawPrimitiveUP(D3DPT_TRIANGLELIST, 2, pv, sizeof(V));
        if (FAILED(hr)) { ok = false; set_err("DrawPrimitiveUP(preview)", hr); }
    }
    if (began) dev->EndScene();
    sb->Apply();
    sb->Release();
    return ok;
}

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
    if (g_listTex && g_listTex != g_tex) { g_listTex->Release(); }
    g_listTex = nullptr;
    if (g_tex) { g_tex->Release(); g_tex = nullptr; }
    g_texDev = nullptr;
}

} // namespace ui
