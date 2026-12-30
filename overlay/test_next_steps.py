import json
import sys
import unittest
from collections import Counter
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from craft_planner import CraftPlanner
from goals import Goals
from next_steps import craft_now, next_hunts

planner = CraftPlanner(Path(__file__).resolve().parent.parent / "src" / "data" / "planner.json")
ID = {v[0]: k for k, v in planner.items.items()}
NABERIUS, MARCHOSIAS, LYKARION, LOUP = ID["Naberius"], ID["Marchosias W"], ID["Lykarion W"], ID["Loup-garou"]
DEXTERITY = ID["Symbol of Dexterity"]


def mats(item):
    return Counter({i: n for i, n in planner.recipes[item][0]["mats"]})


class CraftNowTests(unittest.TestCase):
    def without(self, item, *lost, **extra):
        stock = mats(item)
        for name in lost:
            stock[ID[name]] = 0
        return stock + Counter({ID[k.replace("_", " ")]: n for k, n in extra.items()})

    def test_with_every_material(self):
        now, after = craft_now(planner, [MARCHOSIAS], mats(NABERIUS))
        self.assertEqual([(n["name"], n["goal"], n["trades"]) for n in now], [("Naberius", "Marchosias W", [])])
        self.assertEqual((after[NABERIUS], sum(after.values())), (1, 1))

    def test_trades_what_is_missing(self):
        stock = self.without(NABERIUS, "Mars Tooth") + Counter({ID["Mars Fang"]: 1})
        now, _ = craft_now(planner, [MARCHOSIAS], stock)
        self.assertEqual([(t["get"], [(c["name"], c["n"]) for c in t["cost"]]) for t in now[0]["trades"]], [("Mars Tooth", [("Mars Fang", 1)])])
        self.assertEqual(craft_now(planner, [MARCHOSIAS], self.without(NABERIUS, "Mars Tooth"))[0], [])

    def test_does_not_promise_the_same_material_twice(self):
        both = mats(NABERIUS) + mats(LOUP)
        self.assertEqual(len(craft_now(planner, [MARCHOSIAS, LYKARION], both)[0]), 2)
        self.assertEqual(len(craft_now(planner, [MARCHOSIAS, LYKARION], mats(NABERIUS) | mats(LOUP))[0]), 1)

    def test_says_when_another_goal_could_use_what_it_spends(self):
        stock = self.without(NABERIUS, "Mars Eye") + Counter({ID["Silver A-Ticket"]: 1})
        now, _ = craft_now(planner, [MARCHOSIAS, LYKARION], stock)
        self.assertEqual(now[0]["shared"], [{"name": "Silver A-Ticket", "goal": "Lykarion W"}])
        self.assertEqual(craft_now(planner, [MARCHOSIAS], stock)[0][0]["shared"], [])

    def test_nothing_for_a_piece_you_own(self):
        self.assertEqual(craft_now(planner, [NABERIUS], Counter({NABERIUS: 1}) + mats(NABERIUS))[0], [])


class NextHuntTests(unittest.TestCase):
    goals = [MARCHOSIAS, LYKARION, DEXTERITY]

    def test_the_mission_that_ends_a_goal_and_helps_others_goes_first(self):
        first = next_hunts(planner, self.goals, Counter(), set())[0]
        self.assertEqual((first["name"], sorted(first["goals"])), ("Jackpot", ["Lykarion W", "Marchosias W", "Symbol of Dexterity"]))
        self.assertEqual((first["ends"][0]["goal"], first["ends"][0]["rate"], first["ends"][0]["final"]), ("Symbol of Dexterity", 100, True))

    def test_skipped_missions_give_way_to_the_next(self):
        names = [h["name"] for h in next_hunts(planner, self.goals, Counter(), set())]
        skip = {h["missionId"] for h in next_hunts(planner, self.goals, Counter(), set())}
        self.assertFalse(set(names) & {h["name"] for h in next_hunts(planner, self.goals, Counter(), skip)})

    def test_nothing_to_hunt_when_nothing_is_missing(self):
        self.assertEqual(next_hunts(planner, [DEXTERITY], mats(DEXTERITY), set()), [])
        self.assertEqual(next_hunts(planner, [], Counter(), set()), [])

    def test_hunts_above_the_ranks_you_play_go_last_and_marked(self):
        free = next_hunts(planner, self.goals, Counter(), set())
        self.assertFalse(any(h["above"] for h in free))  # unknown rank: no limit
        top = max(h["rank"] for h in free) - 1
        hunts = next_hunts(planner, self.goals, Counter(), set(), top)
        near, far = [h for h in hunts if not h["above"]], [h for h in hunts if h["above"]]
        self.assertTrue(near and far)
        self.assertEqual(hunts, near + far)
        self.assertTrue(all(h["rank"] <= top for h in near) and all(h["rank"] > top for h in far))


class GoalsTests(unittest.TestCase):
    def test_skip_is_saved_and_can_be_undone(self):
        goals = Goals(planner, {"skip": ["m-1", 7], "gear": [{"id": DEXTERITY}]})
        goals.mark("skip", ["m-2", 9], True)
        self.assertEqual(json.loads(json.dumps(goals.dump()))["skip"], ["m-1", "m-2"])
        goals.mark("skip", ["m-1", "m-2"], False)
        self.assertEqual((goals.skip, list(goals.gear)), ([], [DEXTERITY]))

    def test_view_has_no_advice_with_old_amounts(self):
        goals = Goals(planner, {"gear": [{"id": DEXTERITY}]})
        self.assertEqual([goals.view(Counter(), [], False)[k] for k in ("now", "hunts")], [[], []])
        self.assertTrue(goals.view(Counter(), [], True)["hunts"])


if __name__ == "__main__":
    unittest.main()
