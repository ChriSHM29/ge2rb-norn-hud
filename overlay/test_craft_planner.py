import json
import struct
import sys
import unittest
from collections import Counter
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import ge2rb_reader as gr
from build_advisor import BUILDS, CLASS_SKILLS, BuildAdvisor
from craft_planner import CraftPlanner
from gear_art import FOCUS, GearArt

planner = CraftPlanner(Path(__file__).resolve().parent.parent / "src" / "data" / "planner.json")
ID = {(v[0], v[1]): k for k, v in planner.items.items()}
SKY, SUN = ID["Sky Jaw", "Blade"], ID["Sunlight Jaw", "Blade"]


def mats(item_id, route=0):
    return Counter({i: n for i, n in planner.recipes[item_id][route]["mats"]})


class PlannerTests(unittest.TestCase):
    def test_known_recipe(self):
        have = {planner.name(i): n for i, n in mats(SKY).items()}
        self.assertEqual(have, {"Pazuzu Wing": 2, "Pazuzu Helm": 2, "Pazuzu Talon": 1, "Pazuzu Fang": 1, "Pazuzu Ambrosia": 1})

    def test_checks_materials_and_lists_missions_for_the_rest(self):
        plan = planner.plan(SKY, Counter({ID["Pazuzu Wing", "Material"]: 3}))
        self.assertFalse(plan["ready"])
        self.assertEqual([m["name"] for m in plan["materials"] if m["done"]], ["Pazuzu Wing"])
        given = {g["name"] for m in plan["missions"] for g in m["gives"]}
        self.assertEqual(given, {"Pazuzu Helm", "Pazuzu Talon", "Pazuzu Fang", "Pazuzu Ambrosia"})

    def test_ready_only_with_every_material(self):
        stock = mats(SKY)
        self.assertTrue(planner.plan(SKY, stock)["ready"])
        self.assertEqual(planner.plan(SKY, stock)["missions"], [])
        self.assertFalse(planner.plan(SKY, stock, synced=False)["ready"])
        stock[ID["Pazuzu Fang", "Material"]] = 0
        self.assertFalse(planner.plan(SKY, stock)["ready"])

    def test_upgrade_needs_the_base_weapon(self):
        stock = mats(SUN)
        plan = planner.plan(SUN, stock)
        self.assertEqual((plan["ready"], plan["base"]["name"], plan["base"]["owned"]), (False, "Sky Jaw", False))
        stock[SKY] = 1
        self.assertTrue(planner.plan(SUN, stock)["ready"])

    def test_every_recipe_can_be_planned_and_has_a_source(self):
        without = set()
        for item in planner.recipes:
            plan = planner.plan(item, Counter())
            for m in plan["materials"]:
                src = planner.sources.get(m["id"], {})
                if not src:
                    without.add(m["name"])
        self.assertEqual(without, {"Santa's Papers", "Reindeer Papers"})

    def test_search(self):
        self.assertEqual(planner.search("sky jaw", Counter())[0]["name"], "Sky Jaw")
        self.assertEqual(planner.search("s", Counter()), [])
        self.assertTrue(all(h["kind"] in ("Sniper", "Assault", "Blast", "Shotgun") for h in planner.search("", Counter(), "Gun")))


    def test_tells_when_you_own_it_or_its_upgrade(self):
        self.assertEqual(planner.plan(SKY, Counter({SKY: 2}))["owned"], 2)
        self.assertEqual(planner.plan(SKY, Counter({SUN: 1}))["ownedUpgrade"], "Sunlight Jaw")
        self.assertIsNone(planner.plan(SUN, Counter({SKY: 1}))["ownedUpgrade"])


SKILL = {v[0]: k for k, v in reversed(planner.skills.items())}


_slots = iter(range(10_000))


def arc(name, category, *skills, sub=0, order=0, rank=5, stats=(100, 0, 0, 0, 0, 0, 0)):
    return {"id": 1, "name": name, "category": category, "sub": sub, "order": order, "slot": next(_slots), "rank": rank,
            "stats": list(stats), "equipped": False, "skills": [(SKILL[s], lv) for s, lv in skills]}  # fmt: skip


