#!/usr/bin/env python3
"""
Builds the complete local God Eater 2: Rage Burst dataset (JSON + local official images)
from God Eater Fandom Wiki (MediaWiki API), GE2RB ATWIKI, and Official Bandai Namco GE portals.
"""
import concurrent.futures
import html as html_lib
import json
import re
import urllib.parse
import urllib.request
from collections import defaultdict
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
DATA_DIR = ROOT / "src" / "data"
IMG_ARAGAMI_DIR = ROOT / "public" / "images" / "aragami"
IMG_STAGE_DIR = ROOT / "public" / "images" / "stages"

DATA_DIR.mkdir(parents=True, exist_ok=True)
IMG_ARAGAMI_DIR.mkdir(parents=True, exist_ok=True)
IMG_STAGE_DIR.mkdir(parents=True, exist_ok=True)

HEADERS = {"User-Agent": "GE2RBLocalDB/1.0 (local-reference-tool)"}
BROWSER_HEADERS = {"User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64)"}


def fetch_url(url: str, headers=None, timeout=25) -> bytes:
    req = urllib.request.Request(url, headers=headers or HEADERS)
    with urllib.request.urlopen(req, timeout=timeout) as r:
        return r.read()


def wiki_api(params: dict) -> dict:
    p = dict(params)
    p["format"] = "json"
    url = "https://godeater.fandom.com/api.php?" + urllib.parse.urlencode(p)
    return json.loads(fetch_url(url).decode("utf-8"))


def get_wiki_pages(titles: list[str]) -> dict[str, str]:
    out = {}
    unique = list(dict.fromkeys([t.strip() for t in titles if t and t.strip()]))
    for i in range(0, len(unique), 40):
        chunk = unique[i : i + 40]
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
        pages_by_title = {}
        for _, p in res.get("query", {}).get("pages", {}).items():
            if "revisions" in p:
                pages_by_title[p["title"]] = p["revisions"][0]["slots"]["main"]["*"]
        for orig in chunk:
            t = normalized.get(orig, orig)
            t = redirects.get(t, t)
            if t in pages_by_title:
                out[orig] = pages_by_title[t]
                out[t] = pages_by_title[t]
    return out


def slugify(text: str) -> str:
    s = text.lower().strip()
    s = re.sub(r"['’]", "", s)
    s = re.sub(r"[^a-z0-9]+", "-", s)
    return s.strip("-")


def strip_wikitext(text: str) -> str:
    if not text:
        return ""
    s = html_lib.unescape(text)
    s = re.sub(r"<!--.*?-->", "", s, flags=re.S)
    s = re.sub(r"<ref[^>]*>.*?</ref>", "", s, flags=re.S | re.I)
    s = re.sub(r"<ref[^/]*/>", "", s, flags=re.I)
    s = re.sub(r"<br\s*/?>", ", ", s, flags=re.I)
    s = re.sub(r"</?(?:font|span|small|big|b|i|u|sup|sub|center|div|p)[^>]*>", "", s, flags=re.I)
    s = re.sub(r"\[\[File:[^\]]+\]\]", "", s, flags=re.I)
    s = re.sub(r"\[\[([^|\]]+)\|([^\]]+)\]\]", r"\2", s)
    s = re.sub(r"\[\[([^\]]+)\]\]", r"\1", s)
    s = re.sub(r"'''?", "", s)
    s = re.sub(r"\{\{[^}]*\}\}", "", s)
    s = re.sub(r"\s+", " ", s).strip()
    return s


# =====================================================================
# 1. COMPLETE JP -> OFFICIAL ENGLISH GE2RB SALVAGE ITEM DICTIONARY
# =====================================================================
JP_ITEM_MAP = {
    "いわくつきの刀": ("Cursed Katana", "Relic & Salvage", 240),
    "アダマンタイト": ("Adamantite", "Rare & High-Tier", 1200),
    "アムリタ": ("Amrita", "Organic & Medical", 1200),
    "アラガミ 糸": ("Aragami Thread", "Fiber & Cloth", 220),
    "アラガミ糸": ("Aragami Thread", "Fiber & Cloth", 220),
    "アラガミ 紡糸": ("Aragami Yarn", "Fiber & Cloth", 1000),
    "アラガミ紡糸": ("Aragami Yarn", "Fiber & Cloth", 1000),
    "アラガミエキス": ("Aragami Extract", "Organic & Medical", 1200),
    "アラガミ繊維": ("Aragami Fiber", "Fiber & Cloth", 1200),
    "超アラガミ繊維": ("Super Aragami Fiber", "Rare & High-Tier", 2400),
    "アラミド繊維": ("Aramid Fiber", "Fiber & Cloth", 220),
    "アリアドネの糸": ("Ariadne's Thread", "Fiber & Cloth", 220),
    "アリアドネの糸繭": ("Ariadne's Cocoon", "Rare & High-Tier", 1200),
    "ウール": ("Wool", "Fiber & Cloth", 50),
    "エリクサー": ("Elixir", "Organic & Medical", 1200),
    "エーテル": ("Ether", "Organic & Medical", 260),
    "オイル": ("Oil", "Organic & Medical", 60),
    "オラクル氷石": ("Oracle Freeze Stone", "Mineral & Crystal", 1000),
    "オラクル火石": ("Oracle Blaze Stone", "Mineral & Crystal", 1000),
    "オラクル輝晶": ("Oracle Spark Crystal", "Rare & High-Tier", 2200),
    "オラクル輝石": ("Oracle Glint Stone", "Mineral & Crystal", 1000),
    "オラクル雷石": ("Oracle Spark Stone", "Mineral & Crystal", 1000),
    "オリハルコン": ("Orihalcum", "Rare & High-Tier", 1500),
    "オーク": ("Oak", "Organic & Medical", 220),
    "カシミヤ": ("Cashmere", "Fiber & Cloth", 1000),
    "ガラス繊維": ("Glass Fiber", "Fiber & Cloth", 220),
    "コバルト": ("Cobalt", "Metal & Ore", 60),
    "コーティング剤": ("Coating Agent", "Organic & Medical", 220),
    "ジュラルミン": ("Duralumin", "Metal & Ore", 60),
    "ジュラルミン鋼": ("Duralumin Steel", "Metal & Ore", 260),
    "スエード": ("Suede", "Fiber & Cloth", 1000),
    "セラミックプレート": ("Ceramic Plate", "Metal & Ore", 60),
    "タングステン": ("Tungsten", "Metal & Ore", 220),
    "タングステン合金": ("Tungsten Alloy", "Metal & Ore", 1200),
    "ダマスカス鋼": ("Damascus Steel", "Metal & Ore", 220),
    "チタン": ("Titanium", "Metal & Ore", 200),
    "チタン合金": ("Titanium Alloy", "Metal & Ore", 1000),
    "ドリル": ("Drill", "Relic & Salvage", 260),
    "ナイロン": ("Nylon", "Fiber & Cloth", 60),
    "ニオブ": ("Niobium", "Rare & High-Tier", 1200),
    "ニッケル": ("Nickel", "Metal & Ore", 60),
    "ニッケルクロモリ鋼": ("Nickel-Chromoly Steel", "Metal & Ore", 1000),
    "ニット": ("Knit", "Fiber & Cloth", 60),
    "ハーブ": ("Herbs", "Organic & Medical", 80),
    "ハーブケース": ("Herb Case", "Organic & Medical", 60),
    "ヒヒイロカネ": ("Hihi'irokane", "Rare & High-Tier", 1000),
    "ヒヒイロカネ片": ("Hihi'irokane Chip", "Mineral & Crystal", 220),
    "フリース": ("Fleece", "Fiber & Cloth", 220),
    "プラスチック": ("Plastic", "Relic & Salvage", 50),
    "プラチナ": ("Platinum", "Rare & High-Tier", 1200),
    "ポリエステル": ("Polyester", "Fiber & Cloth", 220),
    "ポリカーボネート": ("Polycarbonate", "Relic & Salvage", 220),
    "マグネシウム": ("Magnesium", "Metal & Ore", 60),
    "マナ水晶": ("Mana Crystal", "Rare & High-Tier", 1000),
    "マナ結晶": ("Pure Mana Crystal", "Rare & High-Tier", 2200),
    "マナ石": ("Mana Stone", "Mineral & Crystal", 220),
    "マナ石片": ("Mana Stone Chip", "Mineral & Crystal", 50),
    "マホガニー": ("Mahogany", "Organic & Medical", 1000),
    "マホガニー木片": ("Mahogany Chip", "Organic & Medical", 220),
    "マンガン鋼": ("Manganese Steel", "Metal & Ore", 220),
    "ミスリル銀": ("Mithril Silver", "Rare & High-Tier", 1200),
    "メディカルキットA": ("Medical Kit A", "Organic & Medical", 60),
    "メディカルキットB": ("Medical Kit B", "Organic & Medical", 220),
    "メディカルキットC": ("Medical Kit C", "Organic & Medical", 600),
    "メディカルキットD": ("Medical Kit D", "Organic & Medical", 1200),
    "モーリュ": ("Moly", "Organic & Medical", 1000),
    "ヤドリギ": ("Mistletoe", "Organic & Medical", 60),
    "上絹糸": ("Fine Silk", "Fiber & Cloth", 1000),
    "人工皮革": ("Synthetic Leather", "Fiber & Cloth", 60),
    "低品質ゴム": ("Inferior Rubber", "Relic & Salvage", 50),
    "低強度アラミド繊維": ("Weak Aramid Fiber", "Fiber & Cloth", 50),
    "低強度タングステン": ("Brittle Tungsten", "Metal & Ore", 50),
    "低強度チタン": ("Brittle Titanium", "Metal & Ore", 50),
    "低強度工具鋼": ("Weak Tool Steel", "Metal & Ore", 60),
    "低強度電磁鋼": ("Weak Electromagnetic Steel", "Metal & Ore", 60),
    "低温用合金": ("Cryogenic Alloy", "Metal & Ore", 260),
    "低純度塗布剤": ("Impure Liniment", "Organic & Medical", 50),
    "低純度玉鋼": ("Impure Tamahagane", "Metal & Ore", 60),
    "低純度軟鉄": ("Impure Soft Iron", "Metal & Ore", 50),
    "作業着A": ("Work Uniform A", "Relic & Salvage", 50),
    "作業着B": ("Work Uniform B", "Relic & Salvage", 200),
    "作業着C": ("Work Uniform C", "Relic & Salvage", 600),
    "作業着D": ("Work Uniform D", "Relic & Salvage", 1000),
    "古いドリル": ("Old Drill", "Relic & Salvage", 150),
    "古びたおれた刀": ("Weathered Broken Katana", "Relic & Salvage", 60),
    "古びた折れた刀": ("Weathered Broken Katana", "Relic & Salvage", 60),
    "古びた服A": ("Worn Clothes A", "Relic & Salvage", 50),
    "古びた服B": ("Worn Clothes B", "Relic & Salvage", 200),
    "古びた服C": ("Worn Clothes C", "Relic & Salvage", 600),
    "古びた服D": ("Worn Clothes D", "Relic & Salvage", 1000),
    "古びた鋼材": ("Weathered Steel Beam", "Metal & Ore", 60),
    "哲学者の石": ("Philosopher's Stone", "Rare & High-Tier", 1500),
    "塗布剤": ("Liniment", "Organic & Medical", 220),
    "壊れたドリル": ("Broken Drill", "Relic & Salvage", 60),
    "変若水": ("Rejuvenation Water", "Organic & Medical", 1000),
    "変質した岩A": ("Eroded Rock A", "Mineral & Crystal", 50),
    "変質した岩B": ("Eroded Rock B", "Mineral & Crystal", 200),
    "変質した岩C": ("Eroded Rock C", "Mineral & Crystal", 600),
    "変質した岩D": ("Eroded Rock D", "Mineral & Crystal", 1000),
    "小さな木像": ("Small Wooden Statue", "Relic & Salvage", 60),
    "工具鋼": ("Tool Steel", "Metal & Ore", 220),
    "年代物の名刀": ("Antique Masterwork Katana", "Rare & High-Tier", 1200),
    "年代物の木像": ("Antique Wooden Statue", "Rare & High-Tier", 1000),
    "廃棄されたサイクルA": ("Discarded Cycle A", "Relic & Salvage", 60),
    "廃棄されたサイクルB": ("Discarded Cycle B", "Relic & Salvage", 220),
    "廃棄されたサイクルC": ("Discarded Cycle C", "Relic & Salvage", 600),
    "廃棄されたサイクルD": ("Discarded Cycle D", "Relic & Salvage", 1200),
    "廃棄された武器A": ("Discarded Weapon A", "Relic & Salvage", 60),
    "廃棄された武器B": ("Discarded Weapon B", "Relic & Salvage", 220),
    "廃棄された武器C": ("Discarded Weapon C", "Relic & Salvage", 600),
    "廃棄された武器D": ("Discarded Weapon D", "Relic & Salvage", 1200),
    "廃棄された盾A": ("Discarded Shield A", "Relic & Salvage", 60),
    "廃棄された盾B": ("Discarded Shield B", "Relic & Salvage", 220),
    "廃棄された盾C": ("Discarded Shield C", "Relic & Salvage", 600),
    "廃棄された盾D": ("Discarded Shield D", "Relic & Salvage", 1200),
    "廃棄された閃光弾": ("Discarded Stun Grenade", "Relic & Salvage", 60),
    "強化アラミド繊維": ("Reinforced Aramid Fiber", "Fiber & Cloth", 1000),
    "強化ガラス繊維": ("Reinforced Glass Fiber", "Fiber & Cloth", 1000),
    "強化セラミック": ("Reinforced Ceramic", "Metal & Ore", 1000),
    "強化ポリカーボネート": ("Reinforced Polycarbonate", "Relic & Salvage", 1000),
    "強化電磁鋼": ("Reinforced Electromagnetic Steel", "Metal & Ore", 1200),
    "強工具鋼": ("Strong Tool Steel", "Metal & Ore", 1000),
    "折れた刀": ("Broken Katana", "Relic & Salvage", 200),
    "木像": ("Wooden Statue", "Relic & Salvage", 220),
    "木化石": ("Fossil Wood", "Mineral & Crystal", 1000),
    "木化石樹皮": ("Fossil Bark", "Organic & Medical", 60),
    "木化石片": ("Fossil Wood Chip", "Mineral & Crystal", 220),
    "毒": ("Poison", "Organic & Medical", 220),
    "毒性メタル": ("Toxic Metal", "Metal & Ore", 60),
    "毒草": ("Poison Herb", "Organic & Medical", 60),
    "氷晶": ("Freeze Crystal", "Mineral & Crystal", 220),
    "氷石": ("Freeze Stone", "Mineral & Crystal", 60),
    "漢方": ("Herbal Medicine", "Organic & Medical", 220),
    "火晶": ("Blaze Crystal", "Mineral & Crystal", 220),
    "火石": ("Blaze Stone", "Mineral & Crystal", 60),
    "炭素繊維": ("Carbon Fiber", "Fiber & Cloth", 60),
    "牛革": ("Cowhide", "Fiber & Cloth", 220),
    "玉鋼": ("Tamahagane", "Metal & Ore", 220),
    "砂金": ("Gold Dust", "Mineral & Crystal", 60),
    "神玉鋼": ("Divine Tamahagane", "Rare & High-Tier", 1500),
    "糸": ("Thread", "Fiber & Cloth", 50),
    "絹": ("Silk", "Fiber & Cloth", 220),
    "綿": ("Cotton", "Fiber & Cloth", 50),
    "耐熱合金": ("Heatproof Alloy", "Metal & Ore", 260),
    "聖水": ("Holy Water", "Organic & Medical", 60),
    "賢者の石": ("Sage's Stone", "Rare & High-Tier", 1500),
    "超硬合金": ("Superalloy", "Rare & High-Tier", 1200),
    "超純度オイル": ("Ultra-Pure Oil", "Rare & High-Tier", 2200),
    "超純度ヤドリギ": ("Ultra-Pure Mistletoe", "Rare & High-Tier", 2200),
    "軟鉄": ("Soft Iron", "Metal & Ore", 220),
    "輝晶": ("Glint Crystal", "Mineral & Crystal", 220),
    "輝石": ("Glint Stone", "Mineral & Crystal", 60),
    "重毒性メタル": ("Heavy Toxic Metal", "Rare & High-Tier", 1200),
    "金": ("Gold", "Mineral & Crystal", 260),
    "銀": ("Silver", "Mineral & Crystal", 220),
    "鋼材A": ("Steel Beam A", "Metal & Ore", 60),
    "鋼材B": ("Steel Beam B", "Metal & Ore", 220),
    "鋼材C": ("Steel Beam C", "Metal & Ore", 600),
    "隕鉄": ("Meteorite", "Rare & High-Tier", 1000),
    "隕鉄片": ("Meteorite Chip", "Mineral & Crystal", 220),
    "雷晶": ("Spark Crystal", "Mineral & Crystal", 220),
    "雷石": ("Spark Stone", "Mineral & Crystal", 60),
    "電磁鋼": ("Electromagnetic Steel", "Metal & Ore", 220),
    "高品質ゴム": ("Superior Rubber", "Relic & Salvage", 1000),
    "高純度オイル": ("Pure Oil", "Organic & Medical", 1000),
    "高純度ダマスカス鋼": ("Pure Damascus Steel", "Rare & High-Tier", 1200),
    "高純度ヤドリギ": ("Pure Mistletoe", "Organic & Medical", 1000),
    "高純度玉鋼": ("Pure Tamahagane", "Rare & High-Tier", 1000),
    "高純度軟鉄": ("Pure Soft Iron", "Metal & Ore", 1000),
    "高純度金": ("Pure Gold", "Rare & High-Tier", 1200),
    "高純度銀": ("Pure Silver", "Rare & High-Tier", 1000),
    "高速度鋼": ("High-Speed Steel", "Metal & Ore", 1000),
    "黒曜鉄": ("Obsidian Iron", "Rare & High-Tier", 1200),
    "黒鉄": ("Black Iron", "Metal & Ore", 60),
    "黒鋼": ("Black Steel", "Metal & Ore", 260),
}

