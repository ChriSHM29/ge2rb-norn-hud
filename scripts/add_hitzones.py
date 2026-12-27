#!/usr/bin/env python3
"""
Enriches src/data/aragami.json with exact per-body-part hitzone tables (Damage Taken % = 100 - Wiki Defense %)
across Normal / Unbound / Enraged / Unbound-Enraged states, plus Status Effect Resistance & Duration tables
from God Eater Wiki <Aragami>/Advanced Information pages.
"""
import html as html_lib
import json
import re
import urllib.parse
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
ARAGAMI_JSON = ROOT / "src" / "data" / "aragami.json"
HEADERS = {"User-Agent": "GE2RBLocalDB/1.0"}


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


def parse_def_to_dmg_taken(raw: str):
    """Converts wiki defense % (0..100, lower = weaker) to Damage Taken % (0..100, higher = more damage)."""
    s = strip_wt(raw)
    if not s or s in ("-", "—", "?", "??", "N/A", "n/a"):
        return None
    m = re.search(r"(\d+(?:\.\d+)?)", s)
    if not m:
        return None
    val = float(m.group(1))
    # Clamp cleanly to 0..100 defense -> 100..0 damage taken
    dmg = int(round(max(0.0, min(100.0, 100.0 - val))))
    return dmg


def wiki_api(params: dict) -> dict:
    p = dict(params)
    p["format"] = "json"
    url = "https://godeater.fandom.com/api.php?" + urllib.parse.urlencode(p)
    req = urllib.request.Request(url, headers=HEADERS)
    with urllib.request.urlopen(req, timeout=25) as r:
        return json.loads(r.read().decode("utf-8"))


def parse_wiki_table_rows(tbl: str) -> list[list[str]]:
    rows = re.split(r"\n\|-[^\n]*", tbl)
    parsed = []
    for row in rows[1:]:
        rs = re.sub(r"\|\}\s*$", "", row).strip()
        if not rs or rs.startswith("!"):
            continue
        cells = []
        for line in rs.split("\n"):
            ls = line.strip()
            if not ls or ls == "|}" or ls.startswith("!"):
                continue
            if ls.startswith("|"):
                for ch in ls[1:].split("||"):
                    ch = ch.strip()
                    if "|" in ch and any(
                        k in ch.split("|", 1)[0].lower()
                        for k in ("style=", "colspan", "rowspan", "align", "scope", "width", "bgcolor")
                    ):
                        ch = ch.split("|", 1)[1].strip()
                    cells.append(strip_wt(ch))
            elif cells:
                cells[-1] += " " + strip_wt(ls)
        if cells:
            parsed.append(cells)
    return parsed


def parse_defense_table(tbl: str) -> list[dict]:
    """Parses a 10-column Defense Attributes table: Part, Gun(Crush,Pierce), Blade(Sunder,Crush,Pierce), Elem(Blaze,Freeze,Spark,Divine)."""
    rows = parse_wiki_table_rows(tbl)
    parts = []
    for cells in rows:
        if len(cells) < 10:
            continue
        part_name = cells[0].strip()
        if not part_name or part_name.lower() in ("part", "parts", "body part"):
            continue
        vals = [parse_def_to_dmg_taken(c) for c in cells[1:10]]
        if all(v is None for v in vals):
            continue
        parts.append(
            {
                "part": part_name,
                "gunCrush": vals[0],
                "gunPierce": vals[1],
                "bladeSunder": vals[2],
                "bladeCrush": vals[3],
                "bladePierce": vals[4],
                "blaze": vals[5],
                "freeze": vals[6],
                "spark": vals[7],
                "divine": vals[8],
            }
        )
    return parts


