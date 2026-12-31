"""
NORN Overlay v2 Local Bridge Server (HTTP + WebSocket + Static Dist).
- Polls GE2RB.exe read-only via Ge2rbTelemetryReader every 300ms (<1ms CPU).
- Pushes live JSON updates over WebSocket /ws/telemetry to the transparent WebView2 HUD.
- Serves the built NORN React frontend (dist/) standalone so zero Vite dev server is needed.
"""
from __future__ import annotations

import asyncio
from collections import Counter
import contextlib
import ctypes
import json
import logging
from logging.handlers import RotatingFileHandler
import os
from pathlib import Path
import sys
import threading
import time
from typing import Any

from starlette.applications import Starlette
from starlette.middleware.base import BaseHTTPMiddleware
from starlette.middleware.cors import CORSMiddleware
from starlette.requests import Request
from starlette.responses import JSONResponse
from starlette.routing import Mount, Route, WebSocketRoute
from starlette.staticfiles import StaticFiles
from starlette.websockets import WebSocket, WebSocketDisconnect
import uvicorn

if getattr(sys, "frozen", False):
    RUNTIME_DIR = Path(sys.executable).resolve().parent.parent
    OVERLAY_DIR = RUNTIME_DIR
    ROOT_DIR = RUNTIME_DIR
    DATA_DIR = RUNTIME_DIR / "data"
    PUBLIC_DIR = RUNTIME_DIR / "public"
    DIST_DIR = RUNTIME_DIR / "dist"
    USER_DATA_DIR = Path(os.environ.get("LOCALAPPDATA", str(RUNTIME_DIR))) / "NornHudGE2RB"
    USER_DATA_DIR.mkdir(parents=True, exist_ok=True)
    CONFIG_PATH = USER_DATA_DIR / "overlay_config.json"
else:
    OVERLAY_DIR = Path(__file__).resolve().parent
    ROOT_DIR = OVERLAY_DIR.parent
    DATA_DIR = ROOT_DIR / "src" / "data"
    PUBLIC_DIR = ROOT_DIR / "public"
    DIST_DIR = ROOT_DIR / "dist"
    CONFIG_PATH = OVERLAY_DIR / "overlay_config.json"
    sys.path.insert(0, str(OVERLAY_DIR))

from build_advisor import BuildAdvisor  # noqa: E402
from combat_log import CombatLog  # noqa: E402
from config_store import ConfigStore  # noqa: E402
from craft_planner import CraftPlanner  # noqa: E402
from finder import Finder  # noqa: E402
from goals import Goals  # noqa: E402
from gear_art import GearArt  # noqa: E402
from hunt_log import HuntLog, build_hunt  # noqa: E402
from hunt_report import HuntReport  # noqa: E402
from mission_gear import what_to_take  # noqa: E402
from dps_tracker import Ge2rbDpsTracker  # noqa: E402
from ge2rb_reader import Ge2rbTelemetryReader, get_ge2rb_window_info  # noqa: E402
from local_guard import LOCAL_ORIGIN, LocalOnly  # noqa: E402
from tactical_advisor import build_native_briefing  # noqa: E402

log = logging.getLogger("norn")

DEFAULT_CONFIG: dict[str, Any] = {
    "x": None,
    "y": None,
    "width": 436,
    "height": 640,
    "prepWidth": 436,
    "combatWidth": 340,
    "prepMaxHeight": 650,
    "combatMaxHeight": 420,
    "hpBarX": None,
    "hpBarY": None,
    "hpBarBottom": None,
    "docks": {},  # panel position per style, written by the WPF host
    "hpBarWidth": 404,
    "uiStyle": "ghost",  # "ghost" | "tactical" | "perimeter"
    "uiScale": 1.0,      # 0.80 .. 2.00
    "opacity": 0.94,
    "blade": "Short Blade",
    "gun": "Sniper",
    "autoEquip": True,
    "autoCombatMode": True,
    "showSmallEnemies": False,
    "stateMode": "Normal",
    "compact": False,
    "dpsEnabled": True,
    "showDps": True,
    "dpsOnly": False,
    "showHpBar": True,
    "combatAlerts": True,
    "showPlanner": True,
    "craftAlerts": True,
    "showBuilds": True,
    "showHunts": True,         # also decides whether hunts are saved
    "combatLog": False,        # a text file for each hunt with every hit, see combat_log.py
    "onlyOverGame": False,     # hide the overlay while another program is in front
    "hotkeys": {"edit": "F7", "combat": "F8", "lock": "F9", "hide": "F10"},
    "buildStyle": "melee",     # play style picked in BUILDS
    "prepTab": "mission",      # "mission" | "planner" (Next) | "builds" | "hunts"
    "plannerTarget": None,     # item id of the gear being farmed
    "plannerFor": None,        # piece the target is a step of
    "plannerNotified": None,   # target already announced as ready
    "goals": {},               # gear and skills marked as goals, see goals.py
    "topRank": 0,              # of the missions accepted in the game while the overlay was open
    "welcomed": False,         # the first screen was answered; the DPS meter waits for it
    "checkUpdates": True,      # the WPF host asks GitHub for new versions
    "updateSkipped": "",       # version whose notice was closed
}

MODULE_KEYS = ("showHpBar", "combatAlerts", "showPlanner", "craftAlerts", "showBuilds", "showHunts")
TAB_MODULE = {"planner": "showPlanner", "builds": "showBuilds", "hunts": "showHunts"}


