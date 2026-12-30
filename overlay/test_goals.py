import json
import sys
import tempfile
import unittest
from collections import Counter
from pathlib import Path
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parent))
from build_advisor import BUILDS, EXTRAS, STYLE_EXTRAS, BuildAdvisor
from craft_planner import CraftPlanner
from goals import Goals

planner = CraftPlanner(Path(__file__).resolve().parent.parent / "src" / "data" / "planner.json")
ID = {(v[0], v[1]): k for k, v in planner.items.items()}
SKILL = {v[0]: k for k, v in reversed(planner.skills.items())}
SKY, SUN = ID["Sky Jaw", "Blade"], ID["Sunlight Jaw", "Blade"]
MEDIC = SKILL["Medic"]


def mats(item_id):
    return Counter({i: n for i, n in planner.recipes[item_id][0]["mats"]})


def arc(slot, name, *skills, item=1):
    return {"id": item, "name": name, "category": 14, "sub": 0, "order": 0, "slot": slot, "rank": 5,
            "stats": [100, 0, 0, 0, 0, 0, 0], "equipped": False, "skills": [(SKILL[s], lv) for s, lv in skills]}  # fmt: skip


def left(skill, level, category=14, sub=0):
    """An Abandoned God Arc."""
    return {"category": category, "sub": sub, "skill": SKILL[skill], "level": level}


class SkillGoalTests(unittest.TestCase):
    def setUp(self):
        self.goals = Goals(planner)
        self.goals.mark("skills", [MEDIC], True)

    def look(self, *gear):
        return [(a["title"], a["name"], a["kind"]) for a in self.goals.check(Counter(), list(gear))]

    def test_announces_a_new_piece_with_the_skill_once(self):
        self.assertEqual(self.look(arc(1, "Knife")), [])
        got = [arc(1, "Knife"), arc(2, "Healer", ("Medic", 7))]
        self.assertEqual(self.look(*got), [("SKILL OBTAINED", "Medic Lv7", "Healer")])
        self.assertEqual(self.look(*got), [])

    def test_what_you_already_had_is_not_news(self):
        self.assertEqual(self.look(arc(1, "Healer", ("Medic", 7))), [])
        self.assertEqual(self.look(arc(1, "Healer", ("Medic", 7)), arc(2, "Other")), [])

    def test_a_better_level_and_a_fused_skill_are_news(self):
        self.look(arc(1, "Healer", ("Medic", 3)), arc(2, "Knife"))
        self.assertEqual(self.look(arc(1, "Healer", ("Medic", 10)), arc(2, "Knife")), [("SKILL OBTAINED", "Medic Lv10", "Healer")])
        self.assertEqual(len(self.look(arc(1, "Healer", ("Medic", 10)), arc(2, "Knife", ("Medic", 5)))), 1)

    def test_upgrading_the_piece_that_had_it_is_not_news(self):
        self.look(arc(1, "Sky Jaw", ("Medic", 5), item=SKY))
        self.assertEqual(self.look(arc(8, "Sunlight Jaw", ("Medic", 5), item=SUN)), [])

    def test_a_bundle_that_contains_it_counts(self):
        bundle = next(s for s, (_, _, e) in planner.skills.items() if len(e) > 1 and planner.skills[MEDIC][2][0] in e)
        gear = {**arc(3, "Bundle"), "skills": [(bundle, 10)]}
        self.look()
        self.assertEqual([a[0] for a in self.look(gear)], ["SKILL OBTAINED"])

    def test_survives_a_restart(self):
        self.look(arc(1, "Knife"))
        self.goals = Goals(planner, json.loads(json.dumps(self.goals.dump())))
        self.assertEqual(len(self.look(arc(1, "Knife"), arc(2, "Healer", ("Medic", 7)))), 1)

    def test_an_abandoned_god_arc_is_news_when_it_is_the_best_of_its_class(self):
        def look(*arcs):
            return [(a["title"], a["name"], a["kind"]) for a in self.goals.check(Counter(), [], arcs=list(arcs))]

        first = left("Medic", 5)
        self.assertEqual(look(first), [])  # you already had it
        self.assertEqual(look(first, left("Medic", 3)), [])
        self.assertEqual(look(first, left("Medic", 9, sub=2)), [("SKILL FOUND", "Medic Lv9", "Abandoned God Arc · Melee Weapon")])
        self.goals = Goals(planner, json.loads(json.dumps(self.goals.dump())))
        self.assertEqual(look(), [])  # a save that is loading does not forget them
        self.assertEqual(look(first, left("Medic", 9)), [])
        self.assertEqual(look(first, left("Medic", 9), left("Medic", 1, 16, 2))[0][2], "Abandoned God Arc · Shield")

    def test_what_older_versions_kept_by_class_is_not_news(self):
        saved = {"skills": [{"id": MEDIC, "on": [], "found": {"Short Blade": 4, "Long Blade": 9, "Shield": 3}}]}
        goals = Goals(planner, saved)
        self.assertEqual(goals.found[MEDIC], {"Melee Weapon": 9, "Shield": 3})
        self.assertEqual(goals.check(Counter(), [], arcs=[left("Medic", 9, sub=1), left("Medic", 3, 16, 0)]), [])

    def test_view(self):
        gear = [arc(1, "Healer", ("Medic", 7)), arc(2, "Nurse", ("Medic", 9))]
        row = self.goals.view(Counter(), gear, True)["skills"][0]
        self.assertEqual((row["level"], row["count"], row["best"]), (9, 2, "Nurse"))


