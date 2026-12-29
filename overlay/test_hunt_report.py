import json
import sys
import unittest
from collections import Counter
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from build_advisor import BuildAdvisor
from craft_planner import CraftPlanner
from hunt_report import SETTLE_SEC, WAIT_SEC, HuntReport
from test_hunt_log import PollTests as _Poll

planner_data = Path(__file__).resolve().parent.parent / "src" / "data"
planner = CraftPlanner(planner_data / "planner.json")
builds = BuildAdvisor(planner)
ID = {v[0]: k for k, v in planner.items.items()}
SKILL = {v[0]: k for k, v in reversed(planner.skills.items())}
DEXTERITY, CRYSTAL, MANIFER = ID["Symbol of Dexterity"], ID["Aragami Crystal 31"], ID["Mars Manifer"]
GOALS = [DEXTERITY, ID["Marchosias W"], ID["Lykarion W"]]
JACKPOT = {**next(m for m in json.loads((planner_data / "missions.json").read_text(encoding="utf-8")) if m["name"] == "Jackpot")}
KNIFE = {"id": 1, "name": "Knife", "category": 14, "sub": 0, "order": 0, "slot": 1, "rank": 5, "stats": [100, 0, 0, 0, 0, 0, 0],
         "equipped": True, "skills": [(SKILL["Melee ATK"], 10)]}  # fmt: skip


def left(skill, level, sub=0):
    return {"category": 14, "sub": sub, "skill": SKILL[skill], "level": level}


class ReportTests(unittest.TestCase):
    def setUp(self):
        self.report, self.stock, self.arcs, self.now = HuntReport(planner, builds), Counter({ID["Mars Fang"]: 1}), [left("Stamina", 3)], 0.0

    def start(self, mission=JACKPOT, result=None):
        self.report.start(mission, result, (Counter(self.stock), list(self.arcs)), GOALS, self.now)

    def look(self, after=2.0):
        self.now += after
        return self.report.update(Counter(self.stock), [KNIFE], list(self.arcs), "melee", self.now)

    def test_waits_for_the_rewards_and_says_what_they_are_for(self):
        self.start()
        self.assertFalse(self.look())
        self.assertTrue(self.report.view["waiting"] and self.report.view["helps"])
        self.stock.update({CRYSTAL: 1, MANIFER: 2, ID["Pixie Thorn"]: 3})
        self.assertTrue(self.look())
        view = self.report.view
        self.assertEqual([(g["name"], g["n"]) for g in view["gains"]], [("Aragami Crystal 31", 1), ("Mars Manifer", 2)])
        self.assertEqual(view["gains"][0]["ready"]["name"], "Symbol of Dexterity")
        self.assertIsNone(view["gains"][1]["ready"])
        self.assertEqual((view["waiting"], view["materials"]), (False, 6))

    def test_what_you_craft_or_trade_later_is_not_a_reward(self):
        self.start()
        self.stock[CRYSTAL] += 1
        self.look()
        self.stock[ID["Mars Fang"]] -= 1  # traded for another
        self.stock[ID["Mars Tooth"]] += 1
        self.look()
        self.stock[MANIFER] += 1
        self.look()
        self.assertEqual([g["name"] for g in self.report.view["gains"]], ["Aragami Crystal 31"])
        self.assertFalse(self.report.watching)

    def test_stops_when_it_is_quiet(self):
        self.start()
        self.stock[CRYSTAL] += 1
        self.look()
        self.look(SETTLE_SEC + 1)
        self.stock[MANIFER] += 1  # bought much later
        self.assertFalse(self.look())
        self.assertEqual(self.report.view["materials"], 1)

    def test_no_rewards(self):
        self.start({"id": "m-230-scotch-opening", "name": "Scotch Opening", "rank": 12})
        self.assertFalse(self.report.view["helps"])
        self.assertTrue(self.look(WAIT_SEC + 1))
        self.assertEqual((self.report.view["waiting"], self.report.view["gains"]), (False, []))

    def test_new_skills_only_when_they_improve_the_set(self):
        self.start()
        self.arcs += [left("Combo Master", 8), left("Athlete", 9, sub=1), left("Stamina", 1)]
        self.look()
        view = self.report.view
        self.assertEqual([(s["arc"]["name"], s["arc"]["piece"]) for s in view["skills"]], [("Combo Master", "Knife")])
        self.assertEqual(view["arcs"], 3)

    def test_closes_with_the_next_mission_and_not_with_the_one_that_ended(self):
        self.start()
        self.report.follow_mission(True)
        self.assertIsNotNone(self.report.view)
        self.report.follow_mission(False)
        self.report.follow_mission(True)
        self.assertIsNone(self.report.view)


class PollReportTests(_Poll):
    """The same made-up game, now with a storage."""

    def setUp(self):
        super().setUp()
        self.stock = {CRYSTAL: 0, ID["Pixie Thorn"]: 5}
        self.st.reader.read_storage = lambda: ({k: v for k, v in self.stock.items() if v}, [KNIFE])
        self.st.reader.read_arcs = lambda: []
        self.st.goals.gear = {DEXTERITY: None}

    def test_report_from_the_lobby_to_the_next_mission(self):
        self.st.config["prepTab"] = "builds"
        self.poll()
        self.fight()
        self.leave()
        report = self.st.snapshot()["report"]
        self.assertEqual((report["mission"], report["waiting"], self.st.config["prepTab"]), (self.mission["name"], True, "mission"))
        self.assertEqual(report["result"]["counts"], True)
        self.stock[CRYSTAL] = 1
        self.st._stock_read_at = -10.0
        self.poll()
        self.assertEqual(self.st.snapshot()["report"]["gains"][0]["ready"]["name"], "Symbol of Dexterity")
        self.fight(rounds=1)
        self.assertIsNone(self.st.snapshot()["report"])

    def test_no_report_when_the_game_closes(self):
        self.poll()
        self.fight()
        self.pid = None
        self.poll()
        self.assertIsNone(self.st.snapshot()["report"])


# Only the ones written here: the rest already run in test_hunt_log
for _name in [n for n in dir(_Poll) if n.startswith("test_")]:
    setattr(PollReportTests, _name, None)
del _Poll

if __name__ == "__main__":
    unittest.main()
