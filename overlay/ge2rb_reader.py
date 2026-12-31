"""
100% Read-Only GE2RB.exe Telemetry Reader + PID-Locked Passive OCR Fallback.
- Zero DLL injection, zero writes to game memory, zero admin/UAC privileges required.
- Primary Track (Memory, <1ms): Reads GE2RB.exe's active accepted mission struct directly
  from its unique 64 MB game-data pool (offset +0x829A20: uint16 MissionID, uint8 flags,
  uint8 difficulty_0based, char title[160], char description[...]).
- Fallback Track (Passive OCR): Strictly locked to GE2RB.exe PID + active foreground window
  (impossible to ever read Chrome or IDE windows!).
"""
from __future__ import annotations

import ctypes
import ctypes.wintypes as wt
from dataclasses import dataclass
from difflib import SequenceMatcher
from pathlib import Path
import re
import struct
import subprocess
import tempfile
import threading
import time
from typing import Optional

from PIL import ImageEnhance, ImageGrab

from matcher import MissionMatcher, is_mission_confirm_screen, normalize_text

# Win32 Constants (Read-Only)
PROCESS_QUERY_INFORMATION = 0x0400
PROCESS_VM_READ = 0x0010
TH32CS_SNAPPROCESS = 0x00000002
MEM_COMMIT = 0x1000
MEM_PRIVATE = 0x20000
PAGE_READWRITE = 0x04
PAGE_NOACCESS = 0x01
PAGE_GUARD = 0x100

# Verified across GE2RB.exe restarts (32-bit WOW64):
# Unique 64 MB RW private game-data pool -> +0x829A20 holds active accepted mission struct:
#   +0x00: uint16 mission_id (0xFFFF when no mission accepted)
#   +0x02: uint8  flags
#   +0x03: uint8  difficulty_0based (0..14 -> Rank 1..15)
#   +0x04: uint8  reserved (0x00)
#   +0x05: char   title[0xA0]  (null-terminated ASCII English mission name)
#   +0xA5: char   description[0x240] (null-terminated ASCII mission description)
GAME_DATA_POOL_SIZE = 64 * 1024 * 1024
ACTIVE_MISSION_OFFSET = 0x829A20
PARTY_ROSTER_OFFSET = 0x06B9A5F
PARTY_SLOT_STRIDE = 0x1B1D8
# int16 room slot of a player block, relative to its name. Every PC stores its own player in block 0 and the
# others after it in slot order, so a block's position equals its room slot only for the host.
PARTY_SLOT_INDEX_DELTA = -0x4B
TITLE_FIELD_OFFSET = 5
# Local player's storage: item, material and gear slots of 0x94 bytes. +0x00 uint16 item id (0xFFFF = empty),
# +0x02 category, +0x04 uint16 amount, +0x20 ASCII name. Materials come first, gear from slot 1800 on.
STORAGE_OFFSET = 0x726170
STORAGE_STRIDE = 0x94
STORAGE_SLOTS = 3000
STORAGE_CATEGORIES = range(8, 22)
# Gear slots also hold up to 4 skills: uint16 skill id, uint8 level, uint8 flags
GEAR_CATEGORIES = (14, 15, 16, 17)
GEAR_SKILLS_OFFSET = 0x6E
# Abandoned God Arcs: a second list of the same 0x94 byte slots, 6000 slots after the storage. Category 22-24 is
# blade, gun or shield, +0x03 the class, and each holds one skill at +0x6E. Their +0x20 name is that of the skill.
# The class is only its icon: a skill goes into any gear of the category (tried in the game, a Long Blade one on a scythe).
ARCS_OFFSET = STORAGE_OFFSET + 6000 * STORAGE_STRIDE
ARCS_SLOTS = 1000
ARC_CATEGORIES = {22: 14, 23: 15, 24: 16}  # -> category of the gear that can take the skill
# +0x08 uint16 order in the game's lists (class, then rank), +0x0A uint16 storage slot, +0x1F uint8 rank,
# +0x60 7x uint16: slash, crush, pierce and blaze, freeze, spark, divine for blades
TITLE_FIELD_STRIDE = 0xA0

# Verified equipped God Arc slot offsets relative to each player block (PARTY_ROSTER_OFFSET + block * PARTY_SLOT_STRIDE)
# Each equipment record is 0x94 bytes: header (cat, sub) sits 0x1E bytes before the ASCII weapon name.
EQUIP_BLADE_NAME_OFFSET = 0x14D3
EQUIP_GUN_NAME_OFFSET = 0x1567
EQUIP_SHIELD_NAME_OFFSET = 0x15FB
EQUIP_HEADER_DELTA = -0x1E

BLADE_CLASS_BY_SUB = {
    0: "Short Blade",
    1: "Long Blade",
    2: "Buster Blade",
    3: "Boost Hammer",
    4: "Charge Spear",
    5: "Variant Scythe",
}

GUN_CLASS_BY_SUB = {
    0: "Sniper",
    1: "Assault",
    2: "Blast",
    3: "Shotgun",
}

SHIELD_CLASS_BY_SUB = {
    0: "Buckler",
    1: "Shield",
    2: "Tower Shield",
}

# Verified static GE2RB.exe (base 0x00400000) mission combat stat block & live field singletons
STATIC_BASE_DEFAULT = 0x00400000
RVA_MISSION_TIME_LIMIT = 0x013BDA14
RVA_LOCAL_TOTAL_DMG = 0x013BDA48

ELEMENTS = ("Blaze", "Freeze", "Spark", "Divine")


def weapon_elements(category: int, stats) -> list[str]:
    """
    Elements of a blade (14) or gun (15) from its 7 stats; the last 4 are the element levels.
    Every gun has the same base level in all four, so only the ones above it count.
    """
    levels = stats[3:7]
    base = {14: 0, 15: min(levels, default=0)}.get(category)
    return [] if base is None else [e for e, v in zip(ELEMENTS, levels) if v > base]


# Verified read-only static singletons (GE2RB.exe 32-bit WOW64, fixed image base 0x00400000):
# - g_pGodContext   = *(uint32*)0x017BE9A4 -> pSurv = *(uint32*)(pGod + 0x001B569C) -> iNow (+0x04), iMax (+0x08)
# - g_pEnemyManager = *(uint32*)0x016A6E78 (NULL in Lobby; non-NULL ONLY in Field/Combat!)
#   -> pImpl = *(uint32*)(pMgr + 0x28) -> std::vector<EnemyObject*> at (+0x48..+0x4C)
VA_GOD_CONTEXT = 0x017BE9A4
VA_ENEMY_MANAGER = 0x016A6E78
GOD_SURVIVAL_PTR_OFFSET = 0x001B569C
ENEMY_MGR_IMPL_OFFSET = 0x28
ENEMY_VEC_BEGIN_OFFSET = 0x48
ENEMY_MGR_GUEST_OFFSET = 0x116  # u8, 0 where the HP of the enemies is taken; a guest gets it from the host

