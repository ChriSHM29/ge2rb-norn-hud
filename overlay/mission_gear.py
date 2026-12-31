"""
What to take to a mission, from the blades and guns you own: the one that deals the most damage to its targets, worked
out with the formula and the defences of the game. Skills are not counted.
"""
from __future__ import annotations

from craft_planner import BLADE_CLASSES, GUN_CLASSES
from damage import blade_pct, gun_pct
from ge2rb_reader import weapon_elements

KEEP = 0.95  # what you wear is not worth changing for less than this
CLOSE = 0.9  # from here on another one is nearly as good
PLACES = 2  # parts of each target you can expect to hit: the best ones for that weapon
TYPES = ("slash", "crush", "pierce")


def _hits(g: dict, targets: list[list[dict]]) -> list[float]:
    """What a hit deals to each target, on the best parts for that weapon."""
    blade = g["category"] == 14
    attack = sum(g["stats"][:3]) if blade else max(g["stats"][:3])
    out = []
    for parts in targets:
        best = sorted(((blade_pct if blade else gun_pct)(g["stats"], p) for p in parts), reverse=True)[:PLACES]
        out.append(attack * sum(best) / len(best) / 100)
    return out


def _facts(g: dict, targets: list[dict], hits: list[float]) -> dict:
    elements = weapon_elements(g["category"], g["stats"])
    weak = [t for t in targets if any(e in (t.get("weaknesses") or []) for e in elements)]
    resist = [t for t in targets if t not in weak and any(e in (t.get("resistances") or []) for e in elements)]
    physical = g["stats"][:3]
    return {
        "name": g["name"],
        "equipped": g["equipped"],
        # A gun fires crush or pierce with the same attack; a blade adds up what it deals
        "attack": sum(physical) if g["category"] == 14 else max(physical),
        "type": TYPES[physical.index(max(physical))] if g["category"] == 14 and sum(1 for v in physical if v) == 1 else "",
        "elements": elements,
        "weak": len(weak),
        "resist": len(resist),
        # All the targets have to fall, so what counts is the time: one it hardly hurts weighs more than one it melts
        "damage": round(len(hits) / sum(1 / max(h, 0.01) for h in hits)),
    }


def _pick(mine: list[dict]) -> dict | None:
    if not mine:
        return None
    best = max(mine, key=lambda f: (f["damage"], f["equipped"], f["attack"]))
    worn = next((f for f in mine if f["equipped"]), None)
    if worn and worn["damage"] >= KEEP * best["damage"]:
        best = worn
    rest = [f for f in mine if f is not best and f is not worn]
    near = max((f for f in rest if f["damage"] >= CLOSE * best["damage"]), key=lambda f: f["damage"], default=None)
    # With more attack on its card but worse here: the one that is easy to take by mistake
    trap = max((f for f in rest if f["attack"] > best["attack"] and f["damage"] < CLOSE * best["damage"]), key=lambda f: f["attack"], default=None)
    return {"best": best, "worn": None if best is worn else worn, "near": near, "trap": trap}


def what_to_take(gear: list[dict], blade: str, gun: str, targets: list[dict]) -> dict | None:
    """Best blade and gun of the classes in use for these targets, None before the storage is read."""
    # The small ones fall with anything, so they only count when there is nothing else
    main = [t for t in targets if t.get("size") != "Small"] or targets
    tables = [(t["name"], t["hitzoneStates"][0]["parts"]) for t in main if t.get("hitzoneStates")]
    if not gear or not tables:
        return None
    immune = [name for name, parts in tables if not any(blade_pct([1, 1, 1, 0, 0, 0, 0], p) for p in parts)]
    picks = {}
    for key, category, classes, cls in (("blade", 14, BLADE_CLASSES, blade), ("gun", 15, GUN_CLASSES, gun)):
        mine = [g for g in gear if g["category"] == category and g["sub"] < len(classes) and classes[g["sub"]] == cls and any(g["stats"][:3])]
        parts = [p for name, p in tables if key == "gun" or name not in immune]
        picks[key] = _pick([_facts(g, targets, _hits(g, parts)) for g in mine]) if parts else None
    if not picks["blade"] and not picks["gun"]:
        return None
    return {**picks, "targets": len(targets), "immune": sorted(set(immune))}
