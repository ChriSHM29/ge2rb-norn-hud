import copy
import json
import re
import sys
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
sys.path[:0] = [str(ROOT / "overlay"), str(ROOT / "scripts")]
import apply_corrections as fix
import tactical_advisor as ta
from ge2rb_reader import Ge2rbTelemetryReader


def load(name):
    return json.loads((ROOT / "src" / "data" / name).read_text(encoding="utf-8"))


ARAGAMI = {a["id"]: a for a in load("aragami.json")}
ARTS = {b["id"]: b for b in load("bloodArts.json")}
MISSIONS = load("missions.json")
ADVICE = load("bloodArtAdvice.json")
NOT_IN_THE_GAME = {"hera", "poseidon", "zeus"}  # of other games of the series


def bonds(*labels, broken=()):
    return [{"label": x, "broken": x in broken} for x in labels]


def art(blade, *ids, **kw):
    r = ta.pick_blood_art(ADVICE, ARTS, blade, [ARAGAMI[i] for i in ids], **kw)
    return r["art"]["name"]


class DataTests(unittest.TestCase):
    def test_corrections_are_applied(self):
        """Fails if the dataset was rebuilt without running scripts/apply_corrections.py and apply_game_defences.py afterwards."""
        arts, missions = copy.deepcopy(list(ARTS.values())), copy.deepcopy(MISSIONS)
        fix.fix_blood_arts(arts)
        fix.fix_missions(missions)
        self.assertEqual(arts, list(ARTS.values()))
        self.assertEqual(missions, MISSIONS)
        self.assertEqual({i for i, a in ARAGAMI.items() if not a["families"]}, NOT_IN_THE_GAME)

    def test_a_family_belongs_to_one_record(self):
        families = [f for a in ARAGAMI.values() for f in a["families"]]
        self.assertEqual(len(families), len(set(families)))
        self.assertEqual(ARAGAMI["fallen-zygote-freeze"]["families"], {"23": "Fallen Zygote"})

    def test_the_number_tells_apart_those_with_the_same_name(self):
        reader = Ge2rbTelemetryReader(MISSIONS, list(ARAGAMI.values()), Path("none"))
        self.assertEqual(reader._match_aragami("Fallen Zygote", {"fallen-zygote-blaze"}, 23)["id"], "fallen-zygote-freeze")
        self.assertEqual(reader._match_aragami("Fallen Kongou", set(), 23)["id"], "fallen-kongou")  # another name: not that one
        self.assertEqual(reader._match_aragami("Fallen Zygote", {"fallen-zygote-spark"}, 0)["id"], "fallen-zygote-spark")
        self.assertEqual(reader._match_aragami("Buster Arc Soldier", set(), 63)["id"], "god-arc-soldier")

    def test_no_element_is_both_weak_and_resisted(self):
        self.assertEqual([a["name"] for a in ARAGAMI.values() if set(a["weaknesses"]) & set(a["resistances"])], [])

    def test_known_elements(self):
        self.assertEqual(ARAGAMI["demiurge"]["weaknesses"], ["Blaze", "Spark"])
        self.assertEqual(ARAGAMI["fallen-kongou"]["resistances"], ["Freeze"])
        self.assertEqual((ARAGAMI["ravana"]["weaknesses"], ARAGAMI["ravana"]["resistances"]), (["Freeze"], ["Blaze"]))
        self.assertEqual(ARAGAMI["dyaus-pita"]["attackElements"], ["Divine"])

    def test_tables(self):
        for a in ARAGAMI.values():
            self.assertTrue(a["hitzoneStates"], a["name"])
            names = [s["state"] for s in a["hitzoneStates"]]
            self.assertEqual(len(names), len(set(names)), a["name"])
            for st in a["hitzoneStates"]:
                self.assertEqual([p["part"] for p in st["parts"]], [p["part"] for p in a["hitzoneStates"][0]["parts"]], a["name"])
                for p in st["parts"]:
                    if a["id"] in NOT_IN_THE_GAME:
                        continue
                    for k in fix.KEYS[:5]:
                        self.assertTrue(0 <= p[k] <= 100, (a["name"], p))
                    self.assertTrue(len(p["elements"]) == 4 and set(p["elements"]) <= {0, 1, 2, 3, 4}, (a["name"], p))

    def test_weak_types_are_the_ones_that_do_the_most_damage(self):
        for a in ARAGAMI.values():
            if a["hitzoneStates"]:
                self.assertEqual((a["physicalWeaknesses"], a["weakpoints"]), fix.weak_summary(a["hitzoneStates"]), a["name"])