class AbandonedArcTests(unittest.TestCase):
    advisor = BuildAdvisor(planner)

    def arcs(self, gear, *arcs, build="melee"):
        out = self.advisor.recommend(build, gear, Counter(), arcs=list(arcs))
        return {s["name"]: s["arc"] for s in out["skills"]}, out["final"]["installs"]

    def test_fits_any_gear_of_its_category_and_no_other(self):
        """Tried in the game: a Long Blade one goes into a Variant Scythe."""
        knife = arc(1, "Knife", ("Melee ATK", 10))
        got, _ = self.arcs([knife], left("Combo Master", 6), left("Athlete", 9, 15), left("Combo Master", 8, sub=1))
        self.assertEqual((got["Combo Master"]["piece"], got["Combo Master"]["level"], got["Combo Master"]["over"]), ("Knife", 8, ""))
        self.assertEqual((got["Combo Master"]["kind"], got["Combo Master"]["list"]), ("Long Blade", "Melee Weapon"))
        self.assertEqual((got["Athlete"]["piece"], got["Athlete"]["list"]), ("", "Gun"))
        self.assertIsNone(got["Stamina"])
        self.assertIsNone(got["Melee ATK"])  # already at Lv10

    def test_free_slots_are_shared_and_the_least_useful_skill_goes(self):
        knife = arc(1, "Knife", ("Melee ATK", 10), ("Medic", 10), ("Burst: Melee ATK", 10))
        got, _ = self.arcs([knife], left("Combo Master", 10), left("All Out Attack", 10))
        self.assertEqual(sorted((got["Combo Master"]["over"], got["All Out Attack"]["over"])), ["", "Medic"])

    def test_installs_come_most_useful_first_with_what_they_add(self):
        knife = arc(1, "Knife", ("Melee ATK", 10), ("Athlete", 4))
        mine = [left("Stamina", 5), left("Strategic Blow", 8)]
        steps = self.advisor.recommend("melee", [knife], Counter(), arcs=mine)["installs"]
        self.assertEqual([s["arc"]["name"] for s in steps], ["Strategic Blow", "Stamina"])
        self.assertEqual({a["name"]: a["level"] for a in steps[0]["adds"]}, {"All Out Attack": 8, "Athlete": 6})  # 4 + 8 stops at Lv10
        self.assertEqual((steps[1]["slot"], steps[1]["adds"]), ("BLADE", [{"name": "Stamina", "level": 5}]))
        self.assertEqual(self.advisor.recommend("melee", [knife], Counter())["installs"], [])

    def test_does_not_replace_something_better(self):
        knife = arc(1, "Knife", ("Melee ATK", 10), ("Combo Master", 10), ("Burst: Melee ATK", 10), ("All Out Attack", 10))
        self.assertIsNone(self.arcs([knife], left("Stamina", 10))[0]["Stamina"])

    def test_a_compound_skill_counts_for_all_it_contains(self):
        got, _ = self.arcs([arc(1, "Knife")], left("Strategic Blow", 8))
        self.assertEqual(got["All Out Attack"], got["Athlete"])
        self.assertEqual(got["Athlete"]["name"], "Strategic Blow")

    def test_end_game_installs_know_the_ones_you_have(self):
        knife = arc(1, "Knife")
        install = next(i for i in self.arcs([knife])[1] if i["slot"] == "BLADE")
        self.assertIsNone(install["arc"])
        mine = left(install["name"], 9, sub=3)
        same = next(i for i in self.arcs([knife], mine)[1] if i["id"] == install["id"])
        self.assertEqual((same["arc"]["level"], same["arc"]["piece"]), (9, ""))

    def test_the_only_one_wanted_by_both_sets_is_marked_in_both(self):
        """Installing uses it up. Seen with a single Burst: Combo Master in a real save."""
        knife = arc(1, "Knife")

        def both(*mine, gear=knife):
            out = self.advisor.recommend("melee", [gear], Counter(), arcs=list(mine))
            now = next((s["arc"] for s in out["installs"] if s["arc"]["name"] == name), None)
            return now, next(i for i in out["final"]["installs"] if i["name"] == name)["arc"], out["final"]["slots"][0]["part"]

        name = next(i["name"] for i in self.arcs([knife])[1] if i["slot"] == "BLADE" and i["name"] in ("Burst: Combo Master", "Burst: Upgrade Blood Arts", "Melee Attack Speed"))
        now, later, part = both(left(name, 9), left(name, 5))
        self.assertEqual((now["piece"], now["wantedFor"], now["wantedRank"]), ("Knife", part["name"], part["rank"]))
        self.assertEqual(later["usedOn"], "Knife")
        now, later, _ = both(left(name, 9), left(name, 9, sub=1))  # one for each set
        self.assertFalse("wantedFor" in now or "usedOn" in later)
        now, later, _ = both(left(name, 9, 16))  # a shield one is of no use to the blade
        self.assertIsNone(later)

    def test_search_joins_the_classes_of_a_category(self):
        gear = [{**arc(1, "Knife"), "equipped": True}]
        rows = planner.arcs_with([MEDIC], [left("Medic", 9, sub=2), left("Medic", 4), left("Medic", 4), left("HP", 9)], gear)
        self.assertEqual([(r["kind"], r["level"], r["count"], r["worn"]) for r in rows], [("Buster Blade", 9, 1, "Knife"), ("Short Blade", 4, 2, "Knife")])
        both = [left("Medic", 9, sub=2), left("Medic", 4, 16)]
        self.assertEqual([r["list"] for r in planner.arcs_with([MEDIC], both, gear, cls="Long Blade")], ["Melee Weapon"])


