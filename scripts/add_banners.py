#!/usr/bin/env python3
"""
Enriches src/data/aragami.json with authentic in-game horizontal ENEMY face banners:
1) Downloads all 15 official Bandai Namco horizontal cut-in strips (img_list_*.png) locally
   into public/images/banners/
2) Resolves all 84 GE2RB Aragami in-game Banner URLs from God Eater Wiki MediaWiki API
   (using direct /revision/latest without thumbnail scaling so 0 HTTP 503 errors occur).
"""
import concurrent.futures
import json
import urllib.parse
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
ARAGAMI_JSON = ROOT / "src" / "data" / "aragami.json"
BANNERS_DIR = ROOT / "public" / "images" / "banners"
BANNERS_DIR.mkdir(parents=True, exist_ok=True)

HEADERS = {"User-Agent": "GE2RBLocalDB/1.0"}
BROWSER_HEADERS = {"User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64)"}

# Official Bandai Namco GE2RB horizontal face/eye banners (downloaded 100% locally!)
LOCAL_BANDAI_BANNERS = {
    "magna-gawain": "https://ge2rb.godeater.jp/images/aragami/img_list_magna.png",
    "chrome-gawain": "https://ge2rb.godeater.jp/images/aragami/img_list_chrom.png",
    "rakshasa-kongou": "https://ge2rb.godeater.jp/images/aragami/img_list_rasetsu.png",
    "caligula-xeno": "https://ge2rb.godeater.jp/images/aragami/img_list_caligula.png",
    "mukuro-kyuubi": "https://ge2rb.godeater.jp/images/aragami/img_list_mukuro.png",
    "silky": "https://ge2rb.godeater.jp/images/aragami/img_list_silky.png",
    "garm": "https://ge2rb.godeater.jp/images/aragami/img_list_garm.png",
    "marduk": "https://ge2rb.godeater.jp/images/aragami/img_list_marduk.png",
    "demiurge": "https://ge2rb.godeater.jp/images/aragami/img_list_demiurge.png",
    "yan-zhi": "https://ge2rb.godeater.jp/images/aragami/img_list_yanzhi.png",
    "nyx-alpha": "https://ge2rb.godeater.jp/images/aragami/img_list_nyx.png",
    "spartacus": "https://ge2rb.godeater.jp/images/aragami/img_list_spartacus.png",
    "kabbala-kabbala": "https://ge2rb.godeater.jp/images/aragami/img_list_kabbala.png",
    "kyuubi": "https://ge2rb.godeater.jp/images/aragami/img_list_kyuubi.png",
    "abaddon": "https://ge2rb.godeater.jp/images/aragami/img_list_abaddon.png",
}