# Verified EnemyObject / EnemyClass / RegionState offsets (from GetEnemyMaxHitPoint, GetEnemyGroupHitPointRatio,
# GetEnemyGroupRegionBreakRem, EnemyObject_to_EnemyInfo 0x01F4B2EC, RegionState::ctor 0x01F81AB1, DamageApply 0x01F43D02):
ENEMY_OBJ_UID = 0x110
ENEMY_OBJ_CLASS_PTR = 0x114
ENEMY_OBJ_REGIONS_BEG = 0x11C
ENEMY_OBJ_REGIONS_END = 0x120
ENEMY_OBJ_HP = 0x134
ENEMY_OBJ_BAD_STATUS_BASE = 0x1CC  # BadStatus[6], stride 0x10: +0x00 DB*, +0x04 uint16 active_ticks, +0x06 uint16 buildup
BAD_STATUS_STRIDE = 0x10
BAD_STATUS_COUNT = 6
BAD_STATUS_META = {
    0: ("venom", "VENOM"),
    1: ("hold", "HOLD"),
    2: ("bind", "BIND"),
    3: ("def_down", "DEF↓"),
    5: ("jammed", "JAMMED"),
}
ENEMY_OBJ_FLAGS = 0x254          # bit 2 (0x04) = Enraged (AngryDamageFactor applied); bit 1 (0x02) = Alert/Rage unified
ENEMY_CLASS_DB_PTR = 0x0C
ENEMY_CLASS_MAX_HP = 0xD4
ENEMY_CLASS_LOW_HP = 0xE8
ENEMY_DB_NAME_UTF32 = 0x94       # null-terminated UTF-32LE localized enemy name
REGION_STATE_SIZE = 0x24         # +0x00: RegionDef*, +0x18: cur_break_hp, +0x1F: is_broken
REGION_DEF_DB_PTR = 0x00         # UTF-32LE localized part name directly at *(RegionDef + 0x00)
REGION_DEF_MAX_BREAK_HP = 0x14   # > 0 iff breakable bond

SIZE_SORT_RANK = {
    "Large": 4,
    "God Arc Soldier": 3,
    "Medium": 2,
    "Small": 1,
}


class PROCESSENTRY32W(ctypes.Structure):
    _fields_ = [
        ("dwSize", wt.DWORD),
        ("cntUsage", wt.DWORD),
        ("th32ProcessID", wt.DWORD),
        ("th32DefaultHeapID", ctypes.POINTER(ctypes.c_ulong)),
        ("th32ModuleID", wt.DWORD),
        ("cntThreads", wt.DWORD),
        ("th32ParentProcessID", wt.DWORD),
        ("pcPriClassBase", wt.LONG),
        ("dwFlags", wt.DWORD),
        ("szExeFile", wt.WCHAR * 260),
    ]


class MEMORY_BASIC_INFORMATION(ctypes.Structure):
    _fields_ = [
        ("BaseAddress", ctypes.c_uint64),
        ("AllocationBase", ctypes.c_uint64),
        ("AllocationProtect", wt.DWORD),
        ("__alignment1", wt.DWORD),
        ("RegionSize", ctypes.c_uint64),
        ("State", wt.DWORD),
        ("Protect", wt.DWORD),
        ("Type", wt.DWORD),
        ("__alignment2", wt.DWORD),
    ]


_k32 = ctypes.windll.kernel32
_u32 = ctypes.windll.user32

_k32.CreateToolhelp32Snapshot.argtypes = [wt.DWORD, wt.DWORD]
_k32.CreateToolhelp32Snapshot.restype = wt.HANDLE
_k32.Process32FirstW.argtypes = [wt.HANDLE, ctypes.POINTER(PROCESSENTRY32W)]
_k32.Process32FirstW.restype = wt.BOOL
_k32.Process32NextW.argtypes = [wt.HANDLE, ctypes.POINTER(PROCESSENTRY32W)]
_k32.Process32NextW.restype = wt.BOOL
_k32.OpenProcess.argtypes = [wt.DWORD, wt.BOOL, wt.DWORD]
_k32.OpenProcess.restype = wt.HANDLE
_k32.GetExitCodeProcess.argtypes = [wt.HANDLE, ctypes.POINTER(wt.DWORD)]
_k32.GetExitCodeProcess.restype = wt.BOOL
_k32.CloseHandle.argtypes = [wt.HANDLE]
_k32.CloseHandle.restype = wt.BOOL
_k32.VirtualQueryEx.argtypes = [
    wt.HANDLE,
    ctypes.c_void_p,
    ctypes.POINTER(MEMORY_BASIC_INFORMATION),
    ctypes.c_size_t,
]
_k32.VirtualQueryEx.restype = ctypes.c_size_t
_k32.ReadProcessMemory.argtypes = [
    wt.HANDLE,
    ctypes.c_void_p,
    ctypes.c_void_p,
    ctypes.c_size_t,
    ctypes.POINTER(ctypes.c_size_t),
]
_k32.ReadProcessMemory.restype = wt.BOOL
_u32.GetWindowThreadProcessId.argtypes = [wt.HWND, ctypes.POINTER(wt.DWORD)]
_u32.GetWindowThreadProcessId.restype = wt.DWORD
_u32.GetForegroundWindow.restype = wt.HWND


def find_ge2rb_pid() -> Optional[int]:
    """Pure Win32 snapshot lookup for GE2RB.exe PID (~0.5ms, zero subprocesses)."""
    snap = _k32.CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0)
    if not snap or snap == ctypes.c_void_p(-1).value:
        return None
    try:
        pe = PROCESSENTRY32W()
        pe.dwSize = ctypes.sizeof(pe)
        if not _k32.Process32FirstW(snap, ctypes.byref(pe)):
            return None
        while True:
            if pe.szExeFile.lower() == "ge2rb.exe":
                return int(pe.th32ProcessID)
            if not _k32.Process32NextW(snap, ctypes.byref(pe)):
                break
    finally:
        _k32.CloseHandle(snap)
    return None


def get_ge2rb_window_info(target_pid: Optional[int] = None) -> dict:
    """
    Strictly PID-locked GE2RB.exe window geometry + foreground state.
    Impossible to ever match Chrome, Edge, or Antigravity windows!
    """
    pid = target_pid or find_ge2rb_pid()
    if not pid:
        return {"running": False, "pid": None, "rect": None, "foreground": False, "hwnd": None}

    found = []
    WNDENUMPROC = ctypes.WINFUNCTYPE(wt.BOOL, wt.HWND, wt.LPARAM)

    def cb(hwnd, _lparam):
        if not _u32.IsWindowVisible(hwnd):
            return True
        wpid = wt.DWORD(0)
        _u32.GetWindowThreadProcessId(hwnd, ctypes.byref(wpid))
        if int(wpid.value) != pid:
            return True
        rect = wt.RECT()
        if _u32.GetWindowRect(hwnd, ctypes.byref(rect)):
            w = rect.right - rect.left
            h = rect.bottom - rect.top
            if w >= 400 and h >= 300:
                found.append((int(hwnd), [rect.left, rect.top, rect.right, rect.bottom]))
                return False
        return True

    try:
        _u32.EnumWindows(WNDENUMPROC(cb), 0)
    except Exception:
        pass

    fg_hwnd = _u32.GetForegroundWindow()
    fg_pid = wt.DWORD(0)
    if fg_hwnd:
        _u32.GetWindowThreadProcessId(fg_hwnd, ctypes.byref(fg_pid))

    hwnd = found[0][0] if found else None
    rect = found[0][1] if found else None
    return {
        "running": True,
        "pid": pid,
        "rect": rect,
        "foreground": int(fg_pid.value) == pid,
        "hwnd": hwnd,
    }


