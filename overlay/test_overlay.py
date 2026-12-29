#!/usr/bin/env python3
"""
End-to-end verification test for the NORN Tactical Overlay:
1. Tests persistent Windows WinRT OCR + MissionMatcher on rendered GE2RB mission screens.
2. Verifies weapon-specific WHERE TO HIT targeting across Blade & Gun types.
"""
import json
import sys
import tempfile
import time
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont

OVERLAY_DIR = Path(__file__).resolve().parent
DATA_DIR = OVERLAY_DIR.parent / "src" / "data"
sys.path.insert(0, str(OVERLAY_DIR))

from matcher import MissionMatcher
from ge2rb_reader import WinRTOcrFallback
from tactical_advisor import compute_overlay_briefing


def make_mock_screen(title: str, subtitle: str, out_path: Path):
    img = Image.new("RGB", (680, 170), (16, 20, 28))
    draw = ImageDraw.Draw(img)
    try:
        f1 = ImageFont.truetype("C:/Windows/Fonts/segoeuib.ttf", 34)
        f2 = ImageFont.truetype("C:/Windows/Fonts/segoeui.ttf", 22)
    except Exception:
        f1 = ImageFont.load_default()
        f2 = f1
    draw.rectangle([12, 12, 668, 158], outline=(180, 140, 60), width=2)
    draw.text((28, 28), title, fill=(248, 248, 242), font=f1)
    draw.text((28, 86), subtitle, fill=(225, 205, 130), font=f2)
    img.save(out_path)


def main():
    missions = json.loads((DATA_DIR / "missions.json").read_text(encoding="utf-8"))
    aragami = json.loads((DATA_DIR / "aragami.json").read_text(encoding="utf-8"))
    blood_arts = json.loads((DATA_DIR / "bloodArts.json").read_text(encoding="utf-8"))
    advice = json.loads((DATA_DIR / "bloodArtAdvice.json").read_text(encoding="utf-8"))
    ar_by_id = {a["id"]: a for a in aragami}
    ba_by_id = {b["id"]: b for b in blood_arts}

    matcher = MissionMatcher(missions, aragami)
    ocr = WinRTOcrFallback(OVERLAY_DIR / "ocr_worker.ps1")
    assert ocr.start(), "WinRT OCR worker failed to start!"

    cases = [
        ("11. Black Forest", "Difficulty 2  ·  City of Mercy  ·  Vajra, Cocoon Maiden", "Black Forest"),
        ("1. Chance Encounter", "Difficulty 2  ·  Abandoned City  ·  Kongou, Ogretail", "Chance Encounter"),
        ("7. Pit Fight", "Difficulty 1  ·  Sunken Grid  ·  Ukonvasara", "Pit Fight"),
        ("12. Mountain Storm", "Difficulty 14  ·  Bridge of Divine Selection  ·  Marduk", "Mountain Storm"),
    ]

    tmp_dir = Path(tempfile.gettempdir())
    print("=== 1. OCR + FUZZY MISSION MATCHER TESTS ===")
    for title, sub, expected_name in cases:
        p = tmp_dir / f"test_{expected_name.replace(' ', '_')}.png"
        make_mock_screen(title, sub, p)
        t0 = time.perf_counter()
        lines = ocr.recognize_image(p)
        res = matcher.match_ocr_text(lines)
        dt = (time.perf_counter() - t0) * 1000
        p.unlink(missing_ok=True)
        assert res and res["kind"] == "mission", f"Failed to detect {expected_name}: lines={lines}"
        got = res["mission"]["name"]
        assert got == expected_name, f"Expected {expected_name!r}, got {got!r}"
        print(f"  PASS [{dt:4.0f}ms] {expected_name:20s} (conf={res['confidence']}%, rank=R{res['mission']['rank']})")

    # Test direct mid-hunt Aragami detection fallback
    p_ar = tmp_dir / "test_borg.png"
    make_mock_screen("TARGET: Borg Camlann", "Enraged Warning", p_ar)
    lines = ocr.recognize_image(p_ar)
    res_ar = matcher.match_ocr_text(lines)
    p_ar.unlink(missing_ok=True)
    assert res_ar and res_ar["kind"] == "aragami" and res_ar["aragami"][0]["id"] == "borg-camlann"
    print(f"  PASS [Enemy Fallback] Detected {res_ar['aragami'][0]['name']}")
    ocr.stop()

    print("\n=== 2. WEAPON-SPECIFIC WHERE TO HIT TESTS (VAJRA) ===")
    vajra = ar_by_id["vajra"]
    for blade, gun, expect_part in [
        ("Boost Hammer", "Sniper", "Head"),
        ("Long Blade", "Blast", "Tail"),
        ("Charge Spear", "Sniper", "Torso"),
    ]:
        brief = compute_overlay_briefing([vajra], blade, gun, ba_by_id, blood_art_advice=advice)
        g = brief["targetGuides"][0]["guide"]
        top_blade = g["bladeHits"][0]
        top_gun = g["gunHits"][0]
        art_name = brief["recommendedArt"]["art"]["name"]
        print(
            f"  {blade:14s} -> Blade Hit: {top_blade['part']} ({top_blade['type']} {top_blade['dmgPct']}% {top_blade['mult']}) "
            f"| {gun:6s} -> {top_gun['part']} ({top_gun['dmgPct']}% {top_gun['mult']}) | Art: {art_name}"
        )
        assert top_blade["part"] == expect_part, f"Expected {expect_part} for {blade}, got {top_blade}"

    print("\nALL OVERLAY TESTS PASSED!")


if __name__ == "__main__":
    main()
