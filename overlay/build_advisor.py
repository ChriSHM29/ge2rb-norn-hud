"""
Build advisor: the best set (blade, gun, shield, two units) for a play style with what you own,
a goal set that adds craftable gear within reach, with its material checklist,
and the end-game set: the best of every piece in the game, with the way to each one.
"""
from __future__ import annotations

import random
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
# Once the key skills are at Lv10, what fills the free slots: useful with any style, then with each one
EXTRAS = ["HP", "DEF", "Stamina", "Athlete", "Firm Stand", "Burst Duration", "Burst: Automatic Recovery", "Devour HP Absorb",
          "Stamina Auto-Recovery", "Mutual Burst", "Prepared", "Medic", "Link Aid Recover Amnt"]  # fmt: skip
STYLE_EXTRAS = {
    "melee": ["Adrenaline Rush", "Wild Instinct", "Close Quarters ATK", "Exterminator", "Burst: Melee ATK HP Absorb", "Step Distance"],
    "gun": ["Devour Bullet Power", "Burst: Devour Bullet Quantity", "Muted", "JG OP Restore"],
    "status": ["Burst: Melee ATK", "Melee Attack Specialist", "Adrenaline Rush", "All Out Attack"],
    "tank": ["JG HP Restore", "JG Stamina Restore", "Guard Radius", "Stun Resistance", "Venom Resistance", "Leak Resistance"],
    "support": ["Item Effect Duration", "Burst: Oracle Auto-Recovery", "Devour Oracle Absorb", "Acrobat Team"],
    "loot": ["Burst: Melee ATK", "Combo Master", "Melee Attack Specialist", "Muted"],
}
SLOTS = [("BLADE", 14), ("GUN", 15), ("SHIELD", 16), ("UNIT 1", 17), ("UNIT 2", 17)]
CRAFT_COST = 2.0  # a crafted part has to be clearly better than the one you own
MISSING_COST = 0.5
FINAL_TRIES = 40
FULL_SLOTS = 4  # skill slots of a blade, gun or shield. A compound skill takes one and gives up to four skills
CLOSE_ENOUGH = 3.0  # score a set can lose to use an upgrade of a piece you own, about 3 of 100
INSTALL_COST = 0.5  # an installed skill has to be worth looking for
# Only units have these. Any other skill can go on any blade, gun or shield, as seen on real gear
UNIT_SKILLS = "A skill specifically for"


