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
#include <map>
#include <set>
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
int              g_activeTab = 0;                    // 0 = MAIN, 1 = SETTINGS
bool             g_capturingQuickKey = false;
bool             g_capturingModKey = false;
bool             g_hudEditMode = false;
int              g_hudEditTarget = 0;                // 0 = WEAPON, 1 = PACK LIST
int              g_bkTextScale = 100, g_bkWeaponScale = 100;
int              g_bkWeaponOffX = 0, g_bkWeaponOffY = 0, g_bkListOffX = 0, g_bkListOffY = 0;
DWORD            g_holdStartTick = 0;
bool             g_holdTriggered = false;
bool             g_modHeld = false;
bool             g_mainHeld = false;
DWORD            g_menuHoldStartTick = 0;
bool             g_menuHoldTriggered = false;
bool             g_menuModHeld = false;
bool             g_menuMainHeld = false;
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
std::map<int, int> g_suspendedStyles;                // cat -> saved style index while specific weapon is equipped
bool               g_isSpecificEquipped = false;
uint32_t           g_lastSpecificForm = 0;
int                g_lastSpecificCat = -1;
std::set<int>      g_nativeOverrideCats;             // categories explicitly set to Default/Native via R/X
std::set<int>      g_autoAppliedCats;                // categories already auto-initialized this load
DWORD              g_lastEquipCheckTick = 0;
uint32_t           g_lastSeenFormId = 0;
int                g_lastSeenCat = -1;
bool               g_lastInputIsGamepad = false;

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
int equipped_category_from_peek(const game::EquippedPeek& ep) {
    if (!ep.valid || ep.weaponType == -1) return -1;
    const char* exact = as::category_for_equipped(ep.weaponType, ep.leftHand, ep.rightKeyword, ep.leftKeyword);
    if (exact && *exact) {
        int idx = as::find_category(g_cfg, exact);
        if (idx >= 0) return idx;
        static std::string lastMiss;
        if (lastMiss != exact) {
            lastMiss = exact;
            aslog("hands: exact category '%s' not configured (no styles); falling back to 1H base (rightType=%d leftHand=%d)",
                  exact, ep.weaponType, (int)ep.leftHand);
        }
    }
    return as::find_category(g_cfg, as::category_for_weapon_type(ep.weaponType));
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

void save_ini_setting(const char* key, int value) {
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
        size_t eq = t.find('=');
        if (eq != std::string::npos && !t.empty() && t[0] != '#' && t[0] != ';') {
            std::string k = as::trim(t.substr(0, eq));
            if (_stricmp(k.c_str(), key) == 0) {
                l = std::string(key) + "=" + std::to_string(value);
                replaced = true;
                break;
            }
        }
    }
    if (!replaced) {
        size_t insertAt = lines.size();
        for (size_t i = 0; i < lines.size(); ++i) {
            if (as::trim(lines[i]) == "[Categories]") { insertAt = i; break; }
        }
        lines.insert(lines.begin() + insertAt, std::string(key) + "=" + std::to_string(value));
    }
    FILE* f = fopen(iniPath.c_str(), "wb");
    if (f) {
        for (size_t i = 0; i < lines.size(); ++i) {
            fwrite(lines[i].data(), 1, lines[i].size(), f);
            fputc('\n', f);
        }
        fclose(f);
    }
}

int encode_input_code(uint32_t device, uint32_t scan) {
    if (device == kDevice_Keyboard) return (scan > 0 && scan <= 255) ? (int)scan : 0;
    if (device == kDevice_Mouse) return (scan == 264 || scan == 265) ? 0 : (256 + (int)scan);
    if (device == kDevice_Gamepad) return scan ? (0x1000 + (int)scan) : 0;
    return 0;
}

bool matches_input_code(int code, uint32_t device, uint32_t scan) {
    if (code <= 0) return false;
    return encode_input_code(device, scan) == code;
}

void save_hud_settings() {
    save_ini_setting("QuickTextScale", g_cfg.quickTextScale);
    save_ini_setting("QuickWeaponScale", g_cfg.quickWeaponScale);
    save_ini_setting("QuickWeaponOffX", g_cfg.quickWeaponOffX);
    save_ini_setting("QuickWeaponOffY", g_cfg.quickWeaponOffY);
    save_ini_setting("QuickListOffX", g_cfg.quickListOffX);
    save_ini_setting("QuickListOffY", g_cfg.quickListOffY);
}

void enter_hud_edit() {
    g_hudEditMode = true;
    g_hudEditTarget = 0;
    g_bkTextScale = g_cfg.quickTextScale;
    g_bkWeaponScale = g_cfg.quickWeaponScale;
    g_bkWeaponOffX = g_cfg.quickWeaponOffX;
    g_bkWeaponOffY = g_cfg.quickWeaponOffY;
    g_bkListOffX = g_cfg.quickListOffX;
    g_bkListOffY = g_cfg.quickListOffY;
    // Ensure we have a valid category to preview
    if (g_cfg.categories.empty()) { g_hudEditMode = false; return; }
    const game::Snapshot s = game::snapshot();
    const game::EquippedPeek ep = game::peek_equipped();
    int eq = ep.valid ? equipped_category_from_peek(ep) : equipped_category(s);
    if (eq < 0 || eq >= (int)g_cfg.categories.size()) eq = 0;
    g_quickCat = eq;
    const std::vector<int> cur = current_styles(s);
    g_quickSel = (eq < (int)cur.size() && cur[eq] >= 0) ? cur[eq] : 0;
    const int sc = (int)g_cfg.categories[eq].styles.size();
    const int vis = ui::quick_bar_visible_rows(sc);
    g_quickScroll = std::max(0, std::min(g_quickSel - vis + 1, std::max(0, sc - vis)));
    set_status("HUD Edit Mode active", ui::StatusKind::Info);
}

