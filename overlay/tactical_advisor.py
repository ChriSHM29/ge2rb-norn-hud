"""
Weapon-aware GE2RB tactical advisor for the NORN Overlay.
Computes exact per-part "WHERE TO HIT" recommendations tailored to the player's
equipped Blade (Short / Long / Buster / Hammer / Spear / Scythe) and Gun (Sniper / Assault / Blast / Shotgun),
alongside optimal elements, incoming threats, breakable bonds, and weapon-matched Blood Arts.
"""
import re
from typing import Optional

from damage import BLADE_KEYS, blade_pct

BLADE_PROFILES = {
    "Short Blade": {"types": ["Sunder", "Pierce"], "label": "Slash / Pierce", "keys": [("bladeSunder", "Slash"), ("bladePierce", "Pierce")]},
    "Long Blade": {"types": ["Sunder"], "label": "Slash", "keys": [("bladeSunder", "Slash")]},
    "Buster Blade": {"types": ["Crush", "Sunder"], "label": "Crush / Slash", "keys": [("bladeCrush", "Crush"), ("bladeSunder", "Slash")]},
    "Boost Hammer": {"types": ["Crush"], "label": "Crush", "keys": [("bladeCrush", "Crush")]},
    "Charge Spear": {"types": ["Pierce"], "label": "Pierce", "keys": [("bladePierce", "Pierce")]},
    "Variant Scythe": {"types": ["Sunder"], "label": "Slash", "keys": [("bladeSunder", "Slash")]},
}

GUN_PROFILES = {
    "Sniper": {"types": ["Pierce"], "label": "Gun Pierce", "keys": [("gunPierce", "Pierce")]},
    "Assault": {"types": ["Pierce"], "label": "Gun Pierce", "keys": [("gunPierce", "Pierce")]},
    "Blast": {"types": ["Crush"], "label": "Gun Crush", "keys": [("gunCrush", "Crush")]},
    "Shotgun": {"types": ["Crush", "Pierce"], "label": "Gun Crush/Pierce", "keys": [("gunCrush", "Crush"), ("gunPierce", "Pierce")]},
}

COMBAT_ELEMENTS = ["Blaze", "Freeze", "Spark", "Divine"]
TYPE_LABEL = {"Sunder": "Slash", "Crush": "Crush", "Pierce": "Pierce"}
FRAGILE = {"golden-gboro-gboro"}  # its parts break about 100 times easier than those of others its size
SIZE_PRIORITY = {"Large": 4, "God Arc Soldier": 3, "Medium": 2, "Small": 1}


def format_mult(dmg_pct: int) -> str:
    return f"x{dmg_pct / 50.0:.1f}"


def get_flagship_target(targets: list[dict]) -> Optional[dict]:
    if not targets:
        return None
    return sorted(
        targets,
        key=lambda a: (
            SIZE_PRIORITY.get(a.get("size", ""), 0),
            a["id"] not in FRAGILE,
            1 if ("Deusphage" in a.get("tags", []) or "Psion" in a.get("tags", [])) else 0,
            a.get("minRank") or 0,
        ),
        reverse=True,
    )[0]


def pick_hitzone_state(aragami: dict, desired_state: str = "Normal") -> Optional[dict]:
    states = aragami.get("hitzoneStates") or []
    if not states:
        return None
    low = desired_state.lower()
    for st in states:
        if st["state"].lower() == low:
            return st
    if "unb" in low and "enr" in low:
        for st in states:
            sl = st["state"].lower()
            if "unb" in sl and "enr" in sl:
                return st
        for st in states:
            if "enr" in st["state"].lower():
                return st
        for st in states:
            if "unb" in st["state"].lower():
                return st
    if "enr" in low:
        for st in states:
            sl = st["state"].lower()
            if "enr" in sl and "unb" not in sl:
                return st
        for st in states:
            if "enr" in st["state"].lower():
                return st
    if "unb" in low:
        for st in states:
            sl = st["state"].lower()
            if "unb" in sl and "enr" not in sl:
                return st
        for st in states:
            if "unb" in st["state"].lower():
                return st
    return states[0]


