"""
A text file for each hunt with everything the DPS meter was told, what it did with it and why.

It only writes down what `damage_match` decides, so what it says is what was counted. It is meant to be read by a person:
a line for each hit, a line now and then with the state of the meter, and at the end the sums, each checked against the
HP that the enemies really lost.
"""
from __future__ import annotations

from collections import Counter, defaultdict
from dataclasses import dataclass, field
import logging
from pathlib import Path
import re
import struct
import threading
import time
from typing import Any, Iterable, Optional

from damage_match import WEAPON_BLADE, WEAPON_GUN, Hit

log = logging.getLogger("norn")

KEEP = 30  # files
NAME_WIDTH = 32
# What was told is decided up to this long after, and the lines have to be in order
WAIT_SEC = 2.0
STATE_EVERY_SEC = 10

WHY = {
    "counted": "",
    "poison": "poison that no hit put, so it is nobody's",
    "owned": "poison, of the player whose hit put it",
    "poisoned": "this hit put the poison, so its damage is of this player from now on",
    "undone": "UNDONE by the game: it gave the enemy back the HP it had before, so nothing was lost",
    "untold": "UNTOLD: the HP went down and the game said nothing. It should never happen",
    "healed": "the enemy got HP back",
    "yours": "your game's damage, and the enemy did lose that HP",
    "part": "your game's damage, cut to what the enemy really lost",
    "refused": "NOT COUNTED: the enemy did not lose HP in the next 1.5 s, so the host did not take this hit",
    "rest": "HP the enemy lost. As a guest, only your own hits say which part was yours",
}

MODES = {
    "hosting": "HOSTING: this game takes the HP, so it says what each hit takes",
    "guest": "GUEST: the game of the host takes the HP, so only your own hits are known",
    "blind": "WITHOUT THE OBSERVER: only the HP of the enemies is known, not who takes it",
}

HELP = """How to read it
  time      since the mission began, minutes:seconds
  damage    what the game computed for the hit
  HP        of the enemy before and after it
  counted   what the meter added. It is less than the damage in the last blow, which only takes the HP left
  inside    the variables of the hit in the memory of the game:
              tier    0 to 3, how good the spot was. 2 and 3 are the critical ones
              kind    of damage, 0 to 5
              move    of the body that made the hit, 0 for a shot
              flags   04 marks a shot
              part    of the enemy that was hit
              n       number of the hit, 0 if the game does not number it
              attack  values of the hit before the defence of the enemy: cut, crush, pierce and the four elements
"""


@dataclass
class Note:
    at: float
    what: str
    enemy: Optional[int] = None
    hit: Optional[Hit] = None
    damage: int = 0
    before: Optional[int] = None
    after: Optional[int] = None
    counted: int = 0
    text: str = ""


@dataclass
class _Enemy:
    first: int
    last: int
    healed: int = 0
    counted: int = 0


@dataclass
class _Hunt:
    start: float
    wall: float
    mode: str = ""
    info: dict[str, Any] = field(default_factory=dict)
    enemies: dict[int, _Enemy] = field(default_factory=dict)
    names: dict[int, str] = field(default_factory=dict)
    most: dict[int, int] = field(default_factory=dict)
    looks: int = 0
    told: int = 0
    lost_events: int = 0
    longest_gap: float = 0.0
    last_look: float = 0.0
    state_at: float = 0.0
    state_looks: int = 0
    notes: list[Note] = field(default_factory=list)
    decided: Counter = field(default_factory=Counter)
    amounts: Counter = field(default_factory=Counter)


def _time(sec: float) -> str:
    return f"{int(sec // 60):02}:{sec % 60:06.3f}"


def describe(hit: Optional[Hit]) -> str:
    """The card of the hit, as the game has it."""
    if hit is None or len(hit.card) < 84:
        return ""

    def at(offset: int, fmt: str) -> Any:
        return struct.unpack_from("<" + fmt, hit.card, offset - 0x08)

    effect, attack = at(0x52, "B")[0], at(0x14, "7h")
    part, number = at(0x08, "I")[0], at(0x0C, "H")[0]
    move, item = at(0x4C, "2H")
    tier = "?" if hit.tier is None else hit.tier
    kind = effect >> 2 if effect < 24 else "?"
    return (
        f"tier={tier} kind={kind} move={move:02X} flags={at(0x58, 'B')[0]:02X} part={part:08X} n={number}"
        f" item={item:04X} attack={','.join(map(str, attack))}"
    )


