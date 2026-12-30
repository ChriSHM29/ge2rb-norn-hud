/*
 * NORN hit observer (32-bit DLL for GE2RB.exe)
 * --------------------------------------------
 * Changes nothing in the files of the game, the save or the fight. It wraps three 5-byte `CALL` instructions, calls the
 * original function every time with the same arguments, and writes down what happened in a shared-memory ring that the
 * overlay reads:
 *   1) a hit taking HP, `apply(enemy, slot, hit, out)`: 0x01F45D32. It only runs where the mission is hosted (or solo)
 *   2) poison taking HP, `poison(enemy)`: 0x01E7EF01
 *   3) a hit of this computer on its way, `send(enemy, out, hit)`: 0x01E7DC1F. A guest sends it to the host, and the
 *      damage that its own game computed is in `out`
 * 1 and 2 are the only places where the game lowers the HP of an enemy, so nothing has to be guessed there. A guest only
 * gets the HP back from the host, so 3 is all that its game knows about who hit. The card of each hit says the rest.
 *
 * What keeps the game safe:
 * - It checks the three calls and the start of the functions they call before touching anything: all of them or none.
 * - Each change is one atomic write inside one cache line, so another thread sees the old call or the new one.
 * - The DLL NEVER leaves the game. Off only puts the original calls back, because a thread stopped inside a hook must
 *   find it there when it goes on. The previous observer unloaded after 80 ms, which could close the game.
 * - The hooks take no locks and no memory, and reading the HP is guarded in case the enemy is gone after its last hit.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <stdint.h>
#include <stdio.h>

#define RING_MAGIC    0x334E524Eu /* "NRN3" */
#define RING_VERSION  7u
#define RING_CAPACITY 4096u
#define NOBODY        255u

#define ENEMY_UID     0x110u
#define ENEMY_HP      0x134u
#define ENEMY_POISON  0x1D0u /* u16, frames of poison left. The game does not keep who put it */
#define HIT_SLOT      0x0Eu
#define HIT_EFFECT    0x52u /* how good the hit was, in the two lower bits */
/* The card of the hit without its first pointers: part, number, attack values, effects and flags */
#define CARD_OFFSET   0x08u
#define CARD_SIZE     84u

enum { KIND_HIT = 1, KIND_POISON = 2, KIND_SENT = 3 };
enum { SITE_HIT, SITE_POISON, SITE_SENT, SITES };

#pragma pack(push, 1)
typedef struct HitEvent {
    uint32_t seq;     /* 1-based, written last: until then the reader skips it */
    uint32_t tick_ms; /* GetTickCount() */
    uint8_t  kind;
    uint8_t  slot;    /* party slot 0..3, or NOBODY */
    uint8_t  effect;  /* how good the hit was, NOBODY if it does not say */
    uint8_t  unused;
    uint32_t enemy;   /* its id */
    int32_t  damage;  /* what the game computed, before cutting it to the HP left */
    int32_t  before;  /* HP of the enemy */
    int32_t  after;
    uint16_t poison_before; /* so a hit that starts the poison, or renews it, can be told */
    uint16_t poison_after;
    uint8_t  card[CARD_SIZE]; /* not for KIND_POISON */
    uint8_t  reserved2[12];
} HitEvent;

typedef struct HitRing {
    uint32_t magic;
    uint32_t version;
    uint32_t capacity;
    volatile LONG write_seq;
    volatile LONG active; /* 1 while the calls are wrapped */
    uint32_t pid;
    uint32_t reserved[10];
    HitEvent events[RING_CAPACITY];
} HitRing;
#pragma pack(pop)

/* thiscall with three arguments: the enemy travels in ecx and the function takes the arguments off the stack */
typedef int(__fastcall *ApplyFn)(uint8_t *enemy, void *edx, int slot, void *hit, void *out);
typedef void(__cdecl *PoisonFn)(uint8_t *enemy);
/* thiscall with two arguments. The result starts with the damage and, at +4, whether there is any */
typedef void *(__fastcall *SendFn)(uint8_t *enemy, void *edx, uint8_t *out, const uint8_t *hit);

typedef struct Site {
    uint32_t call;   /* RVA of the CALL */
    uint32_t target; /* RVA of the function it calls */
    uint8_t  head[6];
} Site;

static const Site SITE[SITES] = {
    {0x01B45D32u, 0x01B49375u, {0x55, 0x89, 0xE5, 0x6A, 0xFF, 0x68}},
    {0x01A7EF01u, 0x01A7EFB1u, {0x55, 0x89, 0xE5, 0x51, 0x8B, 0x45}},
    {0x01A7DC1Fu, 0x01B43958u, {0x55, 0x89, 0xE5, 0x6A, 0xFF, 0x68}},
};

