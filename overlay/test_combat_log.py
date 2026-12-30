"""Tests of the combat log. They never touch the game: run `python test_combat_log.py`."""
from __future__ import annotations

from pathlib import Path
import tempfile
from types import SimpleNamespace
import unittest
from unittest import mock

import combat_log
from combat_log import KEEP, CombatLog
from damage_match import WEAPON_BLADE, WEAPON_GUN, Hit
import dps_tracker

INFO = {"mission": "Nirvana: Trail?", "names": {0: "Eclair", 1: "Ciel"}, "npcs": [1], "localSlot": 0}


class CombatLogTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.folder = Path(folder.name) / "combat_logs"
        self.now = 1000.0
        real = combat_log.time
        clock = SimpleNamespace(time=lambda: 1.8e9 + self.now, monotonic=lambda: self.now, strftime=real.strftime, localtime=real.localtime)
        for target in (combat_log, dps_tracker):
            patcher = mock.patch.object(target, "time", clock)
            patcher.start()
            self.addCleanup(patcher.stop)
        self.log = CombatLog(self.folder)
        self.log.enabled = True
        self.dps = dps_tracker.Ge2rbDpsTracker(Path("."), self.log)
        self.dps._mmap = mock.Mock()
        self.hosting, self.hp = True, {5: 1000}

    def step(self, losses=(), sent=(), after=0.1):
        """A loss is `(hit, damage)`; without a hit it is poison."""
        self.now += after
        told = []
        for hit, damage in losses:
            left = max(0, self.hp[5] - damage)
            told.append((5, hit, self.hp[5], left, 0.0, hit is None, damage))
            self.hp[5] = left
        self.dps.take((self.hosting, list(self.hp.items())), told, [(5, hit, damage, 0.0) for hit, damage in sent])
        self.dps.poll({"names": INFO["names"], "localSlot": 0, "localTotalDmg": 1}, in_field=True)
        self.log.follow(INFO, [{"uid": 5, "name": "Garm", "maxHp": 1000}])

    def end(self) -> str:
        for _ in range(20):
            self.step()
        self.dps.freeze_as_last_hunt("x")
        return self.log.finish(self.dps.snapshot()).read_text(encoding="utf-8")

    def line(self, text: str, words: str) -> str:
        found = [line for line in text.splitlines() if words in line and line[:2].isdigit()]
        self.assertEqual(len(found), 1, (words, text))
        return " ".join(found[0].split())

    def test_every_hit_with_what_it_took_and_why(self):
        card = bytearray(84)
        card[0x4C - 8], card[0x52 - 8], card[0x0C - 8] = 0xCB, 15, 7
        self.step()
        self.step([(Hit(0, WEAPON_BLADE, 3, bytes(card)), 300)])
        self.step([(Hit(1, WEAPON_GUN, 0), 200), (None, 50)])
        self.step([(Hit(1), 900)])
        text = self.end()
        self.assertIn("Party: Eclair (you), Ciel (NPC)", text)
        self.assertIn("Eclair blade crit 300 Garm #5 1,000 -> 700 300 | tier=3 kind=3 move=CB flags=00 part=00000000 n=7", self.line(text, "tier=3"))
        self.assertIn("shot 200 Garm #5 700 -> 500 200", self.line(text, " shot "))
        self.assertIn("50 Garm #5 500 -> 450 50 poison", self.line(text, "that no hit put"))
        self.assertIn("Ciel ? 900 Garm #5 450 -> 0 450 last blow", self.line(text, "last blow"))
        self.assertIn("OK: everything the enemies lost was counted", text)

    def test_whose_the_poison_is(self):
        self.step()
        self.now += 0.1
        self.dps.take((True, [(5, 650)]), [(5, Hit(1, WEAPON_GUN, 3), 1000, 700, 0.0, False, 300, 0, 600), (5, None, 700, 650, 0.0, True, 50, 540, 540)])
        self.hp[5] = 650
        text = self.end()
        self.assertIn("Ciel shot crit 0 Garm #5 0 this hit put the poison", self.line(text, "put the poison, so"))
        self.assertIn("Ciel venom 50 Garm #5 700 -> 650 50 poison, of the player", self.line(text, "of the player whose"))
        self.assertIn("OK: everything", text)

    def test_what_the_game_undoes(self):
        self.step()
        self.step([(Hit(0), 300)], after=0.02)
        self.hp[5] = 1000
        text = self.end()
        self.assertIn("300 Garm #5 1,000 -> 700 0 UNDONE", self.line(text, "UNDONE"))
        self.assertIn("OK: everything", text)

    def test_hp_that_nobody_told_and_hp_given_back(self):
        self.step()
        self.hp[5] = 600
        for _ in range(5):
            self.step()
        self.hp[5] = 800
        text = self.end()
        self.assertIn("400 UNTOLD", self.line(text, "UNTOLD"))
        self.assertIn("600 -> 800 0 the enemy got HP back", self.line(text, "got HP back"))
        self.assertIn("OK: everything", text)

    def test_a_guest(self):
        self.hosting = False
        self.step()
        self.step(sent=[(Hit(0, WEAPON_BLADE, 0), 300), (Hit(0, WEAPON_BLADE, 0), 5000)])
        self.hp[5] = 200
        text = self.end()
        self.line(text, "GUEST")
        self.assertIn("300 Garm #5 300 your game's damage, and", self.line(text, "and the enemy did lose"))
        self.assertIn("5,000 Garm #5 500 your game's damage, cut", self.line(text, "cut to what"))
        self.assertIn("800 HP the enemy lost", self.line(text, "HP the enemy lost"))
        self.assertIn("OK: everything", text)

    def test_nothing_is_written_when_it_is_off_or_nothing_happened(self):
        self.step()
        self.assertIsNone(self.log.finish(self.dps.snapshot()))
        self.log.enabled = False
        self.step([(Hit(0), 300)])
        self.step(after=3)
        self.assertIsNone(self.log.finish(self.dps.snapshot()))
        self.assertFalse(self.folder.exists())

    def test_only_the_last_ones_are_kept(self):
        self.folder.mkdir(parents=True)
        mine = self.folder / "notes.txt"
        mine.write_text("not a log")
        for i in range(KEEP + 5):
            (self.folder / f"2026-01-{i // 24 + 1:02} {i % 24:02}-00-00 Old.txt").write_text("x")
        self.step()
        self.step([(Hit(0), 300)])
        self.end()
        self.assertEqual(len(list(self.folder.glob("20*.txt"))), KEEP)
        self.assertTrue(mine.exists())
        self.assertTrue(list(self.folder.glob("* Nirvana Trail.txt")))

    def test_a_folder_that_cannot_be_written_does_not_stop_the_meter(self):
        self.folder.write_text("a file in its place")
        self.step()
        self.step([(Hit(0), 300)])
        with self.assertLogs("norn", "ERROR"):
            self.step(after=3)
        self.step()
        self.assertEqual(self.dps.snapshot()["totalDamage"], 300)


if __name__ == "__main__":
    unittest.main()