class BuildAdvisor:
    def __init__(self, planner: CraftPlanner):
        self.planner = planner
        self.effect_of = {planner.skills[s][0]: e for e, s in planner.effect_skill.items()}
        self.final_sets: dict[tuple, list] = {}
        self.on_gear = {s for _, _, _, skills in planner.gear.values() for s, _ in skills}
        self.installable = {s for s, (_, text, _) in planner.skills.items() if not text.startswith(UNIT_SKILLS)}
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

    def _candidate(self, item: dict, build: dict, max_rank: int) -> dict:
        cat = item["category"]
        ceiling = max(
            (p for (c, s, r), p in self.top_power.items() if c == cat and s == item["sub"] and r <= max_rank), default=0
        )
        power = self._power(cat, item["stats"]) / ceiling if ceiling else 0
        return {**item, "power": build["power"].get(cat, 0) * min(1.0, power), "effects": self.planner.effects(item["skills"])}

    @staticmethod
    def _score(parts: list, weights: dict[int, float]) -> float:
        total = sum(p["power"] - p.get("cost", 0) for p in parts if p)
        for effect, w in weights.items():
            total += w * max(-10, min(10, sum(p["effects"][effect] for p in parts if p))) / 10
        return total

    def _best_set(self, pools: list[list[dict]], weights: dict[int, float], starts: list[list]) -> list:
        """Swaps one part at a time while the whole set improves (the same skill stops adding at Lv10)."""
        effects, worth = list(weights), list(weights.values())
        flat = {}  # piece -> what it adds: its power, then the level of each skill that counts
        for p in {id(p): p for pool in [*pools, *starts] for p in pool if p}.values():
            flat[id(p)] = (p["power"] - p.get("cost", 0), [p["effects"][e] for e in effects])
        nothing = (0, [0] * len(effects))

        def others(parts: list, skip: int) -> tuple[float, list]:
            rest = [flat[id(p)] for i, p in enumerate(parts) if p and i != skip] or [nothing]
            return sum(r[0] for r in rest), [sum(v) for v in zip(*(r[1] for r in rest))]

        best, best_score = None, -1e9
        alone = [max(pool, key=lambda p: self._score([p], weights), default=None) for pool in pools]
        for parts in [*map(list, starts), alone]:
            if parts[3] and parts[4] and parts[3]["key"] == parts[4]["key"]:
                parts[4] = None
            score = self._score(parts, weights)
            improved = True
            while improved:
                improved = False
                for i, pool in enumerate(pools):
                    power, levels = others(parts, i)
                    for p in pool:
                        if i > 2 and parts[7 - i] and parts[7 - i]["key"] == p["key"]:
                            continue
                        s, adds = flat[id(p)]
                        s += power
                        for w, a, b in zip(worth, levels, adds):
                            v = a + b
                            s += w * (1 if v > 10 else -1 if v < -10 else v / 10)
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
        for i, (_, rank, _, _) in self.planner.gear.items():
            if rank > max_rank or stock[i]:
                continue
            route = self.planner._routes(i, stock)[0]
            missing = [m for m in route["mats"] if not m["done"]]
            if not route["baseOwned"] or not all(self._within_reach(m, stock, max_rank) for m in missing):
                continue
            out.append({**self._game_item(i), "craft": True, "cost": CRAFT_COST + MISSING_COST * len(missing)})
        return out

    def _game_item(self, i: int) -> dict:
        order, rank, stats, skills = self.planner.gear[i]
        _, kind, sub = self.planner.items[i]
        return {
            "key": f"c{i}", "id": i, "name": self.planner.name(i), "sub": sub, "order": order, "rank": rank,
            "category": next(c for c, k in GEAR_KINDS.items() if k == kind), "stats": stats, "skills": skills,
        }  # fmt: skip

    @staticmethod
    def _undominated(pool: list[dict], effects: list[int]) -> list[dict]:
        """Drops the pieces that another one beats or equals in everything the build looks at."""
        rows = [((p["power"], *(p["effects"][e] for e in effects)), p) for p in pool]
        rows.sort(key=lambda r: (-sum(r[0]), -r[1]["rank"], r[1]["id"]))
        kept: list[tuple] = []
        for values, p in rows:
            if not any(all(a >= b for a, b in zip(other, values)) for other, _ in kept):
                kept.append((values, p))
        return [p for _, p in kept]

    def _final_set(self, key: tuple, build: dict, weights: dict[int, float], allowed) -> list:
        """The best five pieces of the whole game. It never changes, so each choice is worked out once."""
        if key not in self.final_sets:
            craftable = (i for i in self.planner.gear if self.planner.can_start(self.planner.path_to(i, Counter()), Counter()))
            every = [self._candidate(g, build, 99) for g in map(self._game_item, craftable) if allowed(g)]
            # Two units are worn, so a beaten one can still be the second best
            pools = [[g for g in every if g["category"] == cat] for _, cat in SLOTS]
            pools = [p if cat == 17 else self._undominated(p, list(weights)) for p, (_, cat) in zip(pools, SLOTS)]
            rng = random.Random(1)
            starts = [[rng.choice(p) if p else None for p in pools] for _ in range(FINAL_TRIES)]
            self.final_sets[key] = self._best_set(pools, weights, [[None] * 5, *starts])
        return self.final_sets[key]

    def recommend(
        self, build_id: str, gear: list[dict], stock: Counter, blade: str = "", gun: str = "", element: str = "", arcs: list = ()
    ) -> dict:
        """blade and gun: an exact class, "" for any, or "auto" for the class you have equipped."""
        worn = {g["category"]: self.planner.gear_class(g) for g in gear if g["equipped"]}
        blade = worn.get(14, "") if blade == "auto" else blade
        gun = worn.get(15, "") if gun == "auto" else gun
        build_id = build_id if build_id in BUILDS else "melee"
        build, planner = BUILDS[build_id], self.planner
        head = {"builds": [{"id": k, "label": b["label"], "text": b["text"]} for k, b in BUILDS.items()], "build": build_id, "blade": blade, "gun": gun}
        chosen = dict(build["skills"])
        for cls in (blade, gun):
            chosen.update(CLASS_SKILLS.get(build_id, {}).get(cls, {}))
        weights = {self.effect_of[n]: w for n, w in chosen.items()}

        def allowed(g: dict) -> bool:
            cls = planner.gear_class(g)
            if g["category"] == 14:
                return (not blade or cls == blade) and (not element or element in planner.elements(14, g["stats"]))
            return g["category"] != 15 or not gun or cls == gun

        final = self._final_set((build_id, blade, gun, element), build, weights, allowed)
        if not gear:
            view = self._final_view(final, weights, stock, gear, build_id)
            skills = self._levels(weights, [], [], self._installed(final, weights)[0])
            return {**head, "skills": self._with_sources(skills, final, view), "installs": [], "slots": [], "final": view}

        max_rank = max(g["rank"] for g in gear) + 1
        owned = [self._candidate({**g, "key": f"o{g['slot']}"}, build, max_rank) for g in gear if allowed(g)]
        craft = [self._candidate(g, build, max_rank) for g in self._craftable(stock, max_rank) if allowed(g)]
        now_pools = [[g for g in owned if g["category"] == cat] for _, cat in SLOTS]
        now = self._best_set(now_pools, weights, [[None] * 5])
        goal_pools = []
        for i, (_, cat) in enumerate(SLOTS):
            # The craftable parts that add the most to the set you already have
            extra = [g for g in craft if g["category"] == cat]
            extra.sort(key=lambda g: -self._score([*now[:i], g, *now[i + 1 :]], weights))
            goal_pools.append(now_pools[i] + extra[:40])
        goal = self._best_set(goal_pools, weights, [now])
        # Keep a unit in the same place in both sets
        for a, b in ((3, 4), (4, 3)):
            if now[a] and goal[b] and now[a]["key"] == goal[b]["key"]:
                goal[3], goal[4] = goal[4], goal[3]
                break

        places = planner.places(gear)
        view = self._final_view(final, weights, stock, gear, build_id, self._closer(final, build, weights, stock, allowed))
        skills = self._with_sources(self._levels(weights, now, goal, self._installed(final, weights)[0]), final, view)
        installs = self._add_arcs(skills, view, now, final, weights, arcs)

        return {
            **head,
            "skills": skills,
            "installs": installs,
            "slots": [
                {
                    "slot": name,
                    "now": self._part(now[i], weights, stock, places),
                    "goal": self._part(goal[i], weights, stock, places) if goal[i] and goal[i].get("craft") else None,
                }
                for i, (name, _) in enumerate(SLOTS)
            ],
            "final": view,
        }

    def _part(self, p: dict | None, weights: dict[int, float], stock: Counter, places: dict | None = None) -> dict | None:
        if not p:
            return None
        planner = self.planner
        is_craft = p.get("craft", False)
        place = (places or {}).get(p.get("slot"), (0, 0))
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

    def _levels(self, weights: dict[int, float], now: list, goal: list, final: list) -> list[dict]:
        def level(parts: list, effect: int) -> int:
            return round(max(-10, min(10, sum(p["effects"][effect] for p in parts if p))))

        out = []
        for e in weights:
            skill = self.planner.effect_skill[e]
            name, text, _ = self.planner.skills[skill]
            out.append({"id": skill, "name": name, "text": text, "now": level(now, e), "goal": level(goal, e), "final": level(final, e)})
        return out

    def _with_sources(self, skills: list[dict], final: list, view: dict) -> list[dict]:
        """Adds how the end-game set gets each skill: a piece that comes with it, or one to install."""
        for skill in skills:
            effect = self.effect_of[skill["name"]]
            pieces = [(p["effects"][effect], -len(s["steps"]), k) for k, (p, s) in enumerate(zip(final, view["slots"])) if p]
            level, steps, k = max(pieces, default=(0, 0, 0))
            install = next((i for i in view["installs"] if self.planner.effects([(i["id"], 10)])[effect] > 0), None)
            skill["source"] = None
            if level >= 5 or (level > 0 and not install):
                path = view["slots"][k]["steps"]
                skill["source"] = {
                    "kind": "craft" if path else "own", "id": final[k]["id"], "name": final[k]["name"],
                    "slot": SLOTS[k][0], "steps": -steps, "nextId": path[0]["id"] if path else 0,
                }  # fmt: skip
            elif install:
                skill["source"] = {"kind": "install", "id": install["id"], "name": install["name"], "slot": install["slot"], "steps": 0, "nextId": 0}
        return skills

    def _add_arcs(self, skills: list[dict], view: dict, now: list, final: list, weights: dict[int, float], arcs: list) -> list[dict]:
        """
        Adds the Abandoned God Arc you own that gives each skill below Lv10, where it helps the set most.
        One goes into any blade, gun or shield, as long as it is of that same category.
        Returns the ones to install now, the most useful first, with what each one adds to the key skills.
        """
        planner = self.planner
        best: dict[tuple, dict] = {}  # category and skill -> the one with the highest level, and of those the newest
        for a in arcs:
            key, rank = (a["category"], a["skill"]), (a["level"], a.get("order", 0))
            if a["skill"] in planner.skills and (key not in best or rank > (best[key]["level"], best[key].get("order", 0))):
                best[key] = a
        gives = {key: planner.effects([(a["skill"], a["level"])]) for key, a in best.items()}
        places = planner.arc_places(arcs)
        copies = Counter((a["category"], a["skill"], a["level"]) for a in arcs)

        def about(key: tuple, **more) -> dict:
            a = best[key]
            return {"name": planner.skills[a["skill"]][0], "level": a["level"], "kind": planner.gear_class(a), "piece": "", "over": "",
                    **places[a["category"], a["sub"], a["skill"], a["level"]], **more}  # fmt: skip

        def value(levels: Counter) -> float:
            return sum(w * max(-10, min(10, levels[e])) / 10 for e, w in weights.items())

        total = Counter()
        for p in now:
            total.update({e: p["effects"][e] for e in weights} if p else {})
        slots = {i: [(planner.skills[s][0], planner.effects([(s, lv)])) for s, lv in p["skills"] if s in planner.skills]
                 for i, p in enumerate(now[:3]) if p}  # fmt: skip
        free = {i: FULL_SLOTS - len(now[i]["skills"]) for i in slots}
        chosen: dict[tuple, dict] = {}
        steps: list[tuple] = []  # gain, what it changes, skill to look up, slot, arc
        start = total.copy()
        # Free slots go to what is missing first, and last to what a craft already brings
        for skill in sorted(skills, key=lambda s: (s["goal"] != s["now"], s["now"] > 0)):
            skill["arc"], effect = None, self.effect_of[skill["name"]]
            if skill["now"] >= 10:
                continue
            giving = [key for key in best if gives[key][effect] > 0]
            already = next((key for key in giving if key in chosen), None)
            options = []
            for key in giving if not already else []:
                for i, own in slots.items():
                    if now[i]["category"] != key[0]:
                        continue
                    for k, (_, taken) in enumerate(own) if not free[i] else [(-1, ("", Counter()))]:
                        after = Counter({e: total[e] - taken[e] + gives[key][e] for e in weights})
                        gain = value(after) - value(total)
                        if gain > (INSTALL_COST if k >= 0 else 0) and after[effect] > total[effect]:
                            options.append(((round(gain, 6), -len(gives[key]), -key[1], -k), key, i, k, after))
            if already:
                skill["arc"] = chosen[already]
            elif options:
                rank, key, i, k, after = max(options, key=lambda o: o[0])
                change, total = {e: after[e] - total[e] for e in weights}, after
                over = slots[i].pop(k)[0] if k >= 0 else ""
                free[i] -= k < 0
                skill["arc"] = chosen[key] = about(key, piece=now[i]["name"], over=over)
                steps.append((rank[0], change, skill["id"], SLOTS[i][0], skill["arc"]))
            elif giving and skill["now"] <= 0:
                worn = {p["category"] for p in now[:3] if p}
                other = [key for key in giving if key[0] not in worn]
                if other:
                    skill["arc"] = about(max(other, key=lambda key: (gives[key][effect], -len(gives[key]), -key[1])))

        for install in view["installs"]:
            i = next(k for k, (slot, _) in enumerate(SLOTS) if slot == install["slot"])
            key = (final[i]["category"], install["id"])
            install["arc"] = about(key, piece="" if view["slots"][i]["steps"] else final[i]["name"]) if key in best else None
            # Installing uses up the God Arc, so both sets cannot have the only one of its level
            use = chosen.get(key)
            if use and not install["done"] and use["piece"] != final[i]["name"] and copies[(*key, use["level"])] == 1:
                use.update(wantedFor=final[i]["name"], wantedRank=final[i]["rank"])
                install["arc"]["usedOn"] = use["piece"]

        def shown(level: float) -> int:
            return round(max(-10, min(10, level)))

        installs = []
        for _, change, skill_id, slot, arc in sorted(steps, key=lambda s: -s[0]):
            adds = []
            for e in weights:
                plus = shown(start[e] + change[e]) - shown(start[e])
                if plus:
                    adds.append((weights[e] * plus, {"name": planner.skills[planner.effect_skill[e]][0], "level": plus}))
                start[e] += change[e]
            adds.sort(key=lambda a: -a[0])
            installs.append({"skillId": skill_id, "slot": slot, "arc": arc, "adds": [a for _, a in adds]})
        return installs

    def _installed(self, final: list, weights: dict[int, float], extras: tuple = ()) -> tuple[list, list[dict]]:
        """
        The set after installing the skills it lacks, one change at a time while it improves: into a free slot,
        or over a skill that matters less to the build. Compound skills count for everything they contain.
        The extras only go into the slots that stay free after that.
        """
        planner = self.planner
        key, extras = weights, {self.effect_of[n]: 1 for n in extras}
        weights = {**extras, **key}
        useful = {s: planner.effects([(s, 10)]) for s in self.installable}
        useful = {s: e for s, e in useful.items() if any(e[w] > 0 for w in weights)}
        parts = [p and {**p, "skills": list(p["skills"])} for p in final]
        total = Counter()
        for p in parts:
            for effect in weights:
                total[effect] += p["effects"][effect] if p else 0
        own = [{k: planner.effects([sk]) for k, sk in enumerate(p["skills"])} if p else {} for p in parts]

        def value(levels: dict) -> float:
            return sum(w * max(-10, min(10, levels[e])) / 10 for e, w in aims.items())

        aims, filling = key, False
        changes: dict[tuple[int, int], dict] = {}
        while True:
            base, best = value(total), None
            for i, p in enumerate(parts):
                if not p or p["category"] == 17:
                    continue
                for k in range(FULL_SLOTS):
                    if (i, k) in changes or (filling and k in own[i]):
                        continue
                    taken = own[i].get(k)
                    left = {e: total[e] - (taken[e] if taken else 0) for e in weights}
                    for s, gives in useful.items():
                        if any(c["skill"] == s for c in changes.values()):
                            continue
                        gain = value({e: left[e] + gives[e] for e in weights}) - base
                        # On a tie: a free slot, then a skill with no drawback, then the fewest skills
                        rank = (round(gain, 6), taken is None, not any(v < 0 for v in gives.values()), -len(gives), -s)
                        if gain > INSTALL_COST and (best is None or rank > best[0]):
                            best = (rank, i, k, s, {e: left[e] + gives[e] for e in weights})
            if not best:
                if filling or not extras:
                    break
                aims, filling = weights, True
                continue
            _, i, k, s, total = best
            replaces = parts[i]["skills"][k][0] if k in own[i] else None
            changes[i, k] = {"skill": s, "slot": SLOTS[i][0], "item": parts[i]["id"], "replaces": replaces, "extra": filling}
        # One stand-in part carries the levels of the whole set
        return [{"effects": Counter(total)}], list(changes.values())

    def _closer(self, final: list, build: dict, weights: dict[int, float], stock: Counter, allowed) -> dict[int, dict]:
        """Slot -> an upgrade of a piece you own that is almost as good as the best one and takes fewer crafts."""
        planner, best = self.planner, self._score(final, weights)
        reach, queue = {}, [(i, i, 0) for i in planner.gear if stock[i]]
        for item, own, steps in queue:
            for up in planner.upgrades.get(item, []):
                if up in planner.gear and not stock[up] and up not in reach:
                    reach[up] = (own, steps + 1)
                    queue.append((up, own, steps + 1))
        out = {}
        pieces = [self._candidate(g, build, 99) for g in map(self._game_item, reach) if allowed(g)]
        for i, p in enumerate(final):
            left = len(planner.path_to(p["id"], stock)) if p and p["category"] != 17 else 0
            options = []
            for g in pieces:
                own, steps = reach[g["id"]]
                if p and g["category"] == p["category"] and steps < left:
                    score = self._score([*final[:i], g, *final[i + 1 :]], weights)
                    if score >= best - CLOSE_ENOUGH:
                        options.append((score, -steps, g["id"], own))
            if options:
                _, steps, item, own = max(options)
                path = planner.path_to(item, stock)
                out[i] = {"id": item, "name": planner.name(item), "from": planner.name(own), "steps": len(path), "nextId": path[0]}
        return out

    def _final_view(
        self, final: list, weights: dict[int, float], stock: Counter, gear: list[dict], build_id: str, closer: dict | None = None
    ) -> dict:
        planner = self.planner
        _, changes = self._installed(final, weights, (*STYLE_EXTRAS[build_id], *EXTRAS))
        slots = []
        for k, ((slot, _), p) in enumerate(zip(SLOTS, final)):
            part, steps = self._part(p, weights, stock), self.planner.path_to(p["id"], stock) if p else []
            if part and steps:
                part["plan"] = self.planner.plan(steps[0], stock)
            slots.append(
                {
                    "slot": slot,
                    "part": part,
                    "steps": [{"id": i, "name": self.planner.name(i)} for i in steps],
                    "line": self.planner.line(p["id"], stock) if p else None,
                    "closer": (closer or {}).get(k),
                }
            )
        return {
            "slots": slots,
            "owned": sum(1 for s in slots if s["part"] and not s["steps"]),
            "total": sum(1 for s in slots if s["part"]),
            "installs": [
                {
                    **planner._skill_info(c["skill"]),
                    "slot": c["slot"],
                    "extra": c["extra"],
                    "replaces": planner.skills[c["replaces"]][0] if c["replaces"] in planner.skills else "",
                    "onGear": c["skill"] in self.on_gear,
                    "done": any(g["id"] == c["item"] and any(s == c["skill"] for s, _ in g["skills"]) for g in gear),
                }
                for c in changes
            ],
        }
