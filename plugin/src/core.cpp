#include "core.h"
#include <algorithm>
#include <cctype>
#include <cstdlib>
#include <cstring>
#include <cmath>
#include <map>

namespace as {

std::string trim(const std::string& s) {
    size_t a = 0, b = s.size();
    while (a < b && (s[a] == ' ' || s[a] == '\t' || s[a] == '\r' || s[a] == '\n')) ++a;
    while (b > a && (s[b - 1] == ' ' || s[b - 1] == '\t' || s[b - 1] == '\r' || s[b - 1] == '\n')) --b;
    return s.substr(a, b - a);
}

static bool iequals(const std::string& a, const char* b) {
    size_t n = std::strlen(b);
    if (a.size() != n) return false;
    for (size_t i = 0; i < n; ++i) if (std::tolower((unsigned char)a[i]) != std::tolower((unsigned char)b[i])) return false;
    return true;
}
static bool starts_with_i(const std::string& a, const char* b) {
    size_t n = std::strlen(b);
    if (a.size() < n) return false;
    for (size_t i = 0; i < n; ++i) if (std::tolower((unsigned char)a[i]) != std::tolower((unsigned char)b[i])) return false;
    return true;
}
static bool parse_uint(const std::string& s, uint32_t& v) {
    std::string t = trim(s);
    if (t.empty()) return false;
    char* end = nullptr;
    unsigned long r = std::strtoul(t.c_str(), &end, 0);   // 0x.. or decimal
    if (end == t.c_str() || *end != 0) return false;
    v = (uint32_t)r;
    return true;
}

namespace {

struct RawStyle { int order; Style st; };
struct RawCat { std::string id; std::string label; std::vector<RawStyle> styles; };

// Reads [General] into 'general' (when non-null) and every [Category.*] block into 'cats' (no validation).
void parse_raw(const std::string& text, Config* general, Config* specTarget, std::vector<RawCat>& cats, std::vector<std::string>* warnings, const std::string& origin) {
    auto warn = [&](int line, const std::string& m) { if (warnings) warnings->push_back(origin + "line " + std::to_string(line) + ": " + m); };
    std::string section;
    RawCat* cur = nullptr;
    size_t pos = 0; int lineNo = 0;
    while (pos <= text.size()) {
        size_t nl = text.find('\n', pos);
        std::string line = trim(text.substr(pos, nl == std::string::npos ? std::string::npos : nl - pos));
        pos = (nl == std::string::npos) ? text.size() + 1 : nl + 1;
        ++lineNo;
        if (line.empty() || line[0] == ';' || line[0] == '#') continue;
        if (line[0] == '[') {
            size_t e = line.find(']');
            if (e == std::string::npos) { warn(lineNo, "unterminated section header"); continue; }
            section = trim(line.substr(1, e - 1));
            cur = nullptr;
            if (starts_with_i(section, "Category.")) {
                std::string id = trim(section.substr(9));
                if (id.empty()) { warn(lineNo, "category without a name"); continue; }
                cats.push_back(RawCat{ id, id, {} });
                cur = &cats.back();
            }
            continue;
        }
        size_t eq = line.find('=');
        auto add_spec_value = [&](const std::string& s) {
            if (!specTarget || s.empty()) return;
            size_t bar = s.rfind('|');
            if (bar != std::string::npos) {
                std::string plug = trim(s.substr(0, bar));
                uint32_t fid = 0;
                if (!plug.empty() && parse_uint(s.substr(bar + 1), fid) && fid) {
                    specTarget->specificWeaponRefs.push_back(Config::SpecificWeaponRef{ plug, fid & 0x00FFFFFFu });
                    return;
                }
            }
            uint32_t v = 0;
            if (parse_uint(s, v) && v) specTarget->specificWeaponForms.push_back(v);
            else specTarget->specificWeaponNames.push_back(s);
        };
        if (eq == std::string::npos) {
            if (iequals(section, "SpecificWeapons") && specTarget && !line.empty()) {
                add_spec_value(line);
                continue;
            }
            warn(lineNo, "no '='"); continue;
        }
        std::string key = trim(line.substr(0, eq)), val = trim(line.substr(eq + 1));
        if (iequals(section, "SpecificWeapons")) {
            if (!specTarget) continue;
            if (iequals(key, "Plugin") && !val.empty()) specTarget->specificWeaponPlugins.push_back(val);
            else if (iequals(key, "Weapon") || iequals(key, "Ref") || iequals(key, "FormID")) add_spec_value(val);
            else if (iequals(key, "Name") && !val.empty()) specTarget->specificWeaponNames.push_back(val);
            continue;
        }
        if (iequals(section, "General")) {
            if (!general) continue;
            if (iequals(key, "Plugin")) { if (!val.empty()) general->plugin = val; }
            else if (iequals(key, "Hotkey")) { uint32_t v; if (parse_uint(val, v)) general->hotkeyScan = (int)v; else warn(lineNo, "bad Hotkey"); }
            else if (iequals(key, "HotkeyMod")) { uint32_t v; if (parse_uint(val, v)) general->hotkeyMod = (int)v; else warn(lineNo, "bad HotkeyMod"); }
            else if (iequals(key, "HotkeyHold")) { uint32_t v; if (parse_uint(val, v)) general->hotkeyHold = (v ? 1 : 0); else warn(lineNo, "bad HotkeyHold"); }
            else if (iequals(key, "QuickHotkey")) { uint32_t v; if (parse_uint(val, v)) general->quickHotkeyScan = (int)v; else warn(lineNo, "bad QuickHotkey"); }
            else if (iequals(key, "QuickHotkeyMod")) { uint32_t v; if (parse_uint(val, v)) general->quickHotkeyMod = (int)v; else warn(lineNo, "bad QuickHotkeyMod"); }
            else if (iequals(key, "QuickHotkeyHold")) { uint32_t v; if (parse_uint(val, v)) general->quickHotkeyHold = (v ? 1 : 0); else warn(lineNo, "bad QuickHotkeyHold"); }
            else if (iequals(key, "QuickMode")) {
                if (iequals(val, "0") || iequals(val, "showcase") || iequals(val, "toast")) general->quickMode = QuickSwitchMode::Showcase;
                else if (iequals(val, "1") || iequals(val, "bar")) general->quickMode = QuickSwitchMode::QuickBar;
                else if (iequals(val, "2") || iequals(val, "wheel")) general->quickMode = QuickSwitchMode::QuickWheel;
                else warn(lineNo, "bad QuickMode");
            }
            else if (iequals(key, "SlowTimePercent")) {
                uint32_t v;
                if (parse_uint(val, v) && v >= 1 && v <= 100) general->slowTimePercent = (int)v;
                else warn(lineNo, "bad SlowTimePercent (1-100)");
            }
            else if (iequals(key, "QuickTextScale")) {
                uint32_t v;
                if (parse_uint(val, v) && v >= 60 && v <= 180) general->quickTextScale = (int)v;
            }
            else if (iequals(key, "QuickWeaponScale")) {
                uint32_t v;
                if (parse_uint(val, v) && v >= 60 && v <= 200) general->quickWeaponScale = (int)v;
            }
            else if (iequals(key, "QuickWeaponOffX")) {
                char* e = nullptr; long v = std::strtol(val.c_str(), &e, 10);
                if (e != val.c_str() && *e == 0 && v >= -500 && v <= 500) general->quickWeaponOffX = (int)v;
            }
            else if (iequals(key, "QuickWeaponOffY")) {
                char* e = nullptr; long v = std::strtol(val.c_str(), &e, 10);
                if (e != val.c_str() && *e == 0 && v >= -500 && v <= 500) general->quickWeaponOffY = (int)v;
            }
            else if (iequals(key, "QuickListOffX")) {
                char* e = nullptr; long v = std::strtol(val.c_str(), &e, 10);
                if (e != val.c_str() && *e == 0 && v >= -500 && v <= 500) general->quickListOffX = (int)v;
            }
            else if (iequals(key, "QuickListOffY")) {
                char* e = nullptr; long v = std::strtol(val.c_str(), &e, 10);
                if (e != val.c_str() && *e == 0 && v >= -500 && v <= 500) general->quickListOffY = (int)v;
            }
        } else if (cur) {
            if (iequals(key, "Label")) { if (!val.empty()) cur->label = val; }
            else if (starts_with_i(key, "Style")) {
                uint32_t n;
                if (!parse_uint(key.substr(5), n)) { warn(lineNo, "bad style key '" + key + "'"); continue; }
                size_t bar = val.rfind('|');
                if (bar == std::string::npos) { warn(lineNo, "style needs 'Name|FormID'"); continue; }
                Style st; st.name = trim(val.substr(0, bar));
                uint32_t id = 0;
                if (!parse_uint(val.substr(bar + 1), id) || id > 0xFFFFFFu) { warn(lineNo, "bad FormID"); continue; }
                st.selectorLocal = id;
                if (st.name.empty()) { warn(lineNo, "empty style name"); continue; }
                cur->styles.push_back(RawStyle{ (int)n, st });
            }
        }
    }
    for (auto& rc : cats) std::stable_sort(rc.styles.begin(), rc.styles.end(), [](const RawStyle& a, const RawStyle& b) { return a.order < b.order; });
}

// Adds the categories/styles of 'src' to 'dst'. The default style (selector 0) is never duplicated.
void merge_raw(std::vector<RawCat>& dst, const std::vector<RawCat>& src) {
    for (const RawCat& sc : src) {
        RawCat* dc = nullptr;
        for (RawCat& c : dst) if (iequals(c.id, sc.id.c_str())) { dc = &c; break; }
        if (!dc) { dst.push_back(sc); continue; }
        if (dc->label == dc->id && sc.label != sc.id) dc->label = sc.label;
        for (const RawStyle& rs : sc.styles) {
            if (rs.st.selectorLocal == 0) {
                bool has = false;
                for (const RawStyle& e : dc->styles) if (e.st.selectorLocal == 0) { has = true; break; }
                if (has) continue;
                dc->styles.insert(dc->styles.begin(), rs);          // the default always comes first
            } else dc->styles.push_back(rs);
        }
    }
}

} // namespace

bool load_config(const std::string& baseText, const std::vector<std::string>& fragments, Config& out, std::string& err, std::vector<std::string>* warnings) {
    out = Config{};
    err.clear();
    std::vector<RawCat> cats;
    parse_raw(baseText, &out, &out, cats, warnings, "");
    for (size_t i = 0; i < fragments.size(); ++i) {
        std::vector<RawCat> fc;
        parse_raw(fragments[i], nullptr, &out, fc, warnings, "fragment " + std::to_string(i + 1) + ": ");
        merge_raw(cats, fc);
    }
    // A selector may be used once in the whole configuration: it is the identity of a style.
    std::vector<uint32_t> seen;
    for (RawCat& rc : cats) {
        std::vector<RawStyle> kept;
        for (const RawStyle& rs : rc.styles) {
            if (rs.st.selectorLocal != 0) {
                if (std::find(seen.begin(), seen.end(), rs.st.selectorLocal) != seen.end()) {
                    if (warnings) warnings->push_back("selector " + std::to_string(rs.st.selectorLocal) + " ('" + rs.st.name + "' in " + rc.id + ") is already used by another style; ignored");
                    continue;
                }
                seen.push_back(rs.st.selectorLocal);
            }
            kept.push_back(rs);
        }
        rc.styles = kept;
    }
    for (RawCat& rc : cats) {
        if (rc.styles.empty()) { if (warnings) warnings->push_back("category '" + rc.id + "' has no styles; ignored"); continue; }
        Category c; c.id = rc.id; c.label = rc.label;
        for (const RawStyle& s : rc.styles) c.styles.push_back(s.st);
        out.categories.push_back(c);
    }
    if (out.categories.empty()) { err = "no usable [Category.*] section"; return false; }
    return true;
}

bool parse_config(const std::string& text, Config& out, std::string& err, std::vector<std::string>* warnings) {
    return load_config(text, {}, out, err, warnings);
}

const char* default_ini_text() {
    return R"(; AnimStance LE - clean base configuration (styles are added via Data/SKSE/Plugins/AnimStance.d/*.ini)
[General]
Plugin=AnimStanceLE.esp
Hotkey=0
QuickHotkey=62
QuickMode=0
SlowTimePercent=20
)";
}

