/*
 * NORN Read-Only Combat Damage Observer DLL (32-bit x86 for GE2RB.exe)
 * -------------------------------------------------------------------
 * - Zero game files modified on disk, zero save files touched, zero gameplay altered.
 * - Atomically wraps ONLY the two 5-byte `CALL 0x01F13310` stat-reporting sites:
 *     1) RVA 0x016901A4 (Blade / Melee hits:  E8 67 31 48 00 -> 0x01F13310)
 *     2) RVA 0x01B65293 (Gun / Bullet hits:   E8 78 E0 FA FF -> 0x01F13310)
 *   where GE2RB already passes `(int party_slot, int damage, int hit_tier)` for ALL 4
 *   party members (local player, co-op teammates, and NPCs).
 * - Verifies exact original 5-byte signatures before patching; refuses to patch on mismatch.
 * - Lock-free shared-memory ring buffer (`Local\NornGe2rbDmgRing_<pid>`) wrapped in SEH
 *   `__try/__except` — zero heap allocations, zero locks, zero I/O inside game threads.
 * - Cleanly restores original bytes and unloads when `Local\NornGe2rbUnload_<pid>` is signaled.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <stdint.h>
#include <stdio.h>

#define RING_MAGIC    0x4E524E32u /* "NRN2" */
#define RING_VERSION  1u
#define RING_CAPACITY 4096u
#define RING_MASK     (RING_CAPACITY - 1u)

#define WEAPON_BLADE  1u
#define WEAPON_GUN    2u

/* Verified GE2RB.exe (Steam PC 32-bit) RVAs relative to main module base (0x00400000) */
#define RVA_RECORD_DAMAGE   0x01B13310u /* 0x01F13310 */
#define RVA_CALL_BLADE      0x016901A4u /* 0x01A901A4: E8 67 31 48 00 */
#define RVA_CALL_GUN        0x01B65293u /* 0x01F65293: E8 78 E0 FA FF */
#define RVA_LOCAL_SLOT      0x013BDA08u /* 0x017BDA08: int32 local player slot (0..3) */
#define RVA_LOCAL_TOTAL_DMG 0x013BDA48u /* 0x017BDA48: int32 local mission damage total */

#pragma pack(push, 1)
typedef struct NornDamageEvent {
    uint32_t seq;         /* Monotonic sequence number (1-based) */
    uint32_t tick_ms;     /* GetTickCount() timestamp in ms */
    int32_t  damage;      /* Exact integer damage dealt */
    uint8_t  slot;        /* Party slot index 0..3 */
    uint8_t  weapon_kind; /* 1 = Blade, 2 = Gun */
    uint8_t  hit_tier;    /* 0..3 hitzone crit/flash tier */
    uint8_t  reserved;
} NornDamageEvent;

typedef struct NornDamageRing {
    uint32_t magic;
    uint32_t version;
    uint32_t capacity;
    volatile LONG write_seq;
    volatile LONG hooks_active;
    volatile LONG blade_hook_ok;
    volatile LONG gun_hook_ok;
    uint32_t pid;
    uint32_t reserved[8];
    NornDamageEvent events[RING_CAPACITY];
} NornDamageRing;
#pragma pack(pop)

typedef void (__cdecl *RecordDamageFn)(int slot, int damage, int hit_tier);

static HMODULE          g_hModule        = NULL;
static HANDLE           g_hMapFile       = NULL;
static NornDamageRing  *g_ring           = NULL;
static HANDLE           g_hUnloadEvent   = NULL;
static HANDLE           g_hWatcherThread = NULL;
static RecordDamageFn   g_origRecordDmg  = NULL;

static uint8_t         *g_bladeCallAddr  = NULL;
static uint8_t         *g_gunCallAddr    = NULL;
static int32_t          g_origBladeRel   = 0;
static int32_t          g_origGunRel     = 0;
static BOOL             g_bladePatched   = FALSE;
static BOOL             g_gunPatched     = FALSE;

