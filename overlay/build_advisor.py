"""
Build advisor: the best set (blade, gun, shield, two units) for a play style with what you own,
and a goal set that adds craftable gear within reach, with its material checklist.
"""
from __future__ import annotations

from collections import Counter

from craft_planner import GEAR_KINDS, CraftPlanner

# Skill -> weight. Attack (or defense) of the part that matters is weighed separately in POWER.
BUILDS: dict[str, dict] = {
    "melee": {
        "label": "MELEE",
        "text": "Full damage with the blade",
        "power": {14: 45, 15: 4, 16: 6},
        "skills": {
            "Melee ATK": 10, "Burst: Melee ATK": 9, "Combo Master": 7, "Burst: Combo Master": 6,
            "Melee Attack Specialist": 6, "All Out Attack": 5, "Sword Master": 5, "Melee Attack Speed": 5,
            "Burst: Upgrade Blood Arts": 5, "Burst Duration": 4, "Athlete": 3, "Stamina": 2,
        },
    },
    "gun": {
        "label": "GUN",
        "text": "Full damage with bullets, and the OP to pay for them",
        "power": {14: 8, 15: 45, 16: 6},
        "skills": {
            "Gun ATK": 10, "Burst: Gun ATK": 9, "Frugal": 7, "Trigger Happy": 6, "Oracle": 5,
            "Oracle Absorption": 5, "Burst: Oracle Auto-Recovery": 4, "Burst: Oracle Absorption": 3,
            "Devour Oracle Absorb": 3, "Gun Speed Specialist": 3, "Burst Duration": 3,
        },
    },
    "status": {
        "label": "STATUS",
        "text": "Venom, Hold and Bind as often as possible",
        "power": {14: 25, 15: 8, 16: 6},
        "skills": {
            "Debuff Stacking": 10, "Venom": 8, "Hold": 8, "Bind": 7, "Burst: Debuff Stacking": 7,
            "Melee ATK": 4, "Combo Master": 4, "Hidden Attack": 3, "Burst Duration": 3, "Athlete": 3,
        },
    },
    "tank": {
        "label": "TANK",
        "text": "Stay alive and take the hits",
        "power": {14: 15, 15: 4, 16: 30},
        "skills": {
            "Firm Stand": 9, "DEF": 8, "HP": 8, "Burst: Automatic Recovery": 7, "Burst: Melee ATK HP Absorb": 7,
            "Reduced Guard Damage": 6, "Devour HP Absorb": 6, "Prepared": 5, "Burst: DEF": 5, "Guard Speed": 4,
            "Stamina": 3,
        },
    },
    "support": {
        "label": "SUPPORT",
        "text": "Heal, revive and boost the team",
        "power": {14: 12, 15: 12, 16: 8},
        "skills": {
            "Medic": 9, "Giving": 7, "Aid Burst": 7, "Link Aid Recover Amnt": 7, "Item Effect": 6, "Charisma": 6,
            "Item Speed": 5, "Burst: Heal Bullet OP Use": 5, "Mutual Burst": 5, "Oracle": 4, "HP": 4,
            "Burst: Link Aid Strengthen": 4,
        },
    },
    "loot": {
        "label": "LOOT",
        "text": "More and rarer materials",
        "power": {14: 20, 15: 5, 16: 5},
        "skills": {
            "Reward Rate Up": 9, "Lucky": 9, "Greedy": 8, "Gourmet": 8, "Bond Break Reward Up": 7,
            "Connoisseur": 5, "God of Rare Drops": 5, "Rare Item Rewards": 5, "Melee ATK": 4,
        },
    },
}
# Skills that only pay off with some classes
CLASS_SKILLS = {
    "melee": {c: {"Charged Ability Speed": 6} for c in ("Buster Blade", "Boost Hammer", "Charge Spear")},
    "gun": {"Sniper": {"Laser Master": 6}, "Assault": {"Ammo Master": 6}, "Blast": {"Bomb Master": 6, "Pyro Master": 3}},
}
SLOTS = [("BLADE", 14), ("GUN", 15), ("SHIELD", 16), ("UNIT 1", 17), ("UNIT 2", 17)]
CRAFT_COST = 2.0  # a crafted part has to be clearly better than the one you own
MISSING_COST = 0.5