const std::vector<std::string>& known_category_ids() {
    static const std::vector<std::string> v = {
        "Unarmed",
        "OneHandSword", "DualSword", "SwordShield", "SwordMagic",
        "Dagger", "DualDagger", "DaggerShield", "DaggerMagic",
        "OneHandAxe", "DualAxe", "AxeShield", "AxeMagic",
        "OneHandMace", "DualMace", "MaceShield", "MaceMagic",
        "TwoHandSword", "TwoHandAxe", "TwoHandWarhammer",
        "Bow", "Staff", "Crossbow",
        "AARapier", "AADualRapier", "AAPike", "AAHalberd", "AAQtrStaff", "AAClaw"
    };
    return v;
}

std::string category_label(const std::string& id) {
    static const char* names[][2] = {
        { "Unarmed", "Unarmed" },
        { "OneHandSword", "Sword 1H" }, { "DualSword", "Dual Sword" },
        { "SwordShield", "Sword + Shield" }, { "SwordMagic", "Sword + Magic" },
        { "Dagger", "Dagger 1H" }, { "DualDagger", "Dual Dagger" },
        { "DaggerShield", "Dagger + Shield" }, { "DaggerMagic", "Dagger + Magic" },
        { "OneHandAxe", "Axe 1H" }, { "DualAxe", "Dual Axe" },
        { "AxeShield", "Axe + Shield" }, { "AxeMagic", "Axe + Magic" },
        { "OneHandMace", "Mace 1H" }, { "DualMace", "Dual Mace" },
        { "MaceShield", "Mace + Shield" }, { "MaceMagic", "Mace + Magic" },
        { "TwoHandSword", "Greatsword 2H" },
        { "TwoHandAxe", "Battleaxe 2H" },
        { "TwoHandWarhammer", "Warhammer 2H" },
        { "Bow", "Bow" }, { "Staff", "Staff" }, { "Crossbow", "Crossbow" },
        { "AARapier", "AA Rapier 1H" }, { "AADualRapier", "AA Dual Rapier" },
        { "AAPike", "AA Spear / Pike" }, { "AAHalberd", "AA Halberd" },
        { "AAQtrStaff", "AA Quarterstaff" }, { "AAClaw", "AA Claws" }
    };
    for (auto& n : names) if (iequals(id, n[0])) return n[1];
    return id;
}

