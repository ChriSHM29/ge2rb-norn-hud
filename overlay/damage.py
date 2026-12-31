"""
How much of its attack a hit deals, with the formula of the game (GE2RB.exe, 0x01F8C76A for blades and 0x01F8CCD5 for
shots). Checked against recorded hits: exact for nearly all of them. Not here: sniper shots do 20% more on very soft
parts, and some hits on small Aragami do a quarter, nobody knows why yet.

    damage = (cut x its % + crush x its % + pierce x its %) x element multiplier

The multiplier comes from the level of the element in the weapon and from how the part takes it: 0 very weak, 1 weak,
2 normal, 3 resists, 4 resists a lot. Skills are not here.
"""
from __future__ import annotations

NORMAL = 100
RESISTED = {3: 80, 4: 20}
# Level of the element -> multiplier on a very weak and on a weak part
BLADE = {1: (150, 125), 2: (175, 150), 3: (200, 175), 4: (225, 200)}
SHOT = {1: (100, 100), 2: (125, 113), 3: (150, 125), 4: (200, 150), 5: (250, 175), 6: (300, 200), 7: (350, 225)}
BLADE_KEYS = ("bladeSunder", "bladeCrush", "bladePierce")


def multiplier(level: int, grade: int, table: dict[int, tuple[int, int]]) -> int:
    if grade >= 3:
        return RESISTED[grade]
    return table[min(level, max(table))][grade] if grade < 2 else NORMAL


def element_pct(levels, part: dict, table: dict[int, tuple[int, int]]) -> int:
    """With more than one element the game uses the one that does more. 100 with none, or if the part was never measured."""
    grades = part.get("elements")
    return max((multiplier(v, g, table) for v, g in zip(levels, grades or []) if v > 0), default=NORMAL)


def blade_pct(stats, part: dict) -> float:
    """% of the attack of a blade (its 7 numbers) that gets to a part."""
    attack = sum(stats[:3])
    physical = sum(v * (part.get(k) or 0) for v, k in zip(stats, BLADE_KEYS))
    return physical / attack * element_pct(stats[3:7], part, BLADE) / 100 if attack else 0.0


def gun_pct(stats, part: dict) -> float:
    """The same for a gun, with its best bullet: it can fire crush or pierce, of any element."""
    return max(part.get("gunCrush") or 0, part.get("gunPierce") or 0) * element_pct(stats[3:7], part, SHOT) / 100