static uint8_t *g_base = NULL;
static HitRing *g_ring = NULL;
static HANDLE   g_off = NULL;
static HANDLE   g_on = NULL;
static ApplyFn  g_apply = NULL;
static PoisonFn g_poison = NULL;
static SendFn   g_send = NULL;

static void CopyCard(uint8_t *card, const uint8_t *hit) {
    __try {
        memcpy(card, hit + CARD_OFFSET, CARD_SIZE);
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        memset(card, 0, CARD_SIZE);
    }
}

static void Push(int kind, int slot, int effect, uint32_t enemy, int damage, int before, int after,
                 int poison_before, int poison_after, const uint8_t *hit) {
    LONG seq = InterlockedIncrement(&g_ring->write_seq);
    HitEvent *ev = &g_ring->events[(uint32_t)(seq - 1) & (RING_CAPACITY - 1u)];
    ev->seq = 0;
    MemoryBarrier();
    ev->tick_ms = GetTickCount();
    ev->kind = (uint8_t)kind;
    ev->slot = (slot >= 0 && slot <= 3) ? (uint8_t)slot : (uint8_t)NOBODY;
    ev->effect = (uint8_t)effect;
    ev->unused = 0;
    ev->enemy = enemy;
    ev->damage = damage;
    ev->before = before;
    ev->after = after;
    ev->poison_before = (uint16_t)poison_before;
    ev->poison_after = (uint16_t)poison_after;
    if (hit) CopyCard(ev->card, hit);
    else memset(ev->card, 0, CARD_SIZE);
    MemoryBarrier();
    ev->seq = (uint32_t)seq;
}

static int Read(const uint8_t *enemy, uint32_t offset, int otherwise) {
    __try {
        return *(const volatile int32_t *)(enemy + offset);
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return otherwise;
    }
}

static int __fastcall HookApply(uint8_t *enemy, void *edx, int slot, void *hit, void *out) {
    int before = Read(enemy, ENEMY_HP, 0);
    uint32_t id = (uint32_t)Read(enemy, ENEMY_UID, 0);
    int effect = Read(hit, HIT_EFFECT, NOBODY) & 0xFF;
    int poison = Read(enemy, ENEMY_POISON, 0) & 0xFFFF;
    int damage = g_apply(enemy, edx, slot, hit, out);
    int after = Read(enemy, ENEMY_HP, 0);
    int poisoned = Read(enemy, ENEMY_POISON, 0) & 0xFFFF;
    /* The last hit may give the enemy its HP back for another phase */
    if (after > before && damage > 0) after = before > damage ? before - damage : 0;
    if (after != before || poisoned > poison) Push(KIND_HIT, slot, effect, id, damage, before, after, poison, poisoned, hit);
    return damage;
}

static void __cdecl HookPoison(uint8_t *enemy) {
    int before = Read(enemy, ENEMY_HP, 0);
    uint32_t id = (uint32_t)Read(enemy, ENEMY_UID, 0);
    int after;
    g_poison(enemy);
    after = Read(enemy, ENEMY_HP, before);
    if (after != before) {
        int left = Read(enemy, ENEMY_POISON, 0) & 0xFFFF;
        Push(KIND_POISON, NOBODY, NOBODY, id, before - after, before, after, left, left, NULL);
    }
}

static void *__fastcall HookSend(uint8_t *enemy, void *edx, uint8_t *out, const uint8_t *hit) {
    int hp = Read(enemy, ENEMY_HP, 0);
    uint32_t id = (uint32_t)Read(enemy, ENEMY_UID, 0);
    int slot = Read(hit, HIT_SLOT, NOBODY) & 0xFF;
    void *result = g_send(enemy, edx, out, hit);
    int damage = Read(out, 0, 0);
    if (hp > 0 && damage > 0 && (Read(out, 4, 0) & 0xFF)) Push(KIND_SENT, slot, Read(out, 6, NOBODY) & 0xFF, id, damage, hp, hp, 0, 0, hit);
    return result;
}

static void *const HOOK[SITES] = {(void *)HookApply, (void *)HookPoison, (void *)HookSend};

static LONG Relative(const uint8_t *call, const void *target) {
    return (LONG)((uintptr_t)target - ((uintptr_t)call + 5u));
}

