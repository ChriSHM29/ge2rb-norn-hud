"""
Precision OCR text -> GE2RB Mission / Aragami matcher.
Designed specifically around real God Eater 2: Rage Burst screen layouts:
- Recognizes the Mission Confirm / Accept screen ("Mission / Yes / No / NAME / CODE NAME / Default Setting")
  so Auto-Watch ONLY switches when a mission is selected/accepted (never flickering while browsing the list!).
- Eliminates fuzzy false positives against HUD words like "OPERATOR", "INFORMATION", "FORMATION".
"""
from difflib import SequenceMatcher
import re
from typing import Optional

HUD_STOPWORDS = {
    "information",
    "formation",
    "operator",
    "mission",
    "mission rank",
    "difficulty",
    "reward",
    "field",
    "other",
    "time limit",
    "default setting",
    "name code name",
    "change",
    "story",
    "free",
    "hard",
    "extra",
    "enemy",
    "yes",
    "no",
    "bgm",
    "fix",
    "god eater 2 rage burst",
}


def normalize_text(text: str) -> str:
    s = text.lower()
    s = s.replace("’", "'").replace("`", "'").replace("—", "-").replace("–", "-")
    s = re.sub(r"[^a-z0-9'\s\-]", " ", s)
    s = re.sub(r"\s+", " ", s).strip()
    return s


def is_mission_confirm_screen(ocr_lines: list[str]) -> bool:
    """
    Returns True when OCR lines clearly come from either:
    1) GE2RB's Mission Confirmation / Deploy screen ("Mission / Yes / No / CODE NAME / Default Setting"), OR
    2) GE2RB's Lobby Active-Accepted Mission Banner ("MISSION < 1 / 2 > | STORY <Title> | Field Report | Time Limit").
    Never triggers on the multi-mission Mission Select scrolling list.
    """
    full = " ".join(normalize_text(l) for l in ocr_lines)
    # Case 2: Lobby Accepted-Mission Status panel ("MISSION < 1/2 > | Field Report | Time Limit")
    if "field report" in full and ("mission" in full or "story" in full or "time limit" in full):
        return True

    signals = 0
    if "code name" in full or "name code name" in full:
        signals += 2
    if "default setting" in full or ("bgm" in full and "operator" in full):
        signals += 2
    if re.search(r"\bfix\b", full) and ("change" in full or "yes" in full):
        signals += 1
    if re.search(r"\byes\b", full) and re.search(r"\bno\b", full) and ("mission" in full or "difficulty" in full):
        signals += 2
    # Explicitly NOT the mission list screen (which has "time limit" + "reward")
    if "time limit" in full and "reward" in full and "code name" not in full:
        return False
    return signals >= 2


def extract_rank_hint(ocr_lines: list[str]) -> Optional[int]:
    full = " ".join(normalize_text(l) for l in ocr_lines)
    m = re.search(r"\b(?:difficulty|rank)\s*(\d{1,2})\b", full)
    if m:
        rv = int(m.group(1))
        if 1 <= rv <= 15:
            return rv
    return None


