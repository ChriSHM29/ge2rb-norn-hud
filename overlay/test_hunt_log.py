"""Hunt history: what is saved, what counts as a record and how hunts compare. Never touches the real history."""
import json
from pathlib import Path
import sys
import tempfile
from types import SimpleNamespace
import unittest
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parent))

from starlette.testclient import TestClient

from damage_match import Hit
from hunt_log import MAX_HUNTS, HuntLog
import overlay_server as server


def hunt(dps, mission="m-1", counts=True, blade="Short Blade", **more):
    return {
        "missionId": mission, "mission": mission.upper(), "rank": 2, "blade": blade, "dps": dps, "elapsedSec": 90.0,
        "damage": int(dps * 90), "counts": counts, "members": [{"name": "You"}], "curve": [1, 2, 3], **more,
    }  # fmt: skip


class LogTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.path = Path(folder.name) / "hunt_history.json"
        self.log = HuntLog(self.path)

    def test_compares_with_the_best_of_the_same_mission(self):
        self.log.add(hunt(100))
        self.assertEqual((self.log.last_result["vsBest"], self.log.last_result["best"]), (None, False))
        self.log.add(hunt(900, mission="m-2"))
        self.assertIsNone(self.log.last_result["vsBest"])
        self.log.add(hunt(80))
        self.assertEqual((self.log.last_result["vsBest"], self.log.last_result["best"]), (-20, False))
        self.log.add(hunt(150))
        self.assertEqual((self.log.last_result["vsBest"], self.log.last_result["best"]), (50, True))
        self.assertEqual([h["best"] for h in self.log.view("m-1")["hunts"]], [True, False, False])

    def test_partial_hunts_are_kept_but_never_a_record(self):
        self.log.add(hunt(100))
        self.log.add(hunt(999, counts=False))
        self.assertEqual((self.log.last_result["vsBest"], self.log.last_result["best"]), (None, False))
        self.log.add(hunt(110))
        self.assertEqual(self.log.last_result["vsBest"], 10)
        self.assertEqual(self.log.view()["weapons"], [{"blade": "Short Blade", "hunts": 2, "average": 105.0, "best": 110}])

    def test_details_only_for_the_open_one(self):
        self.log.add(hunt(100, curve=[7]))
        self.log.add(hunt(50))
        view = self.log.view(open_id=2)
        self.assertNotIn("curve", view["hunts"][0])
        self.assertEqual((view["open"]["curve"], view["open"]["rivalCurve"], view["open"]["rivalDps"]), ([1, 2, 3], [7], 100))
        self.assertIsNone(self.log.view(open_id=9)["open"])
        self.assertEqual(self.log.view(open_id=None)["open"]["id"], 2)
        self.assertIsNone(self.log.view("nowhere", open_id=None)["open"])

    def test_survives_a_restart_and_a_damaged_file(self):
        self.log.add(hunt(100))
        self.assertEqual(HuntLog(self.path).view()["total"], 1)
        saved = json.loads(self.path.read_text())
        saved["hunts"] += [{"id": 5}, "x", None]
        self.path.write_text(json.dumps(saved))
        again = HuntLog(self.path)
        self.assertEqual(again.view()["total"], 1)
        self.assertEqual(again.add(hunt(1))["id"], 2)
        self.path.write_text("{oops")
        with self.assertLogs("norn", "ERROR"):
            self.assertEqual(HuntLog(self.path).view()["total"], 0)
        self.assertEqual(self.path.with_suffix(".damaged.json").read_text(), "{oops")

    def test_keeps_only_the_newest(self):
        with mock.patch.object(self.log, "_save"):
            for i in range(MAX_HUNTS + 5):
                self.log.add(hunt(i + 1))
        view = self.log.view(limit=1000)
        self.assertEqual((view["total"], view["hunts"][-1]["id"]), (MAX_HUNTS, 6))

    def test_highest_rank_played(self):
        self.assertEqual(self.log.top_rank(), 0)
        self.log.add(hunt(100, rank=5))
        self.log.add(hunt(100, rank=3))
        self.assertEqual(self.log.top_rank(), 5)

    def test_removing_one_moves_the_record(self):
        for dps in (100, 200, 150):
            self.log.add(hunt(dps))
        self.assertEqual(self.log.last_result["vsBest"], -25)
        self.assertTrue(self.log.remove(2))
        self.assertFalse(self.log.remove(2))
        self.assertEqual((self.log.last_result["vsBest"], self.log.last_result["best"]), (50, True))
        self.assertEqual(HuntLog(self.path).view()["total"], 2)


