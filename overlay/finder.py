"""
One search over everything the player may have to find in the game: Abandoned God Arcs, gear, materials, crafts
and missions. What you own and what your goals need comes first.
"""
from __future__ import annotations

from collections import Counter, defaultdict
import re

from craft_planner import CraftPlanner

MAX_ROWS = 60  # of each group; the total is always told
MAX_CLOSE = 200  # crafts whose way is worked out, when many match


def needs(planner: CraftPlanner, goals: list[int], stock: Counter) -> dict[int, dict[int, int]]:
    """Material -> goal -> how many every craft on the way to it uses."""
    paths = {g: planner.path_to(g, stock) for g in goals}
    # A goal on the way to another one asks for nothing more
    alone = [g for g in goals if not any(g in path for other, path in paths.items() if other != g)]
    out: dict[int, dict[int, int]] = defaultdict(dict)
    for goal in alone:
        for item in paths[goal]:
            for m in planner._routes(item, stock)[0]["mats"]:
                out[m["id"]][goal] = out[m["id"]].get(goal, 0) + m["need"]
    return out


class Finder:
    def __init__(self, planner: CraftPlanner, missions: list[dict], aragami: dict[str, dict]):
        self.planner, self.missions, self.aragami = planner, missions, aragami
        self.used_in: Counter = Counter()  # material -> crafts that use it
        for routes in planner.recipes.values():
            self.used_in.update({i for r in routes for i, _ in r["mats"]})

    def find(self, query: str, stock: Counter, gear: list[dict], arcs: list[dict], goals: list[int]) -> dict:
        words = [re.escape(w) for w in query.lower().split()]
        if len(query.strip()) < 2:
            return {}
        starts = [re.compile(rf"(?<!\w){w}") for w in words]
        wholes = [re.compile(rf"(?<!\w){w}(?!\w)") for w in words]

        def match(*texts: str) -> bool:
            """Every word typed starts one of the text: "mar" finds "Mars Eye", and "an" does not find "Hannibal"."""
            text = " ".join(texts).lower()
            return all(w.search(text) for w in starts)

        def whole(row: dict) -> bool:
            text = " ".join(str(row.get(k) or "") for k in ("name", "kind", "who", "why", "contains")).lower()
            return all(w.search(text) for w in wholes)

        skills = [s for s, (name, _, _) in self.planner.skills.items() if match(name)]
        found_arcs, own = self._arcs(skills, arcs, gear, match), self._gear(skills, gear, match)
        out = {
            "arcs": found_arcs,
            "gear": own,
            "skills": [] if found_arcs or any(g["bySkill"] for g in own) else [self.planner._skill_info(s) for s in skills],
            "materials": self._materials(stock, goals, match),
            "missions": self._missions(match),
        }
        totals = {k: len(v) for k, v in out.items()}
        out["craft"], totals["craft"] = self._crafts(query, stock, goals, match)
        have = sum(1 for m in out["materials"] if m["have"])
        # "mars" is a word of the materials and only the start of "Marsh": those groups wait behind a button
        exact = {k for k, v in out.items() if any(map(whole, v))}
        partial = [k for k, v in out.items() if v and exact and k not in exact]
        out = {k: v[:MAX_ROWS] for k, v in out.items()}
        for m in out["materials"]:
            self._sources(m, stock)
        return {**out, "totals": totals, "materialsYours": have, "partial": partial}

    def _arcs(self, skills: list[int], arcs: list[dict], gear: list[dict], match) -> list[dict]:
        rows = self.planner.arcs_with(skills, arcs, gear) if skills else []
        return sorted(rows, key=lambda r: (not match(r["name"]), not r["worn"], -r["level"], r["list"], r["place"]))

    def _gear(self, skills: list[int], gear: list[dict], match) -> list[dict]:
        planner, places, rows = self.planner, self.planner.places(gear), []
        for g in gear:
            kind = planner.gear_class(g)
            named = match(g["name"], kind)
            hits = set().union(*(planner._covers(s, g) for s in skills)) if skills else set()
            if not named and not hits:
                continue
            place, total = places[g["slot"]]
            with_it = [f"{planner.skills[s][0]} Lv{lv}" for k, (s, lv) in enumerate(g["skills"]) if k in hits and s in planner.skills]
            rows.append(
                {
                    "name": g["name"],
                    "kind": kind,
                    "rank": g["rank"],
                    "place": place,
                    "placeTotal": total,
                    "equipped": g["equipped"],
                    "elements": planner.elements(g["category"], g["stats"]),
                    "bySkill": not named,
                    "why": f"{kind}, {place} of your {total}" if named else ", ".join(with_it),
                    "skills": [
                        {**planner._skill_info(s), "level": lv, "match": k in hits} for k, (s, lv) in enumerate(g["skills"]) if s in planner.skills
                    ],
                    "order": (not named, not g["equipped"], g["category"], g["order"], g["slot"]),
                }
            )
        return sorted(rows, key=lambda r: r.pop("order"))

    def _materials(self, stock: Counter, goals: list[int], match) -> list[dict]:
        planner, rows = self.planner, []
        wanted = None
        for i, (name, kind, _) in planner.items.items():
            if kind != "Material" or not match(name) or not (stock[i] or self.used_in[i] or i in planner.sources):
                continue
            if wanted is None:  # only when a material matches
                wanted = needs(planner, goals, stock)
            by_goal = wanted.get(i, {})
            rows.append(
                {
                    "id": i,
                    "name": name,
                    "have": stock[i],
                    "need": sum(by_goal.values()),
                    "goals": [planner.name(g) for g in by_goal],
                    "uses": self.used_in[i],
                }
            )
        # What your goals still lack, what they already have, the rest of yours, and what you do not have
        rows.sort(key=lambda r: (not r["need"], r["have"] >= r["need"], r["have"] / r["need"] if r["need"] else 0, not r["have"], r["name"]))
        return rows

    def _sources(self, row: dict, stock: Counter):
        planner = self.planner
        row["other"] = planner._other_sources(row["id"], max(1, row["need"] - row["have"]), stock)
        row["missions"] = []
        for k, rate in planner.sources.get(row["id"], {}).get("missions", [])[:3]:
            name, rank, _, mission_id = planner.missions[k]
            row["missions"].append({"id": mission_id, "name": name, "rank": rank, "rate": rate})

    def _crafts(self, query: str, stock: Counter, goals: list[int], match) -> tuple[list[dict], int]:
        """The closest ones first, and how many there are."""
        planner, q = self.planner, query.strip().lower()
        ids = [i for i in planner.recipes if not stock[i] and match(planner.name(i), planner.kind_label(i))]
        first = lambda i: (i not in goals, not planner.name(i).lower().startswith(q))  # noqa: E731
        ids.sort(key=lambda i: (*first(i), planner.name(i)))
        rows = []
        for i in ids[:MAX_CLOSE]:
            steps, close = planner.path_to(i, stock), 0
            if not steps:
                note, close = f"You have {planner.owned_upgrade(i, stock)}, a later version", 99
            else:
                route = planner._routes(steps[0], stock)[0]
                start = "New piece" if route["base"] is None else f"From your {planner.name(route['base'])}"
                if not planner.can_start(steps, stock):
                    start = f"Needs {planner.name(route['base'])}, which you do not have"
                    close = 50
                elif route["base"] is None:
                    close = 20  # what grows from a piece of yours goes before what starts from nothing
                note = start if len(steps) == 1 else f"{start}, {len(steps)} crafts"
                close += len(steps) + min(0.9, route["missing"] / 100)
            rows.append(
                {
                    "id": i,
                    "name": planner.name(i),
                    "kind": planner.kind_label(i),
                    "rank": planner.gear.get(i, (0, 0))[1],
                    "nextId": steps[0] if steps else i,
                    "goal": i in goals,
                    "ready": len(steps) == 1 and planner.is_ready(i, stock),
                    "note": note,
                    "order": (*first(i), close, planner.name(i)),
                }
            )
        rows.sort(key=lambda r: r.pop("order"))
        return rows, len(ids)

    def _missions(self, match) -> list[dict]:
        rows = []
        for m in self.missions:
            who = [n for t in m.get("targetIds") or [] if match(n := self.aragami.get(t, {}).get("name", ""))]
            named = match(m["name"])
            if named or who:
                rank = m.get("rank") if isinstance(m.get("rank"), int) else 0
                rows.append({"id": m["id"], "name": m["name"], "rank": rank, "field": m.get("field", ""), "who": ", ".join(dict.fromkeys(who)), "order": not named})
        return sorted(rows, key=lambda r: r.pop("order"))