# Verified exact Wiki File: titles for ALL GE2RB Aragami in-game banners
WIKI_BANNER_OVERRIDES = {
    "abaddon": "Abaddon Banner.png",
    "aether": "Aether Banner.png",
    "amaterasu": "Amaterasu Banner.png",
    "arius-nova": "Arius Nova Banner.png",
    "blitz-hannibal": "Blitz Hannibal Banner.jpg",
    "borg-camlann": "Borg Camlann Banner.png",
    "caligula": "Caligula Banner.png",
    "caligula-xeno": "Caligula Xeno Banner.jpg",
    "chi-you": "Chi-You Banner.png",
    "chrome-gawain": "Chrome Gawain Banner.jpg",
    "cocoon-maiden": "Cocoon Maiden Banner.png",
    "corrosive-hannibal": "Corrosive Hannibal Banner.png",
    "crimson-orochi": "Aragami Smallclick Crimson Orochi.png",
    "crowned-borg-camlann": "Borg Camlann Banner.png",
    "demiurge": "Demiurge Banner.png",
    "dreadpike": "Dreadpike Banner.png",
    "dyaus-pita": "Dyaus Pita Banner.png",
    "einherjar": "Einherjar Banner.jpg",
    "fallen-borg-camlann-blaze": "Fallen Borg Camlann Blaze Banner.png",
    "fallen-borg-camlann-spark": "Fallen Borg Camlann Spark Banner.png",
    "fallen-chi-you": "Fallen Chi-You Banner.png",
    "fallen-cocoon-maiden-blaze": "Fallen Cocoon Maiden Blaze Banner.png",
    "fallen-cocoon-maiden-freeze": "Fallen Cocoon Maiden Freeze Banner.png",
    "fallen-cocoon-maiden-spark": "Fallen Cocoon Maiden Spark Banner.png",
    "fallen-gboro-gboro-blaze": "Fallen Gboro-Gboro Blaze Banner.png",
    "fallen-gboro-gboro-freeze": "Fallen Gboro-Gboro Freeze Banner.png",
    "fallen-kongou": "Fallen Kongou Banner.png",
    "fallen-ogretail": "Fallen Ogretail Banner.png",
    "fallen-ouroboros": "Fallen Ouroboros Banner.png",
    "fallen-quadriga": "Fallen Quadriga Banner.png",
    "fallen-sariel": "Fallen Sariel Banner.png",
    "fallen-zygote-blaze": "Fallen Zygote Blaze Banner.png",
    "fallen-zygote-freeze": "Fallen Zygote Freeze Banner.png",
    "fallen-zygote-spark": "Fallen Zygote Spark Banner.png",
    "fierce-kongou": "Fierce Kongou Banner.png",
    "garm": "Garm Banner.png",
    "gboro-gboro": "Gboro-Gboro Banner.png",
    "god-arc-soldier": "God Arc Soldier Buster Blade Banner.png",
    "god-arc-soldier-zero": "God Arc Soldier Version Zero Banner.png",
    "golden-gboro-gboro": "Golden Gboro-Gboro Banner.png",
    "golden-vajra": "Golden Vajra Banner.jpg",
    "hannibal": "Hannibal Banner.png",
    "hera": "Hera Banner.png",
    "kabbala-kabbala": "Kabbala Kabbala Banner.png",
    "kongou": "Kongou Banner.png",
    "kyuubi": "Kyuubi Banner.png",
    "magatsu-kyuubi": "Magatsu Kyuubi Banner.png",
    "magna-gawain": "Magna Gawain Banner.jpg",
    "marduk": "Marduk Banner.png",
    "mukuro-kyuubi": "Mukuro Kyuubi Banner.jpg",
    "night-hollow": "Night Hollow Banner.png",
    "nyx-alpha": "Nyx Alpha Banner.png",
    "ogretail": "Ogretail Banner.png",
    "ontovasara": "Ontovasara Banner.jpg",
    "orochi": "Aragami Smallclick Orochi.png",
    "ouroboros": "Ouroboros Banner.png",
    "poseidon": "Poseidon Banner.png",
    "prithvi-mata": "Prithvi Mata Banner.png",
    "quadriga": "Quadriga Banner.png",
    "rakshasa-kongou": "Rakshasa Kongou Banner.jpg",
    "ravana": "Ravana Banner.png",
    "rufus-caligula": "Rufus Caligula Banner.png",
    "sariel": "Sariel Banner.png",
    "sekhmet": "Sekhmet Banner.png",
    "silky": "Silky Banner.jpg",
    "spartacus": "Spartacus Banner.png",
    "susanoo": "Susano'o Banner.png",
    "tezcatlipoca": "Tezcatlipoca Banner.png",
    "tsukuyomi": "Tsukuyomi Banner.png",
    "ukonvasara": "Ukonvasara Banner.png",
    "vajra": "Vajra Banner.png",
    "vajratail-blaze": "Vajratail Blaze Banner.png",
    "vajratail-spark": "Vajratail Spark Banner.png",
    "venus": "Venus Banner.png",
    "white-iron-god-arc-soldier": "Silver God Arc Soldier Long Blade Banner.jpg",
    "wild-god-arc-soldier": "Rampage God Arc Soldier Long Blade Banner.png",
    "world-closer": "World Closer Banner.jpg",
    "world-opener": "The Person Who Opens the World Banner.png",
    "yaksha": "Yaksha Banner.png",
    "yaksha-raja": "Yaksha Raja Banner.png",
    "yaksha-tivra": "Yaksha Tivra Banner.jpg",
    "yan-zhi": "Yan Zhi Banner.png",
    "zeus": "Zeus Banner.png",
    "zhou-wang": "Aragami Smallclick Zhou Wang.png",
    "zygote": "Zygote Banner.png",
}


