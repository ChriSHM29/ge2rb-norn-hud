r"""
Relink-Logs-style Per-Character Live DPS & Damage Tracker for GE2RB.exe.
- Connects to the crash-safe 32-bit observer DLL (`norn_dmg_observer32.dll`) over a lock-free
  named shared-memory ring buffer (`Local\NornGe2rbDmgRing_<pid>`).
- Zero gameplay or save modification; cleanly detaches and restores stock bytes on exit.
- Tracks per party slot (Player 1, Co-op teammates, and NPCs):
    Total Damage, Share %, Overall DPS, 10s Burst DPS, Blade vs Gun split, Crit/Weakpoint %, Max Hit.
"""
from __future__ import annotations

from collections import deque
import ctypes
from dataclasses import dataclass, field
import mmap
from pathlib import Path
import struct
import subprocess
import time
from typing import Any, Iterable, Optional

RING_MAGIC = 0x4E524E32  # "NRN2"
RING_CAPACITY = 4096
RING_HEADER_SIZE = 64
EVENT_SIZE = 16
RING_TOTAL_SIZE = RING_HEADER_SIZE + RING_CAPACITY * EVENT_SIZE

RING_HDR_FMT = "<IIIiiiiI"
EVENT_FMT = "<IIiBBBB"

WEAPON_BLADE = 1
WEAPON_GUN = 2

# The game reports a hit slightly before the enemy loses HP, so each side waits this long for the other
HP_MATCH_WINDOW_SEC = 0.65
# Measured delay between both, and how far from it to look for the hits of a drop: first close, then wider
HP_DELAY_SEC = 0.09
HP_DELAY_SLACK_SEC = (0.02, 0.07)
# How long a drop waits for the hits that add up to it before it is shared out in order
EXACT_WAIT_SEC = 0.15

CURVE_STEP_SEC = 5

RawHit = tuple[int, int, int, int, int, float]  # seq, damage, slot, weapon, tier, seconds ago

# Local player in the overlay's accent blue; teammates avoid red, gold and green, which carry other meanings
LOCAL_COLOR = "#38BDF8"
TEAM_COLORS = ["#A78BFA", "#E879F9", "#94A3B8"]


@dataclass
class MemberStats:
    slot: int
    total_damage: int = 0
    blade_damage: int = 0
    gun_damage: int = 0
    hits: int = 0
    crit_hits: int = 0  # hit_tier >= 2 (Effective / Crit Weakpoint flash)
    max_hit: int = 0
    first_hit_ts: Optional[float] = None
    last_hit_ts: Optional[float] = None
    recent_hits: deque = field(default_factory=deque)  # (wall_ts, damage)
    curve: list[int] = field(default_factory=list)  # damage in each CURVE_STEP_SEC of the hunt


@dataclass
class PendingHit:
    """A reported hit still waiting for (the rest of) its HP drop."""

    since: float
    seq: int
    remaining: int
    slot: int
    weapon: int
    tier: int
    counted: int = 0
    feed: Optional[dict] = None


@dataclass
class HpDrop:
    """HP that one living enemy lost between two polls."""

    start: float
    end: float
    amount: int

    def likely(self, hits: Iterable[PendingHit], slack: float) -> list[PendingHit]:
        """Hits that had time to take HP before this poll, but not before the previous one."""
        first = self.start - HP_DELAY_SEC - slack
        last = self.end - HP_DELAY_SEC + slack
        return [h for h in hits if first <= h.since <= last]


def _hits_adding_up_to(amount: int, hits: list[PendingHit]) -> list[PendingHit]:
    """The most hits whose damage is exactly `amount`; [] if none."""
    best: dict[int, tuple[int, ...]] = {0: ()}
    for i, hit in enumerate(hits):
        if not hit.remaining:
            continue
        for total, used in list(best.items()):
            total += hit.remaining
            if total <= amount and len(best.get(total, ())) < len(used) + 1:
                best[total] = (*used, i)
    return [hits[i] for i in best.get(amount, ())]