int find_category(const Config& c, const std::string& id) {
    for (size_t i = 0; i < c.categories.size(); ++i) if (iequals(c.categories[i].id, id.c_str())) return (int)i;
    return -1;
}

const char* category_for_weapon_type(int t) {
    if (t == kHandHoldsOther) return "";
    if (t >= 10 && t <= 19) t -= 10;      // the second block of the enum repeats the first
    switch (t) {
        case 0: return "Unarmed";
        case 1: return "OneHandSword";
        case 2: return "Dagger";
        case 3: return "OneHandAxe";
        case 4: return "OneHandMace";
        case 5: return "TwoHandSword";
        case 6: return "TwoHandAxe";
        case 7: return "Bow";
        case 8: return "Staff";
        case 9: return "Crossbow";
        default: return "Unarmed";        // -1 (unknown) and anything unexpected
    }
}

const char* category_for_oar_type(int t) {
    switch (t) {
        case 0: return "Unarmed";
        case 1: return "OneHandSword";
        case 2: return "Dagger";
        case 3: return "OneHandAxe";
        case 4: return "OneHandMace";
        case 5: return "TwoHandSword";
        case 6: return "TwoHandAxe";       // battleaxe
        case 7: return "Bow";
        case 8: return "Staff";
        case 9: return "Crossbow";
        case 10: return "TwoHandWarhammer"; // warhammer
        default: return "";
    }
}
const char* category_for_dar_type(int t) {
    if (t >= 0 && t <= 8) return category_for_weapon_type(t);
    return "";
}

