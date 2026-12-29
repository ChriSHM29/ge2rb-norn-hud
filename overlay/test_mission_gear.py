import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from mission_gear import what_to_take

ORDER = ("Blaze", "Freeze", "Spark", "Divine")
ICE = {"weaknesses": ["Freeze"], "resistances": []}
FIRE = {"weaknesses": ["Blaze"], "resistances": ["Freeze"]}


def scythe(name, attack, *elements, equipped=False, sub=5):
    stats = [attack, 0, 0, *(1 if e in elements else 0 for e in ORDER)]
    return {"name": name, "category": 14, "sub": sub, "stats": stats, "equipped": equipped}


def sniper(name, attack, *elements, equipped=False):
    stats = [0, attack, attack, *(4 if e in elements else 3 for e in ORDER)]
    return {"name": name, "category": 15, "sub": 0, "stats": stats, "equipped": equipped}


class WhatToTakeTests(unittest.TestCase):
    def take(self, *gear, targets=(ICE, ICE, FIRE)):
        return what_to_take(list(gear), "Variant Scythe", "Sniper", list(targets))

    def test_much_more_attack_beats_an_element(self):
        blade = self.take(scythe("Strong", 589, equipped=True), scythe("Cold", 387, "Freeze"))["blade"]
        self.assertEqual((blade["best"]["name"], blade["best"]["type"], blade["strongest"], blade["close"]), ("Strong", "slash", True, False))
        self.assertEqual((blade["other"]["name"], blade["other"]["weak"], blade["other"]["resist"]), ("Cold", 2, 1))

    def test_with_similar_attack_the_element_decides(self):
        blade = self.take(scythe("Strong", 400, equipped=True), scythe("Cold", 380, "Freeze"))["blade"]
        self.assertEqual((blade["best"]["name"], blade["worn"]["name"], blade["other"]), ("Cold", "Strong", None))

    def test_says_when_it_is_close(self):
        self.assertTrue(self.take(scythe("Strong", 400), scythe("Cold", 340, "Freeze"))["blade"]["close"])

    def test_a_resisted_element_is_not_offered(self):
        blade = self.take(scythe("Plain", 400), scythe("Cold", 395, "Freeze"), targets=[FIRE])["blade"]
        self.assertEqual((blade["best"]["name"], blade["other"]), ("Plain", None))

    def test_keeps_the_one_you_wear_when_the_other_is_barely_better(self):
        self.assertEqual(self.take(scythe("New", 400), scythe("Mine", 390, equipped=True))["blade"]["best"]["name"], "Mine")

    def test_a_gun_can_fire_other_bullets_when_its_element_is_resisted(self):
        gun = self.take(sniper("Silver", 474), sniper("Ice", 427, "Freeze", equipped=True), targets=[FIRE])["gun"]
        self.assertEqual((gun["best"]["name"], gun["best"]["resist"]), ("Ice", 1))

    def test_too_weak_to_be_an_option(self):
        self.assertIsNone(self.take(scythe("Strong", 589), scythe("Cold", 220, "Freeze"))["blade"]["other"])

    def test_only_the_class_in_use(self):
        out = self.take(scythe("Knife", 900, sub=0), sniper("Rifle", 427, "Blaze"))
        self.assertIsNone(out["blade"])
        self.assertEqual((out["gun"]["best"]["attack"], out["gun"]["best"]["elements"], out["gun"]["best"]["weak"]), (427, ["Blaze"], 1))

    def test_nothing_to_compare(self):
        self.assertIsNone(self.take())
        self.assertIsNone(self.take(scythe("Strong", 589), targets=[]))
        self.assertIsNone(what_to_take([scythe("Knife", 1, sub=0)], "Variant Scythe", "Sniper", [ICE]))


if __name__ == "__main__":
    unittest.main()
