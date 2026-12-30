# NORN HUD & Database — God Eater 2: Rage Burst

A **Relink-Frameless** tactical overlay (**NORN HUD** + **Boss HP Strip**) and local web compendium for **God Eater 2: Rage Burst (PC)**, featuring live combat telemetry, per-character DPS parsing, and weapon-tailored hitzone recommendations.

> **How it interacts with the game:** mission, gear and boss HP data are read from memory without modifying the game. The optional **DPS meter** is not read-only: it loads a small observer DLL into `GE2RB.exe` and wraps three of its damage calls in memory while active. No game files on disk are changed. Turning the meter off or closing the overlay puts those calls back; the DLL then stays idle until the game closes, because unloading it in the middle of a hit could close the game (that could happen up to v2.10). You can turn the meter off with the **DPS meter** switch in `⚙` → `Modules` (up to v2.4, with the `METER ON`/`METER OFF` button next to DPS).

> [!IMPORTANT]
> **Recommended: the Lightweight edition** — [download the latest version](https://github.com/ChriSHM29/ge2rb-norn-hud/releases/latest) (branch `lightweight-wpf`). It uses about a fifth of the RAM and is the only edition that gets new features: Ghost / Tactical / Perimeter styles, `F7` layout editing, combat alerts and UI scale.
>
> **Previous version: the WebView2 edition** — [v1.0](https://github.com/ChriSHM29/ge2rb-norn-hud/releases/tag/v1.0-webview2) (branch `main`). It stays available as is, without new features.

---

## Repository Branches & Architectures

This repository holds **two overlay architectures** built on the same Python telemetry bridge (`overlay/overlay_server.py`), memory reader (`overlay/ge2rb_reader.py`), and 32-bit observer DLL (`overlay/observer/`):

| Branch / Tag | Host Architecture | Processes | Private RAM | Dedicated VRAM | CPU (Idle → Active) |
| :--- | :--- | :---: | :---: | :---: | :---: |
| **`main`** (`v1.0-webview2`) — previous version | WPF + 2× `WebView2CompositionControl` (Chromium / React UI) | 10 | ~540–631 MB *(~840 MB WS)* | ~384–480 MB | 0.85% → 3.13% |
| **`lightweight-wpf`** (latest release) — **recommended** | **Pure Native WPF XAML/C#** (Zero Chromium / Zero WebView2) | **3** | **~120–128 MB** *(~227 MB WS)* | **~7.8–8.2 MB** *(−98%)* | **0.71% → 0.78%** |

- Switch to the recommended Lightweight version: `git checkout lightweight-wpf`
- Switch to the previous WebView2 version: `git checkout main`

---

## Key Features

### Live Tactical Overlay (NORN HUD + Boss HP Strip)
- **Auto-Sync Mission & Equipment:** Reads `GE2RB.exe` memory (read-only) to auto-detect accepted missions, Survival phases, and your equipped **Blade, Gun, and Shield**.
- **What to Take:** The `MISSION` tab picks the best blade and gun of your class from your storage for the targets of the mission, by attack and element, and shows the best part to hit on each Aragami. When two weapons are too close to call, it shows both.
- **What Next:** The `NEXT` tab is one list with what to do before you leave: skills to install, starting with the ones that take nothing away, and crafts for your goals, trading materials you already have if needed. Below it, the mission that helps your goals the most. Missions above the highest rank you have played wait behind a button, because the game does not say which ones are unlocked.
- **Goals:** `NEXT` also lists the gear and skills you marked as goals, the closest to being crafted first. Open one to see its next craft, the materials missing from your storage (read-only), the missions that give them with their reward chances, and its craft line, from the first piece to the one you want. A message over the game tells you when a craft is ready, when you find a skill you marked on an Abandoned God Arc and when your gear gets it.
- **Find Anything:** `⌕` searches your Abandoned God Arcs, gear and materials, what you can craft, and every mission and Aragami at once. It says how many you have, where each God Arc is in the game's list, and where to get what your goals need.
- **Skill Finder:** With nothing typed, `⌕` lists your skills and, by type and class, your gear in the game's order. Open a skill, or several together, to see where you have it, also inside compound skills: on your Abandoned God Arcs, on your gear or on gear you can craft.
- **Recommended Builds:** The `BUILDS` tab picks the best set you can wear now for melee, gun, status, tank, support or loot. Its upgrades go to `NEXT`: which skill to install from your Abandoned God Arcs, on which piece and over which skill, and what to craft. **`End game`** shows the best set of the whole game for that style, with the crafts left for each piece, the skills to install (compound skills take one slot and count for everything inside) and the levels it reaches.
- **Hunt Report:** Back in the lobby, `MISSION` opens with how the hunt went against your best, the materials it brought for your goals, the new skills worth installing and what to do next. It stays until you close it or accept another mission.
- **Hunt History:** The `HUNTS` tab keeps the damage of your finished hunts on your computer, compares each one with your best in the same mission, draws your damage over time and shows which blade gives you more DPS. Hunts measured only in part are listed but never count as a record.
- **Split Dual-Window Layout (Zero GE2RB HUD Collision):**
  - **Boss HP Strip** docks at **Bottom-Center** (clear of top-left Player HP/OP/Stamina bars) with live **HP%**, **25%/50%/75% ticks**, **Enrage alerts (`ENRAGED`)**, **Bond break durability %**, and **Status timers** (`VENOM`, `HOLD`, `BIND`, `DEF↓`, `JAMMED`).
  - **NORN HUD** has one place in the lobby and another in combat: by default the free strip on the right, under the lock and over the controls (clear of the Clock, Burst Gauge, and Minimap), plus a 1-click **Reset position** in `⚙` → `Window`.
- **Relink-Logs-Style Per-Character DPS Meter:** Tracks Player 1, Co-op teammates, and NPCs (Total Damage, Share %, DPS, Blade/Gun %, Crit %, Max Hit) with the HP that the game itself says each hit takes. Nothing is worked out: solo or hosting the room, everyone gets their own damage, even from hits the game never announces, without dead-corpse or overkill damage. Poison goes to the player whose hit put it, and to nobody if no hit did. As a guest your game only knows your hits and the HP that is left, so you get your damage and the total of the party, and the others show `—`; and frozen **`LAST HUNT`** lobby review.
- **0%–95% Ghost Glass Opacity:** Crisp 4-way 1px black text outlines kick in automatically below `30%` opacity so floating text remains sharp over bright Aragami VFX.
- **Combat Log:** `⚙` → `Modules` → `Combat log` writes a text file for each hunt: every hit with who, what weapon, the HP before and after, whether it was counted and why, and the variables the game had inside. It ends by checking that what was counted is what the enemies lost. The last 30 stay in `combat_logs`, next to the settings
- **Modules:** `⚙` → `Modules` turns each part on or off: Boss HP bar, combat flashes, DPS meter, Next, craft notice, Builds and Hunts
- **Welcome Screen:** The first start shows the shortcut keys and asks about the DPS meter, which stays off until you answer. Open it again from `⚙` → `Window`
- **New Version Notice:** Asks GitHub once a day whether there is a newer Lightweight release and shows a line with a link to it. It never downloads or installs anything, and `⚙` → `Window` turns it off. The overlay makes no other internet request
- **Global Hotkeys:**
  - `F7` — **Edit layout**: move and resize the panel and Boss HP Strip together, with magnetic edges. Each style keeps its own panel position
  - `F8` — Toggle **Combat Micro-HUD** / **Prep Briefing** (auto-switches on field entry/exit when **Change panel with the hunt** is on)
  - `Shift+F8` — Force Rescan / OCR fallback
  - `F9` — Toggle **Click-Through Lock**
  - `F10` — Minimize / bring back both overlay windows (same as the `–` button)
  - The keys only work while the game or the overlay is in front, and you can change them in `⚙` → `Window`
- **Tray Icon:** Left click minimizes or brings back the overlay; right click opens a menu to lock it, edit the layout, show it **only over the game**, open the log folder or quit

### Local Web Compendium (`npm run dev` / `dist/`)
- **531 Missions** (Standard, Hard, Extra Story, Special Duties, DLC + 72 Survival Missions), **84 Aragami** with portraits (76 with numeric hitzone tables), **17 Stages** & **9 Salvage Maps**, **204 Materials**, **126 Blood Arts**, and **157 Skills** with `Ctrl+K` omni-search.

---

## Quick Start

### Launch the Tactical Overlay (Standalone — No Vite Needed)
Double-click `start-norn-overlay.bat`, or build and run manually:

```powershell
# Build & launch the Windows host:
dotnet build overlay\host\NornOverlayHost.csproj -c Release
.\overlay\host\bin\Release\net8.0-windows\NornOverlayHost.exe
```

> Play **God Eater 2: Rage Burst** in **Borderless Windowed** or **Windowed** mode so the always-on-top overlay renders over the game.

### Launch the Local Web Database
Double-click `start-norn-database.bat`, or run:

```powershell
npm install
npm run dev
```

### Check the Overlay
Neither needs the game, and both leave your settings alone:

```powershell
# Data and bridge: each file runs on its own
Get-ChildItem overlay\test_*.py | ForEach-Object { python $_.FullName }

# Clicks through the real window against a made-up save; a second window opens for about 20 seconds
python overlay\ui_tests\run_ui_checks.py
```