WeaponKeywordKind keyword_from_name(const char* name) {
    if (!name || !*name) return WeaponKeywordKind::None;
    std::string s(name);
    if (iequals(s, "WeapTypeWarhammer")) return WeaponKeywordKind::Warhammer;
    if (iequals(s, "WeapTypeBattleaxe")) return WeaponKeywordKind::Battleaxe;
    if (iequals(s, "WeapTypeRapier"))    return WeaponKeywordKind::Rapier;
    if (iequals(s, "WeapTypePike"))      return WeaponKeywordKind::Pike;
    if (iequals(s, "WeapTypeSpear"))     return WeaponKeywordKind::Spear;
    if (iequals(s, "WeapTypeHalberd"))   return WeaponKeywordKind::Halberd;
    if (iequals(s, "WeapTypeQtrStaff"))  return WeaponKeywordKind::QtrStaff;
    if (iequals(s, "WeapTypeClaw"))      return WeaponKeywordKind::Claw;
    return WeaponKeywordKind::None;
}

const char* category_for_equipped(int t, LeftHandKind leftKind, WeaponKeywordKind rightKw, WeaponKeywordKind leftKw) {
    if (t == kHandHoldsOther) return "";
    // Animated Armoury keywords take precedence over vanilla weaponType
    switch (rightKw) {
        case WeaponKeywordKind::Rapier:
            return (leftKind == LeftHandKind::Weapon || leftKw == WeaponKeywordKind::Rapier) ? "AADualRapier" : "AARapier";
        case WeaponKeywordKind::Pike:
        case WeaponKeywordKind::Spear:
            return "AAPike";
        case WeaponKeywordKind::Halberd:
            return "AAHalberd";
        case WeaponKeywordKind::QtrStaff:
            return "AAQtrStaff";
        case WeaponKeywordKind::Claw:
            return "AAClaw";
        case WeaponKeywordKind::Warhammer:
            return "TwoHandWarhammer";
        case WeaponKeywordKind::Battleaxe:
            return "TwoHandAxe";
        default:
            break;
    }

    if (t == 10) return "TwoHandWarhammer";
    if (t >= 11 && t <= 19) t -= 10;

    switch (t) {
        case 1:
            if (leftKind == LeftHandKind::Weapon) return "DualSword";
            if (leftKind == LeftHandKind::Shield) return "SwordShield";
            if (leftKind == LeftHandKind::Magic)  return "SwordMagic";
            return "OneHandSword";
        case 2:
            if (leftKind == LeftHandKind::Weapon) return "DualDagger";
            if (leftKind == LeftHandKind::Shield) return "DaggerShield";
            if (leftKind == LeftHandKind::Magic)  return "DaggerMagic";
            return "Dagger";
        case 3:
            if (leftKind == LeftHandKind::Weapon) return "DualAxe";
            if (leftKind == LeftHandKind::Shield) return "AxeShield";
            if (leftKind == LeftHandKind::Magic)  return "AxeMagic";
            return "OneHandAxe";
        case 4:
            if (leftKind == LeftHandKind::Weapon) return "DualMace";
            if (leftKind == LeftHandKind::Shield) return "MaceShield";
            if (leftKind == LeftHandKind::Magic)  return "MaceMagic";
            return "OneHandMace";
        default:
            return category_for_weapon_type(t);
    }
}

