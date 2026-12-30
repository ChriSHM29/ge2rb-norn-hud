r"""
Relink-Logs-style Per-Character Live DPS & Damage Tracker for GE2RB.exe.
- Connects to the 32-bit observer DLL (`norn_hit_observer32.dll`) over a lock-free named shared-memory ring buffer
  (`Local\NornGe2rbHitRing_<pid>`). On exit it puts the calls of the game back and stays idle: unloading could close the game.
- Zero gameplay or save modification.
- Tracks per party slot (Player 1, Co-op teammates, and NPCs):
    Total Damage, Share %, Overall DPS, 10s Burst DPS, Blade vs Gun split, Crit/Weakpoint %, Max Hit.
"""
from __future__ import annotations

from collections import deque
import ctypes
from dataclasses import dataclass, field
import logging
import mmap
from pathlib import Path
import struct
import subprocess
import threading
import time
from typing import Any, Callable, Optional, Sequence

from combat_log import CombatLog
from damage_match import WEAPON_BLADE, WEAPON_GUN, Credit, ExactDamage, GuestDamage, Hit, Loss, Sent

log = logging.getLogger("norn.dps")

RING_MAGIC = 0x334E524E  # "NRN3"
RING_VERSION = 7
RING_CAPACITY = 4096
RING_HEADER_SIZE = 64
EVENT_SIZE = 128
RING_TOTAL_SIZE = RING_HEADER_SIZE + RING_CAPACITY * EVENT_SIZE

RING_HDR_FMT = "<IIIiiI"  # magic, version, capacity, events written, active, pid
EVENT_FMT = "<IIBBBxIiiiHH"  # seq, tick, kind, slot, effect, enemy, damage, HP before and after, poison left before and after
# From the card of the hit: the move of the body that made it, and its flags
CARD_MOVE_FMT, CARD_MOVE_AT = "<H", 32 + 0x4C - 0x08
CARD_FLAGS_AT, FLAG_SHOT = 32 + 0x58 - 0x08, 0x04
CARD_AT, CARD_SIZE = 32, 84

KIND_HIT, KIND_POISON, KIND_SENT = 1, 2, 3

CURVE_STEP_SEC = 5

RawLoss = tuple[int, Optional[Hit], int, int, float, bool, int, int, int]  # as in Loss, with the seconds ago in the fifth place
RawSent = tuple[int, Hit, int, float]  # enemy, hit, damage, seconds ago
EnemyLook = Optional[tuple[bool, list[tuple[int, int]]]]  # whether the HP is taken here, and id and HP of each enemy

# Local player in the overlay's accent blue; teammates avoid red, gold and green, which carry other meanings
LOCAL_COLOR = "#38BDF8"
TEAM_COLORS = ["#A78BFA", "#E879F9", "#94A3B8"]


@dataclass
class MemberStats:
    slot: int
    total_damage: int = 0
    blade_damage: int = 0
    gun_damage: int = 0
    poison_damage: int = 0  # of the poison that a hit of this player put
    hits: int = 0
    armed_hits: int = 0  # with a known weapon
    rated_hits: int = 0  # with a known tier
    crit_hits: int = 0  # hit_tier >= 2 (Effective / Crit Weakpoint flash)
    max_hit: int = 0
    recent_hits: deque = field(default_factory=deque)  # (wall_ts, damage)
    curve: list[int] = field(default_factory=list)  # damage in each CURVE_STEP_SEC of the hunt