# =====================================================================
# 2. OFFICIAL BANDAI NAMCO & ATWIKI LOCAL IMAGE SOURCES (NON-GATED!)
# =====================================================================
OFFICIAL_ARAGAMI_URLS = {
    "magna-gawain": "https://ge2rb.godeater.jp/images/aragami/img_magna.jpg",
    "chrome-gawain": "https://ge2rb.godeater.jp/images/aragami/img_chrom.jpg",
    "rakshasa-kongou": "https://ge2rb.godeater.jp/images/aragami/img_rasetsu.jpg",
    "caligula-xeno": "https://ge2rb.godeater.jp/images/aragami/img_caligula.jpg",
    "mukuro-kyuubi": "https://ge2rb.godeater.jp/images/aragami/img_mukuro.jpg",
    "kyuubi": "https://ge2rb.godeater.jp/images/aragami/img_kyuubi.jpg",
    "silky": "https://ge2rb.godeater.jp/images/aragami/img_silky.jpg",
    "garm": "https://ge2rb.godeater.jp/images/aragami/img_garm.jpg",
    "marduk": "https://ge2rb.godeater.jp/images/aragami/img_marduk.jpg",
    "demiurge": "https://ge2rb.godeater.jp/images/aragami/img_demiurge.jpg",
    "yan-zhi": "https://ge2rb.godeater.jp/images/aragami/img_yanzhi.jpg",
    "nyx-alpha": "https://ge2rb.godeater.jp/images/aragami/img_nyx.jpg",
    "spartacus": "https://ge2rb.godeater.jp/images/aragami/img_spartacus.jpg",
    "kabbala-kabbala": "https://ge2rb.godeater.jp/images/aragami/img_kabbala.jpg",
    "abaddon": "https://ge2rb.godeater.jp/images/aragami/img_abaddon.jpg",
    "orochi": "https://ge2rb.godeater.jp/images/update_free/v120/img_04-01.jpg",
    "crimson-orochi": "https://ge2rb.godeater.jp/images/update_free/v120/img_03-01.jpg",
    "dyaus-pita": "https://ger.godeater.jp/images/feature/aragami/img_aragami_01.png",
    "chi-you": "https://ger.godeater.jp/images/feature/aragami/img_aragami_02_04.jpg",
    "sariel": "https://ger.godeater.jp/images/feature/aragami/img_aragami_02_05.jpg",
    "vajra": "https://ge3.godeater.jp/images/aragami/successive/img_ss_01.jpg",
    "hannibal": "https://ge3.godeater.jp/images/aragami/successive/img_ss_05.jpg",
}

