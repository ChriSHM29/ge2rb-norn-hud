"""
Build Planner: what is missing to craft a piece of gear and which missions give it.
Recipes, upgrades and reward tables come from src/data/planner.json; amounts come from the live storage.
"""
from __future__ import annotations

import json
from collections import Counter
from pathlib import Path
from typing import Optional

KIND_ORDER = {"Blade": 0, "Gun": 1, "Shield": 2, "Unit": 3, "Top": 4, "Bottom": 5}
BLADE_CLASSES = ["Short Blade", "Long Blade", "Buster Blade", "Boost Hammer", "Charge Spear", "Variant Scythe"]
GUN_CLASSES = ["Sniper", "Assault", "Blast", "Shotgun"]
SHIELD_CLASSES = ["Buckler", "Shield", "Tower Shield"]


class CraftPlanner:
    def __init__(self, data_path: Path):
        data = json.loads(data_path.read_text(encoding="utf-8"))
        self.items: dict[int, list] = {int(k): v for k, v in data["items"].items()}
        self.recipes: dict[int, list[dict]] = {int(k): v for k, v in data["recipes"].items()}
        self.missions: list[list] = data["missions"]
        self.sources: dict[int, dict] = {int(k): v for k, v in data["sources"].items()}

    def name(self, item_id: int) -> str:
        return self.items.get(item_id, ["?"])[0]

    def kind_label(self, item_id: int) -> str:
        _, kind, sub = self.items[item_id]
        classes = {"Blade": BLADE_CLASSES, "Gun": GUN_CLASSES, "Shield": SHIELD_CLASSES}.get(kind, [])
        return classes[sub] if sub < len(classes) else kind

    # ------------------------------------------------------------------ routes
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

    def search(self, query: str, stock: Counter, kind: str = "", limit: int = 30) -> list[dict]:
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
            {"id": i, "name": self.name(i), "kind": self.kind_label(i), "owned": stock[i], "ready": self.is_ready(i, stock)}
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
        for m in missing:
            m["other"] = self._other_sources(m["id"], m["need"] - m["have"], stock)
        base = route["base"]
        return {
            "id": item_id,
            "name": self.name(item_id),
            "kind": self.kind_label(item_id),
            "synced": synced,
            "owned": stock[item_id],
            "ready": synced and route["ready"],
            "price": route["price"],
            "base": None
            if base is None
            else {"id": base, "name": self.name(base), "owned": route["baseOwned"], "craftable": base in self.recipes},
            "materials": route["mats"],
            "doneCount": sum(m["done"] for m in route["mats"]),
            "missions": self.farm_list(missing),
        }