# What a part name is about, most specific first. The live game, the wikis and the tables name parts differently.
PART_NOUNS = [
    ("pod", r"missile|pod"),
    ("exhaust", r"exhaust"),
    ("hammer", r"hammer"),
    ("cape", r"cape|cloak|mantle"),
    ("cloth", r"cloth|plum"),
    ("skirt", r"skirt"),
    ("halo", r"halo|moon"),
    ("hair", r"hair"),
    ("armguard", r"gauntlet|wrist|arm armor|arm guard"),
    ("shield", r"shield"),
    ("frontarmor", r"front armor|breastplate|chest|thorax"),
    ("shoulder", r"shoulder|pauldron|spaulder"),
    ("booster", r"booster"),
    ("turbine", r"turbine"),
    ("cannon", r"cannon|turret"),
    ("scale", r"scale"),
    ("pipe", r"pipe"),
    ("backfin", r"back fin|dorsal"),
    ("tailfin", r"tail fin"),
    ("armfin", r"arm fin"),
    ("tentacle", r"tentacle"),
    ("statue", r"goddess|statue"),
    ("needle", r"needle|stinger|blade"),
    ("claw", r"claw|talon"),
    ("wing", r"wing"),
    ("jelly", r"jelly"),
    ("horn", r"horn"),
    ("eye", r"eye"),
    ("mouth", r"mouth|fang|teeth"),
    ("snout", r"snout|nose"),
    ("godarc", r"god arc"),
    ("spine", r"spine"),
    ("tail", r"tail"),
    ("leg", r"\blegs?\b|\bfoot\b|\bfeet\b"),
    ("fist", r"fist"),
    ("arm", r"\barms?\b"),
    ("head", r"head|face|helm"),
    ("torso", r"torso|body|abdomen"),
    ("back", r"back"),
]
PART_SIDES = [("front", r"front"), ("hind", r"hind|rear"), ("right", r"right"), ("left", r"left")]


def part_key(name: str) -> tuple[str, set[str]]:
    low = name.lower()
    noun = next((n for n, rx in PART_NOUNS if re.search(rx, low)), low)
    return noun, {s for s, rx in PART_SIDES if re.search(rx, low)}


def bare_part(name: str) -> str:
    return name.replace("(Unbound)", "").strip()


def broken_parts(table: dict, bonds: list[dict]) -> set[str]:
    """
    Parts of a hitzone table whose bond is broken right now. `bonds` are the live ones, all of them, with the
    names the game shows; a bond that fits no part is left out, so its part keeps the intact numbers.
    """
    parts = [bare_part(p["part"]) for p in table["parts"] if "(unbound)" in p["part"].lower()]
    pairs, loose = [], []
    for bond in bonds:
        noun, sides = part_key(bond.get("label") or "")
        same = [p for p in parts if part_key(p)[0] == noun]
        exact = [p for p in same if part_key(p)[1] == sides]
        found = exact or [p for p in same if part_key(p)[1] <= sides or sides <= part_key(p)[1]]
        pairs += [(p, bond) for p in found]
        if not found:
            loose.append(bond)
    named = {p for p, _ in pairs}
    left = [p for p in parts if p not in named]
    for bond in list(loose):  # "Right Arm" and "Right Arm Blade"
        sides = part_key(bond.get("label") or "")[1]
        same = [p for p in left if sides and part_key(p)[1] == sides]
        if len(same) == 1:
            pairs.append((same[0], bond))
            left.remove(same[0])
            loose.remove(bond)
    if len(left) == 1 and len(loose) == 1:  # the only two without a partner belong together
        pairs.append((left[0], loose[0]))
    return {p for p, bond in pairs if bond.get("broken")}


def live_hitzones(aragami: dict, enraged: bool, bonds: list[dict]) -> Optional[dict]:
    """Table for an Aragami in combat: the broken numbers only for the parts that really are broken."""
    base = pick_hitzone_state(aragami, "Enraged" if enraged else "Normal")
    if not base:
        return None
    broken = broken_parts(base, bonds)
    if not broken:
        return base
    opened = pick_hitzone_state(aragami, "Unbound-Enraged" if enraged else "Unbound")
    if "unb" not in opened["state"].lower():
        return base
    rows = {bare_part(p["part"]): p for p in opened["parts"]}
    return {
        "state": opened["state"],
        "parts": [rows.get(bare_part(p["part"]), p) if bare_part(p["part"]) in broken else p for p in base["parts"]],
    }


