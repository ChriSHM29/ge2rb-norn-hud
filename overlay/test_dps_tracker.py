"""Damage-counting tests for the DPS tracker. They never touch the game: run `python test_dps_tracker.py`."""
from __future__ import annotations

from pathlib import Path
import struct
import unittest
from unittest import mock

import dps_tracker
from dps_tracker import WEAPON_BLADE, WEAPON_GUN, Ge2rbDpsTracker

TICK = 0.2

# Hits of a real solo hunt as "ms/damage/tier/enemy". The body of enemy 0 lay next to enemy 1, so many swings hit
# both, and only the HP of the living one went down.
REAL_HP = [1149, 9196, 1149, 9066]
REAL_HITS = """
0/698/3/0 94/803/3/0 860/702/3/0 938/809/3/0 5625/1335/3/0 6125/1781/3/0 9344/172/2/1 9438/38/1/1
9516/750/3/1 10110/2582/3/0 10188/1176/3/0 10266/1659/3/1 10375/56/1/1 10453/173/2/1 11172/38/1/1
11266/1671/3/1 11360/56/1/1 12047/176/2/1 12141/39/1/1 12953/19/0/1 13047/19/0/1 13485/42/0/1 17110/1280/3/1
19438/382/2/1 19844/427/2/1 19844/1991/3/0 20266/387/2/1 20422/1806/3/0 23000/792/3/0 23063/37/1/1
23110/75/1/1 23797/76/1/1 23891/19/0/1 25703/3638/3/0 25766/54/1/1 25781/1658/3/1 25875/244/2/1 25953/79/1/1
26500/3654/3/0 26594/54/1/1 26594/1145/3/0 26688/1665/3/0 26688/54/1/1 26766/1071/3/0 27313/54/1/1
27406/27/0/1 28078/3692/3/0 28125/24/0/1 28188/1155/3/0 28203/27/0/1 28266/1682/3/0 30141/509/3/1
30219/66/1/1 30641/56/0/1 43750/1497/3/2 44203/1361/3/2 44516/1374/3/2 45188/1991/3/2 46891/1335/3/2
47391/1781/3/2 60860/63/1/3 61266/71/1/3 61719/65/1/3 62047/65/1/3 62672/47/0/3 64047/858/3/3 65922/63/1/3
66391/42/0/3 70219/47/1/3 70344/27/0/3 70438/737/3/3 70516/87/0/3 72469/212/2/3 72563/54/1/3 72656/732/3/3
73219/23/0/3 73297/737/3/3 73985/47/1/3 73985/55/1/3 74891/27/0/3 74985/80/1/3 75063/743/3/3 79141/38/1/3
79219/76/1/3 79938/76/1/3 79938/38/1/3 80469/77/1/3 80547/38/1/3 81360/216/2/3 81438/55/1/3 82141/48/1/3
82235/27/0/3 82313/747/3/3 83016/23/0/3 83016/28/0/3 83110/747/3/3 85172/35/0/3 85703/35/0/3 86078/875/3/3
86531/32/0/3 88625/63/1/3 89016/35/0/3 89469/875/3/3 108406/32/0/3 108922/42/0/3
"""


