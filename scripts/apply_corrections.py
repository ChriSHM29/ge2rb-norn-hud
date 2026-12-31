#!/usr/bin/env python3
"""
Corrects src/data/aragami.json, bloodArts.json and missions.json. Run it after build_dataset.py and add_hitzones.py.
apply_game_defences.py goes after it and puts the numbers of the game in the tables of the Aragami.

- Elements: the game's own Aragami database entries, checked against the Fandom and Japanese (atwiki) wikis.
- Hitzones: atwiki_hitzones.json holds "damage taken %" (100 - defense) from https://w.atwiki.jp/ge2rb/pages/<page>.html
  for the Aragami the Fandom wiki has no table for. Players measured both, the game does not show them.
- Weak damage types and weak parts are worked out from the tables instead of from wiki prose.
- Blood Arts: names and available ranks as the English version of the game has them.
- Missions: names and ranks of the game's own list. The detection of the mission looks at both.
"""
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
DATA_DIR = ROOT / "src" / "data"
KEYS = ["gunCrush", "gunPierce", "bladeSunder", "bladeCrush", "bladePierce", "blaze", "freeze", "spark", "divine"]
BLADE_KEYS = {"Sunder": "bladeSunder", "Crush": "bladeCrush", "Pierce": "bladePierce"}
CLOSE = 5  # damage types this close to the best one count as equally good
WEAK_FROM = 45

ELEMENTS = {
    "dyaus-pita": {"attackElements": ["Divine"]},
    "god-arc-soldier": {"attackElements": ["None"]},
    "wild-god-arc-soldier": {"attackElements": ["None"]},
    "white-iron-god-arc-soldier": {"attackElements": ["None"]},
    "zhou-wang": {"attackElements": ["None"]},
    "ouroboros": {"weaknesses": ["Blaze", "Freeze", "Divine"]},
    "tsukuyomi": {"weaknesses": ["Spark", "Divine"]},
    "world-opener": {"attackElements": ["None"], "weaknesses": ["Blaze", "Freeze", "Spark", "Divine"], "resistances": []},
}

# Rows where the Fandom table is more than 10 points away from the Rage Burst one:
# part -> (intact, broken) as gun crush, gun pierce, blade slash, blade crush, blade pierce
ROWS = {
    "zhou-wang": {"Body": ([70, 70, 55, 55, 55], None)},
    "fallen-gboro-gboro-blaze": {
        "Back Fin": ([10, 70, 20, 40, 30], [10, 90, 20, 10, 30]),
        "Arm Fins": ([70, 20, 10, 35, 10], None),
    },
    "fallen-gboro-gboro-freeze": {"Arm Fins": ([65, 20, 40, 30, 40], None)},
    "fallen-kongou": {"Torso": ([10, 10, 25, 25, 25], None)},
    "fierce-kongou": {
        "Torso": ([10, 10, 10, 20, 10], None),
        "Both Arms": ([60, 10, 20, 30, 10], [60, 10, 20, 40, 20]),
        "Back": ([60, 10, 20, 20, 30], [90, 10, 30, 30, 40]),
        "Plumage": ([60, 70, 20, 10, 55], [60, 75, 45, 45, 75]),
        "Both Feet": ([10, 10, 35, 10, 10], None),
    },
    "borg-camlann": {"Tail": ([10, 10, 80, 20, 10], [40, 90, 90, 40, 50])},
    "dyaus-pita": {
        "Front Legs": ([10, 10, 20, 10, 60], [40, 40, 60, 40, 75]),
        "Head": ([20, 20, 55, 20, 20], [40, 40, 75, 50, 50]),
    },
    "prithvi-mata": {"Shoulders": ([20, 70, 10, 10, 20], [50, 95, 50, 40, 50])},
    "quadriga": {
        "D. Upper Body": ([70, 70, 75, 85, 75], None),
        "N. Front Armor": ([60, 10, 10, 65, 10], [65, 70, 70, 85, 65]),
        "D. Front Armor": ([70, 70, 75, 80, 65], None),
        "Exhaust": ([10, 60, 70, 10, 10], [40, 90, 75, 40, 40]),
    },
    "fallen-quadriga": {
        "D. Upper Body": ([70, 70, 75, 85, 75], None),
        "N. Front Armor": ([55, 10, 10, 60, 10], [70, 70, 65, 80, 60]),
        "D. Front Armor": ([70, 70, 75, 85, 75], None),
    },
    "susanoo": {"Tail": ([60, 60, 30, 30, 30], None)},
}

PART_TYPOS = {"Hid Legs (Unbound)": "Hind Legs (Unbound)"}

