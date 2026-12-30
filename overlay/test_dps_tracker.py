"""Damage-counting tests for the DPS tracker. They never touch the game: run `python test_dps_tracker.py`."""
from __future__ import annotations

from pathlib import Path
import struct
import unittest
from unittest import mock

import dps_tracker
from damage_match import WEAPON_BLADE, WEAPON_GUN, Hit
from dps_tracker import Ge2rbDpsTracker

TICK = 0.2


class TrackerCase(unittest.TestCase):
    hosting = True

    def setUp(self):
        self.now = 1000.0
        fake = mock.Mock(time=lambda: self.now, monotonic=lambda: self.now)
        patcher = mock.patch.object(dps_tracker, "time", fake)
        patcher.start()
        self.addCleanup(patcher.stop)
        self.dps = Ge2rbDpsTracker(Path("."))
        self.dps._mmap = mock.Mock()  # attached
        self.names = {}
        self.local_slot = 0
        self.hp = {0: 100_000, 1: 100_000}
        self.tick()

    def tick(self, *, losses=(), sent=(), after=TICK, in_field=True, local_total=1):
        """Losses and sent hits are `(slot, damage, enemy=0, tier=0, weapon=blade)`; the slot of poison is None."""
        self.now += after

        def told(slot, damage, enemy=0, tier=0, weapon=WEAPON_BLADE):
            return enemy, None if slot is None else Hit(slot, weapon, tier), damage

        took = []
        for enemy, hit, damage in (told(*loss) for loss in losses):
            left = max(0, self.hp[enemy] - damage)
            took.append((enemy, hit, self.hp[enemy], left, 0.01, hit is None, damage))
            self.hp[enemy] = left
        gone = [(*told(*hit), 0.01) for hit in sent]
        self.dps.take((self.hosting, list(self.hp.items())) if in_field else None, took, gone)
        return self.dps.poll({"names": self.names, "localSlot": self.local_slot, "localTotalDmg": local_total}, in_field=in_field)

    def wait(self, seconds=0.6):
        return sum(self.tick() for _ in range(round(seconds / TICK)))

    def by_slot(self):
        return {slot: m.total_damage for slot, m in self.dps.members.items()}

    def result(self):
        """What each one did, the poison and what nobody knows whose it is."""
        got = self.dps.snapshot()
        self.assertEqual(got["totalDamage"], sum(self.by_slot().values()) + got["otherDamage"] + got["restDamage"])
        return self.by_slot(), got["otherDamage"], got["restDamage"]