class DpsTrackerTests(unittest.TestCase):
    def setUp(self):
        self.now = 1000.0
        fake = mock.Mock(time=lambda: self.now, monotonic=lambda: self.now)
        patcher = mock.patch.object(dps_tracker, "time", fake)
        patcher.start()
        self.addCleanup(patcher.stop)
        self.dps = Ge2rbDpsTracker(Path("."))
        self.seq = 0

    def hit(self, damage, slot=0, weapon=WEAPON_BLADE, tier=0, age=0.1):
        self.seq += 1
        return (self.seq, damage, slot, weapon, tier, age)

    def tick(self, *hits, hp_drop=(), in_field=True, after=TICK, local_total=1):
        self.now += after
        meta = {"names": {}, "localSlot": 0, "localTotalDmg": local_total}
        drops = [hp_drop] if isinstance(hp_drop, int) else hp_drop  # one enemy or several
        return self.dps.poll(1, meta, in_field=in_field, hp_drops=drops, drained_batch=list(hits))

    def total(self):
        return sum(m.total_damage for m in self.dps.members.values())

    def test_hit_and_hp_drop_in_the_same_poll(self):
        self.tick(self.hit(500), hp_drop=500)
        self.assertEqual(self.total(), 500)

    def test_hp_drop_one_poll_after_the_hit(self):
        self.tick(self.hit(500, age=0.02))
        self.assertEqual(self.total(), 0)
        self.assertTrue(self.tick(hp_drop=500))
        self.assertEqual(self.total(), 500)

    def test_hp_drop_one_poll_before_the_hit(self):
        self.tick(hp_drop=500)
        self.tick(self.hit(500))
        self.assertEqual(self.total(), 500)

    def test_hit_settled_in_two_parts_counts_once(self):
        self.tick(self.hit(300), self.hit(500, slot=1, weapon=WEAPON_GUN, tier=2), hp_drop=400)
        self.tick(hp_drop=400)
        self.tick()
        self.assertEqual(self.dps.members[0].total_damage, 300)
        ally = self.dps.members[1]
        self.assertEqual((ally.total_damage, ally.gun_damage, ally.hits, ally.crit_hits, ally.max_hit), (500, 500, 1, 1, 500))
        self.assertEqual([h["damage"] for h in self.dps.recent_feed], [500, 300])

    def test_overkill_is_cut_to_the_hp_left(self):
        self.tick(self.hit(900), hp_drop=250)
        for _ in range(5):
            self.tick()
        self.assertEqual(self.total(), 250)

    def test_hits_on_a_dead_body_are_ignored(self):
        self.tick(self.hit(500), hp_drop=500)
        for _ in range(10):
            self.tick(self.hit(900))
        self.assertEqual(self.total(), 500)

    def test_unmatched_hit_expires(self):
        self.tick(self.hit(900))
        self.tick(hp_drop=300, after=1.0)
        self.assertEqual(self.total(), 0)
        self.assertFalse(self.dps._pending_hits)

    def test_leaving_the_field_drops_waiting_hits_and_keeps_last_hunt(self):
        self.tick(self.hit(500), hp_drop=500)
        self.tick(self.hit(900))
        self.dps.freeze_as_last_hunt("Mission")
        self.tick(self.hit(900), in_field=False)
        self.assertTrue(self.dps.is_last_hunt)
        self.assertEqual(self.total(), 500)

    def test_new_hunt_replaces_last_hunt_without_losing_its_first_hits(self):
        self.tick(self.hit(500), hp_drop=500)
        self.dps.freeze_as_last_hunt("Mission")
        self.tick(self.hit(100, age=0.02), self.hit(200, age=0.02), self.hit(300, age=0.02))
        self.tick(hp_drop=600)
        self.assertFalse(self.dps.is_last_hunt)
        self.assertEqual(self.total(), 600)

    def test_last_hunt_keeps_its_party_after_leaving_the_room(self):
        def poll(names, local_slot, hits=(), hp_drop=0):
            self.now += TICK
            meta = {"names": names, "localSlot": local_slot, "localTotalDmg": 1}
            self.dps.poll(1, meta, in_field=True, hp_drops=[hp_drop] if hp_drop else [], drained_batch=list(hits))
            return {m["slot"]: (m["name"], m["isLocal"]) for m in self.dps.snapshot()["members"]}

        room = {0: ("Host", False), 1: ("Friend", True)}
        self.assertEqual(poll({0: "Host", 1: "Friend"}, 1, [self.hit(500, slot=1)], 500), room)
        self.dps.freeze_as_last_hunt("Mission")
        self.assertEqual(poll({0: "Friend"}, 0), room)
        self.dps.reset_combat("new hunt")
        self.assertEqual(poll({0: "Friend"}, 0), {0: ("Friend", True)})

    def test_manual_reset_forgets_waiting_hits(self):
        self.tick(self.hit(500))
        self.dps.reset_combat("manual")
        self.tick(hp_drop=500)
        self.assertEqual(self.total(), 0)

    def test_clock_keeps_moving_between_hits_and_stops_after_the_fight(self):
        self.tick(self.hit(500), hp_drop=500)
        idle = [self.tick() for _ in range(50)]  # 10 s
        self.assertIn(sum(idle), range(9, 12))
        while self.dps.snapshot()["inCombat"]:
            told = self.tick()
        for _ in range(10):
            told = self.tick() or told
        self.assertTrue(told)  # The overlay hears that the fight is over
        self.assertFalse(any(self.tick() for _ in range(50)))

    def test_swing_that_also_lands_on_a_dead_body(self):
        self.tick(self.hit(1991, tier=3), self.hit(427), hp_drop=427)
        me = self.dps.members[0]
        self.assertEqual((me.total_damage, me.hits, me.crit_hits, me.max_hit), (427, 1, 0, 427))

    def test_teammate_on_a_dead_body_takes_no_credit(self):
        self.tick(self.hit(900, slot=1), self.hit(300), hp_drop=300)
        self.assertEqual({slot: m.total_damage for slot, m in self.dps.members.items()}, {0: 300})

    def test_two_enemies_at_once(self):
        self.tick(self.hit(700, slot=2), self.hit(310), self.hit(450, slot=1), hp_drop=[450, 310])
        self.assertEqual({slot: m.total_damage for slot, m in self.dps.members.items()}, {0: 310, 1: 450})

    def test_real_hunt(self):
        hits = [tuple(map(int, h.split("/"))) for h in REAL_HITS.split()]
        for delay in (0.06, 0.09, 0.12):
            for offset in (0.0, 0.05, 0.1, 0.15):
                with self.subTest(delay=delay, offset=offset):
                    self.dps.reset_combat("manual")
                    hp = list(REAL_HP)
                    start = self.now + offset
                    told = applied = 0
                    while applied < len(hits):
                        at = self.now + 0.18 - start
                        batch, drops = [], [0] * len(hp)
                        while told < len(hits) and hits[told][0] / 1000 <= at:
                            ms, damage, tier, _ = hits[told]
                            batch.append(self.hit(damage, tier=tier, age=at - ms / 1000))
                            told += 1
                        while applied < len(hits) and hits[applied][0] / 1000 + delay <= at:
                            _, damage, _, enemy = hits[applied]
                            lost = min(damage, hp[enemy])
                            hp[enemy] -= lost
                            drops[enemy] += lost
                            applied += 1
                        self.tick(*batch, hp_drop=[d for d in drops if d], after=0.18)
                    self.tick()
                    me = self.dps.members[0]
                    self.assertEqual((me.total_damage, me.max_hit, me.crit_hits), (20560, 1671, 25))
                    self.assertIn(me.hits, (69, 70))  # Which hits led to a kill cannot always be told

    def test_hits_carry_their_age(self):
        ring = bytearray(dps_tracker.RING_TOTAL_SIZE)
        clock = dps_tracker.ctypes.windll.kernel32.GetTickCount()
        struct.pack_into(dps_tracker.RING_HDR_FMT, ring, 0, dps_tracker.RING_MAGIC, 1, 4096, 2, 1, 1, 1, 1)
        for i, ms_ago in enumerate((200, 60_000)):
            at = dps_tracker.RING_HEADER_SIZE + i * dps_tracker.EVENT_SIZE
            struct.pack_into(dps_tracker.EVENT_FMT, ring, at, i + 1, (clock - ms_ago) & 0xFFFFFFFF, 50, 0, 1, 0, 0)
        self.dps._mmap = ring
        with mock.patch.object(self.dps, "_ensure_attached", return_value=True):
            batch, _ = self.dps.drain_raw_hits(1)
        self.assertEqual([h[:5] for h in batch], [(1, 50, 0, 1, 0), (2, 50, 0, 1, 0)])
        self.assertAlmostEqual(batch[0][5], 0.2, delta=0.1)
        self.assertEqual(batch[1][5], 0.0)  # Read late, so its time says nothing about the HP of now


if __name__ == "__main__":
    unittest.main()
