#!/usr/bin/env python3
"""
Builds src/data/planner.json (recipes, upgrades and material sources) from a running GE2RB.exe.
Read-only: it copies the game's own data tables out of memory. Run it from the game's lobby.
"""
import bisect
import ctypes
import json
import re
import struct
import sys
from collections import defaultdict
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
DATA_DIR = ROOT / "src" / "data"
sys.path.insert(0, str(ROOT / "overlay"))
import ge2rb_reader as gr  # noqa: E402

KINDS = {14: "Blade", 15: "Gun", 16: "Shield", 17: "Unit", 12: "Top", 13: "Bottom"}
MAX_MISSIONS = 20  # best missions kept per material


class Memory:
    """Copy of the committed, readable private memory of the game."""

    def __init__(self, pid: int):
        k = gr._k32
        handle = k.OpenProcess(gr.PROCESS_QUERY_INFORMATION | gr.PROCESS_VM_READ, False, pid)
        if not handle:
            raise SystemExit("Could not open GE2RB.exe for reading")
        self.bases, self.chunks = [], []
        mbi, addr, step = gr.MEMORY_BASIC_INFORMATION(), 0, 1 << 20
        while addr < 0x7FFFFFFF and k.VirtualQueryEx(handle, ctypes.c_void_p(addr), ctypes.byref(mbi), ctypes.sizeof(mbi)):
            base = int(mbi.BaseAddress or 0)
            if mbi.State == gr.MEM_COMMIT and mbi.Type == gr.MEM_PRIVATE and not mbi.Protect & (gr.PAGE_GUARD | gr.PAGE_NOACCESS):
                data = bytearray()
                for off in range(0, mbi.RegionSize, step):
                    size = min(step, mbi.RegionSize - off)
                    buf, got = ctypes.create_string_buffer(size), ctypes.c_size_t()
                    k.ReadProcessMemory(handle, ctypes.c_void_p(base + off), buf, size, ctypes.byref(got))
                    data += buf.raw
                if self.chunks and self.bases[-1] + len(self.chunks[-1]) == base:
                    self.chunks[-1] += data
                else:
                    self.bases.append(base)
                    self.chunks.append(data)
            addr = base + mbi.RegionSize
        k.CloseHandle(handle)

    def find(self, pattern: bytes):
        for base, chunk in zip(self.bases, self.chunks):
            pos = chunk.find(pattern)
            while pos >= 0:
                yield base + pos
                pos = chunk.find(pattern, pos + 1)

    def read(self, addr: int, size: int) -> bytes:
        i = bisect.bisect_right(self.bases, addr) - 1
        return bytes(self.chunks[i][addr - self.bases[i] : addr - self.bases[i] + size]) if i >= 0 else b""

    def container(self, addr: int) -> bytes:
        """Data block (after its 16-byte "MEu" header) that holds addr."""
        i = bisect.bisect_right(self.bases, addr) - 1
        start = self.chunks[i].rfind(b"MEu\0", 0, addr - self.bases[i])
        if start < 0:
            return b""
        size = struct.unpack_from("<I", self.chunks[i], start + 8)[0]
        inside = addr - self.bases[i] - start < size + 16
        return bytes(self.chunks[i][start + 16 : start + 16 + size]) if inside else b""


def text_at(data: bytes, off: int):
    """Length-prefixed, zero-terminated UTF-8 string."""
    if off + 2 > len(data):
        return None
    size = struct.unpack_from("<H", data, off)[0]
    raw = data[off + 2 : off + 2 + size]
    if not 1 < size < 200 or raw[-1:] != b"\0":
        return None
    return raw[:-1].decode("utf-8", "replace")


def read_catalog(mem: Memory) -> dict:
    """
    id -> (name, category, sub, gear). Rows are 72 bytes: id/category at +0, name offset at +28.
    Gear also has its list order (+6), rank (+25), 7 stats (+32), 4 skills (+46) and their levels (+54).
    """
    best = {}
    for addr in mem.find(b"\x0a\x00Duralumin\0"):
        data = mem.container(addr)
        if not data:
            continue
        name_off = data.find(b"\x0a\x00Duralumin\0")
        ref = data.find(struct.pack("<I", name_off))
        while ref >= 0:
            row, items = ref - 28, {}
            while row >= 72 and text_at(data, struct.unpack_from("<I", data, row - 72 + 28)[0]):
                row -= 72
            while row >= 0 and row + 72 <= len(data):
                name = text_at(data, struct.unpack_from("<I", data, row + 28)[0])
                if not name:
                    break
                item_id, cat, sub = struct.unpack_from("<HBB", data, row)
                order, stats = struct.unpack_from("<H", data, row + 6)[0], struct.unpack_from("<7H", data, row + 32)
                skills = zip(struct.unpack_from("<4H", data, row + 46), data[row + 54 : row + 58])
                gear = [order, data[row + 25], list(stats), [[s, lv] for s, lv in skills if s and lv]]
                items.setdefault(item_id, (name, cat, sub, gear))
                row += 72
            if len(items) > len(best):
                best = items
            ref = data.find(struct.pack("<I", name_off), ref + 1)
    return best


