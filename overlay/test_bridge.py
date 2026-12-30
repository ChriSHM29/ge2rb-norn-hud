"""Settings storage, local-only access and the poll loop. Nothing here touches the real settings."""
import json
from pathlib import Path
import sys
import tempfile
from types import SimpleNamespace
import unittest
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parent))

from starlette.testclient import TestClient
from starlette.websockets import WebSocketDisconnect

from config_store import ConfigStore
import overlay_server as server


class Isolated(unittest.TestCase):
    def setUp(self):
        self.dir = tempfile.TemporaryDirectory()
        self.path = Path(self.dir.name) / "overlay_config.json"
        self.addCleanup(self.dir.cleanup)
        self.addCleanup(setattr, server.state, "store", server.state.store)
        server.state.store = ConfigStore(self.path)


class StoreTests(Isolated):
    def test_saves_only_changes_and_reads_them_back(self):
        store = ConfigStore(self.path)
        self.assertTrue(store.save({"a": 1}))
        self.assertFalse(store.save({"a": 1}))
        self.assertTrue(store.save({"a": 2}))
        self.assertEqual(ConfigStore(self.path).load(), {"a": 2})
        self.assertEqual([p.name for p in self.path.parent.iterdir()], ["overlay_config.json"])

    def test_damaged_file_is_kept_aside(self):
        for text in ('{"uiStyle": "perim', "", "[1]"):
            self.path.write_text(text, encoding="utf-8")
            with self.assertLogs("norn", "ERROR"):
                self.assertEqual(ConfigStore(self.path).load(), {})
            self.assertEqual(self.path.with_suffix(".damaged.json").read_text(encoding="utf-8"), text)

    def test_wrong_types_fall_back_to_the_default(self):
        self.path.write_text(json.dumps({"hotkeys": "F8", "uiScale": 1, "compact": "yes", "uiStyle": "tactical"}))
        cfg = server.state._load_config()
        self.assertEqual(cfg["hotkeys"]["combat"], "F8")
        self.assertEqual((cfg["uiScale"], cfg["compact"], cfg["uiStyle"]), (1, False, "tactical"))

    def test_a_tab_turned_off_is_left(self):
        self.path.write_text(json.dumps({"prepTab": "builds", "showBuilds": False}))
        self.assertEqual(server.state._load_config()["prepTab"], "mission")
        self.path.write_text(json.dumps({"prepTab": "builds", "showPlanner": False}))
        self.assertEqual(server.state._load_config()["prepTab"], "builds")
        self.path.write_text(json.dumps({"prepTab": "skills", "showSkills": True}))  # a tab until v2.9
        self.assertEqual(server.state._load_config()["prepTab"], "mission")

    def test_a_hidden_meter_from_before_is_off(self):
        self.path.write_text(json.dumps({"showDps": False, "dpsEnabled": True}))
        self.assertFalse(server.state._load_config()["dpsEnabled"])

    def test_first_screen_only_for_a_new_install(self):
        self.assertFalse(server.state._load_config()["welcomed"])
        self.path.write_text(json.dumps({"uiStyle": "tactical"}))  # Settings from before it existed
        self.assertTrue(server.state._load_config()["welcomed"])
        self.path.write_text(json.dumps({"welcomed": False}))  # Closed without answering
        self.assertFalse(server.state._load_config()["welcomed"])

    def test_meter_waits_for_the_first_screen(self):
        self.addCleanup(setattr, server.state, "config", server.state.config)
        server.state.config = server.state._load_config()
        with mock.patch.object(server.state.dps, "set_enabled") as switch:
            client = TestClient(server.app, base_url="http://127.0.0.1:17420")
            server.state.apply_dps_switch()
            client.post("/api/config", json={"dpsEnabled": True})
            told = client.post("/api/config", json={"welcomed": True}).json()
            client.post("/api/config", json={"dpsEnabled": False})
        self.assertEqual([c.args[0] for c in switch.call_args_list], [False, False, True, False])
        self.assertTrue(json.loads(self.path.read_text())["welcomed"])
        self.assertEqual((told["welcomed"], told["checkUpdates"], told["updateSkipped"]), (True, True, ""))

    def test_same_mission_is_not_saved_on_every_poll(self):
        st = server.state
        mission = st.missions[50]
        result = SimpleNamespace(
            has_active_mission=True, matched_mission=mission, raw_mission_id=5, raw_title=mission["name"],
            confidence=100, latency_ms=0.1, source="memory", detail="", game_running=False, pid=None, pool_found=False,
        )  # fmt: skip
        real, writes = st.store.save, []
        st.store.save = lambda values: writes.append(real(values))
        st.dps.set_enabled(False)
        self.addCleanup(setattr, st.reader, "poll_memory", st.reader.poll_memory)
        st.reader.poll_memory = lambda force_rescan=False: result
        for _ in range(20):
            st.poll_once()
        self.assertEqual(sum(writes), 1)
        window = {"hwnd": 1, "rect": [0, 0, 1280, 720], "foreground": True}
        with mock.patch.object(server, "get_ge2rb_window_info", lambda pid: window):
            self.assertTrue(st.poll_once())
            self.assertFalse(st.poll_once())
            window = {**window, "rect": [50, 0, 1330, 720]}
            self.assertTrue(st.poll_once(), "a moved game window must reach the overlay")


class AccessTests(Isolated):
    def client(self, host="127.0.0.1:17420"):
        return TestClient(server.app, base_url=f"http://{host}")

    def test_other_pages_are_refused(self):
        for origin in ("https://example.com", "null", "https://127.0.0.1.example.com"):
            sent = {"origin": origin}
            self.assertEqual(self.client().get("/api/bridge", headers=sent).status_code, 403, origin)
            self.assertEqual(self.client().post("/api/config", content="{}", headers=sent).status_code, 403, origin)
            with self.assertRaises(WebSocketDisconnect):
                with self.client().websocket_connect("ws://127.0.0.1:17420/ws/telemetry", headers=sent):
                    pass

    def test_a_domain_pointed_at_this_computer_is_refused(self):
        self.assertEqual(self.client("evil.example:17420").get("/api/state").status_code, 403)

    def test_find_answers_every_group(self):
        found = self.client().get("/api/find", params={"q": "hannibal"}).json()
        self.assertEqual(found["query"], "hannibal")
        self.assertEqual(set(found["totals"]), {"arcs", "gear", "skills", "materials", "craft", "missions"})
        self.assertGreater(len(found["missions"]), 0)
        self.assertFalse(found["known"])  # no save read: it must not say that you have none

    def test_own_windows_and_local_pages_work(self):
        self.assertEqual(self.client().get("/api/bridge").json()["app"], "norn-bridge")
        page = {"origin": "http://localhost:5173"}
        reply = self.client().get("/api/bridge", headers=page)
        self.assertEqual(reply.headers["access-control-allow-origin"], page["origin"])
        with self.client().websocket_connect("ws://127.0.0.1:17420/ws/telemetry") as ws:
            self.assertEqual(ws.receive_json()["type"], "state")


if __name__ == "__main__":
    unittest.main()
