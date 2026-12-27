#!/usr/bin/env python3
"""
Extracts all God Eater 2: Rage Burst Skills (Normal, [B] Burst, Blood Rage) from
God Eater Wiki MediaWiki API and merges verified GE2RB Quad & Triple Compound Skills
into src/data/skills.json.
"""
import html as html_lib
import json
import re
import urllib.parse
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
DATA_DIR = ROOT / "src" / "data"
HEADERS = {"User-Agent": "GE2RBLocalDB/1.0"}


def slugify(text: str) -> str:
    s = text.lower().strip()
    s = re.sub(r"['’]", "", s)
    s = re.sub(r"[^a-z0-9]+", "-", s)
    return s.strip("-")


def strip_wt(text: str) -> str:
    if not text:
        return ""
    s = html_lib.unescape(text)
    s = re.sub(r"<!--.*?-->", "", s, flags=re.S)
    s = re.sub(r"<ref[^>]*>.*?</ref>", "", s, flags=re.S | re.I)
    s = re.sub(r"<br\s*/?>", " ", s, flags=re.I)
    s = re.sub(r"</?(?:font|span|small|big|b|i|u|sup|sub|center|div|p)[^>]*>", "", s, flags=re.I)
    s = re.sub(r"\[\[File:[^\]]+\]\]", "", s, flags=re.I)
    s = re.sub(r"\[\[([^|\]]+)\|([^\]]+)\]\]", r"\2", s)
    s = re.sub(r"\[\[([^\]]+)\]\]", r"\1", s)
    s = re.sub(r"'''?", "", s)
    s = re.sub(r"\{\{[^}]*\}\}", "", s)
    s = re.sub(r"\s+", " ", s).strip()
    return s


def normalize_category(raw: str) -> str:
    low = raw.lower()
    if "hp, op" in low:
        return "HP, OP & Stamina"
    if "special attack" in low:
        return "Special Attack & Defense"
    if "attack and defense" in low:
        return "Attack & Defense"
    if "status effect" in low:
        return "Status & Resistance"
    if "actions" in low or "blood arts" in low:
        return "Actions & Blood Arts"
    if "item usage" in low:
        return "Items & Aid"
    if "material acquisition" in low:
        return "Material Farming"
    if "blood rage" in low:
        return "Blood Rage"
    if "burst" in low:
        return "Burst [B]"
    return raw.strip() or "General"