def read_tr2(mem: Memory, table: str) -> dict:
    """Self-described column tables such as equipment_composition."""
    for addr in mem.find(b".tr2\2\0\xdf\7" + table.encode() + b"\0"):
        data = mem.container(addr)
        if not data:
            continue
        count = struct.unpack_from("<I", data, 0x3C)[0]
        columns = [struct.unpack_from("<5I", data, 0x40 + 20 * i)[1] for i in range(count)]
        rows = struct.unpack_from("<I", data, 0x40 + 20 * count)[0]
        out = {}
        for start in columns:
            name = data[start : start + 0x3C].split(b"\0")[0].decode()
            kind = data[start + 0x40 : start + 0x50].split(b"\0")[0].decode()
            fmt = {"INT16": "H", "INT32": "I", "INT8": "B", "UINT8": "B"}[kind]
            offs = struct.unpack_from(f"<{rows + 1}I", data, start + 0x80)
            width = struct.calcsize(fmt)
            out[name[len(table) + 1 :]] = [
                struct.unpack_from(f"<{(offs[i + 1] - offs[i]) // width}{fmt}", data, start + offs[i]) for i in range(rows)
            ]
        return out
    raise SystemExit(f"Table {table} not found")


def read_upgrades(mem: Memory) -> list:
    """40-byte rows: n, result, base, ?, ?, 0x7FFF, price, 5 material ids, 5 amounts."""
    for addr in mem.find(struct.pack("<HHHHHH", 1, 4048, 4036, 920, 8, 0x7FFF)):
        rows = []
        while (raw := mem.read(addr, 40)) and len(raw) == 40:
            r = struct.unpack("<HHHHHHI5H5HHH", raw)
            if r[0] != len(rows) + 1 or r[5] != 0x7FFF:
                break
            rows.append(r)
            addr += 40
        if len(rows) > 1000:
            return rows
    raise SystemExit("Upgrade table not found")


def read_missions(mem: Memory) -> list:
    """
    One row every 312 bytes, with the name last: rank at -286 of it, 32 reward ids at -264, their rates at -200 and
    what each one asks for at -168 (0: nothing). Read as if the name came first, every mission gets the rank and the
    rewards of the next one. Tickets have a high rate, but ask for something not known, so they are left out.
    """
    for addr in mem.find(b"\x11\x00Basic Training 1\0"):
        data = mem.container(addr)
        if not data:
            continue
        at = data.find(struct.pack("<I", data.find(b"\x11\x00Basic Training 1\0")))
        rows = []
        while 286 <= at and at + 4 <= len(data) and 1 <= data[at - 286] <= 15:
            name = text_at(data, struct.unpack_from("<I", data, at)[0])
            if not name:
                break
            ids = struct.unpack_from("<32H", data, at - 264)
            slots = [(data[at - 168 + i] > 0, x, data[at - 200 + i]) for i, x in enumerate(ids) if 0 < x < 0x8000 and data[at - 168 + i] < 10]
            free = {x for asks, x, _ in slots if not asks}
            # The rate without conditions; the other one only for what has no better
            rows.append((name, data[at - 286], [(x, rate) for asks, x, rate in slots if not asks or x not in free]))
            at += 312
        if len(rows) > 500:
            return rows
    raise SystemExit("Mission table not found")


def read_skills(mem: Memory) -> dict:
    """40-byte rows: id, name offset, max level, icon, 4 effects, their 4 percentages, 0, text offset, points.
    A plain skill has one effect; a bundle has up to four, and a negative percentage is a drawback."""
    best = {}
    needle = b"\x0d\x00Combo Master\0"
    for addr in mem.find(needle):
        data = mem.container(addr)
        ref = data.find(struct.pack("<I", data.find(needle))) if data else -1
        if ref < 4:
            continue
        rows, row, last = {}, ref - 4, 1 << 32
        while row >= 0 and struct.unpack_from("<I", data, row)[0] < last and text_at(data, struct.unpack_from("<I", data, row + 4)[0]):
            last = struct.unpack_from("<I", data, row)[0]
            row -= 40
        row, last = row + 40, 0
        while row + 40 <= len(data):
            v = struct.unpack_from("<IIHH4H4hIII", data, row)
            name = text_at(data, v[1])
            if v[0] <= last or not name:
                break
            last = v[0]
            # The Burst icon is a private character of the game's font
            label = re.sub("^\u332b *", "Burst: ", name)
            rows[v[0]] = [label, (text_at(data, v[13]) or "").replace("\n", " "), [[e, p] for e, p in zip(v[4:8], v[8:12]) if e]]
            row += 40
        if len(rows) > len(best):
            best = rows
    return {i: s for i, s in best.items() if i < 1000}  # higher ids belong to clothes, NPCs and bullets


