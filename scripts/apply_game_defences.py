#!/usr/bin/env python3
"""
Puts in src/data/aragami.json what each part of each Aragami really takes from every kind of attack.

Run it last, after apply_corrections.py. It reads the game's own tables from data.qpck, without opening the game and
without changing anything in it; running it again changes nothing here:

    python scripts/apply_game_defences.py "<folder of the game>"

A row keeps the name the overlay already gives the part and gets the numbers of the game: damage taken % (100 - defence)
and, in "elements", how it takes Blaze, Freeze, Spark and Divine: 0 very weak, 1 weak, 2 normal, 3 resists, 4 resists a lot.

Each mission has its table of enemies (en_base) and its table of defences (en_def) in separate files. Both list the
enemies in the same order, so a mission whose list is not repeated with other variants tells for sure whose each defence is.
"""
from __future__ import annotations

from collections import Counter, defaultdict
import json
import mmap
from pathlib import Path
import re
import struct
import sys

from apply_corrections import bare, weak_summary

ROOT = Path(__file__).resolve().parent.parent
DATA_DIR = ROOT / "src" / "data"
FORMATS = {"INT8": "b", "UINT8": "B", "INT16": "h", "UINT16": "H", "INT32": "i", "UINT32": "I", "FLOAT32": "f"}
STATES = ("en_def_normal_elm", "en_def_angry_elm", "en_def_destruct_elm", "en_def_angry_destruct_elm")
ELEMENTS = ("Blaze", "Freeze", "Spark", "Divine")
VARIANTS = {"Fire": "(Blaze)", "Ice": "(Freeze)", "Thunder": "(Spark)"}
# Column of the table of each number of a row
COLUMNS = {"gunCrush": 7, "gunPierce": 8, "bladeSunder": 0, "bladeCrush": 1, "bladePierce": 2}
# State of the overlay -> column of STATES
OUT = {"Normal": 0, "Unbound": 2, "Enraged": 1, "Unbound-Enraged": 3}

# Records with another name than the game's, or that stand for two Aragami of the game
RECORDS = {
    "arius-nova": ("Arda Nova", ["Arda Nova"]),
    "golden-vajra": ("Gold Vajra", ["Gold Vajra"]),
    "god-arc-soldier": ("Blade/Buster Arc Soldier", ["Blade Arc Soldier", "Buster Arc Soldier"]),
    "wild-god-arc-soldier": ("Wild Blade/Buster Arc Soldier", ["Wild Blade Arc Soldier", "Wild Buster Arc Soldier"]),
    "white-iron-god-arc-soldier": ("White Iron Long Blade/Buster", ["White Iron Long Blade", "White Iron Buster"]),
}  # fmt: skip

# Some have another name in the table of defences. A mission only counts if all of its enemies match, one by one
ALSO = {
    "Yaksaraja": "Yaksa", "Chihyu": "Vampire", "BerserkSoldier": "Soldier", "NinetailSoldier": "Soldier", "Marduk": "Wolf",
    "Kinjishi": "Tiger", "Hachi": "HachiKamuri", "Hannibal_Caligula": "Caligula", "Hannibal_RED_Caligula": "Caligula",
    "Uroboros_Amaterasu": "Amaterasu", "Tuned_Orochi": "Orochi",
}  # fmt: skip
# Rows whose numbers were far from the game's: part of the overlay -> part of the game
PARTS = {
    "Cape": "Cloack",
    "D. Upper Body": "Open Upper Base",
    "D. Front Armor": "Open Base",
    "N. Front Armor": "BodyFront",
    "Exhaust": "Arm",
    "Missile Pod": "MissilePod",
    "Missile Pods": "MissilePod",
    "Middle Tail": "InTail",
    "Side Tail": "OutTail",
}
# Parts that break where the names do not say it. The game does: their numbers change in its table for broken parts
BREAK = {
    "kabbala-kabbala": {"Snout", "Arm Fins", "Tail Fin"},
    "caligula-xeno": {"Head", "Booster", "Right Arm", "Left Arm"},  # its spear is the horn of the head
    "mukuro-kyuubi": {"Head", "Chest", "Middle Tail"},  # and its ears are on the head
    "nyx-alpha": {"Head", "Legs", "Skirt"},  # and its sphere too
}
# Names for the Aragami the overlay had no table for
LABELS = {
    "Forefoot": "Front Legs", "FrontLeg": "Front Legs", "Hindfoot": "Hind Legs", "Foot": "Legs", "ChestBelly": "Chest",
    "Body": "Torso", "RightArm": "Right Arm", "LeftArm": "Left Arm", "InTail": "Middle Tail", "OutTail": "Side Tail",
    "WingArm": "Arms", "WingBlade": "Blade", "Arm": "Arms", "Leg": "Hind Legs", "Main": "Head", "Cloak": "Cape", "Sword": "Swords",
    "Weapon": "Ears", "HeadRing": "Halo", "UpperBody": "Upper Body", "LowerBody": "Lower Body",
}  # fmt: skip