def _same_kind(value: Any, default: Any) -> bool:
    """A setting edited by hand with the wrong type would make the host drop every update."""
    if default is None or type(value) is type(default):
        return True
    return {type(value), type(default)} <= {int, float}


class OverlayBridgeState:
    def __init__(self):
        self.missions = json.loads((DATA_DIR / "missions.json").read_text(encoding="utf-8"))
        self.aragami = json.loads((DATA_DIR / "aragami.json").read_text(encoding="utf-8"))
        self.blood_arts = json.loads((DATA_DIR / "bloodArts.json").read_text(encoding="utf-8"))
        self.blood_art_advice = json.loads((DATA_DIR / "bloodArtAdvice.json").read_text(encoding="utf-8"))
        self.missions_by_id = {m["id"]: m for m in self.missions}
        self.aragami_by_id = {a["id"]: a for a in self.aragami}
        self.blood_arts_by_id = {b["id"]: b for b in self.blood_arts}
        self.planner = CraftPlanner(DATA_DIR / "planner.json", GearArt(self.aragami, self.missions, PUBLIC_DIR))
        self.builds = BuildAdvisor(self.planner)
        self.finder = Finder(self.planner, self.missions, self.aragami_by_id)
        self.stock: Counter = Counter()
        self.stock_synced: bool = False
        self.gear: list[dict] = []
        self.arcs: list[dict] = []  # Abandoned God Arcs
        self._stock_read_at: float = 0.0
        self.storage_version: int = 0  # grows with every change, so the open tab knows it is out of date
        self.planner_plan: dict | None = None
        self.planner_alert: dict[str, Any] = {"seq": 0, "title": "", "name": "", "kind": ""}
        self.reader = Ge2rbTelemetryReader(self.missions, self.aragami, OVERLAY_DIR / "ocr_worker.ps1")
        self.combat_log = CombatLog(CONFIG_PATH.with_name("combat_logs"))
        self.dps = Ge2rbDpsTracker(OVERLAY_DIR / "observer", self.combat_log)

        self.store = ConfigStore(CONFIG_PATH)
        self.config = self._load_config()
        self.goals = Goals(self.planner, self.config["goals"])
        self.goals_view: dict[str, Any] = self.goals.view(self.stock, self.gear, False)
        self._goals_seen: tuple = ()
        self.hunts = HuntLog(CONFIG_PATH.with_name("hunt_history.json"))
        self._hunt: dict[str, Any] | None = None  # the one being played
        self.report = HuntReport(self.planner, self.builds)
        self._saved_start: float | None = None
        self._poll_lock = threading.Lock()
        self.apply_dps_switch()
        self.pinned: bool = False
        self.click_through: bool = False
        self.hp_bar_move_mode: bool = False
        self.active_mission_id: str = self._pick_default_mission_id()
        self.detection_source: str = "standby"  # "memory" | "ocr" | "manual" | "standby"
        self.confidence: int = 0
        self.latency_ms: float = 0.0
        self.raw_game_mission_id: int | None = None
        self.raw_game_title: str = ""
        self.game_running: bool = False
        self.game_pid: int | None = None
        self.game_rect: list[int] | None = None
        self.game_foreground: bool = False
        self.status_text: str = "Connecting to the game..."
        self.updated_at: float = time.time()
        self.equipped: dict[str, Any] = {
            "synced": False,
            "bladeClass": None,
            "bladeName": "",
            "bladeElements": [],
            "bladeTypes": [],
            "bladeStats": [],
            "gunClass": None,
            "gunName": "",
            "gunElements": [],
            "shieldClass": None,
            "shieldName": "",
        }
        self.field: dict[str, Any] = {
            "inField": False,
            "missionTimeLimitSec": 0,
            "survivalPhase": 0,
            "survivalTotal": 0,
            "enemies": [],
            "aliveCount": 0,
            "totalCount": 0,
        }
        self._prev_in_field: bool | None = None

        self._last_seen_raw_id: int | None = None
        self._last_seen_raw_title: str = ""
        self.clients: set[WebSocket] = set()

    def _pick_default_mission_id(self) -> str:
        # Remember last mission if saved, else Black Forest as clean showcase
        saved = self.config.get("lastMissionId")
        if saved and saved in self.missions_by_id:
            return saved
        for m in self.missions:
            if m["name"].lower() == "the comely fiend":
                return m["id"]
        return self.missions[0]["id"]

    def _load_config(self) -> dict[str, Any]:
        cfg = dict(DEFAULT_CONFIG)
        saved = self.store.load()
        cfg["welcomed"] = bool(saved)  # Settings from before the first screen existed
        for k, v in saved.items():
            if k == "lastMissionId" or (k in cfg and _same_kind(v, cfg[k])):
                cfg[k] = v
        if not cfg["showDps"]:  # v2.4 could hide the meter and leave it recording; now off means off
            cfg["dpsEnabled"] = False
        self._leave_hidden_tab(cfg)
        return cfg

    @staticmethod
    def _leave_hidden_tab(cfg: dict[str, Any]):
        # Also the tab of the skills, which is now part of the search
        if not cfg.get(TAB_MODULE.get(cfg["prepTab"], ""), False):
            cfg["prepTab"] = "mission"

    def apply_dps_switch(self):
        self.dps.set_enabled(self.config["dpsEnabled"] and self.config["welcomed"])
        self.combat_log.enabled = bool(self.config["combatLog"])

    def save_config(self):
        self.store.save({**self.config, "lastMissionId": self.active_mission_id})

    def _poll_planner(self, readable: bool) -> bool:
        """Re-reads the storage every 1.5 s while something shows or follows it, and announces what is ready."""
        tab, planner_on = self.config.get("prepTab"), self.config["showPlanner"]
        following = planner_on and (self.config.get("plannerTarget") is not None or bool(self.goals))
        briefing = tab == "mission" and not self.config["compact"]
        if not following and not briefing and not self.report.watching and not (tab in ("planner", "builds") and self.config[TAB_MODULE[tab]]):
            return False
        now = time.monotonic()
        if now - self._stock_read_at < 1.5:
            return False
        self._stock_read_at = now
        version = self.storage_version
        self._read_storage(readable)
        plan_changed = planner_on and self._refresh_plan()
        reported = self.stock_synced and self.report.update(self.stock, self.gear, self.arcs, self.config["buildStyle"], now)
        return plan_changed or reported or self.storage_version != version

    def _read_storage(self, readable: bool = True):
        """Keeps the last known storage when the game is closed or on the title screen."""
        storage = self.reader.read_storage() if readable else None
        self.stock_synced = storage is not None
        if storage is not None:
            arcs = self.reader.read_arcs()
            arcs = self.arcs if arcs is None else arcs
            if (self.stock, self.gear, self.arcs) != (*storage, arcs):
                self.storage_version += 1
            self.stock, self.gear, self.arcs = Counter(storage[0]), storage[1], arcs

    def _refresh_plan(self) -> bool:
        target = self.config.get("plannerTarget")
        plan = self.planner.plan(target, self.stock, self.stock_synced)
        if plan:
            final = self._planner_final(target)
            plan["final"] = {"id": final, "name": self.planner.name(final)}
            plan["line"] = self.planner.line(final, self.stock)
            # An upgrade of it on another branch does not help: this line needs a new one
            if final != target and any(p["id"] == target and p["state"] in ("next", "todo") for p in plan["line"]["pieces"]):
                plan["ownedUpgrade"] = None
        alerts = []
        news = plan and plan["ready"] and not plan["owned"] and not plan["ownedUpgrade"]
        if news and self.config.get("plannerNotified") != target:
            alerts.append({"title": "READY TO CRAFT", "name": plan["name"], "kind": plan["kind"]})
            self.config["plannerNotified"] = target
            self.save_config()
        elif plan and plan["synced"] and not plan["ready"] and self.config.get("plannerNotified") is not None:
            self.config["plannerNotified"] = None
            self.save_config()
        view = self.goals_view
        top_rank = max(self.config["topRank"], self.hunts.top_rank())
        seen = (self.stock, self.gear, self.arcs, self.stock_synced, target, top_rank, self.goals.dump())
        if seen != self._goals_seen:  # the storage is read often and seldom changes
            if self.goals and self.stock_synced:
                alerts += self.goals.check(self.stock, self.gear, target, self.arcs)
                if self.goals.dump() != seen[-1]:
                    self.config["goals"] = self.goals.dump()
                    self.save_config()
            view = self.goals.view(self.stock, self.gear, self.stock_synced, self.arcs, top_rank)
            self._goals_seen = (*seen[:-1], self.goals.dump())
        if len(alerts) == 1:
            self.planner_alert = {"seq": self.planner_alert["seq"] + 1, **alerts[0]}
        elif alerts:
            names = " · ".join(a["name"] for a in alerts)
            self.planner_alert = {"seq": self.planner_alert["seq"] + 1, "title": f"{len(alerts)} GOALS REACHED", "name": names, "kind": ""}
        changed = plan != self.planner_plan or view != self.goals_view or bool(alerts)
        self.planner_plan, self.goals_view = plan, view
        return changed

    def _planner_final(self, target: int) -> int:
        """The piece the target leads to: the one it was opened from, or the closest goal that needs it."""
        chosen = self.config.get("plannerFor")
        if isinstance(chosen, int) and chosen in self.planner.recipes:
            return chosen
        lines = {g: self.planner.line(g, self.stock) for g in list(self.goals.gear)}
        needs = [g for g, line in lines.items() if any(p["id"] == target for p in line["pieces"])]
        return min(needs, key=lambda g: lines[g]["left"]) if needs else target

    def mark_goal(self, goal: Any):
        if not isinstance(goal, dict):
            return
        with self._poll_lock:
            self.goals.mark(goal.get("kind"), goal.get("ids"), goal.get("on"))
            self.config["goals"] = self.goals.dump()
            self._read_storage()
            self._refresh_plan()

    def set_planner_target(self, target: Any, final: Any = None):
        self.config["plannerTarget"] = target if target in self.planner.recipes else None
        self.config["plannerFor"] = final if final in self.planner.recipes else None
        self.config["plannerNotified"] = None
        self._refresh_plan()

    def snapshot(self) -> dict[str, Any]:
        active_mission = self.missions_by_id.get(self.active_mission_id)
        briefing = build_native_briefing(
            mission=active_mission,
            aragami_by_id=self.aragami_by_id,
            blood_arts_by_id=self.blood_arts_by_id,
            blade_name=self.config["blade"],
            gun_name=self.config["gun"],
            state_mode=self.config["stateMode"],
            show_small_enemies=bool(self.config.get("showSmallEnemies", False)),
            auto_equip=bool(self.config.get("autoEquip", True)),
            equipped=self.equipped,
            field=self.field,
            public_dir=PUBLIC_DIR,
            blood_art_advice=self.blood_art_advice,
        )
        targets = [self.aragami_by_id[i] for i in (active_mission or {}).get("targetIds") or [] if i in self.aragami_by_id]
        briefing["take"] = what_to_take(self.gear, self.config["blade"], self.config["gun"], targets)
        return {
            "activeMissionId": self.active_mission_id,
            "detectionSource": self.detection_source,
            "confidence": self.confidence,
            "latencyMs": self.latency_ms,
            "rawGameMissionId": self.raw_game_mission_id,
            "rawGameTitle": self.raw_game_title,
            "gameRunning": self.game_running,
            "gamePid": self.game_pid,
            "gameRect": self.game_rect,
            "gameForeground": self.game_foreground,
            "pinned": self.pinned,
            "clickThrough": self.click_through,
            "hpBarMoveMode": self.hp_bar_move_mode,
            "blade": self.config["blade"],
            "gun": self.config["gun"],
            "autoEquip": self.config.get("autoEquip", True),
            "autoCombatMode": self.config.get("autoCombatMode", True),
            "showSmallEnemies": self.config.get("showSmallEnemies", False),
            "equipped": self.equipped,
            "field": self.field,
            "stateMode": self.config["stateMode"],
            "uiStyle": self.config.get("uiStyle", "ghost"),
            "uiScale": self.config.get("uiScale", 1.0),
            "prepWidth": self.config.get("prepWidth", 436),
            "combatWidth": self.config.get("combatWidth", 340),
            "hpBarWidth": self.config.get("hpBarWidth", 404),
            "opacity": self.config["opacity"],
            "compact": self.config["compact"],
            "dpsEnabled": self.config.get("dpsEnabled", True),
            "showDps": self.config.get("showDps", True),
            "dpsOnly": self.config.get("dpsOnly", False),
            **{k: self.config[k] for k in MODULE_KEYS},
            **{k: self.config[k] for k in ("onlyOverGame", "welcomed", "checkUpdates", "updateSkipped", "combatLog")},
            "combatLogFolder": str(self.combat_log.folder),
            "hotkeys": self.config["hotkeys"],
            "prepTab": self.config.get("prepTab", "mission"),
            "planner": self.planner_plan,
            "plannerAlert": self.planner_alert,
            "goals": self.goals_view,
            "storageVersion": self.storage_version,
            "combat": self.dps.snapshot(),
            "lastHunt": self.hunts.last_result,
            "report": self.report.view,
            "buildStyle": self.config["buildStyle"],
            "briefing": briefing,
            "statusText": self.status_text,
            "updatedAt": self.updated_at,
        }

    async def broadcast(self):
        if not self.clients:
            return
        msg = json.dumps({"type": "state", "data": self.snapshot()})
        dead = []
        for ws in list(self.clients):
            try:
                await ws.send_text(msg)
            except Exception:
                dead.append(ws)
        for ws in dead:
            self.clients.discard(ws)

    def _follow_hunt(self, field: dict[str, Any], mission: dict | None, party_meta: dict[str, Any]):
        """Remembers what the hunt was, because the mission and the gear are gone once it ends."""
        if self._hunt is None:
            # Opened in the middle of a mission, the overlay only sees part of the damage
            self._hunt = {"full": self._prev_in_field is False and self.dps.attached, "enemies": {}}
            self.report.close()
            self._read_storage()  # to know later what the mission gave
            self._hunt["before"] = (self.stock, self.arcs) if self.stock_synced else None
        shown = self.missions_by_id.get(self.active_mission_id) or {"name": self.raw_game_title}
        self._hunt["mission"] = mission or self._hunt.get("mission") or shown
        self._hunt["gear"] = self.equipped
        self.combat_log.follow({**party_meta, "mission": self._hunt["mission"]["name"]}, field.get("enemies") or [])
        for enemy in field.get("enemies") or []:
            self._hunt["enemies"][enemy.get("uid")] = (int(enemy.get("hp", 0)), int(enemy.get("maxHp", 0)))

    def _finish_hunt(self, ended: bool):
        """Freezes the parse for the lobby and saves it. `ended` is False when the game closed instead."""
        hunt, self._hunt = self._hunt, None
        if hunt is None:
            return
        self.dps.freeze_as_last_hunt(hunt["mission"]["name"])
        self.combat_log.finish(self.dps.snapshot())
        record = self._save_hunt(hunt, ended)
        if ended and hunt.get("before"):
            result = self.hunts.view(open_id=record["id"])["open"] if record else None
            self.report.start(hunt["mission"], result, hunt["before"], list(self.goals.gear), time.monotonic())
            if self.config.get("autoCombatMode", True):
                self.config["prepTab"] = "mission"  # where the report is

    def _save_hunt(self, hunt: dict, ended: bool) -> dict | None:
        # Leaving without a hit keeps the previous parse on screen; that one is already saved
        fresh = self.dps.is_last_hunt and self.dps.combat_start_ts != self._saved_start
        if not fresh:
            return None
        self._saved_start = self.dps.combat_start_ts
        record = build_hunt(self.dps.snapshot(), self.dps.local_curve(), hunt, ended) if self.config["showHunts"] else None
        if record:
            return self.hunts.add(record)
        self.hunts.forget_result()
        return None

    def _spoil_hunt(self):
        """Part of its damage will be missing, so it must not become a record."""
        if self._hunt is not None:
            self._hunt["full"] = False

    def watch_enemy_hp(self, stop: threading.Event):
        """Looks at the enemies many times per second during a mission, so the DPS meter sees every change of their HP."""
        failed = False
        while not stop.is_set():
            watching = self.dps.attached and self._prev_in_field
            # Recorded hunts give the same with 30 looks per second as with 60. Waiting for the event would take twice as long on Windows
            time.sleep(1 / 40 if watching else 0.25)
            if not watching:
                continue
            try:
                self.dps.sample(self.reader.read_enemy_hp)
            except Exception:
                if not failed:  # the same failure would fill the log
                    log.exception("Watching the enemies failed")
                failed = True

    def poll_once(self, force_rescan: bool = False) -> bool:
        with self._poll_lock:  # Rescan arrives while the poll loop is running in its own thread
            return self._poll(force_rescan)

    def _poll(self, force_rescan: bool) -> bool:
        """Runs a single <1ms read-only memory poll. Returns True if visible state changed."""
        before = (
            self.active_mission_id,
            self.detection_source,
            self.game_running,
            self.game_pid,
            self.raw_game_mission_id,
            self.status_text,
            self.game_rect,
            self.game_foreground,
        )

        res = self.reader.poll_memory(force_rescan=force_rescan)
        winfo = get_ge2rb_window_info(res.pid)

        self.game_running = res.game_running
        self.game_pid = res.pid
        self.game_rect = winfo["rect"]
        self.game_foreground = winfo["foreground"]
        self.latency_ms = res.latency_ms

        if res.has_active_mission and res.matched_mission:
            self.raw_game_mission_id = res.raw_mission_id
            self.raw_game_title = res.raw_title
            mission_changed_in_game = (
                res.raw_mission_id != self._last_seen_raw_id or res.raw_title != self._last_seen_raw_title
            )
            self._last_seen_raw_id = res.raw_mission_id
            self._last_seen_raw_title = res.raw_title
            rank = res.matched_mission.get("rank")
            higher = isinstance(rank, int) and rank > self.config["topRank"]
            if higher:
                self.config["topRank"] = rank  # accepted in the game, so it is unlocked

            if not self.pinned and (mission_changed_in_game or self.detection_source != "manual" or force_rescan):
                self.active_mission_id = res.matched_mission["id"]
                self.detection_source = "memory"
                self.confidence = res.confidence
                self.status_text = "Mission synced"
                self.save_config()
            else:
                if self.pinned:
                    self.status_text = f"Pinned · game is on {res.raw_title}"
                if higher:
                    self.save_config()
        elif res.source == "memory_standby":
            self.raw_game_mission_id = None
            self.raw_game_title = ""
            self._last_seen_raw_id = None
            self._last_seen_raw_title = ""
            if self.detection_source == "memory":
                # Keep last briefing visible (never flashes blank between hunts!)
                self.detection_source = "standby"
            self.status_text = "Accept a mission to sync"
        elif res.source == "offline":
            self.raw_game_mission_id = None
            self.raw_game_title = ""
            self.status_text = "Waiting for the game"
        elif res.source == "memory" and res.raw_title and not res.matched_mission:
            self.raw_game_mission_id = res.raw_mission_id
            self.raw_game_title = res.raw_title
            self.status_text = f"Unknown mission · pick it with ⌕ ({res.raw_title})"
        else:
            self.status_text = res.detail

        after = (
            self.active_mission_id,
            self.detection_source,
            self.game_running,
            self.game_pid,
            self.raw_game_mission_id,
            self.status_text,
            self.game_rect,
            self.game_foreground,
        )
        self.report.follow_mission(bool(res.has_active_mission))
        game_ready = bool(res.game_running and res.pool_found and winfo.get("hwnd"))
        planner_changed = self._poll_planner(bool(res.game_running and res.pool_found))
        party_meta = (
            self.reader.read_party_and_combat_meta()
            if game_ready
            else {"names": {}, "localSlot": 0, "localTotalDmg": 0}
        )
        equip_changed = False
        if game_ready:
            eq = self.reader.read_equipped_gear()
            if eq != self.equipped:
                self.equipped = eq
                equip_changed = True
            if self.config.get("autoEquip", True) and eq.get("synced"):
                if eq.get("bladeClass") and eq["bladeClass"] != self.config["blade"]:
                    self.config["blade"] = eq["bladeClass"]
                    equip_changed = True
                    self.save_config()
                if eq.get("gunClass") and eq["gunClass"] != self.config["gun"]:
                    self.config["gun"] = eq["gunClass"]
                    equip_changed = True
                    self.save_config()
        elif self.equipped.get("synced"):
            self.equipped = {
                "synced": False,
                "bladeClass": None,
                "bladeName": "",
                "bladeElements": [],
                "bladeTypes": [],
                "bladeStats": [],
                "gunClass": None,
                "gunName": "",
                "gunElements": [],
                "shieldClass": None,
                "shieldName": "",
            }
            equip_changed = True

        # 1. Attach the DPS meter if needed, and take the hits before the HP they change
        drain_changed = self.dps.look(res.pid, game_ready, self.reader.read_enemy_hp)

        # 2. Read-only live Field / Enemy HP / Bond Durability / Enrage / Status / Survival Phase
        field_changed = False
        now_in_field = False
        if game_ready:
            active_m = self.missions_by_id.get(self.active_mission_id)
            pref_ids: set[str] = set()
            if active_m:
                phases = active_m.get("phases") or []
                prev_ph = int(self.field.get("survivalPhase") or 0)
                if active_m.get("isSurvival") and 1 <= prev_ph <= len(phases):
                    pref_ids.update(phases[prev_ph - 1].get("targetIds", []))
                if not pref_ids:
                    pref_ids.update(active_m.get("targetIds", []))
            next_field = self.reader.read_combat_field_state(preferred_aragami_ids=pref_ids)
            now_in_field = bool(next_field.get("inField"))
            if now_in_field:
                self._follow_hunt(next_field, res.matched_mission if res.has_active_mission else None, party_meta)

            if next_field != self.field:
                self.field = next_field
                field_changed = True

            # Edge-triggered Auto Prep <-> Combat HUD transition + Last Hunt DPS freeze on lobby return
            if self._prev_in_field is not None and now_in_field != self._prev_in_field:
                if now_in_field:
                    # Entering a brand-new mission: clear frozen Last Hunt parse cleanly!
                    if self.dps.is_last_hunt:
                        self.dps.reset_combat("new hunt")
                else:
                    # Returned to Lobby: freeze final combat parse for post-hunt review!
                    self._finish_hunt(ended=True)

                if self.config.get("autoCombatMode", True):
                    target_compact = now_in_field
                    if self.config.get("compact") != target_compact:
                        self.config["compact"] = target_compact
                        field_changed = True
                        self.save_config()
            self._prev_in_field = now_in_field
        else:
            if self._prev_in_field is True:
                self._finish_hunt(ended=False)
            self._prev_in_field = None
            if self.field.get("inField") or self.field.get("enemies") or self.field.get("survivalTotal"):
                self.field = {
                    "inField": False,
                    "missionTimeLimitSec": 0,
                    "survivalPhase": 0,
                    "survivalTotal": 0,
                    "enemies": [],
                    "aliveCount": 0,
                    "totalCount": 0,
                }
                field_changed = True

        # 3. Count what the hits took since the last poll
        dps_changed = self.dps.poll(party_meta, in_field=now_in_field, state_changed=drain_changed)

        if after != before or dps_changed or equip_changed or field_changed or planner_changed:
            self.updated_at = time.time()
            return True
        return False