def extract_hitzone_states(wt: str) -> list[dict]:
    m_start = re.search(r"(?:==+\s*Defense Attributes\s*==+|\{\{Heading[A-Z]?\s*\|\s*Defense Attributes\s*\}\})", wt, re.I)
    if not m_start:
        return []
    rest = wt[m_start.end() :]
    m_next = re.search(r"(?:\n==+[^=\n]+==+|\{\{Heading[A-Z]?\s*\|)", rest)
    seg = rest[: m_next.start()] if m_next else rest

    states = []
    if "<tabber>" in seg:
        inner_m = re.search(r"<tabber>(.*?)</tabber>", seg, re.S)
        inner = inner_m.group(1) if inner_m else seg.split("<tabber>", 1)[1]
        for block in re.split(r"\n\|-\|\s*\n?", inner):
            block = block.strip()
            if not block or "=" not in block:
                continue
            label, body = block.split("=", 1)
            label = strip_wt(label).strip()
            # Skip non-GE2RB / GE3-only or GER-only tabs if GE2RB/Normal already exists
            if re.search(r"\bGE3\b|God Eater 3", label, re.I):
                continue
            tables = re.findall(r"\{\|.*?\|\}", body, re.S)
            for tbl in tables:
                parts = parse_defense_table(tbl)
                if parts:
                    states.append({"state": label or "Normal", "parts": parts})
                    break
    else:
        tables = re.findall(r"\{\|.*?\|\}", seg, re.S)
        for idx, tbl in enumerate(tables):
            parts = parse_defense_table(tbl)
            if parts:
                states.append({"state": "Normal" if idx == 0 else f"State {idx + 1}", "parts": parts})

    return states


def extract_status_resistances(wt: str) -> list[dict]:
    tables = re.findall(r"\{\|.*?\|\}", wt, re.S)
    for tbl in tables:
        if "Condition" in tbl and "Resistance" in tbl and "Duration" in tbl:
            rows = parse_wiki_table_rows(tbl)
            out = []
            for cells in rows:
                if len(cells) >= 4 and cells[0].lower() != "condition":
                    out.append(
                        {
                            "condition": cells[0],
                            "resistance": cells[1],
                            "increase": cells[2],
                            "duration": cells[3],
                        }
                    )
            if out:
                return out
    return []


def main():
    aragami = json.loads(ARAGAMI_JSON.read_text(encoding="utf-8"))

    # Map aragami id -> exact Wiki Advanced Information title
    title_for_id = {}
    for a in aragami:
        wiki_base = "Dyaus Pita (Heavenly Father)" if a["id"] == "dyaus-pita" else a["name"]
        title_for_id[a["id"]] = f"{wiki_base}/Advanced Information"

    all_titles = list(dict.fromkeys(title_for_id.values()))
    pages_wt = {}
    for i in range(0, len(all_titles), 35):
        chunk = all_titles[i : i + 35]
        res = wiki_api(
            {
                "action": "query",
                "prop": "revisions",
                "rvprop": "content",
                "rvslots": "main",
                "titles": "|".join(chunk),
                "redirects": "1",
            }
        )
        redirects = {r["from"]: r["to"] for r in res.get("query", {}).get("redirects", [])}
        normalized = {n["from"]: n["to"] for n in res.get("query", {}).get("normalized", [])}
        by_title = {}
        for _, p in res.get("query", {}).get("pages", {}).items():
            if "revisions" in p:
                by_title[p["title"]] = p["revisions"][0]["slots"]["main"]["*"]
        for orig in chunk:
            t = redirects.get(normalized.get(orig, orig), normalized.get(orig, orig))
            if t in by_title:
                pages_wt[orig] = by_title[t]

    hz_count = 0
    enraged_count = 0
    status_count = 0
    for a in aragami:
        wt = pages_wt.get(title_for_id[a["id"]], "")
        states = extract_hitzone_states(wt) if wt else []
        statuses = extract_status_resistances(wt) if wt else []
        a["hitzoneStates"] = states
        a["statusResistances"] = statuses
        if states:
            hz_count += 1
            if any("enraged" in st["state"].lower() for st in states):
                enraged_count += 1
        if statuses:
            status_count += 1

    ARAGAMI_JSON.write_text(json.dumps(aragami, ensure_ascii=False, indent=2), encoding="utf-8")
    print(f"Aragami with exact per-part hitzones: {hz_count} / {len(aragami)}")
    print(f"Aragami with Enraged/multi-state hitzones: {enraged_count}")
    print(f"Aragami with Status Resistance tables: {status_count} / {len(aragami)}")

    # Spot check Vajra & Borg Camlann
    for check_id in ("vajra", "borg-camlann", "kongou", "sariel", "dyaus-pita"):
        obj = next((x for x in aragami if x["id"] == check_id), None)
        if obj and obj["hitzoneStates"]:
            st0 = obj["hitzoneStates"][0]
            print(f"  Sample {obj['name']}: states={[s['state'] for s in obj['hitzoneStates']]}, parts={len(st0['parts'])}, first={st0['parts'][0]}, statuses={len(obj['statusResistances'])}")


if __name__ == "__main__":
    main()