def _blade_rows(parts: list[dict], stats: list[int]) -> list[dict]:
    """The same for the equipped blade, with all it deals and its element: what a hit really takes on each part."""
    rows = []
    for p in parts:
        dealt = {label: (v * (p.get(k) or 0), v) for label, k, v in zip(TYPE_LABEL.values(), BLADE_KEYS, stats)}
        pct = round(blade_pct(stats, p))
        rows.append(
            {
                "part": bare_part(p["part"]),
                "isBond": "unbound" in p["part"].lower(),
                "type": max(dealt, key=dealt.get),
                "dmgPct": pct,
                "mult": format_mult(pct),
            }
        )
    return sorted(rows, key=lambda r: r["dmgPct"], reverse=True)


def _hit_rows(parts: list[dict], keys: list[tuple[str, str]]) -> list[dict]:
    """One row per part with the best of the given damage types, strongest part first."""
    rows = []
    for p in parts:
        values = [(p[key], label) for key, label in keys if p.get(key) is not None]
        if not values:
            continue
        pct, label = max(values, key=lambda v: v[0])
        rows.append(
            {
                "part": bare_part(p["part"]),
                "isBond": "unbound" in p["part"].lower(),
                "type": label,
                "dmgPct": pct,
                "mult": format_mult(pct),
            }
        )
    return sorted(rows, key=lambda r: r["dmgPct"], reverse=True)


def _gun_hits(parts: list[dict], gun_prof: dict) -> list[dict]:
    """
    Best parts for the usual bullets of the gun. Every gun can fire both damage types, so when the other
    one does clearly more it takes the second place.
    """
    rows = _hit_rows(parts, gun_prof["keys"])
    hits = [r for r in rows if r["dmgPct"] >= 45][:2] or rows[:1]
    other = [k for k in GUN_PROFILES["Shotgun"]["keys"] if k not in gun_prof["keys"]]
    best_other = _hit_rows(parts, other)[:1]
    if hits and best_other and best_other[0]["dmgPct"] >= hits[0]["dmgPct"] + 15:
        hits = hits[:1] + best_other
    return hits


def compute_weapon_hit_guide(
    aragami: dict,
    blade_name: str,
    gun_name: str,
    state_mode: str = "Normal",
    bonds: Optional[list[dict]] = None,
    blade_types: Optional[list[str]] = None,
    blade_stats: Optional[list[int]] = None,
) -> dict:
    """
    Returns exact WHERE TO HIT (blade_hits, blade_avoid, gun_hits) for a specific Aragami
    given the player's currently equipped Blade and Gun. `bonds` are its live bonds while in combat;
    `blade_types` are the damage types of the equipped blade, which a few blades have different from their class.
    With `blade_stats`, its 7 numbers, the percentages of the blade also count its element.
    """
    blade_prof = BLADE_PROFILES.get(blade_name, BLADE_PROFILES["Short Blade"])
    gun_prof = GUN_PROFILES.get(gun_name, GUN_PROFILES["Sniper"])
    types = blade_types or blade_prof["types"]

    if bonds is None:
        hz_state = pick_hitzone_state(aragami, state_mode)
    else:
        hz_state = live_hitzones(aragami, "enr" in state_mode.lower(), bonds)
    if hz_state and hz_state.get("parts"):
        if blade_stats and any(blade_stats[:3]):
            blade_rows = _blade_rows(hz_state["parts"], blade_stats)
        else:
            blade_rows = _hit_rows(hz_state["parts"], [(f"blade{t}", TYPE_LABEL[t]) for t in types])
        immune = not any(p.get(k) for p in hz_state["parts"] for k in BLADE_KEYS)
        blade_hits = [] if immune else [r for r in blade_rows if r["dmgPct"] >= 45][:3] or blade_rows[:2]
        return {
            "hasNumeric": True,
            "stateUsed": hz_state["state"],
            "availableStates": [s["state"] for s in aragami.get("hitzoneStates", [])],
            "bladeHits": blade_hits,
            "bladeAvoid": [r for r in reversed(blade_rows) if r["dmgPct"] <= 20 and r not in blade_hits and not immune][:2],
            "gunHits": _gun_hits(hz_state["parts"], gun_prof),
            "weaponMatchGood": bool(blade_hits and blade_hits[0]["dmgPct"] >= 55),
            "note": "Blades do nothing to it: use the gun" if immune else "",
        }

    # Fallback for the few Aragami nobody has measured: only parts known to be weak to what this blade does
    qual_hits, others = [], []
    for wp in aragami.get("weakpoints", []):
        matching = [t for t in types if t in wp.get("types", [])]
        if matching:
            qual_hits.append({"part": wp["part"], "isBond": False, "type": TYPE_LABEL[matching[0]], "dmgPct": None, "mult": "Weak"})
        elif wp.get("types"):
            others.append(f"{wp['part']} is weak to {' and '.join(TYPE_LABEL[t] for t in wp['types'])}")
    return {
        "hasNumeric": False,
        "stateUsed": "Not measured",
        "availableStates": [],
        "bladeHits": qual_hits[:3],
        "bladeAvoid": [],
        "gunHits": [],
        "weaponMatchGood": bool(qual_hits),
        "note": "" if qual_hits else (f"{others[0]}; no data for your blade" if others else "No damage data yet"),
    }