STAGE_DEFINITIONS = [
    {
        "id": "abandoned-city",
        "name": "Abandoned City",
        "jpName": "黎明の亡都",
        "altNames": ["Dead City at Dawn", "Ruinscity"],
        "region": "GE2 Field",
        "wikiPage": "Abandoned City",
        "atwikiId": "870",
        "previewUrl": "https://ge2rb.godeater.jp/images/world/btn_list_reimei.jpg",
        "mapUrl": "https://img.atwiki.jp/godeater2/attach/158/8/%E9%BB%8E%E6%98%8E%E3%81%AE%E4%BA%A1%E9%83%BD.jpg",
        "fallbackDesc": "Collapsed metropolis ruins featuring a public square, overgrown conservatory, and old library.",
    },
    {
        "id": "city-of-mercy",
        "name": "City of Mercy",
        "jpName": "贖罪の街",
        "altNames": ["City of mercy", "Town of Atonement"],
        "region": "Classic Fenrir Field",
        "wikiPage": "City of Mercy",
        "atwikiId": "907",
        "previewUrl": "https://ge2rb.godeater.jp/images/world/btn_list_syokuzai.jpg",
        "mapUrl": "https://img.atwiki.jp/godeater2/attach/152/2/%E8%B4%96%E7%BD%AA%E3%81%AE%E8%A1%97.jpg",
        "fallbackDesc": "Residential district encircled by anti-Aragami walls with a central church standing amid quiet ruins.",
    },
    {
        "id": "wailing-plains",
        "name": "Wailing Plains",
        "jpName": "嘆きの平原",
        "altNames": ["Plains of Grief"],
        "region": "Classic Fenrir Field",
        "wikiPage": "Wailing Plains",
        "atwikiId": "904",
        "previewUrl": "https://ge2rb.godeater.jp/images/world/btn_list_nageki.jpg",
        "mapUrl": "https://img.atwiki.jp/godeater2/attach/154/4/%E5%98%86%E3%81%8D%E3%81%AE%E5%B9%B3%E5%8E%9F.jpg",
        "fallbackDesc": "Storm-swept former high-rise plains ringed by tornadoes around an unexplained central crater.",
    },
    {
        "id": "sunken-grid",
        "name": "Sunken Grid",
        "jpName": "鉄塔の森",
        "altNames": ["Forest of Pylons"],
        "region": "Classic Fenrir Field",
        "wikiPage": "Sunken Grid",
        "atwikiId": "905",
        "previewUrl": "https://ge2rb.godeater.jp/images/world/btn_list_tetto.jpg",
        "mapUrl": "https://img.atwiki.jp/godeater2/attach/153/3/%E9%89%84%E5%A1%94%E3%81%AE%E6%A3%AE.jpg",
        "fallbackDesc": "Flooded power plant skeleton where steel transmission towers rise out of mossy water.",
    },
    {
        "id": "tranquil-temple",
        "name": "Tranquil Temple",
        "jpName": "鎮魂の廃寺",
        "altNames": ["Temple of Lament", "Traquil Temple"],
        "region": "Classic Fenrir Field",
        "wikiPage": "Tranquil Temple",
        "atwikiId": "908",
        "previewUrl": "https://ge2rb.godeater.jp/images/world/btn_list_chinkon.jpg",
        "mapUrl": "https://img.atwiki.jp/godeater2/attach/155/5/%E9%8E%AE%E9%AD%82%E3%81%AE%E5%BB%83%E5%AF%BA.jpg",
        "fallbackDesc": "Decaying hilltop sanctuary and terraced stone paths overlooking misty valleys.",
    },
    {
        "id": "forgotten-carrier",
        "name": "Forgotten Carrier",
        "jpName": "愚者の空母",
        "altNames": ["Fool's Carrier", "Forgotton Carrier", "Frogotton Carrier"],
        "region": "Classic Fenrir Field",
        "wikiPage": "Forgotten Carrier",
        "atwikiId": "902",
        "previewUrl": "https://ge2rb.godeater.jp/images/world/btn_list_gusya.jpg",
        "mapUrl": "https://img.atwiki.jp/godeater2/attach/156/6/%E6%84%9A%E8%80%85%E3%81%AE%E7%A9%BA%E6%AF%8D.jpg",
        "fallbackDesc": "Beached military aircraft carrier wrecked along an arid coastline, with flight deck and hangar combat zones.",
    },
    {
        "id": "infernal-subway",
        "name": "Infernal Subway",
        "jpName": "煉獄の地下街",
        "altNames": ["Underground Purgatory"],
        "region": "Classic Fenrir Field",
        "wikiPage": "Infernal Subway",
        "atwikiId": "903",
        "previewUrl": "https://ge2rb.godeater.jp/images/world/btn_list_rengoku.jpg",
        "mapUrl": "https://img.atwiki.jp/godeater2/attach/157/7/%E7%85%89%E7%8D%84%E3%81%AE%E5%9C%B0%E4%B8%8B%E8%A1%97.jpg",
        "fallbackDesc": "Tight subterranean rail concourse and shattered shopping mall tunnels built for close-quarters combat.",
    },
    {
        "id": "valley-of-the-blue-ice",
        "name": "Valley of the Blue Ice",
        "jpName": "蒼氷の峡谷",
        "altNames": ["Ice Blue Canyon", "Valley of Blue Ice", "Vally of the Blue Ice"],
        "region": "GE2 Field",
        "wikiPage": "Valley of the Blue Ice",
        "atwikiId": "906",
        "previewUrl": "https://ge2rb.godeater.jp/images/world/btn_list_sohyo.jpg",
        "mapUrl": "https://img.atwiki.jp/godeater2/attach/159/9/%E8%92%BC%E6%B0%B7%E3%81%AE%E5%B3%A1%E8%B0%B7.jpg",
        "fallbackDesc": "Glacial gorge dominated by a frozen hydroelectric dam, icy riverbed, and derailed mountain tram.",
    },
    {
        "id": "scarred-walls",
        "name": "Scarred Walls",
        "jpName": "創痕の防壁",
        "altNames": ["Scarred Barricade", "Scarred Wall"],
        "region": "GE2 Field",
        "wikiPage": "Scarred Barricade",
        "atwikiId": "909",
        "previewUrl": "https://ge2rb.godeater.jp/images/world/btn_list_sokon.jpg",
        "mapUrl": "https://img.atwiki.jp/godeater2/attach/160/10/%E5%89%B5%E7%97%95%E3%81%AE%E9%98%B2%E5%A3%81.jpg",
        "fallbackDesc": "Breached Fenrir fortress perimeter with burning residential streets, anti-Aragami walls, and ruined HQ towers.",
    },
    {
        "id": "aegis",
        "name": "Aegis",
        "jpName": "エイジス",
        "altNames": ["Aegis Island", "Aegis Facility"],
        "region": "Facility / Arena",
        "wikiPage": "Other Fields",
        "atwikiId": None,
        "previewUrl": "https://ge2rb.godeater.jp/images/world/btn_list_ajis.jpg",
        "mapUrl": None,
        "fallbackDesc": "Massive artificial island fortress engineered by Fenrir — wide open arena built for decisive engagements against large Aragami.",
    },
    {
        "id": "god-arc-soldier-warehouse",
        "name": "God Arc Soldier Warehouse",
        "jpName": "神機兵格納庫",
        "altNames": ["Arc Soldier Warehouse", "God Arc Warehouse"],
        "region": "Facility / Arena",
        "wikiPage": "God Arc Soldier Warehouse",
        "atwikiId": None,
        "previewUrl": "https://ge2rb.godeater.jp/images/world/btn_list_jinki.jpg",
        "mapUrl": None,
        "fallbackDesc": "High-security Friar / Fenrir industrial depot storing autonomous God Arc Soldier units.",
    },
    {
        "id": "forest-of-the-apocalypse",
        "name": "Forest of the Apocalypse",
        "jpName": "終末の神林",
        "altNames": ["Forest of the Apocalypse: Edge"],
        "region": "Spiral Tree Zone",
        "wikiPage": "The Spiral Tree",
        "atwikiId": None,
        "previewUrl": "https://ge2rb.godeater.jp/images/world/img_fields_01.jpg",
        "mapUrl": None,
        "fallbackDesc": "Lower root stratum of the Spiral Tree where petrified roots and Oracle formations twist through mist-choked clearings.",
    },
    {
        "id": "changing-divine-gate",
        "name": "Changing Divine Gate",
        "jpName": "変容の神門",
        "altNames": ["Changing Divine Gate: Main", "Changin Divine Gate"],
        "region": "Spiral Tree Zone",
        "wikiPage": "The Spiral Tree",
        "atwikiId": None,
        "previewUrl": "https://ge2rb.godeater.jp/images/world/img_fields_02.jpg",
        "mapUrl": None,
        "fallbackDesc": "Mid-tier Spiral Tree sanctum shaped by converging Oracle currents and shifting crystal barriers.",
    },
    {
        "id": "bridge-of-divine-selection",
        "name": "Bridge of Divine Selection",
        "jpName": "淘汰の神梯",
        "altNames": ["Bridge of the Divine Selection", "Bridge of Divine Selection: Edge"],
        "region": "Spiral Tree Zone",
        "wikiPage": "The Spiral Tree",
        "atwikiId": None,
        "previewUrl": "https://ge2rb.godeater.jp/images/world/img_fields_03.jpg",
        "mapUrl": None,
        "fallbackDesc": "Ascending upper causeway of the Spiral Tree leading toward the Singularity core.",
    },
    {
        "id": "lush-sanctuary",
        "name": "Lush Sanctuary",
        "jpName": "萌芽の神域",
        "altNames": ["Sanctuary of Sprouting"],
        "region": "Spiral Tree Zone",
        "wikiPage": "The Spiral Tree",
        "atwikiId": None,
        "previewUrl": "https://ge2rb.godeater.jp/images/world/img_fields_04.jpg",
        "mapUrl": None,
        "fallbackDesc": "Post-story Rage Burst inner ecosystem within the Spiral Tree harboring extreme high-rank threats and Deusphage encounters.",
    },
    {
        "id": "stronghold-of-the-demon-wolf",
        "name": "Stronghold of the Demon Wolf",
        "jpName": "魔狼の牙城",
        "altNames": [
            "Stronghold of the Demon Wolf: Mid",
            "Stronghold of the Demon Wolf: Foothills",
            "Fenrir HQ Outskirt: Stronghold",
        ],
        "region": "Facility / Arena",
        "wikiPage": "Other Fields",
        "atwikiId": None,
        "previewUrl": "https://ge2rb.godeater.jp/images/world/btn_list_maro.jpg",
        "mapUrl": None,
        "fallbackDesc": "Fortified mountainous stronghold guarding the approaches to Fenrir Headquarters.",
    },
    {
        "id": "training-grounds",
        "name": "Training Grounds",
        "jpName": "訓練場",
        "altNames": ["Training Room", "Friar Training Grounds"],
        "region": "Facility / Arena",
        "wikiPage": "Other Fields",
        "atwikiId": None,
        "previewUrl": "https://ge2rb.godeater.jp/images/world/img_ge2_02.jpg",
        "mapUrl": None,
        "fallbackDesc": "Friar Mobile Fortress enclosed combat simulation room for Blood Unit basic drills and God Arc calibration.",
    },
]

STAGE_LOOKUP = {}
for st in STAGE_DEFINITIONS:
    STAGE_LOOKUP[st["name"].lower()] = st["id"]
    for alt in st["altNames"]:
        STAGE_LOOKUP[alt.lower()] = st["id"]


def normalize_stage(raw_field: str) -> tuple[str, str]:
    clean = strip_wikitext(raw_field).strip()
    clean = re.sub(r"\s*\|\}$", "", clean).strip()
    if not clean:
        return ("", "")
    low = clean.lower()
    if low in STAGE_LOOKUP:
        sid = STAGE_LOOKUP[low]
        name = next(s["name"] for s in STAGE_DEFINITIONS if s["id"] == sid)
        return (sid, name)
    for key, sid in STAGE_LOOKUP.items():
        if key in low:
            name = next(s["name"] for s in STAGE_DEFINITIONS if s["id"] == sid)
            return (sid, name)
    return ("", clean)


def parse_rank_range(header: str) -> tuple[str, int, int]:
    nums = [int(n) for n in re.findall(r"\d+", header)]
    if len(nums) >= 2:
        return (f"Rank {nums[0]}–{nums[1]}", nums[0], nums[1])
    if len(nums) == 1:
        return (f"Rank {nums[0]}+", nums[0], 15)
    return (header, 1, 15)


