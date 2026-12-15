// AnimStance LE - SKSE plugin (Skyrim LE 1.9.32.0 + SKSE 1.7.3) and KHA-OS panel.
// Picks which animation style (OAR/DAR pack) plays for the weapon type in hand by adding/removing the
// selector abilities of AnimStanceLE.esp, with no Papyrus involved.
#include "abi.h"
#include "core.h"
#include "game.h"
#include "log.h"
#include "render.h"
#include <d3d9.h>
#include <windows.h>
#include <cstdarg>
#include <cstdio>
#include <algorithm>
#include <cstring>
#include <string>

#define KHAOS_ABI extern "C" __declspec(dllexport)

namespace {

const char kVersion[] = "0.1.1";
const uintptr_t kInputCallsite = 0x00A68F86;                       // verified in TESV.exe 1.9.32.0 (call InputEventDispatcher send)
const uint8_t   kVanillaCall[5] = { 0xE8, 0x85, 0x2C, 0xC8, 0xFF };


CRITICAL_SECTION g_logCs, g_uiCs;
FILE*            g_log = nullptr;
std::string      g_dir;                              // <skyrim>/Data/SKSE/Plugins/

as::Config       g_cfg;
bool             g_cfgOk = false;

volatile LONG    g_open = 0, g_quickOpen = 0, g_hosted = 0, g_inputInstalled = 0;
as::Nav          g_nav;
int              g_quickCat = 0, g_quickSel = 0, g_quickScroll = 0;
DWORD            g_quickOpenedAt = 0, g_lastWheelTick = 0;
uint32_t         g_openSnapSeq = 0;
bool             g_pendingSnapSync = false;
as::Hit          g_hover;
float            g_px = -1.f, g_py = -1.f;
int              g_w = 0, g_h = 0;                   // last back-buffer size
float            g_panelX = -1.f, g_panelY = -1.f, g_panelW = -1.f, g_panelH = -1.f;
int              g_dragMode = 0;                     // 0=none, 1=move, 2=resize
float            g_dragStartX = 0.f, g_dragStartY = 0.f, g_dragOrigX = 0.f, g_dragOrigY = 0.f, g_dragOrigW = 0.f, g_dragOrigH = 0.f;
std::string      g_status;
ui::StatusKind   g_statusKind = ui::StatusKind::Info;
DWORD            g_verifyAt = 0;
uint32_t         g_seenResult = 0;
int              g_drawFailStreak = 0;

struct UiLock { UiLock() { EnterCriticalSection(&g_uiCs); } ~UiLock() { LeaveCriticalSection(&g_uiCs); } };

// ---- config ---------------------------------------------------------------------------------------------
std::string read_file(const std::string& path) {
    std::string out;
    FILE* f = fopen(path.c_str(), "rb");
    if (!f) return out;
    char buf[4096]; size_t n;
    while ((n = fread(buf, 1, sizeof buf, f)) > 0) out.append(buf, n);
    fclose(f);
    if (out.size() >= 3 && (uint8_t)out[0] == 0xEF && (uint8_t)out[1] == 0xBB && (uint8_t)out[2] == 0xBF) out.erase(0, 3);   // UTF-8 BOM
    return out;
}

// Styles added by the patcher live in Data/SKSE/Plugins/AnimStance.d/*.ini, one small file per style, read in file-name order.
std::vector<std::string> read_fragments() {
    std::vector<std::string> names, texts;
    WIN32_FIND_DATAA fd;
    HANDLE h = FindFirstFileA((g_dir + "AnimStance.d\\*.ini").c_str(), &fd);
    if (h != INVALID_HANDLE_VALUE) {
        do { if (!(fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY)) names.push_back(fd.cFileName); } while (FindNextFileA(h, &fd));
        FindClose(h);
    }
    std::sort(names.begin(), names.end());
    for (const std::string& n : names) { aslog("fragment: %s", n.c_str()); texts.push_back(read_file(g_dir + "AnimStance.d\\" + n)); }
    return texts;
}

void load_config() {
    std::vector<std::string> warn; std::string err;
    std::string text = read_file(g_dir + "AnimStance.ini");
    const std::vector<std::string> fragments = read_fragments();
    bool ok = !text.empty() && as::load_config(text, fragments, g_cfg, err, &warn);
    if (!ok) {
        aslog(text.empty() ? "AnimStance.ini not found; using the built-in defaults" : "AnimStance.ini rejected (%s); using the built-in defaults", err.c_str());
        warn.clear();
        ok = as::load_config(as::default_ini_text(), fragments, g_cfg, err, &warn);
    }
    for (const std::string& w : warn) aslog("ini: %s", w.c_str());
    g_cfgOk = ok;
    if (ok) {
        aslog("config: plugin '%s', %d categor%s", g_cfg.plugin.c_str(), (int)g_cfg.categories.size(), g_cfg.categories.size() == 1 ? "y" : "ies");
        for (const as::Category& c : g_cfg.categories) aslog("  %s (%s): %d styles", c.id.c_str(), c.label.c_str(), (int)c.styles.size());
    }
}

// ---- UI state ----------------------------------------------------------------------------------------------
std::vector<int> current_styles(const game::Snapshot& s) {
    std::vector<int> cur;
    for (size_t c = 0; c < g_cfg.categories.size(); ++c)
        cur.push_back(c < s.present.size() ? as::detect_current(g_cfg.categories[c], s.present[c]) : 0);
    return cur;
}
int equipped_category(const game::Snapshot& s) {
    if (s.weaponType == -1) return -1;                  // player not read yet: do not guess
    const char* exact = as::category_for_equipped(s.weaponType, s.leftHand, s.rightKeyword, s.leftKeyword);
    if (exact && *exact) {
        int idx = as::find_category(g_cfg, exact);
        if (idx >= 0) return idx;
    }
    return as::find_category(g_cfg, as::category_for_weapon_type(s.weaponType));
}
std::vector<int> style_counts() {
    std::vector<int> n;
    for (const as::Category& c : g_cfg.categories) n.push_back((int)c.styles.size());
    return n;
}
as::Layout current_layout() {
    const int cats = (int)g_cfg.categories.size();
    const int cat = std::max(0, std::min(g_nav.cat, cats - 1));
    int maxStyles = 0;
    for (const as::Category& c : g_cfg.categories) maxStyles = std::max(maxStyles, (int)c.styles.size());
    return as::make_layout((float)g_w, (float)g_h, cats, cats ? (int)g_cfg.categories[cat].styles.size() : 0, maxStyles,
                           g_nav.catScroll, g_nav.styleScroll, g_panelX, g_panelY, g_panelW, g_panelH);
}

void set_status(const std::string& s, ui::StatusKind k) { g_status = s; g_statusKind = k; }

void save_quick_mode(as::QuickSwitchMode mode) {
    g_cfg.quickMode = mode;
    const std::string iniPath = g_dir + "AnimStance.ini";
    std::string text = read_file(iniPath);
    if (text.empty()) text = as::default_ini_text();
    std::vector<std::string> lines;
    size_t pos = 0;
    while (pos <= text.size()) {
        size_t nl = text.find('\n', pos);
        std::string line = text.substr(pos, nl == std::string::npos ? std::string::npos : nl - pos);
        if (!line.empty() && line.back() == '\r') line.pop_back();
        if (nl == std::string::npos && pos == text.size()) break;
        lines.push_back(line);
        pos = (nl == std::string::npos) ? text.size() + 1 : nl + 1;
    }
    bool replaced = false;
    for (std::string& l : lines) {
        std::string t = as::trim(l);
        if (t.size() >= 10 && (t[0] == 'Q' || t[0] == 'q') && t.find('=') != std::string::npos) {
            std::string k = as::trim(t.substr(0, t.find('=')));
            if (k == "QuickMode" || k == "quickmode") {
                l = "QuickMode=" + std::to_string((int)mode);
                replaced = true;
                break;
            }
        }
    }
    if (!replaced) lines.push_back("QuickMode=" + std::to_string((int)mode));
    FILE* f = fopen(iniPath.c_str(), "wb");
    if (f) {
        for (size_t i = 0; i < lines.size(); ++i) {
            fwrite(lines[i].data(), 1, lines[i].size(), f);
            fputc('\n', f);
        }
        fclose(f);
    }
}

void scroll_main_by(int step) {
    if (g_w <= 0 || g_cfg.categories.empty()) return;
    const as::Layout layout = current_layout();
    const bool overCat = (g_px >= 0.f) ? layout.catList.contains(g_px, g_py) : (g_nav.focusCol == 0);
    if (overCat) {
        const int maxC = std::max(0, (int)g_cfg.categories.size() - layout.catVisible);
        g_nav.catScroll = std::max(0, std::min(maxC, g_nav.catScroll + step));
    } else {
        const int curCat = std::max(0, std::min(g_nav.cat, (int)g_cfg.categories.size() - 1));
        const int totalS = (int)g_cfg.categories[curCat].styles.size();
        const int maxS = std::max(0, totalS - layout.styleVisible);
        g_nav.styleScroll = std::max(0, std::min(maxS, g_nav.styleScroll + step));
    }
}

void close_quick(bool fromGameThread = false) {
    if (!InterlockedExchange(&g_quickOpen, 0)) return;
    if (fromGameThread) game::set_slow_time(false, g_cfg.slowTimePercent);
    else game::request_time_sync(false, g_cfg.slowTimePercent);
}

void sync_nav_to_snapshot(const game::Snapshot& s) {
    const std::vector<int> cur = current_styles(s);
    const int eq = equipped_category(s);
    if (g_open) {
        g_nav.cat = eq >= 0 ? eq : 0;
        g_nav.style = g_nav.cat < (int)cur.size() ? cur[g_nav.cat] : 0;
        const as::Layout lay = current_layout();
        const int vis = std::max(1, lay.styleVisible);
        g_nav.catScroll = std::max(0, std::min(g_nav.cat - vis + 1, std::max(0, (int)g_cfg.categories.size() - vis)));
        if (g_nav.cat < g_nav.catScroll) g_nav.catScroll = g_nav.cat;
        const int sc = g_nav.cat < (int)g_cfg.categories.size() ? (int)g_cfg.categories[g_nav.cat].styles.size() : 0;
        g_nav.styleScroll = std::max(0, std::min(g_nav.style - vis + 1, std::max(0, sc - vis)));
        if (g_nav.style < g_nav.styleScroll) g_nav.styleScroll = g_nav.style;
    }
    if (g_quickOpen) {
        g_quickCat = eq >= 0 ? eq : 0;
        if (g_quickCat >= 0 && g_quickCat < (int)g_cfg.categories.size()) {
            const int sc = (int)g_cfg.categories[g_quickCat].styles.size();
            g_quickSel = (g_quickCat < (int)cur.size()) ? cur[g_quickCat] : 0;
            const int vis = ui::quick_bar_visible_rows(sc);
            g_quickScroll = std::max(0, std::min(g_quickSel - vis + 1, std::max(0, sc - vis)));
            if (g_quickSel < g_quickScroll) g_quickScroll = g_quickSel;
        }
    }
}

void open_menu() {
    if (!g_cfgOk) return;
    UiLock l;
    close_quick(false);
    g_nav.focusCol = 1;
    const game::Snapshot s = game::snapshot();
    g_openSnapSeq = s.seq;
    g_pendingSnapSync = true;
    const std::vector<int> cur = current_styles(s);
    const int eq = equipped_category(s);
    g_nav.cat = eq >= 0 ? eq : 0;
    g_nav.style = g_nav.cat < (int)cur.size() ? cur[g_nav.cat] : 0;
    const as::Layout lay = current_layout();
    const int vis = std::max(1, lay.styleVisible);
    g_nav.catScroll = std::max(0, std::min(g_nav.cat - vis + 1, std::max(0, (int)g_cfg.categories.size() - vis)));
    if (g_nav.cat < g_nav.catScroll) g_nav.catScroll = g_nav.cat;
    const int sc = g_nav.cat < (int)g_cfg.categories.size() ? (int)g_cfg.categories[g_nav.cat].styles.size() : 0;
    g_nav.styleScroll = std::max(0, std::min(g_nav.style - vis + 1, std::max(0, sc - vis)));
    if (g_nav.style < g_nav.styleScroll) g_nav.styleScroll = g_nav.style;
    g_dragMode = 0;
    g_hover = as::Hit();
    g_px = g_py = -1.f;
    g_drawFailStreak = 0;
    set_status("", ui::StatusKind::Info);
    g_verifyAt = 0;
    g_seenResult = game::last_result().seq;
    InterlockedExchange(&g_open, 1);
    game::request_refresh();
    aslog("menu opened");
}
void close_menu() {
    if (!InterlockedExchange(&g_open, 0)) return;
    aslog("menu closed");
}
void toggle_menu() { if (g_open) close_menu(); else open_menu(); }

void choose(int cat, int style) {
    if (cat < 0 || cat >= (int)g_cfg.categories.size()) return;
    const as::Category& c = g_cfg.categories[cat];
    if (style < 0 || style >= (int)c.styles.size()) return;
    game::request_switch(cat, style);
    set_status("Applying: " + c.styles[style].name + " ...", ui::StatusKind::Pending);
    g_verifyAt = GetTickCount() + 450; if (!g_verifyAt) g_verifyAt = 1;
}

void trigger_quick() {
    if (!g_cfgOk || g_cfg.categories.empty()) return;
    UiLock l;
    if (g_quickOpen) { close_quick(true); return; }
    const game::Snapshot s = game::snapshot();
    g_openSnapSeq = s.seq;
    g_pendingSnapSync = true;
    int eq = equipped_category(s);
    if (eq < 0 || eq >= (int)g_cfg.categories.size()) eq = 0;
    const std::vector<int> cur = current_styles(s);
    const int curIdx = (eq < (int)cur.size()) ? cur[eq] : 0;
    const as::Category& cat = g_cfg.categories[eq];

    g_quickCat = eq;
    g_quickSel = curIdx;
    const int vis = ui::quick_bar_visible_rows((int)cat.styles.size());
    g_quickScroll = std::max(0, std::min(g_quickSel - vis + 1, std::max(0, (int)cat.styles.size() - vis)));
    if (g_quickSel < g_quickScroll) g_quickScroll = g_quickSel;
    g_quickOpenedAt = GetTickCount();
    g_px = g_py = -1.f;
    InterlockedExchange(&g_quickOpen, 1);
    game::set_slow_time(true, g_cfg.slowTimePercent);
    game::request_refresh();
}

void on_quick_key(as::Key key) {
    UiLock l;
    if (g_quickCat < 0 || g_quickCat >= (int)g_cfg.categories.size()) { close_quick(); return; }
    const int n = (int)g_cfg.categories[g_quickCat].styles.size();
    if (n <= 0) { close_quick(); return; }
    const int vis = ui::quick_bar_visible_rows(n);
    switch (key) {
        case as::Key::Up:
        case as::Key::Left:
            g_quickSel = (g_quickSel > 0) ? (g_quickSel - 1) : (n - 1);
            break;
        case as::Key::Down:
        case as::Key::Right:
            g_quickSel = (g_quickSel + 1) % n;
            break;
        case as::Key::Enter:
            choose(g_quickCat, g_quickSel);
            close_quick(true);
            return;
        case as::Key::Escape:
            close_quick(true);
            return;
    }
    if (g_quickSel < g_quickScroll) g_quickScroll = g_quickSel;
    if (g_quickSel >= g_quickScroll + vis) g_quickScroll = g_quickSel - vis + 1;
    g_quickScroll = std::max(0, std::min(g_quickScroll, std::max(0, n - vis)));
}

void on_key(as::Key key) {
    UiLock l;
    const as::Layout lay = current_layout();
    const int vis = std::max(1, lay.styleVisible);
    const as::Action a = as::apply_key(g_nav, key, style_counts(), vis);
    if (a.kind == as::ActionKind::Close) close_menu();
    else if (a.kind == as::ActionKind::Apply) choose(a.cat, a.style);
}

// ---- input hook (blocks the game's input while the panel is open) -----------------------------------------
typedef void (__attribute__((thiscall)) *SendEventsFn)(void* self, InputEvent** head);
SendEventsFn g_previous = nullptr;

void handle_event(const InputEvent* e) {
    if (e->type != kEvent_Button) return;
    const ButtonEvent* b = (const ButtonEvent*)e;
    if (!game::readable(b, sizeof(ButtonEvent))) return;

    // Handle QuickWheel release-to-apply if held > 160ms
    if (g_quickOpen && g_cfg.quickMode == as::QuickSwitchMode::QuickWheel &&
        e->device == kDevice_Keyboard && g_cfg.quickHotkeyScan &&
        b->scan == (uint32_t)g_cfg.quickHotkeyScan && b->value == 0.f) {
        if ((GetTickCount() - g_quickOpenedAt) > 160) {
            UiLock l;
            if (g_quickSel >= 0) choose(g_quickCat, g_quickSel);
            close_quick(true);
        }
        return;
    }

    if (b->value == 0.f || b->duration != 0.f) return;   // a fresh press only

    // DirectInput Mouse Wheel (scan 264 = WheelUp, 265 = WheelDown)
    if (e->device == kDevice_Mouse) {
        if (b->scan == 264 || b->scan == 265) {
            const DWORD now = GetTickCount();
            if (now - g_lastWheelTick >= 15) {
                g_lastWheelTick = now;
                const int step = (b->scan == 264) ? -1 : 1;
                UiLock l;
                if (g_open) scroll_main_by(step);
                else if (g_quickOpen) on_quick_key(step < 0 ? as::Key::Up : as::Key::Down);
            }
        }
        return;
    }

    if (e->device != kDevice_Keyboard && e->device != kDevice_Gamepad) return;
    if (e->device == kDevice_Keyboard && g_cfg.hotkeyScan && b->scan == (uint32_t)g_cfg.hotkeyScan) {
        if (g_open) close_menu();
        else { close_quick(true); open_menu(); }
        return;
    }
    if (g_quickOpen && e->device == kDevice_Keyboard && g_cfg.quickHotkeyScan && b->scan == (uint32_t)g_cfg.quickHotkeyScan) {
        close_quick(true);
        return;
    }
    as::Key k;
    const bool mapped = g_quickOpen
        ? (e->device == kDevice_Keyboard ? as::quick_key_from_dik(b->scan, k) : as::quick_key_from_pad(b->scan, k))
        : (e->device == kDevice_Keyboard ? as::key_from_dik(b->scan, k) : as::key_from_pad(b->scan, k));
    if (mapped) {
        if (g_open) on_key(k);
        else if (g_quickOpen) on_quick_key(k);
    }
}

void __attribute__((thiscall)) input_hook(void* self, InputEvent** head) {
    if (!g_previous) return;
    if ((g_open || g_quickOpen) && head) {
        int guard = 0;
        for (const InputEvent* e = *head; e && game::readable(e, sizeof(InputEvent)) && guard < 64; e = e->next, ++guard) handle_event(e);
        InputEvent* none = nullptr;
        g_previous(self, &none);                              // the game sees no input at all; the real list is untouched
        return;
    }
    if (head && g_cfgOk) {
        int guard = 0;
        for (const InputEvent* e = *head; e && game::readable(e, sizeof(ButtonEvent)) && guard < 64; e = e->next, ++guard) {
            if (e->type != kEvent_Button || e->device != kDevice_Keyboard) continue;
            const ButtonEvent* b = (const ButtonEvent*)e;
            if (b->value != 0.f && b->duration == 0.f) {
                if (g_cfg.hotkeyScan && b->scan == (uint32_t)g_cfg.hotkeyScan) toggle_menu();
                else if (g_cfg.quickHotkeyScan && b->scan == (uint32_t)g_cfg.quickHotkeyScan) trigger_quick();
            }
        }
    }
    g_previous(self, head);
}

bool install_input_hook() {
    if (g_inputInstalled) return true;
    uint8_t* site = (uint8_t*)kInputCallsite;
    if (!game::readable(site, 5) || site[0] != 0xE8) { aslog("input hook: call site is not a call; menu input will not be blocked"); return false; }
    const int32_t oldDisp = *(int32_t*)(site + 1);
    void* dest = (void*)((uintptr_t)site + 5 + oldDisp);
    if (!game::readable(dest, 1)) return false;
    if (std::memcmp(site, kVanillaCall, 5) != 0) aslog("input hook: preserving an earlier hook at the call site");
    g_previous = (SendEventsFn)dest;
    DWORD old = 0;
    if (!VirtualProtect(site, 5, PAGE_EXECUTE_READWRITE, &old)) { g_previous = nullptr; return false; }
    *(int32_t*)(site + 1) = (int32_t)((uintptr_t)&input_hook - ((uintptr_t)site + 5));
    DWORD unused = 0;
    VirtualProtect(site, 5, old, &unused);
    FlushInstructionCache(GetCurrentProcess(), site, 5);
    InterlockedExchange(&g_inputInstalled, 1);
    aslog("input hook: chained at %08X", (unsigned)kInputCallsite);
    return true;
}


// ---- 3D Inventory weapon capture (RunicWheel technique, transparent background) -------------------------
constexpr uintptr_t kDevicePtr             = 0x01BB0928u;
constexpr uintptr_t kInv3DManagerPtr       = 0x01B2E99Cu;
constexpr uintptr_t kInventoryMenuVtable   = 0x010E5B90u;
constexpr uintptr_t kInventoryRender       = 0x00849200u;
constexpr uintptr_t kInventoryRenderTail   = 0x00849217u;
constexpr unsigned  kPreviewCacheSize      = 64;
constexpr unsigned  kPreviewSide           = 256;
constexpr unsigned  kPreviewInner          = 236;

typedef void (__attribute__((thiscall)) *Inv3DRenderFn)(void* self);
Inv3DRenderFn      g_origInv3DRender = nullptr;
volatile LONG      g_invBridgeInstalled = 0;

struct PreviewSlot { uint32_t formId = 0; IDirect3DTexture9* tex = nullptr; };
PreviewSlot        g_previews[kPreviewCacheSize];
unsigned           g_previewNext = 0;
IDirect3DDevice9*  g_previewDev = nullptr;
IDirect3DSurface9* g_backupSurf = nullptr;
IDirect3DSurface9* g_captureSurf = nullptr;
UINT               g_surfW = 0, g_surfH = 0;
D3DFORMAT          g_surfFmt = D3DFMT_UNKNOWN;

void clear_preview_cache(IDirect3DDevice9* newDev) {
    if (g_backupSurf)  { g_backupSurf->Release();  g_backupSurf = nullptr; }
    if (g_captureSurf) { g_captureSurf->Release(); g_captureSurf = nullptr; }
    for (unsigned i = 0; i < kPreviewCacheSize; ++i) {
        if (g_previews[i].tex) { g_previews[i].tex->Release(); g_previews[i].tex = nullptr; }
        g_previews[i].formId = 0;
    }
    g_surfW = g_surfH = 0;
    g_surfFmt = D3DFMT_UNKNOWN;
    g_previewDev = newDev;
}

IDirect3DTexture9* find_preview_texture(uint32_t formId) {
    if (!formId) return nullptr;
    for (unsigned i = 0; i < kPreviewCacheSize; ++i)
        if (g_previews[i].formId == formId && g_previews[i].tex) return g_previews[i].tex;
    return nullptr;
}

uint32_t active_inventory_weapon_form() {
    if (!game::readable((const void*)kInv3DManagerPtr, 4)) return 0;
    uint8_t* mgr = *(uint8_t**)kInv3DManagerPtr;
    if (!game::readable(mgr, 0xD4)) return 0;
    const uint32_t count = *(const uint32_t*)(mgr + 0xD0);
    if (!count || count > 7) return 0;
    const uint8_t* rows = mgr + 0x44;
    for (uint32_t i = 0; i < count; ++i) {
        const uint8_t* row = rows + i * 0x14;
        void* model = *(void* const*)(row + 8);
        if (!model || !game::readable(model, 4)) continue;
        for (unsigned off = 0; off <= 4; off += 4) {
            uint8_t* form = *(uint8_t* const*)(row + off);
            if (form && game::readable(form, 0x14) && form[0x12] == 0x29) {
                return *(const uint32_t*)(form + 0x0C);
            }
        }
    }
    return 0;
}

bool ensure_capture_surfaces(IDirect3DDevice9* dev, const D3DSURFACE_DESC& desc) {
    if (g_previewDev != dev) clear_preview_cache(dev);
    if (g_backupSurf && g_captureSurf && g_surfW == desc.Width && g_surfH == desc.Height && g_surfFmt == desc.Format)
        return true;
    if (g_backupSurf)  { g_backupSurf->Release();  g_backupSurf = nullptr; }
    if (g_captureSurf) { g_captureSurf->Release(); g_captureSurf = nullptr; }
    if (FAILED(dev->CreateOffscreenPlainSurface(desc.Width, desc.Height, desc.Format, D3DPOOL_SYSTEMMEM, &g_backupSurf, nullptr)) || !g_backupSurf)
        return false;
    if (FAILED(dev->CreateOffscreenPlainSurface(desc.Width, desc.Height, desc.Format, D3DPOOL_SYSTEMMEM, &g_captureSurf, nullptr)) || !g_captureSurf) {
        g_backupSurf->Release(); g_backupSurf = nullptr; return false;
    }
    g_surfW = desc.Width; g_surfH = desc.Height; g_surfFmt = desc.Format;
    return true;
}

void cache_captured_weapon(IDirect3DDevice9* dev, uint32_t formId) {
    if (!dev || !g_captureSurf || !formId || g_surfW == 0 || g_surfH == 0) return;
    if (g_surfFmt != D3DFMT_A8R8G8B8 && g_surfFmt != D3DFMT_X8R8G8B8) return;
    D3DLOCKED_RECT src{};
    if (FAILED(g_captureSurf->LockRect(&src, nullptr, D3DLOCK_READONLY)) || !src.pBits || src.Pitch < (INT)(g_surfW * 4)) {
        if (src.pBits) g_captureSurf->UnlockRect();
        return;
    }
    UINT minX = g_surfW, minY = g_surfH, maxX = 0, maxY = 0, visible = 0;
    for (UINT y = 0; y < g_surfH; ++y) {
        const uint8_t* row = (const uint8_t*)src.pBits + y * (size_t)src.Pitch;
        for (UINT x = 0; x < g_surfW; ++x) {
            const uint8_t* px = row + x * 4; // BGRA
            const int dR = 255 - (int)px[2], dG = (int)px[1], dB = 255 - (int)px[0];
            const int diff = std::max(dR, std::max(dG, dB));
            if (diff > 4) {
                if (x < minX) minX = x;
                if (y < minY) minY = y;
                if (x > maxX) maxX = x;
                if (y > maxY) maxY = y;
                ++visible;
            }
        }
    }
    if (visible < 48 || minX >= maxX || minY >= maxY) {
        g_captureSurf->UnlockRect();
        return;
    }

    IDirect3DTexture9* tex = nullptr;
    if (FAILED(dev->CreateTexture(kPreviewSide, kPreviewSide, 1, 0, D3DFMT_A8R8G8B8, D3DPOOL_MANAGED, &tex, nullptr)) || !tex) {
        g_captureSurf->UnlockRect();
        return;
    }
    D3DLOCKED_RECT dst{};
    if (FAILED(tex->LockRect(0, &dst, nullptr, 0)) || !dst.pBits || dst.Pitch < (INT)(kPreviewSide * 4)) {
        if (dst.pBits) tex->UnlockRect(0);
        tex->Release();
        g_captureSurf->UnlockRect();
        return;
    }
    for (unsigned y = 0; y < kPreviewSide; ++y)
        std::memset((uint8_t*)dst.pBits + y * (size_t)dst.Pitch, 0, kPreviewSide * 4);

    const unsigned cropW = maxX - minX + 1, cropH = maxY - minY + 1;
    const float sc = (cropW > cropH) ? ((float)kPreviewInner / cropW) : ((float)kPreviewInner / cropH);
    const unsigned outW = std::max(1u, std::min(kPreviewSide, (unsigned)(cropW * sc + 0.5f)));
    const unsigned outH = std::max(1u, std::min(kPreviewSide, (unsigned)(cropH * sc + 0.5f)));
    const unsigned offX = (kPreviewSide - outW) / 2, offY = (kPreviewSide - outH) / 2;

    for (unsigned y = 0; y < outH; ++y) {
        const unsigned sy = std::min(g_surfH - 1, (unsigned)(minY + (unsigned)((float)y / sc)));
        const uint8_t* srow = (const uint8_t*)src.pBits + sy * (size_t)src.Pitch;
        uint8_t* drow = (uint8_t*)dst.pBits + (offY + y) * (size_t)dst.Pitch;
        for (unsigned x = 0; x < outW; ++x) {
            const unsigned sx = std::min(g_surfW - 1, (unsigned)(minX + (unsigned)((float)x / sc)));
            const uint8_t* s = srow + sx * 4;
            uint8_t* d = drow + (offX + x) * 4;
            const int dR = 255 - (int)s[2], dG = (int)s[1], dB = 255 - (int)s[0];
            const int diff = std::max(dR, std::max(dG, dB));
            if (diff <= 4) { d[0] = d[1] = d[2] = d[3] = 0; continue; }
            const int a = std::min(255, diff * 4);
            d[0] = s[0]; d[1] = s[1]; d[2] = s[2]; d[3] = (uint8_t)a;
        }
    }
    tex->UnlockRect(0);
    g_captureSurf->UnlockRect();

    int slot = -1;
    for (unsigned i = 0; i < kPreviewCacheSize; ++i)
        if (!g_previews[i].formId) { slot = (int)i; break; }
    if (slot < 0) slot = (int)(g_previewNext++ % kPreviewCacheSize);
    if (g_previews[slot].tex) g_previews[slot].tex->Release();
    g_previews[slot].formId = formId;
    g_previews[slot].tex = tex;
    aslog("preview: cached 3D weapon texture for FormID %08X", formId);
}

void __attribute__((thiscall)) inventory3d_render_bridge(void* self) {
    if (!g_origInv3DRender) return;
    IDirect3DDevice9* dev = g_previewDev;
    if (!dev && game::readable((const void*)kDevicePtr, 4)) dev = *(IDirect3DDevice9**)kDevicePtr;
    const uint32_t formId = active_inventory_weapon_form();
    if (formId && dev && !find_preview_texture(formId)) {
        IDirect3DSurface9* back = nullptr;
        if (SUCCEEDED(dev->GetBackBuffer(0, 0, D3DBACKBUFFER_TYPE_MONO, &back)) && back) {
            D3DSURFACE_DESC desc{};
            if (SUCCEEDED(back->GetDesc(&desc)) && ensure_capture_surfaces(dev, desc)) {
                if (SUCCEEDED(dev->GetRenderTargetData(back, g_backupSurf)) &&
                    SUCCEEDED(dev->ColorFill(back, nullptr, 0xFFFF00FFu))) {
                    g_origInv3DRender(self);
                    dev->GetRenderTargetData(back, g_captureSurf);
                    dev->UpdateSurface(g_backupSurf, nullptr, back, nullptr);
                    cache_captured_weapon(dev, formId);
                    back->Release();
                    return;
                }
            }
            back->Release();
        }
    }
    g_origInv3DRender(self);
}

void install_inventory_render_bridge() {
    if (g_invBridgeInstalled) return;
    void** vt = (void**)kInventoryMenuVtable;
    if (!game::readable(vt, 7 * sizeof(void*)) || vt[6] != (void*)kInventoryRender) return;
    const uint8_t expected[17] = { 0x8B,0x49,0x08,0x85,0xC9,0x74,0x15,0x8B,0x01,0x8B,0x90,0x98,0x00,0x00,0x00,0xFF,0xD2 };
    const uint8_t* fn = (const uint8_t*)kInventoryRender;
    if (!game::readable(fn, 29) || std::memcmp(fn, expected, sizeof(expected)) != 0) return;
    uint8_t* site = (uint8_t*)kInventoryRenderTail;
    if (!game::readable(site, 5) || site[0] != 0xE9) return;
    const int32_t oldRel = *(const int32_t*)(site + 1);
    void* target = (void*)(site + 5 + oldRel);
    if (!game::readable(target, 1)) return;
    g_origInv3DRender = (Inv3DRenderFn)target;
    DWORD old = 0;
    if (!VirtualProtect(site, 5, PAGE_EXECUTE_READWRITE, &old)) { g_origInv3DRender = nullptr; return; }
    *(int32_t*)(site + 1) = (int32_t)((uintptr_t)&inventory3d_render_bridge - ((uintptr_t)site + 5));
    DWORD unused = 0;
    VirtualProtect(site, 5, old, &unused);
    FlushInstructionCache(GetCurrentProcess(), site, 5);
    InterlockedExchange(&g_invBridgeInstalled, 1);
    aslog("preview: InventoryMenu 3D capture bridge installed");
}

// ---- SKSE messages ---------------------------------------------------------------------------------------
void on_message(SKSEMessage* m) {
    switch (m->type) {
        case kMsg_InputLoaded: install_input_hook(); break;
        case kMsg_DataLoaded:
            load_config();
            if (g_cfgOk) { game::init(&g_cfg); game::request_refresh(); }
            install_inventory_render_bridge();
            break;
        case kMsg_PostLoadGame:
            aslog("PostLoadGame: load %s", m->data ? "succeeded" : "FAILED");
            close_quick(false);
            if (m->data) game::request_refresh();
            break;
        case kMsg_NewGame: close_quick(false); game::request_refresh(); break;
        default: break;
    }
}

} // namespace