std::vector<Op> plan_switch(const Category& cat, int target, const std::vector<bool>& present) {
    std::vector<Op> ops;
    if (target == -1) {
        for (int i = 0; i < (int)cat.styles.size(); ++i) {
            if (cat.styles[i].selectorLocal == 0) continue;
            if (i < (int)present.size() && present[i]) ops.push_back(Op{ OpKind::Remove, cat.styles[i].selectorLocal });
        }
        return ops;
    }
    if (target < 0 || target >= (int)cat.styles.size()) return ops;
    for (int i = 0; i < (int)cat.styles.size(); ++i) {
        if (i == target || cat.styles[i].selectorLocal == 0) continue;
        if (i < (int)present.size() && present[i]) ops.push_back(Op{ OpKind::Remove, cat.styles[i].selectorLocal });
    }
    const Style& t = cat.styles[target];
    if (t.selectorLocal != 0 && !(target < (int)present.size() && present[target]))
        ops.push_back(Op{ OpKind::Add, t.selectorLocal });
    return ops;
}


std::vector<const char*> family_siblings(const std::string& catId) {
    static const char* kSword[]  = { "OneHandSword", "DualSword", "SwordShield", "SwordMagic" };
    static const char* kDagger[] = { "Dagger", "DualDagger", "DaggerShield", "DaggerMagic" };
    static const char* kAxe[]    = { "OneHandAxe", "DualAxe", "AxeShield", "AxeMagic" };
    static const char* kMace[]   = { "OneHandMace", "DualMace", "MaceShield", "MaceMagic" };
    static const char* kRapier[] = { "AARapier", "AADualRapier" };
    auto match = [&](const char* const* arr, size_t n) -> std::vector<const char*> {
        for (size_t i = 0; i < n; ++i)
            if (catId == arr[i]) {
                std::vector<const char*> out;
                for (size_t j = 0; j < n; ++j) if (j != i) out.push_back(arr[j]);
                return out;
            }
        return {};
    };
    if (auto v = match(kSword, 4); !v.empty()) return v;
    if (auto v = match(kDagger, 4); !v.empty()) return v;
    if (auto v = match(kAxe, 4); !v.empty()) return v;
    if (auto v = match(kMace, 4); !v.empty()) return v;
    if (auto v = match(kRapier, 2); !v.empty()) return v;
    return {};
}