def parse_atwiki_field_table(atwiki_id: str) -> list[dict]:
    html = fetch_url(f"https://w.atwiki.jp/ge2rb/pages/{atwiki_id}.html", headers=BROWSER_HEADERS).decode(
        "utf-8", errors="ignore"
    )
    tables = re.findall(r"<table[^>]*>(.*?)</table>", html, re.S)
    target_table = None
    for t in tables:
        if "難易度" in t and "場所" in t:
            target_table = t
            break
    if not target_table:
        return []

    trs = re.findall(r"<tr[^>]*>(.*?)</tr>", target_table, re.S)
    if len(trs) < 3:
        return []

    header_cells = [
        re.sub(r"\s+", " ", re.sub(r"<[^>]+>", " ", c)).strip()
        for c in re.findall(r"<t[hd][^>]*>(.*?)</t[hd]>", trs[0], re.S)
    ]
    tier_defs = []
    for h in header_cells[1:]:
        label, rmin, rmax = parse_rank_range(h)
        tier_defs.append({"tier": label, "minRank": rmin, "maxRank": rmax, "nodesMap": defaultdict(list)})

    num_cols = 1 + len(tier_defs)
    active_rowspans = [None] * num_cols
    current_node = "Point 1"

    for tr in trs[2:]:
        cell_matches = list(re.finditer(r"<t([hd])([^>]*)>(.*?)</t\1>", tr, re.S | re.I))
        row_vals = [None] * num_cols
        col = 0
        for m in cell_matches:
            while col < num_cols and active_rowspans[col] is not None:
                rem, val = active_rowspans[col]
                row_vals[col] = val
                active_rowspans[col] = (rem - 1, val) if rem > 1 else None
                col += 1
            if col >= num_cols:
                break
            attrs = m.group(2)
            txt = html_lib.unescape(re.sub(r"\s+", " ", re.sub(r"<[^>]+>", " ", m.group(3)))).strip()
            rs_m = re.search(r'rowspan\s*=\s*["\']?(\d+)', attrs, re.I)
            rs = int(rs_m.group(1)) if rs_m else 1
            row_vals[col] = txt
            if rs > 1:
                active_rowspans[col] = (rs - 1, txt)
            col += 1
        while col < num_cols and active_rowspans[col] is not None:
            rem, val = active_rowspans[col]
            row_vals[col] = val
            active_rowspans[col] = (rem - 1, val) if rem > 1 else None
            col += 1

        if row_vals[0]:
            node_clean = (
                row_vals[0]
                .replace("左上", " NW")
                .replace("右上", " NE")
                .replace("左下", " SW")
                .replace("右下", " SE")
                .replace("中央", " Center")
                .replace("北", " N")
                .replace("南", " S")
                .replace("東", " E")
                .replace("西", " W")
                .replace("上", " Upper")
                .replace("下", " Lower")
                .replace("左", " Left")
                .replace("右", " Right")
            )
            node_clean = re.sub(r"\s+", " ", node_clean).strip()
            current_node = f"Point {node_clean}"

        for t_idx, tier_obj in enumerate(tier_defs):
            jp_item = row_vals[1 + t_idx]
            if not jp_item or jp_item in ("---", "-", "？", "?", "アイテム名", "アイテム"):
                continue
            jp_norm = re.sub(r"\s+", " ", jp_item).strip()
            if jp_norm in JP_ITEM_MAP:
                en_name, cat, price = JP_ITEM_MAP[jp_norm]
            else:
                print(f"  [WARN] Unmapped JP salvage item: {jp_norm!r}")
                en_name, cat, price = (jp_norm, "Salvage", 100)
            entry = {
                "id": slugify(en_name),
                "name": en_name,
                "jpName": jp_norm,
                "category": cat,
                "salePrice": price,
            }
            existing_ids = {x["id"] for x in tier_obj["nodesMap"][current_node]}
            if entry["id"] not in existing_ids:
                tier_obj["nodesMap"][current_node].append(entry)

    return [
        {
            "tier": td["tier"],
            "minRank": td["minRank"],
            "maxRank": td["maxRank"],
            "nodes": [{"node": k, "items": v} for k, v in td["nodesMap"].items() if v],
        }
        for td in tier_defs
    ]


# =====================================================================
# 3. ARAGAMI EXTRACTION (FIXED INFOBOX PARSER + ATWIKI CROSS-REF)
# =====================================================================
ELEMENTS = ["Blaze", "Freeze", "Spark", "Divine"]
PHYS_TYPES = ["Sunder", "Crush", "Pierce"]


def parse_elements(raw: str) -> list[str]:
    if not raw:
        return []
    s = strip_wikitext(raw)
    # Strip GE3-only notes so GE2RB accuracy is preserved
    s = re.sub(r"[^,;.]*\bin\s+GE3\b[^,;.]*", "", s, flags=re.I)
    s = re.sub(r"[^,;.]*\bin\s+GER\b(?!.*GE2)[^,;.]*", "", s, flags=re.I)
    found = []
    for el in ELEMENTS:
        if re.search(rf"\b{el}\b", s, re.I):
            found.append(el)
    if re.search(r"\bAll\b", s, re.I) and not found:
        return list(ELEMENTS)
    return found


def parse_jp_elements(jp: str) -> list[str]:
    found = []
    if "火" in jp:
        found.append("Blaze")
    if "氷" in jp:
        found.append("Freeze")
    if "雷" in jp:
        found.append("Spark")
    if "神" in jp:
        found.append("Divine")
    return found


def parse_weakpoints(raw: str) -> list[dict]:
    if not raw:
        return []
    cleaned = re.sub(r"<br\s*/?>", "\n", raw, flags=re.I)
    lines = [strip_wikitext(l).strip(" -•*") for l in cleaned.split("\n")]
    out = []
    for line in lines:
        if not line or line.lower() in ("none", "n/a", "?", "unknown"):
            continue
        types = [pt for pt in PHYS_TYPES if re.search(rf"\b{pt}\b", line, re.I)]
        part = re.sub(r"\([^)]*\)", "", line)
        for pt in PHYS_TYPES:
            part = re.sub(rf"\b{pt}\b", "", part, flags=re.I)
        part = re.sub(r"[:/\-,]+$", "", part).strip()
        part = re.sub(r"^[:/\-,]+", "", part).strip()
        if not part:
            part = line
        out.append({"part": part, "types": types})
    return out


def parse_parts(raw: str) -> list[str]:
    if not raw:
        return []
    cleaned = re.sub(r"<br\s*/?>", "\n", raw, flags=re.I)
    parts = []
    for line in cleaned.split("\n"):
        t = strip_wikitext(line).strip(" -•*,")
        if t and t.lower() not in ("none", "n/a", "none."):
            parts.append(t)
    return parts


def parse_infobox(wt: str) -> dict[str, str]:
    """Balanced-brace Infobox Aragami extractor (handles both multiline and single-line closing }})."""
    idx = re.search(r"\{\{Infobox[\s_]Aragami", wt, re.I)
    if not idx:
        return {}
    start = idx.start()
    depth = 0
    end = len(wt)
    i = start
    while i < len(wt) - 1:
        if wt[i : i + 2] == "{{":
            depth += 1
            i += 2
        elif wt[i : i + 2] == "}}":
            depth -= 1
            i += 2
            if depth == 0:
                end = i
                break
        else:
            i += 1

    # Strip outer {{Infobox Aragami ... }} so inner |key = value sits at depth 0!
    inner = wt[start + 2 : end - 2]
    fields = {}
    depth_brace = 0
    depth_brack = 0
    splits = []
    i = 0
    while i < len(inner):
        if inner[i : i + 2] == "{{":
            depth_brace += 1
            i += 2
        elif inner[i : i + 2] == "}}":
            depth_brace = max(0, depth_brace - 1)
            i += 2
        elif inner[i : i + 2] == "[[":
            depth_brack += 1
            i += 2
        elif inner[i : i + 2] == "]]":
            depth_brack = max(0, depth_brack - 1)
            i += 2
        elif inner[i] == "|" and depth_brace == 0 and depth_brack == 0:
            splits.append(i)
            i += 1
        else:
            i += 1
    splits.append(len(inner))
    for s, e in zip(splits, splits[1:]):
        seg = inner[s + 1 : e]
        if "=" in seg:
            k, v = seg.split("=", 1)
            fields[k.strip().lower()] = v.strip()
    return fields


def extract_image_filename(img_val: str, wt: str = "") -> str:
    if img_val:
        m = re.search(r"(?:File:|Image:)([^|\]]+\.(?:png|jpg|jpeg|webp|gif))", img_val, re.I)
        if m:
            return m.group(1).strip()
        m2 = re.search(r"([^|\n<>=/\[\]]+\.(?:png|jpg|jpeg|webp|gif))", img_val, re.I)
        if m2:
            return m2.group(1).strip()
    if wt:
        m3 = re.search(r"\[\[File:([^|\]]+\.(?:png|jpg|jpeg|webp|gif))", wt, re.I)
        if m3:
            return m3.group(1).strip()
    return ""


def extract_atwiki_aragami() -> dict[str, dict]:
    html = fetch_url("https://w.atwiki.jp/ge2rb/pages/18.html", headers=BROWSER_HEADERS).decode(
        "utf-8", errors="ignore"
    )
    out = {}
    for tr in re.findall(r"<tr[^>]*>(.*?)</tr>", html, re.S):
        cells = [
            html_lib.unescape(re.sub(r"\s+", " ", re.sub(r"<[^>]+>", " ", c))).strip()
            for c in re.findall(r"<t[hd][^>]*>(.*?)</t[hd]>", tr, re.S)
        ]
        if len(cells) >= 6 and "～" in cells[1]:
            jp_name = cells[0]
            rank_m = re.search(r"(\d+)", cells[1])
            min_rank = int(rank_m.group(1)) if rank_m else 1
            out[jp_name] = {
                "jpName": jp_name,
                "minRank": min_rank,
                "jpPrefix": cells[2],
                "attackElements": parse_jp_elements(cells[3]),
                "weaknesses": parse_jp_elements(cells[4]),
                "jpParts": cells[5],
            }
    return out


def extract_item_prefixes(wt: str) -> dict[str, dict]:
    """Parse ALL Aragami tables on Aragami/Item Prefixes page."""
    out = {}
    tables = re.findall(r"\{\|.*?\|\}", wt, re.S)
    for t in tables:
        name_m = re.search(r"===\s*\[\[([^|\]]+)", t)
        if not name_m:
            continue
        ar_name = name_m.group(1).strip()
        rows = re.split(r"\n\|-[^\n]*\n", t)
        best = None
        for row in rows:
            if row.strip().startswith("!"):
                continue
            # Split cells starting with | (excluding |})
            cells = []
            for line in row.split("\n"):
                ls = line.strip()
                if not ls or ls == "|}" or ls.startswith("!"):
                    continue
                if ls.startswith("|"):
                    for chunk in ls[1:].split("||"):
                        chunk = chunk.strip()
                        if "|" in chunk and any(k in chunk.split("|", 1)[0].lower() for k in ("colspan", "rowspan", "style")):
                            chunk = chunk.split("|", 1)[1].strip()
                        cells.append(strip_wikitext(chunk))
                elif cells:
                    cells[-1] += " " + strip_wikitext(ls)
            if len(cells) >= 4 and ("see also" not in cells[0].lower()):
                games, jp_pref, en_pref, items_str = cells[0], cells[1], cells[2], cells[3]
                if not re.search(r"GE2|GEB|GE/|GER|GE\]", games, re.I):
                    continue
                items = [x.strip() for x in re.split(r"[,、]", items_str) if x.strip() and x.strip() not in ("-", "N/A")]
                entry = {
                    "prefixJp": jp_pref,
                    "prefixEn": en_pref,
                    "drops": items,
                }
                # Prefer row explicitly mentioning GE2RB or GE2
                if "GE2" in games.upper() or best is None:
                    best = entry
        if best:
            out[ar_name.lower()] = best
            if ar_name == "Dyaus Pita (Heavenly Father)":
                out["dyaus pita"] = best
    return out


def infer_archetype(name: str, size: str) -> str:
    n = name.lower()
    if "soldier" in n:
        return "soldier"
    if any(k in n for k in ("vajra", "mata", "pita", "arius", "garm", "marduk", "ravana", "gawain")):
        return "lupine"
    if any(k in n for k in ("kongou",)):
        return "simian"
    if any(k in n for k in ("sariel", "aether", "zeus", "venus", "world ", "nyx")):
        return "winged"
    if any(k in n for k in ("quadriga", "tezcatlipoca", "poseidon", "demiurge")):
        return "tank"
    if any(k in n for k in ("camlann", "spartacus", "einherjar")):
        return "scorpion"
    if any(k in n for k in ("hannibal", "caligula", "orochi")):
        return "dragon"
    if any(k in n for k in ("ouroboros", "amaterasu", "tsukuyomi", "susano")):
        return "serpent"
    if any(k in n for k in ("gboro", "kabbala")):
        return "aquatic"
    if any(k in n for k in ("vasara",)):
        return "croco"
    if any(k in n for k in ("chi-you", "sekhmet", "yan zhi", "hera")):
        return "avian"
    if any(k in n for k in ("yaksha", "kyuubi")):
        return "humanoid"
    if any(k in n for k in ("cocoon",)):
        return "turret"
    if any(k in n for k in ("zygote", "silky", "night hollow", "abaddon")):
        return "drone"
    if size == "Small":
        return "beast"
    return "lupine"