static BOOL IsAsExpected(int i) {
    const uint8_t *call = g_base + SITE[i].call;
    const uint8_t *target = g_base + SITE[i].target;
    __try {
        return call[0] == 0xE8 && *(const LONG *)(call + 1) == Relative(call, target)
            && memcmp(target, SITE[i].head, sizeof(SITE[i].head)) == 0
            && ((uintptr_t)(call + 1) >> 6) == ((uintptr_t)(call + 4) >> 6);
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return FALSE;
    }
}

/* Only writes if the call still is the one that has to be replaced */
static BOOL Point(int i, BOOL on) {
    uint8_t *call = g_base + SITE[i].call;
    LONG original = Relative(call, g_base + SITE[i].target);
    LONG hooked = Relative(call, HOOK[i]);
    LONG from = on ? original : hooked, to = on ? hooked : original;
    DWORD protection, ignored;
    BOOL done = FALSE;
    __try {
        if (!VirtualProtect(call, 5, PAGE_EXECUTE_READWRITE, &protection)) return FALSE;
        done = InterlockedCompareExchange((volatile LONG *)(call + 1), to, from) == from;
        FlushInstructionCache(GetCurrentProcess(), call, 5);
        VirtualProtect(call, 5, protection, &ignored);
    } __except (EXCEPTION_EXECUTE_HANDLER) {
    }
    return done;
}

static void Switch(BOOL on) {
    if (!on) InterlockedExchange(&g_ring->active, 0);
    for (int i = 0; i < SITES; i++) {
        if (Point(i, on) || !on) continue;
        while (--i >= 0) Point(i, FALSE);
        return;
    }
    if (on) InterlockedExchange(&g_ring->active, 1);
}

static DWORD WINAPI Watch(LPVOID unused) {
    HANDLE events[2] = {g_off, g_on};
    (void)unused;
    for (;;) {
        DWORD which = WaitForMultipleObjects(2, events, FALSE, INFINITE);
        if (which == WAIT_OBJECT_0) {
            if (g_ring->active) Switch(FALSE);
        } else if (which == WAIT_OBJECT_0 + 1) {
            if (!g_ring->active) Switch(TRUE);
        } else {
            return 0;
        }
    }
}

static BOOL Start(void) {
    DWORD pid = GetCurrentProcessId();
    wchar_t name[64];
    HANDLE file, thread;
    HMODULE pinned;

    g_base = (uint8_t *)GetModuleHandleW(NULL);
    for (int i = 0; i < SITES; i++)
        if (!IsAsExpected(i)) return FALSE;
    g_apply = (ApplyFn)(g_base + SITE[SITE_HIT].target);
    g_poison = (PoisonFn)(g_base + SITE[SITE_POISON].target);
    g_send = (SendFn)(g_base + SITE[SITE_SENT].target);

    _snwprintf_s(name, 64, _TRUNCATE, L"Local\\NornGe2rbHitRing_%lu", pid);
    file = CreateFileMappingW(INVALID_HANDLE_VALUE, NULL, PAGE_READWRITE, 0, sizeof(HitRing), name);
    if (!file) return FALSE;
    g_ring = (HitRing *)MapViewOfFile(file, FILE_MAP_ALL_ACCESS, 0, 0, sizeof(HitRing));
    _snwprintf_s(name, 64, _TRUNCATE, L"Local\\NornGe2rbHitsOff_%lu", pid);
    g_off = CreateEventW(NULL, FALSE, FALSE, name);
    _snwprintf_s(name, 64, _TRUNCATE, L"Local\\NornGe2rbHitsOn_%lu", pid);
    g_on = CreateEventW(NULL, FALSE, FALSE, name);
    if (!g_ring || !g_off || !g_on) return FALSE;
    g_ring->magic = RING_MAGIC;
    g_ring->version = RING_VERSION;
    g_ring->capacity = RING_CAPACITY;
    g_ring->pid = pid;

    /* From here on nobody can unload it, not even FreeLibrary */
    if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_PIN, (LPCWSTR)(void *)Watch, &pinned))
        return FALSE;
    thread = CreateThread(NULL, 0, Watch, NULL, 0, NULL);
    if (thread) {
        CloseHandle(thread);
        Switch(TRUE); /* without the thread nothing could switch it off */
    }
    return TRUE;
}

BOOL APIENTRY DllMain(HMODULE module, DWORD reason, LPVOID reserved) {
    (void)reserved;
    if (reason != DLL_PROCESS_ATTACH) return TRUE;
    DisableThreadLibraryCalls(module);
    return Start();
}