# Dataset name -> name in the English game
BLOOD_ART_NAMES = {
    "Voicutter Barrage": "Voidcutter Barrage",
    "God's Stitch": "Gods' Stitch",
    "Secret Sword: Rising Dragon": "Rising Dragon",
    "IE Type0: Slash": "IE Mk0: Slash",
    "Crush Wave": "Crash Wave",
    "Alder Swing": "Ardha Swing",
    "Benkei* Killer": "Achilles Slayer",
    "Steel Splitter": "Valiant Cleave",
    "Gale Dash": "Gale Surge",
    "Helm Splitter": "Skull Crusher",
    "CC • The End": "CC Finisher",
    "Last Revenger": "Final Vengeance",
    "Demon Slug (Demon Swing)": "Demon Swing",
    "Dragon Pulse": "Awaken the Depths",
    "Final Art-Hurricane Exterminator": "Tornado Carnage",
    "Accel Smash": "Accelerating Smash",
    "Gaia Pressure": "Gaia's Fury",
    "Blaze Heart": "Blazing Heart",
    "Turbulent Hope": "Radiant Flail",
    "Hard Chaser": "Iron Chaser",
    "Stork Comet": "Intercepting Comet",
    "Final Blow": "Terminal Strike",
    "God Killer": "Deicide",
    "Hurricane Type A": "Storm Zone Type A",
    "Hurricane Type B": "Storm Zone Type B",
    "Twilight Covenant (Testament of the Remanent Rays)": "Twilight Covenant",
    "Piercing Blur Briar": "Boring Briar",
    "Galewind Step (Gale Stab-Teleportation)": "Galewind Step",
    "Crescendo (Evolution)": "Crescendo",
    "Will-o-Wisp Cutter": "Will-o'-the-Wisp Cutter",
    "Decapitation Kill (Executioner Chop)": "Executioner Chop",
    "Soul Eater (Soul Devourer)": "Soul Devourer",
    "Blunt Cutter (Surprise Attack)": "Surprise Attack",
    "Spin Pendulum (Spinning Pendulum)": "Spinning Pendulum",
    "Bloodstain of Zanna (Blood Drenched Fang)": "Blood-Drenched Fang",
    "Dead Wielder (Death Harvest)": "Death Harvest",
    "God Slicer (God Razor)": "God Razor",
    "Mortal Divider (Mortal Divide)": "Mortal Divide",
    "Circular (Circular Fang)": "Circular Fang",
}
# Dataset name -> name in the English game
MISSION_NAMES = {
    "Mid-summer Cicada": "Mid-Summer Cicada",
    "Link-up": "Link Up",
    "Witch of hades": "Witch of Hades",
    "Shoot 'n' Scoot": "Shoot ‘n' Scoot",
    "Moths of the Flame": "Moths to the Flame",
    "Susume Sashi": "Susume-sashi",
    "Burning Cross": "Burning Grass",
    "Lunch of the Deity": "Lunch for the Deity",
    "Brodingnag": "Brobdingnag",
    "A Straggering Army": "A Staggering Army",
    "Blue Rouges": "Blue Rogues",
}
# The dataset gave no rank, or the one of the story, to these
MISSION_RANKS = {"Retrospect 1": 7, "Retrospect 2": 7, "Line Dance": 5}
EXTRA_STORY_15 = {"The Black Predator", "Tale of the Operators", "Father of the Strasbourgs", "Kate's Wish"}
# The source left out "Fallen": mission -> phase -> targets, as in the tables of the game
MISSION_TARGETS = {
    "m-086-snow-pro": {1: ["fallen-kongou", "ogretail", "fallen-zygote-freeze"]},
    "m-525-crazy-fortress": {1: ["borg-camlann", "fallen-borg-camlann-spark", "fallen-borg-camlann-blaze"]},
}
FIRST_RANK = {"Angel Beat": "III", "Storm Zone Type B": "II"}  # the game starts them later than the wiki says
ROMAN = ["I", "II", "III", "IV"]


def bare(part: str) -> str:
    return part.replace("(Unbound)", "").strip()


def build_states(parts: dict) -> list[dict]:
    """Intact / broken / enraged tables in the same shape as the Fandom ones."""

    def state(name: str, broken: bool, enraged: bool) -> dict:
        rows = []
        for part, v in parts.items():
            row = v.get("broken", v["normal"]) if broken else v["normal"]
            if enraged:
                row = v.get("brokenEnraged" if broken and "broken" in v else "normalEnraged", row)
            rows.append({"part": f"{part} (Unbound)" if "broken" in v else part, **dict(zip(KEYS, row))})
        return {"state": name, "parts": rows}

    out = [state("Normal", False, False)]
    breaks = any("broken" in v for v in parts.values())
    if breaks:
        out.append(state("Unbound", True, False))
    if any(k.endswith("Enraged") for v in parts.values() for k in v):
        out.append(state("Enraged", False, True))
        if breaks:
            out.append(state("Unbound-Enraged", True, True))
    return out