class WinRTOcrFallback:
    """Lazy persistent PowerShell WinRT OCR worker — only started if fallback OCR is invoked."""

    def __init__(self, script_path: Path):
        self.script_path = script_path
        self.proc = None
        self.lock = threading.Lock()
        self.ready = False

    def start(self) -> bool:
        with self.lock:
            if self.proc and self.proc.poll() is None and self.ready:
                return True
            try:
                creationflags = getattr(subprocess, "CREATE_NO_WINDOW", 0)
                self.proc = subprocess.Popen(
                    ["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", str(self.script_path)],
                    stdin=subprocess.PIPE,
                    stdout=subprocess.PIPE,
                    stderr=subprocess.PIPE,
                    text=True,
                    encoding="utf-8",
                    creationflags=creationflags,
                )
                line = self.proc.stdout.readline().strip()
                self.ready = line == "READY"
                return self.ready
            except Exception:
                self.ready = False
                return False

    def recognize_image(self, image_path: Path) -> list[str]:
        if not self.ready and not self.start():
            return []
        with self.lock:
            if not self.proc or self.proc.poll() is not None:
                self.ready = False
                return []
            try:
                self.proc.stdin.write(str(image_path.resolve()) + "\n")
                self.proc.stdin.flush()
                resp = self.proc.stdout.readline().strip()
                if resp.startswith("OK:"):
                    return [p.strip() for p in resp[3:].split(" || ") if p.strip()]
            except Exception:
                self.ready = False
        return []

    def stop(self):
        with self.lock:
            if self.proc and self.proc.poll() is None:
                try:
                    self.proc.stdin.write("EXIT\n")
                    self.proc.stdin.flush()
                    self.proc.wait(timeout=1.5)
                except Exception:
                    try:
                        self.proc.kill()
                    except Exception:
                        pass
            self.proc = None
            self.ready = False


@dataclass
class MemoryReadResult:
    game_running: bool
    pid: Optional[int]
    pool_found: bool
    has_active_mission: bool
    raw_mission_id: Optional[int]
    raw_rank: Optional[int]
    raw_title: str
    raw_description: str
    matched_mission: Optional[dict]
    confidence: int
    latency_ms: float
    source: str  # "memory" | "memory_standby" | "ocr" | "offline" | "error"
    detail: str


