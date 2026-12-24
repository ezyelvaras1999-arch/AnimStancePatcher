// Everything that touches Skyrim LE 1.9.32.0 memory lives here.
#pragma once
#include "core.h"
#include <string>
#include <vector>

namespace game {

struct Snapshot {
    int  weaponType = -1;                    // TESObjectWEAP type, 0 = empty hand, as::kHandHoldsOther, -1 = unknown
    as::LeftHandKind leftHand = as::LeftHandKind::Empty;
    as::WeaponKeywordKind rightKeyword = as::WeaponKeywordKind::None;
    as::WeaponKeywordKind leftKeyword  = as::WeaponKeywordKind::None;
    uint32_t weaponFormId = 0;
    std::string weaponName;
    bool nativesOk = false;                  // function signatures matched this executable
    bool pluginLoaded = false;               // the selector plugin is in the load order
    std::vector<std::vector<bool>> present;  // [category][style]: the style's selector is on the player
    uint32_t seq = 0;
};
struct EquippedPeek {
    bool valid = false;
    int  weaponType = -1;
    as::LeftHandKind leftHand = as::LeftHandKind::Empty;
    as::WeaponKeywordKind rightKeyword = as::WeaponKeywordKind::None;
    as::WeaponKeywordKind leftKeyword  = as::WeaponKeywordKind::None;
    uint32_t weaponFormId = 0;
    std::string weaponName;
};
enum class Status { None, Pending, Applied, Failed };
struct Result { Status status = Status::None; int cat = -1, style = -1; uint32_t seq = 0; };

void set_task_interface(void* skseTaskInterface);
void init(const as::Config* cfg);
Snapshot snapshot();
EquippedPeek peek_equipped();
Result   last_result();

void request_refresh(bool verify = false);
void request_switch(int cat, int style);
void set_slow_time(bool active, int percent);
void request_time_sync(bool active, int percent);

int      find_plugin_index(const std::string& pluginName);
uint32_t resolve_plugin_form(const std::string& pluginName, uint32_t localFormId);
bool readable(const void* p, unsigned n);

} // namespace game