def _start_log():
    handler = RotatingFileHandler(CONFIG_PATH.with_name("norn_bridge.log"), maxBytes=200_000, backupCount=1, encoding="utf-8")
    handler.setFormatter(logging.Formatter("%(asctime)s %(levelname)s %(message)s"))
    logging.basicConfig(level=logging.WARNING, handlers=[handler])
    log.setLevel(logging.INFO)


if __name__ == "__main__":
    _start_log()

BUILD = "manual"
state = OverlayBridgeState()


async def api_state(_request: Request):
    return JSONResponse(state.snapshot())


async def api_bridge(_request: Request):
    """Lets the host tell its own bridge from one left over by another version."""
    return JSONResponse({"app": "norn-bridge", "build": BUILD, "pid": os.getpid()})


async def api_window_geometry(_request: Request):
    winfo = get_ge2rb_window_info(state.game_pid)
    return JSONResponse(
        {
            "saved": {
                "x": state.config.get("x"),
                "y": state.config.get("y"),
                "width": state.config.get("width", 436),
                "height": state.config.get("height", 640),
                "prepWidth": state.config.get("prepWidth", 436),
                "combatWidth": state.config.get("combatWidth", 340),
                "prepMaxHeight": state.config.get("prepMaxHeight", 650),
                "combatMaxHeight": state.config.get("combatMaxHeight", 420),
                "hpBarX": state.config.get("hpBarX"),
                "hpBarY": state.config.get("hpBarY"),
                "hpBarBottom": state.config.get("hpBarBottom"),
                "docks": state.config.get("docks", {}),
                "hpBarWidth": state.config.get("hpBarWidth", 404),
                "uiStyle": state.config.get("uiStyle", "ghost"),
                "uiScale": state.config.get("uiScale", 1.0),
                "opacity": state.config.get("opacity", 0.94),
                "compact": state.config.get("compact", False),
                "dpsOnly": state.config.get("dpsOnly", False),
            },
            "game": winfo,
        }
    )