// ---- logging (declared in log.h) ----------------------------------------------------------------------------
void aslog(const char* fmt, ...) {
    if (!g_log) return;
    EnterCriticalSection(&g_logCs);
    SYSTEMTIME t; GetLocalTime(&t);
    fprintf(g_log, "%02d:%02d:%02d.%03d ", t.wHour, t.wMinute, t.wSecond, t.wMilliseconds);
    va_list ap; va_start(ap, fmt); vfprintf(g_log, fmt, ap); va_end(ap);
    fputc('\n', g_log); fflush(g_log);
    LeaveCriticalSection(&g_logCs);
}

// ---- SKSE entry points ---------------------------------------------------------------------------------------
extern "C" {

__declspec(dllexport) bool SKSEPlugin_Query(const SKSEInterface* skse, PluginInfo* info) {
    info->infoVersion = 1; info->name = "AnimStance"; info->version = 1;
    if (skse->isEditor) return false;
    return skse->runtimeVersion == kRuntime_1_9_32_0;
}

__declspec(dllexport) bool SKSEPlugin_Load(const SKSEInterface* skse) {
    InitializeCriticalSection(&g_logCs);
    InitializeCriticalSection(&g_uiCs);
    char exe[MAX_PATH]; GetModuleFileNameA(nullptr, exe, MAX_PATH);
    std::string s(exe); const size_t k = s.find_last_of("\\/");
    g_dir = (k == std::string::npos ? std::string() : s.substr(0, k + 1)) + "Data\\SKSE\\Plugins\\";
    g_log = fopen((g_dir + "AnimStance.log").c_str(), "w");
    aslog("AnimStance %s loading", kVersion);
    game::set_task_interface(skse->QueryInterface(kInterface_Task));
    SKSEMessagingInterface* msg = (SKSEMessagingInterface*)skse->QueryInterface(kInterface_Messaging);
    if (!msg || !msg->RegisterListener(skse->GetPluginHandle(), "SKSE", on_message)) { aslog("ERROR: could not register for SKSE messages"); return true; }
    aslog("registered; waiting for InputLoaded and DataLoaded");
    return true;
}

} // extern "C"