class HostTests(TrackerCase):
    """Solo or hosting: the game tells what each hit takes."""

    def test_each_one_gets_what_the_game_took(self):
        self.tick(losses=[(0, 500), (1, 300, 0, 2, WEAPON_GUN), (None, 103)])
        self.wait()
        self.assertEqual(self.result(), ({0: 500, 1: 300}, 103, 0))
        mate = self.dps.members[1]
        self.assertEqual((mate.gun_damage, mate.crit_hits, mate.hits, mate.max_hit), (300, 1, 1, 300))
        self.assertEqual(sorted(h["damage"] for h in self.dps.recent_feed), [300, 500])

    def test_the_last_blow_only_takes_the_hp_left(self):
        self.hp[0] = 50
        self.dps._sure.start(dict(self.hp))
        self.tick(losses=[(0, 900)])  # the second one lands on the body
        self.wait()
        self.assertEqual(self.result(), ({0: 50}, 0, 0))

    def test_what_is_not_known_of_every_hit_is_not_said(self):
        self.tick(losses=[(0, 500, 0, 3), (0, 104, 0, 0, 0), (0, 104, 0, 0, 0), (2, 816, 0, None)])
        self.wait()
        me = self.dps.members[0]
        self.assertEqual((me.total_damage, me.blade_damage, me.gun_damage, me.hits), (708, 500, 0, 3))
        got = {m["slot"]: (m["critRatePct"], m["weaponKnown"]) for m in self.dps.snapshot()["members"]}
        self.assertEqual(got, {0: (33.3, False), 2: (None, True)})

    def test_a_hit_between_the_two_looks_is_not_counted_twice(self):
        self.hp[0] -= 500  # its HP is seen first
        self.tick()
        self.hp[0] += 500
        self.tick(losses=[(0, 500)], after=0.025)
        self.wait(1)
        self.assertEqual(self.result(), ({0: 500}, 0, 0))

    def test_hp_that_the_game_did_not_tell_is_counted_and_admitted(self):
        self.hp[0] -= 700
        self.wait(1)
        self.assertEqual(self.result(), ({}, 0, 700))
        self.hp[0] -= 50  # and it is also seen between two losses
        self.tick(losses=[(0, 10)])
        self.wait(1)
        self.assertEqual(self.result(), ({0: 10}, 0, 750))

    def test_hp_given_back_takes_nothing_away(self):
        self.tick(losses=[(0, 500)])
        self.hp[0] += 2000
        self.wait(1)
        self.tick(losses=[(0, 300)])
        self.wait(1)
        self.assertEqual(self.result(), ({0: 800}, 0, 0))

    def test_hits_that_the_game_undoes_took_nothing(self):
        # As in a real hunt: an enemy that is still appearing gets all its HP back after each hit
        self.hp[5] = 3240
        self.tick()
        for damage in (1088, 1360, 3967):
            self.tick(losses=[(0, damage, 5)], after=0.02)
            self.hp[5] = 3240
        self.tick(losses=[(0, 1000, 5), (3, 200, 5)], after=0.02)  # two before it gives them back
        self.hp[5] = 3240
        self.tick(after=0.02)
        self.tick(losses=[(3, 373, 5)], after=0.02)  # and this one stays
        self.wait()
        self.assertEqual(self.result(), ({3: 373}, 0, 0))

    def test_the_end_of_the_mission_keeps_the_last_hit(self):
        self.tick(losses=[(0, 100)])
        self.now += 0.02
        self.dps.take(None, [(0, Hit(0), self.hp[0], self.hp[0] - 900, 0.0, False, 900)])
        self.dps.freeze_as_last_hunt("Mission")
        self.assertEqual(self.result(), ({0: 1000}, 0, 0))
        self.tick(losses=[(0, 300)], in_field=False)
        self.assertEqual(self.result(), ({0: 1000}, 0, 0))

    def test_the_next_hunt_starts_exact_again(self):
        self.tick(losses=[(0, 60)])
        self.hp[0] -= 700
        self.wait(1)
        self.assertEqual(self.result(), ({0: 60}, 0, 700))
        self.dps.freeze_as_last_hunt("Mission")
        self.tick(in_field=False)
        self.tick(losses=[(0, 40)])
        self.wait()
        self.assertEqual(self.result(), ({0: 40}, 0, 0))

    def test_how_good_your_hits_were(self):
        self.tick(losses=[(0, 500, 0, 3), (0, 400)])
        self.wait()
        self.assertEqual(self.dps.snapshot()["members"][0]["critRatePct"], 50.0)

    def test_two_enemies_at_once(self):
        self.tick(losses=[(2, 700, 1), (0, 310), (1, 450, 1)])
        self.wait()
        self.assertEqual(self.result(), ({0: 310, 1: 450, 2: 700}, 0, 0))

    def test_hp_lost_before_the_overlay_was_open_is_nobodys(self):
        self.hp[7] = 40_000
        self.tick()
        self.wait()
        self.assertEqual(self.dps.snapshot()["totalDamage"], 0)

    def test_without_the_observer_only_the_total_is_known(self):
        self.dps._mmap = None
        self.hp[0] -= 900
        self.wait()
        self.assertEqual((self.result(), self.dps.guest), (({}, 0, 900), False))

    def test_new_hunt_replaces_last_hunt_without_losing_its_first_hits(self):
        self.tick(losses=[(0, 500)])
        self.dps.freeze_as_last_hunt("Mission")
        self.assertTrue(self.dps.is_last_hunt)
        self.tick(losses=[(0, 100), (0, 200), (0, 300)])
        self.wait()
        self.assertFalse(self.dps.is_last_hunt)
        self.assertEqual(self.by_slot(), {0: 600})

    def test_last_hunt_keeps_its_party_after_leaving_the_room(self):
        def party():
            return {m["slot"]: (m["name"], m["isLocal"]) for m in self.dps.snapshot()["members"]}

        room = {0: ("Host", False), 1: ("Friend", True)}
        self.names, self.local_slot = {0: "Host", 1: "Friend"}, 1
        self.tick(losses=[(1, 500)])
        self.wait()
        self.assertEqual(party(), room)
        self.dps.freeze_as_last_hunt("Mission")
        self.names, self.local_slot = {0: "Friend"}, 0
        self.tick()
        self.assertEqual(party(), room)
        self.dps.reset_combat("new hunt")
        self.tick()
        self.assertEqual(party(), {0: ("Friend", True)})

    def test_manual_reset_forgets_waiting_hits(self):
        self.tick(losses=[(0, 500)], after=0.1)
        self.dps.reset_combat("manual")
        self.wait()
        self.assertEqual(self.dps.snapshot()["totalDamage"], 0)

    def test_clock_never_goes_back(self):
        self.tick(losses=[(0, 500)])
        told, seen = [], []
        for _ in range(150):  # 30 s looking for the enemy
            told.append(self.tick())
            seen.append(self.dps.snapshot()["elapsedSec"])
        self.assertEqual(seen, sorted(seen))
        self.assertAlmostEqual(seen[-1], 30, delta=0.5)
        self.assertFalse(self.dps.snapshot()["inCombat"])
        self.assertIn(sum(told), range(29, 35))  # once per second

    def test_clock_stops_with_the_last_enemy(self):
        self.hp = {2: 500}
        self.tick()
        self.tick(losses=[(0, 500, 2)])
        self.wait()
        before = self.dps.snapshot()["elapsedSec"]
        self.wait(20)
        self.assertEqual(self.dps.snapshot()["elapsedSec"], before)
        self.assertFalse(any(self.tick() for _ in range(50)))


