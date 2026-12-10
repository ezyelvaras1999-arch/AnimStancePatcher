#include "../src/patch.h"
#include <cstdio>
#include <cstdlib>
#include <filesystem>
#include <fstream>
#include <sstream>
#include <string>
#include <vector>
using namespace as;
namespace fs = std::filesystem;
static int fails = 0, checks = 0;
#define CHECK(c) do { ++checks; if (!(c)) { ++fails; std::printf("FAIL line %d: %s\n", __LINE__, #c); } } while (0)
static const std::string P = "AnimStanceLE.esp";
static int count(const std::string& s, const std::string& sub) { int n = 0; for (size_t p = s.find(sub); p != std::string::npos; p = s.find(sub, p + sub.size())) ++n; return n; }
static std::string slurp(const fs::path& p) { std::ifstream f(p, std::ios::binary); std::stringstream ss; ss << f.rdbuf(); return ss.str(); }

int main(int argc, char** argv) {
    // ---- slots
    CHECK(slot_effect(1) == 0x800 && slot_spell(1) == 0x810 && slot_effect(3) == 0x802 && slot_spell(3) == 0x812);   // the historical three
    CHECK(slot_effect(16) == 0x80F && slot_spell(16) == 0x81F && slot_effect(17) == 0x1000 && slot_spell(17) == 0x1100 && slot_effect(64) == 0x102F && slot_spell(64) == 0x112F);
    CHECK(slot_effect(0) == 0 && slot_effect(65) == 0 && slot_spell(-1) == 0);
    for (int n = 1; n <= kSlotCount; ++n) CHECK(slot_from_effect(slot_effect(n)) == n && slot_from_spell(slot_spell(n)) == n && slot_effect(n) != slot_spell(n));
    CHECK(slot_from_effect(0x810) == 0 && slot_from_spell(0x800) == 0 && slot_from_effect(0x1030) == 0 && slot_from_effect(0x1010) == 33);

    // ---- OAR: typical file (4-space indent, LF, has conditions)
    const std::string typical =
        "{\n    \"name\": \"Pack\",\n    \"priority\": 5,\n    \"conditions\": [\n        {\n            \"condition\": \"IsEquippedType\",\n            \"Type\": {\n                \"value\": 1.0\n            }\n        }\n    ]\n}\n";
    { Patched a = oar_add_selector(typical, P, 0x800);
      CHECK(a.ok && a.changed && oar_find_selector(a.text, P) == 0x800 && count(a.text, P) == 1);
      CHECK(a.text.find("\"formID\": \"800\"") != std::string::npos && a.text.find("\"Active effects only\": false") != std::string::npos);
      Patched again = oar_add_selector(a.text, P, 0x800);                                   // idempotent
      CHECK(again.ok && !again.changed && again.text == a.text);
      Patched re = oar_add_selector(a.text, P, 0x801);                                      // re-assigned to another slot
      CHECK(re.ok && re.changed && oar_find_selector(re.text, P) == 0x801 && count(re.text, P) == 1 && !re.note.empty());
      Patched back = oar_remove_selector(a.text, P);                                        // exact round trip
      CHECK(back.ok && back.changed && back.text == typical);
      Patched none = oar_remove_selector(typical, P); CHECK(none.ok && !none.changed && none.text == typical); }

    // ---- OAR: shapes of real files
    { // empty array
      std::string s = "{\n    \"conditions\": []\n}"; Patched a = oar_add_selector(s, P, 0x801);
      CHECK(a.ok && oar_find_selector(a.text, P) == 0x801); Patched b = oar_remove_selector(a.text, P); CHECK(b.ok && oar_find_selector(b.text, P) == 0); }
    { // no conditions key, other keys present
      std::string s = "{\n    \"name\": \"x\",\n    \"priority\": 1\n}"; Patched a = oar_add_selector(s, P, 0x802);
      CHECK(a.ok && a.changed && oar_find_selector(a.text, P) == 0x802 && a.text.find("\"name\": \"x\"") != std::string::npos); }
    { // empty object
      Patched a = oar_add_selector("{}", P, 0x803); CHECK(a.ok && oar_find_selector(a.text, P) == 0x803); }
    { // CRLF is preserved everywhere
      std::string s = "{\r\n    \"conditions\": [\r\n        {\r\n            \"condition\": \"X\"\r\n        }\r\n    ]\r\n}\r\n"; Patched a = oar_add_selector(s, P, 0x800);
      bool lone = false; for (size_t i = 0; i < a.text.size(); ++i) if (a.text[i] == '\n' && (i == 0 || a.text[i - 1] != '\r')) lone = true;
      CHECK(a.ok && !lone && oar_remove_selector(a.text, P).text == s); }
    { // tabs
      std::string s = "{\n\t\"conditions\": [\n\t\t{\n\t\t\t\"condition\": \"X\"\n\t\t}\n\t]\n}"; Patched a = oar_add_selector(s, P, 0x800);
      CHECK(a.ok && a.text.find("\n\t\t{\n\t\t\t\"condition\": \"HasMagicEffect\"") != std::string::npos && oar_remove_selector(a.text, P).text == s); }
    { // minified
      std::string s = "{\"name\":\"m\",\"conditions\":[{\"condition\":\"X\"},{\"condition\":\"Y\"}]}"; Patched a = oar_add_selector(s, P, 0x800);
      CHECK(a.ok && oar_find_selector(a.text, P) == 0x800 && a.text.find("{\"condition\":\"Y\"}") != std::string::npos);
      Patched b = oar_remove_selector(a.text, P); CHECK(b.ok && oar_find_selector(b.text, P) == 0); }
    { // UTF-8 BOM kept
      std::string s = "\xEF\xBB\xBF{\"conditions\":[]}"; Patched a = oar_add_selector(s, P, 0x800); CHECK(a.ok && a.text.compare(0, 3, "\xEF\xBB\xBF") == 0 && oar_find_selector(a.text, P) == 0x800); }
    { // the word "conditions" elsewhere (as a value, or nested) must not be taken for the key
      std::string s = "{\"name\":\"conditions\",\"x\":{\"conditions\":[{\"condition\":\"N\"}]},\"conditions\":[{\"condition\":\"Y\"}]}";
      Patched a = oar_add_selector(s, P, 0x800);
      CHECK(a.ok && a.text.find("{\"condition\":\"Y\"},") != std::string::npos && count(a.text, "\"conditions\"") == 3 && a.text.find("\"conditions\":[{\"condition\":\"N\"}]") != std::string::npos); }
    { // strings with braces/brackets/quotes inside must not confuse the scanner
      std::string s = "{\"name\":\"a ] } { [ \\\" b\",\"conditions\":[{\"condition\":\"X\",\"note\":\"]}\"}]}"; Patched a = oar_add_selector(s, P, 0x800);
      CHECK(a.ok && oar_find_selector(a.text, P) == 0x800 && oar_remove_selector(a.text, P).text == s); }
    { // the pack's own HasMagicEffect (another plugin) is never touched
      std::string s = "{\"conditions\":[{\"condition\":\"HasMagicEffect\",\"Magic effect\":{\"pluginName\":\"Other.esp\",\"formID\":\"800\"}}]}";
      Patched a = oar_add_selector(s, P, 0x801);
      CHECK(a.ok && oar_find_selector(a.text, P) == 0x801 && count(a.text, "Other.esp") == 1 && oar_remove_selector(a.text, P).text == s); }
    { // a selector for our plugin nested inside an OR group is not "ours": we add one at the top level
      std::string s = "{\"conditions\":[{\"condition\":\"OR\",\"Conditions\":[{\"condition\":\"HasMagicEffect\",\"Magic effect\":{\"pluginName\":\"AnimStanceLE.esp\",\"formID\":\"800\"}}]}]}";
      CHECK(oar_find_selector(s, P) == 0); Patched a = oar_add_selector(s, P, 0x801); CHECK(a.ok && oar_find_selector(a.text, P) == 0x801 && count(a.text, P) == 2); }
    { // plugin name comparison ignores case; formID may be written 0x...
      std::string s = "{\"conditions\":[{\"condition\":\"hasmagiceffect\",\"Magic effect\":{\"pluginName\":\"animstancele.ESP\",\"formID\":\"0x00000801\"}}]}";
      CHECK(oar_find_selector(s, P) == 0x801); }
    { // refusals
      CHECK(!oar_add_selector("not json", P, 0x800).ok && !oar_add_selector("[1,2]", P, 0x800).ok);
      CHECK(!oar_add_selector("{\"conditions\": 5}", P, 0x800).ok);
      CHECK(!oar_add_selector("{}", "bad\"name.esp", 0x800).ok && !oar_add_selector("{}", "", 0x800).ok);
      Patched r = oar_add_selector("not json", P, 0x800); CHECK(r.text == "not json" && !r.note.empty()); }

    // ---- OAR: weapon type of the pack
    { std::string s = "{\"conditions\":[{\"condition\":\"IsEquippedType\",\"Type\":{\"value\":5.0},\"Left hand\":false}]}"; CHECK(oar_right_hand_type(s) == 5); }
    { std::string s = "{\"conditions\":[{\"condition\":\"IsEquippedType\",\"Type\":{\"value\":9.0},\"Left hand\":true},{\"condition\":\"IsEquippedType\",\"Type\":{\"value\":2.0}}]}"; CHECK(oar_right_hand_type(s) == 2); }
    { std::string s = "{\"conditions\":[{\"condition\":\"OR\",\"Conditions\":[{\"condition\":\"IsEquippedType\",\"Type\":{\"value\":0.0}}]}]}"; CHECK(oar_right_hand_type(s) == 0); }
    { std::string s = "{\"conditions\":[{\"condition\":\"IsActorBase\"}]}"; CHECK(oar_right_hand_type(s) == -1); }

    // ---- DAR
    { std::string d = "IsEquippedRightType(0) AND\nIsInFaction(\"Skyrim.esm\"|0x1234)\n";
      Patched a = dar_add_selector(d, P, 0x801);
      CHECK(a.ok && a.changed && a.text == "HasMagicEffect(\"AnimStanceLE.esp\"|0x801) AND\n" + d && dar_find_selector(a.text, P) == 0x801);
      Patched again = dar_add_selector(a.text, P, 0x801); CHECK(again.ok && !again.changed);
      Patched re = dar_add_selector(a.text, P, 0x802); CHECK(re.ok && dar_find_selector(re.text, P) == 0x802 && count(re.text, "HasMagicEffect") == 1);
      CHECK(dar_remove_selector(a.text, P).text == d); }
    { Patched a = dar_add_selector("", P, 0x800); CHECK(a.ok && a.text == "HasMagicEffect(\"AnimStanceLE.esp\"|0x800)\n"); CHECK(dar_remove_selector(a.text, P).text.empty()); }
    { Patched a = dar_add_selector("; only a comment\n", P, 0x800); CHECK(a.ok && a.text.find("0x800)\n") != std::string::npos && a.text.find(" AND") == std::string::npos); }
    { std::string d = "IsEquippedRightType(1)\r\n"; Patched a = dar_add_selector(d, P, 0x800); CHECK(a.ok && a.text.find("\r\n") != std::string::npos && a.text.find("0x800) AND\r\n") != std::string::npos && dar_remove_selector(a.text, P).text == d); }
    { std::string d = "\xEF\xBB\xBFIsEquippedRightType(1)\n"; Patched a = dar_add_selector(d, P, 0x800); CHECK(a.ok && a.text.compare(0, 3, "\xEF\xBB\xBF") == 0 && a.text.compare(3, 14, "HasMagicEffect") == 0); }
    { Patched a = dar_add_selector("IsEquippedRightType(1) OR IsEquippedRightType(2)\n", P, 0x800); CHECK(!a.ok && !a.note.empty() && a.text == "IsEquippedRightType(1) OR IsEquippedRightType(2)\n"); }
    { Patched a = dar_add_selector("; this OR that\nIsEquippedRightType(1)\n", P, 0x800); CHECK(a.ok); }          // "OR" in a comment is not an operator
    { Patched a = dar_add_selector("HasMagicEffect(\"Other.esp\"|0x801) AND\n", P, 0x801); CHECK(a.ok && count(a.text, "Other.esp") == 1 && dar_find_selector(a.text, P) == 0x801); }
    { std::string inl = "IsEquippedRightType(1) AND HasMagicEffect( \"animstancele.esp\" | 0x00000801 ) AND IsActorBase(\"a\"|0x1)\n";
      CHECK(dar_find_selector(inl, P) == 0x801); Patched r = dar_remove_selector(inl, P); CHECK(r.ok && r.changed && dar_find_selector(r.text, P) == 0 && r.text.find("IsActorBase") != std::string::npos); }
    CHECK(dar_right_hand_type("IsEquippedRightType(7) AND X()\n") == 7 && dar_right_hand_type("X()\n") == -1 && dar_right_hand_type("isequippedrighttype ( 4 )") == 4);
    CHECK(!dar_add_selector("X()", "bad\"", 0x800).ok);

    // ---- the real packs you validated in game: strip our condition and put it back, byte for byte
    fs::path root = argc > 1 ? fs::path(argv[1]) : fs::path("Data/meshes/actors/character/animations/OpenAnimationReplacer");
    int files = 0, exact = 0;
    if (fs::exists(root)) for (auto& e : fs::recursive_directory_iterator(root)) {
        if (!e.is_regular_file() || e.path().filename() != "config.json") continue;
        std::string orig = slurp(e.path());
        uint32_t eff = oar_find_selector(orig, P);
        if (!eff) continue;
        ++files;
        Patched stripped = oar_remove_selector(orig, P);
        bool good = stripped.ok && stripped.changed && oar_find_selector(stripped.text, P) == 0;
        Patched put = oar_add_selector(stripped.text, P, eff);
        good = good && put.ok && put.text == orig;
        if (good) ++exact; else std::printf("  round trip differs: %s\n", e.path().string().c_str());
    }
    std::printf("real configs checked: %d, byte-exact round trips: %d\n", files, exact);
    CHECK(files == 0 || files == exact);

    std::printf("%d checks, %d failed\n", checks, fails);
    return fails ? 1 : 0;
}
