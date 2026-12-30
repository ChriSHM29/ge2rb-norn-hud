"""
What to do for the gear goals: what can be crafted now, trading materials if needed, and the mission that helps
the most goals, looking at every craft on the way to each one.
"""
from __future__ import annotations

from collections import Counter, defaultdict

from craft_planner import CraftPlanner

MAX_HUNTS = 3  # of the ranks you play, and as many above them


def _lacks(mats: list[dict], stock: Counter) -> dict[int, int]:
    return {m["id"]: m["need"] - stock[m["id"]] for m in mats if stock[m["id"]] < m["need"]}


def _trade_for(planner: CraftPlanner, mats: list[dict], stock: Counter) -> tuple[list[dict], Counter] | None:
    """Trades that complete the materials, and the stock left after them and the craft. None if they are not enough."""
    left = Counter(stock)
    left.subtract({m["id"]: m["need"] for m in mats})  # what the craft itself uses cannot be traded away
    trades = []
    for item in [m["id"] for m in mats]:
        if left[item] >= 0:
            continue
        for t in planner.sources.get(item, {}).get("trades", []):
            times = -(left[item] // t["gives"])
            if all(left[i] >= n * times for i, n in t["cost"]):
                left.subtract({i: n * times for i, n in t["cost"]})
                left[item] += t["gives"] * times
                trades.append({"get": planner.name(item), "cost": [{"id": i, "name": planner.name(i), "n": n * times} for i, n in t["cost"]]})
                break
        else:
            return None
    return trades, left


def craft_now(planner: CraftPlanner, goals: list[int], stock: Counter) -> tuple[list[dict], Counter]:
    """Next crafts that are possible today, all of them together, and the stock after doing them."""
    options, seen = [], set()
    for goal in goals:
        steps = planner.path_to(goal, stock)
        if not steps or steps[0] in seen:
            continue
        seen.add(steps[0])
        for route in planner._routes(steps[0], stock):
            if route["baseOwned"] and (found := _trade_for(planner, route["mats"], stock)):
                options.append((len(found[0]), goal, steps[0], route))
                break
    out, left = [], Counter(stock)
    for _, goal, item, route in sorted(options, key=lambda o: o[0]):
        found = _trade_for(planner, route["mats"], left)
        if found is None or (route["base"] is not None and left[route["base"]] < 1):
            continue  # what is done before took what it needs
        trades, left = found
        if route["base"] is not None:
            left[route["base"]] -= 1
        left[item] += 1
        out.append({"id": item, "name": planner.name(item), "goalId": goal, "goal": planner.name(goal), "price": route["price"], "trades": trades})
    chosen = {o["goalId"] for o in out}
    for o in out:
        spent = {c["id"] for t in o["trades"] for c in t["cost"]}
        o["shared"] = _also_wanted(planner, spent, [g for g in goals if g not in chosen], left)
    return out, left


def _also_wanted(planner: CraftPlanner, spent: set[int], others: list[int], left: Counter) -> list[dict]:
    """What a trade spends that the next craft of another goal could use, when there is not enough left for it."""
    out = []
    for item in sorted(spent):
        for goal in others:
            steps, wanted = planner.path_to(goal, left), 0
            for m in planner._routes(steps[0], left)[0]["mats"] if steps else []:
                if m["id"] == item:
                    wanted += m["need"]
                lack = m["need"] - left[m["id"]]
                if lack > 0:
                    costs = [n * -(-lack // t["gives"]) for t in planner.sources.get(m["id"], {}).get("trades", []) for i, n in t["cost"] if i == item]
                    wanted += min(costs, default=0)
            if wanted > left[item]:
                out.append({"name": planner.name(item), "goal": planner.name(goal)})
    return out


def missing(planner: CraftPlanner, goals: list[int], stock: Counter) -> tuple[dict, dict]:
    """What every craft on the way to the goals lacks, without counting any material twice."""
    left = Counter(stock)
    wanted: dict[int, dict[int, int]] = defaultdict(dict)  # material -> goal -> how many are missing
    last: dict[int, tuple[int, dict[int, int]]] = {}  # goal -> its next craft and all that one lacks
    for goal in goals:
        for k, item in enumerate(planner.path_to(goal, stock)):
            mats = planner._routes(item, stock)[0]["mats"]
            lacks = _lacks(mats, left)
            if k == 0:
                last[goal] = (item, lacks)
            for i, n in lacks.items():
                wanted[i][goal] = wanted[i].get(goal, 0) + n
            for m in mats:
                left[m["id"]] = max(0, left[m["id"]] - m["need"])
    return wanted, last


def next_hunts(planner: CraftPlanner, goals: list[int], stock: Counter, skip: set[str], top_rank: int = 0) -> list[dict]:
    """
    Missions with something for the goals, the most useful first. `stock` is the one after the crafts of craft_now.
    The game does not tell which ones are unlocked, so those above `top_rank`, the highest you have played, go last
    and marked. 0 when it is not known.
    """
    wanted, last = missing(planner, goals, stock)
    found: dict[int, dict[int, int]] = defaultdict(dict)
    for item in wanted:
        for mission, rate in planner.sources.get(item, {}).get("missions", []):
            found[mission][item] = rate
    out = []
    for mission, gives in found.items():
        name, rank, field, mission_id = planner.missions[mission]
        if not mission_id or mission_id in skip:
            continue
        ends = []
        for goal, (item, lacks) in last.items():
            if lacks and all(n == 1 and i in gives for i, n in lacks.items()):
                ends.append({"goal": planner.name(goal), "craft": planner.name(item), "final": item == goal, "rate": min(gives[i] for i in lacks)})
        helped = sorted({g for i in gives for g in wanted[i]}, key=goals.index)
        # How much it is expected to bring, how many goals it serves, and whether it closes a craft
        score = sum(gives.values()) / 100 + 0.5 * len(helped) + sum(e["rate"] for e in ends) / 100
        out.append(
            {
                "missionId": mission_id,
                "name": name,
                "rank": rank,
                "above": bool(top_rank) and rank > top_rank,
                "field": field,
                "goals": [planner.name(g) for g in helped],
                "ends": sorted(ends, key=lambda e: -e["rate"]),
                "gives": [
                    {"name": planner.name(i), "rate": r, "goals": [planner.name(g) for g in wanted[i]]}
                    for i, r in sorted(gives.items(), key=lambda kv: -kv[1])
                ],
                "score": score,
            }
        )
    out.sort(key=lambda h: (-h.pop("score"), h["rank"], h["name"]))
    return [h for h in out if not h["above"]][:MAX_HUNTS] + [h for h in out if h["above"]][:MAX_HUNTS]