class CombatLog:
    def __init__(self, folder: Path):
        self.folder = folder
        self.enabled = False
        self._hunt: Optional[_Hunt] = None
        self._path: Optional[Path] = None
        self._lock = threading.RLock()

    # --- What the meter tells, from its own threads

    def look(self, now: float, mode: str, enemies: Iterable[tuple[int, int]], told: int):
        if not self.enabled:
            return
        with self._lock:
            hunt = self._hunt
            if hunt is None:
                hunt = self._hunt = _Hunt(now, time.time(), last_look=now, state_at=now)
            hunt.longest_gap = max(hunt.longest_gap, now - hunt.last_look)
            hunt.last_look = now
            hunt.looks += 1
            hunt.told += told
            if mode != hunt.mode:
                hunt.mode = mode
                hunt.notes.append(Note(now, "state", text=MODES[mode]))
            for enemy, hp in enemies:
                seen = hunt.enemies.get(enemy)
                if seen is None:
                    hunt.enemies[enemy] = _Enemy(hp, hp)
                    hunt.notes.append(Note(now, "state", enemy, text=f"appears with {hp:,} HP"))
                else:
                    seen.last = hp
            if now - hunt.state_at >= STATE_EVERY_SEC:
                rate = (hunt.looks - hunt.state_looks) / (now - hunt.state_at)
                alive = ", ".join(f"{self._name(e)} {x.last:,} HP" for e, x in hunt.enemies.items() if x.last > 0)
                hunt.notes.append(Note(now, "meter", text=f"{rate:.0f} looks/s, {hunt.told} events read, {hunt.lost_events} lost. Alive: {alive or 'nobody'}"))
                hunt.state_at, hunt.state_looks = now, hunt.looks

    def missed(self, count: int):
        if self.enabled and self._hunt:
            self._hunt.lost_events += count

    def say(self, what: str, at: float, enemy: int, hit: Optional[Hit] = None, damage: int = 0, before=None, after=None, counted: int = 0):
        if not self.enabled or self._hunt is None:
            return
        with self._lock:
            hunt = self._hunt
            hunt.notes.append(Note(at, what, enemy, hit, damage, before, after, counted))
            hunt.decided[what] += 1
            hunt.amounts[what] += counted if counted else damage
            seen = hunt.enemies.setdefault(enemy, _Enemy(before or 0, after or 0))
            if what == "healed":
                seen.healed += damage
            # As a guest your hits only say which part of the HP was yours, and that HP is already counted
            seen.counted += 0 if what in ("yours", "part") else counted

    def event(self, text: str):
        """Something that happened to the meter itself."""
        if self.enabled and self._hunt:
            with self._lock:
                self._hunt.notes.append(Note(time.monotonic(), "meter", text=text))

    # --- What the overlay knows, once per poll

    def follow(self, info: dict[str, Any], enemies: Iterable[dict]):
        if not self.enabled or self._hunt is None:
            return
        with self._lock:
            self._hunt.info = info
            for enemy in enemies:
                self._hunt.names[enemy.get("uid")] = enemy.get("name") or "Enemy"
                self._hunt.most[enemy.get("uid")] = int(enemy.get("maxHp") or 0)
            self._write(time.monotonic() - WAIT_SEC)

    def finish(self, combat: dict[str, Any]) -> Optional[Path]:
        """Writes what is left and the sums."""
        with self._lock:
            hunt, path = self._hunt, None
            if self.enabled and hunt and (self._path or hunt.decided):
                self._write(None)
                path = self._path
                self._append(self._sums(hunt, combat))
            self._hunt = self._path = None
        return path

    # --- The file

    def _name(self, enemy: Optional[int]) -> str:
        if enemy is None:
            return ""
        number = f" #{enemy}"
        return self._hunt.names.get(enemy, "Enemy")[: NAME_WIDTH - len(number)] + number

    def _who(self, hit: Optional[Hit]) -> str:
        if hit is None:
            return "-"
        return (self._hunt.info.get("names") or {}).get(hit.slot) or f"Slot {hit.slot + 1}"

    def _line(self, note: Note) -> str:
        when = _time(max(0.0, note.at - self._hunt.start))
        if note.what in ("state", "meter"):
            name = f"{self._name(note.enemy)} " if note.enemy is not None else ""
            return f"{when}  {'=' if note.what == 'state' else '.'} {name}{note.text}"
        weapon = {WEAPON_BLADE: "blade", WEAPON_GUN: "shot"}.get(note.hit.weapon, "?") if note.hit else ""
        if note.what == "owned":
            weapon = "venom"
        crit = "crit" if note.hit and note.what != "owned" and note.hit.tier is not None and note.hit.tier >= 2 else ""
        hp = "" if note.before is None else f"{note.before:>9,} -> {note.after:<9,}"
        why = WHY[note.what]
        if note.what == "counted" and note.counted < note.damage:
            why = "last blow: only the HP left" if note.after == 0 else "the game stopped it at this HP"
        line = f"{when}  {self._who(note.hit):<12.12} {weapon:<5} {crit:<4} {note.damage:>8,}  {self._name(note.enemy):<{NAME_WIDTH}} {hp:<22} {note.counted:>8,}  {why}"
        inside = "" if note.what == "owned" else describe(note.hit)
        return f"{line.rstrip()}  | {inside}" if inside else line.rstrip()

    def _write(self, until: Optional[float]):
        hunt = self._hunt
        ready = sorted((n for n in hunt.notes if until is None or n.at <= until), key=lambda n: n.at)
        if not ready or not (self._path or hunt.decided):
            return
        done = {id(n) for n in ready}
        hunt.notes = [n for n in hunt.notes if id(n) not in done]
        if self._path is None:
            self._open(hunt)
        self._append("\n".join(self._line(n) for n in ready) + "\n")

    def _open(self, hunt: _Hunt):
        mission = str(hunt.info.get("mission") or "Unknown mission")
        safe = re.sub(r"[^\w' -]+", "", mission).strip()[:50] or "hunt"
        stamp = time.localtime(hunt.wall)
        self._path = self.folder / f"{time.strftime('%Y-%m-%d %H-%M-%S', stamp)} {safe}.txt"
        names, npcs, local = hunt.info.get("names") or {}, hunt.info.get("npcs") or (), hunt.info.get("localSlot", 0)
        party = ", ".join(f"{name} ({'you' if slot == local else 'NPC' if slot in npcs else 'player'})" for slot, name in sorted(names.items()))
        head = [
            f"NORN HUD combat log: {mission}, {time.strftime('%Y-%m-%d %H:%M:%S', stamp)}",
            f"Party: {party or 'unknown'}",
            "",
            HELP,
            f"{'time':<9}  {'who':<12} {'with':<5} {'':<4} {'damage':>8}  {'enemy':<{NAME_WIDTH}} {'HP before -> after':<22} {'counted':>8}  why | inside",
            "-" * 140,
        ]
        try:
            self.folder.mkdir(parents=True, exist_ok=True)
            for old in sorted(self.folder.glob("????-??-?? *.txt"))[: -KEEP + 1]:
                old.unlink()
        except OSError:
            log.exception("The old combat logs could not be cleaned")
        self._append("\n".join(head) + "\n")

    def _append(self, text: str):
        try:
            with open(self._path, "a", encoding="utf-8") as f:
                f.write(text)
        except OSError:
            log.exception("The combat log could not be written, so it stops here")
            self.enabled = False

    def _sums(self, hunt: _Hunt, combat: dict[str, Any]) -> str:
        out = ["", "=" * 140, "ENEMIES: the HP that went away, from looking at it, against what was counted", ""]
        out.append(f"  {'enemy':<32} {'most HP':>9} {'at first':>9} {'at last':>9} {'got back':>9} {'lost':>10} {'counted':>10} {'difference':>11}")
        totals: dict[str, int] = defaultdict(int)
        for enemy, x in sorted(hunt.enemies.items()):
            lost = x.first - x.last + x.healed
            totals["lost"] += lost
            totals["counted"] += x.counted
            out.append(
                f"  {self._name(enemy):<{NAME_WIDTH}} {hunt.most.get(enemy, 0):>9,} {x.first:>9,} {x.last:>9,} {x.healed:>9,} {lost:>10,} {x.counted:>10,}"
                f" {x.counted - lost:>11,}{'' if x.counted == lost else '  <<<'}"
            )
        off = totals["counted"] - totals["lost"]
        out.append(f"  {'TOTAL':<32} {'':>39} {totals['lost']:>10,} {totals['counted']:>10,} {off:>11,}")
        out += ["", f"  {'OK: everything the enemies lost was counted, and nothing else' if not off else 'NOT OK: look for UNTOLD and <<< above'}", ""]
        out += ["PARTY: what the meter shows", ""]
        for m in combat.get("members") or []:
            if not m.get("known", True):
                out.append(f"  {m['name']:<14} not known: only the game of the host knows it")
                continue
            crit = "?" if m["critRatePct"] is None else f"{m['critRatePct']}%"
            out.append(
                f"  {m['name']:<14} {m['totalDamage']:>9,}  {m['sharePct']:>5}%  {m['dps']:>7}/s  {m['hits']:>4} hits  crit {crit:<6}"
                f" blade {m['bladeDamage']:,}, shots {m['gunDamage']:,}, poison {m.get('poisonDamage', 0):,}{'' if m.get('weaponKnown', True) else ', and some of unknown weapon'}, best hit {m['maxHit']:,}"
            )
        out.append(f"  {'Other poison':<14} {combat.get('otherDamage', 0):>9,}")
        out.append(f"  {'Unknown':<14} {combat.get('restDamage', 0):>9,}")
        out.append(f"  {'TOTAL':<14} {combat.get('totalDamage', 0):>9,}  in {combat.get('elapsedSec', 0)} s with some enemy alive")
        out += ["", "DECISIONS: how many times each, and how much HP or damage", ""]
        out += [f"  {what:<9} {times:>5}  {hunt.amounts[what]:>10,}  {WHY[what] or 'the hit took HP'}" for what, times in hunt.decided.most_common()]
        seconds = max(0.001, hunt.last_look - hunt.start)
        out += [
            "", "METER", "",
            f"  {hunt.looks:,} looks at the HP in {seconds:.0f} s ({hunt.looks / seconds:.0f} per second), the longest wait {hunt.longest_gap * 1000:.0f} ms",
            f"  {hunt.told:,} events read from the game, {hunt.lost_events} lost",
            "",
        ]  # fmt: skip
        return "\n".join(out)
