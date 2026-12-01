#pragma once

#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#include <windows.h>
#include <wchar.h>
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#ifdef __cplusplus
extern "C" {
#endif

// Lifecycle callbacks implemented by the mod author (Windhawk-compatible)
__declspec(dllexport) BOOL Wh_ModInit(void);
__declspec(dllexport) void Wh_ModAfterInit(void);
__declspec(dllexport) void Wh_ModSettingsChanged(void);
__declspec(dllexport) void Wh_ModBeforeUninit(void);
__declspec(dllexport) void Wh_ModUninit(void);

// Weak/optional callback defaults in C++ via macros or user definitions
#ifdef __cplusplus
}
#endif

#ifndef WTS_MAX_HOOKS
#define WTS_MAX_HOOKS 64
#endif

typedef struct _WTS_HOOK_ENTRY {
    void* target;
    void* hook;
    void** orig_out;
    void* trampoline;
    BYTE saved_bytes[16];
    SIZE_T patch_size;
    BOOL active;
} WTS_HOOK_ENTRY;

static HMODULE g_wtsModModule = NULL;
static wchar_t g_wtsModId[128] = L"default_mod";
static WTS_HOOK_ENTRY g_wtsHooks[WTS_MAX_HOOKS];
static int g_wtsHookCount = 0;
static CRITICAL_SECTION g_wtsLock;
static volatile LONG g_wtsLockInit = 0;

static void Wts_EnsureLock(void) {
    if (InterlockedCompareExchange(&g_wtsLockInit, 1, 0) == 0) {
        InitializeCriticalSection(&g_wtsLock);
        InterlockedExchange(&g_wtsLockInit, 2);
    } else {
        while (InterlockedCompareExchange(&g_wtsLockInit, 2, 2) != 2) {
            Sleep(1);
        }
    }
}

static void Wts_ResolveModIdFromPath(HMODULE hMod) {
    wchar_t path[MAX_PATH] = {0};
    if (GetModuleFileNameW(hMod, path, MAX_PATH) == 0) return;
    const wchar_t* base = wcsrchr(path, L'\\');
    base = base ? (base + 1) : path;
    wcsncpy_s(g_wtsModId, 128, base, _TRUNCATE);
    wchar_t* dot = wcsrchr(g_wtsModId, L'.');
    if (dot) *dot = L'\0';
}