LOW_PART = re.compile(r"\b(legs?|feet|claws?)\b", re.I)


def pick_blood_art(
    advice: dict,
    blood_arts_by_id: dict[str, dict],
    blade_name: str,
    targets: list[dict],
    is_survival: bool = False,
    blade_types: Optional[list[str]] = None,
    blade_elements: Optional[list[str]] = None,
) -> Optional[dict]:
    """
    Blood Art for the main target of the mission: the first rule of bloodArtAdvice.json that fits.
    It looks at the intact Aragami, because Blood Arts are chosen in the lobby.
    """
    main = get_flagship_target(targets)
    rules = advice.get("blades", {}).get(blade_name, [])
    if not main or not rules:
        return None
    guide = compute_weapon_hit_guide(main, blade_name, "", "Normal", blade_types=blade_types)
    top = guide["bladeHits"][0] if guide["bladeHits"] else {}
    pct = top.get("dmgPct")
    big = main.get("size") in ("Large", "God Arc Soldier")
    flying = main["id"] in advice["flying"]
    facts = {
        "survival": is_survival,
        "crowd": len(targets) >= 3 and not big,
        "flying": flying,
        "tall": flying or main["id"] in advice["tall"],
        "large": big,
        "low": pct is not None and pct >= 50 and bool(LOW_PART.search(top["part"])),
        "resisted": any(e in main.get("resistances", []) for e in blade_elements or []),
        "type": top.get("type"),
    }

    def fits(when: dict) -> bool:
        for key, want in when.items():
            if key == "minHit":
                ok = pct is not None and pct >= want
            elif key == "maxHit":
                ok = pct is not None and pct <= want
            else:
                ok = facts[key] == want
            if not ok:
                return False
        return True

    rule = next(r for r in rules if fits(r["when"]) and r["art"] in blood_arts_by_id)
    art = blood_arts_by_id[rule["art"]]
    first = art["ranks"][0]["rank"] if art.get("ranks") else "I"
    until = blood_arts_by_id.get(rule.get("until", ""))
    unlock = "" if first == "I" else f"Starts at rank {first}" + (f". Until then: {until['name']}" if until else "")
    return {
        "art": art,
        "role": rule["role"],
        "reason": rule["why"].replace("{target}", main["name"]).replace("{part}", top.get("part") or "its weak point"),
        "unlock": unlock,
        "target": main["name"],
    }


def _resolve_local_image(public_dir, rel_url: Optional[str]) -> str:
    if not rel_url or not public_dir:
        return ""
    cleaned = rel_url.lstrip("/").replace("/", "\\")
    candidate = public_dir / cleaned
    return str(candidate) if candidate.exists() else ""