// ---- KHA-OS plugin API v2 ------------------------------------------------------------------------------------
KHAOS_ABI bool KHAOS_Query(KHAOS_PluginInfo* info) {
    if (!info || info->structSize < sizeof(KHAOS_PluginInfo) || info->apiVersion < KHAOS_API_VERSION_MIN) return false;
    info->apiVersion = KHAOS_API_VERSION; info->structSize = sizeof(KHAOS_PluginInfo); info->flags = 0;
    info->pluginId = "animstance.le"; info->displayName = "AnimStance LE";
    info->category = "Animation"; info->dllName = "AnimStance.dll";
    static char hkBuf[16]; if (g_cfg.hotkeyScan > 0) std::snprintf(hkBuf, sizeof hkBuf, "DIK_%d", g_cfg.hotkeyScan); else std::snprintf(hkBuf, sizeof hkBuf, "None");
    info->originalHotkey = hkBuf;
    info->description = "Choose which animation style (OAR/DAR pack) plays for each weapon type";
    return true;
}
KHAOS_ABI void KHAOS_SetHosted(bool hosted) {
    InterlockedExchange(&g_hosted, hosted ? 1 : 0);
    if (!hosted) InterlockedExchange(&g_open, 0);
    aslog(hosted ? "KHAOS host attached" : "KHAOS host detached");
}
KHAOS_ABI void KHAOS_ToggleMenu() { toggle_menu(); }
KHAOS_ABI bool KHAOS_IsMenuOpen() { return (g_open != 0) || (g_quickOpen != 0); }