async def api_config(request: Request):
    body = await request.json()
    changed = False
    for k in (
        "blade",
        "gun",
        "autoEquip",
        "autoCombatMode",
        "showSmallEnemies",
        "stateMode",
        "uiStyle",
        "uiScale",
        "prepWidth",
        "combatWidth",
        "prepMaxHeight",
        "combatMaxHeight",
        "hpBarWidth",
        "opacity",
        "compact",
        "x",
        "y",
        "width",
        "height",
        "hpBarX",
        "hpBarY",
        "hpBarBottom",
        "docks",
        "showDps",
        "dpsOnly",
        "onlyOverGame",
        "hotkeys",
        "prepTab",
        "buildStyle",
        "welcomed",
        "checkUpdates",
        "updateSkipped",
        "combatLog",
        *MODULE_KEYS,
    ):
        if k in body:
            state.config[k] = body[k]
            changed = True
    if body.get("closeReport"):
        state.report.close()
        changed = True
    state._leave_hidden_tab(state.config)
    # If user re-enables autoEquip, immediately snap to live equipped weapons!
    if body.get("autoEquip") is True and state.equipped.get("synced"):
        if state.equipped.get("bladeClass"):
            state.config["blade"] = state.equipped["bladeClass"]
        if state.equipped.get("gunClass"):
            state.config["gun"] = state.equipped["gunClass"]
        changed = True
    if "dpsEnabled" in body:
        state.config["dpsEnabled"] = bool(body["dpsEnabled"])
        changed = True
    if "dpsEnabled" in body or "welcomed" in body:
        state.apply_dps_switch()
        state._spoil_hunt()
    if "combatLog" in body:
        state.combat_log.enabled = bool(body["combatLog"])
    if "plannerTarget" in body:
        state.set_planner_target(body["plannerTarget"], body.get("plannerFor"))
        changed = True
    if "goal" in body:
        await asyncio.to_thread(state.mark_goal, body["goal"])
        changed = True
    if "pinned" in body:
        state.pinned = bool(body["pinned"])
        changed = True
    if "clickThrough" in body:
        state.click_through = bool(body["clickThrough"])
        changed = True
    if "hpBarMoveMode" in body:
        state.hp_bar_move_mode = bool(body["hpBarMoveMode"])
        changed = True
    if changed:
        state.updated_at = time.time()
        state.save_config()
        await state.broadcast()
    return JSONResponse(state.snapshot())