# Verified GE2RB Quad-Compound & Triple-Compound Skills (constituent sub-skills verified from GE2RB community guides)
COMPOUND_SKILLS = [
    {
        "name": "Bombardier",
        "tier": "Quad-Compound",
        "category": "Attack & Defense",
        "subSkills": ["[B] Gun ATK", "Frugal", "Trigger Happy", "Gun ATK"],
        "effect": "Premier gunner quad-compound: maximizes bullet damage in and out of Burst while slashing OP costs via Frugal + Trigger Happy.",
        "levelRange": "Lv.1–Lv.10",
    },
    {
        "name": "Justice Blade",
        "tier": "Quad-Compound",
        "category": "Attack & Defense",
        "subSkills": ["[B] Melee ATK", "Combo Master", "Melee Attack Specialist", "Melee ATK"],
        "effect": "Premier melee quad-compound: stacks flat melee ATK, Burst melee ATK, combo scaling, and weakpoint bonus in a single slot.",
        "levelRange": "Lv.1–Lv.10",
    },
    {
        "name": "Physical Keeper",
        "tier": "Quad-Compound",
        "category": "HP, OP & Stamina",
        "subSkills": ["Athlete", "Steps Master", "Calm Breather", "Stamina Auto-Recovery"],
        "effect": "All-in-one stamina & mobility package reducing dash/step drain while accelerating stamina regeneration.",
        "levelRange": "Lv.1–Lv.10",
    },
    {
        "name": "Oracle Keeper",
        "tier": "Quad-Compound",
        "category": "HP, OP & Stamina",
        "subSkills": ["[B] Oracle Absorption", "[B] Oracle Auto-Recovery", "Oracle Absorption", "Devour Oracle Absorb"],
        "effect": "All-in-one OP battery: supercharges OP gain from melee hits, devours, and passive Burst regeneration.",
        "levelRange": "Lv.1–Lv.10",
    },
    {
        "name": "Vitality Keeper",
        "tier": "Quad-Compound",
        "category": "HP, OP & Stamina",
        "subSkills": ["[B] Melee ATK HP Absorb", "[B] Automatic Recovery", "JG HP Restore", "Devour HP Absorb"],
        "effect": "All-in-one survivability & lifesteal package restoring HP from Burst melee attacks, Just Guards, devours, and passive regen.",
        "levelRange": "Lv.1–Lv.10",
    },
    {
        "name": "Ravenous Fighter",
        "tier": "Quad-Compound",
        "category": "Actions & Blood Arts",
        "subSkills": ["Devour Bullet Power", "[B] Devour Bullet Quantity", "Devour Oracle Absorb", "Devour HP Absorb"],
        "effect": "Devour-focused quad-compound boosting Aragami Bullet potency, extra shots in Burst, and HP/OP recovery on devour.",
        "levelRange": "Lv.1–Lv.10",
    },
    {
        "name": "Wild Hunt",
        "tier": "Quad-Compound",
        "category": "Material Farming",
        "subSkills": ["God of Rare Drops", "Covert Team", "Acrobat Team", "Charisma"],
        "effect": "Top farming & squad-buff quad-compound: improves rare material reward chances while boosting squad stealth, stamina, and stats.",
        "levelRange": "Lv.1–Lv.10",
    },
    {
        "name": "Badger",
        "tier": "Quad-Compound",
        "category": "Attack & Defense",
        "subSkills": ["[B] Reduced Guard Damage", "Guard Speed", "Reduced Guard Damage", "Guard Radius"],
        "effect": "Complete fortress shield package improving guard deployment speed, 360° coverage, and chip-damage mitigation.",
        "levelRange": "Lv.1–Lv.10",
    },
    {
        "name": "Body of Steel",
        "tier": "Quad-Compound",
        "category": "Status & Resistance",
        "subSkills": ["Venom Resistance", "Stun Resistance", "Leak Resistance", "Jamming Resistance"],
        "effect": "Full immunity suite against all four debilitating Aragami status ailments at Lv.10.",
        "levelRange": "Lv.1–Lv.10",
    },
    {
        "name": "Professional",
        "tier": "Quad-Compound",
        "category": "Special Attack & Defense",
        "subSkills": ["All Out Attack", "Sword Master", "Wild Instinct", "Adrenaline Rush"],
        "effect": "High-risk, high-reward endgame melee burst suite rewarding precision weakpoint hits and aggressive play.",
        "levelRange": "Lv.1–Lv.10",
    },
    {
        "name": "Assist",
        "tier": "Quad-Compound",
        "category": "Items & Aid",
        "subSkills": ["Item Speed", "Item Effect", "Item Effect Duration", "[B] Recovery Item Speed"],
        "effect": "Full consumable utility suite making heals, traps, and stun grenades faster, stronger, and longer-lasting.",
        "levelRange": "Lv.1–Lv.10",
    },
    {
        "name": "Medical Trainer",
        "tier": "Quad-Compound",
        "category": "Items & Aid",
        "subSkills": ["[B] Link Aid Strengthen", "Medic", "Aid Recovery Amount", "Aid Burst"],
        "effect": "Dedicated revival & squad-medic suite granting instant Burst and massive HP recovery on Link Aid.",
        "levelRange": "Lv.1–Lv.10",
    },
    {
        "name": "Serpent's Hiss",
        "tier": "Quad-Compound",
        "category": "Burst [B]",
        "subSkills": ["Wrath of Revenge", "Burst Duration", "Aid Burst", "Mutual Burst"],
        "effect": "Link-Burst uptime engine extending Burst duration and spreading Burst level whenever you Link-Burst or Link-Aid allies.",
        "levelRange": "Lv.1–Lv.10",
    },
    {
        "name": "Indomitable Spirit",
        "tier": "Triple-Compound",
        "category": "Attack & Defense",
        "subSkills": ["[B] DEF", "[B] Firm Stand", "[B] Reduced Guard Damage"],
        "effect": "Coveted endgame defensive triple-compound providing rare Burst Defense alongside Firm Stand lethal-hit protection.",
        "levelRange": "Lv.1–Lv.10",
    },
    {
        "name": "Mastery",
        "tier": "Triple-Compound",
        "category": "Actions & Blood Arts",
        "subSkills": ["Just Guard HP Restore", "Just Guard OP Restore", "Just Guard Stamina Restore"],
        "effect": "Rewards perfect-timing Just Guards by restoring HP, OP, and Stamina simultaneously.",
        "levelRange": "Lv.1–Lv.10",
    },
    {
        "name": "Blood Wolves",
        "tier": "Triple-Compound",
        "category": "Attack & Defense",
        "subSkills": ["Steps Master", "Charisma", "Melee ATK"],
        "effect": "Aggressive Blood Unit offensive package combining dodge-step agility, squad aura, and raw melee damage.",
        "levelRange": "Lv.1–Lv.10",
    },
    {
        "name": "Determination",
        "tier": "Triple-Compound",
        "category": "HP, OP & Stamina",
        "subSkills": ["Health", "Firm Stand", "Burst Duration"],
        "effect": "Anti-one-shot survival bundle boosting max HP, surviving fatal blows at 1 HP, and extending Burst uptime.",
        "levelRange": "Lv.1–Lv.10",
    },
    {
        "name": "Cool Gunner",
        "tier": "Triple-Compound",
        "category": "Attack & Defense",
        "subSkills": ["Stun Resistance", "Enemy Calm", "Gun Focus Specialist"],
        "effect": "Ranged control compound preventing stun interruptions while boosting precision gun damage.",
        "levelRange": "Lv.1–Lv.10",
    },
    {
        "name": "Devouring Shooter",
        "tier": "Triple-Compound",
        "category": "Actions & Blood Arts",
        "subSkills": ["Devour Bullet Power", "[B] Devour Bullet Quantity", "Mutual Burst"],
        "effect": "Optimizes Aragami Bullet cycling and spreads Burst to squadmates on Link Burst shots.",
        "levelRange": "Lv.1–Lv.10",
    },
]