def text(raw: bytes) -> str:
    return raw.split(b"\0")[0].decode("utf-8", "replace")


def norm(name: str) -> str:
    return re.sub(r"[^a-z0-9]", "", name.lower())


class Archive:
    def __init__(self, path: Path):
        self._file = open(path, "rb")
        self.data = mmap.mmap(self._file.fileno(), 0, access=mmap.ACCESS_READ)
        count = struct.unpack_from("<I", self.data, 4)[0]
        self.files = [struct.unpack_from("<QQI", self.data, 8 + 20 * i)[::2] for i in range(count)]

    def tables(self, name: str):
        """Every table with that name, as {column: rows}."""
        head = b".tr2\3\0\xdf\7" + name.encode() + b"\0"
        other = b".tr2\2\0\xdf\7" + name.encode() + b"\0"
        for start, size in self.files:
            if self.data[start : start + len(head)] in (head, other):
                yield self._read(self.data[start : start + size])

    @staticmethod
    def _read(d: bytes) -> dict[str, list]:
        count = struct.unpack_from("<I", d, 0x3C)[0]
        starts = [struct.unpack_from("<5I", d, 0x40 + 20 * i)[1] for i in range(count)]
        rows = struct.unpack_from("<I", d, 0x40 + 20 * count)[0]
        out = {}
        for s in starts:
            fmt = FORMATS.get(text(d[s + 0x40 : s + 0x50]))
            at = struct.unpack_from(f"<{rows + 1}I", d, s + 0x80)
            cells = [d[s + a : s + b] for a, b in zip(at, at[1:])]
            out[text(d[s : s + 0x3C])] = [struct.unpack(f"<{len(c) // struct.calcsize(fmt)}{fmt}", c) if fmt else text(c) for c in cells]
        return out


