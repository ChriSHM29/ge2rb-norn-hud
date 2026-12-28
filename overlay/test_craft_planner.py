import struct
import sys
import unittest
from collections import Counter
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import ge2rb_reader as gr
from craft_planner import CraftPlanner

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


class StorageTests(unittest.TestCase):
    def read(self, slots):
        raw = bytearray(gr.STORAGE_STRIDE * gr.STORAGE_SLOTS)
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
        return out

    def test_adds_up_stacks_and_reads_gear(self):
        self.assertEqual(
            self.read({0: (1711, 10, 5, b"Duralumin"), 7: (1711, 10, 2, b"Duralumin"), 1800: (SKY, 14, 1, b"Sky Jaw")}),
            {1711: 7, SKY: 1},
        )

    def test_garbage_is_not_a_storage(self):
        self.assertIsNone(self.read({0: (1234, 200, 9, b"\x01\x02")}))


if __name__ == "__main__":
    unittest.main()