class MissionMatcher:
    def __init__(self, missions: list[dict], aragami: list[dict]):
        self.missions = missions
        self.aragami = aragami
        self.aragami_by_id = {a["id"]: a for a in aragami}

        self._mission_index = []
        for m in missions:
            norm_name = normalize_text(m["name"])
            if len(norm_name) < 4:
                continue
            target_names = [
                normalize_text(self.aragami_by_id[tid]["name"])
                for tid in m.get("targetIds", [])
                if tid in self.aragami_by_id
            ]
            field_norm = normalize_text(m.get("field", ""))
            self._mission_index.append(
                {
                    "mission": m,
                    "norm_name": norm_name,
                    "words": set(norm_name.split()),
                    "targets": target_names,
                    "field": field_norm,
                }
            )

        self._mission_index.sort(key=lambda x: len(x["norm_name"]), reverse=True)

        self._aragami_index = sorted(
            [(normalize_text(a["name"]), a) for a in aragami if len(normalize_text(a["name"])) >= 4],
            key=lambda x: len(x[0]),
            reverse=True,
        )

    def match_ocr_text(
        self,
        title_lines: list[str],
        context_lines: Optional[list[str]] = None,
        min_confidence: int = 84,
        allow_aragami_fallback: bool = True,
    ) -> Optional[dict]:
        """
        Matches mission titles primarily from `title_lines` (e.g. right-hand GE2RB briefing panel
        or custom calibrated region), using `context_lines` (full game window: Difficulty Rank,
        Field name, Target Aragami names) purely for disambiguation bonuses.
        """
        if not title_lines:
            return None

        cleaned_title = []
        for raw in title_lines:
            n = normalize_text(raw)
            if not n or n in HUD_STOPWORDS or len(n) < 4:
                continue
            cleaned_title.append(n)

        if not cleaned_title:
            return None

        full_title_text = " ".join(cleaned_title)
        all_context = " ".join(normalize_text(l) for l in (context_lines or title_lines))
        rank_hint = extract_rank_hint(context_lines or title_lines)

        best_entry = None
        best_score = 0.0

        for entry in self._mission_index:
            m_name = entry["norm_name"]
            score = 0.0

            # 1. Exact whole-phrase match in title/briefing lines
            if re.search(rf"(?<![a-z0-9]){re.escape(m_name)}(?![a-z0-9])", full_title_text):
                score = 93.0 + min(5.0, len(m_name) * 0.2)
            else:
                # 2. Strict fuzzy line match (prevents "operator" matching "operation r"!)
                best_ratio = 0.0
                for ln in cleaned_title:
                    # Strip leading mission number or STORY/FREE/HARD prefix
                    ln_clean = re.sub(r"^(?:story|free|hard|extra|\d{1,2})\s+", "", ln).strip()
                    if not ln_clean or ln_clean in HUD_STOPWORDS or len(ln_clean) < 4:
                        continue
                    # Reject wildly different lengths
                    if abs(len(ln_clean) - len(m_name)) > max(4, int(len(m_name) * 0.35)):
                        continue
                    ratio = SequenceMatcher(None, m_name, ln_clean).ratio()
                    if ratio > best_ratio:
                        best_ratio = ratio

                # Require strict >= 0.85 similarity (or >= 0.90 for short titles <= 10 chars)
                req_ratio = 0.90 if len(m_name) <= 10 else 0.85
                if best_ratio >= req_ratio:
                    score = best_ratio * 90.0

            if score <= 0:
                continue

            # Disambiguation bonuses using full-screen context (Rank, Field, Targets)
            if entry["field"] and entry["field"] in all_context:
                score += 8.0
            matched_targets = sum(1 for t in entry["targets"] if t and re.search(rf"\b{re.escape(t)}\b", all_context))
            if matched_targets > 0:
                score += min(12.0, matched_targets * 5.0)
            if rank_hint is not None:
                if entry["mission"].get("rank") == rank_hint:
                    score += 7.0
                elif entry["mission"].get("rank") is not None:
                    # Strong penalty when screen explicitly shows Difficulty 10 but candidate is Rank 3!
                    score -= 18.0

            if entry["mission"].get("category") == "Standard":
                score += 0.4

            if score > best_score:
                best_score = score
                best_entry = entry

        if best_entry and best_score >= float(min_confidence):
            return {
                "kind": "mission",
                "confidence": min(99, int(round(best_score))),
                "mission": best_entry["mission"],
                "rawText": " | ".join(title_lines[:4]),
            }

        if not allow_aragami_fallback:
            return None

        # Fallback: direct Aragami detection (useful mid-combat or NORN terminal)
        detected_aragami = []
        buf = " " + full_title_text + " "
        for norm_ar, ar_obj in self._aragami_index:
            if re.search(rf"(?<![a-z0-9]){re.escape(norm_ar)}(?![a-z0-9])", buf):
                detected_aragami.append(ar_obj)
                buf = buf.replace(norm_ar, " ___ ")
                if len(detected_aragami) >= 3:
                    break

        if not detected_aragami:
            best_ar = None
            best_r = 0.0
            for ln in cleaned_title:
                ln_clean = re.sub(r"^(?:target|enemy|boss)\s+", "", ln).strip()
                if len(ln_clean) < 5 or ln_clean in HUD_STOPWORDS:
                    continue
                for norm_ar, ar_obj in self._aragami_index:
                    if abs(len(ln_clean) - len(norm_ar)) > 4:
                        continue
                    r = SequenceMatcher(None, norm_ar, ln_clean).ratio()
                    if r > best_r:
                        best_r = r
                        best_ar = ar_obj
            if best_ar and best_r >= 0.85:
                detected_aragami.append(best_ar)

        if detected_aragami:
            return {
                "kind": "aragami",
                "confidence": 85,
                "aragami": detected_aragami,
                "rawText": " | ".join(title_lines[:4]),
            }

        return None