KHAOS_ABI void KHAOS_RenderFrame(void* hwnd, void* device, int width, int height) {
    (void)hwnd;
    if ((!g_open && !g_quickOpen) || !device || width < 640 || height < 480 || !g_cfgOk) return;
    UiLock l;
    g_w = width; g_h = height;
    if (g_previewDev != (IDirect3DDevice9*)device) clear_preview_cache((IDirect3DDevice9*)device);
    const DWORD now = GetTickCount();
    if (g_verifyAt && (int)(now - g_verifyAt) >= 0) { g_verifyAt = 0; game::request_refresh(true); }
    const game::Snapshot snap = game::snapshot();
    if (g_pendingSnapSync && snap.seq != g_openSnapSeq) {
        g_pendingSnapSync = false;
        sync_nav_to_snapshot(snap);
    }
    const game::Result res = game::last_result();
    if (res.seq != g_seenResult) {
        g_seenResult = res.seq;
        if (res.cat >= 0 && res.cat < (int)g_cfg.categories.size() && res.style >= 0 && res.style < (int)g_cfg.categories[res.cat].styles.size()) {
            const std::string& nm = g_cfg.categories[res.cat].styles[res.style].name;
            if (res.status == game::Status::Applied) set_status("Applied: " + nm, ui::StatusKind::Ok);
            else if (res.status == game::Status::Failed) set_status("Could not confirm '" + nm + "' (see AnimStance.log)", ui::StatusKind::Error);
        }
    }
    ui::Model m;
    m.cfg = &g_cfg; m.nav = g_nav; m.hover = g_hover;
    m.equippedCat = equipped_category(snap);
    m.current = current_styles(snap);
    m.pluginLoaded = snap.pluginLoaded; m.nativesOk = snap.nativesOk;
    m.status = g_status; m.statusKind = g_statusKind;
    const as::Layout layout = current_layout();
    CURSORINFO ci; ci.cbSize = sizeof ci;
    m.drawPointer = GetCursorInfo(&ci) && !(ci.flags & CURSOR_SHOWING);
    m.pointerX = g_px >= 0 ? g_px : layout.panel.x + layout.panel.w * .5f;
    m.pointerY = g_py >= 0 ? g_py : layout.panel.y + layout.panel.h * .5f;
    static bool loggedFirst = false;
    if (!loggedFirst) { loggedFirst = true; aslog("first RenderFrame: %dx%d device=%p hwnd=%p", width, height, device, hwnd); }
    bool drawOk = true;
    if (g_open) {
        drawOk = ui::draw((IDirect3DDevice9*)device, width, height, m, layout);
    } else if (g_quickOpen && g_quickCat >= 0 && g_quickCat < (int)g_cfg.categories.size()) {
        ui::QuickModel qm;
        qm.kind = (g_cfg.quickMode == as::QuickSwitchMode::QuickWheel) ? ui::QuickOverlayKind::QuickWheel
                : ((g_cfg.quickMode == as::QuickSwitchMode::QuickBar) ? ui::QuickOverlayKind::QuickBar : ui::QuickOverlayKind::Showcase);
        qm.catId = g_cfg.categories[g_quickCat].id;
        qm.catLabel = g_cfg.categories[g_quickCat].label;
        qm.weaponName = snap.weaponName;
        qm.previewTex = find_preview_texture(snap.weaponFormId);
        qm.styles = g_cfg.categories[g_quickCat].styles;
        qm.activeStyle = (g_quickCat < (int)m.current.size()) ? m.current[g_quickCat] : 0;
        qm.selectedIndex = g_quickSel;
        qm.scroll = g_quickScroll;
        qm.drawPointer = m.drawPointer;
        qm.pointerX = g_px >= 0 ? g_px : width * 0.5f;
        qm.pointerY = g_py >= 0 ? g_py : height * 0.5f;
        drawOk = ui::draw_quick((IDirect3DDevice9*)device, width, height, qm);
    }
    if (drawOk) {
        g_drawFailStreak = 0;
    } else {
        ++g_drawFailStreak;
        if (g_drawFailStreak == 1) aslog("UI drawing failed: %s", ui::last_error());
        if (g_drawFailStreak >= 20) { InterlockedExchange(&g_open, 0); aslog("UI drawing failed %d frames in a row (%s); menu closed", g_drawFailStreak, ui::last_error()); g_drawFailStreak = 0; }
    }
}