# Canonical GE2RB physical weakpoint fallback when wiki infobox lacks weakpoint field
CANONICAL_WEAKPOINTS = {
    "ogretail": [{"part": "Body / Tail", "types": ["Sunder", "Crush", "Pierce"]}],
    "fallen-ogretail": [{"part": "Body / Tail", "types": ["Sunder", "Crush", "Pierce"]}],
    "vajratail-blaze": [{"part": "Body / Head", "types": ["Sunder", "Crush", "Pierce"]}],
    "vajratail-spark": [{"part": "Body / Head", "types": ["Sunder", "Crush", "Pierce"]}],
    "dreadpike": [{"part": "Body (when uncurled)", "types": ["Crush", "Pierce"]}],
    "night-hollow": [{"part": "Body", "types": ["Sunder", "Crush", "Pierce"]}],
    "zygote": [{"part": "Core", "types": ["Pierce", "Sunder"]}],
    "fallen-zygote-blaze": [{"part": "Core", "types": ["Pierce", "Sunder"]}],
    "fallen-zygote-freeze": [{"part": "Core", "types": ["Pierce", "Sunder"]}],
    "fallen-zygote-spark": [{"part": "Core", "types": ["Pierce", "Sunder"]}],
    "cocoon-maiden": [{"part": "Petals / Body", "types": ["Pierce", "Crush"]}],
    "fallen-cocoon-maiden-blaze": [{"part": "Petals / Body", "types": ["Pierce", "Crush"]}],
    "fallen-cocoon-maiden-freeze": [{"part": "Petals / Body", "types": ["Pierce", "Crush"]}],
    "fallen-cocoon-maiden-spark": [{"part": "Petals / Body", "types": ["Pierce", "Crush"]}],
    "abaddon": [{"part": "Body", "types": ["Sunder", "Crush", "Pierce"]}],
    "silky": [{"part": "Body", "types": ["Sunder", "Pierce"]}],
    "zhou-wang": [{"part": "Body", "types": ["Sunder", "Crush", "Pierce"]}],
    "kongou": [{"part": "Tail", "types": ["Sunder"]}, {"part": "Face", "types": ["Crush", "Pierce"]}],
    "fallen-kongou": [{"part": "Tail", "types": ["Sunder"]}, {"part": "Face", "types": ["Crush", "Pierce"]}],
    "fierce-kongou": [{"part": "Tail", "types": ["Sunder"]}, {"part": "Face / Pipe", "types": ["Crush"]}],
    "rakshasa-kongou": [{"part": "Tail", "types": ["Sunder"]}, {"part": "Face / Pipe", "types": ["Crush", "Pierce"]}],
    "gboro-gboro": [{"part": "Mouth / Fin", "types": ["Pierce", "Crush"]}, {"part": "Tail", "types": ["Sunder"]}],
    "fallen-gboro-gboro-blaze": [{"part": "Mouth / Fin", "types": ["Pierce", "Crush"]}, {"part": "Tail", "types": ["Sunder"]}],
    "fallen-gboro-gboro-freeze": [{"part": "Mouth / Fin", "types": ["Pierce", "Crush"]}, {"part": "Tail", "types": ["Sunder"]}],
    "golden-gboro-gboro": [{"part": "Mouth / Tail", "types": ["Pierce", "Sunder"]}],
    "kabbala-kabbala": [{"part": "Front Armor / Tail", "types": ["Crush", "Pierce"]}],
    "chi-you": [{"part": "Head / Lower Body", "types": ["Pierce", "Crush"]}, {"part": "Wings / Arms", "types": ["Sunder"]}],
    "fallen-chi-you": [{"part": "Head / Lower Body", "types": ["Pierce", "Crush"]}, {"part": "Wings", "types": ["Sunder"]}],
    "sekhmet": [{"part": "Head / Lower Body", "types": ["Pierce", "Crush"]}, {"part": "Wings", "types": ["Sunder"]}],
    "yan-zhi": [{"part": "Head / Skirt", "types": ["Pierce", "Sunder"]}, {"part": "Fists", "types": ["Crush"]}],
    "hera": [{"part": "Head / Lower Body", "types": ["Pierce", "Crush"]}],
    "yaksha": [{"part": "Head / Shoulder", "types": ["Pierce", "Sunder"]}],
    "yaksha-raja": [{"part": "Head / Shoulder", "types": ["Pierce", "Crush"]}],
    "yaksha-tivra": [{"part": "Head / Arms", "types": ["Sunder", "Pierce"]}],
    "ravana": [{"part": "Head / Back", "types": ["Crush", "Pierce"]}, {"part": "Tail", "types": ["Sunder"]}],
    "ukonvasara": [{"part": "Unbound Turbine / Head", "types": ["Crush", "Pierce"]}, {"part": "Tail", "types": ["Sunder"]}],
    "ontovasara": [{"part": "Unbound Turbine / Head", "types": ["Crush", "Pierce"]}, {"part": "Tail", "types": ["Sunder"]}],
    "borg-camlann": [{"part": "Unbound Shield / Front Legs", "types": ["Crush"]}, {"part": "Stinger / Tail", "types": ["Sunder", "Pierce"]}],
    "fallen-borg-camlann-blaze": [{"part": "Unbound Shield / Front Legs", "types": ["Crush"]}, {"part": "Tail", "types": ["Sunder", "Pierce"]}],
    "fallen-borg-camlann-spark": [{"part": "Unbound Shield / Front Legs", "types": ["Crush"]}, {"part": "Tail", "types": ["Sunder", "Pierce"]}],
    "crowned-borg-camlann": [{"part": "Shield / Needle", "types": ["Crush", "Pierce"]}],
    "quadriga": [{"part": "Missile Pod / Core", "types": ["Pierce", "Crush"]}, {"part": "Front Armor", "types": ["Crush"]}],
    "fallen-quadriga": [{"part": "Missile Pod / Core", "types": ["Pierce", "Crush"]}],
    "tezcatlipoca": [{"part": "Missile Pod / Core", "types": ["Pierce", "Crush"]}],
    "poseidon": [{"part": "Missile Pod / Core", "types": ["Pierce", "Crush"]}],
    "sariel": [{"part": "Head / Skirt", "types": ["Pierce", "Sunder"]}, {"part": "Legs", "types": ["Crush"]}],
    "fallen-sariel": [{"part": "Head / Skirt", "types": ["Pierce", "Sunder"]}],
    "aether": [{"part": "Head / Skirt", "types": ["Pierce", "Sunder"]}],
    "zeus": [{"part": "Head / Skirt", "types": ["Pierce", "Sunder"]}],
    "hannibal": [{"part": "Head / Back Scale", "types": ["Sunder", "Pierce"]}, {"part": "Gauntlet", "types": ["Crush"]}],
    "corrosive-hannibal": [{"part": "Head / Back Scale", "types": ["Sunder", "Pierce"]}, {"part": "Gauntlet", "types": ["Crush"]}],
    "blitz-hannibal": [{"part": "Head / Back Scale", "types": ["Sunder", "Pierce"]}, {"part": "Gauntlet", "types": ["Crush"]}],
    "caligula": [{"part": "Head / Booster", "types": ["Pierce", "Sunder"]}, {"part": "Arm Blades", "types": ["Crush"]}],
    "rufus-caligula": [{"part": "Head / Booster", "types": ["Pierce", "Sunder"]}, {"part": "Arm Blades", "types": ["Crush"]}],
    "caligula-xeno": [{"part": "Head / Booster", "types": ["Pierce", "Sunder"]}, {"part": "Arm Blades", "types": ["Crush"]}],
    "marduk": [{"part": "Head / Gauntlets", "types": ["Crush", "Pierce"]}, {"part": "Back Legs / Tail", "types": ["Sunder"]}],
    "garm": [{"part": "Head / Gauntlets", "types": ["Crush", "Pierce"]}, {"part": "Back Legs", "types": ["Sunder"]}],
    "kyuubi": [{"part": "Chest Core / Head", "types": ["Pierce", "Crush"]}, {"part": "Tails", "types": ["Sunder"]}],
    "magatsu-kyuubi": [{"part": "Chest Core / Head", "types": ["Pierce", "Crush"]}, {"part": "Tails", "types": ["Sunder"]}],
    "mukuro-kyuubi": [{"part": "Chest Core / Head", "types": ["Pierce", "Crush"]}, {"part": "Tails", "types": ["Sunder"]}],
    "chrome-gawain": [{"part": "Head / Front Legs", "types": ["Pierce", "Sunder"]}, {"part": "Arm Claws", "types": ["Crush"]}],
    "magna-gawain": [{"part": "Head / Front Legs", "types": ["Pierce", "Sunder"]}, {"part": "Arm Claws", "types": ["Crush"]}],
    "orochi": [{"part": "Neck / Heads / Back", "types": ["Sunder", "Pierce", "Crush"]}],
    "crimson-orochi": [{"part": "Exposed Core / Heads", "types": ["Crush", "Pierce", "Sunder"]}],
    "demiurge": [{"part": "Front Legs / Head", "types": ["Crush", "Pierce"]}, {"part": "Back Legs", "types": ["Sunder"]}],
    "spartacus": [{"part": "Head / Arm Blade", "types": ["Sunder", "Pierce"]}, {"part": "Legs", "types": ["Crush"]}],
    "einherjar": [{"part": "Head / Chest", "types": ["Sunder", "Pierce"]}, {"part": "Legs", "types": ["Crush"]}],
    "ouroboros": [{"part": "Eyes / Horn / Legs", "types": ["Pierce", "Crush"]}, {"part": "Tentacles / Back", "types": ["Sunder"]}],
    "fallen-ouroboros": [{"part": "Eyes / Horn / Legs", "types": ["Pierce", "Crush"]}, {"part": "Tentacles", "types": ["Sunder"]}],
    "amaterasu": [{"part": "Head / Torso / Tentacles", "types": ["Pierce", "Sunder"]}],
    "tsukuyomi": [{"part": "Head / Wings / Arms", "types": ["Sunder", "Pierce"]}],
    "susanoo": [{"part": "God Arc / Head / Legs", "types": ["Sunder", "Crush", "Pierce"]}],
    "nyx-alpha": [{"part": "Head / Wings / Torso", "types": ["Pierce", "Sunder"]}],
    "venus": [{"part": "Upper Body / Arms / Core", "types": ["Pierce", "Crush", "Sunder"]}],
    "world-closer": [{"part": "Head / Core / Wings", "types": ["Pierce", "Sunder", "Crush"]}],
    "world-opener": [{"part": "Head / Core", "types": ["Pierce", "Sunder", "Crush"]}],
    "god-arc-soldier": [{"part": "Head / Torso", "types": ["Crush", "Pierce", "Sunder"]}],
    "god-arc-soldier-zero": [{"part": "Head / Core", "types": ["Crush", "Pierce", "Sunder"]}],
    "white-iron-god-arc-soldier": [{"part": "Head / Core", "types": ["Crush", "Pierce"]}],
    "wild-god-arc-soldier": [{"part": "Head / Torso", "types": ["Crush", "Pierce", "Sunder"]}],
    "agni-vajra": [{"part": "Head", "types": ["Crush", "Pierce"]}, {"part": "Tail / Hind Legs", "types": ["Sunder"]}],
    "balfa-mata": [{"part": "Head", "types": ["Crush", "Pierce"]}, {"part": "Tail", "types": ["Sunder"]}],
    "dyaus-pita": [{"part": "Unbound Front Leg / Head", "types": ["Crush", "Pierce"]}, {"part": "Hind Legs / Cape", "types": ["Sunder"]}],
    "prithvi-mata": [{"part": "Head", "types": ["Crush", "Pierce"]}, {"part": "Tail / Shoulders", "types": ["Sunder"]}],
}