class GearGoalTests(unittest.TestCase):
    def setUp(self):
        self.goals = Goals(planner)
        self.goals.mark("gear", [SUN], True)

    def test_announces_each_craft_on_the_way(self):
        names = lambda stock, **kw: [a["name"] for a in self.goals.check(stock, [], **kw)]  # noqa: E731
        self.assertEqual(names(Counter()), [])
        self.assertEqual(names(mats(SKY)), ["Sky Jaw"])
        self.assertEqual(names(mats(SKY)), [])
        self.assertEqual(names(mats(SUN) + Counter({SKY: 1})), ["Sunlight Jaw"])
        row = self.goals.view(Counter({SUN: 1}), [], True)["gear"][0]
        self.assertTrue(row["done"])

    def test_the_planner_announces_its_own_target(self):
        self.assertEqual(self.goals.check(mats(SKY), [], SKY), [])

    def test_view_points_to_the_next_craft(self):
        row = self.goals.view(mats(SKY), [], True)["gear"][0]
        self.assertEqual((row["steps"], row["nextId"], row["ready"], row["doneCount"]), (2, SKY, True, row["total"]))
        self.assertFalse(self.goals.view(mats(SKY), [], False)["gear"][0]["ready"])

    def test_remove_and_bad_input(self):
        for kind, ids in (("gear", ["x", None, -1, True]), ("other", [SKY]), ("gear", SKY), (None, None), ([], [SKY])):
            self.goals.mark(kind, ids, True)
        self.assertEqual(list(self.goals.gear), [SUN])
        self.goals.mark("gear", [SUN, SKY], False)
        self.assertFalse(self.goals)

    def test_a_damaged_file_does_not_break_it(self):
        for saved in (None, [], {"gear": 5}, {"gear": [1, {"id": "x"}, {}], "skills": [{"id": MEDIC, "on": "?"}, {"id": [1]}]}):
            Goals(planner, saved).check(Counter(), [])