class SkillTests(unittest.TestCase):
    gear = [
        arc("Plain", 14, ("Trigger Happy", 5)),
        arc("Bundle", 15, ("Bombardier", 10), ("HP", 2)),
        arc("Drawback", 14, ("Battle Cry", 5)),
        arc("Pieces", 14, ("Athlete", 3), ("Steps Master", 4)),
    ]

    def names(self, *wanted, **kw):
        rows = planner.skill_search(self.gear, [SKILL[w] for w in wanted], **kw)["gear"]
        return [(r["name"], r["has"]) for r in rows]

    def test_finds_a_skill_alone_or_inside_a_bundle(self):
        self.assertEqual(self.names("Trigger Happy"), [("Plain", 1), ("Bundle", 1)])
        self.assertEqual(self.names("Trigger Happy", kind="Blade"), [("Plain", 1)])

    def test_gear_with_every_wanted_skill_goes_first(self):
        self.assertEqual(self.names("HP", "Trigger Happy"), [("Bundle", 2), ("Plain", 1)])

    def test_a_drawback_does_not_count(self):
        self.assertEqual(self.names("Muted"), [])
        self.assertEqual(self.names("Oracle"), [("Drawback", 1)])

    def test_a_bundle_matches_when_its_parts_are_there(self):
        self.assertEqual(self.names("Fleet Foot"), [("Pieces", 1)])

    def test_text_search_reaches_inside_bundles(self):
        found = planner.skill_search(self.gear, [], "trigger")["skills"]
        self.assertEqual([(s["name"], s["bundle"], s["count"]) for s in found], [("Trigger Happy", False, 2), ("Bombardier", True, 1)])
        self.assertEqual(found[0]["on"], {"Blade": 1, "Gun": 1})


    def test_a_craftable_hit_knows_its_first_craft(self):
        hit = next(h for h in planner.search("Sunlight Jaw", Counter()) if h["id"] == ID["Sunlight Jaw", "Blade"])
        self.assertEqual(hit["nextId"], planner.path_to(hit["id"], Counter())[0])
        self.assertNotEqual(hit["nextId"], hit["id"])
        owned = next(h for h in planner.search("Sky Jaw", Counter({SKY: 1})) if h["id"] == SKY)
        self.assertEqual((owned["nextId"], owned["owned"]), (SKY, 1))

    def test_typing_finds_every_skill_you_do_not_have(self):
        others = planner.skill_search([], [], query="burst")["others"]
        self.assertEqual(len(others), len({v[0] for v in planner.skills.values() if "burst" in v[0].lower()} | {o["name"] for o in others}))
        self.assertGreater(len(others), 20)

    def test_class_filter_lists_gear_with_its_place_in_the_game(self):
        gear = [
            arc("Long", 14, sub=1, order=50),
            arc("Second", 14, sub=2, order=90, rank=9),
            arc("First", 14, sub=2, order=80, rank=3),
        ]
        rows = planner.skill_search(gear, [], cls="Buster Blade")["gear"]
        self.assertEqual([(r["name"], r["place"], r["placeTotal"]) for r in rows], [("First", 1, 2), ("Second", 2, 2)])


class BuildTests(unittest.TestCase):
    advisor = BuildAdvisor(planner)

    def recommend(self, build, gear, stock=None, **kw):
        out = self.advisor.recommend(build, gear, stock or Counter(), **kw)
        return out, {s["slot"]: s["now"] and s["now"]["name"] for s in out["slots"]}

    def test_every_weighted_skill_exists(self):
        names = {n for b in BUILDS.values() for n in b["skills"]}
        names |= {n for per in CLASS_SKILLS.values() for extra in per.values() for n in extra}
        self.assertEqual(names - self.advisor.effect_of.keys(), set())

    def test_melee_and_gun_pick_different_gear(self):
        gear = [
            arc("Sword", 14, ("Melee ATK", 10)),
            arc("Caster", 14, ("Gun ATK", 10)),
            arc("Booster", 17, ("Melee ATK", 5)),
            arc("Battery", 17, ("Frugal", 5)),
            arc("Bow", 15, ("Gun ATK", 4), stats=(0, 100, 100, 3, 3, 3, 3)),
        ]
        _, melee = self.recommend("melee", gear)
        _, gun = self.recommend("gun", gear)
        self.assertEqual((melee["BLADE"], gun["BLADE"]), ("Sword", "Caster"))
        self.assertIn("Battery", (gun["UNIT 1"], gun["UNIT 2"]))

    def test_same_skill_stops_adding_at_level_10(self):
        gear = [
            arc("Sword", 14, ("Melee ATK", 10)),
            arc("More of the same", 16, ("Melee ATK", 10)),
            arc("Something new", 16, ("Combo Master", 5)),
        ]
        self.assertEqual(self.recommend("melee", gear)[1]["SHIELD"], "Something new")

    def test_one_unit_is_not_worn_twice(self):
        _, now = self.recommend("melee", [arc("Sword", 14), arc("Booster", 17, ("Melee ATK", 5))])
        self.assertEqual([now["UNIT 1"], now["UNIT 2"]].count("Booster"), 1)

    def test_filters_by_class_and_element(self):
        gear = [
            arc("Knife", 14, ("Melee ATK", 10)),
            arc("Buster", 14, sub=2, stats=(50, 50, 0, 0, 1, 0, 0)),
        ]
        self.assertEqual(self.recommend("melee", gear)[1]["BLADE"], "Knife")
        self.assertEqual(self.recommend("melee", gear, blade="Buster Blade")[1]["BLADE"], "Buster")
        self.assertEqual(self.recommend("melee", gear, element="Freeze")[1]["BLADE"], "Buster")

    def test_auto_follows_the_equipped_weapon(self):
        gear = [arc("Knife", 14, ("Melee ATK", 10)), {**arc("Buster", 14, sub=2), "equipped": True}]
        out, now = self.recommend("melee", gear, blade="auto", gun="auto")
        self.assertEqual((out["blade"], out["gun"], now["BLADE"]), ("Buster Blade", "", "Buster"))

    def test_goals_are_craftable_and_within_reach(self):
        out, _ = self.recommend("melee", [arc("Knife", 14, rank=7)], mats(SKY))
        goals = [s["goal"] for s in out["slots"] if s["goal"]]
        self.assertTrue(goals)
        for g in goals:
            self.assertLessEqual(g["rank"], 8)
            self.assertTrue(g["plan"]["base"] is None or g["plan"]["base"]["owned"])

    def test_no_gear_yet(self):
        self.assertEqual(self.recommend("melee", [])[0]["slots"], [])


