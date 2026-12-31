import json
import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from damage import BLADE, SHOT, blade_pct, element_pct, gun_pct, multiplier
from mission_gear import what_to_take

DATA = Path(__file__).resolve().parent.parent / "src" / "data"
ARAGAMI = {a["id"]: a for a in json.loads((DATA / "aragami.json").read_text(encoding="utf-8"))}
ORDER = ("Blaze", "Freeze", "Spark", "Divine")


def target(name, slash, *grades, size="Large", gun=50):
    """Two parts that take the same, so what a hit deals is easy to work out."""
    part = {"part": "Head", "bladeSunder": slash, "bladeCrush": slash, "bladePierce": slash, "gunCrush": gun, "gunPierce": gun, "elements": list(grades)}
    weak = [e for e, g in zip(ORDER, grades) if g <= 1]
    resist = [e for e, g in zip(ORDER, grades) if g >= 3]
    return {"name": name, "size": size, "weaknesses": weak, "resistances": resist, "hitzoneStates": [{"state": "Normal", "parts": [part, part]}]}


ICE = target("Ice", 50, 2, 0, 2, 2)
FIRE = target("Fire", 50, 0, 4, 2, 2)


def scythe(name, attack, *elements, equipped=False, sub=5, level=1):
    stats = [attack, 0, 0, *(level if e in elements else 0 for e in ORDER)]
    return {"name": name, "category": 14, "sub": sub, "stats": stats, "equipped": equipped}


def sniper(name, attack, *elements, equipped=False):
    stats = [0, attack, attack, *(4 if e in elements else 3 for e in ORDER)]
    return {"name": name, "category": 15, "sub": 0, "stats": stats, "equipped": equipped}


class DamageTests(unittest.TestCase):
    def test_multipliers_of_the_game(self):
        self.assertEqual([multiplier(1, g, BLADE) for g in range(5)], [150, 125, 100, 80, 20])
        self.assertEqual([multiplier(4, g, BLADE) for g in range(5)], [225, 200, 100, 80, 20])
        self.assertEqual([multiplier(4, g, SHOT) for g in range(5)], [200, 150, 100, 80, 20])

    def test_real_hits(self):
        """Attack and damage of hits recorded in the game, with the part they hit."""

        def dealt(aragami, part, attack, state=0):
            row = next(p for p in ARAGAMI[aragami]["hitzoneStates"][state]["parts"] if p["part"].startswith(part))
            physical = sum(round(v * row[k] / 100) for v, k in zip(attack, ("bladeSunder", "bladeCrush", "bladePierce")))
            return int(physical * element_pct(attack[3:], row, BLADE) / 100)

        self.assertEqual(dealt("fallen-zygote-freeze", "Body", [0, 983, 0, 0, 1, 0, 0]), 472)
        self.assertEqual(dealt("fallen-zygote-freeze", "Body", [0, 661, 0, 0, 0, 0, 0]), 397)
        self.assertEqual(dealt("fallen-zygote-blaze", "Body", [730, 0, 0, 0, 1, 0, 0]), 766)

    def test_two_kinds_of_damage_and_two_elements(self):
        part = {"bladeSunder": 100, "bladeCrush": 0, "bladePierce": 50, "elements": [0, 4, 2, 2]}
        self.assertEqual(blade_pct([100, 0, 100, 0, 0, 0, 0], part), 75)
        self.assertEqual(blade_pct([100, 0, 100, 1, 1, 0, 0], part), 112.5)

    def test_a_gun_uses_its_best_bullet(self):
        part = {"gunCrush": 20, "gunPierce": 60, "elements": [4, 1, 2, 2]}
        self.assertEqual(gun_pct([0, 400, 400, 4, 3, 3, 3], part), 75)

    def test_an_element_nobody_measured_changes_nothing(self):
        self.assertEqual(blade_pct([100, 0, 0, 1, 0, 0, 0], {"bladeSunder": 50}), 50)