class Ge2rbDpsTracker:
    def __init__(self, observer_dir: Path):
        self.observer_dir = observer_dir
        self.injector_exe = observer_dir / "norn_injector32.exe"
        self.observer_dll = observer_dir / "norn_dmg_observer32.dll"

        self.enabled: bool = True
        self._attached_pid: Optional[int] = None
        self._mmap: Optional[mmap.mmap] = None
        self._last_seq: int = 0
        self._prev_idle_sec: Optional[int] = None
        self._attach_status: str = "idle"  # "active" | "idle" | "disabled" | "error"
        self._attach_detail: str = "Waiting for GE2RB.exe"
        self._last_attach_attempt: float = 0.0
        self._ready_pid: Optional[int] = None
        self._ready_since_ts: float = 0.0

        self.party_names: dict[int, str] = {}
        self.local_slot: int = 0
        self._prev_local_total_dmg: int = 0

        self.combat_start_ts: Optional[float] = None
        self.combat_last_ts: Optional[float] = None
        self.members: dict[int, MemberStats] = {}
        self.recent_feed: deque = deque(maxlen=10)
        self.is_last_hunt: bool = False
        self.last_hunt_mission: str = ""
        self._hp_drops: list[HpDrop] = []
        self._prev_poll: float = 0.0
        self._pending_hits: deque[PendingHit] = deque()
        self._dirty: bool = True

    def set_enabled(self, enabled: bool):
        self.enabled = bool(enabled)
        if not self.enabled:
            self.detach()
            self._attach_status = "disabled"
            self._attach_detail = "DPS Observer paused"
        else:
            self._last_attach_attempt = 0.0
            self._attach_status = "idle"
            self._attach_detail = "Attaching DPS Observer..."
        self._dirty = True

    def reset_combat(self, reason: str = "manual"):
        self.combat_start_ts = None
        self.combat_last_ts = None
        self.members.clear()
        self.recent_feed.clear()
        self.is_last_hunt = False
        self.last_hunt_mission = ""
        if reason == "manual":
            self._hp_drops.clear()
            self._pending_hits.clear()
        self._dirty = True
        if reason != "manual":
            self._attach_detail = f"Live · New hunt ({reason})"

    def freeze_as_last_hunt(self, mission_label: str = ""):
        """Freeze the completed hunt's DPS parse so it remains readable in the Lobby until the next hunt starts."""
        if sum(m.total_damage for m in self.members.values()) > 0:
            self.is_last_hunt = True
            if mission_label:
                self.last_hunt_mission = mission_label
            self._hp_drops.clear()
            self._dirty = True

    @property
    def attached(self) -> bool:
        return self._mmap is not None

    def local_curve(self) -> list[int]:
        me = self.members.get(self.local_slot)
        return me.curve if me else []

    def _close_mmap(self):
        if self._mmap is not None:
            try:
                self._mmap.close()
            except Exception:
                pass
            self._mmap = None

    def detach(self, pid_override: Optional[int] = None):
        pid = pid_override or self._attached_pid
        self._close_mmap()
        self._attached_pid = None
        self._last_seq = 0
        if pid and self.injector_exe.exists():
            try:
                creationflags = getattr(subprocess, "CREATE_NO_WINDOW", 0)
                subprocess.run(
                    [str(self.injector_exe), "detach", str(pid)],
                    stdout=subprocess.PIPE,
                    stderr=subprocess.PIPE,
                    timeout=3,
                    creationflags=creationflags,
                )
            except Exception:
                pass

    def _ensure_attached(self, pid: Optional[int], game_ready: bool) -> bool:
        if not self.enabled:
            return False

        if not pid:
            if self._attached_pid is not None or self._ready_pid is not None:
                self._close_mmap()
                self._attached_pid = None
                self._ready_pid = None
                self._ready_since_ts = 0.0
                self._last_seq = 0
                if sum(m.total_damage for m in self.members.values()) > 0:
                    self.is_last_hunt = True
                else:
                    self.party_names = {}
                self._dirty = True
            self._attach_status = "idle"
            self._attach_detail = "Waiting for GE2RB.exe"
            return False

        # Never attach while GE2RB.exe is still booting (wait for 64MB pool + main window + 2.5s settle)
        if not game_ready:
            self._ready_pid = None
            self._ready_since_ts = 0.0
            self._attach_status = "idle"
            self._attach_detail = "GE2RB.exe booting (waiting for init)..."
            return False

        now = time.monotonic()
        if self._ready_pid != pid:
            self._ready_pid = pid
            self._ready_since_ts = now
            self._attach_status = "idle"
            self._attach_detail = "GE2RB.exe detected (settling 2.5s)..."
            self._dirty = True
            return False

        # Already attached to this PID & ring alive
        if self._attached_pid == pid and self._mmap is not None:
            try:
                magic, _ver, _cap, _wseq, active, _bok, _gok, rpid = struct.unpack_from(RING_HDR_FMT, self._mmap, 0)
                if magic == RING_MAGIC and active == 1 and rpid == pid:
                    return True
            except Exception:
                pass
            self._close_mmap()
            self._attached_pid = None

        if (now - self._ready_since_ts) < 2.5:
            return False

        # Throttle attach retries to every 4 seconds
        if now - self._last_attach_attempt < 4.0:
            return False
        self._last_attach_attempt = now

        if not self.injector_exe.exists() or not self.observer_dll.exists():
            self._attach_status = "error"
            self._attach_detail = "Observer DLL not compiled"
            return False

        try:
            creationflags = getattr(subprocess, "CREATE_NO_WINDOW", 0)
            res = subprocess.run(
                [str(self.injector_exe), "attach", str(pid), str(self.observer_dll.resolve())],
                stdout=subprocess.PIPE,
                stderr=subprocess.PIPE,
                text=True,
                timeout=5,
                creationflags=creationflags,
            )
            out = (res.stdout or "").strip()
            if res.returncode != 0 or out not in ("ATTACHED", "ALREADY_ATTACHED"):
                self._attach_status = "error"
                self._attach_detail = f"Observer attach failed ({out or res.returncode})"
                return False

            mm = mmap.mmap(-1, RING_TOTAL_SIZE, tagname=f"Local\\NornGe2rbDmgRing_{pid}", access=mmap.ACCESS_READ)
            magic, _ver, _cap, wseq, active, bok, gok, rpid = struct.unpack_from(RING_HDR_FMT, mm, 0)
            if magic != RING_MAGIC or active != 1 or rpid != pid:
                mm.close()
                self._attach_status = "error"
                self._attach_detail = "Observer ring header mismatch"
                return False

            self._mmap = mm
            self._attached_pid = pid
            # Start consuming from current write cursor (or 0 if fresh attach)
            self._last_seq = max(0, wseq) if out == "ALREADY_ATTACHED" else 0
            self._attach_status = "active"
            self._attach_detail = f"DPS LIVE (Blade:{'OK' if bok else '-'} · Gun:{'OK' if gok else '-'})"
            self._dirty = True
            return True
        except Exception as exc:
            self._attach_status = "error"
            self._attach_detail = f"Observer error: {exc}"
            return False

    def drain_raw_hits(self, pid: Optional[int], game_ready: bool = True) -> tuple[list[RawHit], bool]:
        """
        Reads & advances shared-memory ring cursor BEFORE reading EnemyObject HP so every drained
        hit is guaranteed to already be reflected in live EnemyObject.hp (zero race condition).
        """
        if not self._ensure_attached(pid, game_ready=game_ready):
            return [], False

        assert self._mmap is not None
        try:
            magic, _ver, _cap, wseq, active, _bok, _gok, _rpid = struct.unpack_from(RING_HDR_FMT, self._mmap, 0)
            if magic != RING_MAGIC or active != 1:
                self._close_mmap()
                self._attached_pid = None
                return [], True
        except Exception:
            self._close_mmap()
            self._attached_pid = None
            return [], True

        batch: list[RawHit] = []
        clock_ms = ctypes.windll.kernel32.GetTickCount()
        if wseq > self._last_seq:
            start_seq = max(self._last_seq + 1, wseq - RING_CAPACITY + 1)
            for target_seq in range(start_seq, wseq + 1):
                idx = (target_seq - 1) & (RING_CAPACITY - 1)
                off = RING_HEADER_SIZE + idx * EVENT_SIZE
                seq, tick_ms, dmg, slot, wkind, tier, _res = struct.unpack_from(EVENT_FMT, self._mmap, off)
                if seq != target_seq or dmg <= 0 or slot > 3:
                    continue
                age = ((clock_ms - tick_ms) & 0xFFFFFFFF) / 1000
                batch.append((seq, dmg, slot, wkind, tier, age if age < HP_MATCH_WINDOW_SEC else 0.0))
            self._last_seq = wseq
        return batch, False

    def poll(
        self,
        pid: Optional[int],
        party_meta: dict,
        game_ready: bool = True,
        in_field: bool = False,
        hp_drops: Iterable[int] = (),
        drained_batch: Optional[list[RawHit]] = None,
        drain_state_changed: bool = False,
    ) -> bool:
        """
        Processes combat damage events, matching them with real living EnemyObject HP drops (which may
        arrive a little later) to filter out dead-corpse devours & overkill inflation, and preserving
        Last Hunt parse in the lobby. `hp_drops` has the HP lost by each living enemy since the last poll.
        """
        changed = self._dirty or drain_state_changed
        self._dirty = False

        # Sync live party roster. A finished hunt keeps its own: room slots change once players leave the room
        if not self.is_last_hunt:
            new_names = party_meta.get("names") or {}
            if new_names and new_names != self.party_names:
                self.party_names = dict(new_names)
                changed = True

            new_local_slot = int(party_meta.get("localSlot", 0))
            if new_local_slot != self.local_slot:
                self.local_slot = new_local_slot
                changed = True

        # Only reset on localTotalDmg -> 0 while actively in-field (never wipe Last Hunt parse in lobby!)
        local_total = int(party_meta.get("localTotalDmg", 0))
        if in_field and self._prev_local_total_dmg > 0 and local_total == 0:
            self.reset_combat("new hunt")
            changed = True
        self._prev_local_total_dmg = local_total

        if drained_batch is None:
            drained_batch, d_changed = self.drain_raw_hits(pid, game_ready=game_ready)
            changed = changed or d_changed

        now = time.time()
        mono = time.monotonic()

        if not in_field:
            # Ignore stray non-field hits while keeping Last Hunt frozen
            self._hp_drops.clear()
            self._pending_hits.clear()
        else:
            for seq, dmg, slot, wkind, tier, age in drained_batch:
                self._pending_hits.append(PendingHit(mono - age, seq, dmg, slot, wkind, tier))
            self._hp_drops += [HpDrop(self._prev_poll, mono, amount) for amount in hp_drops]
            changed = self._settle_pending_hits(mono, now) or changed
            # Whatever never matched an HP drop was overkill or a hit on a dead body
            while self._pending_hits and (mono - self._pending_hits[0].since) > HP_MATCH_WINDOW_SEC:
                self._pending_hits.popleft()
        self._prev_poll = mono

        # Prune rolling 10s window while actively fighting so Burst DPS decays smoothly
        if not self.is_last_hunt and self.combat_last_ts and (now - self.combat_last_ts) <= 12.0:
            cutoff = now - 10.0
            for ms in self.members.values():
                while ms.recent_hits and ms.recent_hits[0][0] < cutoff:
                    ms.recent_hits.popleft()
                    changed = True

        # The clock, the averages and "in combat" move on their own, so tell the overlay once per second
        idle = int(now - self.combat_last_ts) if self.combat_last_ts and not self.is_last_hunt else None
        if idle is not None and idle > 16:
            idle = None
        if idle != self._prev_idle_sec:
            self._prev_idle_sec = idle
            changed = True

        return changed

    def _settle_pending_hits(self, mono: float, now: float) -> bool:
        """
        Decides which waiting hits took the HP that living enemies lost. A swing can also land on a dead
        body, and those hits look the same, so a drop goes to the hits that add up to it exactly. A killing
        blow never does: after a short wait it is shared out in order, up to the HP that was left.
        """
        settled = False
        waiting = []
        for drop in self._hp_drops:
            for slack in HP_DELAY_SLACK_SEC:
                exact = _hits_adding_up_to(drop.amount, drop.likely(self._pending_hits, slack))
                if exact:
                    break
            for hit in exact:
                self._count_damage(hit, hit.remaining, now)
                settled = True
            if not exact:
                waiting.append(drop)
        self._hp_drops = []
        for drop in waiting:
            if mono - drop.end >= EXACT_WAIT_SEC:
                likely = drop.likely(self._pending_hits, HP_DELAY_SLACK_SEC[-1])
                for hit in likely + [h for h in self._pending_hits if h not in likely]:
                    dmg = min(hit.remaining, drop.amount)
                    if dmg > 0:
                        self._count_damage(hit, dmg, now)
                        drop.amount -= dmg
                        settled = True
            if drop.amount > 0 and mono - drop.end <= HP_MATCH_WINDOW_SEC:
                self._hp_drops.append(drop)
        return settled

    def _count_damage(self, hit: PendingHit, dmg: int, now: float):
        # First real living hit of a new hunt clears frozen Last Hunt state automatically
        if self.is_last_hunt:
            self.reset_combat("new hunt")

        if self.combat_start_ts is None:
            self.combat_start_ts = now
        self.combat_last_ts = now

        ms = self.members.get(hit.slot)
        if ms is None:
            ms = MemberStats(slot=hit.slot)
            self.members[hit.slot] = ms

        # A hit can settle in several parts; it still counts as one hit
        first_part = hit.counted == 0
        hit.counted += dmg
        hit.remaining -= dmg

        ms.total_damage += dmg
        if hit.weapon == WEAPON_BLADE:
            ms.blade_damage += dmg
        else:
            ms.gun_damage += dmg
        if first_part:
            ms.hits += 1
            if hit.tier >= 2:
                ms.crit_hits += 1
        ms.max_hit = max(ms.max_hit, hit.counted)
        if ms.first_hit_ts is None:
            ms.first_hit_ts = now
        ms.last_hit_ts = now
        ms.recent_hits.append((now, dmg))
        step = int((now - self.combat_start_ts) // CURVE_STEP_SEC)
        ms.curve.extend([0] * (step + 1 - len(ms.curve)))
        ms.curve[step] += dmg

        if hit.feed is None:
            hit.feed = {
                "seq": hit.seq,
                "slot": hit.slot,
                "name": self.party_names.get(hit.slot, f"Slot {hit.slot + 1}"),
                "damage": 0,
                "weapon": "Blade" if hit.weapon == WEAPON_BLADE else "Gun",
                "tier": hit.tier,
            }
            self.recent_feed.appendleft(hit.feed)
        hit.feed["damage"] = hit.counted

    def _member_color(self, slot: int) -> str:
        if slot == self.local_slot:
            return LOCAL_COLOR
        mate = slot - (1 if slot > self.local_slot else 0)
        return TEAM_COLORS[mate % len(TEAM_COLORS)]

    def snapshot(self) -> dict[str, Any]:
        now = time.time()
        in_combat = bool(not self.is_last_hunt and self.combat_last_ts and (now - self.combat_last_ts) <= 15.0)

        if self.combat_start_ts is not None:
            end_ts = now if in_combat else (self.combat_last_ts or now)
            elapsed = max(1.0, end_ts - self.combat_start_ts)
        else:
            elapsed = 0.0

        total_party_dmg = sum(m.total_damage for m in self.members.values())
        party_dps = (total_party_dmg / elapsed) if elapsed > 0 else 0.0

        # Include all active slots (either dealt damage OR present in live party roster!)
        slot_ids = sorted(set(self.members.keys()) | set(self.party_names.keys()))
        rows = []
        cutoff = now - 10.0

        for slot in slot_ids:
            ms = self.members.get(slot)
            name = self.party_names.get(slot, f"Player {slot + 1}" if slot == self.local_slot else f"Ally {slot + 1}")
            dmg = ms.total_damage if ms else 0
            blade_dmg = ms.blade_damage if ms else 0
            gun_dmg = ms.gun_damage if ms else 0
            hits = ms.hits if ms else 0
            crit_hits = ms.crit_hits if ms else 0
            max_hit = ms.max_hit if ms else 0

            burst_sum = sum(d for t, d in ms.recent_hits if t >= cutoff) if ms else 0
            burst_win = min(10.0, elapsed) if elapsed > 0 else 10.0
            burst_dps = (burst_sum / max(1.0, burst_win)) if in_combat else 0.0

            share = (dmg / total_party_dmg * 100.0) if total_party_dmg > 0 else 0.0
            dps = (dmg / elapsed) if elapsed > 0 else 0.0
            crit_pct = (crit_hits / hits * 100.0) if hits > 0 else 0.0

            rows.append(
                {
                    "slot": slot,
                    "name": name,
                    "isLocal": slot == self.local_slot,
                    "color": self._member_color(slot),
                    "totalDamage": dmg,
                    "bladeDamage": blade_dmg,
                    "gunDamage": gun_dmg,
                    "sharePct": round(share, 1),
                    "dps": round(dps, 1),
                    "burstDps": round(burst_dps, 1),
                    "hits": hits,
                    "critRatePct": round(crit_pct, 1),
                    "maxHit": max_hit,
                }
            )

        # Sort Relink-Logs style: highest damage first, local player tie-breaker
        rows.sort(key=lambda r: (-r["totalDamage"], 0 if r["isLocal"] else 1, r["slot"]))

        return {
            "enabled": self.enabled,
            "status": self._attach_status,
            "detail": self._attach_detail,
            "inCombat": in_combat,
            "isLastHunt": self.is_last_hunt,
            "lastHuntMission": self.last_hunt_mission,
            "elapsedSec": round(elapsed, 1),
            "totalDamage": total_party_dmg,
            "partyDps": round(party_dps, 1),
            "members": rows,
            "recentHits": list(self.recent_feed)[:5],
        }
