#include "../src/core.h"
#include <cstdio>
using namespace as;
static int fails = 0, checks = 0;
#define CHECK(c) do { ++checks; if (!(c)) { ++fails; std::printf("FAIL line %d: %s\n", __LINE__, #c); } } while (0)

static const char* kIni =
    "; comment\n[General]\nPlugin=AnimStanceLE.esp\nHotkey=0x40\n\n"
    "[Category.Unarmed]\nLabel=Unarmed\n"
    "Style3=Brawler (For Honor)|0x811\nStyle1=Default (MCO)|0\nStyle2=Unarmed Moveset|0x810\n"
    "[Category.Dagger]\nStyle1=Only one|0\n"                         // single-style categories are kept
    "[Category.Bow]\nStyle1=A|0x900\nStyle2=B|0x900\n"               // repeated selector -> ignored
    "[Category.OneHandSword]\nLabel=Sword\nStyle1=Base|0\nStyle2=Pad\xC3\xA3o|2080\n";

int main() {
    // ---- parser
    Config c; std::string err; std::vector<std::string> warn;
    CHECK(parse_config(kIni, c, err, &warn));
    CHECK(c.plugin == "AnimStanceLE.esp" && c.hotkeyScan == 0x40);
    CHECK(c.categories.size() == 4);                                  // Unarmed + Dagger + Bow + OneHandSword
    CHECK(c.categories[0].id == "Unarmed" && c.categories[0].styles.size() == 3);
    CHECK(c.categories[0].styles[0].name == "Default (MCO)" && c.categories[0].styles[0].selectorLocal == 0);   // sorted by StyleN
    CHECK(c.categories[0].styles[1].selectorLocal == 0x810 && c.categories[0].styles[2].selectorLocal == 0x811);
    CHECK(c.categories[3].label == "Sword" && c.categories[3].styles[1].selectorLocal == 2080);                // decimal ok
    CHECK(warn.size() == 1);                                           // Bow: repeated selector dropped, 1 style kept
    CHECK(find_category(c, "unarmed") == 0 && find_category(c, "Bow") == 2);
    { Config d; std::string e; CHECK(!parse_config("[General]\nPlugin=x.esp\n", d, e) && !e.empty()); }
    { Config d; std::string e; std::vector<std::string> w;
      CHECK(parse_config("[Category.A]\nStyle1=ok|0\nStyle2=ok2|0x800\nStyleX=bad|1\nStyle3=nobar\nStyle4=|5\nStyle5=big|0x1000000\n", d, e, &w));
      CHECK(d.categories[0].styles.size() == 2 && w.size() == 4); }
    { Config d; std::string e; CHECK(parse_config("[Category.A]\r\nStyle1=a|0\r\nStyle2=b|0x10\r\n", d, e) && d.categories[0].styles[1].selectorLocal == 0x10); } // CRLF

    // ---- fragments (AnimStance.d/*.ini)
    { const char* base = "[General]\nPlugin=AnimStanceLE.esp\n[Category.Unarmed]\nLabel=Unarmed\nStyle1=Default|0\nStyle2=A|0x810\n";
      std::vector<std::string> w; Config d; std::string e;
      // adds a style to an existing category; the default is not duplicated; a new category arrives with its own default
      CHECK(load_config(base, { "[Category.Unarmed]\nStyle9=B|0x812\n[Category.Dagger]\nLabel=Dagger\nStyle0=Default|0\nStyle4=C|0x813\n" }, d, e, &w));
      CHECK(d.categories.size() == 2 && d.categories[0].styles.size() == 3 && d.categories[0].styles[2].name == "B" && d.categories[0].styles[0].selectorLocal == 0);
      CHECK(d.categories[1].id == "Dagger" && d.categories[1].label == "Dagger" && d.categories[1].styles.size() == 2 && w.empty());
      // a second fragment for the same new category adds its own default: still one default, order kept
      CHECK(load_config(base, { "[Category.Dagger]\nStyle0=Default|0\nStyle4=C|0x813\n", "[Category.Dagger]\nStyle0=Default again|0\nStyle5=D|0x814\n" }, d, e, &w));
      CHECK(d.categories[1].styles.size() == 3 && d.categories[1].styles[0].name == "Default" && d.categories[1].styles[2].name == "D");
      // a selector already used anywhere is refused, whatever the category
      w.clear(); CHECK(load_config(base, { "[Category.Dagger]\nStyle0=Default|0\nStyle1=X|0x810\nStyle2=Y|0x815\n" }, d, e, &w));
      CHECK(d.categories.size() == 2 && d.categories[1].styles.size() == 2 && d.categories[1].styles[1].name == "Y" && !w.empty());
      // [General] in a fragment must not override the base; a broken fragment line only warns
      w.clear(); CHECK(load_config(base, { "[General]\nPlugin=Evil.esp\n[Category.Unarmed]\nnonsense\nStyle3=Z|0x816\n" }, d, e, &w));
      CHECK(d.plugin == "AnimStanceLE.esp" && d.categories[0].styles.size() == 3 && !w.empty());
      // a fragment with 1 style creates a usable category (for AA/Bow packs)
      CHECK(load_config(base, { "[Category.Bow]\nStyle1=Only|0x817\n" }, d, e) && d.categories.size() == 2);
      // order of fragments decides the order of styles
      CHECK(load_config(base, { "[Category.Unarmed]\nStyle1=F1|0x820\n", "[Category.Unarmed]\nStyle1=F2|0x821\n" }, d, e) && d.categories[0].styles[2].name == "F1" && d.categories[0].styles[3].name == "F2"); }

    { Config d; std::string e; std::vector<std::string> w;   // the same selector in two categories is refused
      CHECK(load_config("[Category.A]\nStyle1=a|0\nStyle2=b|0x810\n[Category.B]\nStyle1=c|0\nStyle2=d|2064\n", {}, d, e, &w) && d.categories.size() == 2 && d.categories[1].styles.size() == 1 && !w.empty()); }

    // ---- weapon type -> category
    CHECK(std::string(category_for_weapon_type(0)) == "Unarmed" && std::string(category_for_weapon_type(-1)) == "Unarmed");
    CHECK(std::string(category_for_weapon_type(1)) == "OneHandSword" && std::string(category_for_weapon_type(11)) == "OneHandSword");
    CHECK(std::string(category_for_weapon_type(7)) == "Bow" && std::string(category_for_weapon_type(17)) == "Bow");
    CHECK(std::string(category_for_weapon_type(9)) == "Crossbow" && std::string(category_for_weapon_type(6)) == "TwoHandAxe");
    CHECK(std::string(category_for_weapon_type(kHandHoldsOther)).empty());

    // ---- OAR / DAR weapon numbers are their own enums, not the game's weapon type
    CHECK(std::string(category_for_oar_type(0)) == "Unarmed" && std::string(category_for_oar_type(1)) == "OneHandSword" && std::string(category_for_oar_type(5)) == "TwoHandSword");
    CHECK(std::string(category_for_oar_type(6)) == "TwoHandAxe" && std::string(category_for_oar_type(10)) == "TwoHandWarhammer");   // battleaxe and warhammer are separated
    CHECK(std::string(category_for_equipped(1, LeftHandKind::Empty, WeaponKeywordKind::None, WeaponKeywordKind::None)) == "OneHandSword");
    CHECK(std::string(category_for_equipped(1, LeftHandKind::Weapon, WeaponKeywordKind::None, WeaponKeywordKind::None)) == "DualSword");
    CHECK(std::string(category_for_equipped(1, LeftHandKind::Shield, WeaponKeywordKind::None, WeaponKeywordKind::None)) == "SwordShield");
    CHECK(std::string(category_for_equipped(1, LeftHandKind::Magic, WeaponKeywordKind::None, WeaponKeywordKind::None)) == "SwordMagic");
    CHECK(std::string(category_for_equipped(6, LeftHandKind::Empty, WeaponKeywordKind::Warhammer, WeaponKeywordKind::None)) == "TwoHandWarhammer");
    CHECK(std::string(category_for_equipped(1, LeftHandKind::Empty, WeaponKeywordKind::Rapier, WeaponKeywordKind::None)) == "AARapier");
    CHECK(std::string(category_for_equipped(1, LeftHandKind::Weapon, WeaponKeywordKind::Rapier, WeaponKeywordKind::Rapier)) == "AADualRapier");
    CHECK(std::string(category_for_equipped(5, LeftHandKind::Empty, WeaponKeywordKind::Pike, WeaponKeywordKind::None)) == "AAPike");
    CHECK(std::string(category_for_equipped(6, LeftHandKind::Empty, WeaponKeywordKind::Halberd, WeaponKeywordKind::None)) == "AAHalberd");
    CHECK(std::string(category_for_equipped(2, LeftHandKind::Weapon, WeaponKeywordKind::Claw, WeaponKeywordKind::Claw)) == "AAClaw");
    CHECK(std::string(category_for_oar_type(7)) == "Bow" && std::string(category_for_oar_type(9)) == "Crossbow");
    for (int v : {-1, 11, 12, 13, 14, 15, 16, 17, 18, 19, 99}) CHECK(std::string(category_for_oar_type(v)).empty());          // shield, spells, torch: not a right-hand weapon
    CHECK(std::string(category_for_weapon_type(10)) == "Unarmed");                  // the GAME enum folds 10 back to 0: the two tables must never be mixed
    CHECK(std::string(category_for_dar_type(3)) == "OneHandAxe" && std::string(category_for_dar_type(8)) == "Staff" && std::string(category_for_dar_type(9)).empty() && std::string(category_for_dar_type(-1)).empty());

    // ---- switch planning, every present-combination of the 3-style category
    const Category& u = c.categories[0];                 // styles: default, sel 0x810, sel 0x811
    auto ops = [&](int t, bool p0, bool p1, bool p2) { return plan_switch(u, t, {p0, p1, p2}); };
    CHECK(ops(0, false, false, false).empty());                                      // already default
    { auto o = ops(1, false, false, false); CHECK(o.size() == 1 && o[0].kind == OpKind::Add && o[0].selectorLocal == 0x810); }
    { auto o = ops(1, false, true, false); CHECK(o.empty()); }                      // already active
    { auto o = ops(2, false, true, false); CHECK(o.size() == 2 && o[0].kind == OpKind::Remove && o[0].selectorLocal == 0x810 && o[1].kind == OpKind::Add && o[1].selectorLocal == 0x811); }
    { auto o = ops(0, false, true, false); CHECK(o.size() == 1 && o[0].kind == OpKind::Remove && o[0].selectorLocal == 0x810); }   // back to default
    { auto o = ops(0, false, true, true);  CHECK(o.size() == 2 && o[0].kind == OpKind::Remove && o[1].kind == OpKind::Remove); }   // repairs an inconsistent state
    { auto o = ops(1, false, true, true);  CHECK(o.size() == 1 && o[0].kind == OpKind::Remove && o[0].selectorLocal == 0x811); }   // keeps the target, drops the stray
    CHECK(plan_switch(u, 9, {false, false, false}).empty() && plan_switch(u, -1, {}).empty());
    // exhaustive: after applying the plan exactly the target selector is present
    for (int t = 0; t < 3; ++t) for (int m = 0; m < 8; ++m) {
        std::vector<bool> p = {bool(m & 1), bool(m & 2), bool(m & 4)}; p[0] = false;     // default has no selector
        std::vector<bool> q = p;
        for (auto& op : plan_switch(u, t, p))
            for (int i = 0; i < 3; ++i) if (u.styles[i].selectorLocal == op.selectorLocal) q[i] = (op.kind == OpKind::Add);
        for (int i = 0; i < 3; ++i) CHECK(q[i] == (i == t && u.styles[i].selectorLocal != 0));
    }
    // ---- detect_current
    CHECK(detect_current(u, {false, false, false}) == 0 && detect_current(u, {false, true, false}) == 1 && detect_current(u, {false, false, true}) == 2);
    CHECK(detect_current(u, {false, true, true}) == 1);                               // first wins, apply() will repair

    // ---- layout: inside the screen, rows inside their lists, no overlap, hit-test round trip
    for (float h : {720.f, 1080.f, 1440.f}) {
        float w = h * 16.f / 9.f;
        Layout l = make_layout(w, h, 3, 5);
        CHECK(l.panel.x >= 0 && l.panel.y >= 0 && l.panel.x + l.panel.w <= w && l.panel.y + l.panel.h <= h);
        CHECK(l.catRows.size() == 3 && l.styleRows.size() == 5);
        for (auto& r : l.styleRows) CHECK(r.x >= l.styleList.x && r.x + r.w <= l.styleList.x + l.styleList.w + .01f && r.y + r.h <= l.footer.y);
        for (size_t i = 1; i < l.styleRows.size(); ++i) CHECK(l.styleRows[i].y >= l.styleRows[i - 1].y + l.styleRows[i - 1].h);
        for (size_t i = 0; i < l.styleRows.size(); ++i) {
            Hit hh = hit_test(l, l.styleRows[i].x + 3, l.styleRows[i].y + 3); CHECK(hh.kind == HitKind::Style && hh.index == (int)i); }
        for (size_t i = 0; i < l.catRows.size(); ++i) {
            Hit hh = hit_test(l, l.catRows[i].x + 3, l.catRows[i].y + 3); CHECK(hh.kind == HitKind::Category && hh.index == (int)i); }
        CHECK(hit_test(l, l.closeBtn.x + 2, l.closeBtn.y + 2).kind == HitKind::Close);
        CHECK(hit_test(l, 1, 1).kind == HitKind::None);
        CHECK(!l.closeBtn.contains(l.panel.x - 5, l.panel.y));
    }
    { Layout l = make_layout(1920, 1080, 20, 20); CHECK((int)l.catRows.size() == kMaxRows && (int)l.styleRows.size() == kMaxRows); }
    { Layout l = make_layout(640, 360, 3, 3); CHECK(l.scale >= 0.6f); }               // tiny screens are clamped
    { Layout a = make_layout(1920, 1080, 3, 2, 5), b = make_layout(1920, 1080, 3, 5, 5);
      CHECK(a.panel.h == b.panel.h && a.styleRows.size() == 2 && b.styleRows.size() == 5);                // no jumping between categories
      Layout small = make_layout(1920, 1080, 2, 2), big = make_layout(1920, 1080, 8, 8);
      CHECK(small.panel.h < big.panel.h && big.panel.y >= 0 && big.panel.y + big.panel.h <= 1080); }

    // ---- navigation
    { Nav n; std::vector<int> cnt = {3, 2};
      CHECK(apply_key(n, Key::Down, cnt).kind == ActionKind::None && n.style == 1 && n.focusCol == 1);
      apply_key(n, Key::Down, cnt); apply_key(n, Key::Down, cnt); CHECK(n.style == 2);          // clamps at the end
      apply_key(n, Key::Up, cnt); apply_key(n, Key::Up, cnt); apply_key(n, Key::Up, cnt); CHECK(n.style == 0);
      apply_key(n, Key::Down, cnt); Action a = apply_key(n, Key::Enter, cnt); CHECK(a.kind == ActionKind::Apply && a.cat == 0 && a.style == 1);
      apply_key(n, Key::Left, cnt); CHECK(n.focusCol == 0);                                       // Left switches focus to WEAPON column
      apply_key(n, Key::Down, cnt); CHECK(n.cat == 1 && n.style == 0);                            // Down in WEAPON column switches category
      apply_key(n, Key::Down, cnt); CHECK(n.cat == 1);
      apply_key(n, Key::Right, cnt); CHECK(n.focusCol == 1);                                      // Right switches focus back to STYLE column
      apply_key(n, Key::Down, cnt); apply_key(n, Key::Down, cnt); CHECK(n.style == 1);            // category 1 has 2 styles
      CHECK(apply_key(n, Key::Escape, cnt).kind == ActionKind::Close);
      Nav bad{9, 9}; apply_key(bad, Key::Up, cnt); CHECK(bad.cat == 1 && bad.style <= 1);          // out-of-range state is repaired
      Nav z; CHECK(apply_key(z, Key::Escape, {}).kind == ActionKind::Close && apply_key(z, Key::Enter, {}).kind == ActionKind::None); }
    { Key k; CHECK(key_from_dik(200, k) && k == Key::Up && key_from_dik(28, k) && k == Key::Enter && key_from_dik(1, k) && k == Key::Escape && !key_from_dik(30, k));
      CHECK(key_from_pad(0x1000, k) && k == Key::Enter && key_from_pad(0x2000, k) && k == Key::Escape && key_from_pad(0x0100, k) && k == Key::Left && !key_from_pad(0x4000, k)); }

    // ---- text
    { auto v = utf8_to_latin1("Pad\xC3\xA3o"); CHECK(v.size() == 5 && v[3] == 0xE3);                  // "ã" -> 0xE3
      auto w = utf8_to_latin1("a\xE2\x82\xAC" "b"); CHECK(w.size() == 3 && w[1] == '?');              // euro sign -> '?'
      auto x = utf8_to_latin1("\xC3"); CHECK(x.size() == 1 && x[0] == '?'); }                         // truncated sequence
    CHECK(trim("  a b \t\r\n") == "a b");

    std::printf("%d checks, %d failed\n", checks, fails);
    return fails ? 1 : 0;
}