def fix_state_names(states: list[dict]) -> list[dict]:
    """The second unnamed table is the broken one; Aragami without breakable parts have no use for it."""
    out = []
    for st in states:
        if st["state"].startswith("State "):
            if not any("(Unbound)" in p["part"] for p in st["parts"]):
                continue
            st["state"] = "Unbound"
        out.append(st)
    return out


def fix_rows(states: list[dict], rows: dict):
    for st in states:
        if st["state"] not in ("Normal", "Unbound"):
            continue
        for p in st["parts"]:
            if bare(p["part"]) in rows:
                intact, broken = rows[bare(p["part"])]
                p.update(zip(KEYS, broken if st["state"] == "Unbound" and broken else intact))


def blade_rows(states: list[dict]) -> dict[str, dict[str, dict]]:
    """state -> part -> damage type -> value, only for the calm intact and broken tables."""
    names = {"Normal": "Normal", "Norm": "Normal", "Unbound": "Unbound", "Norm-Unb": "Unbound"}
    return {
        names[st["state"]]: {bare(p["part"]): {t: p[k] or 0 for t, k in BLADE_KEYS.items()} for p in st["parts"]}
        for st in states
        if st["state"] in names
    }


def best_types(values: dict[str, int]) -> list[str]:
    top = max(values.values())
    return sorted((t for t, v in values.items() if v >= top - CLOSE), key=lambda t: -values[t])


def weak_summary(states: list[dict]) -> tuple[list[str], list[dict]]:
    tables = blade_rows(states)
    normal, unbound = tables["Normal"], tables.get("Unbound", {})
    spots = []
    for part, v in normal.items():
        u = unbound.get(part, v)
        opened = max(u.values()) > max(v.values()) + CLOSE
        name, v = (f"Unbound {part}", u) if opened else (part, v)
        spots.append((max(v.values()), {"part": name, "types": best_types(v)}))
    spots.sort(key=lambda s: -s[0])
    weak = [s for top, s in spots if top >= WEAK_FROM][:3] or [spots[0][1]]
    rows = [*normal.values(), *unbound.values()]
    return best_types({t: max(r[t] for r in rows) for t in BLADE_KEYS}), weak


def fix_aragami(aragami: list[dict], tables: dict):
    for a in aragami:
        a.update(ELEMENTS.get(a["id"], {}))
        a["resistances"] = [e for e in a["resistances"] if e not in a["weaknesses"]]
        if a["id"] in tables:
            a["hitzoneStates"] = build_states(tables[a["id"]]["parts"])
        a["hitzoneStates"] = fix_state_names(a["hitzoneStates"])
        fix_rows(a["hitzoneStates"], ROWS.get(a["id"], {}))
        for st in a["hitzoneStates"]:
            for p in st["parts"]:
                p["part"] = PART_TYPOS.get(p["part"], p["part"])
        if a["hitzoneStates"]:
            a["physicalWeaknesses"], a["weakpoints"] = weak_summary(a["hitzoneStates"])
        for wp in a["weakpoints"]:
            wp["part"] = wp["part"].replace("Unbounded", "Unbound")


def fix_blood_arts(arts: list[dict]):
    for b in arts:
        name = b["name"].replace("\u200b", "")
        b["name"] = BLOOD_ART_NAMES.get(name, name.replace("CC • ", "CC "))
        first = FIRST_RANK.get(b["name"])
        if first:
            b["ranks"] = [r for r in b["ranks"] if ROMAN.index(r["rank"]) >= ROMAN.index(first)]


def fix_missions(missions: list[dict]):
    for m in missions:
        m["name"] = MISSION_NAMES.get(m["name"], m["name"])
        m["rank"] = 15 if m["subGroup"] in EXTRA_STORY_15 else MISSION_RANKS.get(m["name"], m["rank"])
        for phase, targets in MISSION_TARGETS.get(m["id"], {}).items():
            m["phases"][phase - 1]["targetIds"] = targets
            m["targetIds"] = list(dict.fromkeys(t for p in m["phases"] for t in p["targetIds"]))


def main():
    tables = json.loads((Path(__file__).parent / "atwiki_hitzones.json").read_text(encoding="utf-8"))
    fixes = {"aragami.json": lambda d: fix_aragami(d, tables), "bloodArts.json": fix_blood_arts, "missions.json": fix_missions}
    for name, fix in fixes.items():
        path = DATA_DIR / name
        data = json.loads(path.read_text(encoding="utf-8"))
        before = json.dumps(data, ensure_ascii=False)
        fix(data)
        after = json.dumps(data, ensure_ascii=False)
        if after != before:
            path.write_text(json.dumps(data, ensure_ascii=False, indent=2), encoding="utf-8")
        print(f"{name}: {'corrected' if after != before else 'already correct'}")


if __name__ == "__main__":
    main()
