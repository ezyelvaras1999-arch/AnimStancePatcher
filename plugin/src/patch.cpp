#include "patch.h"
#include <algorithm>
#include <cctype>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <vector>

namespace as {

// ---- slots --------------------------------------------------------------------------------------------------
uint32_t slot_effect(int n) { if (n < 1 || n > kSlotCount) return 0; return n <= 16 ? 0x800u + (n - 1) : 0x1000u + (n - 17); }
uint32_t slot_spell(int n)  { if (n < 1 || n > kSlotCount) return 0; return n <= 16 ? 0x810u + (n - 1) : 0x1100u + (n - 17); }
int slot_from_effect(uint32_t v) { for (int n = 1; n <= kSlotCount; ++n) if (slot_effect(n) == v) return n; return 0; }
int slot_from_spell(uint32_t v)  { for (int n = 1; n <= kSlotCount; ++n) if (slot_spell(n) == v) return n; return 0; }

namespace {

const size_t npos = std::string::npos;

bool ieq(const std::string& a, const std::string& b) {
    if (a.size() != b.size()) return false;
    for (size_t i = 0; i < a.size(); ++i) if (std::tolower((unsigned char)a[i]) != std::tolower((unsigned char)b[i])) return false;
    return true;
}
size_t bom_len(const std::string& s) { return (s.size() >= 3 && (uint8_t)s[0] == 0xEF && (uint8_t)s[1] == 0xBB && (uint8_t)s[2] == 0xBF) ? 3 : 0; }
bool is_ws(char c) { return c == ' ' || c == '\t' || c == '\r' || c == '\n'; }
size_t skip_ws(const std::string& s, size_t i) { while (i < s.size() && is_ws(s[i])) ++i; return i; }
std::string newline_of(const std::string& s) { return s.find("\r\n") != npos ? "\r\n" : "\n"; }
std::string hex_upper(uint32_t v) { char b[16]; std::snprintf(b, sizeof b, "%X", (unsigned)v); return b; }

bool parse_number_hex(const std::string& s, uint32_t& v) {            // "800", "0x800", "0X0800"
    std::string t;
    for (char c : s) if (!is_ws(c)) t += c;
    if (t.size() > 2 && t[0] == '0' && (t[1] == 'x' || t[1] == 'X')) t = t.substr(2);
    if (t.empty() || t.size() > 8) return false;
    for (char c : t) if (!std::isxdigit((unsigned char)c)) return false;
    v = (uint32_t)std::strtoul(t.c_str(), nullptr, 16);
    return true;
}

// ---- a tiny string-aware JSON scanner ------------------------------------------------------------------------
// Reads the string literal starting at s[i] == '"'. Returns the index after the closing quote (npos if unterminated).
size_t read_string(const std::string& s, size_t i, std::string* out) {
    if (out) out->clear();
    ++i;
    while (i < s.size()) {
        char c = s[i];
        if (c == '\\') { if (out && i + 1 < s.size()) { out->push_back(s[i]); out->push_back(s[i + 1]); } i += 2; continue; }
        if (c == '"') return i + 1;
        if (out) out->push_back(c);
        ++i;
    }
    return npos;
}

struct Top {
    size_t objOpen = npos, objClose = npos;      // the top-level { ... }
    size_t keyBegin = npos;                       // the opening quote of the "conditions" key
    size_t arrOpen = npos, arrClose = npos;       // the [ ... ] of "conditions"
    bool   notArray = false;                      // "conditions" exists but is not an array
};

// Locates the top-level object and its "conditions" array.
bool scan_top(const std::string& s, Top& t) {
    size_t i = skip_ws(s, bom_len(s));
    if (i >= s.size() || s[i] != '{') return false;
    t.objOpen = i;
    int depth = 0;
    bool inCond = false;
    for (; i < s.size();) {
        char c = s[i];
        if (c == '"') {
            std::string str;
            size_t start = i;
            size_t e = read_string(s, i, &str);
            if (e == npos) return false;
            if (depth == 1 && str == "conditions" && t.keyBegin == npos) {
                size_t j = skip_ws(s, e);
                if (j < s.size() && s[j] == ':') {
                    size_t k = skip_ws(s, j + 1);
                    t.keyBegin = start;
                    if (k < s.size() && s[k] == '[') { t.arrOpen = k; inCond = true; }
                    else t.notArray = true;
                }
            }
            i = e; continue;
        }
        if (c == '{' || c == '[') { ++depth; }
        else if (c == '}' || c == ']') {
            --depth;
            if (inCond && c == ']' && depth == 1) { t.arrClose = i; inCond = false; }
            if (depth == 0) { t.objClose = i; return t.objClose != npos; }
        }
        ++i;
    }
    return false;
}

struct Span { size_t b, e; };           // [b, e)

// Top-level { ... } elements of the array s[arrOpen..arrClose].
std::vector<Span> array_elements(const std::string& s, size_t arrOpen, size_t arrClose) {
    std::vector<Span> v;
    int depth = 0; size_t begin = npos;
    for (size_t i = arrOpen + 1; i < arrClose;) {
        char c = s[i];
        if (c == '"') { size_t e = read_string(s, i, nullptr); if (e == npos) break; i = e; continue; }
        if (c == '{') { if (depth == 0) begin = i; ++depth; }
        else if (c == '}') { --depth; if (depth == 0 && begin != npos) { v.push_back({ begin, i + 1 }); begin = npos; } }
        else if (c == '[') ++depth;
        else if (c == ']') --depth;
        ++i;
    }
    return v;
}

// Value of the first string-valued key "name" inside s[b, e) (any depth). Empty if absent.
std::string string_value(const std::string& s, size_t b, size_t e, const char* name) {
    for (size_t i = b; i < e;) {
        if (s[i] == '"') {
            std::string str; size_t en = read_string(s, i, &str);
            if (en == npos || en > e) return "";
            if (str == name) {
                size_t j = skip_ws(s, en);
                if (j < e && s[j] == ':') {
                    size_t k = skip_ws(s, j + 1);
                    if (k < e && s[k] == '"') { std::string v; read_string(s, k, &v); return v; }
                }
            }
            i = en; continue;
        }
        ++i;
    }
    return "";
}

// Raw (unquoted) value token of the first key "name" in s[b, e): numbers, true/false. Empty if absent.
std::string raw_value(const std::string& s, size_t b, size_t e, const char* name) {
    for (size_t i = b; i < e;) {
        if (s[i] == '"') {
            std::string str; size_t en = read_string(s, i, &str);
            if (en == npos || en > e) return "";
            if (str == name) {
                size_t j = skip_ws(s, en);
                if (j < e && s[j] == ':') {
                    size_t k = skip_ws(s, j + 1), m = k;
                    while (m < e && s[m] != ',' && s[m] != '}' && s[m] != ']' && !is_ws(s[m])) ++m;
                    return s.substr(k, m - k);
                }
            }
            i = en; continue;
        }
        ++i;
    }
    return "";
}

// Is this array element our selector? (HasMagicEffect + our plugin). Returns the effect FormID through 'effect'.
bool is_our_selector(const std::string& s, Span sp, const std::string& plugin, uint32_t* effect) {
    if (!ieq(string_value(s, sp.b, sp.e, "condition"), "HasMagicEffect")) return false;
    if (!ieq(string_value(s, sp.b, sp.e, "pluginName"), plugin)) return false;
    uint32_t v = 0;
    if (!parse_number_hex(string_value(s, sp.b, sp.e, "formID"), v)) return false;
    if (effect) *effect = v;
    return true;
}

std::string line_indent(const std::string& s, size_t pos) {      // leading whitespace of the line containing pos
    size_t ls = s.rfind('\n', pos == 0 ? 0 : pos - 1);
    ls = (ls == npos) ? 0 : ls + 1;
    size_t e = ls;
    while (e < s.size() && (s[e] == ' ' || s[e] == '\t')) ++e;
    return s.substr(ls, e - ls);
}

std::string selector_object(const std::string& plugin, uint32_t effect, const std::string& I, const std::string& u, const std::string& NL) {
    std::string o;
    o += "{" + NL;
    o += I + u + "\"condition\": \"HasMagicEffect\"," + NL;
    o += I + u + "\"requiredVersion\": \"1.0.0.0\"," + NL;
    o += I + u + "\"Magic effect\": {" + NL;
    o += I + u + u + "\"pluginName\": \"" + plugin + "\"," + NL;
    o += I + u + u + "\"formID\": \"" + hex_upper(effect) + "\"" + NL;
    o += I + u + "}," + NL;
    o += I + u + "\"Active effects only\": false" + NL;
    o += I + "}";
    return o;
}

bool plugin_is_safe(const std::string& p) {                       // goes into JSON/DAR text unescaped
    if (p.empty()) return false;
    for (char c : p) if (c == '"' || c == '\\' || (unsigned char)c < 0x20) return false;
    return true;
}

Patched refuse(const std::string& text, const std::string& why) { Patched p; p.ok = false; p.text = text; p.note = why; return p; }

} // namespace

// ================================================================== OAR
uint32_t oar_find_selector(const std::string& json, const std::string& plugin) {
    Top t;
    if (!scan_top(json, t) || t.arrOpen == npos || t.arrClose == npos) return 0;
    for (Span sp : array_elements(json, t.arrOpen, t.arrClose)) { uint32_t v; if (is_our_selector(json, sp, plugin, &v)) return v; }
    return 0;
}

Patched oar_remove_selector(const std::string& json, const std::string& plugin) {
    Top t;
    if (!scan_top(json, t)) return refuse(json, "not a JSON object");
    Patched out; out.ok = true; out.text = json;
    if (t.arrOpen == npos || t.arrClose == npos) return out;
    std::string cur = json;
    // remove every selector of ours (normally one), last to first so the spans stay valid
    std::vector<Span> els = array_elements(json, t.arrOpen, t.arrClose), ours;
    for (Span sp : els) if (is_our_selector(json, sp, plugin, nullptr)) ours.push_back(sp);
    for (size_t k = ours.size(); k-- > 0;) {
        Span sp = ours[k];
        // does another element precede / follow?
        size_t before = sp.b; while (before > t.arrOpen + 1 && is_ws(cur[before - 1])) --before;
        const bool hasPrev = before > t.arrOpen + 1 && cur[before - 1] == ',';
        size_t after = skip_ws(cur, sp.e);
        const bool hasNext = after < t.arrClose && cur[after] == ',';
        if (hasPrev) cur.erase(before - 1, sp.e - (before - 1));             // ",<ws>{...}"
        else if (hasNext) cur.erase(sp.b, (after + 1) - sp.b);               // "{...},"
        else cur.erase(sp.b, sp.e - sp.b);                                   // the only element
        out.changed = true;
        // later (smaller-index) spans are unaffected because we go backwards
    }
    out.text = cur;
    return out;
}

Patched oar_add_selector(const std::string& json, const std::string& plugin, uint32_t effectLocal) {
    if (!plugin_is_safe(plugin)) return refuse(json, "unsafe plugin name");
    Top t;
    if (!scan_top(json, t)) return refuse(json, "not a JSON object");
    if (t.notArray) return refuse(json, "\"conditions\" is not an array");
    // already exactly this selector? nothing to do
    if (oar_find_selector(json, plugin) == effectLocal) { Patched p; p.ok = true; p.text = json; return p; }
    // drop an older/different AnimStance selector first, then add
    std::string base = json; bool removed = false;
    if (oar_find_selector(json, plugin) != 0) { Patched r = oar_remove_selector(json, plugin); base = r.text; removed = r.changed; }
    Top t2;
    if (!scan_top(base, t2)) return refuse(json, "internal: rescan failed");
    const std::string NL = newline_of(base);
    std::string out;
    if (t2.arrOpen != npos && t2.arrClose != npos) {
        std::vector<Span> els = array_elements(base, t2.arrOpen, t2.arrClose);
        std::string keyIndent = line_indent(base, t2.keyBegin);
        std::string u = (keyIndent.find('\t') != npos) ? "\t" : "    ";
        std::string I = els.empty() ? keyIndent + u : line_indent(base, els[0].b);
        if (els.empty()) {
            // empty array: "[" ... "]"
            std::string obj = selector_object(plugin, effectLocal, I, u, NL);
            out = base.substr(0, t2.arrOpen + 1) + NL + I + obj + NL + keyIndent + base.substr(t2.arrClose);
        } else {
            std::string obj = selector_object(plugin, effectLocal, I, u, NL);
            size_t lastEnd = els.back().e;
            out = base.substr(0, lastEnd) + "," + NL + I + obj + base.substr(lastEnd);
        }
    } else {
        // no "conditions" key: add one right after the opening brace
        size_t after = skip_ws(base, t2.objOpen + 1);
        const bool emptyObj = after < base.size() && base[after] == '}';
        std::string objIndent = line_indent(base, t2.objOpen);
        std::string u = (objIndent.find('\t') != npos) ? "\t" : "    ";
        std::string K = objIndent + u, I = K + u;
        std::string ins = NL + K + "\"conditions\": [" + NL + I + selector_object(plugin, effectLocal, I, u, NL) + NL + K + "]" + (emptyObj ? "" : ",");
        out = base.substr(0, t2.objOpen + 1) + ins + base.substr(t2.objOpen + 1);
        if (emptyObj) out = out.substr(0, t2.objOpen + 1 + ins.size()) + NL + objIndent + base.substr(after);
    }
    Patched p; p.ok = true; p.changed = true; p.text = out; if (removed) p.note = "replaced an existing selector";
    return p;
}

int oar_right_hand_type(const std::string& json) {
    // walk the whole document; every object that has "condition": "IsEquippedType" is examined
    std::vector<size_t> stack;
    for (size_t i = bom_len(json); i < json.size();) {
        char c = json[i];
        if (c == '"') {
            std::string str; size_t e = read_string(json, i, &str);
            if (e == npos) return -1;
            if (str == "condition" && !stack.empty()) {
                size_t j = skip_ws(json, e);
                if (j < json.size() && json[j] == ':') {
                    size_t k = skip_ws(json, j + 1);
                    std::string v;
                    if (k < json.size() && json[k] == '"') { read_string(json, k, &v); }
                    if (v == "IsEquippedType") {
                        // find the end of this object
                        size_t begin = stack.back(), end = npos; int d = 0;
                        for (size_t m = begin; m < json.size();) {
                            if (json[m] == '"') { size_t en = read_string(json, m, nullptr); if (en == npos) break; m = en; continue; }
                            if (json[m] == '{' || json[m] == '[') ++d;
                            else if (json[m] == '}' || json[m] == ']') { --d; if (d == 0) { end = m + 1; break; } }
                            ++m;
                        }
                        if (end != npos) {
                            std::string left = raw_value(json, begin, end, "Left hand");
                            if (left != "true") {
                                // "Type": { "value": N } -> the first numeric "value" after the "Type" key
                                size_t tp = json.find("\"Type\"", begin);
                                if (tp != npos && tp < end) {
                                    std::string val = raw_value(json, tp, end, "value");
                                    if (!val.empty()) return (int)std::strtod(val.c_str(), nullptr);
                                }
                            }
                        }
                    }
                }
            }
            i = e; continue;
        }
        if (c == '{') stack.push_back(i);
        else if (c == '}') { if (!stack.empty()) stack.pop_back(); }
        ++i;
    }
    return -1;
}

// ================================================================== DAR
namespace {

struct DarHit { size_t b = npos, e = npos; uint32_t value = 0; };

// Finds HasMagicEffect("plugin" | 0xNNN) for our plugin. b..e covers the whole call.
bool dar_find(const std::string& s, const std::string& plugin, DarHit& hit) {
    const std::string key = "hasmagiceffect";
    std::string low(s.size(), 0);
    for (size_t i = 0; i < s.size(); ++i) low[i] = (char)std::tolower((unsigned char)s[i]);
    size_t pos = 0;
    while ((pos = low.find(key, pos)) != npos) {
        size_t i = pos + key.size();
        i = skip_ws(s, i);
        if (i < s.size() && s[i] == '(') {
            i = skip_ws(s, i + 1);
            if (i < s.size() && s[i] == '"') {
                std::string name; size_t e = read_string(s, i, &name);
                if (e != npos) {
                    size_t j = skip_ws(s, e);
                    if (j < s.size() && s[j] == '|') {
                        j = skip_ws(s, j + 1);
                        size_t m = j; while (m < s.size() && (std::isxdigit((unsigned char)s[m]) || s[m] == 'x' || s[m] == 'X')) ++m;
                        size_t close = skip_ws(s, m);
                        uint32_t v;
                        if (ieq(name, plugin) && close < s.size() && s[close] == ')' && parse_number_hex(s.substr(j, m - j), v)) {
                            hit.b = pos; hit.e = close + 1; hit.value = v; return true;
                        }
                    }
                }
            }
        }
        pos += key.size();
    }
    return false;
}

bool dar_has_or(const std::string& s) {                    // the word OR outside quotes and ';' comments
    size_t i = 0;
    while (i < s.size()) {
        char c = s[i];
        if (c == ';') { while (i < s.size() && s[i] != '\n') ++i; continue; }
        if (c == '"') { size_t e = read_string(s, i, nullptr); if (e == npos) break; i = e; continue; }
        if (std::isalpha((unsigned char)c)) {
            size_t j = i; while (j < s.size() && (std::isalnum((unsigned char)s[j]) || s[j] == '_')) ++j;
            if (j - i == 2 && std::tolower((unsigned char)s[i]) == 'o' && std::tolower((unsigned char)s[i + 1]) == 'r') return true;
            i = j; continue;
        }
        ++i;
    }
    return false;
}

bool dar_has_content(const std::string& s) {                // anything besides blanks and ';' comment lines
    size_t i = bom_len(s);
    while (i < s.size()) {
        size_t j = skip_ws(s, i);
        if (j >= s.size()) return false;
        if (s[j] == ';') { while (j < s.size() && s[j] != '\n') ++j; i = j; continue; }
        return true;
    }
    return false;
}

} // namespace

uint32_t dar_find_selector(const std::string& text, const std::string& plugin) { DarHit h; return dar_find(text, plugin, h) ? h.value : 0; }

Patched dar_remove_selector(const std::string& text, const std::string& plugin) {
    Patched out; out.ok = true; out.text = text;
    std::string cur = text;
    DarHit h;
    int guard = 0;
    while (dar_find(cur, plugin, h) && guard++ < 8) {
        // is it alone on its line (optionally followed by AND/OR)?
        size_t ls = cur.rfind('\n', h.b == 0 ? 0 : h.b - 1); ls = (ls == npos) ? 0 : ls + 1;
        size_t le = cur.find('\n', h.e); size_t lineEnd = (le == npos) ? cur.size() : le + 1;
        std::string before = cur.substr(ls, h.b - ls);
        std::string after = cur.substr(h.e, (le == npos ? cur.size() : le) - h.e);
        auto blank = [](const std::string& x) { for (char c : x) if (!is_ws(c)) return false; return true; };
        auto only_and = [&](const std::string& x) {
            std::string t; for (char c : x) if (!is_ws(c)) t += (char)std::tolower((unsigned char)c);
            return t.empty() || t == "and";
        };
        if (blank(before) && only_and(after)) { cur.erase(ls, lineEnd - ls); }
        else {
            // inline: remove the call and the AND that follows it, or the AND before it
            size_t a = skip_ws(cur, h.e);
            if (a + 3 <= cur.size() && ieq(cur.substr(a, 3), "and")) cur.erase(h.b, skip_ws(cur, a + 3) - h.b);
            else {
                size_t p = h.b; while (p > 0 && is_ws(cur[p - 1])) --p;
                if (p >= 3 && ieq(cur.substr(p - 3, 3), "and")) cur.erase(p - 3, h.e - (p - 3));
                else return refuse(text, "could not remove the selector safely; edit the file by hand");
            }
        }
        out.changed = true;
    }
    out.text = cur;
    return out;
}

Patched dar_add_selector(const std::string& text, const std::string& plugin, uint32_t effectLocal) {
    if (!plugin_is_safe(plugin)) return refuse(text, "unsafe plugin name");
    DarHit h;
    if (dar_find(text, plugin, h) && h.value == effectLocal) { Patched p; p.ok = true; p.text = text; return p; }
    std::string base = text; bool replaced = false;
    if (dar_find(text, plugin, h)) { Patched r = dar_remove_selector(text, plugin); if (!r.ok) return r; base = r.text; replaced = true; }
    if (dar_has_or(base)) return refuse(text, "contains OR; DAR condition grouping must be edited by hand");
    const std::string NL = newline_of(base);
    const size_t b = bom_len(base);
    std::string line = "HasMagicEffect(\"" + plugin + "\"|0x" + hex_upper(effectLocal) + ")";
    if (dar_has_content(base)) line += " AND";
    Patched p; p.ok = true; p.changed = true;
    p.text = base.substr(0, b) + line + NL + base.substr(b);
    if (replaced) p.note = "replaced an existing selector";
    return p;
}

int dar_right_hand_type(const std::string& text) {
    std::string low(text.size(), 0);
    for (size_t i = 0; i < text.size(); ++i) low[i] = (char)std::tolower((unsigned char)text[i]);
    const std::string key = "isequippedrighttype";
    size_t pos = low.find(key);
    if (pos == npos) return -1;
    size_t i = skip_ws(text, pos + key.size());
    if (i >= text.size() || text[i] != '(') return -1;
    i = skip_ws(text, i + 1);
    return (int)std::strtol(text.c_str() + i, nullptr, 10);
}

} // namespace as