int detect_current(const Category& cat, const std::vector<bool>& present) {
    for (int i = 0; i < (int)cat.styles.size(); ++i)
        if (cat.styles[i].selectorLocal != 0 && i < (int)present.size() && present[i]) return i;
    for (int i = 0; i < (int)cat.styles.size(); ++i) if (cat.styles[i].selectorLocal == 0) return i;
    return -1;
}

Layout make_layout(float sw, float sh, int catCount, int styleCount, int sizeRows,
                   int catScroll, int styleScroll,
                   float customX, float customY, float customW, float customH) {
    Layout l;
    float s = sh / 1080.f;
    if (s < 0.6f) s = 0.6f;
    if (s > 2.0f) s = 2.0f;
    l.scale = s;

    const int defaultRows = std::max(3, std::min(kMaxRows, std::max(sizeRows, std::max(catCount, styleCount))));
    float pw = (customW > 0.f) ? customW : (880.f * s);
    float ph = (customH > 0.f) ? customH : ((238.f + defaultRows * 52.f) * s);
    pw = std::max(600.f * s, std::min(pw, sw - 16.f));
    ph = std::max(380.f * s, std::min(ph, sh - 16.f));

    float px = (customX >= 0.f) ? customX : ((sw - pw) * .5f);
    float py = (customY >= 0.f) ? customY : ((sh - ph) * .5f);
    px = std::max(0.f, std::min(px, std::max(0.f, sw - pw)));
    py = std::max(0.f, std::min(py, std::max(0.f, sh - ph)));

    l.panel = { px, py, pw, ph };
    l.header = { px, py, pw, 74.f * s };
    l.closeBtn = { px + pw - 50.f * s, py + 18.f * s, 34.f * s, 34.f * s };
    // Two main tabs in header: MAIN (0) and SETTINGS (1)
    const float tabW = 104.f * s, tabH = 30.f * s, tabGap = 8.f * s;
    const float tabRight = l.closeBtn.x - 16.f * s;
    l.tabBtns[0] = { tabRight - 2 * tabW - tabGap, py + 20.f * s, tabW, tabH };
    l.tabBtns[1] = { tabRight - tabW, py + 20.f * s, tabW, tabH };

    // Settings tab controls (inside panel body)
    const float sx0 = px + 36.f * s, sy0 = py + 114.f * s, setW = pw - 72.f * s;
    l.settingsKeyBtn = { sx0 + 220.f * s, sy0, 220.f * s, 38.f * s };
    l.settingsModBtn = { sx0 + 220.f * s, sy0 + 50.f * s, 220.f * s, 38.f * s };
    l.settingsHoldBtn = { sx0 + 220.f * s, sy0 + 100.f * s, 220.f * s, 38.f * s };
    const float mW = 128.f * s, mGap = 10.f * s;
    for (int i = 0; i < 3; ++i)
        l.quickModeBtns[i] = { sx0 + 220.f * s + i * (mW + mGap), sy0 + 152.f * s, mW, 38.f * s };
    l.settingsEditHudBtn = { sx0, sy0 + 216.f * s, std::min(360.f * s, setW), 46.f * s };
    l.resizeGrip = { px + pw - 26.f * s, py + ph - 26.f * s, 26.f * s, 26.f * s };

    const float listTop = py + 96.f * s;
    const float listH = std::max(52.f * s, ph - 238.f * s);
    const int visRows = std::max(3, (int)std::floor(listH / (52.f * s) + 0.01f));

    const float catW = std::min(320.f * s, pw * 0.36f);
    const float styleX = px + 24.f * s + catW + 24.f * s;
    const float styleW = std::max(180.f * s, px + pw - 24.f * s - styleX);

    l.catList = { px + 24.f * s, listTop, catW, visRows * 52.f * s };
    l.styleList = { styleX, listTop, styleW, visRows * 52.f * s };
    l.quickSettingsBar = { px + 24.f * s, py + ph - 130.f * s, pw - 48.f * s, 32.f * s };
    float sx = l.quickSettingsBar.x;
    const float sy = l.quickSettingsBar.y + 4.f * s, bh = 24.f * s, bw = 20.f * s;
    l.quickKeyBtn = { sx, sy, 92.f * s, bh };
    sx += 100.f * s;
    const float segW = (l.quickSettingsBar.w - 100.f * s) / 6.f;
    for (int i = 0; i < 6; ++i) {
        const float cellX = sx + i * segW;
        l.adjustBtns[i * 2]     = { cellX + segW - 2 * bw - 6.f * s, sy, bw, bh };
        l.adjustBtns[i * 2 + 1] = { cellX + segW - bw - 4.f * s,     sy, bw, bh };
    }
    l.footer = { px + 24.f * s, py + ph - 92.f * s, pw - 48.f * s, 76.f * s };

    l.catTotal = catCount;
    l.styleTotal = styleCount;
    l.catVisible = visRows;
    l.styleVisible = visRows;
    l.catScroll = std::max(0, std::min(catScroll, std::max(0, catCount - visRows)));
    l.styleScroll = std::max(0, std::min(styleScroll, std::max(0, styleCount - visRows)));

    const float sbW = 8.f * s;
    l.catScrollBar = { l.catList.x + l.catList.w - sbW, l.catList.y, sbW, l.catList.h };
    l.styleScrollBar = { l.styleList.x + l.styleList.w - sbW, l.styleList.y, sbW, l.styleList.h };

    const float catRowW = (catCount > visRows) ? (l.catList.w - sbW - 6.f * s) : l.catList.w;
    const float styleRowW = (styleCount > visRows) ? (l.styleList.w - sbW - 6.f * s) : l.styleList.w;

    const int nc = std::min(visRows, std::max(0, catCount - l.catScroll));
    const int ns = std::min(visRows, std::max(0, styleCount - l.styleScroll));
    for (int i = 0; i < nc; ++i)
        l.catRows.push_back({ l.catList.x, l.catList.y + i * 52.f * s, catRowW, 46.f * s });
    for (int i = 0; i < ns; ++i)
        l.styleRows.push_back({ l.styleList.x, l.styleList.y + i * 52.f * s, styleRowW, 46.f * s });
    return l;
}

