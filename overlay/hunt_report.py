"""
What a finished hunt brought: how it went, the materials that help a goal and the skills worth installing.
The rewards are the difference between the storage before the mission and after it. They can arrive some time after
the field is left, so it waits for them, and stops at the first material that is spent: from then on the changes are
the player crafting or trading.
"""
from __future__ import annotations

from collections import Counter
from typing import Any

from build_advisor import BuildAdvisor
from craft_planner import ARC_LISTS, CraftPlanner
from next_steps import craft_now, missing

WAIT_SEC = 180  # without rewards after this, there were none
SETTLE_SEC = 20  # quiet time after the last reward
MAX_SKILLS = 3


def _keys(arcs: list[dict]) -> Counter:
    return Counter((a["category"], a["sub"], a["skill"], a["level"]) for a in arcs)


class HuntReport:
    def __init__(self, planner: CraftPlanner, builds: BuildAdvisor):
        self.planner, self.builds = planner, builds
        self.view: dict[str, Any] | None = None  # what the overlay shows
        self.watching = False  # rewards can still arrive
        self._seq = 0

    def _materials(self, stock: Counter) -> Counter:
        items = self.planner.items
        return Counter({i: n for i, n in stock.items() if n and i in items and items[i][1] == "Material"})

    def start(self, mission: dict, result: dict | None, before: tuple[Counter, list[dict]], goals: list[int], now: float):
        """`result` is the saved hunt with its comparison, None when the DPS meter has nothing to say."""
        self._seq += 1
        self._before, self._arcs = self._materials(before[0]), _keys(before[1])
        self._stock_before = Counter(before[0])
        self._last, self._goals = self._before, list(goals)
        self._wanted = missing(self.planner, self._goals, self._stock_before)[0]
        self._changed_at = self._started_at = now
        self._idle_seen = False
        gives = {i for i in self._wanted for m, _ in self.planner.sources.get(i, {}).get("missions", []) if self.planner.missions[m][3] == mission.get("id")}
        rank = mission.get("rank")
        keep = ("dps", "rivalDps", "vsBest", "best", "counts", "elapsedSec")
        self.view = {
            "seq": self._seq,
            "mission": mission["name"],
            "rank": rank if isinstance(rank, int) else 0,
            "result": {k: result[k] for k in keep} if result else None,
            "waiting": True,
            "helps": bool(gives),
            "gains": [],
            "materials": 0,
            "arcs": 0,
            "skills": [],
        }
        self.watching = True

    def close(self):
        self.view, self.watching = None, False

    def follow_mission(self, accepted: bool):
        """Accepting the next mission closes it. The finished one can still be active for a moment."""
        if self.view is None:
            return
        if not accepted:
            self._idle_seen = True
        elif self._idle_seen:
            self.close()

    def update(self, stock: Counter, gear: list[dict], arcs: list[dict], style: str, now: float) -> bool:
        """Call it with a storage just read. Returns whether what it shows changed."""
        if not self.watching or self.view is None:
            return False
        materials, before = self._materials(stock), self.view
        spent = any(materials[i] < n for i, n in self._last.items())
        if spent or now - self._changed_at > (SETTLE_SEC if before["materials"] or before["arcs"] else WAIT_SEC):
            self.watching = False
            self.view = {**before, "waiting": False}
            return self.view != before
        found = _keys(arcs) - self._arcs
        got = materials - self._before
        if (sum(got.values()), found.total()) == (before["materials"], before["arcs"]):
            return False
        self._last, self._changed_at = materials, now
        self.view = {
            **before,
            "waiting": False,
            "materials": sum(got.values()),
            "arcs": found.total(),
            "gains": self._gains(got, stock),
            "skills": self._skills(found, gear, stock, arcs, style),
        }
        return True

    def _gains(self, got: Counter, stock: Counter) -> list[dict]:
        """Materials a goal was missing, first the ones that leave a craft ready."""
        name = self.planner.name
        could = {c["id"] for c in craft_now(self.planner, self._goals, self._stock_before)[0]}
        crafts = [c for c in craft_now(self.planner, self._goals, stock)[0] if c["id"] not in could]
        out = []
        for item, n in got.items():
            if item not in self._wanted:
                continue
            ready = next((c for c in crafts if any(m["id"] == item for r in self.planner._routes(c["id"], stock) for m in r["mats"])), None)
            out.append(
                {
                    "name": name(item),
                    "n": n,
                    "goals": [name(g) for g in self._wanted[item]],
                    "ready": {"id": ready["id"], "name": ready["name"], "goalId": ready["goalId"], "trades": bool(ready["trades"])} if ready else None,
                }
            )
        return sorted(out, key=lambda g: (g["ready"] is None, -len(g["goals"]), g["name"]))

    def _skills(self, found: Counter, gear: list[dict], stock: Counter, arcs: list[dict], style: str) -> list[dict]:
        """New Abandoned God Arcs that improve the set, over any other the player has."""
        if not found or not gear:
            return []
        names = self.planner.skills
        had: dict[tuple, int] = {}
        for c, _, skill, level in self._arcs:
            had[c, skill] = max(level, had.get((c, skill), 0))
        new = {(ARC_LISTS[c], names[k][0], level) for c, _, k, level in found if k in names and level > had.get((c, k), 0)}
        installs = self.builds.recommend(style, gear, stock, "auto", "auto", arcs=arcs)["installs"]
        return [i for i in installs if (i["arc"]["list"], i["arc"]["name"], i["arc"]["level"]) in new][:MAX_SKILLS]