static void PushDamageEvent(int slot, uint8_t weapon_kind, int damage, int hit_tier) {
    __try {
        if (!g_ring || damage <= 0) {
            return;
        }
        LONG seq = InterlockedIncrement(&g_ring->write_seq);
        uint32_t idx = ((uint32_t)(seq - 1)) & RING_MASK;
        NornDamageEvent *ev = &g_ring->events[idx];
        ev->tick_ms     = GetTickCount();
        ev->damage      = (int32_t)damage;
        ev->slot        = (slot >= 0 && slot < 16) ? (uint8_t)slot : 255u;
        ev->weapon_kind = weapon_kind;
        ev->hit_tier    = (hit_tier >= 0 && hit_tier < 16) ? (uint8_t)hit_tier : 0u;
        ev->reserved    = 0u;
        MemoryBarrier();
        ev->seq         = (uint32_t)seq; /* Published last so reader sees complete event */
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        /* Never allow telemetry code to crash the game */
    }
}

static void __cdecl Hook_BladeDamage(int slot, int damage, int hit_tier) {
    PushDamageEvent(slot, WEAPON_BLADE, damage, hit_tier);
    if (g_origRecordDmg) {
        g_origRecordDmg(slot, damage, hit_tier);
    }
}

static void __cdecl Hook_GunDamage(int slot, int damage, int hit_tier) {
    PushDamageEvent(slot, WEAPON_GUN, damage, hit_tier);
    if (g_origRecordDmg) {
        g_origRecordDmg(slot, damage, hit_tier);
    }
}

static BOOL PatchCallSite(uint8_t *callAddr, int32_t expectedRel, void *hookTarget, int32_t *savedRel) {
    if (!callAddr) return FALSE;
    __try {
        if (callAddr[0] != 0xE8) {
            return FALSE;
        }
        int32_t curRel = *(int32_t *)(callAddr + 1);
        if (curRel != expectedRel) {
            return FALSE;
        }
        *savedRel = curRel;

        DWORD oldProt = 0;
        if (!VirtualProtect(callAddr, 5, PAGE_EXECUTE_READWRITE, &oldProt)) {
            return FALSE;
        }
        int32_t newRel = (int32_t)((uintptr_t)hookTarget - ((uintptr_t)callAddr + 5u));
        InterlockedExchange((volatile LONG *)(callAddr + 1), (LONG)newRel);
        FlushInstructionCache(GetCurrentProcess(), callAddr, 5);
        VirtualProtect(callAddr, 5, oldProt, &oldProt);
        return TRUE;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return FALSE;
    }
}

static void RestoreCallSite(uint8_t *callAddr, int32_t savedRel, BOOL *patchedFlag) {
    if (!callAddr || !*patchedFlag) return;
    __try {
        DWORD oldProt = 0;
        if (VirtualProtect(callAddr, 5, PAGE_EXECUTE_READWRITE, &oldProt)) {
            InterlockedExchange((volatile LONG *)(callAddr + 1), (LONG)savedRel);
            FlushInstructionCache(GetCurrentProcess(), callAddr, 5);
            VirtualProtect(callAddr, 5, oldProt, &oldProt);
        }
    } __except (EXCEPTION_EXECUTE_HANDLER) {
    }
    *patchedFlag = FALSE;
}

static void CleanupAndRestore(void) {
    RestoreCallSite(g_bladeCallAddr, g_origBladeRel, &g_bladePatched);
    RestoreCallSite(g_gunCallAddr, g_origGunRel, &g_gunPatched);

    if (g_ring) {
        InterlockedExchange(&g_ring->hooks_active, 0);
        InterlockedExchange(&g_ring->blade_hook_ok, 0);
        InterlockedExchange(&g_ring->gun_hook_ok, 0);
        UnmapViewOfFile(g_ring);
        g_ring = NULL;
    }
    if (g_hMapFile) {
        CloseHandle(g_hMapFile);
        g_hMapFile = NULL;
    }
    if (g_hUnloadEvent) {
        CloseHandle(g_hUnloadEvent);
        g_hUnloadEvent = NULL;
    }
}