def build_native_briefing(
    mission: Optional[dict],
    aragami_by_id: dict[str, dict],
    blood_arts_by_id: dict[str, dict],
    blade_name: str,
    gun_name: str,
    state_mode: str,
    show_small_enemies: bool,
    auto_equip: bool,
    equipped: dict,
    field: dict,
    public_dir=None,
    blood_art_advice: Optional[dict] = None,
) -> dict:
    """
    Computes the complete, UI-ready tactical briefing payload for the lightweight Native WPF HUD.
    Reuses 100% of GE2RB mission/hitzone/Blood Art intelligence without needing Chromium/React.
    """
    if not mission:
        return {
            "mission": None,
            "flagship": None,
            "resistedAlerts": [],
            "bestElements": [],
            "incoming": [],
            "physicalTypes": [],
            "recommendedArt": None,
            "targets": [],
            "hiddenSmallCount": 0,
            "defeatedCount": 0,
            "allDefeatedInField": False,
            "totalTargets": 0,
        }

    in_field = bool(field.get("inField"))
    is_survival = bool(mission.get("isSurvival"))
    phases = mission.get("phases") or []
    surv_phase = int(field.get("survivalPhase") or 0) if (is_survival and in_field) else 0
    surv_total = (
        int(field.get("survivalTotal") or 0)
        if (is_survival and int(field.get("survivalTotal") or 0) > 1)
        else len(phases)
    )

    raw_ids = mission.get("targetIds") or []
    if surv_phase > 0 and 1 <= surv_phase <= len(phases):
        p_ids = phases[surv_phase - 1].get("targetIds") or []
        if p_ids:
            raw_ids = p_ids

    static_targets = [aragami_by_id[aid] for aid in raw_ids if aid in aragami_by_id]
    static_targets.sort(key=lambda a: SIZE_PRIORITY.get(a.get("size", ""), 0), reverse=True)

    rank = mission.get("rank")
    rank_label = f"R{rank:02d}" if isinstance(rank, int) else "R--"
    num = mission.get("number")
    title = f"{num}. {mission['name']}" if num else mission["name"]

    # What the equipped blade really does, when the live gear is the one shown
    synced = bool(auto_equip and equipped.get("synced") and equipped.get("bladeClass") == blade_name)
    blade_types = (equipped.get("bladeTypes") or None) if synced else None

    blade_stats = (equipped.get("bladeStats") or None) if synced else None

    # Base briefing from full mission targets
    all_mission_targets = [aragami_by_id[aid] for aid in (mission.get("targetIds") or []) if aid in aragami_by_id]
    base = compute_overlay_briefing(
        all_mission_targets or static_targets,
        blade_name,
        gun_name,
        blood_arts_by_id,
        is_survival=is_survival,
        state_mode=state_mode,
        blood_art_advice=blood_art_advice,
        blade_types=blade_types,
        blade_elements=equipped.get("bladeElements") if synced else None,
    )

    flagship_obj = static_targets[0] if (surv_phase > 0 and static_targets) else base.get("flagship")
    flagship_payload = None
    if flagship_obj:
        att_els = [e for e in (flagship_obj.get("attackElements") or []) if e and e != "None"]
        wk_els = flagship_obj.get("weaknesses") or []
        primary_el = att_els[0] if att_els else (wk_els[0] if wk_els else "None")
        img_path = _resolve_local_image(public_dir, flagship_obj.get("bannerImage")) or _resolve_local_image(
            public_dir, flagship_obj.get("image")
        )
        img_url = flagship_obj.get("wikiBannerUrl") or flagship_obj.get("wikiImageUrl") or ""
        flagship_payload = {
            "id": flagship_obj["id"],
            "name": flagship_obj["name"],
            "size": flagship_obj.get("size", ""),
            "primaryElement": primary_el,
            "imagePath": img_path,
            "imageUrl": img_url,
            "extraCount": max(0, len(static_targets) - 1),
        }

    # Resisted element alerts on synced equipped gear
    resisted_alerts = []
    if auto_equip and equipped.get("synced") and static_targets:
        major_targets = [t for t in static_targets if t.get("size") != "Small"]
        check_targets = major_targets or static_targets
        slots_by_el: dict[str, list[str]] = {}
        for el in equipped.get("bladeElements") or []:
            slots_by_el.setdefault(el, []).append("Blade")
        for el in equipped.get("gunElements") or []:
            lst = slots_by_el.setdefault(el, [])
            if "Gun" not in lst:
                lst.append("Gun")
        for el, slots in slots_by_el.items():
            resisted_by = [t["name"] for t in check_targets if el in (t.get("resistances") or [])]
            if resisted_by:
                resisted_alerts.append({"element": el, "slots": slots, "resistedBy": resisted_by[:2]})

    rec_art = base.get("recommendedArt")
    rec_art_payload = None
    if rec_art:
        rec_art_payload = {"name": rec_art["art"]["name"], **{k: rec_art[k] for k in ("role", "reason", "unlock")}}

    # Visible target cards (live field enemies vs static lobby targets)
    live_enemies = field.get("enemies") or []
    visible_cards = []
    hidden_small = 0
    defeated_count = 0
    all_defeated = False

    if in_field and live_enemies:
        alive = [e for e in live_enemies if e.get("alive")]
        defeated_count = len(live_enemies) - len(alive)
        all_defeated = len(alive) == 0
        has_major = any(e.get("size") != "Small" for e in alive)
        filtered = alive if (show_small_enemies or not has_major) else [e for e in alive if e.get("size") != "Small"]
        hidden_small = (len(alive) - len(filtered)) if (has_major and not show_small_enemies) else 0

        totals: dict[str, int] = {}
        for e in filtered:
            totals[e["name"]] = totals.get(e["name"], 0) + 1
        seen: dict[str, int] = {}
        for e in filtered:
            seen[e["name"]] = seen.get(e["name"], 0) + 1
            ar = aragami_by_id.get(e.get("aragamiId") or "")
            enraged = bool(e.get("enraged"))
            guide = (
                compute_weapon_hit_guide(
                    ar,
                    blade_name,
                    gun_name,
                    "Enraged" if enraged else "Normal",
                    bonds=e.get("bonds") or [],
                    blade_types=blade_types,
                    blade_stats=blade_stats,
                )
                if ar
                else None
            )
            st_used = (guide or {}).get("stateUsed", "Normal")
            auto_sw = bool(guide and st_used.lower() not in ("normal", "norm", "not measured"))
            visible_cards.append(
                {
                    "key": f"live-{e.get('uid')}-{e.get('ptr')}",
                    "name": e["name"],
                    "size": e.get("size", "Medium"),
                    "instanceTag": f"#{seen[e['name']]}" if totals[e["name"]] > 1 else "",
                    "enraged": enraged,
                    "stateUsed": st_used,
                    "autoSwitched": auto_sw,
                    "weaknesses": (ar.get("weaknesses") or []) if ar else [],
                    "bladeHits": (guide or {}).get("bladeHits", [])[:3],
                    "bladeAvoid": (guide or {}).get("bladeAvoid", [])[:2],
                    "gunHits": (guide or {}).get("gunHits", [])[:2],
                    "note": (guide or {}).get("note", ""),
                    "bonds": [],
                }
            )
    else:
        has_major = any(a.get("size") != "Small" for a in static_targets)
        filtered = (
            static_targets
            if (show_small_enemies or not has_major)
            else [a for a in static_targets if a.get("size") != "Small"]
        )
        hidden_small = (len(static_targets) - len(filtered)) if (has_major and not show_small_enemies) else 0
        for ar in filtered:
            guide = compute_weapon_hit_guide(ar, blade_name, gun_name, state_mode, blade_types=blade_types, blade_stats=blade_stats)
            visible_cards.append(
                {
                    "key": f"static-{ar['id']}",
                    "name": ar["name"],
                    "size": ar.get("size", "Medium"),
                    "instanceTag": "",
                    "enraged": False,
                    "stateUsed": guide.get("stateUsed", "Normal"),
                    "autoSwitched": False,
                    "weaknesses": ar.get("weaknesses") or [],
                    "bladeHits": guide.get("bladeHits", [])[:3],
                    "bladeAvoid": guide.get("bladeAvoid", [])[:2],
                    "gunHits": guide.get("gunHits", [])[:2],
                    "note": guide.get("note", ""),
                    "bonds": ar.get("breakableParts") or [],
                }
            )

    return {
        "mission": {
            "id": mission["id"],
            "title": title,
            "name": mission["name"],
            "rankLabel": rank_label,
            "category": mission.get("category", ""),
            "field": mission.get("field", ""),
            "isSurvival": is_survival,
            "survivalPhase": surv_phase,
            "survivalTotal": surv_total,
        },
        "flagship": flagship_payload,
        "resistedAlerts": resisted_alerts,
        "bestElements": base["bestElements"],
        "incoming": base["incoming"],
        "physicalTypes": base["physicalTypes"],
        "recommendedArt": rec_art_payload,
        "targets": visible_cards,
        "hiddenSmallCount": hidden_small,
        "defeatedCount": defeated_count,
        "allDefeatedInField": all_defeated,
        "totalTargets": len(all_mission_targets) or len(static_targets),
    }


