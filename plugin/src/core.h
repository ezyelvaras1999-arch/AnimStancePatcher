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
struct Config {
    std::string           plugin = "AnimStanceLE.esp";
    int                   hotkeyScan = 0;      // DirectInput scan code that toggles the menu, 0 = none (KHA-OS opens it)
    std::vector<Category> categories;
};

// INI text -> Config. Returns false on a hard error (err filled). Soft problems are appended to warnings.
bool parse_config(const std::string& text, Config& out, std::string& err, std::vector<std::string>* warnings = nullptr);
// The main INI plus any number of fragments (Data/SKSE/Plugins/AnimStance.d/*.ini, in file-name order). A fragment may add
// styles to an existing category or define a new one; [General] in a fragment is ignored. A selector can be used only once.
bool load_config(const std::string& baseText, const std::vector<std::string>& fragments, Config& out, std::string& err,
                 std::vector<std::string>* warnings = nullptr);
int  find_category(const Config& c, const std::string& id);   // -1 if absent
// The INI the plugin and the patcher fall back to when none is found (same text for both, so they never disagree).
const char* default_ini_text();
// Friendly name of a category id ("OneHandSword" -> "One-handed sword"); the id itself if unknown.
std::string category_label(const std::string& id);
// All category ids, in menu order.
const std::vector<std::string>& known_category_ids();

// Game weapon type (TESObjectWEAP::GameData::type) -> category id. -1/0 = nothing in hand = "Unarmed".
// Returns "" when the right hand holds something that is not a weapon (spell, torch, shield...).
const char* category_for_weapon_type(int weaponType);
constexpr int kHandHoldsOther = -2;
// The numbers inside an OAR config.json (IsEquippedType "Type") are NOT the game's weapon type: OAR splits the two-handed axe
// (6, battleaxe) from the warhammer (10) and numbers shield/spells/torch above them. This maps them to an AnimStance category;
// "" means the value is not a right-hand weapon (shield 11, spells 12-16, torch 18...).
const char* category_for_oar_type(int oarType);
// DAR's IsEquippedRightType(N): 0-8 are the vanilla item types (same as the game's weapon type); anything else is "" until verified.
const char* category_for_dar_type(int darType);

// ---- switching -------------------------------------------------------------------------------------
enum class OpKind { Remove, Add };
struct Op { OpKind kind; uint32_t selectorLocal; };
// present[i] = the selector of style i is currently on the player.
// Removes every other selector first, then adds the target's (nothing to add for the default style).
std::vector<Op> plan_switch(const Category& cat, int target, const std::vector<bool>& present);
// Index of the active style: the first one whose selector is present, else the default (selector 0).
int detect_current(const Category& cat, const std::vector<bool>& present);

// ---- layout (design units are 1080p; everything scales with the screen height) ---------------------
struct Rect {
    float x = 0, y = 0, w = 0, h = 0;
    bool contains(float px, float py) const { return px >= x && px < x + w && py >= y && py < y + h; }
};
struct Layout {
    float scale = 1.f;
    Rect panel, header, catList, styleList, footer, closeBtn;
    std::vector<Rect> catRows, styleRows;
};
constexpr int kMaxRows = 8;
// sizeRows: rows the panel height is sized for (use the largest category so it does not jump when switching); 0 = derive.
Layout make_layout(float screenW, float screenH, int catCount, int styleCount, int sizeRows = 0);

enum class HitKind { None, Category, Style, Close };
struct Hit { HitKind kind = HitKind::None; int index = -1; };
Hit hit_test(const Layout& l, float x, float y);

// ---- navigation ------------------------------------------------------------------------------------
enum class Key { Up, Down, Left, Right, Enter, Escape };
enum class ActionKind { None, Apply, Close };
struct Nav { int cat = 0; int style = 0; };
struct Action { ActionKind kind = ActionKind::None; int cat = 0; int style = 0; };
// Keeps cursor inside the table. styleCounts[c] = number of styles of category c.
Action apply_key(Nav& nav, Key key, const std::vector<int>& styleCounts);

// Pad / keyboard codes -> Key. Returns false if the code is not mapped.
bool key_from_dik(uint32_t scan, Key& out);        // DirectInput scan codes (keyboard)
bool key_from_pad(uint32_t mask, Key& out);        // game gamepad masks (XInput bits)

// ---- text ------------------------------------------------------------------------------------------
// Decodes UTF-8; code points above 255 become '?'. Invalid bytes become '?'.
std::vector<uint32_t> utf8_to_latin1(const std::string& s);
std::string trim(const std::string& s);

} // namespace as
