"""
Build Planner: what is missing to craft a piece of gear and which missions give it,
plus a search over the skills of the God Arcs you own.
Recipes, upgrades and reward tables come from src/data/planner.json; amounts come from the live storage.
"""
from __future__ import annotations

import json
from collections import Counter
from pathlib import Path
from typing import Optional

from gear_art import GearArt
from ge2rb_reader import weapon_elements

KIND_ORDER = {"Blade": 0, "Gun": 1, "Shield": 2, "Unit": 3, "Top": 4, "Bottom": 5}
BLADE_CLASSES = ["Short Blade", "Long Blade", "Buster Blade", "Boost Hammer", "Charge Spear", "Variant Scythe"]
GUN_CLASSES = ["Sniper", "Assault", "Blast", "Shotgun"]
SHIELD_CLASSES = ["Buckler", "Shield", "Tower Shield"]
GEAR_KINDS = {14: "Blade", 15: "Gun", 16: "Shield", 17: "Unit"}
ARC_LISTS = {14: "Melee Weapon", 15: "Gun", 16: "Shield"}  # how the game calls each list of Abandoned God Arcs


class CraftPlanner:
    def __init__(self, data_path: Path, art: Optional[GearArt] = None):
        self.art = art or GearArt([], [], Path())
        data = json.loads(data_path.read_text(encoding="utf-8"))
        self.items: dict[int, list] = {int(k): v for k, v in data["items"].items()}
        self.recipes: dict[int, list[dict]] = {int(k): v for k, v in data["recipes"].items()}
        self.missions: list[list] = data["missions"]
        self.sources: dict[int, dict] = {int(k): v for k, v in data["sources"].items()}
        self.gear: dict[int, list] = {int(k): v for k, v in data["gear"].items()}
        self.skills: dict[int, list] = {int(k): v for k, v in data["skills"].items()}
        # Plain skill that stands for each effect, used to spell out what a bundle contains
        self.effect_skill: dict[int, int] = {}
        for i, (_, _, effects) in self.skills.items():
            if len(effects) == 1 and effects[0][1] == 100:
                self.effect_skill.setdefault(effects[0][0], i)
        self.upgrades: dict[int, list[int]] = {}
        for i, rs in self.recipes.items():
            for r in rs:
                if "base" in r:
                    self.upgrades.setdefault(r["base"], []).append(i)

    def name(self, item_id: int) -> str:
        return self.items.get(item_id, ["?"])[0]

    def kind_label(self, item_id: int) -> str:
        _, kind, sub = self.items[item_id]
        return self._class_name(kind, sub)

    def looks(self, item_id: int) -> dict:
        """What tells a piece apart at a glance: rank, elements and the Aragami it is made from."""
        _, rank, stats, _ = self.gear.get(item_id, (0, 0, [], []))
        cat = next((c for c, k in GEAR_KINDS.items() if k == self.items[item_id][1]), 0)
        mats = [(self.name(i), n) for r in self.recipes.get(item_id, [])[:1] for i, n in r["mats"]]
        return {"rank": rank, "elements": weapon_elements(cat, stats), **self.art.of_gear(mats)}

    @staticmethod
    def _class_name(kind: str, sub: int) -> str:
        classes = {"Blade": BLADE_CLASSES, "Gun": GUN_CLASSES, "Shield": SHIELD_CLASSES}.get(kind, [])
        return classes[sub] if sub < len(classes) else kind

    def owned_upgrade(self, item_id: int, stock: Counter) -> Optional[str]:
        """Name of a later version you own: crafting the item again would be a step back."""
        seen, queue = {item_id}, list(self.upgrades.get(item_id, []))
        while queue:
            nxt = queue.pop(0)
            if nxt in seen:
                continue
            if stock[nxt]:
                return self.name(nxt)
            seen.add(nxt)
            queue += self.upgrades.get(nxt, [])
        return None

    # ------------------------------------------------------------------ routes
    def path_to(self, item_id: int, stock: Counter) -> list[int]:
        """Pieces to craft in order, ending in the item, from the closest one you own or can start from. Empty if owned."""
        if stock[item_id] or self.owned_upgrade(item_id, stock):
            return []
        given = None  # way that starts from a story weapon you do not have
        seen, queue = {item_id}, [[item_id]]
        for path in queue:
            bases = [r.get("base") for r in self.recipes.get(path[0], [])]
            if None in bases or any(stock[b] for b in bases):
                return path
            if given is None and any(b not in self.recipes for b in bases):
                given = path
            for base in bases:
                if base in self.recipes and base not in seen:
                    seen.add(base)
                    queue.append([base, *path])
        return given or [item_id]

    def can_start(self, steps: list[int], stock: Counter) -> bool:
        """False for the few story weapons whose first version is given, not crafted, when you do not have it."""
        return not steps or any(r.get("base") is None or stock[r["base"]] for r in self.recipes[steps[0]])

    def _origin(self, item_id: int) -> list[int]:
        """The item and what it comes from, starting with the first piece of its line."""
        if item_id not in self.recipes:
            return [item_id]
        path = self.path_to(item_id, Counter())
        return path if self.can_start(path, Counter()) else [self.recipes[path[0]][0]["base"], *path]

    def line(self, item_id: int, stock: Counter) -> dict:
        """Every piece from the first one to the item, and what you own that left the line for another branch."""
        steps, base = self.path_to(item_id, stock), None
        if not steps:
            past = self._origin(item_id)
        else:
            base = self._routes(steps[0], stock)[0]["base"]
            past = [] if base is None else self._origin(base) if stock[base] else [base]
        states = ["yours" if stock[i] else "past" for i in past] + ["next" if i == steps[0] else "todo" for i in steps]
        if steps and past and not stock[base]:
            states[0] = "given"
        fresh = bool(steps) and base is None
        return {
            "pieces": [
                {"id": i, "name": self.name(i), "rank": self.gear.get(i, (0, 0))[1], "state": state}
                for i, state in zip([*past, *steps], states)
            ],
            "left": len(steps),
            "fresh": fresh,  # nothing you own leads to it, so its first piece is crafted new
            "branch": self._other_branch(steps, stock) if fresh else [],
        }

    def _other_branch(self, steps: list[int], stock: Counter) -> list[str]:
        """Pieces you own that come from the line but cannot become its last piece."""
        seen, queue, found = set(steps), list(steps[:-1]), []
        for item in queue:
            for up in self.upgrades.get(item, []):
                if up not in seen:
                    seen.add(up)
                    queue.append(up)
                    if stock[up]:
                        found.append(self.name(up))
        return found[:2]

    def _routes(self, item_id: int, stock: Counter) -> list[dict]:
        """Every way to make the item, most advanced first."""
        out = []
        for r in self.recipes.get(item_id, []):
            mats = [
                {"id": i, "name": self.name(i), "need": n, "have": stock[i], "done": stock[i] >= n} for i, n in r["mats"]
            ]
            base = r.get("base")
            base_ok = base is None or stock[base] > 0
            missing = sum(max(0, m["need"] - m["have"]) for m in mats)
            out.append(
                {
                    "base": base,
                    "baseOwned": base_ok,
                    "price": r["price"],
                    "mats": mats,
                    "missing": missing,
                    "ready": base_ok and missing == 0,
                }
            )
        # A base weapon you do not own is further away than any material
        out.sort(key=lambda x: (not x["ready"], not x["baseOwned"], x["missing"], x["price"]))
        return out

    def is_ready(self, item_id: int, stock: Counter) -> bool:
        return any(r["ready"] for r in self._routes(item_id, stock))

    def search(self, query: str, stock: Counter, kind: str = "", limit: int = 5000) -> list[dict]:
        q = query.strip().lower()
        if len(q) < 2 and not kind:
            return []
        hits = [
            i
            for i in self.recipes
            if (not kind or self.items[i][1] == kind) and (q in self.name(i).lower() or q in self.kind_label(i).lower())
        ]
        hits.sort(key=lambda i: (not self.name(i).lower().startswith(q), KIND_ORDER.get(self.items[i][1], 9), self.name(i)))
        return [
            {
                "id": i,
                "name": self.name(i),
                "kind": self.kind_label(i),
                "owned": stock[i],
                "ready": self.is_ready(i, stock),
                "nextId": (self.path_to(i, stock) or [i])[0],
                **self.looks(i),
            }
            for i in hits[:limit]
        ]

    # -------------------------------------------------------------------- plan
    def _other_sources(self, item_id: int, amount: int, stock: Counter) -> list[str]:
        src, out = self.sources.get(item_id, {}), []
        fields = {}
        for low, high, stage in src.get("salvage", []):
            fields.setdefault(stage, []).append((low, high))
        for stage, ranks in list(fields.items())[:2]:
            low, high = min(r[0] for r in ranks), max(r[1] for r in ranks)
            out.append(f"Pick up in {stage} (R{low}-{high})")
        trades = []
        for t in src.get("trades", []):
            times = -(-amount // t["gives"])
            cost = [(i, n * times) for i, n in t["cost"]]
            trades.append((all(stock[i] >= n for i, n in cost), cost))
        trades.sort(key=lambda x: not x[0])
        for can, cost in trades[:1]:
            cost = " + ".join(f"{n} {self.name(i)}" for i, n in cost)
            out.append(f"Trade {cost}" + (" (you have it)" if can else ""))
        return out

    def farm_list(self, missing: list[dict], limit: int = 6) -> list[dict]:
        """Missions that give the most missing materials first, then the best rates."""
        found: dict[int, dict[str, int]] = {}
        for mat in missing:
            for idx, rate in self.sources.get(mat["id"], {}).get("missions", []):
                found.setdefault(idx, {})[mat["name"]] = rate
        ranked = sorted(
            found.items(), key=lambda kv: (-len(kv[1]), not self.missions[kv[0]][3], -sum(kv[1].values()), self.missions[kv[0]][1])
        )
        picked, covered = [], set()
        # First cover every material once, then fill up with the next best missions
        for idx, gives in ranked:
            if set(gives) - covered:
                picked.append((idx, gives))
                covered |= set(gives)
        picked += [x for x in ranked if x not in picked]
        out = []
        for idx, gives in picked[:limit]:
            name, rank, field, mission_id = self.missions[idx]
            out.append(
                {
                    "missionId": mission_id,
                    "name": name,
                    "rankLabel": f"R{rank:02d}",
                    "field": field,
                    **self.art.of_mission(mission_id),
                    "gives": [{"name": n, "rate": r} for n, r in sorted(gives.items(), key=lambda kv: -kv[1])],
                }
            )
        return out

    def plan(self, item_id: Optional[int], stock: Counter, synced: bool = True) -> Optional[dict]:
        """synced=False: the amounts are old or unknown, so it never says the item is ready."""
        if item_id not in self.recipes:
            return None
        route = self._routes(item_id, stock)[0]
        missing = [m for m in route["mats"] if not m["done"]]
        for m in route["mats"]:
            m.update(self.art.of_material(m["name"]))
        for m in missing:
            m["other"] = self._other_sources(m["id"], m["need"] - m["have"], stock)
        base = route["base"]
        return {
            "id": item_id,
            "name": self.name(item_id),
            "kind": self.kind_label(item_id),
            **self.looks(item_id),
            "synced": synced,
            "owned": stock[item_id],
            "ownedUpgrade": None if stock[item_id] else self.owned_upgrade(item_id, stock),
            "ready": synced and route["ready"],
            "price": route["price"],
            "base": None
            if base is None
            else {"id": base, "name": self.name(base), "owned": route["baseOwned"], "craftable": base in self.recipes},
            "materials": route["mats"],
            "doneCount": sum(m["done"] for m in route["mats"]),
            "missions": self.farm_list(missing),
        }

    # ------------------------------------------------------------------ skills
    def _parts(self, skill_id: int) -> tuple[set[int], list[str], list[str]]:
        """Effects a skill gives, and the names of the plain skills it raises and lowers."""
        gives, up, down = set(), [], []
        for effect, pct in self.skills[skill_id][2]:
            plain = self.effect_skill.get(effect)
            name = self.skills[plain][0] if plain else ""
            if pct > 0:
                gives.add(effect)
            if name:
                (up if pct > 0 else down).append(name)
        return gives, up, down

    def _skill_info(self, skill_id: int) -> dict:
        gives, up, down = self._parts(skill_id)
        bundle = len(self.skills[skill_id][2]) > 1
        return {
            "id": skill_id,
            "name": self.skills[skill_id][0],
            "text": self.skills[skill_id][1],
            "bundle": bundle,
            "contains": up if bundle else [],
            "lowers": down,
        }

    def _covers(self, wanted: int, gear: dict) -> set[int]:
        """Slots of the gear that provide the wanted skill: itself, a bundle with it, or together all its parts."""
        slots = [(k, s) for k, (s, _) in enumerate(gear["skills"]) if s in self.skills]
        exact = {k for k, s in slots if s == wanted}
        need = self._parts(wanted)[0]
        parts = {k: self._parts(s)[0] & need for k, s in slots}
        if need and need <= set().union(*parts.values(), set()):
            return exact | {k for k, p in parts.items() if p}
        return exact

    def effects(self, skills: list) -> Counter:
        """Effect -> level that a set of (skill, level) adds up to."""
        out = Counter()
        for skill, level in skills:
            effects = self.skills.get(skill, ("", "", []))[2]
            # A few special unit skills count in thousandths (1000 = the full 10 levels)
            whole = 1000 if any(abs(pct) > 100 for _, pct in effects) else 100
            for effect, pct in effects:
                out[effect] += level * pct / whole
        return out

    def skill_level(self, wanted: int, skills: list) -> int:
        """Level at which a piece gives the wanted skill: by itself, inside a bundle, or adding up its parts."""
        exact = max((lv for s, lv in skills if s == wanted), default=0)
        need = {e: v for e, v in self.effects([(wanted, 1)]).items() if v > 0}
        if not need:
            return exact
        gives = self.effects(skills)
        return max(exact, round(min(10, min(gives[e] / v for e, v in need.items()))))

    def where_to_get(self, wanted: list[int], stock: Counter, kind: str = "", cls: str = "", limit: int = 6) -> list[dict]:
        """Craftable gear that comes with the wanted skills, the closest to your storage first."""
        found = []
        for i, (_, rank, _, skills) in self.gear.items():
            if i not in self.recipes or stock[i] or (kind and self.items[i][1] != kind) or (cls and self.kind_label(i) != cls):
                continue
            levels = [self.skill_level(w, skills) for w in wanted]
            if any(levels):
                found.append((-sum(lv > 0 for lv in levels), i, rank, levels))
        most = min((f[0] for f in found), default=0)
        rows = []
        for has, i, rank, levels in found:
            if has != most or self.owned_upgrade(i, stock):
                continue
            steps = self.path_to(i, stock)
            if not self.can_start(steps, stock):
                continue
            route = self._routes(steps[0], stock)[0]
            rows.append(((len(steps), route["missing"], rank, -sum(levels), i), i, steps, levels))
        rows.sort(key=lambda r: r[0])
        return [
            {
                "id": i,
                "name": self.name(i),
                "kind": self.kind_label(i),
                **self.looks(i),
                "steps": len(steps),
                "nextId": steps[0],
                "line": self.line(i, stock),
                "ready": len(steps) == 1 and self.is_ready(i, stock),
                "gives": [{"name": self.skills[w][0], "level": lv} for w, lv in zip(wanted, levels) if lv],
            }
            for _, i, steps, levels in rows[:limit]
        ]

    def gear_class(self, g: dict) -> str:
        return self._class_name(GEAR_KINDS[g["category"]], g["sub"])

    @staticmethod
    def arc_places(arcs: list[dict]) -> dict[tuple, dict]:
        """
        Where the game shows each Abandoned God Arc in Install Skill, sorted By Acquisition: the newest first, with
        every class of blade, gun or shield in the same list. Of several equal ones, the first.
        """
        out: dict[tuple, dict] = {}
        for category, name in ARC_LISTS.items():
            same = sorted((a for a in arcs if a["category"] == category), key=lambda a: -a.get("order", 0))
            for k, a in enumerate(same, 1):
                out.setdefault((category, a["sub"], a["skill"], a["level"]), {"list": name, "place": k, "placeTotal": len(same)})
        return out

    def arcs_with(self, wanted: list[int], arcs: list[dict], gear: list[dict], kind: str = "", cls: str = "") -> list[dict]:
        """Abandoned God Arcs with any of the wanted skills, by level. A class says which ones go into it: all of its category."""
        worn = {g["category"]: g["name"] for g in gear if g["equipped"] and g["category"] != 17}
        for k, classes in ((14, BLADE_CLASSES), (15, GUN_CLASSES), (16, SHIELD_CLASSES)):
            kind = kind or (GEAR_KINDS[k] if cls in classes else "")
        rows: dict[tuple, dict] = {}
        places = self.arc_places(arcs)
        for a in arcs:
            if a["skill"] not in self.skills or (kind and GEAR_KINDS[a["category"]] != kind):
                continue
            has = sum(1 for w in wanted if self.skill_level(w, [(a["skill"], a["level"])]) > 0)
            if not has:
                continue
            place = places[a["category"], a["sub"], a["skill"], a["level"]]
            row = rows.setdefault(
                (a["category"], a["skill"], a["level"]),
                {**self._skill_info(a["skill"]), "level": a["level"], "worn": worn.get(a["category"], ""), "count": 0, "has": has, "place": 0},
            )
            row["count"] += 1
            if not row["place"] or place["place"] < row["place"]:  # of several equal ones, the first in the list
                row.update(place, kind=self.gear_class(a))
        return sorted(rows.values(), key=lambda r: (-r["has"], not r["worn"], -r["level"], r["list"], r["name"]))

    @staticmethod
    def elements(category: int, stats: list[int]) -> list[str]:
        return weapon_elements(category, stats)

    @staticmethod
    def places(gear: list[dict]) -> dict[int, tuple[int, int]]:
        """Storage slot -> (position, total) in the game's list of that exact class."""
        lists: dict[tuple, list[dict]] = {}
        for g in gear:
            lists.setdefault((g["category"], g["sub"] if g["category"] != 17 else 0), []).append(g)
        out = {}
        for same in lists.values():
            same.sort(key=lambda g: (g["order"], g["slot"]))
            out.update({g["slot"]: (n + 1, len(same)) for n, g in enumerate(same)})
        return out

    def skill_search(self, gear: list[dict], wanted: list[int], query: str = "", kind: str = "", cls: str = "") -> dict:
        """
        Skills found on your gear (matching the text) and the gear that has every wanted skill first.
        With no wanted skill, a kind or class lists that gear in the game's order.
        """
        wanted = [w for w in wanted if w in self.skills]
        places = self.places(gear)
        gear = [g for g in gear if (not kind or GEAR_KINDS[g["category"]] == kind) and (not cls or self.gear_class(g) == cls)]
        q = query.strip().lower()

        found = []
        on_gear = {s for g in gear for s, _ in g["skills"] if s in self.skills}
        inside = {self.effect_skill[e] for s in on_gear for e in self._parts(s)[0] if e in self.effect_skill}
        for s in on_gear | inside:
            info = self._skill_info(s)
            if s in wanted or (q and not any(q in n.lower() for n in [info["name"], *info["contains"]])):
                continue
            info["on"] = Counter(GEAR_KINDS[g["category"]] for g in gear if self._covers(s, g))
            info["count"] = info["on"].total()
            info["rank"] = (q != "" and q not in info["name"].lower(), info["bundle"], -info["count"], info["name"])
            found.append(info)
        found.sort(key=lambda i: i.pop("rank"))
        # Typing also reaches the skills you do not have yet, to mark them as goals
        known = {i["name"] for i in found} | {self.skills[w][0] for w in wanted}
        others = [self._skill_info(s) for s, (name, _, _) in self.skills.items() if len(q) > 1 and name not in known]
        others = [i for i in others if any(q in n.lower() for n in [i["name"], *i["contains"]])]
        others.sort(key=lambda i: (q not in i["name"].lower(), not i["name"].lower().startswith(q), i["name"]))

        rows = []
        for g in gear if wanted or kind or cls else []:
            hits = {w: self._covers(w, g) for w in wanted}
            has = [w for w in wanted if hits[w]]
            if wanted and not has:
                continue
            matched = set().union(*hits.values())
            rows.append(
                {
                    **(self.looks(g["id"]) if g["id"] in self.recipes else {}),
                    "name": g["name"],
                    "kind": self.gear_class(g),
                    "rank": g["rank"],
                    "place": places[g["slot"]][0],
                    "placeTotal": places[g["slot"]][1],
                    "equipped": g["equipped"],
                    "elements": self.elements(g["category"], g["stats"]),
                    "has": len(has),
                    "missing": [self.skills[w][0] for w in wanted if not hits[w]],
                    "skills": [
                        {**self._skill_info(s), "level": lv, "match": k in matched}
                        for k, (s, lv) in enumerate(g["skills"])
                        if s in self.skills
                    ],
                    "order": (-len(has), g["order"], g["slot"]),
                }
            )
        rows.sort(key=lambda r: r.pop("order"))
        return {
            "wanted": [self._skill_info(w) for w in wanted],
            "skills": found,
            "others": others,
            "gear": rows,
            "gearTotal": len(gear),
        }