def parse_wiki_skills() -> list[dict]:
    url = "https://godeater.fandom.com/api.php?" + urllib.parse.urlencode(
        {
            "action": "query",
            "prop": "revisions",
            "rvprop": "content",
            "rvslots": "main",
            "titles": "Skills",
            "format": "json",
        }
    )
    req = urllib.request.Request(url, headers=HEADERS)
    data = json.loads(urllib.request.urlopen(req, timeout=25).read().decode("utf-8"))
    wt = next(iter(data["query"]["pages"].values()))["revisions"][0]["slots"]["main"]["*"]

    # Slice starting from ==='''GE2RB'''=== to end of page
    start_idx = wt.find("==='''GE2RB'''===")
    if start_idx == -1:
        raise RuntimeError("Could not locate GE2RB skills section on Wiki!")
    ge2rb_wt = wt[start_idx:]

    skills = []
    seen = set()

    current_kind = "Normal"
    current_cat = "HP, OP & Stamina"

    # Tokenize sections (=== ... ===, ==== ... ====, and {| ... |})
    parts = re.split(r"(^==+[^=\n]+==+\s*$)", ge2rb_wt, flags=re.M)
    for part in parts:
        ps = part.strip()
        if ps.startswith("====") and ps.endswith("===="):
            current_cat = normalize_category(strip_wt(ps.strip("= ")))
            continue
        if ps.startswith("===") and ps.endswith("==="):
            heading = strip_wt(ps.strip("= "))
            if "Blood Rage" in heading:
                current_kind = "Blood Rage"
                current_cat = "Blood Rage"
            elif "Burst" in heading:
                current_kind = "Burst"
                current_cat = "Burst [B]"
            else:
                current_kind = "Normal"
            continue

        for tbl in re.findall(r"\{\|.*?\|\}", part, re.S):
            rows = re.split(r"\n\|-[^\n]*", tbl)
            for row in rows[1:]:
                rs = row.strip()
                if not rs or rs.startswith("!") or rs == "|}":
                    continue
                cells = []
                for line in rs.split("\n"):
                    ls = line.strip()
                    if not ls or ls == "|}" or ls.startswith("!"):
                        continue
                    if ls.startswith("|"):
                        for ch in ls[1:].split("||"):
                            ch = ch.strip()
                            if "|" in ch and any(k in ch.split("|", 1)[0].lower() for k in ("style=", "colspan", "rowspan", "align")):
                                ch = ch.split("|", 1)[1].strip()
                            cells.append(strip_wt(ch))
                    elif cells:
                        cells[-1] += " " + strip_wt(ls)

                if len(cells) < 3:
                    continue
                name = cells[0].strip()
                jp_name = cells[1].strip()
                effect = cells[2].strip()
                extra = cells[3].strip() if len(cells) > 3 else ""

                if not name or name.lower() in ("name", "skill name"):
                    continue

                skill_kind = current_kind
                if name.startswith("[B]") or "[B]" in name:
                    skill_kind = "Burst"

                sid = slugify(f"{skill_kind}-{name}")
                if sid in seen:
                    continue
                seen.add(sid)

                skills.append(
                    {
                        "id": sid,
                        "name": name,
                        "jpName": jp_name,
                        "kind": skill_kind,  # 'Normal' | 'Burst' | 'Blood Rage' | 'Compound'
                        "category": current_cat,
                        "effect": effect,
                        "levelRange": extra if current_kind != "Burst" else "Burst Active",
                        "offsetSkill": extra if current_kind == "Burst" and extra and extra != "-" else "",
                        "subSkills": [],
                        "compoundTier": "",
                    }
                )

    # Append curated verified GE2RB Compound Skills
    for cs in COMPOUND_SKILLS:
        sid = slugify(f"compound-{cs['name']}")
        if sid in seen:
            continue
        seen.add(sid)
        skills.append(
            {
                "id": sid,
                "name": cs["name"],
                "jpName": "",
                "kind": "Compound",
                "category": cs["category"],
                "effect": cs["effect"],
                "levelRange": cs["levelRange"],
                "offsetSkill": "",
                "subSkills": cs["subSkills"],
                "compoundTier": cs["tier"],
            }
        )

    return skills


def main():
    skills = parse_wiki_skills()
    (DATA_DIR / "skills.json").write_text(json.dumps(skills, ensure_ascii=False, indent=2), encoding="utf-8")

    # Update meta.json
    meta_path = DATA_DIR / "meta.json"
    meta = json.loads(meta_path.read_text(encoding="utf-8"))
    meta["skillsCount"] = len(skills)
    meta_path.write_text(json.dumps(meta, indent=2), encoding="utf-8")

    from collections import Counter
    by_kind = Counter(s["kind"] for s in skills)
    by_cat = Counter(s["category"] for s in skills)
    print(f"Extracted {len(skills)} GE2RB skills!")
    print("By kind:", dict(by_kind))
    print("By category:", dict(by_cat))


if __name__ == "__main__":
    main()