class PollTests(unittest.TestCase):
    """A whole hunt through the real poll loop, with a made-up game."""

    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        with mock.patch.object(server, "CONFIG_PATH", Path(folder.name) / "overlay_config.json"):
            self.st = server.OverlayBridgeState()
        self.now, self.in_field, self.pid, self.hits = 1000.0, False, 7, []
        self.hp = [10_000, 5_000]
        self.mission = self.st.missions[50]
        st = self.st
        st.reader = SimpleNamespace(
            poll_memory=lambda force_rescan=False: SimpleNamespace(
                has_active_mission=self.in_field, matched_mission=self.mission if self.in_field else None, raw_mission_id=5,
                raw_title="x", confidence=100, latency_ms=0.1, source="memory" if self.in_field else "memory_standby",
                detail="", game_running=bool(self.pid), pid=self.pid, pool_found=bool(self.pid),
            ),
            read_party_and_combat_meta=lambda: {"names": {0: "Me", 1: "Ciel"}, "localSlot": 0, "localTotalDmg": 1},
            read_equipped_gear=lambda: {"synced": True, "bladeClass": "Long Blade", "bladeName": "Test", "gunClass": "Blast"},
            read_combat_field_state=lambda preferred_aragami_ids=None: {
                "inField": self.in_field,
                "enemies": [{"uid": i, "hp": h, "maxHp": m} for i, (h, m) in enumerate(zip(self.hp, (10_000, 5_000)))]
                if self.in_field else [],
            },
            read_enemy_hp=lambda: (True, list(enumerate(self.hp))) if self.in_field else None,
            read_storage=lambda: None,
            read_arcs=lambda: None,
        )  # fmt: skip
        st.dps._mmap = mock.Mock()  # attached
        st.dps.drain_ring = lambda pid, game_ready=True: (self.hits, [], False)
        clock = mock.Mock(time=lambda: self.now, monotonic=lambda: self.now)
        for target in ("dps_tracker.time",):
            patcher = mock.patch(target, clock)
            patcher.start()
            self.addCleanup(patcher.stop)
        patcher = mock.patch.object(
            server, "get_ge2rb_window_info", lambda pid: {"hwnd": 1 if pid else 0, "rect": None, "foreground": True}
        )
        patcher.start()
        self.addCleanup(patcher.stop)

    def poll(self, *damage, after=1.0):
        self.now += after
        self.hits = []
        for slot, dmg in damage:
            enemy = 0 if self.hp[0] >= dmg else 1
            self.hits.append((enemy, Hit(slot), self.hp[enemy], self.hp[enemy] - dmg, 0.0, False, dmg))
            self.hp[enemy] -= dmg
        self.st.poll_once()

    def fight(self, rounds=30, mine=300, ally=200):
        self.in_field = True
        self.poll()
        for _ in range(rounds):
            self.poll((0, mine), (1, ally))

    def leave(self):
        self.in_field = False
        self.poll()
        self.hp = [10_000, 5_000]

    def saved(self):
        return self.st.hunts.view(open_id=self.st.hunts.last_result["id"])

    def test_a_finished_hunt_is_saved_once(self):
        self.poll()
        self.fight()
        self.leave()
        self.poll()
        got = self.saved()
        self.assertEqual(got["total"], 1)
        one = got["open"]
        self.assertEqual((one["missionId"], one["mission"], one["blade"]), (self.mission["id"], self.mission["name"], "Long Blade"))
        self.assertEqual((one["damage"], one["counts"], sum(one["curve"])), (9000, True, 9000))
        self.assertEqual([m["name"] for m in one["members"]], ["Me", "Ciel"])
        self.assertEqual(one["elapsedSec"], 29.0)
        self.assertEqual(self.st.dps.last_hunt_mission, self.mission["name"])
        self.assertEqual(self.st.snapshot()["lastHunt"]["id"], one["id"])
        # In and out again without a hit
        self.in_field = True
        self.poll()
        self.leave()
        self.assertEqual(self.saved()["total"], 1)

    def test_hunts_that_do_not_count(self):
        self.fight()  # the overlay was opened in the middle of it
        self.leave()
        self.assertFalse(self.saved()["open"]["counts"])
        self.fight(rounds=17, mine=100, ally=100)  # left with most of the enemy HP
        self.leave()
        self.assertFalse(self.saved()["open"]["counts"])
        self.fight()  # the game closed
        self.pid = None
        self.poll()
        self.assertEqual((self.saved()["total"], self.saved()["open"]["counts"]), (3, False))

    def test_too_short_or_turned_off(self):
        self.st.hunts.last_result["vsBest"] = 40  # of an earlier hunt
        self.poll()
        self.fight(rounds=5)
        self.leave()
        self.assertTrue(self.st.dps.is_last_hunt)
        self.assertIsNone(self.st.hunts.last_result["vsBest"])
        self.st.config["showHunts"] = False
        self.fight()
        self.leave()
        self.assertEqual(self.saved()["total"], 0)

    def test_requests(self):
        for dps in (100, 200):
            self.st.hunts.add(hunt(dps, mission=self.mission["id"]))
        self.st.hunts.add(hunt(5, mission="other"))
        self.st.active_mission_id = self.mission["id"]
        with mock.patch.object(server, "state", self.st):
            client = TestClient(server.app, base_url="http://127.0.0.1:17420")
            self.assertEqual(client.get("/api/hunts?open=zz&limit=-1").json()["total"], 3)
            self.assertEqual(client.get("/api/hunts?here=1&limit=1&open=1").json()["open"]["vsBest"], -50)
            self.st._hunt = {"full": True}
            client.post("/api/dps/reset")
            self.assertFalse(self.st._hunt["full"])
            client.post("/api/hunts/delete", json={"id": 2})
            self.assertEqual(client.get("/api/hunts?here=1").json()["total"], 1)


if __name__ == "__main__":
    unittest.main()
