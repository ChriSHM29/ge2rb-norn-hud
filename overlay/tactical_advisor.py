"""
Weapon-aware GE2RB tactical advisor for the NORN Overlay.
Computes exact per-part "WHERE TO HIT" recommendations tailored to the player's
equipped Blade (Short / Long / Buster / Hammer / Spear / Scythe) and Gun (Sniper / Assault / Blast / Shotgun),
alongside optimal elements, incoming threats, breakable bonds, and weapon-matched Blood Arts.
"""
from typing import Optional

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
SIZE_PRIORITY = {"Large": 4, "God Arc Soldier": 3, "Medium": 2, "Small": 1}


def format_mult(dmg_pct: int) -> str:
    return f"x{dmg_pct / 50.0:.1f}"


def get_flagship_target(targets: list[dict]) -> Optional[dict]:
    if not targets:
        return None
    return sorted(
        targets,
        key=lambda a: (
            1 if ("Deusphage" in a.get("tags", []) or "Psion" in a.get("tags", [])) else 0,
            SIZE_PRIORITY.get(a.get("size", ""), 0),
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
    if low == "enraged":
        for st in states:
            if "enraged" in st["state"].lower():
                return st
    if low == "unbound":
        for st in states:
            if "unbound" in st["state"].lower():
                return st
    return states[0]


def compute_weapon_hit_guide(
    aragami: dict,
    blade_name: str,
    gun_name: str,
    state_mode: str = "Normal",
) -> dict:
    """
    Returns exact WHERE TO HIT (blade_hits, blade_avoid, gun_hits) for a specific Aragami
    given the player's currently equipped Blade and Gun.
    """
    blade_prof = BLADE_PROFILES.get(blade_name, BLADE_PROFILES["Short Blade"])
    gun_prof = GUN_PROFILES.get(gun_name, GUN_PROFILES["Sniper"])

    hz_state = pick_hitzone_state(aragami, state_mode)
    if hz_state and hz_state.get("parts"):
        blade_rows = []
        gun_rows = []

        for p in hz_state["parts"]:
            clean_part = p["part"].replace("(Unbound)", "").strip()
            is_bond = "unbound" in p["part"].lower()

            # Best blade value across this weapon's physical types
            best_b_val = None
            best_b_label = ""
            for key, lbl in blade_prof["keys"]:
                v = p.get(key)
                if v is not None and (best_b_val is None or v > best_b_val):
                    best_b_val = v
                    best_b_label = lbl
            if best_b_val is not None:
                blade_rows.append(
                    {
                        "part": clean_part,
                        "isBond": is_bond,
                        "type": best_b_label,
                        "dmgPct": best_b_val,
                        "mult": format_mult(best_b_val),
                    }
                )

            # Best gun value across this gun's physical types
            best_g_val = None
            best_g_label = ""
            for key, lbl in gun_prof["keys"]:
                v = p.get(key)
                if v is not None and (best_g_val is None or v > best_g_val):
                    best_g_val = v
                    best_g_label = lbl
            if best_g_val is not None:
                gun_rows.append(
                    {
                        "part": clean_part,
                        "isBond": is_bond,
                        "type": best_g_label,
                        "dmgPct": best_g_val,
                        "mult": format_mult(best_g_val),
                    }
                )

        blade_rows.sort(key=lambda x: x["dmgPct"], reverse=True)
        gun_rows.sort(key=lambda x: x["dmgPct"], reverse=True)

        blade_hits = [r for r in blade_rows if r["dmgPct"] >= 45][:3]
        if not blade_hits and blade_rows:
            blade_hits = blade_rows[:2]

        blade_avoid = [r for r in reversed(blade_rows) if r["dmgPct"] <= 20][:2]
        gun_hits = [r for r in gun_rows if r["dmgPct"] >= 45][:2]
        if not gun_hits and gun_rows:
            gun_hits = gun_rows[:1]

        return {
            "hasNumeric": True,
            "stateUsed": hz_state["state"],
            "availableStates": [s["state"] for s in aragami.get("hitzoneStates", [])],
            "bladeHits": blade_hits,
            "bladeAvoid": blade_avoid,
            "gunHits": gun_hits,
            "weaponMatchGood": bool(blade_hits and blade_hits[0]["dmgPct"] >= 55),
        }

    # Qualitative fallback for the 33 Aragami without datamined numeric tables
    qual_hits = []
    for wp in aragami.get("weakpoints", []):
        matching = [t for t in wp.get("types", []) if t in blade_prof["types"]]
        if matching:
            lbl = "Slash" if matching[0] == "Sunder" else matching[0]
            qual_hits.append({"part": wp["part"], "isBond": False, "type": lbl, "dmgPct": None, "mult": "Weak"})
    if not qual_hits:
        for wp in aragami.get("weakpoints", [])[:2]:
            t0 = wp["types"][0] if wp.get("types") else "Physical"
            lbl = "Slash" if t0 == "Sunder" else t0
            qual_hits.append({"part": wp["part"], "isBond": False, "type": lbl, "dmgPct": None, "mult": "Alt"})

    return {
        "hasNumeric": False,
        "stateUsed": "Qualitative",
        "availableStates": [],
        "bladeHits": qual_hits[:3],
        "bladeAvoid": [],
        "gunHits": [],
        "weaponMatchGood": any(r["mult"] == "Weak" for r in qual_hits),
    }


WEAPON_BLOOD_ARTS = {
    "Short Blade": [
        ("short-blade-astral-dive", "Anti-Air Dive", ["winged", "drone", "turret"]),
        ("short-blade-killer-bee-stab", "Agile Thrust", ["lupine", "dragon", "humanoid", "avian"]),
        ("short-blade-raider-stab", "Survival Sustain", ["survival"]),
        ("short-blade-windcutter-barrage", "Wave Clear", ["horde", "beast"]),
        ("short-blade-piercing-ray", "Extended Reach", []),
    ],
    "Long Blade": [
        ("long-blade-aerial-caliber", "Anti-Air Slash", ["winged", "drone", "turret"]),
        ("long-blade-vampiric-blade", "Survival Sustain", ["survival"]),
        ("long-blade-falling-petal", "Boss Burst", ["serpent", "tank", "scorpion"]),
        ("long-blade-arc-caliber", "Weakpoint Crit", []),
    ],
    "Buster Blade": [
        ("buster-blade-cc-breaker", "Armor Break", ["tank", "scorpion", "simian", "croco"]),
        ("buster-blade-rage-counter", "Parry Counter", ["lupine", "dragon"]),
        ("buster-blade-cc-the-end", "Boss Finisher", ["serpent"]),
        ("buster-blade-crush-wave", "AoE Shockwave", ["horde", "survival"]),
        ("buster-blade-cc-divider", "High-Reach Wave", ["winged"]),
    ],
    "Boost Hammer": [
        ("boost-hammer-angel-beat", "Survival Sustain", ["survival"]),
        ("boost-hammer-prominence", "High-Reach Crush", ["winged", "serpent"]),
        ("boost-hammer-final-blow", "Crush Burst", ["tank", "scorpion", "simian"]),
        ("boost-hammer-tenderizer", "Rapid Crush", []),
    ],
    "Charge Spear": [
        ("charge-spear-comet-strike", "Anti-Air Pierce", ["winged", "drone"]),
        ("charge-spear-crimson-glide", "Pierce Rush", ["lupine", "dragon", "tank", "scorpion"]),
        ("charge-spear-pain-stinger", "Weakpoint Crit", []),
    ],
    "Variant Scythe": [
        ("variant-scythe-harvest-fang", "Survival Sustain", ["survival"]),
        ("variant-scythe-savage-bite", "Extended Reach", ["winged", "horde", "serpent"]),
        ("variant-scythe-will-o-wisp-cutter", "Elemental Amp", ["elemental"]),
        ("variant-scythe-execution", "Slash Finisher", []),
    ],
}


def compute_overlay_briefing(
    targets: list[dict],
    blade_name: str,
    gun_name: str,
    blood_arts_by_id: dict[str, dict],
    is_survival: bool = False,
    state_mode: str = "Normal",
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

    # Recommended overall physical types
    phys_counts = []
    for pt, lbl in [("Sunder", "Slash"), ("Crush", "Crush"), ("Pierce", "Pierce")]:
        c = sum(1 for a in targets if pt in a.get("physicalWeaknesses", []))
        if c > 0:
            phys_counts.append({"type": pt, "label": lbl, "count": c})
    phys_counts.sort(key=lambda x: x["count"], reverse=True)

    # Per-target weapon-tailored hit guides (flagship first)
    ordered_targets = sorted(
        targets,
        key=lambda a: (
            1 if ("Deusphage" in a.get("tags", []) or "Psion" in a.get("tags", [])) else 0,
            SIZE_PRIORITY.get(a.get("size", ""), 0),
        ),
        reverse=True,
    )
    target_guides = [
        {
            "aragami": a,
            "guide": compute_weapon_hit_guide(a, blade_name, gun_name, state_mode),
        }
        for a in ordered_targets
    ]

    # Pick best Blood Art specifically for the player's equipped Blade!
    archetypes = {a.get("archetype", "") for a in targets}
    if is_survival:
        archetypes.add("survival")
    if len(targets) >= 3:
        archetypes.add("horde")
    if best_elements and best_elements[0]["weak"] == len(targets) and best_elements[0]["resist"] == 0:
        archetypes.add("elemental")

    chosen_art = None
    for ba_id, role, match_tags in WEAPON_BLOOD_ARTS.get(blade_name, []):
        if ba_id in blood_arts_by_id:
            if not match_tags or any(t in archetypes for t in match_tags):
                chosen_art = {"art": blood_arts_by_id[ba_id], "role": role}
                break
    if not chosen_art:
        fallback_list = WEAPON_BLOOD_ARTS.get(blade_name, [])
        if fallback_list and fallback_list[-1][0] in blood_arts_by_id:
            chosen_art = {"art": blood_arts_by_id[fallback_list[-1][0]], "role": fallback_list[-1][1]}

    return {
        "flagship": get_flagship_target(targets),
        "bestElements": best_elements[:3],
        "incoming": incoming,
        "physicalTypes": phys_counts,
        "targetGuides": target_guides,
        "recommendedArt": chosen_art,
        "bladeLabel": BLADE_PROFILES.get(blade_name, {}).get("label", ""),
        "gunLabel": GUN_PROFILES.get(gun_name, {}).get("label", ""),
    }