class HitGuideTests(unittest.TestCase):
    def test_never_shows_a_type_the_blade_cannot_deal(self):
        for a in ARAGAMI.values():
            for blade, prof in ta.BLADE_PROFILES.items():
                can = {ta.TYPE_LABEL[t] for t in prof["types"]}
                g = ta.compute_weapon_hit_guide(a, blade, "Sniper")
                self.assertLessEqual({h["type"] for h in g["bladeHits"]}, can, (a["name"], blade))
                self.assertTrue(g["bladeHits"] or g["note"], (a["name"], blade))

    def test_says_so_when_there_is_no_data_for_the_blade(self):
        unknown = {**ARAGAMI["marduk"], "hitzoneStates": [], "weakpoints": [{"part": "Head", "types": ["Crush", "Pierce"]}]}
        g = ta.compute_weapon_hit_guide(unknown, "Long Blade", "Sniper")
        self.assertEqual((g["bladeHits"], g["note"]), ([], "Head is weak to Crush and Pierce; no data for your blade"))

    def test_the_element_of_the_equipped_blade_counts(self):
        def hammer(*stats):
            return ta.compute_weapon_hit_guide(ARAGAMI["fallen-kongou"], "Boost Hammer", "Sniper", blade_stats=list(stats))["bladeHits"][0]["dmgPct"]

        plain = hammer(0, 390, 0, 0, 0, 0, 0)
        self.assertEqual(hammer(0, 390, 0, 0, 1, 0, 0), round(plain * 0.2))

    def test_blades_do_nothing_to_nyx_alpha(self):
        g = ta.compute_weapon_hit_guide(ARAGAMI["nyx-alpha"], "Long Blade", "Sniper")
        self.assertEqual((g["bladeHits"], g["bladeAvoid"], g["note"]), ([], [], "Blades do nothing to it: use the gun"))
        self.assertTrue(g["gunHits"])

    def test_a_broken_part_only_changes_its_own_numbers(self):
        labels = ("Head", "Scales", "Gauntlet")

        def spear(*broken):
            g = ta.compute_weapon_hit_guide(ARAGAMI["hannibal"], "Charge Spear", "Sniper", bonds=bonds(*labels, broken=broken))
            return g["stateUsed"], {h["part"]: h["dmgPct"] for h in g["bladeHits"]}

        self.assertEqual(spear(), ("Normal", {"Scale": 80, "Head": 60, "Right Arm": 60}))
        self.assertEqual(spear("Head"), ("Unbound", {"Head": 90, "Scale": 80, "Right Arm": 60}))

    def test_every_bond_finds_its_part(self):
        for a in ARAGAMI.values():
            if len(a["hitzoneStates"]) < 2 or not a["breakableParts"] or a["id"] == "arius-nova":  # in no mission; its bonds are unknown
                continue
            table = a["hitzoneStates"][0]
            parts = {ta.bare_part(p["part"]) for p in table["parts"] if "(Unbound)" in p["part"]}
            found = set()
            for b in a["breakableParts"]:
                hit = ta.broken_parts(table, bonds(*a["breakableParts"], broken=[b]))
                if a["id"] != "magna-gawain":  # the wiki's "Pair Arms" is not a name the game shows
                    self.assertTrue(hit, (a["name"], b))
                found |= hit
            if a["id"] != "magna-gawain":
                self.assertEqual(found, parts, a["name"])

    def test_real_hunt_with_a_ravana(self):
        """Part names and order of breaks as the game gave them in The Golden Axe."""
        broken, seen = [], []
        for part in (None, "Head", "Front Leg", "Torso"):
            broken += [part] if part else []
            g = ta.compute_weapon_hit_guide(
                ARAGAMI["ravana"], "Boost Hammer", "Sniper", bonds=bonds("Head", "Front Leg", "Torso", broken=broken)
            )
            seen.append([(h["part"], h["dmgPct"]) for h in g["bladeHits"]])
        self.assertEqual(seen[0], [("Head", 80)])
        self.assertEqual(seen[1], [("Head", 85)])
        self.assertEqual(seen[2], [("Head", 85), ("Front Legs", 60)])
        self.assertEqual(seen[3], [("Head", 85), ("Front Legs", 60), ("Torso", 50)])

    def test_unknown_bond_keeps_the_intact_numbers(self):
        table = ARAGAMI["hannibal"]["hitzoneStates"][0]
        self.assertEqual(ta.broken_parts(table, bonds("Head", "Whatever", "Gauntlet", "Scales", broken=["Whatever"])), set())

    def test_uses_the_types_of_the_equipped_blade(self):
        g = ta.compute_weapon_hit_guide(ARAGAMI["ravana"], "Long Blade", "Sniper", blade_types=["Crush"])
        self.assertEqual({h["type"] for h in g["bladeHits"]}, {"Crush"})


