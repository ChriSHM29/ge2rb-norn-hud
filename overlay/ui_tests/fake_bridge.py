"""
The real bridge with a made-up save instead of the game, for the click checks of the window. It never looks for
GE2RB.exe and keeps its settings in a temporary folder.

    python fake_bridge.py <port> <folder>
"""
from __future__ import annotations

from collections import Counter
from pathlib import Path
import sys
import time

PORT, FOLDER = int(sys.argv[1]), Path(sys.argv[2])
sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import overlay_server as server  # noqa: E402
from hunt_log import HuntLog  # noqa: E402
from starlette.routing import Route  # noqa: E402

state, planner = server.state, server.state.planner
CATEGORY = {"Blade": 14, "Gun": 15, "Shield": 16, "Unit": 17}
TOP_RANK = 12
# Skills the checks look for, so the save starts without them
ABSENT = {"Melee Attack Speed", "Burst: DEF", "Burst: Combo Master"}


def skill(name: str) -> int:
    return next(i for i, v in planner.skills.items() if v[0] == name)


def item(name: str) -> int:
    return next(i for i in planner.gear if planner.name(i) == name)


def piece(i: int, slot: int, equipped: bool = False) -> dict:
    order, rank, stats, skills = planner.gear[i]
    return {
        "id": i, "name": planner.name(i), "category": CATEGORY[planner.items[i][1]], "sub": planner.items[i][2], "order": order, "slot": slot,
        "rank": rank, "stats": stats, "equipped": equipped, "skills": [tuple(s) for s in skills],
    }  # fmt: skip


def make_save() -> tuple[Counter, list[dict], list[dict]]:
    weapons = [i for i, g in planner.gear.items() if g[1] in (9, 10)][:70]
    units = [i for i, g in planner.gear.items() if planner.items[i][1] == "Unit" and g[1] < 8][:30]
    owned = [*weapons, *units, item("Apega Plasma")]
    gear = [piece(i, n, n == 0 or i == item("Apega Plasma")) for n, i in enumerate(owned)]
    stock = Counter(owned)
    stock.update({m: 3 for m in list(planner.sources)[::3]})
    known = [i for i, v in planner.skills.items() if v[0] not in ABSENT]
    arcs = [
        {"category": 14 + n % 3, "sub": n % 2, "skill": known[n * 7 % len(known)], "level": 3 + n % 8, "order": n + 1} for n in range(240)
    ]
    return stock, gear, arcs


