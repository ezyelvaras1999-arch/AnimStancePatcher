#include "core.h"
#include <algorithm>
#include <cctype>
#include <cstdlib>
#include <cstring>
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
void parse_raw(const std::string& text, Config* general, std::vector<RawCat>& cats, std::vector<std::string>* warnings, const std::string& origin) {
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
        if (eq == std::string::npos) { warn(lineNo, "no '='"); continue; }
        std::string key = trim(line.substr(0, eq)), val = trim(line.substr(eq + 1));
        if (iequals(section, "General")) {
            if (!general) continue;
            if (iequals(key, "Plugin")) { if (!val.empty()) general->plugin = val; }
            else if (iequals(key, "Hotkey")) { uint32_t v; if (parse_uint(val, v)) general->hotkeyScan = (int)v; else warn(lineNo, "bad Hotkey"); }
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
    parse_raw(baseText, &out, cats, warnings, "");
    for (size_t i = 0; i < fragments.size(); ++i) {
        std::vector<RawCat> fc;
        parse_raw(fragments[i], nullptr, fc, warnings, "fragment " + std::to_string(i + 1) + ": ");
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
        if (rc.styles.size() < 2) { if (warnings) warnings->push_back("category '" + rc.id + "' needs at least 2 styles; ignored"); continue; }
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
    return "; AnimStance LE styles. One [Category.<Id>] per weapon type; Style<N>=Name|local FormID of the selector\n"
           "; ability in the selector plugin (0 = the pack's default animations, no selector).\n"
           "[General]\nPlugin=AnimStanceLE.esp\nHotkey=0\n\n"
           "[Category.Unarmed]\nLabel=Unarmed\nStyle1=Default (MCO)|0\nStyle2=Unarmed Moveset|0x810\nStyle3=Brawler (For Honor)|0x811\n";
}

const std::vector<std::string>& known_category_ids() {
    static const std::vector<std::string> v = { "Unarmed", "OneHandSword", "Dagger", "OneHandAxe", "OneHandMace", "TwoHandSword", "TwoHandAxe", "Bow", "Staff", "Crossbow" };
    return v;
}

std::string category_label(const std::string& id) {
    static const char* names[][2] = {
        { "Unarmed", "Unarmed" }, { "OneHandSword", "One-handed sword" }, { "Dagger", "Dagger" }, { "OneHandAxe", "One-handed axe" },
        { "OneHandMace", "One-handed mace" }, { "TwoHandSword", "Two-handed sword" }, { "TwoHandAxe", "Battleaxe / warhammer" },
        { "Bow", "Bow" }, { "Staff", "Staff" }, { "Crossbow", "Crossbow" } };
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
        case 10: return "TwoHandAxe";      // warhammer: the game gives it the same weapon type as the battleaxe
        default: return "";
    }
}
const char* category_for_dar_type(int t) {
    if (t >= 0 && t <= 8) return category_for_weapon_type(t);
    return "";
}

std::vector<Op> plan_switch(const Category& cat, int target, const std::vector<bool>& present) {
    std::vector<Op> ops;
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

int detect_current(const Category& cat, const std::vector<bool>& present) {
    for (int i = 0; i < (int)cat.styles.size(); ++i)
        if (cat.styles[i].selectorLocal != 0 && i < (int)present.size() && present[i]) return i;
    for (int i = 0; i < (int)cat.styles.size(); ++i) if (cat.styles[i].selectorLocal == 0) return i;
    return 0;
}

Layout make_layout(float sw, float sh, int catCount, int styleCount, int sizeRows) {
    Layout l;
    float s = sh / 1080.f;
    if (s < 0.6f) s = 0.6f;
    if (s > 2.0f) s = 2.0f;
    l.scale = s;
    const int rows = std::max(3, std::min(kMaxRows, std::max(sizeRows, std::max(catCount, styleCount))));
    const float pw = 880.f * s, ph = (200.f + rows * 52.f) * s;
    l.panel = { (sw - pw) * .5f, (sh - ph) * .5f, pw, ph };
    const float px = l.panel.x, py = l.panel.y;
    l.header = { px, py, pw, 74.f * s };
    l.closeBtn = { px + pw - 50.f * s, py + 18.f * s, 34.f * s, 34.f * s };
    const float listTop = py + 96.f * s;
    l.catList = { px + 24.f * s, listTop, 310.f * s, rows * 52.f * s };
    l.styleList = { px + 358.f * s, listTop, pw - 358.f * s - 24.f * s, rows * 52.f * s };
    l.footer = { px + 24.f * s, py + ph - 92.f * s, pw - 48.f * s, 76.f * s };
    int nc = std::min(catCount, kMaxRows), ns = std::min(styleCount, kMaxRows);
    for (int i = 0; i < nc; ++i) l.catRows.push_back({ l.catList.x, l.catList.y + i * 52.f * s, l.catList.w, 46.f * s });
    for (int i = 0; i < ns; ++i) l.styleRows.push_back({ l.styleList.x, l.styleList.y + i * 52.f * s, l.styleList.w, 46.f * s });
    return l;
}

Hit hit_test(const Layout& l, float x, float y) {
    if (l.closeBtn.contains(x, y)) return { HitKind::Close, 0 };
    for (size_t i = 0; i < l.catRows.size(); ++i) if (l.catRows[i].contains(x, y)) return { HitKind::Category, (int)i };
    for (size_t i = 0; i < l.styleRows.size(); ++i) if (l.styleRows[i].contains(x, y)) return { HitKind::Style, (int)i };
    return {};
}

Action apply_key(Nav& nav, Key key, const std::vector<int>& counts) {
    Action a;
    const int nCat = (int)counts.size();
    if (nCat == 0) { if (key == Key::Escape) a.kind = ActionKind::Close; return a; }
    nav.cat = std::max(0, std::min(nav.cat, nCat - 1));
    int nStyle = std::min(counts[nav.cat], kMaxRows);
    nav.style = std::max(0, std::min(nav.style, std::max(0, nStyle - 1)));
    switch (key) {
        case Key::Up:    if (nav.style > 0) --nav.style; break;
        case Key::Down:  if (nav.style + 1 < nStyle) ++nav.style; break;
        case Key::Left:  if (nav.cat > 0) { --nav.cat; nav.style = 0; } break;
        case Key::Right: if (nav.cat + 1 < nCat) { ++nav.cat; nav.style = 0; } break;
        case Key::Enter: a = { ActionKind::Apply, nav.cat, nav.style }; break;
        case Key::Escape: a.kind = ActionKind::Close; break;
    }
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
    switch (m) {
        case 0x0001: out = Key::Up; return true;
        case 0x0002: out = Key::Down; return true;
        case 0x0004: out = Key::Left; return true;
        case 0x0008: out = Key::Right; return true;
        case 0x0100: out = Key::Left; return true;    // LB
        case 0x0200: out = Key::Right; return true;   // RB
        case 0x1000: out = Key::Enter; return true;   // A
        case 0x2000: out = Key::Escape; return true;  // B
        default: return false;
    }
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