static DWORD WINAPI UnloadWatcherProc(LPVOID param) {
    (void)param;
    if (g_hUnloadEvent) {
        WaitForSingleObject(g_hUnloadEvent, INFINITE);
    }
    CleanupAndRestore();
    /* Small grace window so any in-flight hook call finishes returning to original code */
    Sleep(80);
    FreeLibraryAndExitThread(g_hModule, 0);
    return 0;
}

static BOOL InstallObserver(void) {
    DWORD pid = GetCurrentProcessId();
    wchar_t mapName[96];
    wchar_t evtName[96];
    _snwprintf_s(mapName, 96, _TRUNCATE, L"Local\\NornGe2rbDmgRing_%lu", (unsigned long)pid);
    _snwprintf_s(evtName, 96, _TRUNCATE, L"Local\\NornGe2rbUnload_%lu", (unsigned long)pid);

    g_hMapFile = CreateFileMappingW(
        INVALID_HANDLE_VALUE,
        NULL,
        PAGE_READWRITE,
        0,
        (DWORD)sizeof(NornDamageRing),
        mapName
    );
    if (!g_hMapFile) {
        return FALSE;
    }

    g_ring = (NornDamageRing *)MapViewOfFile(g_hMapFile, FILE_MAP_ALL_ACCESS, 0, 0, sizeof(NornDamageRing));
    if (!g_ring) {
        CloseHandle(g_hMapFile);
        g_hMapFile = NULL;
        return FALSE;
    }

    ZeroMemory(g_ring, sizeof(NornDamageRing));
    g_ring->magic    = RING_MAGIC;
    g_ring->version  = RING_VERSION;
    g_ring->capacity = RING_CAPACITY;
    g_ring->pid      = pid;

    uintptr_t base = (uintptr_t)GetModuleHandleW(NULL);
    g_origRecordDmg = (RecordDamageFn)(base + RVA_RECORD_DAMAGE);
    g_bladeCallAddr = (uint8_t *)(base + RVA_CALL_BLADE);
    g_gunCallAddr   = (uint8_t *)(base + RVA_CALL_GUN);

    /* Exact relative offsets from verified GE2RB.exe instructions */
    int32_t expectedBladeRel = (int32_t)((base + RVA_RECORD_DAMAGE) - ((base + RVA_CALL_BLADE) + 5u));
    int32_t expectedGunRel   = (int32_t)((base + RVA_RECORD_DAMAGE) - ((base + RVA_CALL_GUN) + 5u));

    g_bladePatched = PatchCallSite(g_bladeCallAddr, expectedBladeRel, (void *)Hook_BladeDamage, &g_origBladeRel);
    g_gunPatched   = PatchCallSite(g_gunCallAddr, expectedGunRel, (void *)Hook_GunDamage, &g_origGunRel);

    InterlockedExchange(&g_ring->blade_hook_ok, g_bladePatched ? 1 : 0);
    InterlockedExchange(&g_ring->gun_hook_ok, g_gunPatched ? 1 : 0);
    InterlockedExchange(&g_ring->hooks_active, (g_bladePatched || g_gunPatched) ? 1 : 0);

    if (!g_bladePatched && !g_gunPatched) {
        CleanupAndRestore();
        return FALSE;
    }

    g_hUnloadEvent = CreateEventW(NULL, TRUE, FALSE, evtName);
    if (g_hUnloadEvent) {
        ResetEvent(g_hUnloadEvent);
        g_hWatcherThread = CreateThread(NULL, 0, UnloadWatcherProc, NULL, 0, NULL);
        if (g_hWatcherThread) {
            CloseHandle(g_hWatcherThread);
            g_hWatcherThread = NULL;
        }
    }
    return TRUE;
}

BOOL APIENTRY DllMain(HMODULE hModule, DWORD ul_reason_for_call, LPVOID lpReserved) {
    if (ul_reason_for_call == DLL_PROCESS_ATTACH) {
        g_hModule = hModule;
        DisableThreadLibraryCalls(hModule);
        return InstallObserver();
    } else if (ul_reason_for_call == DLL_PROCESS_DETACH && !lpReserved) {
        CleanupAndRestore();
    }
    return TRUE;
}
