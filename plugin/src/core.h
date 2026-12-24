// AnimStance - portable core (no Windows headers): style table, switch planning, layout, navigation.
#pragma once
#include <cstdint>
#include <string>
#include <vector>

namespace as {

// ---- style table ---------------------------------------------------------------------------------
struct Style {
    std::string name;
    uint32_t    selectorLocal = 0;   // local FormID of the selector ability in the plugin; 0 = default (no selector)
};
struct Category {
    std::string        id;           // "Unarmed", "OneHandSword", ...
    std::string        label;
    std::vector<Style> styles;
};
enum class QuickSwitchMode { Showcase = 0, QuickBar = 1, QuickWheel = 2 };

struct Config {
    std::string           plugin = "AnimStanceLE.esp";
    int                   hotkeyScan = 0;      // encoded input: 1..255=DIK, 256+=Mouse, 0x1000+=Gamepad, 0=none (KHA-OS)
    int                   hotkeyMod  = 0;      // optional modifier input for menu hotkey (0 = single input)
    int                   hotkeyHold = 0;      // 0 = tap/click, 1 = hold 2 seconds
    int                   quickHotkeyScan = 62; // encoded input: 1..255=DIK, 256+=Mouse, 0x1000+=Gamepad, 0=disabled
    int                   quickHotkeyMod  = 0;  // optional modifier input (0 = single input)
    int                   quickHotkeyHold = 0;  // 0 = click/tap, 1 = hold 2 seconds
    QuickSwitchMode       quickMode = QuickSwitchMode::Showcase;
    int                   slowTimePercent = 20; // 1..100; slow-mo speed while quick menu is open
    int                   quickTextScale = 100;   // 60..180 (%)
    int                   quickWeaponScale = 100; // 60..200 (%)
    int                   quickWeaponOffX = 0;    // -500..500 (design px)
    int                   quickWeaponOffY = 0;    // -500..500 (design px)
    int                   quickListOffX = 0;      // -500..500 (design px)
    int                   quickListOffY = 0;      // -500..500 (design px)
    struct SpecificWeaponRef { std::string plugin; uint32_t localFormId = 0; };
    std::vector<std::string>       specificWeaponPlugins; // zero-slot whole ESP (Plugin=Mod.esp)
    std::vector<SpecificWeaponRef> specificWeaponRefs;    // zero-slot Plugin|0xLocalFormID
    std::vector<std::string>       specificWeaponNames; // zero-slot native weapon names
    std::vector<uint32_t>          specificWeaponForms; // optional local/full FormIDs
    std::vector<Category> categories;
};

// INI text -> Config. Returns false on a hard error (err filled). Soft problems are appended to warnings.
bool parse_config(const std::string& text, Config& out, std::string& err, std::vector<std::string>* warnings = nullptr);
// The main INI plus any number of fragments (Data/SKSE/Plugins/AnimStance.d/*.ini, in file-name order).
bool load_config(const std::string& baseText, const std::vector<std::string>& fragments, Config& out, std::string& err,
                 std::vector<std::string>* warnings = nullptr);
int  find_category(const Config& c, const std::string& id);   // -1 if absent
const char* default_ini_text();
std::string category_label(const std::string& id);
const std::vector<std::string>& known_category_ids();

// ---- weapon & hand classification ------------------------------------------------------------------
enum class LeftHandKind { Empty, Weapon, Shield, Magic, Other };
enum class WeaponKeywordKind { None, Warhammer, Battleaxe, Rapier, Pike, Spear, Halberd, QtrStaff, Claw };

const char* category_for_weapon_type(int weaponType);
constexpr int kHandHoldsOther = -2;
const char* category_for_oar_type(int oarType);
const char* category_for_dar_type(int darType);
const char* category_for_equipped(int rightWeaponType, LeftHandKind leftKind, WeaponKeywordKind rightKw, WeaponKeywordKind leftKw);
WeaponKeywordKind keyword_from_name(const char* name);

// ---- switching -------------------------------------------------------------------------------------
enum class OpKind { Remove, Add };
struct Op { OpKind kind; uint32_t selectorLocal; };
std::vector<Op> plan_switch(const Category& cat, int target, const std::vector<bool>& present);
int detect_current(const Category& cat, const std::vector<bool>& present);
// Returns mutually exclusive sibling category IDs in the same 1H weapon family (e.g. OneHandSword, DualSword, SwordShield, SwordMagic).
std::vector<const char*> family_siblings(const std::string& catId);

// ---- layout (design units are 1080p; everything scales with the screen height) ---------------------
struct Rect {
    float x = 0, y = 0, w = 0, h = 0;
    bool contains(float px, float py) const { return px >= x && px < x + w && py >= y && py < y + h; }
};
struct Layout {
    float scale = 1.f;
    Rect panel, header, catList, styleList, footer, closeBtn, resizeGrip, catScrollBar, styleScrollBar, tabBtns[2], quickModeBtns[3], settingsKeyBtn, settingsModBtn, settingsHoldBtn, settingsEditHudBtn, quickSettingsBar, quickKeyBtn, adjustBtns[12];
    std::vector<Rect> catRows, styleRows;
    int catVisible = 0, styleVisible = 0, catScroll = 0, styleScroll = 0, catTotal = 0, styleTotal = 0;
};
constexpr int kMaxRows = 8;

Layout make_layout(float screenW, float screenH, int catCount, int styleCount, int sizeRows = 0,
                   int catScroll = 0, int styleScroll = 0,
                   float customX = -1.f, float customY = -1.f, float customW = -1.f, float customH = -1.f);

enum class HitKind { None, Category, Style, Close, HeaderDrag, ResizeGrip, TabBtn, QuickModeBtn, QuickKeyBtn, SettingsModBtn, SettingsHoldBtn, SettingsEditHudBtn, AdjustBtn };
struct Hit { HitKind kind = HitKind::None; int index = -1; };
Hit hit_test(const Layout& l, float x, float y, int activeTab = 0);

// ---- navigation ------------------------------------------------------------------------------------
enum class Key { Up, Down, Left, Right, Enter, Escape };
enum class ActionKind { None, Apply, Close };
struct Nav { int cat = 0; int style = 0; int catScroll = 0; int styleScroll = 0; int focusCol = 1; };
struct Action { ActionKind kind = ActionKind::None; int cat = 0; int style = 0; };
Action apply_key(Nav& nav, Key key, const std::vector<int>& styleCounts, int visibleRows = kMaxRows);

bool key_from_dik(uint32_t scan, Key& out);
bool key_from_pad(uint32_t mask, Key& out);
bool quick_key_from_dik(uint32_t scan, Key& out);
bool quick_key_from_pad(uint32_t mask, Key& out);

// ---- text ------------------------------------------------------------------------------------------
std::vector<uint32_t> utf8_to_latin1(const std::string& s);
std::string trim(const std::string& s);

} // namespace as
