"""
Which Aragami a material, a piece of gear or a mission comes from, with its portrait when the overlay has one.
Materials carry their Aragami's prefix in the name ("Pazuzu Wing" -> Magna Gawain).
"""
from __future__ import annotations

import re
from collections import Counter
from pathlib import Path

# Their prefix column lists other Aragami's materials, or a prefix that several share
SKIP = {
    "venus", "golden-gboro-gboro", "fallen-ouroboros",
    "fallen-zygote-blaze", "fallen-zygote-freeze", "fallen-zygote-spark",
}  # fmt: skip
# Lucifer parts match Zygote's (Angel) one by one, and Abyssal parts match Ouroboros' (Chaotic)
SHARED = {"Lucifer": "fallen-zygote", "Abyssal": "fallen-ouroboros", "Orochi": "orochi"}
RENAMED = {"Knt": "Knight", "Cronus Crown": "Cronus"}

# Center and width of the head in each picture, as fractions of it: they also carry captions
FOCUS = {
    "abaddon": (0.26, 0.45, 0.4), "caligula-xeno": (0.36, 0.4, 0.5), "chi-you": (0.27, 0.42, 0.42),
    "chrome-gawain": (0.24, 0.38, 0.46), "crimson-orochi": (0.4, 0.42, 0.55), "demiurge": (0.37, 0.27, 0.42),
    "garm": (0.32, 0.45, 0.5), "hannibal": (0.68, 0.45, 0.42), "kabbala-kabbala": (0.24, 0.45, 0.46),
    "kyuubi": (0.6, 0.36, 0.55), "magna-gawain": (0.24, 0.42, 0.46), "marduk": (0.74, 0.36, 0.45),
    "mukuro-kyuubi": (0.68, 0.66, 0.5), "nyx-alpha": (0.3, 0.32, 0.46), "orochi": (0.5, 0.5, 0.45),
    "rakshasa-kongou": (0.64, 0.45, 0.46), "sariel": (0.7, 0.5, 0.42), "silky": (0.54, 0.3, 0.36),
    "spartacus": (0.62, 0.4, 0.5), "vajra": (0.5, 0.45, 0.45), "yan-zhi": (0.64, 0.34, 0.5),
}  # fmt: skip
UNUSABLE = {"dyaus-pita"}  # a strip with a caption


class GearArt:
    def __init__(self, aragami: list[dict], missions: list[dict], public_dir: Path):
        self.missions = {m["id"]: m for m in missions}
        self.cards: dict[str, dict] = {}
        self.prefixes: dict[str, str] = {}
        for a in aragami:
            self.cards[a["id"]] = {
                "name": a["name"],
                "image": self._picture(a, public_dir),
                "focus": FOCUS.get(a["id"], (0.5, 0.45, 0.6)),
                "small": a.get("size") == "Small",
            }
            if a["id"] in SKIP:
                continue
            for part in re.split(r"[,/]", (a.get("itemPrefix") or {}).get("en") or ""):
                prefix = re.sub(r"[^\x00-\x7f]", "", part).strip()
                if len(prefix) > 2 and prefix.lower() != "none":
                    self.prefixes.setdefault(RENAMED.get(prefix, prefix), a["id"])
        self.cards["fallen-zygote"] = {"name": "Fallen Zygote", "image": "", "focus": (), "small": True}
        self.prefixes.update(SHARED)

    @staticmethod
    def _picture(a: dict, public_dir: Path) -> str:
        """The cut-out banner if there is one. An image named after the Aragami's id is picked up too."""
        if a["id"] in UNUSABLE:
            return ""
        names = [a.get("bannerImage"), a.get("image"), *(f"images/aragami/{a['id']}.{ext}" for ext in ("png", "jpg"))]
        paths = (public_dir / n.removeprefix("./") for n in names if n)
        return next((str(p) for p in paths if p.is_file()), "")

    def _card(self, aragami_id: str | None) -> dict:
        card = self.cards.get(aragami_id or "", {})
        return {"aragami": card.get("name", ""), "image": card.get("image", ""), "focus": card.get("focus", ())}

    def _origin(self, material: str) -> str | None:
        words = material.split(" ")
        for n in range(len(words) - 1, 0, -1):
            found = self.prefixes.get(" ".join(words[:n]))
            if found:
                return found
        return None

    def of_material(self, name: str) -> dict:
        return self._card(self._origin(name))

    def of_gear(self, materials: list[tuple[str, int]]) -> dict:
        """The Aragami that gives most of its materials."""
        count = Counter()
        for name, amount in materials:
            origin = self._origin(name)
            if origin:
                count[origin] += amount
        return self._card(count.most_common(1)[0][0] if count else None)

    def of_mission(self, mission_id: str) -> dict:
        """Its main target: a big one with a portrait if there is any."""
        targets = [t for t in (self.missions.get(mission_id) or {}).get("targetIds", []) if t in self.cards]
        targets.sort(key=lambda t: (self.cards[t]["small"], not self.cards[t]["image"]))
        return self._card(targets[0] if targets else None)
