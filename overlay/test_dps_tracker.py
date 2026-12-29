"""Damage-counting tests for the DPS tracker. They never touch the game: run `python test_dps_tracker.py`."""
from __future__ import annotations

from pathlib import Path
import unittest
from unittest import mock

import dps_tracker
from dps_tracker import WEAPON_BLADE, WEAPON_GUN, Ge2rbDpsTracker

TICK = 0.2


class DpsTrackerTests(unittest.TestCase):
    def setUp(self):
        self.now = 1000.0
        fake = mock.Mock(time=lambda: self.now, monotonic=lambda: self.now)
        patcher = mock.patch.object(dps_tracker, "time", fake)
        patcher.start()
        self.addCleanup(patcher.stop)
        self.dps = Ge2rbDpsTracker(Path("."))
        self.seq = 0

    def hit(self, damage, slot=0, weapon=WEAPON_BLADE, tier=0):
        self.seq += 1
        return (self.seq, damage, slot, weapon, tier)

    def tick(self, *hits, hp_drop=0, in_field=True, after=TICK, local_total=1):
        self.now += after
        meta = {"names": {}, "localSlot": 0, "localTotalDmg": local_total}
        return self.dps.poll(1, meta, in_field=in_field, field_hp_drop=hp_drop, drained_batch=list(hits))

    def total(self):
        return sum(m.total_damage for m in self.dps.members.values())

    def test_hit_and_hp_drop_in_the_same_poll(self):
        self.tick(self.hit(500), hp_drop=500)
        self.assertEqual(self.total(), 500)

    def test_hp_drop_one_poll_after_the_hit(self):
        self.tick(self.hit(500))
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
        self.tick(self.hit(900), in_field=False, hp_drop=None)
        self.assertTrue(self.dps.is_last_hunt)
        self.assertEqual(self.total(), 500)

    def test_new_hunt_replaces_last_hunt_without_losing_its_first_hits(self):
        self.tick(self.hit(500), hp_drop=500)
        self.dps.freeze_as_last_hunt("Mission")
        self.tick(self.hit(100), self.hit(200), self.hit(300))
        self.tick(hp_drop=600)
        self.assertFalse(self.dps.is_last_hunt)
        self.assertEqual(self.total(), 600)

    def test_last_hunt_keeps_its_party_after_leaving_the_room(self):
        def poll(names, local_slot, hits=(), hp_drop=0):
            self.now += TICK
            meta = {"names": names, "localSlot": local_slot, "localTotalDmg": 1}
            self.dps.poll(1, meta, in_field=True, field_hp_drop=hp_drop, drained_batch=list(hits))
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

    def test_without_hp_data_every_hit_counts(self):
        self.tick(self.hit(500), self.hit(200), hp_drop=None)
        self.assertEqual(self.total(), 700)


if __name__ == "__main__":
    unittest.main()
