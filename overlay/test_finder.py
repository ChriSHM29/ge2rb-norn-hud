from collections import Counter
import json
from pathlib import Path
import unittest

from craft_planner import CraftPlanner
from finder import MAX_ROWS, Finder, needs

DATA = Path(__file__).resolve().parent.parent / "src" / "data"
planner = CraftPlanner(DATA / "planner.json")
missions = json.loads((DATA / "missions.json").read_text(encoding="utf-8"))
aragami = {a["id"]: a for a in json.loads((DATA / "aragami.json").read_text(encoding="utf-8"))}
finder = Finder(planner, missions, aragami)
ITEM = {v[0]: i for i, v in planner.items.items()}
SKILL = {v[0]: i for i, v in planner.skills.items()}


def gun(name, slot=0, equipped=False, *skills):
    return {"id": ITEM[name], "name": name, "category": 15, "sub": 0, "order": slot, "slot": slot, "rank": 5, "stats": [100, 0, 0, 0, 0, 0, 0],
            "equipped": equipped, "skills": [(SKILL[s], lv) for s, lv in skills]}  # fmt: skip


def left(skill, level, category, sub, order):
    return {"category": category, "sub": sub, "skill": SKILL[skill], "level": level, "order": order}


class FinderTests(unittest.TestCase):
    def find(self, query, stock=None, gear=(), arcs=(), goals=()):
        return finder.find(query, Counter(stock or {}), list(gear), list(arcs), list(goals))

    def test_short_text_finds_nothing(self):
        self.assertEqual(self.find("a "), {})
        self.assertEqual(sum(self.find("zzz")["totals"].values()), 0)

    def test_words_in_any_order(self):
        arcs = [left("Burst: Combo Master", 9, 14, 1, 7), left("Combo Master", 5, 16, 0, 8)]
        self.assertEqual([a["name"] for a in self.find("combo burst", arcs=arcs)["arcs"]], ["Burst: Combo Master"])

    def test_words_match_from_their_start(self):
        self.assertIn("Mars Eye", [m["name"] for m in self.find("mar ey")["materials"]])
        self.assertEqual(self.find("annibal")["totals"]["missions"], 0)

    def test_groups_with_only_longer_words_are_set_apart(self):
        found = self.find("mars")
        self.assertEqual((found["partial"], bool(found["craft"])), (["craft"], True))  # Antiwear Marsh Top
        self.assertEqual(self.find("marsh")["partial"], [])
        self.assertEqual(self.find("hannib")["partial"], [])  # nothing has it whole: all is shown

    def test_god_arcs_say_where_they_are_and_those_you_can_use_go_first(self):
        arcs = [left("Combo Master", 9, 14, 1, 7), left("Combo Master", 5, 15, 0, 8), left("Medic", 5, 15, 0, 9)]
        rows = self.find("combo", gear=[gun("Apega", 1, True)], arcs=arcs)["arcs"]
        self.assertEqual([(a["list"], a["place"], a["placeTotal"], a["worn"]) for a in rows], [("Gun", 2, 2, "Apega"), ("Melee Weapon", 1, 1, "")])
        self.assertEqual(rows[0]["id"], SKILL["Combo Master"])  # to open it in SKILLS

    def test_a_compound_skill_is_found_by_what_it_contains(self):
        found = self.find("athlete", arcs=[left("Strategic Blow", 8, 16, 0, 1), left("Athlete", 2, 16, 0, 2)])["arcs"]
        self.assertEqual([a["name"] for a in found], ["Athlete", "Strategic Blow"])

    def test_gear_by_name_class_or_skill(self):
        gear = [gun("Apega", 1), gun("Apega Silver", 2, True, ("Combo Master", 10))]
        self.assertEqual([g["why"] for g in self.find("apega", gear=gear)["gear"]], ["Sniper, 2 of your 2", "Sniper, 1 of your 2"])
        self.assertEqual(len(self.find("sniper", gear=gear)["gear"]), 2)
        self.assertEqual([(g["name"], g["why"]) for g in self.find("combo", gear=gear)["gear"]], [("Apega Silver", "Combo Master Lv10")])

    def test_a_skill_you_do_not_have_is_still_found(self):
        self.assertIn("Medic", [s["name"] for s in self.find("medic")["skills"]])
        self.assertEqual(self.find("medic", arcs=[left("Medic", 5, 15, 0, 9)])["skills"], [])

    def test_materials_your_goals_lack_go_first(self):
        goal, eye, ruby = ITEM["Marchosias W"], ITEM["Mars Eye"], ITEM["Mars Ruby"]
        out = self.find("mars", stock={ruby: 1}, goals=[goal])
        first = out["materials"][0]
        self.assertTrue(first["need"] > first["have"] and first["goals"] == ["Marchosias W"])
        row = next(m for m in out["materials"] if m["id"] == eye)
        self.assertEqual(row["need"], needs(planner, [goal], Counter())[eye][goal])
        self.assertTrue(row["missions"] and row["other"])
        self.assertEqual(out["materialsYours"], 1)

    def test_a_goal_on_the_way_to_another_does_not_ask_twice(self):
        last = ITEM["Marchosias W"]
        path = planner.path_to(last, Counter())
        self.assertGreater(len(path), 1)
        self.assertEqual(needs(planner, [last, path[0]], Counter()), needs(planner, [last], Counter()))

    def test_crafts_from_your_gear_go_first(self):
        out = self.find("apega", stock={ITEM["Apega Plasma"]: 1})["craft"]
        self.assertEqual((out[0]["note"], out[0]["name"]), ("From your Apega Plasma", "Apega Solar"))
        self.assertNotIn("Apega Plasma", [c["name"] for c in out])
        self.assertIn("a later version", out[-1]["note"])

    def test_the_total_counts_what_does_not_fit(self):
        out = self.find("scythe")
        self.assertEqual(len(out["craft"]), MAX_ROWS)
        self.assertGreater(out["totals"]["craft"], MAX_ROWS)

    def test_missions_by_name_and_by_aragami(self):
        out = self.find("hannibal")
        self.assertGreater(out["totals"]["missions"], 7)  # it used to stop there
        self.assertIn("Hannibal", out["missions"][0]["who"])
        self.assertEqual(self.find("scotch opening")["missions"][0]["name"], "Scotch Opening")


if __name__ == "__main__":
    unittest.main()