inline void Wh_Log(const wchar_t* fmt, ...) {
    if (!fmt) return;
    wchar_t msg[1024] = {0};
    va_list args;
    va_start(args, fmt);
    _vsnwprintf_s(msg, 1024, _TRUNCATE, fmt, args);
    va_end(args);

    wchar_t line[1280] = {0};
    SYSTEMTIME st;
    GetLocalTime(&st);
    _snwprintf_s(line, 1280, _TRUNCATE,
        L"[%04u-%02u-%02u %02u:%02u:%02u] [PID:%lu] %s\r\n",
        st.wYear, st.wMonth, st.wDay, st.wHour, st.wMinute, st.wSecond,
        GetCurrentProcessId(), msg);

    OutputDebugStringW(line);

    wchar_t localApp[MAX_PATH] = {0};
    if (GetEnvironmentVariableW(L"LOCALAPPDATA", localApp, MAX_PATH) > 0) {
        wchar_t dir[MAX_PATH] = {0};
        _snwprintf_s(dir, MAX_PATH, _TRUNCATE, L"%s\\MyTweakerStudio\\mod_logs", localApp);
        wchar_t rootDir[MAX_PATH] = {0};
        _snwprintf_s(rootDir, MAX_PATH, _TRUNCATE, L"%s\\MyTweakerStudio", localApp);
        CreateDirectoryW(rootDir, NULL);
        CreateDirectoryW(dir, NULL);

        wchar_t logFile[MAX_PATH] = {0};
        _snwprintf_s(logFile, MAX_PATH, _TRUNCATE, L"%s\\%s.log", dir, g_wtsModId);
        HANDLE hFile = CreateFileW(logFile, FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE,
            NULL, OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
        if (hFile != INVALID_HANDLE_VALUE) {
            char utf8[3072] = {0};
            int n = WideCharToMultiByte(CP_UTF8, 0, line, -1, utf8, sizeof(utf8), NULL, NULL);
            if (n > 1) {
                DWORD written = 0;
                WriteFile(hFile, utf8, (DWORD)(n - 1), &written, NULL);
            }
            CloseHandle(hFile);
        }
    }
}

inline int Wh_GetIntSetting(const wchar_t* valueName) {
    if (!valueName) return 0;
    wchar_t subkey[256] = {0};
    _snwprintf_s(subkey, 256, _TRUNCATE, L"Software\\MyTweakerStudio\\Mods\\%s", g_wtsModId);
    DWORD val = 0;
    DWORD sz = sizeof(val);
    if (RegGetValueW(HKEY_CURRENT_USER, subkey, valueName, RRF_RT_REG_DWORD, NULL, &val, &sz) == ERROR_SUCCESS) {
        return (int)val;
    }
    wchar_t strBuf[64] = {0};
    DWORD ssz = sizeof(strBuf);
    if (RegGetValueW(HKEY_CURRENT_USER, subkey, valueName, RRF_RT_REG_SZ, NULL, strBuf, &ssz) == ERROR_SUCCESS) {
        return _wtoi(strBuf);
    }
    return 0;
}

inline const wchar_t* Wh_GetStringSetting(const wchar_t* valueName) {
    wchar_t* out = (wchar_t*)calloc(512, sizeof(wchar_t));
    if (!out || !valueName) return out;
    wchar_t subkey[256] = {0};
    _snwprintf_s(subkey, 256, _TRUNCATE, L"Software\\MyTweakerStudio\\Mods\\%s", g_wtsModId);
    DWORD sz = 512 * sizeof(wchar_t);
    RegGetValueW(HKEY_CURRENT_USER, subkey, valueName, RRF_RT_REG_SZ, NULL, out, &sz);
    return out;
}

inline void Wh_FreeStringSetting(const wchar_t* string) {
    if (string) free((void*)string);
}

static void Wts_WriteAbsJump64(BYTE* dst, void* targetAddr) {
    // mov rax, imm64 ; jmp rax (12 bytes)
    dst[0] = 0x48;
    dst[1] = 0xB8;
    UINT64 addr = (UINT64)targetAddr;
    memcpy(dst + 2, &addr, 8);
    dst[10] = 0xFF;
    dst[11] = 0xE0;
}

static SIZE_T Wts_CalcSafePrologueLen(const BYTE* p) {
    // Conservative x64 prologue scanner for common Win32 functions (>= 12 bytes)
    SIZE_T len = 0;
    while (len < 12 && len < 24) {
        BYTE b0 = p[len];
        BYTE b1 = p[len + 1];
        if (b0 == 0x48 || b0 == 0x4C || b0 == 0x40 || b0 == 0x41) {
            if (b1 == 0x89 || b1 == 0x8B) {
                BYTE modrm = p[len + 2];
                BYTE mod = (modrm >> 6) & 3;
                BYTE rm = modrm & 7;
                if (mod == 1) len += (rm == 4) ? 5 : 4;
                else if (mod == 2) len += (rm == 4) ? 8 : 7;
                else if (mod == 0 && rm == 5) len += 7;
                else len += (rm == 4) ? 4 : 3;
                continue;
            }
            if (b1 == 0x83) {
                BYTE modrm = p[len + 2];
                BYTE mod = (modrm >> 6) & 3;
                if (mod == 3) { len += 4; continue; }
            }
            if (b1 == 0x81) {
                BYTE modrm = p[len + 2];
                BYTE mod = (modrm >> 6) & 3;
                if (mod == 3) { len += 7; continue; }
            }
            if (b1 >= 0x50 && b1 <= 0x5F) { len += 2; continue; }
        }
        if (b0 >= 0x50 && b0 <= 0x5F) { len += 1; continue; }
        if (b0 == 0x90) { len += 1; continue; }
        if (b0 == 0x8B && p[len + 1] == 0xFF) { len += 2; continue; }
        if (b0 == 0xFF && b1 == 0x25) { return 0; } // already an indirect jump stub
        len += 1;
    }
    return len >= 12 ? 12 : 0;
}

inline BOOL Wh_SetFunctionHook(void* targetFunction, void* hookFunction, void** originalFunction) {
    if (!targetFunction || !hookFunction) return FALSE;
    Wts_EnsureLock();
    EnterCriticalSection(&g_wtsLock);
    if (g_wtsHookCount >= WTS_MAX_HOOKS) {
        LeaveCriticalSection(&g_wtsLock);
        return FALSE;
    }
    WTS_HOOK_ENTRY* e = &g_wtsHooks[g_wtsHookCount++];
    memset(e, 0, sizeof(*e));
    e->target = targetFunction;
    e->hook = hookFunction;
    e->orig_out = originalFunction;
    e->active = FALSE;
    LeaveCriticalSection(&g_wtsLock);
    return TRUE;
}

inline BOOL Wh_ApplyHookOperations(void) {
    Wts_EnsureLock();
    EnterCriticalSection(&g_wtsLock);
    BOOL allOk = TRUE;
    for (int i = 0; i < g_wtsHookCount; i++) {
        WTS_HOOK_ENTRY* e = &g_wtsHooks[i];
        if (e->active) continue;

        SIZE_T patchLen = Wts_CalcSafePrologueLen((const BYTE*)e->target);
        if (patchLen == 0) patchLen = 12;
        e->patch_size = patchLen;
        memcpy(e->saved_bytes, e->target, patchLen);

        if (e->orig_out) {
            BYTE* tramp = (BYTE*)VirtualAlloc(NULL, 64, MEM_COMMIT | MEM_RESERVE, PAGE_EXECUTE_READWRITE);
            if (!tramp) {
                allOk = FALSE;
                continue;
            }
            memcpy(tramp, e->saved_bytes, patchLen);
            Wts_WriteAbsJump64(tramp + patchLen, (BYTE*)e->target + patchLen);
            FlushInstructionCache(GetCurrentProcess(), tramp, 64);
            e->trampoline = tramp;
            *(e->orig_out) = tramp;
        }

        DWORD oldProt = 0;
        if (VirtualProtect(e->target, patchLen, PAGE_EXECUTE_READWRITE, &oldProt)) {
            Wts_WriteAbsJump64((BYTE*)e->target, e->hook);
            VirtualProtect(e->target, patchLen, oldProt, &oldProt);
            FlushInstructionCache(GetCurrentProcess(), e->target, patchLen);
            e->active = TRUE;
        } else {
            allOk = FALSE;
        }
    }
    LeaveCriticalSection(&g_wtsLock);
    return allOk;
}

inline void Wh_RemoveAllHooks(void) {
    Wts_EnsureLock();
    EnterCriticalSection(&g_wtsLock);
    for (int i = g_wtsHookCount - 1; i >= 0; i--) {
        WTS_HOOK_ENTRY* e = &g_wtsHooks[i];
        if (e->active && e->target) {
            DWORD oldProt = 0;
            if (VirtualProtect(e->target, e->patch_size, PAGE_EXECUTE_READWRITE, &oldProt)) {
                memcpy(e->target, e->saved_bytes, e->patch_size);
                VirtualProtect(e->target, e->patch_size, oldProt, &oldProt);
                FlushInstructionCache(GetCurrentProcess(), e->target, e->patch_size);
            }
            e->active = FALSE;
        }
        if (e->trampoline) {
            VirtualFree(e->trampoline, 0, MEM_RELEASE);
            e->trampoline = NULL;
        }
    }
    g_wtsHookCount = 0;
    LeaveCriticalSection(&g_wtsLock);
}

#ifdef WTS_MOD_DEFINE_ENGINE_EXPORTS
extern "C" __declspec(dllexport) DWORD WINAPI Wts_EngineInit(LPVOID lpParam) {
    (void)lpParam;
    __try {
        if (!Wh_ModInit()) {
            Wh_Log(L"Wh_ModInit returned FALSE");
            return 0;
        }
        Wh_ApplyHookOperations();
        Wh_ModAfterInit();
        Wh_Log(L"Wts_EngineInit completed successfully");
        return 1;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        Wh_Log(L"SEH exception in Wts_EngineInit: 0x%08X", GetExceptionCode());
        Wh_RemoveAllHooks();
        return 0;
    }
}

extern "C" __declspec(dllexport) DWORD WINAPI Wts_EngineBeforeUnload(LPVOID lpParam) {
    (void)lpParam;
    __try {
        Wh_ModBeforeUninit();
        Wh_RemoveAllHooks();
        Wh_ModUninit();
        Wh_Log(L"Wts_EngineBeforeUnload completed cleanly");
        return 1;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        Wh_Log(L"SEH exception in Wts_EngineBeforeUnload: 0x%08X", GetExceptionCode());
        Wh_RemoveAllHooks();
        return 0;
    }
}

BOOL APIENTRY DllMain(HMODULE hModule, DWORD reason, LPVOID lpReserved) {
    (void)lpReserved;
    if (reason == DLL_PROCESS_ATTACH) {
        g_wtsModModule = hModule;
        DisableThreadLibraryCalls(hModule);
        Wts_ResolveModIdFromPath(hModule);
    } else if (reason == DLL_PROCESS_DETACH) {
        Wh_RemoveAllHooks();
    }
    return TRUE;
}
#endif