Hit hit_test(const Layout& l, float x, float y, int activeTab) {
    if (l.closeBtn.contains(x, y)) return { HitKind::Close, 0 };
    for (int i = 0; i < 2; ++i)
        if (l.tabBtns[i].contains(x, y)) return { HitKind::TabBtn, i };
    if (activeTab == 1) {
        for (int i = 0; i < 3; ++i)
            if (l.quickModeBtns[i].contains(x, y)) return { HitKind::QuickModeBtn, i };
        if (l.settingsKeyBtn.contains(x, y)) return { HitKind::QuickKeyBtn, 0 };
        if (l.settingsModBtn.contains(x, y)) return { HitKind::SettingsModBtn, 0 };
        if (l.settingsHoldBtn.contains(x, y)) return { HitKind::SettingsHoldBtn, 0 };
        if (l.settingsEditHudBtn.contains(x, y)) return { HitKind::SettingsEditHudBtn, 0 };
    }
    if (l.resizeGrip.contains(x, y)) return { HitKind::ResizeGrip, 0 };
    if (l.header.contains(x, y)) return { HitKind::HeaderDrag, 0 };
    for (size_t i = 0; i < l.catRows.size(); ++i)
        if (l.catRows[i].contains(x, y)) return { HitKind::Category, l.catScroll + (int)i };
    for (size_t i = 0; i < l.styleRows.size(); ++i)
        if (l.styleRows[i].contains(x, y)) return { HitKind::Style, l.styleScroll + (int)i };
    return {};
}

