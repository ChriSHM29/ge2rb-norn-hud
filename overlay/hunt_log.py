"""Damage of every finished hunt, kept on this computer to compare each one with the player's best."""
from __future__ import annotations

from pathlib import Path
import threading
import time
from typing import Any

from config_store import ConfigStore

MAX_HUNTS = 500
MIN_SECONDS = 15
# Below this share of enemy HP removed, the hunt was abandoned and its average says little
FINISHED_SHARE = 0.6

_NEEDED = {"id": int, "at": (int, float), "missionId": str, "mission": str, "blade": str, "dps": (int, float), "counts": bool}


def _valid(hunt: Any) -> bool:
    return isinstance(hunt, dict) and all(isinstance(hunt.get(k), t) for k, t in _NEEDED.items())


def build_hunt(combat: dict, curve: list[int], hunt: dict, ended: bool) -> dict | None:
    """Record of a frozen DPS parse. `hunt` is what was seen during the mission; None if it is too little to keep."""
    you = next((m for m in combat["members"] if m["isLocal"]), None)
    if not you or not you["totalDamage"] or combat["elapsedSec"] < MIN_SECONDS:
        return None
    enemies = hunt["enemies"].values()
    hp = sum(full for _, full in enemies)
    finished = not hp or sum(left for left, _ in enemies) <= hp * (1 - FINISHED_SHARE)
    mission, gear = hunt["mission"], hunt["gear"]
    return {
        "missionId": str(mission.get("id") or mission["name"]),
        "mission": mission["name"],
        "rank": mission.get("rank") if isinstance(mission.get("rank"), int) else 0,
        "blade": gear.get("bladeClass") or "",
        "bladeName": gear.get("bladeName") or "",
        "bladeElements": list(gear.get("bladeElements") or []),
        "gun": gear.get("gunClass") or "",
        "gunName": gear.get("gunName") or "",
        "elapsedSec": combat["elapsedSec"],
        "damage": you["totalDamage"],
        "dps": you["dps"],
        "partyDps": combat["partyDps"],
        "other": combat.get("otherDamage", 0),
        "rest": combat.get("restDamage", 0),
        "guest": bool(combat.get("guest")),
        "counts": bool(ended and hunt["full"] and finished),
        "members": [{k: v for k, v in m.items() if k != "burstDps"} for m in combat["members"] if m["totalDamage"]],
        "curve": list(curve),
    }


class HuntLog:
    def __init__(self, path: Path):
        self._store = ConfigStore(path, indent=None)
        self._lock = threading.Lock()  # The poll loop adds while the overlay asks
        saved = self._store.load().get("hunts")
        self._hunts: list[dict] = [h for h in saved if _valid(h)] if isinstance(saved, list) else []
        self.last_result: dict[str, Any] = {"seq": 0, "id": 0, "vsBest": None, "best": False}

    def add(self, hunt: dict) -> dict:
        with self._lock:
            last_id = max((h["id"] for h in self._hunts), default=0)
            hunt = {"id": last_id + 1, "at": round(time.time()), **hunt}
            self._hunts = (self._hunts + [hunt])[-MAX_HUNTS:]
            self._save()
            self._announce(hunt)
            return hunt

    def remove(self, hunt_id: Any) -> bool:
        with self._lock:
            kept = [h for h in self._hunts if h["id"] != hunt_id]
            if len(kept) == len(self._hunts):
                return False
            self._hunts = kept
            self._save()
            last = next((h for h in kept if h["id"] == self.last_result["id"]), None)
            self._announce(last)
            return True

    def top_rank(self) -> int:
        """Of the missions in the history. 0 without any."""
        return max((h["rank"] for h in self._hunts if isinstance(h.get("rank"), int)), default=0)

    def forget_result(self):
        """The parse on screen was not saved, so the last comparison is not about it."""
        self.last_result = {**self.last_result, "vsBest": None, "best": False}

    def view(self, mission_id: str = "", open_id: int | None = 0, limit: int = 12) -> dict[str, Any]:
        """Newest first, one of them with its details (None: the newest), and the average of each blade type."""
        with self._lock:
            shown = [h for h in reversed(self._hunts) if not mission_id or h["missionId"] == mission_id]
            opened = next((h for h in shown if open_id in (None, h["id"])), None)
            rival = self._rival(opened) if opened else None
            return {
                "total": len(shown),
                "hunts": [self._summary(h) for h in shown[:limit]],
                "open": opened and {**opened, **self._compare(opened), "rivalCurve": rival["curve"] if rival else [],
                                    "rivalSec": rival["elapsedSec"] if rival else 0},
                "weapons": self._weapons(shown),
            }

    def _save(self):
        self._store.save({"hunts": self._hunts})

    def _announce(self, hunt: dict | None):
        result = self._compare(hunt) if hunt else {"vsBest": None, "best": False}
        self.last_result = {
            "seq": self.last_result["seq"] + 1,
            "id": hunt["id"] if hunt else 0,
            "vsBest": result["vsBest"],
            "best": result["best"],
        }

    def _rival(self, hunt: dict) -> dict | None:
        """Best other hunt of the same mission."""
        others = [h for h in self._hunts if h["counts"] and h["missionId"] == hunt["missionId"] and h["id"] != hunt["id"]]
        return max(others, key=lambda h: h["dps"], default=None)

    def _compare(self, hunt: dict) -> dict[str, Any]:
        rival = self._rival(hunt) if hunt["counts"] else None
        best = rival["dps"] if rival else 0
        return {
            "rivalDps": best,
            "vsBest": round((hunt["dps"] / best - 1) * 100) if best else None,
            "best": bool(best and hunt["dps"] > best),
        }

    def _summary(self, hunt: dict) -> dict[str, Any]:
        return {**{k: v for k, v in hunt.items() if k not in ("members", "curve")}, **self._compare(hunt)}

    @staticmethod
    def _weapons(hunts: list[dict]) -> list[dict]:
        by_blade: dict[str, list[float]] = {}
        for h in hunts:
            if h["counts"] and h["blade"]:
                by_blade.setdefault(h["blade"], []).append(h["dps"])
        rows = [
            {"blade": blade, "hunts": len(dps), "average": round(sum(dps) / len(dps), 1), "best": max(dps)}
            for blade, dps in by_blade.items()
        ]
        return sorted(rows, key=lambda r: -r["average"])