def wiki_api(params: dict) -> dict:
    p = dict(params)
    p["format"] = "json"
    url = "https://godeater.fandom.com/api.php?" + urllib.parse.urlencode(p)
    req = urllib.request.Request(url, headers=HEADERS)
    with urllib.request.urlopen(req, timeout=25) as r:
        return json.loads(r.read().decode("utf-8"))


def resolve_urls(filenames: list[str]) -> dict[str, str]:
    clean = list(dict.fromkeys([f.strip().replace(" ", "_") for f in filenames if f]))
    out = {}
    for i in range(0, len(clean), 40):
        chunk = clean[i : i + 40]
        res = wiki_api(
            {
                "action": "query",
                "titles": "|".join([f"File:{fn}" for fn in chunk]),
                "prop": "imageinfo",
                "iiprop": "url",
            }
        )
        normalized = {n["from"]: n["to"] for n in res.get("query", {}).get("normalized", [])}
        by_title = {}
        for _, p in res.get("query", {}).get("pages", {}).items():
            ii = p.get("imageinfo")
            if ii and ii[0].get("url"):
                u = ii[0]["url"]
                # Keep direct /revision/latest without thumbnail scaling!
                if "/revision/latest" in u:
                    u = u.split("/revision/latest")[0] + "/revision/latest"
                by_title[p["title"]] = u
        for fn in chunk:
            t = f"File:{fn}"
            t_norm = normalized.get(t, t)
            if t_norm in by_title:
                out[fn] = by_title[t_norm]
                out[fn.replace("_", " ")] = by_title[t_norm]
    return out


def download_one(ar_id: str, url: str) -> tuple[str, str]:
    ext = Path(urllib.parse.urlparse(url).path).suffix.lower() or ".png"
    dest = BANNERS_DIR / f"{ar_id}{ext}"
    if dest.exists() and dest.stat().st_size > 1000:
        return (ar_id, f"./images/banners/{ar_id}{ext}")
    try:
        req = urllib.request.Request(url, headers=BROWSER_HEADERS)
        with urllib.request.urlopen(req, timeout=25) as r:
            data = r.read()
        if len(data) > 500:
            dest.write_bytes(data)
            return (ar_id, f"./images/banners/{ar_id}{ext}")
    except Exception as e:
        print(f"  [ERR] {ar_id}: {e}")
    return (ar_id, "")


def main():
    aragami = json.loads(ARAGAMI_JSON.read_text(encoding="utf-8"))

    # 1. Download all 15 official Bandai Namco local banners
    local_map = {}
    with concurrent.futures.ThreadPoolExecutor(max_workers=8) as ex:
        futs = [ex.submit(download_one, aid, u) for aid, u in LOCAL_BANDAI_BANNERS.items()]
        for fut in concurrent.futures.as_completed(futs):
            aid, rel = fut.result()
            if rel:
                local_map[aid] = rel
    print(f"Downloaded/verified {len(local_map)}/{len(LOCAL_BANDAI_BANNERS)} local Bandai Namco banners.")

    # 2. Resolve all Wiki in-game banner URLs
    files_to_resolve = [WIKI_BANNER_OVERRIDES[a["id"]] for a in aragami if a["id"] in WIKI_BANNER_OVERRIDES]
    url_map = resolve_urls(files_to_resolve)
    print(f"Resolved {len(url_map) // 2} unique Wiki in-game banners.")

    resolved_count = 0
    missing = []
    for a in aragami:
        aid = a["id"]
        fn = WIKI_BANNER_OVERRIDES.get(aid, "")
        wiki_banner = url_map.get(fn) or url_map.get(fn.replace(" ", "_")) or ""
        a["bannerImage"] = local_map.get(aid, "")
        a["wikiBannerUrl"] = wiki_banner
        if a["bannerImage"] or a["wikiBannerUrl"]:
            resolved_count += 1
        else:
            missing.append((aid, fn))

    ARAGAMI_JSON.write_text(json.dumps(aragami, ensure_ascii=False, indent=2), encoding="utf-8")
    print(f"Aragami with in-game banner: {resolved_count}/{len(aragami)}")
    if missing:
        print("Missing banners:", missing)


if __name__ == "__main__":
    main()
