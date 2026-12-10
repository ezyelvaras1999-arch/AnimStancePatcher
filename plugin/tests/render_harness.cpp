// Draws the panel through the real render.cpp using the fake device and dumps the vertices for tests/preview.py.
#include "../src/render.h"
#include "../src/core.h"
#include <cstdio>
#include <cstdarg>
#include <cstdlib>
#include <string>
void aslog(const char* f, ...) { va_list a; va_start(a, f); std::vprintf(f, a); va_end(a); std::printf("\n"); }
extern const char* g_name;
#include "../src/render.cpp"
static void scenario(const char* out, int w, int h, const as::Config& cfg, ui::Model m) {
    IDirect3DDevice9 dev;
    m.cfg = &cfg;
    as::Layout L = as::make_layout((float)w, (float)h, (int)cfg.categories.size(), (int)cfg.categories[m.nav.cat].styles.size(), 3);
    bool ok = ui::draw(&dev, w, h, m, L);
    FILE* f = std::fopen(out, "w");
    std::fprintf(f, "%d %d\n", w, h);
    for (size_t i = 0; i < dev.colors.size(); ++i) std::fprintf(f, "%.2f %.2f %.4f %.4f %u\n", dev.dump[i * 4], dev.dump[i * 4 + 1], dev.dump[i * 4 + 2], dev.dump[i * 4 + 3], dev.colors[i]);
    std::fclose(f);
    std::printf("%s: ok=%d vertices=%zu draws=%d begin/end=%d/%d stateblocks=%d\n", out, ok, dev.colors.size(), dev.draws, dev.begins, dev.ends, dev.stateBlocks);
    if (!ok || dev.draws != 1 || dev.begins != 1 || dev.ends != 1 || dev.colors.size() % 3 != 0) std::exit(1);
}
static void behaviour(const as::Config& cfg) {
    ui::Model m; m.cfg = &cfg; m.current = {0, 0, 0}; m.nav = {0, 0};
    as::Layout L = as::make_layout(1920, 1080, (int)cfg.categories.size(), 3, 3);
    int bad = 0;
    auto expect = [&](bool c, const char* what) { if (!c) { std::printf("BEHAVIOUR FAIL: %s\n", what); ++bad; } };
    { IDirect3DDevice9 d; d.inScene = true;                       // the host calls us inside its own scene (the case seen in the game log)
      bool ok = ui::draw(&d, 1920, 1080, m, L);
      expect(ok && d.draws == 1 && d.ends == 0 && d.inScene && d.applies == 1, "draws inside an existing scene and leaves it open"); }
    { IDirect3DDevice9 d;                                          // outside a scene: begin and end our own
      bool ok = ui::draw(&d, 1920, 1080, m, L);
      expect(ok && d.draws == 1 && d.begins == 1 && d.ends == 1 && !d.inScene && d.applies == 1, "begins and ends its own scene"); }
    { IDirect3DDevice9 d; d.failStateBlock = true;
      expect(!ui::draw(&d, 1920, 1080, m, L) && std::string(ui::last_error()).find("CreateStateBlock") != std::string::npos && d.draws == 0, "reports a CreateStateBlock failure"); }
    { IDirect3DDevice9 d; d.failDraw = true;
      expect(!ui::draw(&d, 1920, 1080, m, L) && std::string(ui::last_error()).find("DrawPrimitiveUP") != std::string::npos, "reports a draw failure");
      expect(d.applies == 1 && d.ends == 1, "restores the game's state and closes its scene after a failed draw"); }
    std::printf("behaviour checks: %s\n", bad ? "FAILED" : "ok");
    if (bad) std::exit(1);
}
int main() {
    as::Config cfg; std::string err;
    const char* ini = "[Category.Unarmed]\nLabel=Unarmed\nStyle1=Default (MCO)|0\nStyle2=Unarmed Moveset|0x810\nStyle3=Brawler (For Honor)|0x811\n"
                      "[Category.OneHandSword]\nLabel=One-handed sword\nStyle1=Default (MCO)|0\nStyle2=A very long style name that cannot possibly fit inside the row of the panel|0x820\n"
                      "[Category.Bow]\nLabel=Bow\nStyle1=Base|0\nStyle2=Padr\xC3\xA3o \xE2\x80\x94 a\xC3\xA7\xC3\xA3o|0x830\n";
    if (!as::parse_config(ini, cfg, err)) { std::printf("config error %s\n", err.c_str()); return 1; }
    ui::Model m; m.current = { 0, 0, 0 }; m.equippedCat = 0; m.nav = { 0, 0 };
    m.status = ""; m.statusKind = ui::StatusKind::Info;
    behaviour(cfg);
    scenario("/tmp/prev_default.txt", 1920, 1080, cfg, m);
    m.current = { 1, 0, 0 }; m.nav = { 0, 1 }; m.hover = { as::HitKind::Style, 2 }; m.status = "Applied: Unarmed Moveset"; m.statusKind = ui::StatusKind::Ok; m.drawPointer = true; m.pointerX = 1100; m.pointerY = 640;
    scenario("/tmp/prev_applied.txt", 1920, 1080, cfg, m);
    m.nav = { 1, 1 }; m.current = { 1, 1, 0 }; m.equippedCat = 1; m.hover = {}; m.status = "Applying: A very long style name ..."; m.statusKind = ui::StatusKind::Pending; m.drawPointer = false;
    scenario("/tmp/prev_long.txt", 1280, 720, cfg, m);
    m.nav = { 2, 1 }; m.current = { 0, 0, 0 }; m.pluginLoaded = false; m.equippedCat = -1;
    scenario("/tmp/prev_noplugin.txt", 1920, 1080, cfg, m);
    m.pluginLoaded = true; m.nativesOk = false;
    scenario("/tmp/prev_nonatives.txt", 1920, 1080, cfg, m);
    return 0;
}