class Ge2rbTelemetryReader:
    """
    Read-only external GE2RB.exe mission telemetry reader with automatic PID-locked OCR fallback.
    """

    def __init__(self, missions: list[dict], aragami: list[dict], ocr_script_path: Path):
        self.missions = missions
        self.aragami = aragami
        self.aragami_by_id = {a["id"]: a for a in aragami}
        self.matcher = MissionMatcher(missions, aragami)
        self.ocr = WinRTOcrFallback(ocr_script_path)

        # Build fast normalized title index for exact memory-title resolution
        self._by_norm_title: dict[str, list[dict]] = {}
        self._ascii_titles: dict[bytes, list[dict]] = {}
        for m in missions:
            nt = normalize_text(m["name"])
            self._by_norm_title.setdefault(nt, []).append(m)
            ab = m["name"].encode("ascii", errors="ignore")
            if len(ab) >= 4:
                self._ascii_titles.setdefault(ab, []).append(m)

        # Fast normalized Aragami name lookup (both full name and base name without parenthetical variant)
        self._aragami_by_norm: dict[str, list[dict]] = {}
        self._aragami_by_base: dict[str, list[dict]] = {}
        for a in aragami:
            nm = normalize_text(a["name"])
            if nm:
                self._aragami_by_norm.setdefault(nm, []).append(a)
            base_nm = normalize_text(re.sub(r"\s*\([^)]*\)", "", a["name"]))
            if base_nm:
                self._aragami_by_base.setdefault(base_nm, []).append(a)
        # Number the game gives to each kind of Aragami, with its name there
        self._aragami_by_family = {int(f): (a, name) for a in aragami for f, name in (a.get("families") or {}).items()}

        self._lock = threading.Lock()
        self._cached_pid: Optional[int] = None
        self._handle: Optional[int] = None
        self._pool_base: Optional[int] = None
        self._struct_offset: int = ACTIVE_MISSION_OFFSET
        self._last_dynamic_scan: float = 0.0
        self._ocr_seq = 0
        self._tmp_dir = Path(tempfile.gettempdir())
        self._status_tick_hz: float = 30.0
        self._status_tick_obs: dict[tuple[int, int], tuple[int, float]] = {}

    def close(self):
        with self._lock:
            self._detach()
        self.ocr.stop()

    def _detach(self):
        if self._handle:
            try:
                _k32.CloseHandle(self._handle)
            except Exception:
                pass
        self._handle = None
        self._cached_pid = None
        self._pool_base = None
        self._struct_offset = ACTIVE_MISSION_OFFSET

    def _is_handle_alive(self) -> bool:
        if not self._handle:
            return False
        code = wt.DWORD(0)
        return bool(_k32.GetExitCodeProcess(self._handle, ctypes.byref(code)) and code.value == 259)

    def _ensure_attached(self) -> tuple[bool, Optional[int], str]:
        # Fast path (~0.02ms): avoid walking process table when already attached to live GE2RB.exe!
        if self._cached_pid and self._handle and self._pool_base and self._is_handle_alive():
            probe = self._read_bytes(self._pool_base + self._struct_offset, 16)
            if probe is not None:
                return True, self._cached_pid, "attached"
            self._detach()

        pid = find_ge2rb_pid()
        if not pid:
            if self._handle:
                self._detach()
            return False, None, "GE2RB.exe not running"

        if self._cached_pid != pid:
            self._detach()

        h = _k32.OpenProcess(PROCESS_QUERY_INFORMATION | PROCESS_VM_READ, False, pid)
        if not h:
            return False, pid, f"Read-only OpenProcess denied (err={ctypes.GetLastError()})"

        self._handle = h
        self._cached_pid = pid
        pool = self._locate_64mb_pool(h)
        if not pool:
            return True, pid, "Game initializing (64MB data pool not allocated yet)"
        self._pool_base = pool
        self._struct_offset = ACTIVE_MISSION_OFFSET
        return True, pid, "attached"

    def _locate_64mb_pool(self, handle: int) -> Optional[int]:
        """Find GE2RB.exe's unique 64.00 MB MEM_PRIVATE PAGE_READWRITE game-data pool."""
        mbi = MEMORY_BASIC_INFORMATION()
        addr = 0
        candidates = []
        while addr < 0x7FFFFFFF:
            if not _k32.VirtualQueryEx(handle, ctypes.c_void_p(addr), ctypes.byref(mbi), ctypes.sizeof(mbi)):
                break
            if mbi.RegionSize == 0:
                break
            if (
                mbi.State == MEM_COMMIT
                and mbi.Type == MEM_PRIVATE
                and (mbi.Protect & 0xFF) == PAGE_READWRITE
                and not (mbi.Protect & (PAGE_NOACCESS | PAGE_GUARD))
            ):
                if mbi.RegionSize == GAME_DATA_POOL_SIZE:
                    return int(mbi.BaseAddress)
                if 60 * 1024 * 1024 <= mbi.RegionSize <= 68 * 1024 * 1024:
                    candidates.append(int(mbi.BaseAddress))
            next_addr = mbi.BaseAddress + mbi.RegionSize
            if next_addr <= addr:
                break
            addr = next_addr
        return candidates[0] if candidates else None

    def _read_bytes(self, address: int, size: int) -> Optional[bytes]:
        if not self._handle or address < 0x10000 or address > 0x7FFF0000:
            return None
        buf = ctypes.create_string_buffer(size)
        rd = ctypes.c_size_t(0)
        ok = _k32.ReadProcessMemory(self._handle, ctypes.c_void_p(address), buf, size, ctypes.byref(rd))
        if not ok or rd.value < size:
            return None
        return buf.raw[: rd.value]

    def _read_u32(self, address: int) -> int:
        raw = self._read_bytes(address, 4)
        return struct.unpack_from("<I", raw, 0)[0] if raw else 0

    def _read_i32(self, address: int) -> int:
        raw = self._read_bytes(address, 4)
        return struct.unpack_from("<i", raw, 0)[0] if raw else 0

    def _read_utf32_str(self, address: int, max_chars: int = 40) -> str:
        raw = self._read_bytes(address, max_chars * 4)
        if not raw:
            return ""
        cps = struct.unpack(f"<{len(raw) // 4}I", raw)
        chars: list[str] = []
        for cp in cps:
            if cp == 0:
                break
            if 32 <= cp < 0x110000 and not (0xD800 <= cp <= 0xDFFF):
                chars.append(chr(cp))
        return "".join(chars).strip()

    def _match_aragami(self, raw_name: str, preferred_ids: Optional[set[str]] = None, family: int = 0) -> Optional[dict]:
        """Resolve live in-game EnemyDB name to its exact aragami.json record (preferring mission targets)."""
        norm = normalize_text(raw_name)
        if not norm:
            return None

        # The number tells apart the ones that share a name, such as the three Fallen Zygote. Only if the name fits too
        record, name = self._aragami_by_family.get(family, (None, ""))
        if record and normalize_text(name) == norm:
            return record

        pref = preferred_ids or set()
        # 1. Exact full-name match
        exact = self._aragami_by_norm.get(norm)
        if exact:
            for a in exact:
                if a["id"] in pref:
                    return a
            return exact[0]

        # 2. Base-name match (disambiguates e.g. 'Fallen Cocoon Maiden' -> Blaze/Freeze variant via active mission!)
        base_norm = normalize_text(re.sub(r"\s*\([^)]*\)", "", raw_name))
        base_hits = self._aragami_by_base.get(base_norm)
        if base_hits:
            for a in base_hits:
                if a["id"] in pref:
                    return a
            return base_hits[0]

        # 3. Mission-scoped fuzzy fallback first, then global fuzzy fallback
        best_a = None
        best_score = 0.0
        search_pool = [self.aragami_by_id[i] for i in pref if i in self.aragami_by_id] + self.aragami
        seen: set[str] = set()
        for a in search_pool:
            if a["id"] in seen:
                continue
            seen.add(a["id"])
            an = normalize_text(a["name"])
            ab = normalize_text(re.sub(r"\s*\([^)]*\)", "", a["name"]))
            r = max(SequenceMatcher(None, norm, an).ratio(), SequenceMatcher(None, base_norm, ab).ratio())
            if a["id"] in pref:
                r += 0.08
            if r > best_score:
                best_score = r
                best_a = a
        return best_a if best_score >= 0.80 else None

    @staticmethod
    def _extract_cstr(buf: bytes) -> str:
        end = buf.find(b"\x00")
        raw = buf[:end] if end != -1 else buf
        if not raw:
            return ""
        # Reject binary garbage (allow ASCII printable + newline/tab)
        printable = sum(1 for b in raw if 32 <= b < 127 or b in (9, 10, 13))
        if printable / len(raw) < 0.9:
            return ""
        return raw.decode("latin-1", errors="ignore").strip()

    def resolve_mission_from_memory(self, raw_title: str, rank_hint: Optional[int], raw_desc: str) -> tuple[Optional[dict], int]:
        nt = normalize_text(raw_title)
        if not nt:
            return None, 0

        candidates = self._by_norm_title.get(nt)
        if not candidates:
            # Fuzzy fallback for punctuation/apostrophe or minor localization differences
            best_m = None
            best_r = 0.0
            for k, mlist in self._by_norm_title.items():
                if abs(len(k) - len(nt)) > 5:
                    continue
                r = SequenceMatcher(None, nt, k).ratio()
                if r > best_r:
                    best_r = r
                    best_m = mlist
            if best_m and best_r >= 0.86:
                candidates = best_m
            else:
                return None, 0

        if len(candidates) == 1:
            return candidates[0], 100

        # Multiple missions share the same English title (e.g. Standard vs Hard / Extra) — disambiguate!
        desc_norm = normalize_text(raw_desc)
        best_c = candidates[0]
        best_score = -999.0
        for m in candidates:
            score = 0.0
            if rank_hint is not None and m.get("rank") == rank_hint:
                score += 30.0
            elif rank_hint is not None and m.get("rank") is not None:
                score -= abs(m["rank"] - rank_hint) * 2.0

            field_n = normalize_text(m.get("field", ""))
            if field_n and field_n in desc_norm:
                score += 18.0

            for tid in m.get("targetIds", []):
                ar = self.aragami_by_id.get(tid)
                if ar:
                    an = normalize_text(ar["name"])
                    if an and an in desc_norm:
                        score += 12.0

            if m.get("category") == "Standard":
                score += 1.0
            if score > best_score:
                best_score = score
                best_c = m

        return best_c, 99

    def _dynamic_rescan_pool(self) -> Optional[int]:
        """
        Safety fallback if a game update ever shifted +0x829A20 inside the 64 MB pool:
        scans the 64 MB pool (rate-limited to once every 15s) for the unique 0xA0-stride
        active mission struct `[u16 id][u8][u8 diff][0x00][title\0...0xA0][desc]`.
        """
        now = time.monotonic()
        if not self._pool_base or (now - self._last_dynamic_scan) < 15.0:
            return None
        self._last_dynamic_scan = now
        # Search in 8MB slices for `0x00 * 64` boundaries followed by ASCII description
        chunk_sz = 8 * 1024 * 1024
        for off in range(0, GAME_DATA_POOL_SIZE, chunk_sz):
            data = self._read_bytes(self._pool_base + off, min(chunk_sz, GAME_DATA_POOL_SIZE - off))
            if not data:
                continue
            # Jump over long zero padding blocks quickly using C-level find
            for m in re.finditer(rb"([A-Za-z0-9][A-Za-z0-9 '\-:,!\.\?]{3,56})\x00{64,156}([A-Za-z\"][A-Za-z0-9 '\-:,!\.\?\n]{16,80})", data):
                if (m.start(2) - m.start(1)) != TITLE_FIELD_STRIDE:
                    continue
                tb = m.group(1)
                if tb in self._ascii_titles and m.start(1) >= TITLE_FIELD_OFFSET:
                    return off + m.start(1) - TITLE_FIELD_OFFSET
        return None

    def poll_memory(self, force_rescan: bool = False) -> MemoryReadResult:
        """Fast (~0.05-1ms) read-only poll of GE2RB.exe's active accepted mission."""
        t0 = time.perf_counter()
        with self._lock:
            ok, pid, msg = self._ensure_attached()
            if not ok:
                return MemoryReadResult(
                    game_running=bool(pid),
                    pid=pid,
                    pool_found=False,
                    has_active_mission=False,
                    raw_mission_id=None,
                    raw_rank=None,
                    raw_title="",
                    raw_description="",
                    matched_mission=None,
                    confidence=0,
                    latency_ms=round((time.perf_counter() - t0) * 1000, 2),
                    source="offline" if not pid else "error",
                    detail=msg,
                )

            if not self._pool_base:
                return MemoryReadResult(
                    game_running=True,
                    pid=pid,
                    pool_found=False,
                    has_active_mission=False,
                    raw_mission_id=None,
                    raw_rank=None,
                    raw_title="",
                    raw_description="",
                    matched_mission=None,
                    confidence=0,
                    latency_ms=round((time.perf_counter() - t0) * 1000, 2),
                    source="memory_standby",
                    detail=msg,
                )

            raw = self._read_bytes(self._pool_base + self._struct_offset, 768)
            if not raw:
                self._detach()
                return MemoryReadResult(
                    game_running=True,
                    pid=pid,
                    pool_found=False,
                    has_active_mission=False,
                    raw_mission_id=None,
                    raw_rank=None,
                    raw_title="",
                    raw_description="",
                    matched_mission=None,
                    confidence=0,
                    latency_ms=round((time.perf_counter() - t0) * 1000, 2),
                    source="error",
                    detail="Re-attaching to GE2RB.exe pool...",
                )

            mission_id = struct.unpack_from("<H", raw, 0)[0]
            diff_byte = raw[3]
            rank_hint = (diff_byte + 1) if 0 <= diff_byte <= 14 else None

            # 0xFFFF = explicitly initialized "No Active Mission" sentinel in GE2RB!
            if mission_id == 0xFFFF:
                return MemoryReadResult(
                    game_running=True,
                    pid=pid,
                    pool_found=True,
                    has_active_mission=False,
                    raw_mission_id=None,
                    raw_rank=None,
                    raw_title="",
                    raw_description="",
                    matched_mission=None,
                    confidence=0,
                    latency_ms=round((time.perf_counter() - t0) * 1000, 2),
                    source="memory_standby",
                    detail="Connected to GE2RB.exe (No mission accepted yet)",
                )

            title = self._extract_cstr(raw[TITLE_FIELD_OFFSET : TITLE_FIELD_OFFSET + TITLE_FIELD_STRIDE])
            desc = self._extract_cstr(raw[TITLE_FIELD_OFFSET + TITLE_FIELD_STRIDE : 768])

            if not title and force_rescan:
                new_off = self._dynamic_rescan_pool()
                if new_off is not None:
                    self._struct_offset = new_off
                    raw2 = self._read_bytes(self._pool_base + self._struct_offset, 768)
                    if raw2:
                        mission_id = struct.unpack_from("<H", raw2, 0)[0]
                        diff_byte = raw2[3]
                        rank_hint = (diff_byte + 1) if 0 <= diff_byte <= 14 else None
                        title = self._extract_cstr(raw2[TITLE_FIELD_OFFSET : TITLE_FIELD_OFFSET + TITLE_FIELD_STRIDE])
                        desc = self._extract_cstr(raw2[TITLE_FIELD_OFFSET + TITLE_FIELD_STRIDE : 768])

            if not title:
                return MemoryReadResult(
                    game_running=True,
                    pid=pid,
                    pool_found=True,
                    has_active_mission=False,
                    raw_mission_id=mission_id if mission_id != 0 else None,
                    raw_rank=rank_hint,
                    raw_title="",
                    raw_description="",
                    matched_mission=None,
                    confidence=0,
                    latency_ms=round((time.perf_counter() - t0) * 1000, 2),
                    source="memory_standby",
                    detail="Connected to GE2RB.exe · waiting for accepted mission",
                )

            matched, conf = self.resolve_mission_from_memory(title, rank_hint, desc)
            dt = round((time.perf_counter() - t0) * 1000, 2)
            return MemoryReadResult(
                game_running=True,
                pid=pid,
                pool_found=True,
                has_active_mission=True,
                raw_mission_id=mission_id,
                raw_rank=rank_hint,
                raw_title=title,
                raw_description=desc,
                matched_mission=matched,
                confidence=conf,
                latency_ms=dt,
                source="memory",
                detail=f"MEM · ID #{mission_id} ({dt:.1f}ms)" if matched else f"MEM saw '{title}' (unmapped)",
            )

    def read_party_and_combat_meta(self) -> dict:
        """
        100% read-only lookup of:
        - Live 4-slot party names (e.g. Slot 0=Eclair, Slot 1=Shopo, Slot 2=Livie)
        - Local player room slot (0..3; 0 = host), the same index the game uses to report damage
        - Game's built-in local total mission damage counter (resets to 0 on every new hunt!)
        """
        with self._lock:
            if not self._handle or not self._pool_base or not self._is_handle_alive():
                return {"names": {}, "localSlot": 0, "localTotalDmg": 0}

            roster = self._pool_base + PARTY_ROSTER_OFFSET
            slot_raw = self._read_bytes(roster + PARTY_SLOT_INDEX_DELTA, 2)
            local_slot = struct.unpack("<h", slot_raw)[0] if slot_raw else 0
            if not 0 <= local_slot < 4:
                local_slot = 0

            names: dict[int, str] = {}
            npcs: list[int] = []
            for slot in range(4):
                # Same slot -> block mapping as the game's own lookup (0x01F8E17A)
                block = 0 if slot == local_slot else (slot + 1 if slot < local_slot else slot)
                raw = self._read_bytes(roster + block * PARTY_SLOT_STRIDE, 32)
                if raw:
                    name = self._extract_cstr(raw)
                    if name:
                        # Capitalize lowercase GE2RB NPC codenames (e.g. "livie" -> "Livie") while preserving player casing
                        if name.islower():
                            name = name.capitalize()
                            npcs.append(slot)
                        names[slot] = name

            local_total = max(0, self._read_i32(STATIC_BASE_DEFAULT + RVA_LOCAL_TOTAL_DMG))
            return {"names": names, "npcs": npcs, "localSlot": local_slot, "localTotalDmg": local_total}

    def read_storage(self) -> Optional[tuple[dict[int, int], list[dict]]]:
        """
        100% read-only look at the player's storage, None if unreadable:
        amounts of everything (item id -> amount) and every God Arc part or unit with its skills.
        """
        worn = set()
        with self._lock:
            if not self._handle or not self._pool_base or not self._is_handle_alive():
                return None
            raw = self._read_bytes(self._pool_base + STORAGE_OFFSET, STORAGE_STRIDE * STORAGE_SLOTS)
            # Blade, gun, shield and two units, copied from their storage slots
            block = self._pool_base + PARTY_ROSTER_OFFSET + EQUIP_BLADE_NAME_OFFSET - 0x20
            equipped = self._read_bytes(block, STORAGE_STRIDE * 5) or b""
        if not raw:
            return None
        stock: dict[int, int] = {}
        gear: list[dict] = []
        for at in range(0, len(equipped), STORAGE_STRIDE):
            worn.add((struct.unpack_from("<H", equipped, at)[0], struct.unpack_from("<H", equipped, at + 0x0A)[0]))
        for at in range(0, len(raw), STORAGE_STRIDE):
            item_id, category, _, amount = struct.unpack_from("<HBBH", raw, at)
            if item_id in (0, 0xFFFF):
                continue
            # Anything else here means the block is not the storage (title screen, save loading)
            if category not in STORAGE_CATEGORIES or not 32 <= raw[at + 0x20] < 127:
                break
            if amount:
                stock[item_id] = stock.get(item_id, 0) + amount
            if amount and category in GEAR_CATEGORIES:
                slots = [struct.unpack_from("<HB", raw, at + GEAR_SKILLS_OFFSET + 4 * i) for i in range(4)]
                gear.append(
                    {
                        "id": item_id,
                        "name": raw[at + 0x20 : at + 0x60].split(b"\0")[0].decode("utf-8", "replace"),
                        "category": category,
                        "sub": raw[at + 3],
                        "order": struct.unpack_from("<H", raw, at + 8)[0],
                        "slot": struct.unpack_from("<H", raw, at + 0x0A)[0],
                        "rank": raw[at + 0x1F],
                        "stats": list(struct.unpack_from("<7H", raw, at + 0x60)),
                        "equipped": (item_id, struct.unpack_from("<H", raw, at + 0x0A)[0]) in worn,
                        "skills": [(skill, level) for skill, level in slots if skill and level],
                    }
                )
        return (stock, gear) if stock else None

    def read_arcs(self) -> Optional[list[dict]]:
        """100% read-only look at the player's Abandoned God Arcs, None if unreadable: gear type, class, skill and level."""
        with self._lock:
            if not self._handle or not self._pool_base or not self._is_handle_alive():
                return None
            raw = self._read_bytes(self._pool_base + ARCS_OFFSET, STORAGE_STRIDE * ARCS_SLOTS)
        if not raw:
            return None
        arcs = []
        for at in range(0, len(raw), STORAGE_STRIDE):
            item_id, category, sub = struct.unpack_from("<HBB", raw, at)
            if item_id == 0xFFFF:  # used or dismantled: the slot keeps the old skill
                continue
            if category not in ARC_CATEGORIES:  # past the last slot ever used
                break
            skill, level = struct.unpack_from("<HB", raw, at + GEAR_SKILLS_OFFSET)
            if skill and 1 <= level <= 10:
                order = struct.unpack_from("<H", raw, at + 8)[0]  # grows with each one obtained
                arcs.append({"category": ARC_CATEGORIES[category], "sub": sub, "skill": skill, "level": level, "order": order})
        return arcs

    def read_equipped_gear(self) -> dict:
        """
        100% read-only detection of the local player's equipped Blade, Gun, and Shield
        (both exact weapon names and GE2RB weapon classes) directly from the 64 MB pool.
        """
        empty = {
            "synced": False,
            "bladeClass": None,
            "bladeName": "",
            "bladeElements": [],
            "bladeTypes": [],
            "bladeStats": [],
            "gunClass": None,
            "gunName": "",
            "gunElements": [],
            "shieldClass": None,
            "shieldName": "",
        }
        with self._lock:
            if not self._handle or not self._pool_base or not self._is_handle_alive():
                return empty

            # Block 0 is always this PC's own player, whatever their room slot is
            slot_base = self._pool_base + PARTY_ROSTER_OFFSET

            def read_equip_slot(name_off: int, expected_cat: int, sub_map: dict[int, str]):
                hdr = self._read_bytes(slot_base + name_off + EQUIP_HEADER_DELTA, 2)
                raw_name = self._read_bytes(slot_base + name_off, 48)
                raw_stats = self._read_bytes(slot_base + name_off + 0x40, 14)
                if not hdr or not raw_name or not raw_stats:
                    return None, "", [], [], []
                cat, sub = hdr[0], hdr[1]
                name = self._extract_cstr(raw_name)
                if cat != expected_cat:
                    return None, name, [], [], []
                stats = struct.unpack("<7H", raw_stats)
                types = [t for t, v in zip(("Sunder", "Crush", "Pierce"), stats) if v > 0]
                return sub_map.get(sub), name, weapon_elements(cat, stats), types, list(stats)

            blade_cls, blade_name, blade_elements, blade_types, blade_stats = read_equip_slot(EQUIP_BLADE_NAME_OFFSET, 0x0E, BLADE_CLASS_BY_SUB)
            gun_cls, gun_name, gun_elements, _, _ = read_equip_slot(EQUIP_GUN_NAME_OFFSET, 0x0F, GUN_CLASS_BY_SUB)
            shield_cls, shield_name, _, _, _ = read_equip_slot(EQUIP_SHIELD_NAME_OFFSET, 0x10, SHIELD_CLASS_BY_SUB)

            return {
                "synced": bool(blade_cls or gun_cls),
                "bladeClass": blade_cls,
                "bladeName": blade_name,
                "bladeElements": blade_elements,
                "bladeTypes": blade_types,
                "bladeStats": blade_stats,
                "gunClass": gun_cls,
                "gunName": gun_name,
                "gunElements": gun_elements,
                "shieldClass": shield_cls,
                "shieldName": shield_name,
            }

    def read_enemy_hp(self) -> Optional[tuple[bool, list[tuple[int, int]]]]:
        """
        Whether this game is the one that takes the HP (solo or hosting), and the id and HP of every enemy. None out of a
        mission. In as few reads as possible: it runs about 40 times per second.
        """
        with self._lock:
            if not self._handle or not self._pool_base:
                return None
            manager = self._read_u32(VA_ENEMY_MANAGER)
            if not 0x10000 <= manager < 0x7FFF0000:
                return None
            impl = self._read_u32(manager + ENEMY_MGR_IMPL_OFFSET)
            size = ENEMY_MGR_GUEST_OFFSET + 1 - ENEMY_VEC_BEGIN_OFFSET
            head = self._read_bytes(impl + ENEMY_VEC_BEGIN_OFFSET, size) if 0x10000 <= impl < 0x7FFF0000 else None
            if not head:
                return False, []
            hosting = head[-1] == 0
            begin, end = struct.unpack_from("<II", head)
            size = end - begin
            if not (0x10000 <= begin <= end < 0x7FFF0000 and size % 4 == 0 and size <= 256):
                return hosting, []
            raw = self._read_bytes(begin, size) if size else None
            out = []
            for enemy in struct.unpack(f"<{size // 4}I", raw) if raw else ():
                core = self._read_bytes(enemy + ENEMY_OBJ_UID, ENEMY_OBJ_HP - ENEMY_OBJ_UID + 4)
                if core and 0x10000 <= struct.unpack_from("<I", core, ENEMY_OBJ_CLASS_PTR - ENEMY_OBJ_UID)[0] < 0x7FFF0000:
                    out.append((struct.unpack_from("<I", core, 0)[0], max(0, struct.unpack_from("<i", core, ENEMY_OBJ_HP - ENEMY_OBJ_UID)[0])))
            return hosting, out

    def read_combat_field_state(self, preferred_aragami_ids: Optional[set[str]] = None) -> dict:
        """
        100% read-only live Field/Combat telemetry directly from GE2RB.exe (<0.3ms):
        - inField: True while inside a mission field (g_pEnemyManager != NULL)
        - survivalPhase / survivalTotal: 1-based active wave in multi-phase Survival missions
        - enemies[]: exact live HP / Max HP, live Bond durability & break state, live Enraged & Status ailments
        """
        empty = {
            "inField": False,
            "missionTimeLimitSec": 0,
            "survivalPhase": 0,
            "survivalTotal": 0,
            "enemies": [],
            "aliveCount": 0,
            "totalCount": 0,
        }
        with self._lock:
            if not self._handle or not self._pool_base or not self._is_handle_alive():
                return empty

            # 1. Read mission time limit & Survival Phase counter (0x017BDA0C omitted: holds prior mission clear time)
            time_limit_sec = 0
            tl = self._read_i32(STATIC_BASE_DEFAULT + RVA_MISSION_TIME_LIMIT)
            if tl > 0:
                time_limit_sec = tl

            surv_phase = 0
            surv_total = 0
            p_god = self._read_u32(VA_GOD_CONTEXT)
            if 0x10000 <= p_god < 0x7FFF0000:
                p_surv = self._read_u32(p_god + GOD_SURVIVAL_PTR_OFFSET)
                if 0x10000 <= p_surv < 0x7FFF0000:
                    sraw = self._read_bytes(p_surv + 4, 8)
                    if sraw:
                        i_now, i_max = struct.unpack_from("<ii", sraw, 0)
                        if 1 < i_max <= 20 and 0 <= i_now < i_max:
                            surv_phase = i_now + 1
                            surv_total = i_max

            # 2. Check g_pEnemyManager (NULL in Lobby, valid pointer ONLY in Field/Combat!)
            p_mgr = self._read_u32(VA_ENEMY_MANAGER)
            if not (0x10000 <= p_mgr < 0x7FFF0000):
                return {
                    **empty,
                    "missionTimeLimitSec": time_limit_sec,
                    "survivalPhase": surv_phase,
                    "survivalTotal": surv_total,
                }

            p_impl = self._read_u32(p_mgr + ENEMY_MGR_IMPL_OFFSET)
            if not (0x10000 <= p_impl < 0x7FFF0000):
                return {
                    **empty,
                    "inField": True,
                    "missionTimeLimitSec": time_limit_sec,
                    "survivalPhase": surv_phase,
                    "survivalTotal": surv_total,
                }

            vec_raw = self._read_bytes(p_impl + ENEMY_VEC_BEGIN_OFFSET, 8)
            if not vec_raw:
                return {
                    **empty,
                    "inField": True,
                    "missionTimeLimitSec": time_limit_sec,
                    "survivalPhase": surv_phase,
                    "survivalTotal": surv_total,
                }

            vec_beg, vec_end = struct.unpack_from("<II", vec_raw, 0)
            enemies: list[dict] = []
            if 0x10000 <= vec_beg <= vec_end < 0x7FFF0000:
                byte_len = vec_end - vec_beg
                count = min(64, byte_len // 4) if (byte_len % 4 == 0 and byte_len <= 256) else 0
                ptrs_raw = self._read_bytes(vec_beg, count * 4) if count > 0 else None
                if ptrs_raw:
                    obj_ptrs = struct.unpack(f"<{count}I", ptrs_raw)
                    for obj_ptr in obj_ptrs:
                        if not (0x10000 <= obj_ptr < 0x7FFF0000):
                            continue
                        # Batch read core EnemyObject fields (+0x110..+0x138 = 0x28 bytes) + flags (+0x254)
                        core = self._read_bytes(obj_ptr + ENEMY_OBJ_UID, 0x28)
                        flags_b = self._read_bytes(obj_ptr + ENEMY_OBJ_FLAGS, 1)
                        if not core or not flags_b:
                            continue

                        uid = struct.unpack_from("<I", core, 0x00)[0]
                        p_cls = struct.unpack_from("<I", core, ENEMY_OBJ_CLASS_PTR - ENEMY_OBJ_UID)[0]
                        reg_beg = struct.unpack_from("<I", core, ENEMY_OBJ_REGIONS_BEG - ENEMY_OBJ_UID)[0]
                        reg_end = struct.unpack_from("<I", core, ENEMY_OBJ_REGIONS_END - ENEMY_OBJ_UID)[0]
                        cur_hp = struct.unpack_from("<i", core, ENEMY_OBJ_HP - ENEMY_OBJ_UID)[0]
                        flags = flags_b[0]

                        if not (0x10000 <= p_cls < 0x7FFF0000):
                            continue

                        p_db = self._read_u32(p_cls + ENEMY_CLASS_DB_PTR)
                        max_hp = self._read_i32(p_cls + ENEMY_CLASS_MAX_HP)
                        low_hp = self._read_i32(p_cls + ENEMY_CLASS_LOW_HP)
                        if max_hp <= 0 or max_hp > 10_000_000:
                            continue

                        db_id = family = 0
                        raw_name = ""
                        if 0x10000 <= p_db < 0x7FFF0000:
                            db_hdr = self._read_bytes(p_db, 4)
                            if db_hdr:
                                # Its place in the list of the mission, and what it is (as the game reads them in 0x01F4B1DC)
                                db_id, family = struct.unpack_from("<HxB", db_hdr, 0)
                            raw_name = self._read_utf32_str(p_db + ENEMY_DB_NAME_UTF32, 40)

                        ar = self._match_aragami(raw_name, preferred_aragami_ids, family)

                        # Read breakable Bonds from std::vector<RegionState> (0x24 bytes each)
                        bonds: list[dict] = []
                        if 0x10000 <= reg_beg <= reg_end < 0x7FFF0000:
                            r_bytes = reg_end - reg_beg
                            r_count = min(24, r_bytes // REGION_STATE_SIZE) if r_bytes <= REGION_STATE_SIZE * 24 else 0
                            r_buf = self._read_bytes(reg_beg, r_count * REGION_STATE_SIZE) if r_count > 0 else None
                            if r_buf:
                                fallback_parts = ar.get("breakableParts", []) if ar else []
                                for ri in range(r_count):
                                    off = ri * REGION_STATE_SIZE
                                    p_rdef = struct.unpack_from("<I", r_buf, off)[0]
                                    if not (0x10000 <= p_rdef < 0x7FFF0000):
                                        continue
                                    rdef_raw = self._read_bytes(p_rdef, 0x18)
                                    if not rdef_raw:
                                        continue
                                    p_rdb = struct.unpack_from("<I", rdef_raw, REGION_DEF_DB_PTR)[0]
                                    max_brk = struct.unpack_from("<i", rdef_raw, REGION_DEF_MAX_BREAK_HP)[0]
                                    if max_brk <= 0 or max_brk > 5_000_000:
                                        continue

                                    cur_brk = struct.unpack_from("<i", r_buf, off + 0x18)[0]
                                    is_broken = bool(r_buf[off + 0x1F])
                                    if is_broken:
                                        cur_brk = 0
                                    else:
                                        cur_brk = max(0, min(max_brk, cur_brk))

                                    part_label = ""
                                    if 0x10000 <= p_rdb < 0x7FFF0000:
                                        part_label = self._read_utf32_str(p_rdb, 24)
                                    if not part_label:
                                        part_label = (
                                            fallback_parts[len(bonds)]
                                            if len(bonds) < len(fallback_parts)
                                            else f"Part {len(bonds) + 1}"
                                        )

                                    pct = 0.0 if is_broken else round((cur_brk / max_brk) * 100.0, 1)
                                    bonds.append(
                                        {
                                            "idx": ri,
                                            "label": part_label,
                                            "hp": cur_brk,
                                            "maxHp": max_brk,
                                            "pct": pct,
                                            "broken": is_broken,
                                        }
                                    )

                        # Read active Bad Status ailments (BadStatus[6] at +0x1CC, stride 0x10, +0x04 = active_ticks)
                        statuses: list[dict] = []
                        bs_buf = self._read_bytes(obj_ptr + ENEMY_OBJ_BAD_STATUS_BASE, BAD_STATUS_COUNT * BAD_STATUS_STRIDE)
                        if bs_buf and len(bs_buf) >= BAD_STATUS_COUNT * BAD_STATUS_STRIDE:
                            now_mono = time.monotonic()
                            for s_idx, (s_id, s_label) in BAD_STATUS_META.items():
                                s_off = s_idx * BAD_STATUS_STRIDE
                                p_bs_db = struct.unpack_from("<I", bs_buf, s_off)[0]
                                active_ticks = struct.unpack_from("<H", bs_buf, s_off + 0x04)[0]
                                if active_ticks <= 0:
                                    self._status_tick_obs.pop((uid, s_idx), None)
                                    continue

                                # Self-calibrate 30Hz vs 60Hz tick rate from real live decrements
                                obs_key = (uid, s_idx)
                                prev_obs = self._status_tick_obs.get(obs_key)
                                if prev_obs is not None:
                                    prev_ticks, prev_t = prev_obs
                                    dt = now_mono - prev_t
                                    if dt >= 0.35 and prev_ticks > active_ticks:
                                        rate = (prev_ticks - active_ticks) / dt
                                        if 45.0 <= rate <= 75.0:
                                            self._status_tick_hz = 60.0
                                        elif 18.0 <= rate <= 42.0:
                                            self._status_tick_hz = 30.0
                                        self._status_tick_obs[obs_key] = (active_ticks, now_mono)
                                else:
                                    self._status_tick_obs[obs_key] = (active_ticks, now_mono)

                                max_ticks = 0
                                if 0x10000 <= p_bs_db < 0x7FFF0000:
                                    db_t = self._read_bytes(p_bs_db + 0x04, 2)
                                    if db_t:
                                        max_ticks = struct.unpack_from("<H", db_t, 0)[0]

                                sec = round(active_ticks / self._status_tick_hz, 1)
                                pct = (
                                    round(max(0.0, min(100.0, (active_ticks / max_ticks) * 100.0)), 1)
                                    if max_ticks >= active_ticks and max_ticks > 0
                                    else 100.0
                                )
                                statuses.append(
                                    {
                                        "id": s_id,
                                        "label": s_label,
                                        "sec": sec,
                                        "pct": pct,
                                    }
                                )

                        # Keep clamped HP & clean flags
                        safe_hp = max(0, min(max_hp, cur_hp))
                        hp_pct = round((safe_hp / max_hp) * 100.0, 1) if max_hp > 0 else 0.0
                        enraged = bool(flags & 0x04)
                        size = ar["size"] if ar else ("Large" if max_hp >= 18000 else ("Medium" if bonds else "Small"))

                        enemies.append(
                            {
                                "uid": uid,
                                "ptr": obj_ptr,
                                "dbId": db_id,
                                # A record can stand for two of the game: then, the name it shows
                                "name": ar["name"] if ar and "/" not in ar["name"] else (raw_name or f"Aragami #{db_id}"),
                                "rawName": raw_name,
                                "aragamiId": ar["id"] if ar else None,
                                "size": size,
                                "hp": safe_hp,
                                "maxHp": max_hp,
                                "hpPct": hp_pct,
                                "alive": cur_hp > 0,
                                "lowHp": (0 < safe_hp <= low_hp) if low_hp > 0 else (0 < hp_pct <= 25.0),
                                "enraged": enraged,
                                "flags": flags,
                                "bonds": bonds,
                                "statuses": statuses,
                                "anyBondBroken": any(b["broken"] for b in bonds),
                                "allBondsBroken": bool(bonds) and all(b["broken"] for b in bonds),
                            }
                        )

            # Stable tactical sort: alive first, Large/GAS/Medium before Small, higher MaxHP first, stable uid tie-breaker
            enemies.sort(
                key=lambda e: (
                    0 if e["alive"] else 1,
                    -SIZE_SORT_RANK.get(e["size"], 0),
                    -e["maxHp"],
                    e["uid"],
                )
            )
            alive_count = sum(1 for e in enemies if e["alive"])
            return {
                "inField": True,
                "missionTimeLimitSec": time_limit_sec,
                "survivalPhase": surv_phase,
                "survivalTotal": surv_total,
                "enemies": enemies,
                "aliveCount": alive_count,
                "totalCount": len(enemies),
            }

    def scan_ocr_fallback(self, require_confirm_screen: bool = False) -> Optional[dict]:
        """
        Strictly PID-locked & foreground-locked passive OCR fallback.
        NEVER captures Chrome, Edge, or Antigravity windows!
        """
        t0 = time.perf_counter()
        winfo = get_ge2rb_window_info(self._cached_pid)
        if not winfo["running"] or not winfo["rect"]:
            return {"ok": False, "reason": "GE2RB.exe window not visible"}
        if not winfo["foreground"]:
            return {"ok": False, "reason": "Focus GE2RB.exe first (OCR locked to game window)"}

        bbox = tuple(winfo["rect"])
        try:
            shot = ImageGrab.grab(bbox=bbox, all_screens=True)
            self._ocr_seq = (self._ocr_seq + 1) % 4
            p_full = (self._tmp_dir / f"norn_v2_full_{self._ocr_seq}.png").resolve()
            p_right = (self._tmp_dir / f"norn_v2_right_{self._ocr_seq}.png").resolve()

            ImageEnhance.Contrast(shot).enhance(1.25).save(p_full, format="PNG")
            full_lines = self.ocr.recognize_image(p_full)
            if require_confirm_screen and not is_mission_confirm_screen(full_lines):
                return {"ok": False, "reason": "Not on Mission Accept / Lobby Status panel"}

            w, h = shot.size
            right_crop = shot.crop((int(w * 0.40), 0, w, int(h * 0.85)))
            ImageEnhance.Contrast(right_crop).enhance(1.3).save(p_right, format="PNG")
            right_lines = self.ocr.recognize_image(p_right)

            match = self.matcher.match_ocr_text(
                right_lines or full_lines,
                context_lines=full_lines,
                min_confidence=85,
                allow_aragami_fallback=False,
            )
            dt = round((time.perf_counter() - t0) * 1000, 1)
            if match and match.get("kind") == "mission":
                return {
                    "ok": True,
                    "mission": match["mission"],
                    "confidence": match["confidence"],
                    "latency_ms": dt,
                }
            return {"ok": False, "reason": f"No mission detected on GE2RB screen ({dt:.0f}ms)"}
        except Exception as exc:
            return {"ok": False, "reason": f"OCR fallback error: {exc}"}