class PoisonTests(TrackerCase):
    """The game keeps how long the poison lasts, and not who put it, but a hit that puts it can be seen."""

    def poison(self, *events, enemy=0):
        """`(slot, damage, frames before, frames after)` for a hit, and `(None, damage, frames left)` for a tick."""
        self.now += 0.5
        told = []
        for slot, damage, *frames in events:
            left = self.hp[enemy] - damage
            hit = None if slot is None else Hit(slot, WEAPON_BLADE, 3)
            told.append((enemy, hit, self.hp[enemy], left, 0.0, slot is None, damage, frames[0], frames[-1]))
            self.hp[enemy] = left
        self.dps.take((True, list(self.hp.items())), told)
        self.wait()

    def test_it_is_of_the_player_whose_hit_put_it(self):
        self.poison((0, 500, 0, 0), (1, 300, 0, 600))
        self.poison((None, 100, 540))
        self.poison((0, 200, 500, 500), (None, 100, 480))
        self.assertEqual(self.result(), ({0: 700, 1: 500}, 0, 0))
        mate = self.dps.members[1]
        self.assertEqual((mate.poison_damage, mate.blade_damage, mate.hits, mate.max_hit), (200, 300, 1, 300))  # a tick is not a hit
        self.assertEqual(self.dps.snapshot()["members"][1]["critRatePct"], 100.0)

    def test_a_hit_that_renews_it_makes_it_his(self):
        self.poison((1, 300, 0, 600), (None, 100, 540), (0, 200, 520, 600), (None, 100, 540))
        self.assertEqual(self.result(), ({0: 300, 1: 400}, 0, 0))

    def test_a_hit_that_only_poisons(self):
        self.poison((1, 0, 0, 600), (None, 100, 540))
        self.assertEqual((self.result(), self.dps.members[1].hits), (({1: 100}, 0, 0), 0))

    def test_poison_that_no_hit_put_is_nobodys(self):
        self.poison((None, 100, 540))
        self.assertEqual(self.result(), ({}, 100, 0))
        self.poison((1, 300, 0, 600), (None, 100, 540), (None, 100, 480))
        self.poison((None, 100, 540), (None, 100, 480))  # renewed by something else
        self.assertEqual(self.result(), ({1: 500}, 300, 0))

    def test_each_enemy_has_its_own(self):
        self.poison((1, 300, 0, 600))
        self.poison((None, 100, 540), enemy=1)
        self.assertEqual(self.result(), ({1: 300}, 100, 0))

    def test_it_is_forgotten_with_the_mission(self):
        self.poison((1, 300, 0, 600))
        self.dps.take(None)
        self.dps.take((True, list(self.hp.items())))
        self.poison((None, 100, 540))
        self.assertEqual(self.result(), ({1: 300}, 100, 0))