class FinalBuildTests(unittest.TestCase):
    advisor = BuildAdvisor(planner)

    def final(self, build="melee", stock=None, **kw):
        out = self.advisor.recommend(build, [], stock or Counter(), **kw)
        return out["final"], out

    def test_every_style_has_a_complete_set_without_a_save(self):
        for build in BUILDS:
            final, out = self.final(build)
            self.assertTrue(all(s["part"] for s in final["slots"][:3]), build)
            self.assertGreater(sum(s["final"] for s in out["skills"]), 0)

    def test_it_is_better_than_any_single_swap(self):
        self.final("tank", blade="Long Blade", gun="Blast")
        final = self.advisor.final_sets["tank", "Long Blade", "Blast", ""]
        weights = {self.advisor.effect_of[n]: w for n, w in BUILDS["tank"]["skills"].items()}
        score = self.advisor._score(final, weights)
        for i, (_, rank, _, _) in planner.gear.items():
            g = self.advisor._candidate(self.advisor._game_item(i), BUILDS["tank"], 99)
            cls = planner.gear_class(g)
            for k, cat in enumerate((14, 15, 16, 17, 17)):
                if g["category"] != cat or (cat == 14 and cls != "Long Blade") or (cat == 15 and cls != "Blast"):
                    continue
                if cat == 17 and final[7 - k] and final[7 - k]["id"] == i:
                    continue
                self.assertLessEqual(self.advisor._score([*final[:k], g, *final[k + 1 :]], weights), score + 1e-6)

    def test_a_compound_skill_takes_one_slot_and_gives_everything_inside(self):
        blade = SKILL["Justice Blade"]
        gives = {planner.skills[planner.effect_skill[e]][0]: lv for e, lv in planner.effects([(blade, 10)]).items()}
        self.assertEqual(gives, {"Burst: Melee ATK": 10, "Melee ATK": 10, "Melee Attack Specialist": 10, "Combo Master": 10})
        four = [s for s, (_, _, e) in planner.skills.items() if len(e) == 4 and all(p > 0 for _, p in e)]
        full = {}  # 4 slots x 4 skills
        for s in four:
            if len(full) < 4 and not any(planner.effects([(s, 10)]).keys() & planner.effects([(f, 10)]).keys() for f in full):
                full[s] = 10
        self.assertEqual(len(planner.effects(list(full.items()))), 16)
        self.assertEqual(planner.skill_level(SKILL["Combo Master"], [(blade, 6)]), 6)
        self.assertEqual(planner.skill_level(blade, [(SKILL["Melee ATK"], 10)]), 0)

    def test_installs_fit_in_the_slots_and_improve_the_set(self):
        for build in BUILDS:
            final, out = self.final(build)
            used = Counter(i["slot"] for i in final["installs"])
            self.assertLessEqual(max(used.values(), default=0), 4)
            self.assertLessEqual(used.keys(), {"BLADE", "GUN", "SHIELD"})
            free = {s["slot"]: 4 - len(s["part"]["skills"]) for s in final["slots"][:3]}
            filled = Counter(i["slot"] for i in final["installs"] if not i["replaces"])
            self.assertTrue(all(filled[s] <= free[s] for s in filled), build)
            weights = {self.advisor.effect_of[n]: w for n, w in BUILDS[build]["skills"].items()}
            before = self.advisor.final_sets[build, "", "", ""]
            levels = lambda parts: sum(s["final"] * weights[self.advisor.effect_of[s["name"]]] for s in self.advisor._levels(weights, [], [], parts))  # noqa: E731
            self.assertGreaterEqual(sum(s["final"] * weights[self.advisor.effect_of[s["name"]]] for s in out["skills"]), levels(before))

    def test_extras_only_use_slots_that_stay_free(self):
        self.assertEqual({n for x in (EXTRAS, *STYLE_EXTRAS.values()) for n in x} - self.advisor.effect_of.keys(), set())
        for build in BUILDS:
            installs = self.final(build)[0]["installs"]
            self.assertFalse([i for i in installs if i["extra"] and i["replaces"]])
            self.assertEqual(len({i["id"] for i in installs}), len(installs))

    def test_only_unit_skills_cannot_be_installed(self):
        names = {planner.skills[s][0] for s in self.advisor.installable}
        # Seen installed on real gear: a support skill, one no gear has and a gear-specific one
        self.assertTrue({"Justice Blade", "Medic", "Abndoned Arc Rare Up", "Burst: Enemy HP Vision", "War Cry"} <= names)
        self.assertFalse(names & {"Command Boost", "Agitator"})

    def test_respects_class_and_element(self):
        blade = self.final(blade="Short Blade", element="Freeze")[0]["slots"][0]["part"]
        self.assertEqual((blade["kind"], "Freeze" in blade["elements"]), ("Short Blade", True))

    def test_steps_start_from_what_you_own(self):
        slot = next(s for s in self.final()[0]["slots"] if len(s["steps"]) > 1)
        steps = [s["id"] for s in slot["steps"]]
        self.assertEqual((steps[-1], slot["part"]["plan"]["id"]), (slot["part"]["id"], steps[0]))
        again, _ = self.final(stock=Counter({steps[0]: 1}))
        self.assertEqual([s["id"] for s in again["slots"][0 if slot["slot"] == "BLADE" else 1 if slot["slot"] == "GUN" else 2]["steps"]], steps[1:])
        done, _ = self.final(stock=Counter({s["part"]["id"]: 1 for s in again["slots"] if s["part"]}))
        self.assertEqual(done["owned"], done["total"])

    def test_offers_the_upgrade_of_what_you_own_when_it_is_almost_as_good(self):
        plasma, platinum = ID["Apega Plasma", "Gun"], ID["Apega Platinum", "Gun"]
        self.assertNotIn(plasma, planner.path_to(platinum, Counter()))  # another branch
        gun = {**arc(1, "Apega Plasma", item=plasma), "category": 15, "rank": 11}
        out = self.advisor.recommend("melee", [gun], Counter({plasma: 1}), "Boost Hammer", "Sniper")
        slot = out["final"]["slots"][1]
        self.assertEqual(slot["part"]["name"], "Apega Platinum")
        self.assertEqual({k: slot["closer"][k] for k in ("name", "from", "steps")}, {"name": "Apega Solar Core", "from": "Apega Plasma", "steps": 2})
        self.assertIsNone(self.final("melee", blade="Boost Hammer", gun="Sniper")[0]["slots"][1]["closer"])

    def test_every_path_can_be_crafted_in_order(self):
        for item in planner.gear:
            stock = Counter()
            steps = planner.path_to(item, stock)
            if not planner.can_start(steps, stock):  # story weapons upgraded from the one you are given
                continue
            for step in steps:
                self.assertTrue(any(r["baseOwned"] for r in planner._routes(step, stock)), planner.name(item))
                stock[step] = 1

    def test_key_skills_say_how_the_final_set_gets_them(self):
        for build in BUILDS:
            final, out = self.final(build, blade="Variant Scythe", gun="Sniper")
            pieces = {s["part"]["id"]: s for s in final["slots"] if s["part"]}
            for skill in out["skills"]:
                source = skill["source"]
                self.assertEqual(source is not None, skill["final"] > 0, (build, skill["name"]))
                if source and source["kind"] == "craft":
                    self.assertIn(skill["name"], [h["name"] for h in pieces[source["id"]]["part"]["helps"]])
                    self.assertEqual((source["steps"], source["nextId"]), (len(pieces[source["id"]]["steps"]), pieces[source["id"]]["steps"][0]["id"]))
                elif source:
                    self.assertIn(source["id"], [i["id"] for i in final["installs"]])
        # A piece of the set that you own already is not a craft
        blade = next(s["part"]["id"] for s in self.final("melee")[0]["slots"] if s["slot"] == "BLADE")
        kinds = {s["source"]["kind"] for s in self.final("melee", Counter({blade: 1}))[1]["skills"] if s["source"] and s["source"]["id"] == blade}
        self.assertEqual(kinds, {"own"})

    def test_line_shows_where_a_piece_comes_from(self):
        plasma, platinum, solar = (ID[n, "Gun"] for n in ("Apega Plasma", "Apega Platinum", "Apega Solar Core"))
        look = lambda line: [(p["name"], p["state"]) for p in line["pieces"]]
        line = planner.line(platinum, Counter({plasma: 1}))
        self.assertEqual(look(line), [("Apega", "next"), ("Apega II", "todo"), ("Apega Silver", "todo"), ("Apega Platinum", "todo")])
        self.assertEqual((line["left"], line["fresh"], line["branch"]), (4, True, ["Apega Plasma"]))
        line = planner.line(solar, Counter({plasma: 1}))
        self.assertEqual(look(line)[-3:], [("Apega Plasma", "yours"), ("Apega Solar", "next"), ("Apega Solar Core", "todo")])
        self.assertEqual((line["left"], line["fresh"], line["branch"]), (2, False, []))
        done = planner.line(solar, Counter({solar: 1}))
        self.assertEqual((done["left"], look(done)[-1]), (0, ("Apega Solar Core", "yours")))
        self.assertTrue(all(s == "past" for _, s in look(done)[:-1]))

    def test_line_of_a_story_weapon_starts_at_the_one_you_are_given(self):
        lunar = ID["Lunar Howl", "Blade"]
        line = planner.line(lunar, Counter())
        self.assertEqual([(p["name"], p["state"]) for p in line["pieces"]], [("Brutal Howl", "given"), ("Flashing Howl", "next"), ("Lunar Howl", "todo")])
        given = line["pieces"][0]["id"]
        self.assertEqual([p["state"] for p in planner.line(lunar, Counter({given: 1}))["pieces"]], ["yours", "next", "todo"])

    def test_every_line_is_a_chain_of_upgrades(self):
        for item in planner.gear:
            pieces = [p["id"] for p in planner.line(item, Counter())["pieces"]]
            if item in planner.recipes:
                self.assertEqual(pieces[-1], item)
            for base, up in zip(pieces, pieces[1:]):
                self.assertIn(up, planner.upgrades[base], planner.name(item))

    def test_where_to_get_a_skill(self):
        rows = planner.where_to_get([MEDIC], Counter())
        self.assertTrue(rows and all(r["gives"][0]["level"] > 0 for r in rows))
        self.assertEqual(rows[0]["steps"], 1)
        self.assertTrue(all(r["kind"] == "Sniper" for r in planner.where_to_get([MEDIC], Counter(), "Gun", "Sniper")))

    def test_typing_reaches_skills_you_do_not_have(self):
        found = planner.skill_search([arc(1, "Knife")], [], "medic")
        self.assertIn("Medic", [s["name"] for s in found["others"]])
        self.assertNotIn("Medic", [s["name"] for s in planner.skill_search([arc(1, "A", ("Medic", 5))], [], "medic")["others"]])


