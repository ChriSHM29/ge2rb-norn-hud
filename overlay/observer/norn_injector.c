/*
 * Tiny 32-bit x86 Helper to load `norn_hit_observer32.dll` and switch it on or off
 * in 32-bit WOW64 `GE2RB.exe` (idempotent: never double-loads).
 * Usage:
 *   norn_injector32.exe attach <pid> <full_path_to_dll>
 *   norn_injector32.exe detach <pid>
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <tlhelp32.h>
#include <stdio.h>
#include <wchar.h>

#define RING_ACTIVE 4 /* index of `active` in the ring of the observer */
/* The one of v2.10 and before wraps two of the same calls, and only leaves with the game */
#define OLD_OBSERVER L"norn_dmg_observer32.dll"

static BOOL IsDllAlreadyLoaded(DWORD pid, const wchar_t *dllBaseName) {
    HANDLE snap = CreateToolhelp32Snapshot(TH32CS_SNAPMODULE | TH32CS_SNAPMODULE32, pid);
    if (snap == INVALID_HANDLE_VALUE) {
        return FALSE;
    }
    MODULEENTRY32W me;
    me.dwSize = sizeof(me);
    BOOL found = FALSE;
    if (Module32FirstW(snap, &me)) {
        do {
            if (_wcsicmp(me.szModule, dllBaseName) == 0) {
                found = TRUE;
                break;
            }
        } while (Module32NextW(snap, &me));
    }
    CloseHandle(snap);
    return found;
}

/* Tells the observer to switch and waits until it did. It stays loaded: leaving the game could close it. */
static BOOL SwitchObserver(DWORD pid, BOOL on) {
    wchar_t name[64];
    _snwprintf_s(name, 64, _TRUNCATE, on ? L"Local\\NornGe2rbHitsOn_%lu" : L"Local\\NornGe2rbHitsOff_%lu", (unsigned long)pid);
    HANDLE evt = OpenEventW(EVENT_MODIFY_STATE, FALSE, name);
    if (!evt) return FALSE;
    _snwprintf_s(name, 64, _TRUNCATE, L"Local\\NornGe2rbHitRing_%lu", (unsigned long)pid);
    HANDLE file = OpenFileMappingW(FILE_MAP_READ, FALSE, name);
    const volatile LONG *ring = file ? (const volatile LONG *)MapViewOfFile(file, FILE_MAP_READ, 0, 0, 64) : NULL;
    BOOL done = FALSE;
    SetEvent(evt);
    for (int i = 0; ring && !done && i < 100; i++) {
        done = (ring[RING_ACTIVE] != 0) == (on != FALSE);
        if (!done) Sleep(10);
    }
    if (ring) UnmapViewOfFile((LPCVOID)ring);
    if (file) CloseHandle(file);
    CloseHandle(evt);
    return done;
}

static int DoDetach(DWORD pid) {
    wprintf(SwitchObserver(pid, FALSE) ? L"DETACHED\n" : L"NOT_ATTACHED\n");
    return 0;
}

static int DoAttach(DWORD pid, const wchar_t *dllPath) {
    const wchar_t *baseName = wcsrchr(dllPath, L'\\');
    baseName = baseName ? (baseName + 1) : dllPath;

    if (IsDllAlreadyLoaded(pid, OLD_OBSERVER)) {
        wprintf(L"ERR_OLD_OBSERVER\n");
        return 8;
    }
    if (IsDllAlreadyLoaded(pid, baseName)) {
        BOOL on = SwitchObserver(pid, TRUE);
        wprintf(on ? L"ALREADY_ATTACHED\n" : L"ERR_SWITCH_ON\n");
        return on ? 0 : 9;
    }

    DWORD attrs = GetFileAttributesW(dllPath);
    if (attrs == INVALID_FILE_ATTRIBUTES) {
        wprintf(L"ERR_DLL_MISSING\n");
        return 2;
    }

    HANDLE hProc = OpenProcess(
        PROCESS_CREATE_THREAD | PROCESS_QUERY_INFORMATION | PROCESS_VM_OPERATION | PROCESS_VM_WRITE | PROCESS_VM_READ,
        FALSE,
        pid
    );
    if (!hProc) {
        wprintf(L"ERR_OPEN_PROCESS:%lu\n", (unsigned long)GetLastError());
        return 3;
    }

    size_t bytes = (wcslen(dllPath) + 1) * sizeof(wchar_t);
    LPVOID remoteMem = VirtualAllocEx(hProc, NULL, bytes, MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE);
    if (!remoteMem) {
        CloseHandle(hProc);
        wprintf(L"ERR_ALLOC:%lu\n", (unsigned long)GetLastError());
        return 4;
    }

    if (!WriteProcessMemory(hProc, remoteMem, dllPath, bytes, NULL)) {
        VirtualFreeEx(hProc, remoteMem, 0, MEM_RELEASE);
        CloseHandle(hProc);
        wprintf(L"ERR_WRITE:%lu\n", (unsigned long)GetLastError());
        return 5;
    }

    HMODULE hK32 = GetModuleHandleW(L"kernel32.dll");
    LPTHREAD_START_ROUTINE loadLibW = (LPTHREAD_START_ROUTINE)GetProcAddress(hK32, "LoadLibraryW");
    HANDLE hThread = CreateRemoteThread(hProc, NULL, 0, loadLibW, remoteMem, 0, NULL);
    if (!hThread) {
        VirtualFreeEx(hProc, remoteMem, 0, MEM_RELEASE);
        CloseHandle(hProc);
        wprintf(L"ERR_THREAD:%lu\n", (unsigned long)GetLastError());
        return 6;
    }

    WaitForSingleObject(hThread, 4000);
    DWORD exitCode = 0;
    GetExitCodeThread(hThread, &exitCode);
    CloseHandle(hThread);
    VirtualFreeEx(hProc, remoteMem, 0, MEM_RELEASE);
    CloseHandle(hProc);

    if (exitCode == 0) {
        wprintf(L"ERR_LOAD_FAILED\n");
        return 7;
    }

    wprintf(L"ATTACHED\n");
    return 0;
}

int wmain(int argc, wchar_t **argv) {
    if (argc < 3) {
        wprintf(L"USAGE: norn_injector32.exe attach <pid> <dll_path> | detach <pid>\n");
        return 1;
    }
    DWORD pid = (DWORD)_wtol(argv[2]);
    if (pid == 0) {
        wprintf(L"ERR_BAD_PID\n");
        return 1;
    }
    if (_wcsicmp(argv[1], L"detach") == 0) {
        return DoDetach(pid);
    }
    if (_wcsicmp(argv[1], L"attach") == 0 && argc >= 4) {
        return DoAttach(pid, argv[3]);
    }
    wprintf(L"ERR_BAD_ARGS\n");
    return 1;
}
