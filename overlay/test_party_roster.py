"""Local player, gear and party names in solo and co-op. Uses fake memory: run `python test_party_roster.py`."""
from __future__ import annotations

import struct
import threading
import unittest

import ge2rb_reader as gr

POOL = 0x10000000


class FakeReader(gr.Ge2rbTelemetryReader):
    def __init__(self, local_slot, party):
        """`party` lists (name, blade name, blade sub-class) by room slot, like the game's party order."""
        self._lock = threading.RLock()
        self._handle = 1
        self._pool_base = POOL
        self.memory: dict[int, bytes] = {}
        self.put(gr.STATIC_BASE_DEFAULT + gr.RVA_LOCAL_TOTAL_DMG, struct.pack("<i", 1234))
        # Each PC stores its own player first and then everybody else in slot order
        order = [local_slot] + [s for s in range(len(party)) if s != local_slot]
        for block, slot in enumerate(order):
            name, blade, sub = party[slot]
            base = POOL + gr.PARTY_ROSTER_OFFSET + block * gr.PARTY_SLOT_STRIDE
            self.put(base + gr.PARTY_SLOT_INDEX_DELTA, struct.pack("<h", slot))
            self.put(base, name.encode() + b"\0")
            self.put(base + gr.EQUIP_BLADE_NAME_OFFSET, blade.encode() + b"\0")
            self.put(base + gr.EQUIP_BLADE_NAME_OFFSET + gr.EQUIP_HEADER_DELTA, bytes([0x0E, sub]))

    def put(self, address, data):
        self.memory[address] = data

    def _is_handle_alive(self):
        return True

    def _read_bytes(self, address, size):
        return self.memory.get(address, b"").ljust(size, b"\0")[:size]


PARTY = [
    ("Host", "Sword", 0),
    ("Friend", "Scythe", 5),
    ("Third", "Hammer", 3),
    ("Fourth", "Spear", 4),
]
NAMES = {0: "Host", 1: "Friend", 2: "Third", 3: "Fourth"}


class PartyRosterTests(unittest.TestCase):
    def test_every_player_sees_themself_and_the_same_party(self):
        blades = ["Short Blade", "Variant Scythe", "Boost Hammer", "Charge Spear"]
        for slot in range(4):
            with self.subTest(slot=slot):
                reader = FakeReader(slot, PARTY)
                meta = reader.read_party_and_combat_meta()
                self.assertEqual(meta["localSlot"], slot)
                self.assertEqual(meta["names"], NAMES)
                self.assertEqual(meta["localTotalDmg"], 1234)
                self.assertEqual(reader.read_equipped_gear()["bladeClass"], blades[slot])

    def test_guest_in_a_two_player_room(self):
        reader = FakeReader(1, PARTY[:2])
        meta = reader.read_party_and_combat_meta()
        self.assertEqual((meta["localSlot"], meta["names"]), (1, {0: "Host", 1: "Friend"}))
        self.assertEqual(reader.read_equipped_gear()["bladeName"], "Scythe")

    def test_solo_with_npcs_keeps_the_usual_order(self):
        reader = FakeReader(0, [("Eclair", "Sword", 0), ("livie", "", 0), ("nana", "", 0)])
        meta = reader.read_party_and_combat_meta()
        self.assertEqual((meta["localSlot"], meta["names"]), (0, {0: "Eclair", 1: "Livie", 2: "Nana"}))

    def test_unusable_slot_falls_back_to_the_first_player(self):
        reader = FakeReader(0, PARTY)
        reader.put(POOL + gr.PARTY_ROSTER_OFFSET + gr.PARTY_SLOT_INDEX_DELTA, struct.pack("<h", -1))
        self.assertEqual(reader.read_party_and_combat_meta()["localSlot"], 0)


if __name__ == "__main__":
    unittest.main()
