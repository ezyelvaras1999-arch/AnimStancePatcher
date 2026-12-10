// Minimal ABI declarations. SKSE 1.7.3 layouts follow skse/PluginAPI.h; KHA-OS follows its plugin API v2;
// the input events are Skyrim LE's (verified by the RunicWheel project against TESV.exe 1.9.32.0).
#pragma once
#include <cstdint>

struct SKSEInterface {
    uint32_t skseVersion, runtimeVersion, editorVersion, isEditor;
    void*    (*QueryInterface)(uint32_t id);
    uint32_t (*GetPluginHandle)(void);
    uint32_t (*GetReleaseIndex)(void);
};
struct PluginInfo { uint32_t infoVersion; const char* name; uint32_t version; };
enum { kInterface_Task = 4, kInterface_Messaging = 5 };
static const uint32_t kRuntime_1_9_32_0 = 0x09200000;   // MAKE_SKYRIM_VERSION(9, 32, 0)

struct SKSEMessage { const char* sender; uint32_t type; uint32_t dataLen; void* data; };
struct SKSEMessagingInterface {
    uint32_t interfaceVersion;
    bool     (*RegisterListener)(uint32_t listener, const char* sender, void (*handler)(SKSEMessage*));
    bool     (*Dispatch)(uint32_t sender, uint32_t type, void* data, uint32_t dataLen, const char* receiver);
    void*    (*GetEventDispatcher)(uint32_t id);
};
enum { kMsg_PostLoadGame = 3, kMsg_InputLoaded = 6, kMsg_NewGame = 7, kMsg_DataLoaded = 8 };
struct SKSETaskInterface {
    uint32_t interfaceVersion;
    void (*AddTask)(void* taskDelegate);
    void (*AddUITask)(void* uiDelegate);
};

struct InputEvent  { void* vtbl; uint32_t device; uint32_t type; InputEvent* next; const char* control; };
struct ButtonEvent { InputEvent base; uint32_t scan; float value; float duration; };
enum { kDevice_Keyboard = 0, kDevice_Mouse = 1, kDevice_Gamepad = 2 };
enum { kEvent_Button = 0 };

struct KHAOS_PluginInfo {
    unsigned int apiVersion, structSize, flags;
    const char *pluginId, *displayName, *category, *dllName, *originalHotkey, *description;
};
#define KHAOS_API_VERSION 2u
#define KHAOS_API_VERSION_MIN 1u