# =====================================================================
# 4. MISSION PARSING
# =====================================================================
def parse_missions_page(wt: str) -> list[dict]:
    missions = []
    cat_splits = re.split(r"(^==[^=\n]+==\s*$)", wt, flags=re.M)
    current_cat = "Standard"
    mission_seq = 0

    for part in cat_splits:
        s = part.strip()
        if s.startswith("==") and s.endswith("==") and not s.startswith("==="):
            raw_cat = s.strip("= ").strip()
            if "Standard" in raw_cat:
                current_cat = "Standard"
            elif "Hard" in raw_cat:
                current_cat = "Hard"
            elif "Extra" in raw_cat:
                current_cat = "Extra Story"
            elif "Special Duties (DLC)" in raw_cat:
                current_cat = "Special Duties (DLC)"
            elif "DLC" in raw_cat:
                current_cat = "DLC"
            elif "Special Duties" in raw_cat:
                current_cat = "Special Duties"
            else:
                current_cat = raw_cat
            continue

        tab_blocks = []
        if "<tabber>" in part:
            inner_m = re.search(r"<tabber>(.*?)</tabber>", part, re.S)
            inner = inner_m.group(1) if inner_m else part.split("<tabber>", 1)[1]
            for seg in re.split(r"\n\|-\|\s*\n?", inner):
                seg = seg.strip()
                if not seg or "=" not in seg:
                    continue
                tlabel, tbody = seg.split("=", 1)
                tab_blocks.append((tlabel.strip(), tbody))
        else:
            tab_blocks.append((current_cat, part))

        for sub_label, tbody in tab_blocks:
            tables = re.findall(r"\{\|.*?\|\}", tbody, re.S)
            for tbl in tables:
                rows = re.split(r"\n\|-[^\n]*", tbl)
                active_mission = None
                remaining_phases = 0

                for row in rows[1:]:
                    row_s = row.strip()
                    if not row_s or row_s.startswith("!") or row_s == "|}":
                        continue

                    raw_lines = row_s.split("\n")
                    cells = []
                    for line in raw_lines:
                        ls = line.strip()
                        if not ls or ls == "|}" or ls.startswith("!"):
                            continue
                        if ls.startswith("|"):
                            for ch in ls[1:].split("||"):
                                ch = ch.strip()
                                attrs = ""
                                val = ch
                                pipe_idx = -1
                                depth = 0
                                for idx_c, ch_c in enumerate(ch):
                                    if ch[idx_c : idx_c + 2] == "[[":
                                        depth += 1
                                    elif ch[idx_c : idx_c + 2] == "]]":
                                        depth = max(0, depth - 1)
                                    elif ch_c == "|" and depth == 0:
                                        pipe_idx = idx_c
                                        break
                                if pipe_idx != -1 and any(
                                    k in ch[:pipe_idx].lower() for k in ("style=", "rowspan", "colspan", "bgcolor", "align")
                                ):
                                    attrs = ch[:pipe_idx].strip()
                                    val = ch[pipe_idx + 1 :].strip()
                                cells.append((attrs, val))
                        elif cells:
                            cells[-1] = (cells[-1][0], cells[-1][1] + " " + ls)

                    if not cells:
                        continue

                    first_clean = strip_wikitext(cells[0][1])
                    if first_clean.lower() in ("mission", "mission name", "target/objective"):
                        continue

                    if remaining_phases > 0 and active_mission is not None:
                        raw_targets = strip_wikitext(cells[0][1]) if len(cells) >= 1 else ""
                        raw_field = strip_wikitext(cells[1][1]) if len(cells) >= 2 else ""
                        raw_notes = strip_wikitext(cells[2][1]) if len(cells) >= 3 else ""
                        if not raw_field and active_mission["phases"]:
                            raw_field = active_mission["phases"][-1]["field"]
                        fid, fname = normalize_stage(raw_field)
                        active_mission["phases"].append(
                            {
                                "phase": len(active_mission["phases"]) + 1,
                                "rawTargets": raw_targets,
                                "fieldId": fid,
                                "field": fname or raw_field,
                                "notes": raw_notes,
                            }
                        )
                        remaining_phases -= 1
                        if remaining_phases == 0:
                            active_mission = None
                        continue

                    attrs0, val0 = cells[0]
                    rs_m = re.search(r'rowspan\s*=\s*["\']?(\d+)', attrs0, re.I)
                    rowspan = int(rs_m.group(1)) if rs_m else 1

                    raw_name = strip_wikitext(val0)
                    if not raw_name:
                        continue

                    num_m = re.match(r"^(\d+)\.\s*(.+)$", raw_name)
                    m_num = int(num_m.group(1)) if num_m else None
                    m_name = num_m.group(2).strip() if num_m else raw_name

                    raw_targets = strip_wikitext(cells[1][1]) if len(cells) >= 2 else ""
                    raw_field = strip_wikitext(cells[2][1]) if len(cells) >= 3 else ""
                    raw_notes = strip_wikitext(cells[3][1]) if len(cells) >= 4 else ""

                    fid, fname = normalize_stage(raw_field)

                    rank = None
                    rm = re.search(r"Rank\s*(\d+)", sub_label, re.I)
                    if rm:
                        rank = int(rm.group(1))
                    else:
                        rm2 = re.search(r"(?:Difficulty|Rank)\s*(\d+)", raw_notes, re.I)
                        if rm2:
                            rank = int(rm2.group(1))
                        elif current_cat == "Extra Story":
                            rank = 6 if "Promise" in sub_label else 10
                        elif current_cat in ("DLC", "Special Duties (DLC)"):
                            rank = 15

                    story_m = re.search(r"Story\s*(\d+)", raw_notes, re.I)
                    story_num = int(story_m.group(1)) if story_m else None

                    mission_seq += 1
                    m_obj = {
                        "id": f"m-{mission_seq:03d}-{slugify(m_name)[:32]}",
                        "seq": mission_seq,
                        "number": m_num,
                        "name": m_name,
                        "category": current_cat,
                        "subGroup": sub_label,
                        "rank": rank,
                        "isStory": story_num is not None or "story mission" in raw_notes.lower(),
                        "storyNumber": story_num,
                        "isSurvival": rowspan > 1,
                        "fieldId": fid,
                        "field": fname or raw_field,
                        "notes": raw_notes,
                        "phases": [
                            {
                                "phase": 1,
                                "rawTargets": raw_targets,
                                "fieldId": fid,
                                "field": fname or raw_field,
                                "notes": raw_notes,
                            }
                        ],
                    }
                    missions.append(m_obj)
                    if rowspan > 1:
                        active_mission = m_obj
                        remaining_phases = rowspan - 1
                    else:
                        active_mission = None
                        remaining_phases = 0

    return missions


# =====================================================================
# 5. BLOOD ARTS PARSING
# =====================================================================
BLOOD_ARTS_WEAPONS = [
    ("Short Blade", "Short Blade Blood Arts", "Sunder / Pierce"),
    ("Long Blade", "Long Blade Blood Arts", "Sunder"),
    ("Buster Blade", "Buster Blade Blood Arts", "Crush / Sunder"),
    ("Boost Hammer", "Boost Hammer Blood Arts", "Crush"),
    ("Charge Spear", "Charge Spear Blood Arts", "Pierce"),
    ("Variant Scythe", "Variant Scythe Blood Arts", "Sunder"),
]


def parse_blood_arts(pages_map: dict[str, str]) -> list[dict]:
    arts = []
    seen_ids = set()
    for weapon, page_title, dmg_style in BLOOD_ARTS_WEAPONS:
        wt = pages_map.get(page_title, "")
        if not wt:
            continue
        sec_splits = re.split(r"(^==[^=\n]+==\s*$)", wt, flags=re.M)
        attack_slot = "General"
        for chunk in sec_splits:
            cs = chunk.strip()
            if cs.startswith("==") and cs.endswith("=="):
                attack_slot = strip_wikitext(cs.strip("= "))
                attack_slot = re.sub(r"^\s*[-:/]+\s*", "", attack_slot).strip() or "General"
                continue
            # Match every Blood Arts table directly (works both inside <tabber> and standalone!)
            for m in re.finditer(r"(?:([^\n=<>|]{2,60})=\s*\n)?(\{\|[^\n]*class=\"bloodarts\".*?\|\})", chunk, re.S | re.I):
                tab_label = (m.group(1) or "").strip()
                tbl = m.group(2)
                rows = re.split(r"\n\|-[^\n]*", tbl)
                # Extract title from header row (row 0)
                header_row = rows[0] if rows else ""
                title_line = ""
                for hl in header_row.split("\n"):
                    hl_s = hl.strip()
                    if hl_s.startswith("!") or (not hl_s.startswith("{|") and hl_s):
                        cleaned_h = re.sub(r"^!+", "", hl_s)
                        if "|" in cleaned_h and ("colspan" in cleaned_h.split("|", 1)[0].lower() or "style=" in cleaned_h.split("|", 1)[0].lower()):
                            cleaned_h = cleaned_h.split("|", 1)[1]
                        cleaned_h = strip_wikitext(cleaned_h).strip()
                        if cleaned_h:
                            title_line += (" " if title_line else "") + cleaned_h

                en_name = tab_label
                jp_name = ""
                if "/" in title_line:
                    p0, p1 = title_line.split("/", 1)
                    if not en_name:
                        en_name = p0.strip()
                    jp_name = p1.strip()
                elif not en_name:
                    en_name = title_line

                en_name = re.sub(r"\s+", " ", en_name).strip()
                if not en_name:
                    continue

                desc = ""
                ranks = []
                for r_idx, row in enumerate(rows[1:], start=1):
                    r_clean = re.sub(r"\|\}\s*$", "", row).strip()
                    if not r_clean or r_clean.startswith("!"):
                        continue
                    if r_idx == 1 and "colspan" in r_clean.lower():
                        desc = strip_wikitext(r_clean.split("|", 2)[-1]).replace("|}", "").strip()
                        continue
                    raw_cells = re.split(r"(?:^|\n)\|(?!\})", r_clean)
                    raw_cells = [strip_wikitext(c).replace("|}", "").strip() for c in raw_cells if c.strip()]
                    if raw_cells and re.search(r"\[\s*(?:I|II|III|IV|V)\s*\]", raw_cells[0]):
                        rk_m = re.search(r"\[\s*(I|II|III|IV|V)\s*\]", raw_cells[0])
                        ranks.append(
                            {
                                "rank": rk_m.group(1) if rk_m else f"Rank {len(ranks)+1}",
                                "label": raw_cells[0],
                                "unlockHint": raw_cells[1] if len(raw_cells) > 1 else "",
                                "pledge1": raw_cells[2] if len(raw_cells) > 2 else "",
                                "pledge2": raw_cells[3] if len(raw_cells) > 3 else "",
                            }
                        )
                ba_id = slugify(f"{weapon}-{en_name}")
                if ba_id in seen_ids:
                    ba_id = f"{ba_id}-{len(arts)}"
                seen_ids.add(ba_id)
                arts.append(
                    {
                        "id": ba_id,
                        "weapon": weapon,
                        "damageStyle": dmg_style,
                        "attackSlot": attack_slot,
                        "name": en_name,
                        "jpName": jp_name,
                        "description": desc,
                        "ranks": ranks,
                    }
                )
    return arts


# =====================================================================
# 6. IMAGE RESOLUTION & OFFICIAL ASSET DOWNLOADS
# =====================================================================
def resolve_wiki_image_urls(filenames: list[str]) -> dict[str, str]:
    clean_names = list(dict.fromkeys([f.strip().replace(" ", "_") for f in filenames if f and f.strip()]))
    url_map = {}
    for i in range(0, len(clean_names), 40):
        chunk = clean_names[i : i + 40]
        titles = "|".join([f"File:{fn}" for fn in chunk])
        res = wiki_api({"action": "query", "titles": titles, "prop": "imageinfo", "iiprop": "url"})
        normalized = {n["from"]: n["to"] for n in res.get("query", {}).get("normalized", [])}
        by_title = {}
        for _, p in res.get("query", {}).get("pages", {}).items():
            ii = p.get("imageinfo")
            if ii and ii[0].get("url"):
                by_title[p["title"]] = ii[0]["url"]
        for fn in chunk:
            t = f"File:{fn}"
            t_norm = normalized.get(t, t)
            if t_norm in by_title:
                url_map[fn] = by_title[t_norm]
                url_map[fn.replace("_", " ")] = by_title[t_norm]
    return url_map