class WhatToTakeTests(unittest.TestCase):
    def take(self, *gear, targets=(ICE,)):
        return what_to_take(list(gear), "Variant Scythe", "Sniper", list(targets))

    def test_an_element_can_beat_more_attack(self):
        blade = self.take(scythe("Strong", 589, equipped=True), scythe("Cold", 450, "Freeze"))["blade"]
        self.assertEqual((blade["best"]["name"], blade["best"]["damage"]), ("Cold", 338))
        self.assertEqual((blade["worn"]["name"], blade["worn"]["damage"]), ("Strong", 294))

    def test_a_strongly_resisted_element_is_a_trap(self):
        blade = self.take(scythe("Cold", 500, "Freeze"), scythe("Plain", 200), targets=[FIRE])["blade"]
        self.assertEqual((blade["best"]["name"], blade["trap"]["name"], blade["trap"]["damage"]), ("Plain", "Cold", 50))

    def test_one_it_hardly_hurts_weighs_more(self):
        blade = self.take(scythe("Cold", 500, "Freeze"), scythe("Plain", 400), targets=[ICE, FIRE])["blade"]
        self.assertEqual(blade["best"]["name"], "Plain")

    def test_small_ones_only_count_alone(self):
        small = {**FIRE, "size": "Small"}
        gear = scythe("Cold", 500, "Freeze"), scythe("Plain", 400)
        self.assertEqual(self.take(*gear, targets=[ICE, small])["blade"]["best"]["name"], "Cold")
        self.assertEqual(self.take(*gear, targets=[small])["blade"]["best"]["name"], "Plain")

    def test_keeps_the_one_you_wear_when_the_other_is_barely_better(self):
        blade = self.take(scythe("New", 400), scythe("Mine", 390, equipped=True))["blade"]
        self.assertEqual((blade["best"]["name"], blade["worn"], blade["near"]["name"]), ("Mine", None, "New"))

    def test_a_gun_can_fire_other_bullets_when_its_element_is_resisted(self):
        gun = self.take(sniper("Silver", 474), sniper("Ice", 427, "Freeze", equipped=True), targets=[FIRE])["gun"]
        self.assertEqual((gun["best"]["name"], gun["worn"]["damage"]), ("Silver", 320))

    def test_blades_that_do_nothing(self):
        out = self.take(scythe("Strong", 589), sniper("Rifle", 427), targets=[target("Shell", 0, 0, 0, 0, 0)])
        self.assertEqual((out["blade"], out["gun"]["best"]["name"], out["immune"]), (None, "Rifle", ["Shell"]))
        self.assertEqual(what_to_take([sniper("Rifle", 427)], "Variant Scythe", "Sniper", [ARAGAMI["nyx-alpha"]])["immune"], ["Nyx Alpha"])

    def test_only_the_class_in_use(self):
        out = self.take(scythe("Knife", 900, sub=0), sniper("Rifle", 427, "Freeze"))
        self.assertIsNone(out["blade"])
        self.assertEqual((out["gun"]["best"]["attack"], out["gun"]["best"]["elements"], out["gun"]["best"]["weak"]), (427, ["Freeze"], 1))

    def test_nothing_to_compare(self):
        self.assertIsNone(self.take())
        self.assertIsNone(self.take(scythe("Strong", 589), targets=[]))
        self.assertIsNone(self.take(scythe("Strong", 589), targets=[{**ICE, "hitzoneStates": []}]))
        self.assertIsNone(what_to_take([scythe("Knife", 1, sub=0)], "Variant Scythe", "Sniper", [ICE]))

    def test_the_hammers_of_the_fallen_kongou(self):
        """The case that showed the element had to count: a Freeze hammer against one that resists it a lot."""
        hammers = [scythe("Gaboon", 0, sub=3), scythe("Fire", 0, sub=3)]
        hammers[0]["stats"], hammers[1]["stats"] = [0, 390, 0, 0, 1, 0, 0], [0, 200, 0, 0, 0, 0, 0]
        blade = what_to_take(hammers, "Boost Hammer", "Sniper", [ARAGAMI["fallen-kongou"]])["blade"]
        self.assertEqual((blade["best"]["name"], blade["trap"]["name"]), ("Fire", "Gaboon"))


if __name__ == "__main__":
    unittest.main()