def read_defences(archive: Archive):
    """family -> its parts, and family -> its names in every language."""
    lineups, names, roots = set(), defaultdict(Counter), {}
    for t in archive.tables("en_base"):
        who = [re.sub(r"_\d+$", "", n) for n in t["en_base_name"]]
        families = [f[0] for f in t["en_base_family_id"]]
        for family, name, root in zip(families, t["en_base_display_name"], who):
            names[family][name] += 1
            roots.setdefault(family, root)
        lineups.add(tuple(zip(families, who)))

    def fits(lineup, key) -> bool:
        return all(root in (w.split("_")[0], ALSO.get(w), ALSO.get(w.split("_")[0])) for (_, w), root in zip(lineup, key))

    by_size = defaultdict(list)
    for lineup in lineups:
        by_size[len(lineup)].append(lineup)
    known: dict[tuple, set] = {}

    seen = []
    for t in archive.tables("en_def"):
        parts = defaultdict(list)
        for i, label in enumerate(t["en_def_name"]):
            row = re.fullmatch(r"(\d+)_([^_]+)_?(.*)", label)
            if row:  # the others are left over from making the game
                part = re.sub(r"_?Default$", "", row[3]).replace("_", " ") or "Default"
                parts[int(row[1]), row[2]].append((part, *(t[s][i] for s in STATES)))
        key = tuple(root for _, root in sorted(parts))
        if key and [place for place, _ in sorted(parts)] == list(range(1, len(key) + 1)):
            if key not in known:
                known[key] = {tuple(f for f, _ in x) for x in by_size[len(key)] if fits(x, key)}
            if known[key]:
                seen.append((known[key], [tuple(parts[k]) for k in sorted(parts)]))

    found: dict[int, Counter] = defaultdict(Counter)
    for lineup, tables in seen:
        if len(lineup) == 1:
            for family, table in zip(next(iter(lineup)), tables):
                found[family][table] += 1
    # The rest: missions with one line-up left once those that contradict what is already known are taken out
    for _ in range(4):
        sure = {f: set(c) for f, c in found.items()}
        for lineup, tables in seen:
            if len(lineup) > 1:
                left = [x for x in lineup if all(f not in sure or t in sure[f] for f, t in zip(x, tables))]
                if len(left) == 1:
                    for family, table in zip(left[0], tables):
                        if family not in sure:
                            found[family][table] += 1
    # Orochi and Crimson Orochi hunt in the same kind of mission and share their name there, so the tables alone cannot
    # tell them apart. The parts players measured on Orochi are those of the one weak to Freeze and Spark on its head.
    pair = [f for f in names if roots[f] in ("Orochi", "Tuned_Orochi") and f not in found]
    tables = {t for lineup, ts in seen for x in lineup for f, t in zip(x, ts) if f in pair}
    if len(pair) == 2 and len(tables) == 2:
        mild = next(t for t in tables if t[0][1][3:7] == (4, 1, 1, 3))
        for f in pair:
            found[f][mild if roots[f] == "Orochi" else next(t for t in tables if t != mild)] += 1
    return found, names, roots


def numbers(cells) -> dict:
    # Some defences go over 100 when enraged: nothing gets through
    return {k: max(0, 100 - cells[c]) for k, c in COLUMNS.items()} | {e.lower(): None for e in ELEMENTS} | {"elements": list(cells[3:7])}


def nearest(part: str, row_by_state: dict[str, dict], table) -> tuple:
    """Row of the game with the numbers most like those of a row of the overlay, in all of its states; then, by name."""
    wanted = {w.rstrip("s") for w in re.findall("[a-z]+", bare(part).lower())}

    def far(row) -> tuple:
        words = {w.rstrip("s") for name in (row[0], LABELS.get(row[0], "")) for w in re.findall("[A-Za-z][a-z]*", name.replace("Hind", "Hind "))}
        gaps = [abs(p[k] - 100 + row[1 + OUT[s]][c]) for s, p in row_by_state.items() for k, c in COLUMNS.items() if p.get(k) is not None]
        gaps += [abs(g - row[1 + OUT[s]][3 + i]) for s, p in row_by_state.items() for i, g in enumerate(p.get("elements", []))]
        return sum(gaps) / max(1, len(gaps)), -len(wanted & {w.lower() for w in words})

    return min(table, key=far)


def state_name(name: str) -> str:
    """The same four names for the tables of every source."""
    low = name.lower()
    return {(0, 0): "Normal", (1, 0): "Unbound", (0, 1): "Enraged", (1, 1): "Unbound-Enraged"}["unb" in low, "enr" in low]