def download_official_image(url: str, dest: Path) -> bool:
    if dest.exists() and dest.stat().st_size > 1000:
        return True
    try:
        data = fetch_url(url, headers=BROWSER_HEADERS, timeout=25)
        if len(data) < 500:
            return False
        dest.write_bytes(data)
        return True
    except Exception as e:
        print(f"  [IMG ERR] {dest.name} <- {url}: {e}")
        return False


def main():
    print("=== STEP 1/6: Fetching core Wiki pages ===")
    core_titles = (
        [
            "Missions/God Eater 2 Rage Burst",
            "Aragami",
            "Aragami/Item Prefixes",
        ]
        + [w[1] for w in BLOOD_ARTS_WEAPONS]
        + list({s["wikiPage"] for s in STAGE_DEFINITIONS})
    )
    core_pages = get_wiki_pages(core_titles)
    print(f"Fetched {len(core_pages)} core wiki pages.")

    print("=== STEP 2/6: Parsing Missions ===")
    missions = parse_missions_page(core_pages["Missions/God Eater 2 Rage Burst"])
    print(f"Parsed {len(missions)} missions.")

    print("=== STEP 3/6: Discovering & Fetching ALL GE2RB Aragami ===")
    ar_wt = core_pages["Aragami"]
    size_map = {}
    for key, label in [
        ("small_aragami", "Small"),
        ("medium_aragami", "Medium"),
        ("large_aragami", "Large"),
    ]:
        m = re.search(rf"\|{key}\s*=\s*(.*?)(?=\n\||\n\}})", ar_wt, re.S)
        if m:
            for n in re.findall(r"\[\[([^|\]]+)", m.group(1)):
                size_map[n.strip()] = label

    cat_members = []
    cmcontinue = None
    while True:
        p = {"action": "query", "list": "categorymembers", "cmtitle": "Category:Aragami", "cmlimit": "500", "cmnamespace": "0"}
        if cmcontinue:
            p["cmcontinue"] = cmcontinue
        r = wiki_api(p)
        cat_members.extend([x["title"] for x in r["query"]["categorymembers"]])
        if "continue" in r:
            cmcontinue = r["continue"]["cmcontinue"]
        else:
            break

    must_include = [
        "Hannibal", "Corrosive Hannibal", "Blitz Hannibal",
        "Kyuubi", "Magatsu Kyuubi", "Mukuro Kyuubi",
        "Kabbala Kabbala", "Hera", "Golden Vajra",
        "Crowned Borg Camlann", "Dyaus Pita (Heavenly Father)", "Arius Nova",
        "Kongou", "Fallen Kongou", "Fierce Kongou", "Rakshasa Kongou",
        "Ukonvasara", "Ontovasara", "Gboro-Gboro", "Fallen Gboro-Gboro (Blaze)",
        "Fallen Gboro-Gboro (Freeze)", "Golden Gboro-Gboro",
        "Chi-You", "Fallen Chi-You", "Sekhmet", "Yan Zhi",
        "Yaksha", "Yaksha Raja", "Yaksha Tivra", "Ravana",
        "Vajra", "Prithvi Mata", "Quadriga", "Fallen Quadriga", "Tezcatlipoca", "Poseidon",
        "Sariel", "Fallen Sariel", "Aether", "Zeus",
        "Borg Camlann", "Fallen Borg Camlann (Blaze)", "Fallen Borg Camlann (Spark)",
        "Ouroboros", "Fallen Ouroboros", "Amaterasu", "Tsukuyomi", "Susano'o",
        "Marduk", "Garm", "Demiurge", "Spartacus", "Einherjar",
        "Caligula", "Rufus Caligula", "Caligula Xeno",
        "Chrome Gawain", "Magna Gawain", "Orochi", "Crimson Orochi",
        "World Closer", "World Opener", "Nyx Alpha", "Venus",
        "Abaddon", "Night Hollow", "Dreadpike", "Ogretail", "Fallen Ogretail",
        "Vajratail (Blaze)", "Vajratail (Spark)", "Zhou Wang",
        "Zygote", "Fallen Zygote (Blaze)", "Fallen Zygote (Spark)", "Fallen Zygote (Freeze)",
        "Cocoon Maiden", "Fallen Cocoon Maiden (Blaze)", "Fallen Cocoon Maiden (Spark)", "Fallen Cocoon Maiden (Freeze)",
        "Silky",
        "God Arc Soldier", "God Arc Soldier Zero", "White Iron God Arc Soldier", "Wild God Arc Soldier",
    ]
    exclude_titles = {"Heavenly Father", "Last Vestige", "Agni Vajra", "Balfa Mata"}
    all_candidates = [x for x in dict.fromkeys(must_include + list(size_map.keys()) + cat_members) if x not in exclude_titles]
    ar_pages = get_wiki_pages(all_candidates)
    atwiki_ar = extract_atwiki_aragami()
    prefixes_map = extract_item_prefixes(core_pages.get("Aragami/Item Prefixes", ""))
    print(f"Fetched {len(ar_pages)} Aragami pages, {len(atwiki_ar)} ATWIKI rows, {len(prefixes_map)} item prefix tables.")

    aragami_list = []
    seen_ar_ids = set()
    wiki_img_filenames = {}

    must_set = {x.lower() for x in must_include}
    for title in all_candidates:
        wt = ar_pages.get(title, "")
        if not wt or ("Infobox Aragami" not in wt and "Infobox_Aragami" not in wt):
            continue
        is_ge2rb = bool(re.search(r"God Eater 2\s*:?\s*Rage Burst|GE2RB|GE2:RB", wt, re.I)) or (title.lower() in must_set)
        if not is_ge2rb:
            continue
        if title.lower() not in must_set and re.search(r"Ashborn|Ash Aragami", wt) and not re.search(r"God Eater 2", wt, re.I):
            continue

        ib = parse_infobox(wt)
        display_name = "Dyaus Pita" if title == "Dyaus Pita (Heavenly Father)" else title
        ar_id = slugify(display_name)
        if ar_id in seen_ar_ids:
            continue
        seen_ar_ids.add(ar_id)

        jp_name = strip_wikitext(ib.get("japanese", ""))
        romaji = strip_wikitext(ib.get("rōmaji", ib.get("romaji", "")))
        origin = strip_wikitext(ib.get("origin", "")) or "Unknown"

        at_match = atwiki_ar.get(jp_name)
        if not at_match and jp_name:
            for k_jp, v_at in atwiki_ar.items():
                if k_jp == jp_name or (len(jp_name) >= 3 and jp_name in k_jp):
                    at_match = v_at
                    break

        attack_els = parse_elements(ib.get("attribute", ""))
        if not attack_els and at_match:
            attack_els = at_match["attackElements"]

        weak_els = parse_elements(ib.get("weakness", ""))
        if not weak_els and at_match:
            weak_els = at_match["weaknesses"]

        resist_els = parse_elements(ib.get("resistance", ""))
        if not resist_els and attack_els:
            resist_els = [el for el in attack_els if el not in weak_els]

        parts = parse_parts(ib.get("parts", ""))
        weakpoints = parse_weakpoints(ib.get("weakpoint", ""))
        if not weakpoints or all(not wp["types"] for wp in weakpoints):
            if ar_id in CANONICAL_WEAKPOINTS:
                # Merge canonical damage types cleanly
                if weakpoints:
                    # Keep wiki part names, attach canonical types if missing
                    canon_types = []
                    for cwp in CANONICAL_WEAKPOINTS[ar_id]:
                        for t in cwp["types"]:
                            if t not in canon_types:
                                canon_types.append(t)
                    for wp in weakpoints:
                        if not wp["types"]:
                            wp["types"] = canon_types[:2]
                else:
                    weakpoints = CANONICAL_WEAKPOINTS[ar_id]

        phys_weaknesses = []
        for wp in weakpoints:
            for pt in wp["types"]:
                if pt not in phys_weaknesses:
                    phys_weaknesses.append(pt)

        raw_item = strip_wikitext(ib.get("item", ""))
        pref_jp, pref_en = "", ""
        if "/" in raw_item:
            p0, p1 = raw_item.split("/", 1)
            pref_jp, pref_en = p0.strip(), p1.strip()
        else:
            pref_en = raw_item

        pref_entry = prefixes_map.get(display_name.lower()) or prefixes_map.get(title.lower())
        drops = pref_entry["drops"] if pref_entry else []
        if pref_entry:
            if not pref_en and pref_entry["prefixEn"]:
                pref_en = pref_entry["prefixEn"]
            if not pref_jp and pref_entry["prefixJp"]:
                pref_jp = pref_entry["prefixJp"]

        size_cls = size_map.get(title) or size_map.get(display_name)
        if not size_cls:
            if "Soldier" in display_name:
                size_cls = "God Arc Soldier"
            elif display_name in ("Nyx Alpha", "Venus", "World Closer", "World Opener", "Dyaus Pita"):
                size_cls = "Large"
            elif re.search(r"small[- ]sized", wt[:1200], re.I):
                size_cls = "Small"
            elif re.search(r"medium[- ]sized", wt[:1200], re.I):
                size_cls = "Medium"
            else:
                size_cls = "Large"

        tags = []
        if re.search(r"\bPsion\b", wt[:2500], re.I) or display_name in (
            "Marduk", "Kyuubi", "Magatsu Kyuubi", "Mukuro Kyuubi", "Demiurge", "Spartacus", "Einherjar", "World Closer", "World Opener"
        ):
            tags.append("Psion")
        if re.search(r"Deusphage", wt[:2500], re.I) or display_name in (
            "Chrome Gawain", "Magna Gawain", "Crimson Orochi", "Orochi", "Agni Vajra", "Nyx Alpha", "Venus"
        ):
            tags.append("Deusphage")
        if "Fallen" in display_name:
            tags.append("Fallen")
        if "God Arc Soldier" in display_name:
            tags.append("God Arc Soldier")

        para_m = re.search(r"'''[^']+'''[^\n]{25,600}", wt)
        desc = strip_wikitext(para_m.group(0)) if para_m else ""
        if len(desc) > 360:
            desc = desc[:357].rsplit(" ", 1)[0] + "..."

        rel_species = re.findall(r"\[\[([^|\]]+)", ib.get("species", ""))
        rel_species = [
            "Dyaus Pita" if r == "Dyaus Pita (Heavenly Father)" else r
            for r in rel_species
            if "God Eater Resurrection" not in r and "God Eater 3" not in r
        ]

        img_fn = extract_image_filename(ib.get("image", ""), wt)
        if img_fn:
            wiki_img_filenames[ar_id] = img_fn

        aragami_list.append(
            {
                "id": ar_id,
                "name": display_name,
                "jpName": jp_name,
                "romaji": romaji,
                "size": size_cls,
                "archetype": infer_archetype(display_name, size_cls),
                "tags": tags,
                "origin": origin,
                "minRank": at_match["minRank"] if at_match else None,
                "attackElements": attack_els if attack_els else ["None"],
                "weaknesses": weak_els,
                "resistances": resist_els,
                "breakableParts": parts,
                "weakpoints": weakpoints,
                "physicalWeaknesses": phys_weaknesses,
                "itemPrefix": {"en": pref_en, "jp": pref_jp},
                "drops": drops,
                "relatedSpecies": list(dict.fromkeys(rel_species)),
                "description": desc,
                "image": "",
                "wikiImageUrl": "",
            }
        )

    size_order = {"Small": 0, "Medium": 1, "Large": 2, "God Arc Soldier": 3}
    aragami_list.sort(key=lambda a: (size_order.get(a["size"], 9), a["name"]))
    print(f"Built {len(aragami_list)} verified GE2RB Aragami profiles.")

    # Resolve wiki image URLs (via MediaWiki API — no scraping of static.wikia.nocookie.net)
    wiki_url_map = resolve_wiki_image_urls(list(wiki_img_filenames.values()))
    broken_wiki_ids = {"poseidon", "world-opener"}
    for a in aragami_list:
        if a["id"] in broken_wiki_ids:
            a["wikiImageUrl"] = ""
            continue
        fn = wiki_img_filenames.get(a["id"], "")
        u = wiki_url_map.get(fn) or wiki_url_map.get(fn.replace(" ", "_")) or ""
        # Strip query params after /revision/latest if needed for clean browser loading
        if u and "/revision/latest" in u:
            u = u.split("/revision/latest")[0] + "/revision/latest/scale-to-width-down/480"
        a["wikiImageUrl"] = u

    # Link missions <-> aragami
    match_patterns = []
    alias_extras = {
        "fallen sarien": "fallen-sariel",
        "night hallow": "night-hollow",
        "night hallows": "night-hollow",
        "orgetail": "ogretail",
        "orgetails": "ogretail",
        "borg camlan": "borg-camlann",
        "caligula xeno": "caligula-xeno",
        "heavenly father": "dyaus-pita",
        "dyaus pita": "dyaus-pita",
        "fallen chi-you (spark)": "fallen-chi-you",
        "gboro gboro": "gboro-gboro",
        "fallen gboro gboro (blaze)": "fallen-gboro-gboro-blaze",
        "fallen gboro gboro (freeze)": "fallen-gboro-gboro-freeze",
        "susanoo": "susanoo",
        "susano'o": "susanoo",
        "fallen borg camlann": "fallen-borg-camlann-blaze",
        "fallen gboro-gboro": "fallen-gboro-gboro-blaze",
        "fallen cocoon maiden": "fallen-cocoon-maiden-blaze",
        "fallen zygote": "fallen-zygote-blaze",
        "vajratail": "vajratail-blaze",
        "silkies": "silky",
        "cocoon maidens": "cocoon-maiden",
        "ogretails": "ogretail",
        "fallen ogretails": "fallen-ogretail",
        "dreadpikes": "dreadpike",
        "zygotes": "zygote",
        "night hollows": "night-hollow",
        "wild buster arc soldier": "wild-god-arc-soldier",
        "wild blade arc soldier": "wild-god-arc-soldier",
    }
    valid_ar_ids = {a["id"] for a in aragami_list}
    for a in aragami_list:
        match_patterns.append((a["name"].lower(), a["id"]))
        if not a["name"].lower().endswith("s"):
            match_patterns.append((a["name"].lower() + "s", a["id"]))
    for alias, aid in alias_extras.items():
        if aid in valid_ar_ids:
            match_patterns.append((alias, aid))
    match_patterns.sort(key=lambda x: len(x[0]), reverse=True)

    def extract_target_ids(raw_text: str) -> list[str]:
        found = []
        buf = " " + raw_text.lower() + " "
        for pat, aid in match_patterns:
            regex = r"(?<![a-z0-9])" + re.escape(pat) + r"(?![a-z0-9])"
            if re.search(regex, buf):
                if aid not in found:
                    found.append(aid)
                buf = re.sub(regex, " ___ ", buf)
        return found

    ar_min_rank = defaultdict(lambda: 99)
    for m in missions:
        all_tids = []
        for ph in m["phases"]:
            tids = extract_target_ids(ph["rawTargets"])
            ph["targetIds"] = tids
            for tid in tids:
                if tid not in all_tids:
                    all_tids.append(tid)
                if m["rank"] and m["rank"] < ar_min_rank[tid]:
                    ar_min_rank[tid] = m["rank"]
        m["targetIds"] = all_tids

    for a in aragami_list:
        if a["minRank"] is None and ar_min_rank[a["id"]] < 99:
            a["minRank"] = ar_min_rank[a["id"]]

    print("=== STEP 4/6: Parsing Stage Salvage Tables ===")
    stages_out = []
    salvage_materials_index = {}

    for st in STAGE_DEFINITIONS:
        wt = core_pages.get(st["wikiPage"], "")
        desc = st["fallbackDesc"]
        if wt and st["wikiPage"] not in ("Other Fields", "The Spiral Tree"):
            dm = re.search(r"'''Description:?'''\s*([^\n|{}]{25,500})", wt)
            if dm:
                d_clean = strip_wikitext(dm.group(1))
                if len(d_clean) > 25:
                    desc = d_clean

        salvage_tiers = []
        if st["atwikiId"]:
            print(f"  Salvage table: {st['name']} (p{st['atwikiId']})")
            salvage_tiers = parse_atwiki_field_table(st["atwikiId"])
            for tier in salvage_tiers:
                for node in tier["nodes"]:
                    for item in node["items"]:
                        iid = item["id"]
                        if iid not in salvage_materials_index:
                            salvage_materials_index[iid] = {
                                "id": iid,
                                "name": item["name"],
                                "jpName": item["jpName"],
                                "sourceType": "Field Salvage",
                                "category": item["category"],
                                "salePrice": item["salePrice"],
                                "locations": [],
                                "aragamiSources": [],
                            }
                        loc = {
                            "stageId": st["id"],
                            "stageName": st["name"],
                            "node": node["node"],
                            "tier": tier["tier"],
                            "minRank": tier["minRank"],
                            "maxRank": tier["maxRank"],
                        }
                        if loc not in salvage_materials_index[iid]["locations"]:
                            salvage_materials_index[iid]["locations"].append(loc)

        mission_count = sum(
            1 for m in missions if m["fieldId"] == st["id"] or any(ph["fieldId"] == st["id"] for ph in m["phases"])
        )
        stages_out.append(
            {
                "id": st["id"],
                "name": st["name"],
                "jpName": st["jpName"],
                "altNames": st["altNames"],
                "region": st["region"],
                "description": desc,
                "previewImage": "",
                "mapImage": "",
                "missionCount": mission_count,
                "salvageTiers": salvage_tiers,
            }
        )

    for a in aragami_list:
        for drop_name in a["drops"]:
            did = slugify(drop_name)
            if not did:
                continue
            if did not in salvage_materials_index:
                salvage_materials_index[did] = {
                    "id": did,
                    "name": drop_name,
                    "jpName": a["itemPrefix"]["jp"],
                    "sourceType": "Aragami Drop",
                    "category": f"{a['size']} Aragami Material",
                    "salePrice": None,
                    "locations": [],
                    "aragamiSources": [],
                }
            elif salvage_materials_index[did]["sourceType"] == "Field Salvage":
                salvage_materials_index[did]["sourceType"] = "Field & Aragami"

            ar_src = {
                "aragamiId": a["id"],
                "aragamiName": a["name"],
                "size": a["size"],
                "prefixEn": a["itemPrefix"]["en"],
                "prefixJp": a["itemPrefix"]["jp"],
            }
            if ar_src not in salvage_materials_index[did]["aragamiSources"]:
                salvage_materials_index[did]["aragamiSources"].append(ar_src)

    materials_out = sorted(salvage_materials_index.values(), key=lambda x: (x["sourceType"], x["name"]))

    print("=== STEP 5/6: Parsing Blood Arts ===")
    blood_arts = parse_blood_arts(core_pages)
    print(f"Parsed {len(blood_arts)} Blood Arts.")

    print("=== STEP 6/6: Downloading Official Bandai Namco & ATWIKI Tactical Map Images ===")
    dl_jobs = []
    for ar_id, url in OFFICIAL_ARAGAMI_URLS.items():
        ext = Path(urllib.parse.urlparse(url).path).suffix.lower() or ".jpg"
        dest = IMG_ARAGAMI_DIR / f"{ar_id}{ext}"
        dl_jobs.append((url, dest, "ar", ar_id, f"./images/aragami/{ar_id}{ext}"))

    for st in STAGE_DEFINITIONS:
        if st.get("previewUrl"):
            ext = Path(urllib.parse.urlparse(st["previewUrl"]).path).suffix.lower() or ".jpg"
            dest = IMG_STAGE_DIR / f"{st['id']}-preview{ext}"
            dl_jobs.append((st["previewUrl"], dest, "stage_preview", st["id"], f"./images/stages/{st['id']}-preview{ext}"))
        if st.get("mapUrl"):
            ext = Path(urllib.parse.urlparse(st["mapUrl"]).path).suffix.lower() or ".jpg"
            dest = IMG_STAGE_DIR / f"{st['id']}-map{ext}"
            dl_jobs.append((st["mapUrl"], dest, "stage_map", st["id"], f"./images/stages/{st['id']}-map{ext}"))

    ar_local_imgs = {}
    stage_preview_imgs = {}
    stage_map_imgs = {}

    with concurrent.futures.ThreadPoolExecutor(max_workers=8) as ex:
        futs = {ex.submit(download_official_image, j[0], j[1]): j for j in dl_jobs}
        for fut in concurrent.futures.as_completed(futs):
            url, dest, kind, key, rel = futs[fut]
            if fut.result():
                if kind == "ar":
                    ar_local_imgs[key] = rel
                elif kind == "stage_preview":
                    stage_preview_imgs[key] = rel
                elif kind == "stage_map":
                    stage_map_imgs[key] = rel

    for a in aragami_list:
        a["image"] = ar_local_imgs.get(a["id"], "")

    for st in stages_out:
        st["previewImage"] = stage_preview_imgs.get(st["id"], "")
        st["mapImage"] = stage_map_imgs.get(st["id"], "")

    # Write JSON files
    (DATA_DIR / "aragami.json").write_text(json.dumps(aragami_list, ensure_ascii=False, indent=2), encoding="utf-8")
    (DATA_DIR / "missions.json").write_text(json.dumps(missions, ensure_ascii=False, indent=2), encoding="utf-8")
    (DATA_DIR / "stages.json").write_text(json.dumps(stages_out, ensure_ascii=False, indent=2), encoding="utf-8")
    (DATA_DIR / "materials.json").write_text(json.dumps(materials_out, ensure_ascii=False, indent=2), encoding="utf-8")
    (DATA_DIR / "bloodArts.json").write_text(json.dumps(blood_arts, ensure_ascii=False, indent=2), encoding="utf-8")

    meta = {
        "missionsCount": len(missions),
        "survivalCount": sum(1 for m in missions if m["isSurvival"]),
        "aragamiCount": len(aragami_list),
        "aragamiWithLocalImages": sum(1 for a in aragami_list if a["image"]),
        "aragamiWithWikiImages": sum(1 for a in aragami_list if a["wikiImageUrl"]),
        "aragamiWithWeaknesses": sum(1 for a in aragami_list if a["weaknesses"]),
        "aragamiWithWeakpoints": sum(1 for a in aragami_list if a["weakpoints"]),
        "stagesCount": len(stages_out),
        "stagesWithPreview": sum(1 for s in stages_out if s["previewImage"]),
        "stagesWithMap": sum(1 for s in stages_out if s["mapImage"]),
        "salvageStagesCount": sum(1 for s in stages_out if s["salvageTiers"]),
        "materialsCount": len(materials_out),
        "bloodArtsCount": len(blood_arts),
    }
    (DATA_DIR / "meta.json").write_text(json.dumps(meta, indent=2), encoding="utf-8")
    print("\n=== BUILD COMPLETE ===")
    print(json.dumps(meta, indent=2))


if __name__ == "__main__":
    main()