Action apply_key(Nav& nav, Key key, const std::vector<int>& counts, int visibleRows) {
    Action a;
    const int nCat = (int)counts.size();
    if (nCat == 0) { if (key == Key::Escape) a.kind = ActionKind::Close; return a; }
    visibleRows = std::max(1, visibleRows);
    nav.cat = std::max(0, std::min(nav.cat, nCat - 1));
    int nStyle = counts[nav.cat];
    nav.style = std::max(0, std::min(nav.style, std::max(0, nStyle - 1)));
    nav.focusCol = (nav.focusCol == 0) ? 0 : 1;
    switch (key) {
        case Key::Up:
            if (nav.focusCol == 0) {
                if (nav.cat > 0) { --nav.cat; nav.style = 0; nav.styleScroll = 0; }
            } else {
                if (nav.style > 0) --nav.style;
            }
            break;
        case Key::Down:
            if (nav.focusCol == 0) {
                if (nav.cat + 1 < nCat) { ++nav.cat; nav.style = 0; nav.styleScroll = 0; }
            } else {
                if (nav.style + 1 < nStyle) ++nav.style;
            }
            break;
        case Key::Left:
            nav.focusCol = 0;
            break;
        case Key::Right:
            nav.focusCol = 1;
            break;
        case Key::Enter:
            if (nav.focusCol == 0) nav.focusCol = 1;
            else a = { ActionKind::Apply, nav.cat, nav.style };
            break;
        case Key::Escape:
            a.kind = ActionKind::Close;
            break;
    }
    // Keep cursor visible inside scroll window
    if (nav.cat < nav.catScroll) nav.catScroll = nav.cat;
    if (nav.cat >= nav.catScroll + visibleRows) nav.catScroll = nav.cat - visibleRows + 1;
    nav.catScroll = std::max(0, std::min(nav.catScroll, std::max(0, nCat - visibleRows)));

    int curStyles = counts[nav.cat];
    if (nav.style < nav.styleScroll) nav.styleScroll = nav.style;
    if (nav.style >= nav.styleScroll + visibleRows) nav.styleScroll = nav.style - visibleRows + 1;
    nav.styleScroll = std::max(0, std::min(nav.styleScroll, std::max(0, curStyles - visibleRows)));
    return a;
}

bool key_from_dik(uint32_t scan, Key& out) {
    switch (scan) {
        case 1:   out = Key::Escape; return true;   // Esc
        case 28: case 156: out = Key::Enter; return true;   // Enter, numpad Enter
        case 200: out = Key::Up; return true;
        case 208: out = Key::Down; return true;
        case 203: out = Key::Left; return true;
        case 205: out = Key::Right; return true;
        default: return false;
    }
}
bool key_from_pad(uint32_t m, Key& out) {
    if (m & 0x0001) { out = Key::Up; return true; }     // D-Pad Up
    if (m & 0x0002) { out = Key::Down; return true; }   // D-Pad Down
    if (m & 0x0004) { out = Key::Left; return true; }   // D-Pad Left
    if (m & 0x0008) { out = Key::Right; return true; }  // D-Pad Right
    if (m & 0x0100) { out = Key::Left; return true; }   // LB
    if (m & 0x0200) { out = Key::Right; return true; }  // RB
    if (m & 0x1000) { out = Key::Enter; return true; }  // A
    if (m & 0x2000) { out = Key::Escape; return true; } // B
    if (m & 0x0020) { out = Key::Escape; return true; } // Back / Select
    return false;
}
bool quick_key_from_dik(uint32_t scan, Key& out) {
    if (key_from_dik(scan, out)) return true;
    switch (scan) {
        case 15: out = Key::Escape; return true; // Tab = Back / Close
        case 17: out = Key::Up; return true;     // W
        case 31: out = Key::Down; return true;   // S
        case 30: out = Key::Left; return true;   // A
        case 32: out = Key::Right; return true;  // D
        case 18: out = Key::Enter; return true;  // E
        case 57: out = Key::Enter; return true;  // Space
        default: return false;
    }
}
bool quick_key_from_pad(uint32_t m, Key& out) {
    if (key_from_pad(m, out)) return true;
    if (m & 0x0010) { out = Key::Enter; return true; } // START
    return false;
}

std::vector<uint32_t> utf8_to_latin1(const std::string& s) {
    std::vector<uint32_t> out;
    size_t i = 0;
    while (i < s.size()) {
        unsigned char c = (unsigned char)s[i];
        uint32_t cp = '?'; size_t len = 1;
        if (c < 0x80) cp = c;
        else if ((c & 0xE0) == 0xC0 && i + 1 < s.size() && ((unsigned char)s[i + 1] & 0xC0) == 0x80) { cp = ((c & 0x1F) << 6) | ((unsigned char)s[i + 1] & 0x3F); len = 2; }
        else if ((c & 0xF0) == 0xE0 && i + 2 < s.size() && ((unsigned char)s[i + 1] & 0xC0) == 0x80 && ((unsigned char)s[i + 2] & 0xC0) == 0x80) { cp = '?'; len = 3; }
        else if ((c & 0xF8) == 0xF0 && i + 3 < s.size()) { cp = '?'; len = 4; }
        out.push_back(cp > 255 ? (uint32_t)'?' : cp);
        i += len;
    }
    return out;
}

} // namespace as