def make_hunts(log: HuntLog):
    scotch = next(m for m in server.state.missions if m["name"] == "Scotch Opening")
    for n, (mission, dps, sec) in enumerate([(state.missions[40], 180, 150), (state.missions[41], 220, 200), (scotch, 265, 215), (scotch, 233, 270)]):
        curve = [int(dps * 5)] * (sec // 5)
        you = {"slot": 0, "name": "You", "isLocal": True, "color": "#38BDF8", "totalDamage": sum(curve), "bladeDamage": sum(curve), "gunDamage": 0,
               "sharePct": 100.0, "dps": float(dps), "burstDps": float(dps), "hits": 90, "critRatePct": 20.0, "maxHit": 900}  # fmt: skip
        log.add({
            "missionId": mission["id"], "mission": mission["name"], "rank": TOP_RANK if n == 3 else mission["rank"], "blade": "Short Blade",
            "bladeName": "Knife", "bladeElements": [], "gun": "Sniper", "gunName": "Apega Plasma", "elapsedSec": float(sec), "damage": sum(curve),
            "dps": float(dps), "partyDps": float(dps), "counts": True, "members": [you], "curve": curve,
        })  # fmt: skip


def fighter(slot: int, name: str, damage: int, share: float, hits: int) -> dict:
    return {"slot": slot, "name": name, "isLocal": slot == 0, "color": "#38BDF8", "totalDamage": damage, "bladeDamage": damage * 9 // 10,
            "gunDamage": damage // 10, "poisonDamage": 1200 if slot == 1 else 0, "sharePct": share, "dps": damage / 100, "burstDps": damage / 80, "hits": hits, "critRatePct": 21.0, "maxHit": 1617}  # fmt: skip


FIGHT = {
    "enabled": True, "status": "active", "detail": "", "inCombat": True, "isLastHunt": False, "lastHuntMission": "", "elapsedSec": 100.0,
    "totalDamage": 105000, "otherDamage": 5000, "restDamage": 0, "guest": False, "partyDps": 1050.0, "recentHits": [],
    "members": [fighter(1, "Ciel", 45000, 42.9, 210), fighter(0, "You", 35000, 33.3, 372), fighter(2, "Nana", 20000, 19.0, 120)],
}  # fmt: skip
# The same hunt in the room of another: only your own damage and the total are known
GUEST_FIGHT = {
    **FIGHT, "otherDamage": 0, "restDamage": 70000, "guest": True,
    "members": [fighter(0, "You", 35000, 33.3, 372), *({**fighter(n, name, 0, 0.0, 0), "known": False} for n, name in ((1, "Ciel"), (2, "Nana")))],
}  # fmt: skip
fight = FIGHT
stock, gear, arcs = make_save()
failures = 0


async def give(request):
    i = item((await request.json())["name"])
    stock[i] += 1
    gear.append(piece(i, 500 + len(gear)))
    return server.JSONResponse({})


async def install(request):
    """Puts a skill in the last slot of what is equipped."""
    new = skill((await request.json())["name"])
    for n, g in enumerate(gear):
        if g["equipped"]:
            gear[n] = {**g, "skills": [*g["skills"][:3], (new, 10)]}
    return server.JSONResponse({})


async def find_arc(request):
    body = await request.json()
    arcs.append({"category": 14, "sub": 5, "skill": skill(body["name"]), "level": body["level"], "order": len(arcs) + 1})
    return server.JSONResponse({})


async def report(request):
    """Back in the lobby after a hunt that brought nothing."""
    mission = state.missions_by_id[(await request.json())["mission"]]
    state.report.start(mission, None, (state.stock, state.arcs), list(state.goals.gear), time.monotonic())
    state.report.view = {**state.report.view, "waiting": False}
    state.report.watching = False
    state.config.update(prepTab="mission")
    await state.broadcast()
    return server.JSONResponse({})


async def refuse(request):
    """The next requests to change a setting fail, as when the bridge is busy."""
    global failures
    failures = (await request.json())["times"]
    return server.JSONResponse({})


async def guest(request):
    global fight
    fight = GUEST_FIGHT if (await request.json())["on"] else FIGHT
    return server.JSONResponse({})


async def config(request):
    global failures
    if failures > 0:
        failures -= 1
        return server.JSONResponse({}, status_code=503)
    return await server.api_config(request)


def main():
    server.CONFIG_PATH = FOLDER / "overlay_config.json"
    state.store = server.ConfigStore(server.CONFIG_PATH)
    state.config = {**server.DEFAULT_CONFIG, "welcomed": True, "checkUpdates": False, "dpsEnabled": False}
    state.goals = server.Goals(planner)
    state.hunts = HuntLog(FOLDER / "hunt_history.json")
    state.combat_log.folder = FOLDER
    make_hunts(state.hunts)
    state.game_running, state.detection_source = True, "memory"
    state.active_mission_id = next(m["id"] for m in state.missions if m["name"] == "Scotch Opening")
    state.game_rect = [0, 0, 1920, 1080]
    state.dps.set_enabled = lambda on: None  # never touches the game
    state.dps.snapshot = lambda: fight
    state.reader.read_storage = lambda: (dict(stock), list(gear))
    state.reader.read_arcs = lambda: list(arcs)
    state.poll_once = lambda force_rescan=False: state._poll_planner(True)
    state._read_storage()
    for path, answer in (("/test/give", give), ("/test/install", install), ("/test/arc", find_arc), ("/test/report", report), ("/test/refuse", refuse), ("/test/guest", guest), ("/api/config", config)):
        server.app.router.routes.insert(0, Route(path, answer, methods=["POST"]))
    sys.argv = [sys.argv[0], str(PORT)]
    server.main()


if __name__ == "__main__":
    main()