class Ge2rbDpsTracker:
    def __init__(self, observer_dir: Path, combat_log: Optional[CombatLog] = None):
        self.log = combat_log or CombatLog(observer_dir)  # which writes nothing until it is enabled
        self.observer_dir = observer_dir
        self.injector_exe = observer_dir / "norn_injector32.exe"
        self.observer_dll = observer_dir / "norn_hit_observer32.dll"

        self.enabled: bool = True
        self._attached_pid: Optional[int] = None
        self._mmap: Optional[mmap.mmap] = None
        self._last_seq: int = 0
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
        self.other_damage: int = 0  # HP lost to poison that no hit put
        self.rest_damage: int = 0  # HP lost that this game does not know who took
        self._sure = ExactDamage(self.log.say)  # solo or hosting
        self._mine = GuestDamage(self.log.say)
        self._hosting: bool = False
        self.guest: bool = False  # the game of the host took the HP, so this one only knows your hits
        self._fight_sec: float = 0.0  # since the first damage, while some enemy was alive
        self._enemy_hp: dict[int, int] = {}
        self._alive: bool = False
        self._last_look: float = 0.0
        self._told: tuple = ()
        # The HP is looked at from its own thread, many times between two polls
        self._lock = threading.RLock()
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
        self.log.event(f"the meter starts from zero ({reason})")
        self.combat_start_ts = None
        self.combat_last_ts = None
        self.members.clear()
        self.other_damage = 0
        self.rest_damage = 0
        self.guest = False
        self._fight_sec = 0.0
        self.recent_feed.clear()
        self.is_last_hunt = False
        self.last_hunt_mission = ""
        if reason == "manual":
            self._forget_waiting()
        self._dirty = True
        if reason != "manual":
            self._attach_detail = f"Live · New hunt ({reason})"

    def freeze_as_last_hunt(self, mission_label: str = ""):
        """Freeze the completed hunt's DPS parse so it remains readable in the Lobby until the next hunt starts."""
        self._count(everything=True)
        if self._sure.untold:
            log.warning("The game took %d HP without telling", self._sure.untold)
        if sum(m.total_damage for m in self.members.values()) > 0:
            self.is_last_hunt = True
            if mission_label:
                self.last_hunt_mission = mission_label
            self._dirty = True

    @property
    def attached(self) -> bool:
        return self._mmap is not None

    def local_curve(self) -> list[int]:
        me = self.members.get(self.local_slot)
        return me.curve if me else []

    def _close_mmap(self):
        with self._lock:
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
                magic, _ver, _cap, _wseq, active, rpid = struct.unpack_from(RING_HDR_FMT, self._mmap, 0)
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
            if out == "ERR_OLD_OBSERVER":
                self._attach_status = "error"
                self._attach_detail = "Restart the game: it still has the meter of an older version"
                return False
            if res.returncode != 0 or out not in ("ATTACHED", "ALREADY_ATTACHED"):
                self._attach_status = "error"
                self._attach_detail = f"Observer attach failed ({out or res.returncode})"
                return False

            mm = mmap.mmap(-1, RING_TOTAL_SIZE, tagname=f"Local\\NornGe2rbHitRing_{pid}", access=mmap.ACCESS_READ)
            magic, version, _cap, wseq, active, rpid = struct.unpack_from(RING_HDR_FMT, mm, 0)
            if magic != RING_MAGIC or version != RING_VERSION or active != 1 or rpid != pid:
                mm.close()
                self._attach_status = "error"
                self._attach_detail = "The observer could not start. Restart the game"
                return False

            self._mmap = mm
            self._attached_pid = pid
            # Start consuming from current write cursor (or 0 if fresh attach)
            self._last_seq = max(0, wseq) if out == "ALREADY_ATTACHED" else 0
            self._attach_status = "active"
            self._attach_detail = "DPS LIVE"
            self._dirty = True
            return True
        except Exception as exc:
            self._attach_status = "error"
            self._attach_detail = f"Observer error: {exc}"
            return False

    def drain_ring(self, pid: Optional[int], game_ready: bool = True) -> tuple[list[RawLoss], list[RawSent], bool]:
        """Attaches to the game if needed and takes what it told since the last time. True when it lost the observer."""
        with self._lock:
            if not self._ensure_attached(pid, game_ready=game_ready):
                return [], [], False
            told = self._read_ring()
            return (*told, False) if told else ([], [], True)

    def _read_ring(self) -> Optional[tuple[list[RawLoss], list[RawSent]]]:
        try:
            magic, _ver, _cap, wseq, active, _rpid = struct.unpack_from(RING_HDR_FMT, self._mmap, 0)
            if magic != RING_MAGIC or active != 1:
                raise ValueError("the observer left")
        except Exception:
            self._close_mmap()
            self._attached_pid = None
            return None

        losses: list[RawLoss] = []
        sent: list[RawSent] = []
        clock_ms = ctypes.windll.kernel32.GetTickCount()
        if wseq > self._last_seq:
            start_seq = max(self._last_seq + 1, wseq - RING_CAPACITY + 1)
            self.log.missed(start_seq - self._last_seq - 1)
            for target_seq in range(start_seq, wseq + 1):
                idx = (target_seq - 1) & (RING_CAPACITY - 1)
                off = RING_HEADER_SIZE + idx * EVENT_SIZE
                seq, tick_ms, kind, slot, effect, enemy, dmg, before, after, had, has = struct.unpack_from(EVENT_FMT, self._mmap, off)
                if seq < target_seq and wseq - target_seq < 256:  # still being written; the next look takes it
                    wseq = target_seq - 1
                    break
                if seq != target_seq:
                    self.log.missed(1)
                    continue
                age = ((clock_ms - tick_ms) & 0xFFFFFFFF) / 1000
                # The effect is one of six kinds of damage with four tiers each
                hit = Hit(slot, self._weapon(off), effect & 3 if effect < 24 else None, self._card(off)) if slot <= 3 else None
                if kind in (KIND_HIT, KIND_POISON):
                    losses.append((enemy, hit, max(0, before), max(0, after), age, kind == KIND_POISON, dmg, had, has))
                elif kind == KIND_SENT and hit and dmg > 0:
                    sent.append((enemy, hit, dmg, age))
            self._last_seq = wseq
        return losses, sent

    def _card(self, event: int) -> bytes:
        return bytes(self._mmap[event + CARD_AT : event + CARD_AT + CARD_SIZE]) if self.log.enabled else b""

    def _weapon(self, event: int) -> int:
        """In 385 hits of real hunts, the 314 of a blade had a move and the 71 of a bullet the flag, and none had both."""
        if struct.unpack_from(CARD_MOVE_FMT, self._mmap, event + CARD_MOVE_AT)[0]:
            return WEAPON_BLADE
        return WEAPON_GUN if self._mmap[event + CARD_FLAGS_AT] & FLAG_SHOT else 0

    def look(self, pid: Optional[int], game_ready: bool, read_hp: Callable[[], EnemyLook]) -> bool:
        """The look of each poll, which also attaches to the game. True when it lost the observer."""
        with self._lock:  # nobody else may look between the hits and the HP, or it would go up and down again
            losses, sent, lost = self.drain_ring(pid, game_ready=game_ready)
            self.take(read_hp() if game_ready else None, losses, sent)
            return lost

    def sample(self, read_hp: Callable[[], EnemyLook]):
        """One look at the hits and at the HP of every enemy."""
        with self._lock:
            losses, sent = (self._read_ring() if self._mmap is not None else None) or ([], [])
            self.take(read_hp(), losses, sent)

    def take(self, seen: EnemyLook, losses: Sequence[RawLoss] = (), sent: Sequence[RawSent] = ()):
        """`seen` is None out of a mission."""
        with self._lock:
            now = time.monotonic()
            before, self._last_look = self._last_look, now
            took = [Loss(now - age, enemy, hit, hp, left, *more) for enemy, hit, hp, left, age, *more in losses]
            if seen is None:
                if self._hosting:  # the last blow may come together with the end
                    self._sure.add(now, took, ())
                self._sure.start({})
                self._mine.start({})
                self._enemy_hp, self._alive, self._hosting = {}, False, False
                return
            # Without the observer nothing is told, so all there is to know is the HP that goes away
            hosting, enemies = seen[0] and self._mmap is not None, seen[1]
            self.log.look(now, "hosting" if hosting else "guest" if self._mmap is not None else "blind", enemies, len(took) + len(sent))
            if hosting != self._hosting:
                (self._sure if hosting else self._mine).start(self._enemy_hp)
            self._hosting = hosting
            if hosting:
                self._sure.add(now, took, enemies)
            else:
                mine = [Sent(now - age, enemy, hit, dmg) for enemy, hit, dmg, age in sent if hit.slot == self.local_slot]
                self._mine.add(now, mine, enemies)
            # The clock only moves while there is something to fight, so it never has to go back
            if self._alive and self.combat_start_ts is not None and not self.is_last_hunt:
                self._fight_sec += min(now - before, 1.0)
            self._enemy_hp = dict(enemies)
            self._alive = any(hp > 0 for _, hp in enemies)

    def poll(self, party_meta: dict, in_field: bool = False, state_changed: bool = False) -> bool:
        """Counts what the game told since the last poll. True when there is something new to show."""
        changed = self._dirty or state_changed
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

        if in_field:
            changed = self._count() or changed
        else:
            # Ignore stray non-field hits while keeping Last Hunt frozen
            self._forget_waiting()

        now = time.time()
        if not self.is_last_hunt and self.combat_last_ts and (now - self.combat_last_ts) <= 12.0:
            cutoff = now - 10.0
            for ms in self.members.values():
                while ms.recent_hits and ms.recent_hits[0][0] < cutoff:
                    ms.recent_hits.popleft()
                    changed = True

        # The clock, the averages and "in combat" move on their own, so tell the overlay once per second
        told = (int(self._fight_sec), self._in_combat(now))
        if told != self._told:
            self._told = told
            changed = True

        return changed

    def _in_combat(self, now: float) -> bool:
        return bool(not self.is_last_hunt and self.combat_last_ts and (now - self.combat_last_ts) <= 15.0)

    def _forget_waiting(self):
        with self._lock:
            self._mine.clear()
            self._sure.clear()

    def _count(self, everything: bool = False) -> bool:
        with self._lock:
            mono = time.monotonic()
            sure = self._sure.settle(mono, everything)
            mine = self._mine.settle(mono, everything)
        for credit in (*sure, *mine):
            self._count_damage(credit, mono, time.time())
        if mine and self._mmap is not None:  # after counting, as the first hit of a hunt forgets the one before
            self.guest = True
        return bool(sure or mine)

    def _count_damage(self, credit: Credit, mono: float, now: float):
        # First real living hit of a new hunt clears frozen Last Hunt state automatically
        if self.is_last_hunt:
            self.reset_combat("new hunt")

        if self.combat_start_ts is None:
            self.combat_start_ts = now
            self._fight_sec = max(0.0, mono - credit.at)
        self.combat_last_ts = now

        hit, dmg = credit.hit, credit.amount
        if hit is None:
            if credit.poison:
                self.other_damage += dmg
            else:
                self.rest_damage += dmg
            return
        ms = self.members.get(hit.slot)
        if ms is None:
            ms = MemberStats(slot=hit.slot)
            self.members[hit.slot] = ms

        ms.total_damage += dmg
        ms.recent_hits.append((now, dmg))
        step = int(max(0.0, self._fight_sec - (mono - credit.at)) // CURVE_STEP_SEC)
        ms.curve.extend([0] * (step + 1 - len(ms.curve)))
        ms.curve[step] += dmg
        if credit.poison:  # it is not another hit
            ms.poison_damage += dmg
            return
        if hit.weapon == WEAPON_BLADE:
            ms.blade_damage += dmg
        elif hit.weapon == WEAPON_GUN:
            ms.gun_damage += dmg
        ms.hits += 1
        ms.armed_hits += bool(hit.weapon)
        if hit.tier is not None:
            ms.rated_hits += 1
            ms.crit_hits += hit.tier >= 2
        ms.max_hit = max(ms.max_hit, dmg)

        self.recent_feed.appendleft(
            {
                "slot": hit.slot,
                "name": self.party_names.get(hit.slot, f"Slot {hit.slot + 1}"),
                "damage": dmg,
                "weapon": {WEAPON_BLADE: "Blade", WEAPON_GUN: "Gun"}.get(hit.weapon, ""),
                "tier": hit.tier,
            }
        )

    def _member_color(self, slot: int) -> str:
        if slot == self.local_slot:
            return LOCAL_COLOR
        mate = slot - (1 if slot > self.local_slot else 0)
        return TEAM_COLORS[mate % len(TEAM_COLORS)]

    def snapshot(self) -> dict[str, Any]:
        now = time.time()
        in_combat = self._in_combat(now)
        elapsed = max(1.0, self._fight_sec) if self.combat_start_ts is not None else 0.0

        total_party_dmg = sum(m.total_damage for m in self.members.values()) + self.other_damage + self.rest_damage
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
            # With one hit that is not known there is no saying how many were good, or how much came from the gun
            all_armed = bool(ms) and ms.armed_hits == hits
            all_rated = bool(ms) and ms.rated_hits == hits

            rows.append(
                {
                    "slot": slot,
                    "name": name,
                    "isLocal": slot == self.local_slot,
                    "color": self._member_color(slot),
                    "totalDamage": dmg,
                    "bladeDamage": blade_dmg,
                    "gunDamage": gun_dmg,
                    "poisonDamage": ms.poison_damage if ms else 0,
                    "sharePct": round(share, 1),
                    "dps": round(dps, 1),
                    "burstDps": round(burst_dps, 1),
                    "hits": hits,
                    "critRatePct": round(crit_hits / hits * 100.0, 1) if all_rated and hits else None,
                    "weaponKnown": all_armed,
                    "known": slot == self.local_slot or not self.guest,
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
            "otherDamage": self.other_damage,
            "restDamage": self.rest_damage,
            "guest": self.guest,
            "partyDps": round(party_dps, 1),
            "members": rows,
            "recentHits": list(self.recent_feed)[:5],
        }