async def api_dps_reset(_request: Request):
    state.dps.reset_combat("manual")
    state._spoil_hunt()
    state.updated_at = time.time()
    await state.broadcast()
    return JSONResponse(state.snapshot())


async def api_dps_detach(_request: Request):
    state.dps.detach()
    return JSONResponse({"detached": True})


async def api_planner_search(request: Request):
    q = request.query_params.get("q") or ""
    kind = request.query_params.get("kind") or ""
    return JSONResponse({"results": state.planner.search(q, state.stock, kind)})


async def api_builds(request: Request):
    params = request.query_params
    await asyncio.to_thread(state._read_storage)
    blade, gun = params.get("blade") or "", params.get("gun") or ""
    if not state.gear:  # no save yet: the last weapons the overlay saw
        blade = state.config["blade"] if blade == "auto" else blade
        gun = state.config["gun"] if gun == "auto" else gun
    result = await asyncio.to_thread(
        state.builds.recommend,
        params.get("build") or "",
        state.gear,
        state.stock,
        blade,
        gun,
        params.get("element") or "",
        state.arcs,
    )
    return JSONResponse({**result, "synced": state.stock_synced})


async def api_gear_skills(request: Request):
    params = request.query_params
    wanted = [int(x) for x in (params.get("ids") or "").split(",") if x.isdigit()]
    await asyncio.to_thread(state._read_storage)
    result = state.planner.skill_search(
        state.gear, wanted, params.get("q") or "", params.get("kind") or "", params.get("cls") or ""
    )
    craft, arcs = [], []
    if wanted := [w for w in wanted if w in state.planner.skills]:
        arcs = state.planner.arcs_with(wanted, state.arcs, state.gear, params.get("kind") or "", params.get("cls") or "")
        craft = await asyncio.to_thread(
            state.planner.where_to_get, wanted, state.stock, params.get("kind") or "", params.get("cls") or ""
        )
    return JSONResponse({**result, "craft": craft, "arcs": arcs, "synced": state.stock_synced})