KHAOS_ABI bool KHAOS_ProcessWndProc(void* hwnd, unsigned int msg, uintptr_t wp, intptr_t lp) {
    if ((!g_open && !g_quickOpen) || !g_cfgOk) return false;
    if (msg == 0x0008 /*WM_KILLFOCUS*/ || (msg == 0x001C /*WM_ACTIVATEAPP*/ && wp == 0)) { g_dragMode = 0; close_menu(); close_quick(); return false; }
    if (msg < 0x0200 || msg > 0x020E) return false;                         // not a mouse message
    UiLock l;
    RECT rc; float sx = 1.f, sy = 1.f;
    if (hwnd && GetClientRect((HWND)hwnd, &rc) && rc.right > 0 && rc.bottom > 0 && g_w > 0) { sx = (float)g_w / rc.right; sy = (float)g_h / rc.bottom; }
    if (msg == 0x020A /*WM_MOUSEWHEEL*/ && g_w > 0) {
        const DWORD now = GetTickCount();
        if (now - g_lastWheelTick >= 15) {
            g_lastWheelTick = now;
            const int delta = (int16_t)((wp >> 16) & 0xFFFF);
            const int step = delta > 0 ? -1 : 1;
            if (g_open) scroll_main_by(step);
            else if (g_quickOpen) {
                const int n = (g_quickCat >= 0 && g_quickCat < (int)g_cfg.categories.size()) ? (int)g_cfg.categories[g_quickCat].styles.size() : 0;
                if (n > 0) {
                    if (g_cfg.quickMode == as::QuickSwitchMode::QuickWheel) {
                        g_quickSel = (g_quickSel + step + n) % n;
                    } else {
                        const int vis = ui::quick_bar_visible_rows(n);
                        g_quickScroll = std::max(0, std::min(std::max(0, n - vis), g_quickScroll + step));
                    }
                }
            }
        }
        return true;
    }
    if (msg == 0x0202 /*WM_LBUTTONUP*/) {
        g_dragMode = 0;
        return true;
    }
    if (msg == 0x0200 || msg == 0x0201) {
        g_px = (float)(int16_t)(lp & 0xFFFF) * sx;
        g_py = (float)(int16_t)((lp >> 16) & 0xFFFF) * sy;
        if (g_w > 0) {
            if (msg == 0x0200 && g_dragMode == 1) {
                const float dx = g_px - g_dragStartX, dy = g_py - g_dragStartY;
                g_panelX = std::max(0.f, std::min((float)g_w - g_dragOrigW, g_dragOrigX + dx));
                g_panelY = std::max(0.f, std::min((float)g_h - g_dragOrigH, g_dragOrigY + dy));
                return true;
            }
            if (msg == 0x0200 && g_dragMode == 2) {
                const float dx = g_px - g_dragStartX, dy = g_py - g_dragStartY;
                const as::Layout curL = current_layout();
                const float s = curL.scale;
                g_panelW = std::max(600.f * s, std::min((float)g_w - g_dragOrigX, g_dragOrigW + dx));
                g_panelH = std::max(380.f * s, std::min((float)g_h - g_dragOrigY, g_dragOrigH + dy));
                return true;
            }
            if (g_quickOpen && g_quickCat >= 0 && g_quickCat < (int)g_cfg.categories.size()) {
                const int n = (int)g_cfg.categories[g_quickCat].styles.size();
                if (g_cfg.quickMode == as::QuickSwitchMode::QuickWheel) {
                    int idx = ui::quick_wheel_hit_test(g_w, g_h, n, g_px, g_py);
                    if (idx >= 0) g_quickSel = idx;
                    if (msg == 0x0201) {
                        if (idx >= 0) choose(g_quickCat, idx);
                        close_quick(false);
                    }
                } else {
                    int idx = (g_cfg.quickMode == as::QuickSwitchMode::Showcase)
                        ? ui::showcase_hit_test(g_w, g_h, n, g_quickScroll, g_px, g_py)
                        : ui::quick_bar_hit_test(g_w, g_h, n, g_quickScroll, g_px, g_py);
                    if (idx >= 0) g_quickSel = idx;
                    if (msg == 0x0201) {
                        if (idx >= 0) choose(g_quickCat, idx);
                        close_quick(false);
                    }
                }
                return true;
            }
            const as::Layout layout = current_layout();
            g_hover = as::hit_test(layout, g_px, g_py);
            if (msg == 0x0201) {
                if (g_hover.kind == as::HitKind::Close) {
                    close_menu();
                } else if (g_hover.kind == as::HitKind::QuickModeBtn) {
                    save_quick_mode((as::QuickSwitchMode)g_hover.index);
                    set_status(std::string("Quick-Switch mode: ") + (g_hover.index == 0 ? "Showcase (Slow-Mo)" : (g_hover.index == 1 ? "Quick Bar" : "Quick Wheel")), ui::StatusKind::Info);
                } else if (g_hover.kind == as::HitKind::HeaderDrag) {
                    g_dragMode = 1;
                    g_dragStartX = g_px; g_dragStartY = g_py;
                    g_dragOrigX = layout.panel.x; g_dragOrigY = layout.panel.y;
                    g_dragOrigW = layout.panel.w; g_dragOrigH = layout.panel.h;
                    if (g_panelX < 0.f) { g_panelX = layout.panel.x; g_panelY = layout.panel.y; g_panelW = layout.panel.w; g_panelH = layout.panel.h; }
                } else if (g_hover.kind == as::HitKind::ResizeGrip) {
                    g_dragMode = 2;
                    g_dragStartX = g_px; g_dragStartY = g_py;
                    g_dragOrigX = layout.panel.x; g_dragOrigY = layout.panel.y;
                    g_dragOrigW = layout.panel.w; g_dragOrigH = layout.panel.h;
                    if (g_panelX < 0.f) { g_panelX = layout.panel.x; g_panelY = layout.panel.y; g_panelW = layout.panel.w; g_panelH = layout.panel.h; }
                } else if (g_hover.kind == as::HitKind::Category) {
                    g_nav.cat = g_hover.index; g_nav.style = 0; g_nav.styleScroll = 0; g_nav.focusCol = 0;
                } else if (g_hover.kind == as::HitKind::Style) {
                    g_nav.style = g_hover.index; g_nav.focusCol = 1; choose(g_nav.cat, g_nav.style);
                }
            }
        }
    }
    return true;                                                              // the panel owns the mouse while open
}
