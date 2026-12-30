"""
Goals: gear and skills the player marked. Gear is announced when its next upgrade can be crafted,
a skill when an Abandoned God Arc, a God Arc or a unit that has it enters the storage.
"""
from __future__ import annotations

from collections import Counter
from typing import Any

from craft_planner import ARC_LISTS, BLADE_CLASSES, GUN_CLASSES, SHIELD_CLASSES, CraftPlanner
from next_steps import craft_now, next_hunts

LIMIT = 30
# Until v2.9 what was found was kept by class
OLD_LISTS = {c: ARC_LISTS[k] for k, classes in ((14, BLADE_CLASSES), (15, GUN_CLASSES), (16, SHIELD_CLASSES)) for c in classes}


class Goals:
    def __init__(self, planner: CraftPlanner, saved: Any = None):
        self.planner = planner
        saved = saved if isinstance(saved, dict) else {}
        # id -> step already announced as ready
        self.gear: dict[int, int | None] = {}
        # id -> [[storage slot, item id, level], ...] with the skill last time, None until the storage is read
        self.skills: dict[int, list | None] = {}
        # id -> {list of the game: best level on an Abandoned God Arc} last time
        self.found: dict[int, dict] = {}
        # Missions the player does not want suggested, such as the ones not unlocked yet
        self.skip: list[str] = [m for m in saved.get("skip") or [] if isinstance(m, str)] if isinstance(saved.get("skip"), list) else []
        for g in self._rows(saved.get("gear")):
            if isinstance(g.get("id"), int) and g["id"] in planner.gear and g["id"] in planner.recipes:
                self.gear[g["id"]] = g.get("told")
        for s in self._rows(saved.get("skills")):
            if isinstance(s.get("id"), int) and s["id"] in planner.skills:
                on = s.get("on")
                whole = isinstance(on, list) and all(isinstance(x, list) and len(x) == 3 for x in on)
                self.skills[s["id"]] = on if whole else None
                if isinstance(s.get("found"), dict):
                    found = self.found[s["id"]] = {}
                    # "Shield" is a class and a list: a list needs no change and a class goes to the same one
                    for k, v in s["found"].items():
                        if isinstance(v, int):
                            name = OLD_LISTS.get(k, k)
                            found[name] = max(v, found.get(name, 0))

    @staticmethod
    def _rows(value: Any) -> list[dict]:
        return [x for x in value if isinstance(x, dict)] if isinstance(value, list) else []

    def __bool__(self) -> bool:
        return bool(self.gear or self.skills)

    def dump(self) -> dict:
        return {
            "gear": [{"id": i, "told": t} for i, t in self.gear.items()],
            "skills": [{"id": i, "on": on, "found": self.found.get(i)} for i, on in self.skills.items()],
            "skip": self.skip,
        }

    def mark(self, kind: Any, ids: Any, on: Any):
        if kind == "skip" and isinstance(ids, list):
            ids = [i for i in ids if isinstance(i, str)]
            self.skip = [m for m in self.skip if m not in ids] + (ids if on else [])
            return
        goals, known = (self.gear, self.planner.recipes.keys() & self.planner.gear.keys()) if kind == "gear" else (self.skills, self.planner.skills)
        if kind not in ("gear", "skills") or not isinstance(ids, list):
            return
        for i in ids:
            if not on:
                goals.pop(i, None)
                if kind == "skills":
                    self.found.pop(i, None)
            elif isinstance(i, int) and i in known and i not in goals and len(goals) < LIMIT:
                goals[i] = None

    def _having(self, skill: int, gear: list[dict]) -> list[list]:
        levels = ((g, self.planner.skill_level(skill, g["skills"])) for g in gear)
        return [[g["slot"], g["id"], lv] for g, lv in levels if lv > 0]

    @staticmethod
    def _name(piece: list, gear: list[dict]) -> str:
        return next(g["name"] for g in gear if [g["slot"], g["id"]] == piece[:2])

    def _news(self, before: list, now: list) -> list:
        """Pieces that brought the skill. Upgrading one that already had it at that level is not news."""
        gone = [x for x in before if x not in now]
        out = []
        for piece in now:
            if piece in before:
                continue
            _, item, level = piece
            old = next(
                (g for g in gone if g[2] >= level and (g[:2] == piece[:2] or item in self.planner.upgrades.get(g[1], []))), None
            )
            if old:
                gone.remove(old)
            else:
                out.append(piece)
        return out

    def _on_arcs(self, skill: int, arcs: list[dict]) -> dict[str, int]:
        """List of the game -> best level of the skill on your Abandoned God Arcs."""
        best: dict[str, int] = {}
        for a in arcs:
            level = self.planner.skill_level(skill, [(a["skill"], a["level"])])
            if level > 0:
                kind = ARC_LISTS[a["category"]]
                best[kind] = max(level, best.get(kind, 0))
        return best

    def check(self, stock: Counter, gear: list[dict], target: int | None = None, arcs: list[dict] = ()) -> list[dict]:
        """What was reached since the last look. Call it only with a storage just read."""
        alerts = []
        for item, told in list(self.gear.items()):
            steps = self.planner.path_to(item, stock)
            step = steps[0] if steps and self.planner.is_ready(steps[0], stock) else None
            if step is not None and step not in (told, target):  # the planner announces its own target
                alerts.append({"title": "READY TO CRAFT", "name": self.planner.name(step), "kind": self.planner.kind_label(step)})
            self.gear[item] = step
        for skill, before in list(self.skills.items()):
            now = self._having(skill, gear)
            fresh = self._news(before, now) if before is not None else []
            if fresh:
                best = max(fresh, key=lambda x: x[2])
                name = f"{self.planner.skills[skill][0]} Lv{best[2]}"
                alerts.append({"title": "SKILL OBTAINED", "name": name, "kind": self._name(best, gear)})
            self.skills[skill] = now
            if not arcs:  # not read yet, or a save that is loading
                continue
            had, have = self.found.get(skill), self._on_arcs(skill, arcs)
            better = {k: lv for k, lv in have.items() if had is not None and lv > had.get(k, 0)}
            if better:  # one worse than what you had is not news
                kind = max(better, key=lambda k: better[k])
                name = f"{self.planner.skills[skill][0]} Lv{better[kind]}"
                alerts.append({"title": "SKILL FOUND", "name": name, "kind": f"Abandoned God Arc · {kind}"})
            self.found[skill] = have
        return alerts

    def view(self, stock: Counter, gear: list[dict], synced: bool, arcs: list[dict] = (), top_rank: int = 0) -> dict:
        pieces = []
        for item in list(self.gear):
            steps = self.planner.path_to(item, stock)
            plan = self.planner.plan(steps[0], stock, synced) if steps else None
            pieces.append(
                {
                    "id": item,
                    "name": self.planner.name(item),
                    "kind": self.planner.kind_label(item),
                    **self.planner.looks(item),
                    "done": not steps,
                    "steps": len(steps),
                    "nextId": steps[0] if steps else 0,
                    "nextName": self.planner.name(steps[0]) if steps else "",
                    "line": self.planner.line(item, stock),
                    "ready": bool(plan and plan["ready"]),
                    "doneCount": plan["doneCount"] if plan else 0,
                    "total": len(plan["materials"]) if plan else 0,
                }
            )
        skills = []
        for skill in list(self.skills):
            on = self._having(skill, gear)
            best = max(on, key=lambda x: x[2], default=None)
            found = self.planner.arcs_with([skill], arcs, gear)
            skills.append(
                {
                    **self.planner._skill_info(skill),
                    "level": best[2] if best else 0,
                    "count": len(on),
                    "best": self._name(best, gear) if best else "",
                    "arc": found[0] if found else None,
                }
            )
        now, hunts = [], []
        if synced:  # with old amounts it would send you to trade or hunt for nothing
            now, after = craft_now(self.planner, list(self.gear), stock)
            hunts = next_hunts(self.planner, list(self.gear), after, set(self.skip), top_rank)
        return {"gear": pieces, "skills": skills, "synced": synced, "now": now, "hunts": hunts, "topRank": top_rank, "skipped": self.skip}