async def api_hunts(request: Request):
    params = request.query_params

    def number(name: str, default: int) -> int:
        value = params.get(name) or ""
        return int(value) if value.isdigit() else default

    mission = state.active_mission_id if params.get("here") == "1" else ""
    opened = None if params.get("open") == "last" else number("open", 0)
    return JSONResponse(state.hunts.view(mission, opened, min(number("limit", 12), 500)))


async def api_hunt_delete(request: Request):
    body = await request.json()
    state.hunts.remove(body.get("id"))
    await state.broadcast()
    return JSONResponse({"ok": True})


async def api_find(request: Request):
    await asyncio.to_thread(state._read_storage)
    query = request.query_params.get("q") or ""
    found = await asyncio.to_thread(state.finder.find, query, state.stock, state.gear, state.arcs, list(state.goals.gear))
    # Without a save read since the overlay opened, it cannot tell what is yours
    return JSONResponse({**found, "query": query, "synced": state.stock_synced, "known": bool(state.stock)})


async def api_select_mission(request: Request):
    body = await request.json()
    mid = body.get("missionId")
    if mid and mid in state.missions_by_id:
        state.active_mission_id = mid
        state.detection_source = "manual"
        state.confidence = 100
        state.status_text = "Picked by hand · the next one syncs"
        state.updated_at = time.time()
        state.save_config()
        await state.broadcast()
    return JSONResponse(state.snapshot())


