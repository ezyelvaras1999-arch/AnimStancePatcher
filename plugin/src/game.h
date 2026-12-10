// Everything that touches Skyrim LE 1.9.32.0 memory lives here.
#pragma once
#include "core.h"
#include <string>
#include <vector>

namespace game {

struct Snapshot {
    int  weaponType = -1;                    // TESObjectWEAP type, 0 = empty hand, as::kHandHoldsOther, -1 = unknown
    bool nativesOk = false;                  // function signatures matched this executable
    bool pluginLoaded = false;               // the selector plugin is in the load order
    std::vector<std::vector<bool>> present;  // [category][style]: the style's selector is on the player
    uint32_t seq = 0;
};
enum class Status { None, Pending, Applied, Failed };
struct Result { Status status = Status::None; int cat = -1, style = -1; uint32_t seq = 0; };

void set_task_interface(void* skseTaskInterface);
// After the data is loaded: verifies the native signatures, finds the plugin index. Config must outlive the game layer.
void init(const as::Config* cfg);
Snapshot snapshot();
Result   last_result();

// Both run on the game thread (SKSE task) and are safe to call from any thread.
void request_refresh(bool verify = false);
void request_switch(int cat, int style);

bool readable(const void* p, unsigned n);

} // namespace game