def norm(s: str) -> str:
    return re.sub(r"[^a-z0-9]", "", s.lower())


def main():
    pid = gr.find_ge2rb_pid()
    if not pid:
        raise SystemExit("Open the game first")
    mem = Memory(pid)
    catalog = read_catalog(mem)
    create = read_tr2(mem, "equipment_composition")
    exchange = read_tr2(mem, "article_composition")
    upgrades = read_upgrades(mem)
    missions = read_missions(mem)
    skills = read_skills(mem)
    print(f"items {len(catalog)} · recipes {len(create['prize_id'])} · upgrades {len(upgrades)} · missions {len(missions)} · skills {len(skills)}")

    recipes = defaultdict(list)
    for prize, price, ids, nums in zip(create["prize_id"], create["price"], create["input_article_id"], create["input_article_num"]):
        if catalog.get(prize[0], ("", 0, 0, None))[1] in KINDS:
            recipes[prize[0]].append({"price": price[0], "mats": [[i, n] for i, n in zip(ids, nums) if i in catalog and n]})
    for r in upgrades:
        recipes[r[1]].append({"base": r[2], "price": r[6], "mats": [[i, n] for i, n in zip(r[7:12], r[12:17]) if i in catalog and n]})
    needed = {m for rs in recipes.values() for r in rs for m, _ in r["mats"]}

    # Missions: link them to missions.json by name; challenge phases are named "Name 2", "Name 3"...
    known = defaultdict(list)
    for m in json.loads((DATA_DIR / "missions.json").read_text(encoding="utf-8")):
        known[norm(m["name"])].append(m)
    out_missions, index, rewards = [], {}, defaultdict(dict)
    for name, rank, items in missions:
        base, phase = name, 0
        if norm(name) not in known and (hit := re.fullmatch(r"(.+) (\d)", name)):
            base, phase = hit[1], int(hit[2])
        ref = min(known.get(norm(base), []), key=lambda m: abs((m["rank"] or 99) - rank), default=None)
        key = (norm(base), rank)
        if key not in index:
            index[key] = len(out_missions)
            out_missions.append([ref["name"] if ref else name, rank, ref["field"] if ref else "", ref["id"] if ref else ""])
        for item, rate in items:
            if item in needed and rate:
                best = rewards[item]
                best[index[key]] = max(rate, best.get(index[key], 0))

    salvage = defaultdict(set)
    for mat in json.loads((DATA_DIR / "materials.json").read_text(encoding="utf-8")):
        for loc in mat["locations"]:
            salvage[norm(mat["name"])].add((loc["minRank"], loc["maxRank"], loc["stageName"]))
    trades = defaultdict(list)
    for prize, ids, nums, amount in zip(exchange["prize_id"], exchange["input_article_id"], exchange["input_article_num"], exchange["prize_num"]):
        if prize[0] in needed:
            cost = [[i, n] for i, n in zip(ids, nums) if i in catalog and n]
            if cost and all(i != prize[0] for i, _ in cost):
                trades[prize[0]].append({"gives": amount[0], "cost": cost})

    sources, uncovered = {}, []
    for item in sorted(needed):
        entry = {}
        ranked = sorted(rewards[item].items(), key=lambda kv: (not out_missions[kv[0]][3], -kv[1], out_missions[kv[0]][1]))
        if ranked:
            entry["missions"] = [list(x) for x in ranked[:MAX_MISSIONS]]
        if spots := salvage.get(norm(catalog[item][0])):
            entry["salvage"] = [list(x) for x in sorted(spots)]
        if trades[item]:
            entry["trades"] = trades[item]
        if entry:
            sources[item] = entry
        else:
            uncovered.append(catalog[item][0])

    used = needed | set(recipes) | {r["base"] for rs in recipes.values() for r in rs if "base" in r}
    used |= {i for ts in trades.values() for t in ts for i, _ in t["cost"]}
    data = {
        "items": {str(i): [catalog[i][0], KINDS.get(catalog[i][1], "Material"), catalog[i][2]] for i in sorted(used)},
        "recipes": {str(i): recipes[i] for i in sorted(recipes)},
        "missions": out_missions,
        "sources": {str(i): s for i, s in sources.items()},
        "skills": {str(i): s for i, s in skills.items()},
        "gear": {str(i): catalog[i][3] for i in sorted(recipes) if catalog[i][1] in (14, 15, 16, 17)},
    }
    out = DATA_DIR / "planner.json"
    out.write_text(json.dumps(data, ensure_ascii=False, separators=(",", ":")), encoding="utf-8")
    print(f"{out.name}: {out.stat().st_size // 1024} KB · craftable {len(recipes)} · materials {len(needed)}")
    print(f"with missions {sum('missions' in s for s in sources.values())} · without any source {len(uncovered)}: {uncovered[:20]}")


if __name__ == "__main__":
    main()