def compute_overlay_briefing(
    targets: list[dict],
    blade_name: str,
    gun_name: str,
    blood_arts_by_id: dict[str, dict],
    is_survival: bool = False,
    state_mode: str = "Normal",
    blood_art_advice: Optional[dict] = None,
    blade_types: Optional[list[str]] = None,
    blade_elements: Optional[list[str]] = None,
) -> dict:
    # Optimal elements & incoming threats
    best_elements = []
    for el in COMBAT_ELEMENTS:
        weak_c = sum(1 for a in targets if el in a.get("weaknesses", []))
        res_c = sum(1 for a in targets if el in a.get("resistances", []))
        if weak_c > 0:
            best_elements.append({"element": el, "weak": weak_c, "resist": res_c, "score": weak_c * 2 - res_c * 2})
    best_elements.sort(key=lambda x: (x["score"], x["weak"]), reverse=True)

    incoming = []
    for el in COMBAT_ELEMENTS:
        c = sum(1 for a in targets if el in a.get("attackElements", []))
        if c > 0:
            incoming.append({"element": el, "count": c})
    incoming.sort(key=lambda x: x["count"], reverse=True)

    # Best damage types overall; on a tie, the ones the main target is weak to go first
    flagship = get_flagship_target(targets)
    main_types = flagship.get("physicalWeaknesses", []) if flagship else []
    phys_counts = []
    for pt, lbl in TYPE_LABEL.items():
        c = sum(1 for a in targets if pt in a.get("physicalWeaknesses", []))
        if c > 0:
            phys_counts.append({"type": pt, "label": lbl, "count": c})
    phys_counts.sort(key=lambda x: (-x["count"], main_types.index(x["type"]) if x["type"] in main_types else 9))

    # Per-target weapon-tailored hit guides (flagship first)
    ordered_targets = sorted(
        targets,
        key=lambda a: (
            SIZE_PRIORITY.get(a.get("size", ""), 0),
            a["id"] not in FRAGILE,
            1 if ("Deusphage" in a.get("tags", []) or "Psion" in a.get("tags", [])) else 0,
        ),
        reverse=True,
    )
    target_guides = [
        {
            "aragami": a,
            "guide": compute_weapon_hit_guide(a, blade_name, gun_name, state_mode, blade_types=blade_types),
        }
        for a in ordered_targets
    ]

    chosen_art = pick_blood_art(
        blood_art_advice or {},
        blood_arts_by_id,
        blade_name,
        targets,
        is_survival=is_survival,
        blade_types=blade_types,
        blade_elements=blade_elements,
    )

    return {
        "flagship": flagship,
        "bestElements": best_elements[:3],
        "incoming": incoming,
        "physicalTypes": phys_counts,
        "targetGuides": target_guides,
        "recommendedArt": chosen_art,
        "bladeLabel": BLADE_PROFILES.get(blade_name, {}).get("label", ""),
        "gunLabel": GUN_PROFILES.get(gun_name, {}).get("label", ""),
    }
