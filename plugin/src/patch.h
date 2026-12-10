// Adds / removes the AnimStance selector condition in OAR config.json and DAR _conditions.txt text.
// Pure string functions (no files): the patcher tool and tests use them; nothing here touches the original packs.
#pragma once
#include <cstdint>
#include <string>

namespace as {

// ---- selector slots (must match tools/make_esp.py) -------------------------------------------------------
constexpr int kSlotCount = 64;
uint32_t slot_effect(int slot);          // local FormID of the marker effect used in the conditions; 0 if out of range
uint32_t slot_spell(int slot);           // local FormID of the ability the player receives; 0 if out of range
int      slot_from_effect(uint32_t local);   // 0 = not a slot effect
int      slot_from_spell(uint32_t local);

struct Patched {
    bool        ok = false;      // false: refused, 'note' says why, 'text' is the untouched input
    bool        changed = false;
    std::string text;
    std::string note;
};

// ---- OpenAnimationReplacer config.json ---------------------------------------------------------------------
// Appends a HasMagicEffect condition for (plugin, effectLocal) to the top-level "conditions" array (an AND list).
// Idempotent: an existing AnimStance selector for the same plugin is replaced.
Patched  oar_add_selector(const std::string& json, const std::string& plugin, uint32_t effectLocal);
Patched  oar_remove_selector(const std::string& json, const std::string& plugin);
uint32_t oar_find_selector(const std::string& json, const std::string& plugin);   // effect local FormID of the selector, 0 = none
int      oar_right_hand_type(const std::string& json);                             // IsEquippedType (not left hand): weapon type, -1 = none

// ---- Dynamic Animation Replacer _conditions.txt ------------------------------------------------------------
// Prepends  HasMagicEffect("plugin"|0xNNN) AND  as the first line. Files with a top-level OR are refused: the way DAR
// groups AND/OR is not something to guess, so those need a manual edit.
Patched  dar_add_selector(const std::string& text, const std::string& plugin, uint32_t effectLocal);
Patched  dar_remove_selector(const std::string& text, const std::string& plugin);
uint32_t dar_find_selector(const std::string& text, const std::string& plugin);
int      dar_right_hand_type(const std::string& text);                             // IsEquippedRightType(N), -1 = none

} // namespace as
