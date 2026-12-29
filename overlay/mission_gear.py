"""
What to take to a mission, from the blades and guns you own. It compares only attack and element: how much damage
an element adds is not known, so it never trades much attack for one, and says so when two are close.
"""
from __future__ import annotations

from craft_planner import BLADE_CLASSES, GUN_CLASSES
from ge2rb_reader import weapon_elements

SIMILAR = 0.9  # attack that counts as the same, so the element decides
WORTH_IT = 0.5  # least attack, next to the first choice, to offer another one for its element
CLOSE = 0.8  # from here on it is too close to call
TYPES = ("slash", "crush", "pierce")


def _facts(g: dict, targets: list[dict]) -> dict:
    elements = weapon_elements(g["category"], g["stats"])
    weak = [t for t in targets if any(e in (t.get("weaknesses") or []) for e in elements)]
    resist = [t for t in targets if t not in weak and any(e in (t.get("resistances") or []) for e in elements)]
    physical = g["stats"][:3]
    return {
        "name": g["name"],
        "equipped": g["equipped"],
        "blade": g["category"] == 14,
        # A gun fires crush or pierce with the same attack; a blade adds up what it deals
        "attack": sum(physical) if g["category"] == 14 else max(physical),
        "type": TYPES[physical.index(max(physical))] if g["category"] == 14 and sum(1 for v in physical if v) == 1 else "",
        "elements": elements,
        "weak": len(weak),
        "resist": len(resist),
    }


def _net(f: dict) -> int:
    """Targets its element helps with. A gun loses nothing when it is resisted: it can fire other bullets."""
    return f["weak"] - (f["resist"] if f["blade"] else 0)


def _pick(mine: list[dict]) -> dict | None:
    if not mine:
        return None
    top = max(f["attack"] for f in mine)
    best = max((f for f in mine if f["attack"] >= SIMILAR * top), key=lambda f: (_net(f), f["attack"], f["equipped"]))
    worn = next((f for f in mine if f["equipped"]), None)
    if worn and worn["attack"] >= SIMILAR * best["attack"] and _net(worn) >= _net(best):
        best = worn  # not worth changing for a few points
    others = [f for f in mine if _net(f) > _net(best) and f["attack"] >= WORTH_IT * best["attack"]]
    other = max(others, key=lambda f: (f["attack"], _net(f)), default=None)
    return {
        "best": best,
        "strongest": best["attack"] == top,
        "worn": None if best["equipped"] or not worn else worn,
        "other": other,
        "close": bool(other and other["attack"] >= CLOSE * best["attack"]),
    }


def what_to_take(gear: list[dict], blade: str, gun: str, targets: list[dict]) -> dict | None:
    """Best blade and gun of the classes in use for these targets, None before the storage is read."""
    if not gear or not targets:
        return None
    picks = {}
    for key, category, classes, cls in (("blade", 14, BLADE_CLASSES, blade), ("gun", 15, GUN_CLASSES, gun)):
        mine = [g for g in gear if g["category"] == category and g["sub"] < len(classes) and classes[g["sub"]] == cls]
        picks[key] = _pick([_facts(g, targets) for g in mine])
    return {**picks, "targets": len(targets)} if picks["blade"] or picks["gun"] else None