void exit_hud_edit(bool save) {
    if (!g_hudEditMode) return;
    if (save) {
        save_hud_settings();
        set_status("HUD position & scale saved", ui::StatusKind::Ok);
    } else {
        g_cfg.quickTextScale = g_bkTextScale;
        g_cfg.quickWeaponScale = g_bkWeaponScale;
        g_cfg.quickWeaponOffX = g_bkWeaponOffX;
        g_cfg.quickWeaponOffY = g_bkWeaponOffY;
        g_cfg.quickListOffX = g_bkListOffX;
        g_cfg.quickListOffY = g_bkListOffY;
        set_status("HUD edit cancelled", ui::StatusKind::Info);
    }
    g_hudEditMode = false;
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
    const game::EquippedPeek ep = game::peek_equipped();
    const int eq = ep.valid ? equipped_category_from_peek(ep) : equipped_category(s);
    if (g_open) {
        g_nav.cat = eq >= 0 ? eq : 0;
        g_nav.style = (g_nav.cat < (int)cur.size() && cur[g_nav.cat] >= 0) ? cur[g_nav.cat] : 0;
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
            g_quickSel = (g_quickCat < (int)cur.size() && cur[g_quickCat] >= 0) ? cur[g_quickCat] : 0;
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
    g_nav.style = (g_nav.cat < (int)cur.size() && cur[g_nav.cat] >= 0) ? cur[g_nav.cat] : 0;
    const as::Layout lay = current_layout();
    const int vis = std::max(1, lay.styleVisible);
    g_nav.catScroll = std::max(0, std::min(g_nav.cat - vis + 1, std::max(0, (int)g_cfg.categories.size() - vis)));
    if (g_nav.cat < g_nav.catScroll) g_nav.catScroll = g_nav.cat;
    const int sc = g_nav.cat < (int)g_cfg.categories.size() ? (int)g_cfg.categories[g_nav.cat].styles.size() : 0;
    g_nav.styleScroll = std::max(0, std::min(g_nav.style - vis + 1, std::max(0, sc - vis)));
    if (g_nav.style < g_nav.styleScroll) g_nav.styleScroll = g_nav.style;
    g_activeTab = 0;
    g_capturingQuickKey = false;
    g_capturingModKey = false;
    g_hudEditMode = false;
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
    g_capturingQuickKey = false;
    g_capturingModKey = false;
    if (g_hudEditMode) exit_hud_edit(false);
    if (!InterlockedExchange(&g_open, 0)) return;
    aslog("menu closed");
}
void toggle_menu() { if (g_open) close_menu(); else open_menu(); }

bool is_specific_weapon(uint32_t formId, const std::string& weaponName) {
    if (formId != 0) {
        const uint32_t modByte = (formId >> 24) & 0xFFu;
        auto is_base_master = [](const std::string& name) {
            return _stricmp(name.c_str(), "Skyrim.esm") == 0 ||
                   _stricmp(name.c_str(), "Update.esm") == 0 ||
                   _stricmp(name.c_str(), "Dawnguard.esm") == 0 ||
                   _stricmp(name.c_str(), "HearthFires.esm") == 0 ||
                   _stricmp(name.c_str(), "Dragonborn.esm") == 0;
        };
        for (const std::string& plug : g_cfg.specificWeaponPlugins) {
            if (is_base_master(plug)) continue; // never lock all vanilla weapons via whole-ESP rule
            const int idx = game::find_plugin_index(plug);
            if (idx >= 0 && (uint32_t)idx == modByte) return true;
        }
        for (const auto& ref : g_cfg.specificWeaponRefs) {
            const uint32_t resolved = game::resolve_plugin_form(ref.plugin, ref.localFormId);
            if (resolved != 0 && resolved == formId) return true;
        }
        const uint32_t local = formId & 0x00FFFFFFu;
        for (uint32_t f : g_cfg.specificWeaponForms)
            if (f == formId || f == local) return true;
    }
    if (!weaponName.empty()) {
        for (const std::string& n : g_cfg.specificWeaponNames)
            if (_stricmp(n.c_str(), weaponName.c_str()) == 0) return true;
    }
    return false;
}

void choose(int cat, int style) {
    if (cat < 0 || cat >= (int)g_cfg.categories.size()) return;
    if (style == -1) {
        g_nativeOverrideCats.insert(cat);
        game::request_switch(cat, -1);
        set_status("Default / Native animation active", ui::StatusKind::Info);
        g_verifyAt = GetTickCount() + 450; if (!g_verifyAt) g_verifyAt = 1;
        return;
    }
    g_nativeOverrideCats.erase(cat);
    g_autoAppliedCats.insert(cat);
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
    const game::EquippedPeek ep = game::peek_equipped();
    int eq = ep.valid ? equipped_category_from_peek(ep) : equipped_category(s);
    if (eq < 0 || eq >= (int)g_cfg.categories.size()) eq = 0;
    const std::vector<int> cur = current_styles(s);
    const int curIdx = (eq < (int)cur.size() && cur[eq] >= 0) ? cur[eq] : 0;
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
    if (g_isSpecificEquipped) {
        if (key == as::Key::Escape) close_quick(true);
        return;
    }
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
    if (e->device == kDevice_Gamepad) g_lastInputIsGamepad = true;
    else if (e->device == kDevice_Keyboard || e->device == kDevice_Mouse) g_lastInputIsGamepad = false;

    // HUD Edit Mode: redirect navigation, target switch, scale, reset, save, cancel
    if (g_open && g_hudEditMode) {
        UiLock l;
        auto clamp_v = [](int v, int lo, int hi) { return std::max(lo, std::min(hi, v)); };
        const int moveStep = 16;
        if (e->device == kDevice_Mouse && (b->scan == 264 || b->scan == 265)) {
            const int dir = (b->scan == 264) ? 1 : -1;
            if (g_hudEditTarget == 0) g_cfg.quickWeaponScale = clamp_v(g_cfg.quickWeaponScale + dir * 10, 60, 200);
            else g_cfg.quickTextScale = clamp_v(g_cfg.quickTextScale + dir * 10, 60, 180);
            return;
        }
        if (e->device == kDevice_Keyboard) {
            if (b->scan == 1) { exit_hud_edit(false); return; } // Esc = cancel
            if (b->scan == 15) { g_hudEditTarget = 1 - g_hudEditTarget; return; } // Tab = switch target
            if (b->scan == 18 || b->scan == 28 || b->scan == 57) { exit_hud_edit(true); return; } // E / Enter / Space = save
            if (b->scan == 19) { // R = reset defaults
                g_cfg.quickTextScale = 100; g_cfg.quickWeaponScale = 100;
                g_cfg.quickWeaponOffX = 0; g_cfg.quickWeaponOffY = 0;
                g_cfg.quickListOffX = 0; g_cfg.quickListOffY = 0;
                return;
            }
            if (b->scan == 26 || b->scan == 27) { // [ / ] = scale
                const int dir = (b->scan == 27) ? 1 : -1;
                if (g_hudEditTarget == 0) g_cfg.quickWeaponScale = clamp_v(g_cfg.quickWeaponScale + dir * 10, 60, 200);
                else g_cfg.quickTextScale = clamp_v(g_cfg.quickTextScale + dir * 10, 60, 180);
                return;
            }
            if (b->scan == 17 || b->scan == 200) { // W / Up
                if (g_hudEditTarget == 0) g_cfg.quickWeaponOffY = clamp_v(g_cfg.quickWeaponOffY - moveStep, -500, 500);
                else g_cfg.quickListOffY = clamp_v(g_cfg.quickListOffY - moveStep, -500, 500);
                return;
            }
            if (b->scan == 31 || b->scan == 208) { // S / Down
                if (g_hudEditTarget == 0) g_cfg.quickWeaponOffY = clamp_v(g_cfg.quickWeaponOffY + moveStep, -500, 500);
                else g_cfg.quickListOffY = clamp_v(g_cfg.quickListOffY + moveStep, -500, 500);
                return;
            }
            if (b->scan == 30 || b->scan == 203) { // A / Left
                if (g_hudEditTarget == 0) g_cfg.quickWeaponOffX = clamp_v(g_cfg.quickWeaponOffX - moveStep, -500, 500);
                else g_cfg.quickListOffX = clamp_v(g_cfg.quickListOffX - moveStep, -500, 500);
                return;
            }
            if (b->scan == 32 || b->scan == 205) { // D / Right
                if (g_hudEditTarget == 0) g_cfg.quickWeaponOffX = clamp_v(g_cfg.quickWeaponOffX + moveStep, -500, 500);
                else g_cfg.quickListOffX = clamp_v(g_cfg.quickListOffX + moveStep, -500, 500);
                return;
            }
        } else if (e->device == kDevice_Gamepad) {
            if (b->scan & 0x2000) { exit_hud_edit(false); return; } // B = cancel
            if (b->scan & 0x8000) { g_hudEditTarget = 1 - g_hudEditTarget; return; } // Y = switch target
            if (b->scan & (0x1000 | 0x0010)) { exit_hud_edit(true); return; } // A / Start = save
            if (b->scan & 0x4000) { // X = reset
                g_cfg.quickTextScale = 100; g_cfg.quickWeaponScale = 100;
                g_cfg.quickWeaponOffX = 0; g_cfg.quickWeaponOffY = 0;
                g_cfg.quickListOffX = 0; g_cfg.quickListOffY = 0;
                return;
            }
            if (b->scan & 0x0100) { // LB = scale down
                if (g_hudEditTarget == 0) g_cfg.quickWeaponScale = clamp_v(g_cfg.quickWeaponScale - 10, 60, 200);
                else g_cfg.quickTextScale = clamp_v(g_cfg.quickTextScale - 10, 60, 180);
                return;
            }
            if (b->scan & 0x0200) { // RB = scale up
                if (g_hudEditTarget == 0) g_cfg.quickWeaponScale = clamp_v(g_cfg.quickWeaponScale + 10, 60, 200);
                else g_cfg.quickTextScale = clamp_v(g_cfg.quickTextScale + 10, 60, 180);
                return;
            }
            if (b->scan & 0x0001) {
                if (g_hudEditTarget == 0) g_cfg.quickWeaponOffY = clamp_v(g_cfg.quickWeaponOffY - moveStep, -500, 500);
                else g_cfg.quickListOffY = clamp_v(g_cfg.quickListOffY - moveStep, -500, 500);
                return;
            }
            if (b->scan & 0x0002) {
                if (g_hudEditTarget == 0) g_cfg.quickWeaponOffY = clamp_v(g_cfg.quickWeaponOffY + moveStep, -500, 500);
                else g_cfg.quickListOffY = clamp_v(g_cfg.quickListOffY + moveStep, -500, 500);
                return;
            }
            if (b->scan & 0x0004) {
                if (g_hudEditTarget == 0) g_cfg.quickWeaponOffX = clamp_v(g_cfg.quickWeaponOffX - moveStep, -500, 500);
                else g_cfg.quickListOffX = clamp_v(g_cfg.quickListOffX - moveStep, -500, 500);
                return;
            }
            if (b->scan & 0x0008) {
                if (g_hudEditTarget == 0) g_cfg.quickWeaponOffX = clamp_v(g_cfg.quickWeaponOffX + moveStep, -500, 500);
                else g_cfg.quickListOffX = clamp_v(g_cfg.quickListOffX + moveStep, -500, 500);
                return;
            }
        }
        return;
    }

    // Free input capture for Quick Key or Modifier (Keyboard / Mouse / Gamepad)
    if (g_open && (g_capturingQuickKey || g_capturingModKey)) {
        if (e->device == kDevice_Mouse && (b->scan == 264 || b->scan == 265)) return;
        UiLock l;
        if (e->device == kDevice_Keyboard && b->scan == 1) {
            if (g_capturingModKey) {
                g_cfg.quickHotkeyMod = 0;
                save_ini_setting("QuickHotkeyMod", 0);
                g_capturingModKey = false;
                set_status("Modifier cleared (single input)", ui::StatusKind::Info);
            } else {
                g_capturingQuickKey = false;
                set_status("Hotkey capture cancelled", ui::StatusKind::Info);
            }
            return;
        }
        const int code = encode_input_code(e->device, b->scan);
        if (code > 0) {
            if (g_capturingModKey) {
                g_cfg.quickHotkeyMod = code;
                save_ini_setting("QuickHotkeyMod", code);
                g_capturingModKey = false;
                set_status("Modifier input updated", ui::StatusKind::Ok);
            } else {
                g_cfg.quickHotkeyScan = code;
                save_ini_setting("QuickHotkey", code);
                g_capturingQuickKey = false;
                set_status("Quick-Switch input updated", ui::StatusKind::Ok);
            }
        }
        return;
    }

    // DirectInput Mouse Wheel (scan 264 = WheelUp, 265 = WheelDown)
    if (e->device == kDevice_Mouse) {
        if (b->scan == 264 || b->scan == 265) {
            const DWORD now = GetTickCount();
            if (now - g_lastWheelTick >= 30) {
                g_lastWheelTick = now;
                const int step = (b->scan == 264) ? -1 : 1;
                UiLock l;
                if (g_open && g_activeTab == 0) scroll_main_by(step);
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
    if (g_quickOpen && g_cfg.quickHotkeyScan && matches_input_code(g_cfg.quickHotkeyScan, e->device, b->scan)) {
        close_quick(true);
        return;
    }
    if (g_quickOpen && !g_isSpecificEquipped && ((e->device == kDevice_Keyboard && b->scan == 19) ||
                        (e->device == kDevice_Gamepad && (b->scan & 0x4000)))) {
        UiLock l;
        choose(g_quickCat, -1);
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

void tick_equipped_stance(const game::EquippedPeek& ep, const game::Snapshot& snap) {
    if (!g_cfgOk || !snap.nativesOk || !snap.pluginLoaded) return;
    UiLock l;
    const int liveEq = ep.valid ? equipped_category_from_peek(ep) : equipped_category(snap);
    const uint32_t curFormId = ep.valid ? ep.weaponFormId : snap.weaponFormId;
    const std::string curWpnName = (snap.weaponFormId == curFormId) ? snap.weaponName : std::string();
    if (liveEq < 0 || liveEq >= (int)g_cfg.categories.size()) return;

    const bool isSpec = is_specific_weapon(curFormId, curWpnName);
    const std::vector<int> curSt = current_styles(snap);
    const int activeIdx = (liveEq < (int)curSt.size()) ? curSt[liveEq] : -1;

    if (isSpec) {
        if (!g_isSpecificEquipped || g_lastSpecificForm != curFormId) {
            if (activeIdx >= 0) {
                g_suspendedStyles[liveEq] = activeIdx;
                game::request_switch(liveEq, -1);
                aslog("specific weapon '%s' (%08X) detected: yielding %s stance", curWpnName.c_str(), curFormId, g_cfg.categories[liveEq].id.c_str());
            }
            g_isSpecificEquipped = true;
            g_lastSpecificForm = curFormId;
            g_lastSpecificCat = liveEq;
        }
        return;
    }

    if (g_isSpecificEquipped) {
        g_isSpecificEquipped = false;
        g_lastSpecificForm = 0;
        if (g_lastSpecificCat >= 0) {
            auto it = g_suspendedStyles.find(g_lastSpecificCat);
            if (it != g_suspendedStyles.end() && it->second >= 0) {
                game::request_switch(g_lastSpecificCat, it->second);
                aslog("standard weapon equipped: restoring %s style %d", g_cfg.categories[g_lastSpecificCat].id.c_str(), it->second);
            }
            g_suspendedStyles.erase(g_lastSpecificCat);
            g_lastSpecificCat = -1;
        }
        return;
    }

    // Prevent T-pose on first equip of a weapon class: if no selector spell is active (detected -1)
    // and the user hasn't explicitly selected Default/Native, automatically apply style 0 once.
    if (activeIdx == -1 &&
        !g_cfg.categories[liveEq].styles.empty() &&
        g_nativeOverrideCats.find(liveEq) == g_nativeOverrideCats.end() &&
        g_autoAppliedCats.find(liveEq) == g_autoAppliedCats.end()) {
        g_autoAppliedCats.insert(liveEq);
        game::request_switch(liveEq, 0);
        aslog("auto-init %s -> '%s' (avoiding T-pose on first equip)",
              g_cfg.categories[liveEq].id.c_str(), g_cfg.categories[liveEq].styles[0].name.c_str());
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
        const DWORD now = GetTickCount();
        const bool sameMainKey = (g_cfg.hotkeyScan > 0 && g_cfg.quickHotkeyScan == g_cfg.hotkeyScan);
        for (const InputEvent* e = *head; e && game::readable(e, sizeof(ButtonEvent)) && guard < 64; e = e->next, ++guard) {
            if (e->type != kEvent_Button) continue;
            const ButtonEvent* b = (const ButtonEvent*)e;
            if (b->value != 0.f) {
                if (e->device == kDevice_Gamepad) g_lastInputIsGamepad = true;
                else if (e->device == kDevice_Keyboard || e->device == kDevice_Mouse) g_lastInputIsGamepad = false;
            }
            const bool down = (b->value != 0.f);
            const bool fresh = (b->duration == 0.f);

            // Track modifiers first so combo precedence is accurate on the same frame
            const bool isQuickMod = g_cfg.quickHotkeyMod > 0 && matches_input_code(g_cfg.quickHotkeyMod, e->device, b->scan);
            if (isQuickMod) {
                g_modHeld = down;
                if (!g_modHeld) { g_holdStartTick = 0; g_holdTriggered = false; }
            }
            const bool isMenuMod = g_cfg.hotkeyMod > 0 && matches_input_code(g_cfg.hotkeyMod, e->device, b->scan);
            if (isMenuMod) {
                g_menuModHeld = down;
                if (!g_menuModHeld) { g_menuHoldStartTick = 0; g_menuHoldTriggered = false; }
            }

            const bool isQuickMain = g_cfg.quickHotkeyScan > 0 && matches_input_code(g_cfg.quickHotkeyScan, e->device, b->scan);
            const bool isMenuMain = g_cfg.hotkeyScan > 0 && matches_input_code(g_cfg.hotkeyScan, e->device, b->scan);
            const bool qComboOk = (g_cfg.quickHotkeyMod <= 0) || g_modHeld;
            const bool mComboOk = (g_cfg.hotkeyMod <= 0) || g_menuModHeld;
            const bool qModTakesPriority = isQuickMain && g_cfg.quickHotkeyMod > 0 && g_modHeld;

            if (isQuickMain) {
                if (!down) {
                    const bool fireTapOnRelease = g_mainHeld && g_cfg.quickHotkeyHold == 0 && sameMainKey &&
                                                  g_cfg.hotkeyHold != 0 && !g_menuHoldTriggered && qComboOk;
                    g_mainHeld = false; g_holdStartTick = 0; g_holdTriggered = false;
                    if (fireTapOnRelease) trigger_quick();
                } else {
                    g_mainHeld = true;
                    if (qComboOk) {
                        if (g_cfg.quickHotkeyHold == 0) {
                            // If sharing a key with a Hold Menu Hotkey (and no quick modifier is pressed), defer Tap to release
                            if (!(sameMainKey && g_cfg.hotkeyHold != 0 && !qModTakesPriority)) {
                                if (fresh) trigger_quick();
                            }
                        } else if (g_holdStartTick == 0) {
                            g_holdStartTick = now; g_holdTriggered = false;
                        }
                    }
                }
            }

            if (isMenuMain && !qModTakesPriority) {
                if (!down) {
                    g_menuMainHeld = false; g_menuHoldStartTick = 0; g_menuHoldTriggered = false;
                } else {
                    g_menuMainHeld = true;
                    if (mComboOk) {
                        if (g_cfg.hotkeyHold == 0) {
                            if (fresh) toggle_menu();
                        } else if (g_menuHoldStartTick == 0) {
                            g_menuHoldStartTick = now; g_menuHoldTriggered = false;
                        }
                    }
                }
            }
        }
        if (g_cfg.quickHotkeyHold != 0 && g_mainHeld && ((g_cfg.quickHotkeyMod <= 0) || g_modHeld) &&
            g_holdStartTick != 0 && !g_holdTriggered && (now - g_holdStartTick) >= 2000) {
            g_holdTriggered = true;
            trigger_quick();
        }
        if (g_cfg.hotkeyHold != 0 && g_menuMainHeld && ((g_cfg.hotkeyMod <= 0) || g_menuModHeld) &&
            g_menuHoldStartTick != 0 && !g_menuHoldTriggered && (now - g_menuHoldStartTick) >= 2000) {
            g_menuHoldTriggered = true;
            toggle_menu();
        }
    }
    if (g_cfgOk) {
        const DWORD nowTick = GetTickCount();
        if (nowTick - g_lastEquipCheckTick >= 350) {
            g_lastEquipCheckTick = nowTick;
            const game::EquippedPeek ep = game::peek_equipped();
            if (ep.valid) {
                const int liveEq = equipped_category_from_peek(ep);
                if (ep.weaponFormId != g_lastSeenFormId || liveEq != g_lastSeenCat) {
                    g_lastSeenFormId = ep.weaponFormId;
                    g_lastSeenCat = liveEq;
                    game::request_refresh();
                } else {
                    const game::Snapshot snap = game::snapshot();
                    if (snap.seq != 0 && snap.weaponFormId == ep.weaponFormId) {
                        tick_equipped_stance(ep, snap);
                    }
                }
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


// ---- RunicWheel 3D preview consumer (no InventoryMenu hook; depends on RunicWheel) ----------------------
constexpr unsigned kPreviewCacheSize = 64;
struct PreviewSlot { uint32_t formId = 0; IDirect3DTexture9* tex = nullptr; };
PreviewSlot        g_previews[kPreviewCacheSize];
unsigned           g_previewNext = 0;
IDirect3DDevice9*  g_previewDev = nullptr;

typedef bool (__cdecl *RWGetPreviewPixelsFn)(uint32_t formId, uint8_t* outPixels, uint32_t maxBytes, uint32_t* outSide);
RWGetPreviewPixelsFn g_rwGetPreview = nullptr;
bool                 g_rwLookupDone = false;

void clear_preview_cache(IDirect3DDevice9* newDev) {
    for (unsigned i = 0; i < kPreviewCacheSize; ++i) {
        if (g_previews[i].tex) { g_previews[i].tex->Release(); g_previews[i].tex = nullptr; }
        g_previews[i].formId = 0;
    }
    g_previewDev = newDev;
}

IDirect3DTexture9* find_preview_texture(uint32_t formId) {
    if (!formId) return nullptr;
    for (unsigned i = 0; i < kPreviewCacheSize; ++i)
        if (g_previews[i].formId == formId && g_previews[i].tex) return g_previews[i].tex;
    return nullptr;
}

RWGetPreviewPixelsFn resolve_runicwheel_abi() {
    if (g_rwGetPreview) return g_rwGetPreview;
    if (g_rwLookupDone) return nullptr;
    g_rwLookupDone = true;
    const char* candidates[] = { "RunicWheelLE.dll", "RunicWheel.dll", "RunicWheelLE_011.dll", "RunicWheel_011.dll" };
    for (const char* dll : candidates) {
        HMODULE h = GetModuleHandleA(dll);
        if (!h) continue;
        FARPROC p = GetProcAddress(h, "RW_GetFormPreviewPixels");
        if (p) {
            g_rwGetPreview = reinterpret_cast<RWGetPreviewPixelsFn>(reinterpret_cast<void*>(p));
            aslog("preview: bound RunicWheel ABI from %s", dll);
            return g_rwGetPreview;
        }
    }
    aslog("preview: RunicWheel RW_GetFormPreviewPixels not found; using vector fallback");
    return nullptr;
}

IDirect3DTexture9* fetch_runicwheel_preview(IDirect3DDevice9* dev, uint32_t formId) {
    if (!dev || !formId) return nullptr;
    if (IDirect3DTexture9* cached = find_preview_texture(formId)) return cached;
    RWGetPreviewPixelsFn fn = resolve_runicwheel_abi();
    if (!fn) return nullptr;
    static std::vector<uint8_t> buf(256u * 256u * 4u);
    uint32_t side = 0;
    if (!fn(formId, buf.data(), (uint32_t)buf.size(), &side) || side == 0 || side > 256) return nullptr;

    IDirect3DTexture9* tex = nullptr;
    if (FAILED(dev->CreateTexture(side, side, 1, 0, D3DFMT_A8R8G8B8, D3DPOOL_MANAGED, &tex, nullptr)) || !tex)
        return nullptr;
    D3DLOCKED_RECT lr{};
    if (FAILED(tex->LockRect(0, &lr, nullptr, 0)) || !lr.pBits || lr.Pitch < (INT)(side * 4)) {
        if (lr.pBits) tex->UnlockRect(0);
        tex->Release();
        return nullptr;
    }
    for (uint32_t y = 0; y < side; ++y)
        std::memcpy((uint8_t*)lr.pBits + y * (size_t)lr.Pitch, buf.data() + y * (size_t)side * 4u, side * 4u);
    tex->UnlockRect(0);

    int slot = -1;
    for (unsigned i = 0; i < kPreviewCacheSize; ++i)
        if (!g_previews[i].formId) { slot = (int)i; break; }
    if (slot < 0) slot = (int)(g_previewNext++ % kPreviewCacheSize);
    if (g_previews[slot].tex) g_previews[slot].tex->Release();
    g_previews[slot].formId = formId;
    g_previews[slot].tex = tex;
    aslog("preview: loaded 3D weapon texture from RunicWheel for FormID %08X (%ux%u)", formId, side, side);
    return tex;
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
            close_quick(false);
            g_autoAppliedCats.clear();
            g_nativeOverrideCats.clear();
            g_suspendedStyles.clear();
            g_isSpecificEquipped = false;
            g_lastSpecificForm = 0;
            g_lastSpecificCat = -1;
            g_lastSeenFormId = 0;
            g_lastSeenCat = -1;
            if (m->data) game::request_refresh();
            break;
        case kMsg_NewGame:
            close_quick(false);
            g_autoAppliedCats.clear();
            g_nativeOverrideCats.clear();
            g_suspendedStyles.clear();
            g_isSpecificEquipped = false;
            g_lastSpecificForm = 0;
            g_lastSpecificCat = -1;
            g_lastSeenFormId = 0;
            g_lastSeenCat = -1;
            game::request_refresh();
            break;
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
    const game::EquippedPeek ep = game::peek_equipped();
    const int liveEq = ep.valid ? equipped_category_from_peek(ep) : equipped_category(snap);
    tick_equipped_stance(ep, snap);
    ui::Model m;
    m.cfg = &g_cfg; m.nav = g_nav; m.hover = g_hover;
    m.equippedCat = liveEq;
    m.current = current_styles(snap);
    m.pluginLoaded = snap.pluginLoaded; m.nativesOk = snap.nativesOk;
    m.activeTab = g_activeTab;
    m.capturingQuickKey = g_capturingQuickKey;
    m.capturingModKey = g_capturingModKey;
    m.status = g_status; m.statusKind = g_statusKind;
    const as::Layout layout = current_layout();
    CURSORINFO ci; ci.cbSize = sizeof ci;
    m.drawPointer = GetCursorInfo(&ci) && !(ci.flags & CURSOR_SHOWING);
    m.pointerX = g_px >= 0 ? g_px : layout.panel.x + layout.panel.w * .5f;
    m.pointerY = g_py >= 0 ? g_py : layout.panel.y + layout.panel.h * .5f;
    static bool loggedFirst = false;
    if (!loggedFirst) { loggedFirst = true; aslog("first RenderFrame: %dx%d device=%p hwnd=%p", width, height, device, hwnd); }
    bool drawOk = true;
    if (g_open && g_hudEditMode) {
        const int editCat = (g_quickCat >= 0 && g_quickCat < (int)g_cfg.categories.size()) ? g_quickCat : 0;
        if (editCat < (int)g_cfg.categories.size()) {
            const uint32_t liveForm = ep.valid ? ep.weaponFormId : snap.weaponFormId;
            ui::QuickModel qm;
            qm.kind = (g_cfg.quickMode == as::QuickSwitchMode::QuickWheel) ? ui::QuickOverlayKind::QuickWheel
                    : ((g_cfg.quickMode == as::QuickSwitchMode::QuickBar) ? ui::QuickOverlayKind::QuickBar : ui::QuickOverlayKind::Showcase);
            qm.catId = g_cfg.categories[editCat].id;
            qm.catLabel = g_cfg.categories[editCat].label;
            qm.weaponName = snap.weaponName;
            qm.previewTex = fetch_runicwheel_preview((IDirect3DDevice9*)device, liveForm);
            qm.styles = g_cfg.categories[editCat].styles;
            qm.activeStyle = (editCat < (int)m.current.size()) ? m.current[editCat] : 0;
            qm.selectedIndex = g_quickSel;
            qm.scroll = g_quickScroll;
            qm.textScale = g_cfg.quickTextScale;
            qm.weaponScale = g_cfg.quickWeaponScale;
            qm.weaponOffX = g_cfg.quickWeaponOffX;
            qm.weaponOffY = g_cfg.quickWeaponOffY;
            qm.listOffX = g_cfg.quickListOffX;
            qm.listOffY = g_cfg.quickListOffY;
            qm.usingGamepad = g_lastInputIsGamepad;
            qm.editing = true;
            qm.editTarget = g_hudEditTarget;
            drawOk = ui::draw_quick((IDirect3DDevice9*)device, width, height, qm);
        }
    } else if (g_open) {
        drawOk = ui::draw((IDirect3DDevice9*)device, width, height, m, layout);
    } else if (g_quickOpen) {
        if (ep.valid && liveEq >= 0 && liveEq < (int)g_cfg.categories.size() && liveEq != g_quickCat) {
            g_quickCat = liveEq;
            const int sc = (int)g_cfg.categories[g_quickCat].styles.size();
            g_quickSel = (g_quickCat < (int)m.current.size() && m.current[g_quickCat] >= 0) ? m.current[g_quickCat] : 0;
            const int vis = ui::quick_bar_visible_rows(sc);
            g_quickScroll = std::max(0, std::min(g_quickSel - vis + 1, std::max(0, sc - vis)));
            if (g_quickSel < g_quickScroll) g_quickScroll = g_quickSel;
        }
        if (g_quickCat >= 0 && g_quickCat < (int)g_cfg.categories.size()) {
            const uint32_t liveForm = ep.valid ? ep.weaponFormId : snap.weaponFormId;
            ui::QuickModel qm;
            qm.kind = (g_cfg.quickMode == as::QuickSwitchMode::QuickWheel) ? ui::QuickOverlayKind::QuickWheel
                    : ((g_cfg.quickMode == as::QuickSwitchMode::QuickBar) ? ui::QuickOverlayKind::QuickBar : ui::QuickOverlayKind::Showcase);
            qm.catId = g_cfg.categories[g_quickCat].id;
            qm.catLabel = g_cfg.categories[g_quickCat].label;
            qm.weaponName = snap.weaponName;
            qm.previewTex = fetch_runicwheel_preview((IDirect3DDevice9*)device, liveForm);
            qm.styles = g_cfg.categories[g_quickCat].styles;
            qm.activeStyle = (g_quickCat < (int)m.current.size()) ? m.current[g_quickCat] : 0;
            qm.selectedIndex = g_quickSel;
            qm.scroll = g_quickScroll;
            qm.textScale = g_cfg.quickTextScale;
            qm.weaponScale = g_cfg.quickWeaponScale;
            qm.weaponOffX = g_cfg.quickWeaponOffX;
            qm.weaponOffY = g_cfg.quickWeaponOffY;
            qm.listOffX = g_cfg.quickListOffX;
            qm.listOffY = g_cfg.quickListOffY;
            qm.usingGamepad = g_lastInputIsGamepad;
            const std::string liveName = (snap.weaponFormId == liveForm) ? snap.weaponName : std::string();
            qm.specificWeaponLocked = g_isSpecificEquipped || is_specific_weapon(liveForm, liveName);
            qm.drawPointer = m.drawPointer;
            qm.pointerX = g_px >= 0 ? g_px : width * 0.5f;
            qm.pointerY = g_py >= 0 ? g_py : height * 0.5f;
            drawOk = ui::draw_quick((IDirect3DDevice9*)device, width, height, qm);
        }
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
    g_lastInputIsGamepad = false;
    if (msg == 0x020A /*WM_MOUSEWHEEL*/ && g_w > 0) {
        const DWORD now = GetTickCount();
        if (now - g_lastWheelTick >= 30) {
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
                        g_quickSel = (g_quickSel + step + n) % n;
                        if (g_quickSel < g_quickScroll) g_quickScroll = g_quickSel;
                        if (g_quickSel >= g_quickScroll + vis) g_quickScroll = g_quickSel - vis + 1;
                        g_quickScroll = std::max(0, std::min(std::max(0, n - vis), g_quickScroll));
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
                if (g_isSpecificEquipped) {
                    if (msg == 0x0201) close_quick(false);
                    return true;
                }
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
                        ? ui::showcase_hit_test(g_w, g_h, n, g_quickScroll, g_px, g_py, g_cfg.quickTextScale, g_cfg.quickListOffX, g_cfg.quickListOffY)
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
            g_hover = as::hit_test(layout, g_px, g_py, g_activeTab);
            if (msg == 0x0201) {
                if (g_hover.kind == as::HitKind::Close) {
                    close_menu();
                } else if (g_hover.kind == as::HitKind::TabBtn) {
                    g_activeTab = (g_hover.index == 1) ? 1 : 0;
                    g_capturingQuickKey = false;
                    g_capturingModKey = false;
                } else if (g_hover.kind == as::HitKind::QuickModeBtn) {
                    g_cfg.quickMode = (as::QuickSwitchMode)g_hover.index;
                    save_ini_setting("QuickMode", (int)g_cfg.quickMode);
                    set_status(std::string("HUD Style: ") + (g_hover.index == 0 ? "Showcase (Slow-Mo)" : (g_hover.index == 1 ? "Quick Bar" : "Quick Wheel")), ui::StatusKind::Info);
                } else if (g_hover.kind == as::HitKind::QuickKeyBtn) {
                    g_capturingModKey = false;
                    g_capturingQuickKey = !g_capturingQuickKey;
                    set_status(g_capturingQuickKey ? "Press any Keyboard/Mouse/Gamepad input (Esc cancel)..." : "", ui::StatusKind::Info);
                } else if (g_hover.kind == as::HitKind::SettingsModBtn) {
                    g_capturingQuickKey = false;
                    g_capturingModKey = !g_capturingModKey;
                    set_status(g_capturingModKey ? "Press Modifier input (Esc to clear/single input)..." : "", ui::StatusKind::Info);
                } else if (g_hover.kind == as::HitKind::SettingsHoldBtn) {
                    g_cfg.quickHotkeyHold = g_cfg.quickHotkeyHold ? 0 : 1;
                    save_ini_setting("QuickHotkeyHold", g_cfg.quickHotkeyHold);
                    set_status(g_cfg.quickHotkeyHold ? "Trigger mode: Hold 2s" : "Trigger mode: Tap / Click", ui::StatusKind::Ok);
                } else if (g_hover.kind == as::HitKind::SettingsEditHudBtn) {
                    enter_hud_edit();
                } else if (g_hover.kind == as::HitKind::AdjustBtn) {
                    const int seg = g_hover.index / 2;
                    const int dir = (g_hover.index % 2 == 0) ? -1 : 1;
                    auto clamp_v = [](int v, int lo, int hi) { return std::max(lo, std::min(hi, v)); };
                    if (seg == 0) { g_cfg.quickTextScale = clamp_v(g_cfg.quickTextScale + dir * 10, 60, 180); save_ini_setting("QuickTextScale", g_cfg.quickTextScale); }
                    else if (seg == 1) { g_cfg.quickWeaponScale = clamp_v(g_cfg.quickWeaponScale + dir * 10, 60, 200); save_ini_setting("QuickWeaponScale", g_cfg.quickWeaponScale); }
                    else if (seg == 2) { g_cfg.quickWeaponOffX = clamp_v(g_cfg.quickWeaponOffX + dir * 20, -500, 500); save_ini_setting("QuickWeaponOffX", g_cfg.quickWeaponOffX); }
                    else if (seg == 3) { g_cfg.quickWeaponOffY = clamp_v(g_cfg.quickWeaponOffY + dir * 20, -500, 500); save_ini_setting("QuickWeaponOffY", g_cfg.quickWeaponOffY); }
                    else if (seg == 4) { g_cfg.quickListOffX = clamp_v(g_cfg.quickListOffX + dir * 20, -500, 500); save_ini_setting("QuickListOffX", g_cfg.quickListOffX); }
                    else if (seg == 5) { g_cfg.quickListOffY = clamp_v(g_cfg.quickListOffY + dir * 20, -500, 500); save_ini_setting("QuickListOffY", g_cfg.quickListOffY); }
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
                } else if (g_activeTab == 0 && !g_hudEditMode && g_hover.kind == as::HitKind::Category) {
                    g_nav.cat = g_hover.index; g_nav.style = 0; g_nav.styleScroll = 0; g_nav.focusCol = 0;
                } else if (g_activeTab == 0 && !g_hudEditMode && g_hover.kind == as::HitKind::Style) {
                    g_nav.style = g_hover.index; g_nav.focusCol = 1; choose(g_nav.cat, g_nav.style);
                }
            }
        }
    }
    return true;                                                              // the panel owns the mouse while open
}