class GuestTests(TrackerCase):
    """In the room of another: your game knows your hits and the HP that is left, and nothing of the others."""

    hosting = False

    def lose(self, damage, enemy=0):
        self.hp[enemy] -= damage

    def test_your_hits_and_the_rest(self):
        self.tick(sent=[(0, 500, 0, 2)])
        self.lose(7611)  # yours and one of the host in the same answer
        self.wait()
        self.assertEqual(self.result(), ({0: 500}, 0, 7111))
        me = self.dps.members[0]
        self.assertEqual((me.hits, me.blade_damage, me.crit_hits), (1, 500, 1))

    def test_the_others_are_not_known_instead_of_zero(self):
        self.names = {0: "You", 1: "Host"}
        self.tick(sent=[(0, 500), (1, 955)])  # what your game shows of the others does not count
        self.lose(3000)
        self.wait()
        self.assertEqual(self.result(), ({0: 500}, 0, 2500))
        self.assertTrue(self.dps.guest)
        self.assertEqual({m["name"]: m["known"] for m in self.dps.snapshot()["members"]}, {"You": True, "Host": False})

    def test_hp_that_comes_back_at_once_was_not_lost(self):
        self.tick(sent=[(0, 500)])
        self.lose(500)
        self.tick(after=0.05)
        self.lose(-500)
        self.wait(2)
        self.assertEqual(self.result(), ({}, 0, 0))

    def test_never_more_than_the_enemy_lost(self):
        self.hp[0] = 300
        self.dps._mine.start(dict(self.hp))
        self.tick(sent=[(0, 500), (0, 500)])
        self.lose(300)
        self.wait(2)
        self.assertEqual((self.result(), self.dps.members[0].hits), (({0: 300}, 0, 0), 1))

    def test_a_hit_that_the_host_does_not_take_is_not_counted(self):
        self.lose(200)  # before your hit, so it was not yours
        self.tick()
        self.tick(sent=[(0, 500)])
        self.wait(2)
        self.assertEqual(self.result(), ({}, 0, 200))

    def test_each_enemy_on_its_own(self):
        self.tick(sent=[(0, 500, 1)])
        self.lose(500, enemy=0)
        self.wait(2)
        self.assertEqual(self.result(), ({}, 0, 500))

    def test_hp_that_goes_down_and_up_counts_once(self):
        self.lose(100)
        self.wait()
        for _ in range(4):  # the poison of this game, and the host correcting it
            self.lose(-100)
            self.tick()
            self.lose(100)
            self.tick()
        self.assertEqual(self.dps.snapshot()["totalDamage"], 100)

    def test_hp_given_back_can_be_lost_again(self):
        self.lose(1000)
        self.wait()
        self.lose(-1000)
        self.wait(1.4)
        self.lose(400)
        self.wait()
        self.assertEqual(self.dps.snapshot()["totalDamage"], 1400)

    def test_the_end_of_the_mission_keeps_your_last_hit(self):
        self.tick(sent=[(0, 500)])
        self.lose(500)
        self.tick(after=0.05)
        self.dps.freeze_as_last_hunt("Mission")
        self.assertEqual(self.result(), ({0: 500}, 0, 0))


class RingTests(TrackerCase):
    def test_what_the_ring_tells(self):
        ring = bytearray(dps_tracker.RING_HEADER_SIZE + dps_tracker.RING_CAPACITY * dps_tracker.EVENT_SIZE)
        clock = dps_tracker.ctypes.windll.kernel32.GetTickCount()
        struct.pack_into(dps_tracker.RING_HDR_FMT, ring, 0, dps_tracker.RING_MAGIC, dps_tracker.RING_VERSION, 4096, 6, 1, 1)
        # A blow, a shot, something that is neither, poison, a hit sent to the host, and one that is still being written.
        # Each with its age, kind, slot, effect, move and flags
        told = ((200, 1, 0, 3, 0xCB, 0), (60_000, 1, 1, 12, 0, 0x84), (0, 1, 2, 255, 0, 0x02), (100, 2, 255, 255, 0, 0), (100, 3, 2, 6, 0xDA, 0))
        for i, (ms_ago, kind, slot, effect, move, flags) in enumerate(told):
            at = dps_tracker.RING_HEADER_SIZE + i * dps_tracker.EVENT_SIZE
            struct.pack_into(dps_tracker.EVENT_FMT, ring, at, i + 1, (clock - ms_ago) & 0xFFFFFFFF, kind, slot, effect, 9, 50, 700, 650, 0, 540 if kind == 2 else 0)
            struct.pack_into(dps_tracker.CARD_MOVE_FMT, ring, at + dps_tracker.CARD_MOVE_AT, move)
            ring[at + dps_tracker.CARD_FLAGS_AT] = flags
        self.dps._mmap = ring
        with mock.patch.object(self.dps, "_ensure_attached", return_value=True):
            losses, sent, lost = self.dps.drain_ring(1)
        self.assertEqual([x[6:] for x in losses][-1], (50, 0, 540))
        self.assertEqual([(*x[:4], x[5]) for x in losses], [
            (9, Hit(0, WEAPON_BLADE, 3), 700, 650, False),
            (9, Hit(1, WEAPON_GUN, 0), 700, 650, False),
            (9, Hit(2, 0, None), 700, 650, False),
            (9, None, 700, 650, True),
        ])  # fmt: skip
        self.assertEqual([x[:3] for x in sent], [(9, Hit(2, WEAPON_BLADE, 2), 50)])
        self.assertEqual((self.dps._last_seq, lost), (5, False))
        self.assertAlmostEqual(losses[0][4], 0.2, delta=0.1)
        self.assertAlmostEqual(losses[1][4], 60, delta=0.1)


if __name__ == "__main__":
    unittest.main()
