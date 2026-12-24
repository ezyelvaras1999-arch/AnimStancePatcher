// D3D9 panel renderer. The font atlas is built with GDI, one draw call per frame, state saved/restored with a state block.
#pragma once
#include "core.h"
#include <string>
#include <vector>

struct IDirect3DDevice9;
struct IDirect3DTexture9;

namespace ui {

enum class StatusKind { Info, Ok, Error, Pending };
enum class QuickOverlayKind { None = 0, Showcase = 1, QuickBar = 2, QuickWheel = 3 };

struct Model {
    const as::Config*  cfg = nullptr;
    as::Nav            nav;
    as::Hit            hover;
    int                equippedCat = -1;      // category of the weapon in hand, -1 if none of the configured ones
    std::vector<int>   current;               // active style per category
    bool               pluginLoaded = true, nativesOk = true;
    int                activeTab = 0;         // 0 = Main (Classes/Packs), 1 = Settings
    bool               capturingQuickKey = false;
    bool               capturingModKey = false;
    std::string        status;
    StatusKind         statusKind = StatusKind::Info;
    float              pointerX = -1, pointerY = -1;
    bool               drawPointer = false;
};

struct QuickModel {
    QuickOverlayKind         kind = QuickOverlayKind::None;
    std::string              catId;
    std::string              catLabel;
    std::string              weaponName;
    IDirect3DTexture9*       previewTex = nullptr;
    std::vector<as::Style>   styles;
    int                      activeStyle = 0;
    int                      selectedIndex = 0;
    int                      scroll = 0;
    int                      textScale = 100;
    int                      weaponScale = 100;
    int                      weaponOffX = 0;
    int                      weaponOffY = 0;
    int                      listOffX = 0;
    int                      listOffY = 0;
    bool                     usingGamepad = false;
    bool                     specificWeaponLocked = false;
    bool                     editing = false;
    int                      editTarget = 0;  // 0 = Weapon, 1 = List
    std::string              toastTitle;
    std::string              toastSub;
    float                    pointerX = -1.f, pointerY = -1.f;
    bool                     drawPointer = false;
};

// Shared geometry helpers for QuickBar / QuickWheel hit-testing
int quick_bar_visible_rows(int totalStyles);
as::Rect quick_bar_panel_rect(int width, int height, int totalStyles);
int quick_bar_hit_test(int width, int height, int totalStyles, int scroll, float px, float py);
int showcase_hit_test(int width, int height, int totalStyles, int scroll, float px, float py,
                      int textScale = 100, int listOffX = 0, int listOffY = 0);
int quick_wheel_hit_test(int width, int height, int totalStyles, float px, float py);

// Draws the whole panel. Returns false if the device could not be used (the caller closes the menu).
bool draw(IDirect3DDevice9* dev, int width, int height, const Model& m, const as::Layout& layout);
bool draw_quick(IDirect3DDevice9* dev, int width, int height, const QuickModel& qm);
void release();
const char* last_error();   // why the last draw() returned false

} // namespace ui