async def api_rescan(request: Request):
    body = {}
    with contextlib.suppress(Exception):
        body = await request.json()
    use_ocr = bool(body.get("ocrFallback", False))

    # First always attempt read-only memory sync
    await asyncio.to_thread(state.poll_once, True)
    if state.detection_source != "memory" and use_ocr:
        ocr_res = await asyncio.to_thread(state.reader.scan_ocr_fallback, False)
        if ocr_res and ocr_res.get("ok"):
            state.active_mission_id = ocr_res["mission"]["id"]
            state.detection_source = "ocr"
            state.confidence = ocr_res["confidence"]
            state.latency_ms = ocr_res["latency_ms"]
            state.status_text = f"Read from the screen · {ocr_res['confidence']}% sure"
            state.updated_at = time.time()
            state.save_config()
        elif ocr_res:
            state.status_text = ocr_res.get("reason", "OCR fallback found no mission")
            state.updated_at = time.time()

    await state.broadcast()
    return JSONResponse(state.snapshot())


async def ws_telemetry(ws: WebSocket):
    await ws.accept()
    state.clients.add(ws)
    try:
        await ws.send_text(json.dumps({"type": "state", "data": state.snapshot()}))
        while True:
            raw = await ws.receive_text()
            if raw == "ping":
                await ws.send_text("pong")
    except WebSocketDisconnect:
        pass
    except Exception:
        pass
    finally:
        state.clients.discard(ws)