def build(record: dict, table) -> list[dict]:
    """The four tables of an Aragami: intact, broken, enraged, and broken while enraged."""
    calm = [s for s in record["hitzoneStates"] if not s["state"].startswith("Atk")]
    pairs = []  # name of the part, row of the game
    if calm:
        states = {state_name(s["state"]): {p["part"]: p for p in s["parts"]} for s in calm}
        idle = [r for r in table if not r[0].startswith("Active ") and (r[0] != "Default" or len(table) == 1)]
        for part in states["Normal"]:
            known = PARTS.get(bare(part))
            row = next((r for r in idle if r[0] == known), None) or nearest(part, {s: t[part] for s, t in states.items() if part in t}, idle)
            pairs.append((part, row))
    else:
        for row in table:
            own = re.sub("^[FM] ", "", row[0])  # Arda Nova is two: the goddess and the man
            name = "Front Legs" if own == "Arm" and any(r[0] == "WingArm" for r in table) else LABELS.get(own, own)
            if own == "Weapon" and record["id"] == "caligula-xeno":
                name = "Spear"
            if name not in [bare(n) for n, _ in pairs] and not re.match("Default|Generic|Down|Active|Jelly", own):
                breaks = any(part_like(name, b) for b in record["breakableParts"])
                pairs.append((f"{name} (Unbound)" if breaks else name, row))
    if record["id"] in BREAK:
        pairs = [(f"{bare(n)} (Unbound)" if bare(n) in BREAK[record["id"]] else bare(n), row) for n, row in pairs]
    return [{"state": s, "parts": [{"part": name, **numbers(row[1 + c])} for name, row in pairs]} for s, c in OUT.items()]


def part_like(name: str, bond: str) -> bool:
    return set(re.findall("[a-z]+", name.lower())) <= set(re.findall("[a-z]+", bond.lower()))


def elements_of(rows: list[dict]) -> tuple[list[str], list[str]]:
    """What helps, or hurts, on at least half of the parts. If nothing helps on so many, what helps on the most."""
    weak = {e: sum(r["elements"][i] <= 1 for r in rows) for i, e in enumerate(ELEMENTS)}
    resists = {e: sum(r["elements"][i] >= 3 for r in rows) for i, e in enumerate(ELEMENTS)}
    most = max(weak.values())
    least = min(most, len(rows) / 2) or 1
    return [e for e, n in weak.items() if n >= least], [e for e, n in resists.items() if 2 * n >= len(rows) and weak[e] < least]


def main():
    if len(sys.argv) != 2:
        raise SystemExit(__doc__)
    archive = Archive(Path(sys.argv[1]) / "data.qpck")
    found, names, roots = read_defences(archive)
    english = next(t["en_fam_name"] for t in archive.tables("en_fam") if "Corrosive Hannibal" in t["en_fam_name"])
    by_norm = {norm(n): n for n in english}
    path = DATA_DIR / "aragami.json"
    aragami = json.loads(path.read_text(encoding="utf-8"))
    owner = {norm(a["name"]): a for a in aragami}
    for key, (name, own) in RECORDS.items():
        record = next(a for a in aragami if a["id"] == key)
        record["name"] = name
        owner.update({norm(n): record for n in own})

    families, orphans = defaultdict(dict), []
    for family in sorted(names):
        name = next((by_norm[norm(n)] for n in names[family] if norm(n) in by_norm), "")
        variant = next((v for k, v in VARIANTS.items() if roots[family].endswith("_" + k)), "")
        record = owner.get(norm(name + variant)) or owner.get(norm(name))
        if record:
            families[record["id"]][family] = name
        else:
            orphans.append((family, name))

    for a in aragami:
        a["families"] = {str(f): n for f, n in families[a["id"]].items()}
        known = [f for f in families[a["id"]] if f in found]
        if not known:
            print("Not in the game:", a["name"])
            continue
        before = a["weaknesses"], a["resistances"]
        # Two Arc Soldiers in a record differ in a single arm: the first one stands for both
        a["hitzoneStates"] = build(a, found[known[0]].most_common(1)[0][0])
        a["weaknesses"], a["resistances"] = elements_of(a["hitzoneStates"][0]["parts"])
        a["physicalWeaknesses"], a["weakpoints"] = weak_summary(a["hitzoneStates"])
        if before != (a["weaknesses"], a["resistances"]):
            print(f"{a['name']}: weak {before[0]} -> {a['weaknesses']}, resists {before[1]} -> {a['resistances']}")
    path.write_text(json.dumps(aragami, ensure_ascii=False, indent=2), encoding="utf-8")
    print("In the game and not here:", orphans)


if __name__ == "__main__":
    main()
