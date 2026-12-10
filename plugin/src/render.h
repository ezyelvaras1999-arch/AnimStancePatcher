// D3D9 panel renderer. The font atlas is built with GDI, one draw call per frame, state saved/restored with a state block.
#pragma once
#include "core.h"
#include <string>
#include <vector>

struct IDirect3DDevice9;

namespace ui {

enum class StatusKind { Info, Ok, Error, Pending };

struct Model {
    const as::Config*  cfg = nullptr;
    as::Nav            nav;
    as::Hit            hover;
    int                equippedCat = -1;      // category of the weapon in hand, -1 if none of the configured ones
    std::vector<int>   current;               // active style per category
    bool               pluginLoaded = true, nativesOk = true;
    std::string        status;
    StatusKind         statusKind = StatusKind::Info;
    float              pointerX = -1, pointerY = -1;
    bool               drawPointer = false;
};

// Draws the whole panel. Returns false if the device could not be used (the caller closes the menu).
bool draw(IDirect3DDevice9* dev, int width, int height, const Model& m, const as::Layout& layout);
void release();
const char* last_error();   // why the last draw() returned false

} // namespace ui