class BloodArtTests(unittest.TestCase):
    def test_rules_are_complete(self):
        self.assertEqual(set(ADVICE["blades"]), set(ta.BLADE_PROFILES))
        self.assertLessEqual({*ADVICE["flying"], *ADVICE["tall"]}, set(ARAGAMI))
        for blade, rules in ADVICE["blades"].items():
            self.assertEqual(rules[-1]["when"], {}, blade)
            for r in rules:
                for key in ("art", "until"):
                    if key in r:
                        self.assertEqual(ARTS[r[key]]["weapon"], blade)
                # one you have to unlock first always comes with one you can use meanwhile
                self.assertEqual("until" in r, ARTS[r["art"]]["ranks"][0]["rank"] != "I", r["art"])

    def test_every_mission_gets_one_for_every_blade(self):
        for m in MISSIONS:
            targets = [ARAGAMI[i] for i in m["targetIds"] if i in ARAGAMI]
            for blade in ta.BLADE_PROFILES if targets else ():
                r = ta.pick_blood_art(ADVICE, ARTS, blade, targets, is_survival=m["isSurvival"])
                self.assertEqual(r["art"]["weapon"], blade)
                self.assertNotRegex(r["reason"], r"[{}]")

    def test_choices(self):
        self.assertEqual(art("Short Blade", "sariel"), "Hummingbird Dance")
        self.assertEqual(art("Boost Hammer", "ravana", is_survival=True), "Angel Beat")
        self.assertEqual(art("Buster Blade", "ouroboros"), "CC Divider")
        self.assertEqual(art("Long Blade", "ogretail", "dreadpike", "cocoon-maiden"), "Sonic Caliber")
        self.assertEqual(art("Variant Scythe", "vajra", blade_elements=[ARAGAMI["vajra"]["resistances"][0]]), "Will-o'-the-Wisp Cutter")

    def test_the_largest_enemy_decides(self):
        self.assertEqual(ta.get_flagship_target([ARAGAMI["sekhmet"], ARAGAMI["quadriga"]])["id"], "quadriga")

    def test_a_fragile_enemy_does_not_decide_over_one_its_size(self):
        self.assertEqual(ta.get_flagship_target([ARAGAMI["golden-gboro-gboro"], ARAGAMI["ravana"]])["id"], "ravana")
        self.assertEqual(ta.get_flagship_target([ARAGAMI["ogretail"], ARAGAMI["golden-gboro-gboro"]])["id"], "golden-gboro-gboro")

    def test_only_healing_blood_arts_say_they_heal(self):
        for rules in ADVICE["blades"].values():
            for r in rules:
                heals = bool(re.search(r"\brecovers?\b[^.]*\bHP\b", r["why"])) and "not recover HP" not in r["why"]
                self.assertEqual(heals, r["art"] in ("short-blade-raider-stab", "long-blade-vampiric-blade", "variant-scythe-harvest-fang"), r["art"])

    def test_says_the_rank_it_starts_at(self):
        r = ta.pick_blood_art(ADVICE, ARTS, "Boost Hammer", [ARAGAMI["ravana"]], is_survival=True)
        self.assertEqual(r["unlock"], "Starts at rank III. Until then: Demon Swing")


if __name__ == "__main__":
    unittest.main()