class StorageTests(unittest.TestCase):
    def read(self, slots):
        raw = bytearray(gr.STORAGE_STRIDE * gr.STORAGE_SLOTS)
        struct.pack_into("<HBBHBB", raw, 1800 * gr.STORAGE_STRIDE + gr.GEAR_SKILLS_OFFSET, 178, 10, 0, 106, 10, 0x13)
        for k in range(gr.STORAGE_SLOTS):
            struct.pack_into("<H", raw, k * gr.STORAGE_STRIDE, 0xFFFF)
        for k, (item, cat, amount, name) in slots.items():
            struct.pack_into("<HBBH", raw, k * gr.STORAGE_STRIDE, item, cat, 0, amount)
            raw[k * gr.STORAGE_STRIDE + 0x20 : k * gr.STORAGE_STRIDE + 0x20 + len(name)] = name
        r = gr.Ge2rbTelemetryReader([], [], Path("x"))
        r._handle, r._pool_base = 1, 0x1000000
        r._is_handle_alive = lambda: True
        r._read_bytes = lambda addr, size: bytes(raw[:size])
        out = r.read_storage()
        r._handle = None
        self.gear = out[1] if out else []
        return out and out[0]

    def test_adds_up_stacks_and_reads_gear(self):
        self.assertEqual(
            self.read({0: (1711, 10, 5, b"Duralumin"), 7: (1711, 10, 2, b"Duralumin"), 1800: (SKY, 14, 1, b"Sky Jaw")}),
            {1711: 7, SKY: 1},
        )
        self.assertEqual([(g["name"], g["skills"]) for g in self.gear], [("Sky Jaw", [(178, 10), (106, 10)])])

    def test_garbage_is_not_a_storage(self):
        self.assertIsNone(self.read({0: (1234, 200, 9, b"\x01\x02")}))


class ArcStorageTests(unittest.TestCase):
    def read(self, *slots):
        raw = bytearray(gr.STORAGE_STRIDE * gr.ARCS_SLOTS)
        for k, (item, cat, sub, skill, level) in enumerate(slots):
            struct.pack_into("<H", raw, k * gr.STORAGE_STRIDE + 8, 500 + k)
            struct.pack_into("<HBBH", raw, k * gr.STORAGE_STRIDE, item, cat, sub, 1)
            struct.pack_into("<HB", raw, k * gr.STORAGE_STRIDE + gr.GEAR_SKILLS_OFFSET, skill, level)
        r = gr.Ge2rbTelemetryReader([], [], Path("x"))
        r._handle, r._pool_base = 1, 0x1000000
        r._is_handle_alive = lambda: True
        r._read_bytes = lambda addr, size: bytes(raw[:size]) if addr == 0x1000000 + gr.ARCS_OFFSET else None
        out = r.read_arcs()
        r._handle = None
        return out and [(a["category"], a["sub"], a["skill"], a["level"]) for a in out]

    def test_reads_the_list_and_skips_used_ones(self):
        slots = [(1, 22, 5, 50, 9), (0xFFFF, 0, 5, 50, 10), (1, 24, 0, 14, 7)]
        self.assertEqual(self.read(*slots), [(14, 5, 50, 9), (16, 0, 14, 7)])

    def test_place_in_the_list_of_the_game(self):
        """As in the game: the newest first, and every class of blade together."""
        def one(category, sub, skill, order):
            return {"category": category, "sub": sub, "skill": skill, "level": 7, "order": order}

        arcs = [one(14, 5, 50, 759), one(14, 2, 14, 763), one(16, 0, 50, 762), one(14, 5, 60, 765), one(14, 5, 50, 700)]
        places = planner.arc_places(arcs)
        self.assertEqual([places[14, sub, skill, 7]["place"] for sub, skill in ((5, 60), (2, 14), (5, 50))], [1, 2, 3])
        self.assertEqual(places[14, 5, 50, 7], {"list": "Melee Weapon", "place": 3, "placeTotal": 4})
        self.assertEqual(places[16, 0, 50, 7]["placeTotal"], 1)

    def test_stops_at_anything_else(self):
        self.assertEqual(self.read((1, 23, 0, 50, 9), (0, 0, 0, 0, 0), (1, 22, 0, 50, 9)), [(15, 0, 50, 9)])
        self.assertEqual(self.read((77, 200, 1, 50, 9)), [])


