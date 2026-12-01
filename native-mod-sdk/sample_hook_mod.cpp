// ==WindhawkMod==
// @id              sample-beep-hook
// @name            Sample Safe Hook Mod
// @description     Демонстрационный нативный C++ мод для MyTweakerStudio (SDK wts_mod_sdk.h)
// @version         1.0.0
// @author          MyTweakerStudio
// @include         notepad.exe
// ==/WindhawkMod==

#define WTS_MOD_DEFINE_ENGINE_EXPORTS
#include "wts_mod_sdk.h"

typedef DWORD (WINAPI *GetTickCount_t)(void);
static GetTickCount_t pOriginalGetTickCount = NULL;

static DWORD WINAPI HookedGetTickCount(void) {
    return pOriginalGetTickCount ? pOriginalGetTickCount() : 0;
}

BOOL Wh_ModInit(void) {
    Wh_Log(L"Sample Safe Hook Mod: Wh_ModInit");
    HMODULE k32 = GetModuleHandleW(L"kernel32.dll");
    if (k32) {
        void* target = (void*)GetProcAddress(k32, "GetTickCount");
        if (target) {
            Wh_SetFunctionHook(target, (void*)HookedGetTickCount, (void**)&pOriginalGetTickCount);
        }
    }
    return TRUE;
}

void Wh_ModAfterInit(void) {
    Wh_Log(L"Sample Safe Hook Mod: hooks active");
}

void Wh_ModSettingsChanged(void) {
    Wh_Log(L"Sample Safe Hook Mod: settings reloaded");
}

void Wh_ModBeforeUninit(void) {
    Wh_Log(L"Sample Safe Hook Mod: preparing to unhook");
}

void Wh_ModUninit(void) {
    Wh_Log(L"Sample Safe Hook Mod: Wh_ModUninit done");
}