class BuildAdvisor:
    def __init__(self, planner: CraftPlanner):
        self.planner = planner
        self.effect_of = {planner.skills[s][0]: e for e, s in planner.effect_skill.items()}
        self.top_power: dict[tuple, int] = {}
        for i, (_, rank, stats, _) in planner.gear.items():
            _, kind, sub = planner.items[i]
            cat = next(c for c, k in GEAR_KINDS.items() if k == kind)
            key = (cat, sub, rank)
            self.top_power[key] = max(self.top_power.get(key, 0), self._power(cat, stats))

    @staticmethod
    def _power(category: int, stats: list[int]) -> float:
        if category == 14:
            return sum(stats[:3]) * (1 + 0.05 * sum(stats[3:]))
        return 0 if category == 17 else max(stats[:3])

    def _effects(self, skills: list) -> Counter:
        out = Counter()
        for skill, level in skills:
            effects = self.planner.skills.get(skill, ("", "", []))[2]
            # A few special unit skills count in thousandths (1000 = the full 10 levels)
            whole = 1000 if any(abs(pct) > 100 for _, pct in effects) else 100
            for effect, pct in effects:
                out[effect] += level * pct / whole
        return out

    def _candidate(self, item: dict, build: dict, max_rank: int) -> dict:
        cat = item["category"]
        ceiling = max(
            (p for (c, s, r), p in self.top_power.items() if c == cat and s == item["sub"] and r <= max_rank), default=0
        )
        power = self._power(cat, item["stats"]) / ceiling if ceiling else 0
        return {**item, "power": build["power"].get(cat, 0) * min(1.0, power), "effects": self._effects(item["skills"])}

    @staticmethod
    def _score(parts: list, weights: dict[int, float]) -> float:
        total = sum(p["power"] - p.get("cost", 0) for p in parts if p)
        for effect, w in weights.items():
            total += w * max(-10, min(10, sum(p["effects"][effect] for p in parts if p))) / 10
        return total

    def _best_set(self, pools: list[list[dict]], weights: dict[int, float], start: list) -> list:
        """Swaps one part at a time while the whole set improves (the same skill stops adding at Lv10)."""
        best, best_score = None, -1e9
        alone = [max(pool, key=lambda p: self._score([p], weights), default=None) for pool in pools]
        for parts in (list(start), alone):
            if parts[3] and parts[4] and parts[3]["key"] == parts[4]["key"]:
                parts[4] = None
            score = self._score(parts, weights)
            improved = True
            while improved:
                improved = False
                for i, pool in enumerate(pools):
                    for p in pool:
                        if i > 2 and parts[7 - i] and parts[7 - i]["key"] == p["key"]:
                            continue
                        s = self._score([*parts[:i], p, *parts[i + 1 :]], weights)
                        if s > score + 1e-6:
                            parts[i], score, improved = p, s, True
            if score > best_score:
                best, best_score = parts, score
        return best

    def _within_reach(self, material: dict, stock: Counter, max_rank: int) -> bool:
        src = self.planner.sources.get(material["id"], {})
        short = material["need"] - material["have"]
        return (
            any(self.planner.missions[m][1] <= max_rank for m, _ in src.get("missions", []))
            or any(low <= max_rank for low, _, _ in src.get("salvage", []))
            or any(all(stock[i] >= n * -(-short // t["gives"]) for i, n in t["cost"]) for t in src.get("trades", []))
        )

    def _craftable(self, stock: Counter, max_rank: int) -> list[dict]:
        out = []
        for i, (order, rank, stats, skills) in self.planner.gear.items():
            if rank > max_rank or stock[i]:
                continue
            route = self.planner._routes(i, stock)[0]
            missing = [m for m in route["mats"] if not m["done"]]
            if not route["baseOwned"] or not all(self._within_reach(m, stock, max_rank) for m in missing):
                continue
            _, kind, sub = self.planner.items[i]
            out.append(
                {
                    "key": f"c{i}", "id": i, "name": self.planner.name(i), "sub": sub, "order": order, "rank": rank,
                    "category": next(c for c, k in GEAR_KINDS.items() if k == kind),
                    "stats": stats, "skills": skills, "craft": True, "cost": CRAFT_COST + MISSING_COST * len(missing),
                }
            )  # fmt: skip
        return out

    def recommend(self, build_id: str, gear: list[dict], stock: Counter, blade: str = "", gun: str = "", element: str = "") -> dict:
        """blade and gun: an exact class, "" for any, or "auto" for the class you have equipped."""
        worn = {g["category"]: self.planner.gear_class(g) for g in gear if g["equipped"]}
        blade = worn.get(14, "") if blade == "auto" else blade
        gun = worn.get(15, "") if gun == "auto" else gun
        build_id = build_id if build_id in BUILDS else "melee"
        build, planner = BUILDS[build_id], self.planner
        head = {"builds": [{"id": k, "label": b["label"], "text": b["text"]} for k, b in BUILDS.items()], "build": build_id, "blade": blade, "gun": gun}
        if not gear:
            return {**head, "skills": [], "slots": []}

        chosen = dict(build["skills"])
        for cls in (blade, gun):
            chosen.update(CLASS_SKILLS.get(build_id, {}).get(cls, {}))
        weights = {self.effect_of[n]: w for n, w in chosen.items()}
        max_rank = max(g["rank"] for g in gear) + 1

        def allowed(g: dict) -> bool:
            cls = planner.gear_class(g)
            if g["category"] == 14:
                return (not blade or cls == blade) and (not element or element in planner.elements(14, g["stats"]))
            return g["category"] != 15 or not gun or cls == gun

        owned = [self._candidate({**g, "key": f"o{g['slot']}"}, build, max_rank) for g in gear if allowed(g)]
        craft = [self._candidate(g, build, max_rank) for g in self._craftable(stock, max_rank) if allowed(g)]
        now_pools = [[g for g in owned if g["category"] == cat] for _, cat in SLOTS]
        now = self._best_set(now_pools, weights, [None] * 5)
        goal_pools = []
        for i, (_, cat) in enumerate(SLOTS):
            # The craftable parts that add the most to the set you already have
            extra = [g for g in craft if g["category"] == cat]
            extra.sort(key=lambda g: -self._score([*now[:i], g, *now[i + 1 :]], weights))
            goal_pools.append(now_pools[i] + extra[:40])
        goal = self._best_set(goal_pools, weights, now)
        # Keep a unit in the same place in both sets
        for a, b in ((3, 4), (4, 3)):
            if now[a] and goal[b] and now[a]["key"] == goal[b]["key"]:
                goal[3], goal[4] = goal[4], goal[3]
                break

        places = planner.places(gear)

        def part(p: dict | None) -> dict | None:
            if not p:
                return None
            is_craft = p.get("craft", False)
            place = (0, 0) if is_craft else places[p["slot"]]
            helps = [(planner.skills[planner.effect_skill[e]][0], round(min(10, p["effects"][e])), e) for e in weights]
            helps = sorted((h for h in helps if h[1] > 0), key=lambda h: -weights[h[2]] * h[1])
            return {
                **(planner.looks(p["id"]) if p["id"] in planner.recipes else {}),
                "helps": [{"name": n, "level": lv} for n, lv, _ in helps],
                "id": p["id"],
                "name": p["name"],
                "kind": planner.gear_class(p),
                "rank": p["rank"],
                "elements": planner.elements(p["category"], p["stats"]),
                "place": place[0],
                "placeTotal": place[1],
                "equipped": p.get("equipped", False),
                "skills": [
                    {**planner._skill_info(s), "level": lv, "match": bool(planner._parts(s)[0] & weights.keys())}
                    for s, lv in p["skills"]
                    if s in planner.skills
                ],
                "plan": planner.plan(p["id"], stock) if is_craft else None,
            }

        def level(parts: list, effect: int) -> int:
            return round(max(-10, min(10, sum(p["effects"][effect] for p in parts if p))))

        return {
            **head,
            "skills": [
                {"id": planner.effect_skill[e], "name": planner.skills[planner.effect_skill[e]][0], "text": planner.skills[planner.effect_skill[e]][1],
                 "now": level(now, e), "goal": level(goal, e)}
                for e in weights
            ],
            "slots": [
                {"slot": name, "now": part(now[i]), "goal": part(goal[i]) if goal[i] and goal[i].get("craft") else None}
                for i, (name, _) in enumerate(SLOTS)
            ],
        }  # fmt: skip
