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


BLOOD_ART_REASONS = {
    "short-blade-astral-dive": lambda n, _e: f"Charged aerial dive locks onto {n}'s high weakpoints with fast recovery.",
    "short-blade-killer-bee-stab": lambda n, _e: f"Backstep-lunge precision thrust dodges {n}'s counterattacks cleanly.",
    "short-blade-raider-stab": lambda _n, _e: "Heals HP on pierce lunges — reduces healing item drain in Survival missions.",
    "short-blade-windcutter-barrage": lambda _n, _e: "Rapid slicing Oracle waves sweep packs of small and medium Aragami.",
    "short-blade-piercing-ray": lambda n, _e: f"Extended Oracle thrust reaches {n}'s weakpoints safely.",
    "long-blade-aerial-caliber": lambda n, _e: f"Midair Oracle blades keep consistent Slash pressure on flying {n}.",
    "long-blade-vampiric-blade": lambda _n, _e: "Drains HP on combo finishers to stay healthy through long Survival phases.",
    "long-blade-falling-petal": lambda n, _e: f"Charged Zero Stance finisher punishes {n}'s stagger and down states.",
    "long-blade-arc-caliber": lambda n, _e: f"Extra critical multiplier rewards targeting {n}'s Slash weakpoints.",
    "buster-blade-cc-breaker": lambda n, _e: f"Ignores heavy defense — melts {n}'s armor and hard bond parts.",
    "buster-blade-rage-counter": lambda n, _e: f"Turns {n}'s aggressive rush charges into massive counter-crush openings.",
    "buster-blade-cc-the-end": lambda n, _e: f"Maximum Burst-3 Charge Crush deletes {n} during staggered windows.",
    "buster-blade-crush-wave": lambda _n, _e: "Oracle waves extend Crush range to control clustered Aragami safely.",
    "buster-blade-cc-divider": lambda n, _e: f"High-reach Oracle wave cleaves {n}'s elevated weakpoints cleanly.",
    "boost-hammer-angel-beat": lambda _n, _e: "Restores HP & stamina on hit — keeps you going across multi-phase Survival waves.",
    "boost-hammer-prominence": lambda n, _e: f"Upward Boost Impact reaches {n}'s elevated head and floating core.",
    "boost-hammer-final-blow": lambda n, _e: f"High-multiplier Boost Impact shatters {n}'s Crush weakpoints quickly.",
    "boost-hammer-tenderizer": lambda n, _e: f"Accelerated Boost Rush punishes {n}'s exposed head and bonds.",
    "charge-spear-comet-strike": lambda n, _e: f"Aerial Charge Glide intercepts {n} midair and hits high floating weakpoints.",
    "charge-spear-crimson-glide": lambda n, _e: f"Multi-hit Charge Glide shreds {n}'s Pierce-vulnerable weakpoints.",
    "charge-spear-pain-stinger": lambda n, _e: f"Boosted critical thrust maximizes damage on {n}'s exposed core/head.",
    "variant-scythe-harvest-fang": lambda _n, _e: "Recovers HP on Cleave Fang hits — ideal durability for endurance missions.",
    "variant-scythe-savage-bite": lambda n, _e: f"Long-range Extend Bite slashes {n} safely outside close-range hazards.",
    "variant-scythe-will-o-wisp-cutter": lambda n, e: (
        f"Amplifies {e} elemental damage — huge synergy against {n}'s {e} weakness."
        if e
        else f"Amplifies elemental weakness output across {n}'s vulnerable parts."
    ),
    "variant-scythe-execution": lambda n, _e: f"Huge Slash multiplier bursts down {n} whenever a weakpoint opens.",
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

    # Base briefing from full mission targets
    all_mission_targets = [aragami_by_id[aid] for aid in (mission.get("targetIds") or []) if aid in aragami_by_id]
    base = compute_overlay_briefing(
        all_mission_targets or static_targets,
        blade_name,
        gun_name,
        blood_arts_by_id,
        is_survival=is_survival,
        state_mode=state_mode,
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

    # Recommended Blood Art with tailored reason
    rec_art_payload = None
    rec_art = base.get("recommendedArt")
    if rec_art and rec_art.get("art"):
        art = rec_art["art"]
        f_name = flagship_obj["name"] if flagship_obj else (static_targets[0]["name"] if static_targets else "target")
        best_el = base["bestElements"][0]["element"] if base["bestElements"] else None
        reason_fn = BLOOD_ART_REASONS.get(art["id"])
        reason = reason_fn(f_name, best_el) if reason_fn else f"Tailored for {blade_name} against {f_name}."
        rec_art_payload = {
            "name": art["name"],
            "role": rec_art.get("role", ""),
            "reason": reason,
        }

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
            any_broken = bool(e.get("anyBondBroken"))
            if enraged and any_broken:
                eff_state = "Unbound-Enraged"
            elif enraged:
                eff_state = "Enraged"
            elif any_broken:
                eff_state = "Unbound"
            else:
                eff_state = "Normal"
            guide = compute_weapon_hit_guide(ar, blade_name, gun_name, eff_state) if ar else None
            st_used = (guide or {}).get("stateUsed", "Normal")
            auto_sw = bool(guide and st_used.lower() not in ("normal", "norm", "qualitative"))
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
            guide = compute_weapon_hit_guide(ar, blade_name, gun_name, state_mode)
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