async def _poll_loop():
    last_error = ""
    while True:
        try:
            changed = await asyncio.to_thread(state.poll_once, False)
            if changed:
                await state.broadcast()
            last_error = ""
        except Exception as exc:
            if repr(exc) != last_error:  # The same failure repeats five times per second
                last_error = repr(exc)
                log.exception("Reading the game failed")
        await asyncio.sleep(0.18)


@contextlib.asynccontextmanager
async def lifespan(_app: Starlette):
    # Immediate initial read before accepting requests
    state.poll_once(force_rescan=False)
    task = asyncio.create_task(_poll_loop())
    stop = threading.Event()
    threading.Thread(target=state.watch_enemy_hp, args=(stop,), daemon=True).start()
    try:
        yield
    finally:
        stop.set()
        task.cancel()
        with contextlib.suppress(asyncio.CancelledError):
            await task
        state.dps.detach()
        state.reader.close()


routes = [
    Route("/api/state", api_state, methods=["GET"]),
    Route("/api/bridge", api_bridge, methods=["GET"]),
    Route("/api/window-geometry", api_window_geometry, methods=["GET"]),
    Route("/api/builds", api_builds, methods=["GET"]),
    Route("/api/gear-skills", api_gear_skills, methods=["GET"]),
    Route("/api/hunts", api_hunts, methods=["GET"]),
    Route("/api/hunts/delete", api_hunt_delete, methods=["POST"]),
    Route("/api/planner/search", api_planner_search, methods=["GET"]),
    Route("/api/find", api_find, methods=["GET"]),
    Route("/api/config", api_config, methods=["POST"]),
    Route("/api/select-mission", api_select_mission, methods=["POST"]),
    Route("/api/rescan", api_rescan, methods=["POST"]),
    Route("/api/dps/reset", api_dps_reset, methods=["POST"]),
    Route("/api/dps/detach", api_dps_detach, methods=["POST"]),
    WebSocketRoute("/ws/telemetry", ws_telemetry),
]

if DIST_DIR.exists():
    routes.append(Mount("/", app=StaticFiles(directory=str(DIST_DIR), html=True), name="static"))

class NoCacheMiddleware(BaseHTTPMiddleware):
    async def dispatch(self, request: Request, call_next):
        response = await call_next(request)
        if request.url.path in ("/", "/index.html") or request.url.path.startswith("/api/"):
            response.headers["Cache-Control"] = "no-store, no-cache, must-revalidate, max-age=0"
            response.headers["Pragma"] = "no-cache"
        return response


app = Starlette(routes=routes, lifespan=lifespan)
app.add_middleware(NoCacheMiddleware)
app.add_middleware(
    CORSMiddleware,
    allow_origin_regex=LOCAL_ORIGIN,
    allow_methods=["*"],
    allow_headers=["*"],
)
app.add_middleware(LocalOnly)


def _stop_with_host(server: uvicorn.Server, host_pid: int):
    """If the window crashes, close cleanly so the DPS meter leaves the game and the port is free again."""
    kernel32 = ctypes.WinDLL("kernel32")
    kernel32.OpenProcess.restype = ctypes.c_void_p
    kernel32.WaitForSingleObject.argtypes = [ctypes.c_void_p, ctypes.c_uint32]
    handle = kernel32.OpenProcess(0x00100000, False, host_pid)  # SYNCHRONIZE
    if handle:
        kernel32.WaitForSingleObject(handle, 0xFFFFFFFF)
    log.info("The overlay window is gone; closing")
    server.should_exit = True


def main():
    """Arguments: port, build id, host process id. Only the port matters when it is started by hand."""
    global BUILD
    port = int(sys.argv[1]) if len(sys.argv) > 1 else 17420
    BUILD = sys.argv[2] if len(sys.argv) > 2 else BUILD
    log.info("Bridge %s on port %s", BUILD, port)
    server = uvicorn.Server(
        uvicorn.Config(app, host="127.0.0.1", port=port, log_config=None, access_log=False, timeout_graceful_shutdown=2)
    )
    if len(sys.argv) > 3:
        threading.Thread(target=_stop_with_host, args=(server, int(sys.argv[3])), daemon=True).start()
    server.run()


if __name__ == "__main__":
    main()