class MissionDataTests(unittest.TestCase):
    """The rewards and the rank of a mission belong to it, not to the one next to it in the game's table."""

    root = Path(__file__).resolve().parent.parent
    aragami = json.loads((root / "src/data/aragami.json").read_text(encoding="utf-8"))
    missions = {m["id"]: m for m in json.loads((root / "src/data/missions.json").read_text(encoding="utf-8"))}

    def test_materials_come_from_the_aragami_of_the_mission(self):
        art = GearArt(self.aragami, list(self.missions.values()), self.root / "public")
        family = {a["id"]: a["name"].split(" (")[0].replace("Fallen ", "") for a in self.aragami}
        right = total = 0
        for item, source in planner.sources.items():
            owner = art.of_material(planner.name(item)).get("aragami", "").split(" (")[0].replace("Fallen ", "")
            for index, _ in source.get("missions", []) if owner else []:
                targets = {family.get(t) for t in self.missions.get(planner.missions[index][3], {}).get("targetIds", [])}
                if targets:
                    total += 1
                    right += owner in targets
        self.assertGreater(total, 3000)
        self.assertGreater(right / total, 0.8)  # 0.26 when they were off by one

    def test_what_a_real_hunt_brought(self):
        thin_ice = next(k for k, m in enumerate(planner.missions) if m[3] == "m-082-thin-ice")
        gives = {planner.name(i) for i, s in planner.sources.items() if thin_ice in dict(s.get("missions", []))}
        self.assertTrue({"Angel Incisor", "Draconic Oil"} <= gives)
        self.assertFalse({n for n in gives if n.startswith("Mars")})

    def test_ranks(self):
        pairs = [(m[1], self.missions[m[3]]["rank"]) for m in planner.missions if m[3] and self.missions[m[3]]["rank"]]
        self.assertGreater(sum(a == b for a, b in pairs) / len(pairs), 0.95)


class ArtTests(unittest.TestCase):
    root = Path(__file__).resolve().parent.parent
    aragami = json.loads((root / "src/data/aragami.json").read_text(encoding="utf-8"))
    missions = json.loads((root / "src/data/missions.json").read_text(encoding="utf-8"))
    art = GearArt(aragami, missions, root / "public")

    def test_materials_lead_to_their_aragami(self):
        for material, name in (
            ("Pazuzu Wing", "Magna Gawain"),
            ("Pale Fox Armor", "White Iron Long Blade/Buster"),
            ("Knight Needle", "Borg Camlann"),
            ("Blaze Ogre Tail", "Vajratail (Blaze)"),
            ("King Cannon", "Quadriga"),
            ("Mithril Silver", ""),
            ("Lucifer Fang", "Fallen Zygote"),
            ("Abyssal Spark Horn", "Fallen Ouroboros"),
        ):
            self.assertEqual(self.art.of_material(material)["aragami"], name, material)

    def test_gear_takes_the_aragami_that_gives_most_materials(self):
        card = self.art.of_gear([("Wolf Pelt", 1), ("Pazuzu Wing", 2), ("Duralumin", 9)])
        self.assertEqual(card["aragami"], "Magna Gawain")
        self.assertTrue(Path(card["image"]).is_file())

    def test_every_picture_has_its_head_marked(self):
        with_picture = {i for i, c in self.art.cards.items() if c["image"]}
        self.assertEqual(with_picture - FOCUS.keys(), set())


class ElementTests(unittest.TestCase):
    def elements(self, name):
        item = next(i for i, v in planner.items.items() if v[0] == name)
        return gr.weapon_elements(14 if planner.items[item][1] == "Blade" else 15, planner.gear[item][2])

    def test_elements_come_from_the_stats_not_the_name(self):
        self.assertEqual(self.elements("Glinting Fang"), ["Freeze"])
        self.assertEqual(self.elements("Apega Plasma"), ["Blaze"])
        self.assertEqual(self.elements("Officer Sidearm F/D"), ["Freeze", "Divine"])
        self.assertEqual(self.elements("Apega"), [])
        self.assertEqual(gr.weapon_elements(16, [9, 9, 9, 1, 2, 3, 4]), [])


if __name__ == "__main__":
    unittest.main()