class ServerTests(unittest.TestCase):
    def test_without_a_save_builds_follow_the_last_weapons(self):
        import asyncio
        from types import SimpleNamespace

        import overlay_server as srv

        with mock.patch.object(srv.state, "gear", []), mock.patch.dict(srv.state.config, blade="Variant Scythe", gun="Sniper"):
            with mock.patch.object(srv.state, "_read_storage"):
                request = SimpleNamespace(query_params={"build": "melee", "blade": "auto", "gun": "auto"})
                out = json.loads(asyncio.run(srv.api_builds(request)).body)
        self.assertEqual((out["blade"], out["gun"], out["final"]["slots"][0]["part"]["kind"]), ("Variant Scythe", "Sniper", "Variant Scythe"))

    def test_goal_is_saved_and_announced(self):
        import overlay_server as srv

        with tempfile.TemporaryDirectory() as tmp, mock.patch.object(srv, "CONFIG_PATH", Path(tmp) / "c.json"):
            state = srv.OverlayBridgeState()
            gear = [arc(1, "Knife")]
            state.reader.read_storage = lambda: ({SKY: 1}, list(gear))
            state.mark_goal({"kind": "skills", "ids": [MEDIC], "on": True})
            state.save_config()
            self.assertEqual(state.planner_alert["seq"], 0)
            gear.append(arc(2, "Healer", ("Medic", 7)))
            state._stock_read_at = 0.0
            with mock.patch.object(srv.time, "monotonic", return_value=100.0):
                self.assertTrue(state._poll_planner(True))
            alert = state.snapshot()["plannerAlert"]
            self.assertEqual((alert["seq"], alert["title"], alert["kind"]), (1, "SKILL OBTAINED", "Healer"))
            self.assertEqual(state.snapshot()["goals"]["skills"][0]["level"], 7)
            self.assertEqual(list(srv.OverlayBridgeState().goals.skills), [MEDIC])
            state.reader.read_storage = lambda: None  # title screen: nothing is announced or forgotten
            state._read_storage()
            state._refresh_plan()
            self.assertEqual(state.planner_alert["seq"], 1)

    def test_installing_a_skill_refreshes_the_open_tab(self):
        import overlay_server as srv

        plasma = ID["Apega Plasma", "Gun"]
        with tempfile.TemporaryDirectory() as d:
            with mock.patch.object(srv, "CONFIG_PATH", Path(d) / "overlay_config.json"):
                state = srv.OverlayBridgeState()
            for planner_on in (True, False):
                state.config.update(prepTab="builds", showPlanner=planner_on)
                looks = [[], [(MEDIC, 5)], [(MEDIC, 5)]]
                told = []
                for skills in looks:
                    gun = {**arc(1, "Apega Plasma", item=plasma), "skills": skills}
                    with mock.patch.object(state.reader, "read_storage", return_value=({plasma: 1}, [gun])):
                        state._stock_read_at = 0
                        told.append((state._poll_planner(True), state.snapshot()["storageVersion"]))
                self.assertEqual([changed for changed, _ in told], [True, True, False], planner_on)
                self.assertEqual(told[1][1] - told[0][1], 1)
            state.config.update(prepTab="mission")
            state._stock_read_at = 0
            self.assertFalse(state._poll_planner(True))  # nothing shows or follows it

    def test_a_step_opened_from_a_goal_keeps_the_whole_line(self):
        import overlay_server as srv

        first, platinum = ID["Apega", "Gun"], ID["Apega Platinum", "Gun"]
        with tempfile.TemporaryDirectory() as d:
            with mock.patch.object(srv, "CONFIG_PATH", Path(d) / "overlay_config.json"):
                state = srv.OverlayBridgeState()
            state.set_planner_target(first)
            self.assertEqual(state.planner_plan["final"]["id"], first)
            state.set_planner_target(first, platinum)
            self.assertEqual((state.planner_plan["id"], state.planner_plan["final"]["name"]), (first, "Apega Platinum"))
            state.set_planner_target(first)
            with mock.patch.object(state, "_read_storage"):
                state.mark_goal({"kind": "gear", "ids": [platinum], "on": True})
            self.assertEqual(state.planner_plan["final"]["id"], platinum)

    def test_a_new_first_piece_is_announced_with_its_upgrade_on_another_branch(self):
        import overlay_server as srv

        first, plasma, platinum = (ID[n, "Gun"] for n in ("Apega", "Apega Plasma", "Apega Platinum"))
        with tempfile.TemporaryDirectory() as d:
            with mock.patch.object(srv, "CONFIG_PATH", Path(d) / "overlay_config.json"):
                state = srv.OverlayBridgeState()
            state.stock, state.stock_synced = Counter({plasma: 1}), True
            state.set_planner_target(first, platinum)
            state.stock = Counter({plasma: 1, **dict(planner.recipes[first][0]["mats"])})
            state._refresh_plan()
            self.assertEqual((state.planner_plan["ownedUpgrade"], state.planner_alert["name"]), (None, "Apega"))
            state.set_planner_target(first)  # on its own it would be a step back
            self.assertEqual(state.planner_plan["ownedUpgrade"], "Apega Plasma")


if __name__ == "__main__":
    unittest.main()
