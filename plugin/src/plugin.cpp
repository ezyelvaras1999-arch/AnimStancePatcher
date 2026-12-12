// AnimStance LE - SKSE plugin (Skyrim LE 1.9.32.0 + SKSE 1.7.3) and KHA-OS panel.
// Picks which animation style (OAR/DAR pack) plays for the weapon type in hand by adding/removing the
// selector abilities of AnimStanceLE.esp, with no Papyrus involved.
#include "abi.h"
#include "core.h"
#include "game.h"
#include "log.h"
#include "render.h"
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

volatile LONG    g_open = 0, g_hosted = 0, g_inputInstalled = 0;
as::Nav          g_nav;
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

void open_menu() {
    if (!g_cfgOk) return;
    UiLock l;
    const game::Snapshot s = game::snapshot();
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
    if (e->type != kEvent_Button || (e->device != kDevice_Keyboard && e->device != kDevice_Gamepad)) return;
    const ButtonEvent* b = (const ButtonEvent*)e;
    if (!game::readable(b, sizeof(ButtonEvent)) || b->value == 0.f || b->duration != 0.f) return;   // a fresh press only
    if (e->device == kDevice_Keyboard && g_cfg.hotkeyScan && b->scan == (uint32_t)g_cfg.hotkeyScan) {
        close_menu();
        return;
    }
    as::Key k;
    const bool mapped = e->device == kDevice_Keyboard ? as::key_from_dik(b->scan, k) : as::key_from_pad(b->scan, k);
    if (mapped) on_key(k);
}

void __attribute__((thiscall)) input_hook(void* self, InputEvent** head) {
    if (!g_previous) return;
    if (g_open && head) {
        int guard = 0;
        for (const InputEvent* e = *head; e && game::readable(e, sizeof(InputEvent)) && guard < 64; e = e->next, ++guard) handle_event(e);
        InputEvent* none = nullptr;
        g_previous(self, &none);                              // the game sees no input at all; the real list is untouched
        return;
    }
    if (head && g_cfg.hotkeyScan && g_cfgOk) {
        int guard = 0;
        for (const InputEvent* e = *head; e && game::readable(e, sizeof(ButtonEvent)) && guard < 64; e = e->next, ++guard) {
            if (e->type != kEvent_Button || e->device != kDevice_Keyboard) continue;
            const ButtonEvent* b = (const ButtonEvent*)e;
            if (b->scan == (uint32_t)g_cfg.hotkeyScan && b->value != 0.f && b->duration == 0.f) toggle_menu();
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

// ---- SKSE messages ---------------------------------------------------------------------------------------
void on_message(SKSEMessage* m) {
    switch (m->type) {
        case kMsg_InputLoaded: install_input_hook(); break;
        case kMsg_DataLoaded:
            load_config();
            if (g_cfgOk) { game::init(&g_cfg); game::request_refresh(); }
            break;
        case kMsg_PostLoadGame:
            aslog("PostLoadGame: load %s", m->data ? "succeeded" : "FAILED");
            if (m->data) game::request_refresh();
            break;
        case kMsg_NewGame: game::request_refresh(); break;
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
KHAOS_ABI bool KHAOS_IsMenuOpen() { return g_open != 0; }

KHAOS_ABI void KHAOS_RenderFrame(void* hwnd, void* device, int width, int height) {
    (void)hwnd;
    if (!g_open || !device || width < 640 || height < 480 || !g_cfgOk) return;
    UiLock l;
    g_w = width; g_h = height;
    const DWORD now = GetTickCount();
    if (g_verifyAt && (int)(now - g_verifyAt) >= 0) { g_verifyAt = 0; game::request_refresh(true); }
    const game::Snapshot snap = game::snapshot();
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
    if (ui::draw((IDirect3DDevice9*)device, width, height, m, layout)) {
        g_drawFailStreak = 0;
    } else {
        ++g_drawFailStreak;
        if (g_drawFailStreak == 1) aslog("UI drawing failed: %s", ui::last_error());
        if (g_drawFailStreak >= 20) { InterlockedExchange(&g_open, 0); aslog("UI drawing failed %d frames in a row (%s); menu closed", g_drawFailStreak, ui::last_error()); g_drawFailStreak = 0; }
    }
}

KHAOS_ABI bool KHAOS_ProcessWndProc(void* hwnd, unsigned int msg, uintptr_t wp, intptr_t lp) {
    if (!g_open || !g_cfgOk) return false;
    if (msg == 0x0008 /*WM_KILLFOCUS*/ || (msg == 0x001C /*WM_ACTIVATEAPP*/ && wp == 0)) { g_dragMode = 0; close_menu(); return false; }
    if (msg < 0x0200 || msg > 0x020E) return false;                         // not a mouse message
    UiLock l;
    RECT rc; float sx = 1.f, sy = 1.f;
    if (hwnd && GetClientRect((HWND)hwnd, &rc) && rc.right > 0 && rc.bottom > 0 && g_w > 0) { sx = (float)g_w / rc.right; sy = (float)g_h / rc.bottom; }
    if (msg == 0x020A /*WM_MOUSEWHEEL*/ && g_w > 0) {
        const int delta = (int16_t)((wp >> 16) & 0xFFFF);
        const int step = delta > 0 ? -1 : 1;
        const as::Layout layout = current_layout();
        if (layout.catList.contains(g_px, g_py)) {
            const int maxC = std::max(0, (int)g_cfg.categories.size() - layout.catVisible);
            g_nav.catScroll = std::max(0, std::min(maxC, g_nav.catScroll + step));
        } else {
            const int curCat = std::max(0, std::min(g_nav.cat, (int)g_cfg.categories.size() - 1));
            const int totalS = g_cfg.categories.empty() ? 0 : (int)g_cfg.categories[curCat].styles.size();
            const int maxS = std::max(0, totalS - layout.styleVisible);
            g_nav.styleScroll = std::max(0, std::min(maxS, g_nav.styleScroll + step));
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
            const as::Layout layout = current_layout();
            g_hover = as::hit_test(layout, g_px, g_py);
            if (msg == 0x0201) {
                if (g_hover.kind == as::HitKind::Close) {
                    close_menu();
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
                    g_nav.cat = g_hover.index; g_nav.style = 0; g_nav.styleScroll = 0;
                } else if (g_hover.kind == as::HitKind::Style) {
                    g_nav.style = g_hover.index; choose(g_nav.cat, g_nav.style);
                }
            }
        }
    }
    return true;                                                              // the panel owns the mouse while open
}
