#include "game.h"
#include "abi.h"
#include "log.h"
#include <windows.h>
#include <cstring>
#include <map>

namespace game {
namespace {

// Addresses in TESV.exe 1.9.32.0 (found and cross-checked by disassembly):
constexpr uintptr_t kPlayerPtr      = 0x01B2E8E4;   // PlayerCharacter* (SKSE g_thePlayer)
constexpr uintptr_t kDataHandlerPtr = 0x012E2CB8;   // DataHandler*     (SKSE DataHandler::GetSingleton)
constexpr uintptr_t kLookupForm     = 0x00451A30;   // TESForm* LookupFormByID(UInt32)                      cdecl
constexpr uintptr_t kActorAddSpell  = 0x006EC120;   // bool Actor::AddSpell(SpellItem*)                      thiscall
constexpr uintptr_t kActorHasSpell  = 0x006EAF10;   // bool Actor::HasSpell(SpellItem*)                      thiscall
constexpr uintptr_t kActorRemoveSpell = 0x006EAFE0;  // bool Actor::RemoveSpell(SpellItem*)                   thiscall (what the console command calls)
constexpr uintptr_t kGlobalTimeMultiplier = 0x012C2410;
constexpr uintptr_t kBSTimer              = 0x01B4ADD0;
constexpr uintptr_t kSetGlobalTimeMult    = 0x00A4B150;

struct Sig { uintptr_t va; uint8_t bytes[10]; const char* name; };
const Sig kSigs[] = {
    { kActorAddSpell, { 0x83, 0xEC, 0x14, 0x53, 0x56, 0x57, 0x8B, 0x7C, 0x24, 0x24 }, "Actor::AddSpell" },
    { kActorHasSpell, { 0x83, 0xEC, 0x0C, 0x8B, 0x44, 0x24, 0x10, 0x8D, 0x14, 0x24 }, "Actor::HasSpell" },
    { kActorRemoveSpell, { 0x83, 0xEC, 0x08, 0x53, 0x55, 0x56, 0x8B, 0x74, 0x24, 0x18 }, "Actor::RemoveSpell" },
    { kLookupForm,    { 0x51, 0x56, 0x57, 0xB9, 0xE4, 0x59, 0x2E, 0x01, 0xE8, 0xA3 }, "LookupFormByID" },
};

typedef void* (__attribute__((cdecl))    *LookupFn)(uint32_t);
typedef bool  (__attribute__((thiscall)) *SpellFn)(void* actor, void* spell);
typedef void  (__attribute__((thiscall)) *SetTimeMultFn)(void* timer, float mult, bool);

CRITICAL_SECTION   g_cs;
bool               g_csInit = false;
const as::Config*  g_cfg = nullptr;
SKSETaskInterface* g_task = nullptr;
bool               g_ok = false;
int                g_modIndex = -1;
Snapshot           g_snap;
Result             g_result;
int                g_expectCat = -1, g_expectStyle = -1;
std::map<uint32_t, void*> g_spells;
std::map<std::string, int> g_modIndices;
bool  g_slowSigChecked = false, g_slowSigOk = false, g_timeActive = false;
float g_timePrevious = 1.f, g_timeRequested = 0.2f;

struct Lock { Lock() { EnterCriticalSection(&g_cs); } ~Lock() { LeaveCriticalSection(&g_cs); } };

void* player() {
    if (!readable((const void*)kPlayerPtr, 4)) return nullptr;
    void* p = *(void**)kPlayerPtr;
    return readable(p, 0x140) ? p : nullptr;
}

as::WeaponKeywordKind read_weapon_keyword(void* weap) {
    if (!weap || !readable(weap, 0x100) || *((uint8_t*)weap + 0x12) != 0x29)
        return as::WeaponKeywordKind::None;
    // Safely probe BGSKeywordForm { vtbl, BGSKeyword** keywords, UInt32 numKeywords } inside TESObjectWEAP
    for (unsigned off = 0x78; off <= 0xB8; off += 4) {
        void** kwArr = *(void***)((uint8_t*)weap + off);
        uint32_t count = *(uint32_t*)((uint8_t*)weap + off + 4);
        if (!kwArr || (uintptr_t)kwArr < 0x10000 || ((uintptr_t)kwArr & 3) != 0 || count == 0 || count > 32) continue;
        if (!readable(kwArr, count * 4)) continue;
        void* first = kwArr[0];
        if (!first || (uintptr_t)first < 0x10000 || ((uintptr_t)first & 3) != 0 ||
            !readable(first, 0x1C) || *((uint8_t*)first + 0x12) != 0x04) continue; // 0x04 = BGSKeyword
        as::WeaponKeywordKind best = as::WeaponKeywordKind::None;
        for (uint32_t i = 0; i < count; ++i) {
            void* kw = kwArr[i];
            if (!kw || (uintptr_t)kw < 0x10000 || ((uintptr_t)kw & 3) != 0 ||
                !readable(kw, 0x1C) || *((uint8_t*)kw + 0x12) != 0x04) continue;
            const char* name = *(const char**)((uint8_t*)kw + 0x14); // BGSKeyword::keyword (BSFixedString)
            if (!name || (uintptr_t)name < 0x10000 || !readable(name, 4)) continue;
            as::WeaponKeywordKind k = as::keyword_from_name(name);
            if (k != as::WeaponKeywordKind::None) {
                // Prefer specific AA / Warhammer keywords over generic Battleaxe
                if (k != as::WeaponKeywordKind::Battleaxe) return k;
                best = k;
            }
        }
        if (best != as::WeaponKeywordKind::None) return best;
        break;
    }
    return as::WeaponKeywordKind::None;
}

std::string read_form_name(void* form) {
    if (!form || (uintptr_t)form < 0x10000 || ((uintptr_t)form & 3) != 0 || !readable(form, 0x28)) return "";
    const char* s = *(const char**)((uint8_t*)form + 0x24); // TESFullName::name (BSFixedString) on TESBoundObject subclasses
    if (!s || (uintptr_t)s < 0x10000 || !readable(s, 2)) return "";
    std::string out;
    for (int i = 0; i < 64 && readable(s + i, 1) && s[i] != 0; ++i) {
        unsigned char c = (unsigned char)s[i];
        if (c < 0x20) return "";
        out.push_back((char)c);
    }
    return out;
}

void read_hands(void* p, int& outRightType, as::LeftHandKind& outLeft,
                as::WeaponKeywordKind& outRightKw, as::WeaponKeywordKind& outLeftKw,
                uint32_t& outWeaponFormId, std::string& outWeaponName, bool readName = true, bool readKeywords = true) {
    outRightType = -1;
    outLeft = as::LeftHandKind::Empty;
    outRightKw = as::WeaponKeywordKind::None;
    outLeftKw = as::WeaponKeywordKind::None;
    outWeaponFormId = 0;
    outWeaponName.clear();
    void* process = *(void**)((uint8_t*)p + 0x88);                      // Actor::processManager
    if (!process || (uintptr_t)process < 0x10000 || ((uintptr_t)process & 3) != 0 || !readable(process, 0x70)) return;

    void* right = *(void**)((uint8_t*)process + 0x6C);                   // equippedObject[right]
    if (!right) {
        outRightType = 0;
        outWeaponName = "Unarmed";
    } else if (readable(right, 0x100)) {
        if (*((uint8_t*)right + 0x12) != 0x29) outRightType = as::kHandHoldsOther;
        else {
            outRightType = *((uint8_t*)right + 0xC0 + 0x31);             // TESObjectWEAP::gameData.type
            if (readKeywords) outRightKw = read_weapon_keyword(right);
            outWeaponFormId = *(uint32_t*)((uint8_t*)right + 0x0C);
            if (readName) outWeaponName = read_form_name(right);
        }
    }

    void* left = *(void**)((uint8_t*)process + 0x68);                    // equippedObject[left]
    void* leftSpell = *(void**)((uint8_t*)p + 0x118);                    // Actor::equippedSpell[left] (verified TESV.exe 1.9.32.0)

    if (left && readable(left, 0x20)) {
        const uint8_t leftFt = *((uint8_t*)left + 0x12);
        if (leftFt == 0x29) {
            outLeft = as::LeftHandKind::Weapon;
            if (readKeywords) outLeftKw = read_weapon_keyword(left);
        } else if (leftFt == 0x1A) {
            outLeft = as::LeftHandKind::Shield;                          // TESObjectARMO in left hand = Shield
        } else if (leftFt == 0x16 || leftFt == 0x17) {
            outLeft = as::LeftHandKind::Magic;                           // Spell / Scroll
        } else {
            outLeft = as::LeftHandKind::Other;
        }
    }
    // Skyrim LE stores equipped left-hand spells at Actor+0x118 even when process+0x68 is null or non-spell.
    if (outLeft != as::LeftHandKind::Weapon && outLeft != as::LeftHandKind::Shield &&
        leftSpell && readable(leftSpell, 0x20)) {
        const uint8_t spellFt = *((uint8_t*)leftSpell + 0x12);
        if (spellFt == 0x16 || spellFt == 0x17) {
            outLeft = as::LeftHandKind::Magic;
        }
    }
}

int find_mod_index(const char* name) {
    if (!readable((const void*)kDataHandlerPtr, 4)) return -1;
    uint8_t* dh = *(uint8_t**)kDataHandlerPtr;
    if (!readable(dh, 0x694 + 0x10)) return -1;
    uint8_t*  list  = dh + 0x694;                                        // DataHandler::modList
    uint32_t  count = *(uint32_t*)(list + 8);
    void**    mods  = (void**)(list + 0xC);                              // ModList::loadedMods[]
    for (uint32_t i = 0; i < count && i < 255; ++i) {
        uint8_t* mi = (uint8_t*)mods[i];
        if (!readable(mi, 0x410)) continue;
        if (_stricmp((const char*)mi + 0x20, name) == 0) {               // ModInfo::name
            uint8_t idx = mi[0x40C];                                     // ModInfo::modIndex
            return idx == 0xFF ? (int)i : (int)idx;
        }
    }
    return -1;
}

void* spell_for(uint32_t local) {
    if (g_modIndex < 0) return nullptr;
    const uint32_t id = ((uint32_t)g_modIndex << 24) | (local & 0xFFFFFFu);
    auto it = g_spells.find(id);
    if (it != g_spells.end()) return it->second;
    void* f = ((LookupFn)kLookupForm)(id);
    if (!f || !readable(f, 0x20) || *(uint32_t*)((uint8_t*)f + 0x0C) != id || *((uint8_t*)f + 0x12) != 0x16) {   // 0x16 = spell
        aslog("selector %08X not found as a spell", id);
        return nullptr;                                                   // not cached: it may appear after a load
    }
    g_spells[id] = f;
    return f;
}

bool has_spell(void* actor, void* spell) { return actor && spell && ((SpellFn)kActorHasSpell)(actor, spell); }

void do_refresh(bool verify) {
    if (!g_cfg) return;
    Snapshot s;
    s.nativesOk = g_ok;
    s.pluginLoaded = g_modIndex >= 0;
    s.present.resize(g_cfg->categories.size());
    void* p = g_ok ? player() : nullptr;
    if (p) read_hands(p, s.weaponType, s.leftHand, s.rightKeyword, s.leftKeyword, s.weaponFormId, s.weaponName);
    for (size_t c = 0; c < g_cfg->categories.size(); ++c) {
        const as::Category& cat = g_cfg->categories[c];
        s.present[c].assign(cat.styles.size(), false);
        for (size_t i = 0; i < cat.styles.size(); ++i)
            if (p && cat.styles[i].selectorLocal) s.present[c][i] = has_spell(p, spell_for(cat.styles[i].selectorLocal));
    }
    Lock l;
    s.seq = g_snap.seq + 1;
    g_snap = s;
    if (verify && g_expectCat >= 0 && g_expectCat < (int)s.present.size()) {
        const int now = as::detect_current(g_cfg->categories[g_expectCat], s.present[g_expectCat]);
        g_result.status = (now == g_expectStyle) ? Status::Applied : Status::Failed;
        g_result.cat = g_expectCat; g_result.style = g_expectStyle; g_result.seq = s.seq;
        aslog("verify: category %d wants style %d, detected %d -> %s", g_expectCat, g_expectStyle, now, now == g_expectStyle ? "OK" : "NOT CONFIRMED");
        g_expectCat = -1;
    }
}

void do_switch(int cat, int style) {
    if (!g_cfg || cat < 0 || cat >= (int)g_cfg->categories.size()) return;
    const as::Category& c = g_cfg->categories[cat];
    void* p = g_ok ? player() : nullptr;
    auto fail = [&](const char* why) {
        Lock l; g_result.status = Status::Failed; g_result.cat = cat; g_result.style = style; g_result.seq = g_snap.seq + 1; ++g_snap.seq;
        aslog("switch refused: %s", why);
    };
    if (!p) { fail("player not available or natives not verified"); return; }
    std::vector<bool> present(c.styles.size(), false);
    for (size_t i = 0; i < c.styles.size(); ++i) if (c.styles[i].selectorLocal) present[i] = has_spell(p, spell_for(c.styles[i].selectorLocal));
    if (style < -1 || style >= (int)c.styles.size()) return;
    const std::vector<as::Op> ops = as::plan_switch(c, style, present);
    const char* targetName = (style == -1) ? "(Default / Native)" : c.styles[style].name.c_str();
    aslog("switch %s -> '%s': %d operation(s)", c.id.c_str(), targetName, (int)ops.size());
    // Remove conflicting selector spells from sibling categories in the same 1H family
    // so a 1H pack (e.g. OneHandSword) never overrides SwordShield / SwordMagic / DualSword in OAR/DAR.
    const auto siblings = as::family_siblings(c.id);
    for (const char* sibId : siblings) {
        const int sibIdx = as::find_category(*g_cfg, sibId);
        if (sibIdx < 0 || sibIdx >= (int)g_cfg->categories.size()) continue;
        const as::Category& sc = g_cfg->categories[sibIdx];
        for (const as::Style& st : sc.styles) {
            if (!st.selectorLocal) continue;
            void* sp = spell_for(st.selectorLocal);
            if (sp && has_spell(p, sp)) {
                const bool r = ((SpellFn)kActorRemoveSpell)(p, sp);
                aslog("  RemoveSibling %s %06X -> %s", sibId, st.selectorLocal, r ? "true" : "false");
            }
        }
    }
    for (const as::Op& op : ops) {
        void* sp = spell_for(op.selectorLocal);
        if (!sp) { fail("selector spell missing (is the selector plugin enabled?)"); return; }
        if (op.kind == as::OpKind::Add) { const bool r = ((SpellFn)kActorAddSpell)(p, sp); aslog("  AddSpell    %06X -> %s", op.selectorLocal, r ? "true" : "false"); }
        else { const bool r = ((SpellFn)kActorRemoveSpell)(p, sp); aslog("  RemoveSpell %06X -> %s", op.selectorLocal, r ? "true" : "false"); }
    }
    Lock l;
    g_expectCat = cat; g_expectStyle = style;
    g_result.status = Status::Pending; g_result.cat = cat; g_result.style = style; g_result.seq = ++g_snap.seq;
}

// ---- SKSE task: a hand-built TaskDelegate so the vtable layout does not depend on the C++ ABI of the compiler.
struct TaskObj { const void* const* vtbl; int kind, cat, style; bool verify; };
void __attribute__((thiscall)) task_run(TaskObj* t) {
    if (t->kind == 0) do_refresh(t->verify); else if (t->kind == 1) do_switch(t->cat, t->style); else if (t->kind == 2) set_slow_time(t->verify, t->cat);
}
void __attribute__((thiscall)) task_dispose(TaskObj* t) { HeapFree(GetProcessHeap(), 0, t); }
const void* const kTaskVtbl[2] = { reinterpret_cast<const void*>(&task_run), reinterpret_cast<const void*>(&task_dispose) };

void push_task(int kind, int cat, int style, bool verify) {
    if (!g_task || !g_task->AddTask) { aslog("task interface missing; request dropped"); return; }
    TaskObj* t = (TaskObj*)HeapAlloc(GetProcessHeap(), 0, sizeof(TaskObj));
    if (!t) return;
    t->vtbl = kTaskVtbl; t->kind = kind; t->cat = cat; t->style = style; t->verify = verify;
    g_task->AddTask(t);
}

} // namespace

int find_plugin_index(const std::string& pluginName) {
    if (pluginName.empty()) return -1;
    auto it = g_modIndices.find(pluginName);
    if (it != g_modIndices.end()) return it->second;
    int idx = find_mod_index(pluginName.c_str());
    g_modIndices[pluginName] = idx;
    return idx;
}

uint32_t resolve_plugin_form(const std::string& pluginName, uint32_t localFormId) {
    if (pluginName.empty() || !localFormId) return 0;
    const int idx = find_plugin_index(pluginName);
    if (idx < 0 || idx > 0xFE) return 0;
    return ((uint32_t)idx << 24) | (localFormId & 0x00FFFFFFu);
}

bool readable(const void* p, unsigned n) {
    MEMORY_BASIC_INFORMATION mbi;
    if (!p || !VirtualQuery(p, &mbi, sizeof mbi)) return false;
    if (mbi.State != MEM_COMMIT || (mbi.Protect & (PAGE_NOACCESS | PAGE_GUARD))) return false;
    return (uintptr_t)p + n <= (uintptr_t)mbi.BaseAddress + mbi.RegionSize;
}

void set_task_interface(void* t) { g_task = (SKSETaskInterface*)t; }

void init(const as::Config* cfg) {
    if (!g_csInit) { InitializeCriticalSection(&g_cs); g_csInit = true; }
    g_cfg = cfg;
    g_ok = true;
    for (const Sig& s : kSigs) {
        if (!readable((const void*)s.va, 10) || std::memcmp((const void*)s.va, s.bytes, 10) != 0) {
            aslog("SIGNATURE MISMATCH for %s at %08X: this is not Skyrim LE 1.9.32.0 or another plugin patched it; game calls disabled", s.name, (unsigned)s.va);
            g_ok = false;
        }
    }
    g_modIndex = find_mod_index(cfg->plugin.c_str());
    g_spells.clear();
    g_modIndices.clear();
    aslog("game layer: natives %s, plugin '%s' %s (index %02X)", g_ok ? "verified" : "NOT verified", cfg->plugin.c_str(),
         g_modIndex >= 0 ? "loaded" : "NOT loaded", g_modIndex >= 0 ? g_modIndex : 0);
}

Snapshot snapshot() { if (!g_csInit) return Snapshot(); Lock l; return g_snap; }

EquippedPeek peek_equipped() {
    EquippedPeek ep;
    if (!g_ok) return ep;
    void* p = player();
    if (!p) return ep;
    read_hands(p, ep.weaponType, ep.leftHand, ep.rightKeyword, ep.leftKeyword, ep.weaponFormId, ep.weaponName, /*readName=*/false, /*readKeywords=*/false);
    ep.valid = (ep.weaponType != -1);
    return ep;
}
Result   last_result() { if (!g_csInit) return Result(); Lock l; return g_result; }
void request_refresh(bool verify) { push_task(0, 0, 0, verify); }
void request_switch(int cat, int style) { push_task(1, cat, style, false); }

void set_slow_time(bool active, int percent) {
    if (!g_ok) return;
    if (!g_slowSigChecked) {
        g_slowSigChecked = true;
        const uint8_t* code = (const uint8_t*)kSetGlobalTimeMult;
        const uint8_t expected[] = { 0x80, 0x79, 0x2c, 0x00, 0x74, 0x18, 0x80, 0x7c, 0x24, 0x08, 0x00 };
        bool match = readable(code, sizeof(expected)) && readable((const void*)kBSTimer, 0x2d) && readable((const void*)kGlobalTimeMultiplier, 4);
        if (match) {
            for (size_t i = 0; i < sizeof(expected); ++i) if (code[i] != expected[i]) { match = false; break; }
        }
        g_slowSigOk = match;
        aslog(match ? "slow-time: BSTimer signature verified" : "slow-time: BSTimer signature mismatch; disabled");
    }
    if (!g_slowSigOk) return;
    if (percent >= 100 && !g_timeActive) return;

    float current = *(volatile float*)kGlobalTimeMultiplier;
    if (!(current > 0.009f && current < 100.0f)) return;

    if (active && !g_timeActive) {
        g_timePrevious = current;
        float req = current * (float)percent / 100.f;
        if (req < 0.01f) req = 0.01f;
        g_timeRequested = req;
        ((SetTimeMultFn)kSetGlobalTimeMult)((void*)kBSTimer, g_timeRequested, true);
        float observed = *(volatile float*)kGlobalTimeMultiplier;
        if (observed > g_timeRequested - 0.005f && observed < g_timeRequested + 0.005f) {
            g_timeActive = true;
        }
    } else if (!active && g_timeActive) {
        if (current > g_timeRequested - 0.005f && current < g_timeRequested + 0.005f) {
            ((SetTimeMultFn)kSetGlobalTimeMult)((void*)kBSTimer, g_timePrevious, true);
        }
        g_timeActive = false;
    }
}

void request_time_sync(bool active, int percent) { push_task(2, percent, 0, active); }


} // namespace game
