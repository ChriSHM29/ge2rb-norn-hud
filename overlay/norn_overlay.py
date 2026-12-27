#!/usr/bin/env python3
"""
NORN Tactical Overlay for God Eater 2: Rage Burst (Windows, 100% Passive / Zero Game Modification)
- Never reads game memory, never injects DLLs, never edits game files.
- Uses passive screen capture + Windows built-in WinRT OCR to detect the selected mission
  and show real-time Weakness Element, Damage Type, Weapon-Specific "WHERE TO HIT" parts,
  Breakable Bonds, and Blood Art recommendation for your equipped weapon.

Global Hotkeys (work while game is focused in Borderless Windowed / Windowed mode):
  F8  = Instant Screen OCR Scan
  F9  = Toggle Click-Through Mode (mouse passes through overlay into the game)
  F10 = Show / Hide Overlay
"""
import argparse
import ctypes
import ctypes.wintypes as wintypes
import json
import os
import queue
import subprocess
import sys
import tempfile
import threading
import time
from pathlib import Path
import tkinter as tk
from tkinter import ttk

from PIL import Image, ImageDraw, ImageEnhance, ImageGrab, ImageTk

OVERLAY_DIR = Path(__file__).resolve().parent
ROOT_DIR = OVERLAY_DIR.parent
DATA_DIR = ROOT_DIR / "src" / "data"
PUBLIC_DIR = ROOT_DIR / "public"
CONFIG_PATH = OVERLAY_DIR / "overlay_config.json"

sys.path.insert(0, str(OVERLAY_DIR))
from matcher import MissionMatcher, is_mission_confirm_screen
from tactical_advisor import BLADE_PROFILES, GUN_PROFILES, compute_overlay_briefing

# Enable Per-Monitor DPI awareness so GetWindowRect(), RegionSelector, and ImageGrab share exact 1:1 pixels
try:
    ctypes.windll.shcore.SetProcessDpiAwareness(2)
except Exception:
    try:
        ctypes.windll.user32.SetProcessDPIAware()
    except Exception:
        pass

# Win32 Constants for Click-Through + Global Hotkeys
GWL_EXSTYLE = -20
WS_EX_LAYERED = 0x00080000
WS_EX_TRANSPARENT = 0x00000020
WS_EX_TOOLWINDOW = 0x00000080

WM_HOTKEY = 0x0312
VK_F8 = 0x77
VK_F9 = 0x78
VK_F10 = 0x79

HOTKEY_SCAN = 1
HOTKEY_CLICKTHROUGH = 2
HOTKEY_TOGGLE_HIDE = 3

HWND_TOPMOST = -1
SWP_NOMOVE = 0x0002
SWP_NOSIZE = 0x0001
SWP_NOACTIVATE = 0x0010


def find_ge2rb_window_rect():
    """Read-only Win32 window geometry lookup for 'God Eater 2 Rage Burst' (works across all monitors)."""
    user32 = ctypes.windll.user32
    found_rect = []

    WNDENUMPROC = ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)

    def cb(hwnd, _lparam):
        if not user32.IsWindowVisible(hwnd):
            return True
        length = user32.GetWindowTextLengthW(hwnd)
        if length <= 0:
            return True
        buf = ctypes.create_unicode_buffer(length + 1)
        user32.GetWindowTextW(hwnd, buf, length + 1)
        title = buf.value.lower()
        if "god eater 2" in title and "norn" not in title and "database" not in title:
            rect = wintypes.RECT()
            if user32.GetWindowRect(hwnd, ctypes.byref(rect)):
                if (rect.right - rect.left) >= 400 and (rect.bottom - rect.top) >= 300:
                    found_rect.append((rect.left, rect.top, rect.right, rect.bottom))
                    return False
        return True

    try:
        user32.EnumWindows(WNDENUMPROC(cb), 0)
    except Exception:
        return None
    return found_rect[0] if found_rect else None

# Fenrir NORN Color Palette
C_BG = "#0B0F15"
C_PANEL = "#131A24"
C_CARD = "#0F151E"
C_BORDER = "#263347"
C_CRIMSON = "#E63946"
C_GOLD = "#F2B705"
C_TEXT = "#E8EEF8"
C_MUTED = "#8FA0B8"

ELEM_COLORS = {
    "Blaze": ("#FF5A26", "#3D1B12", "#FF9A78"),
    "Freeze": ("#38D4F5", "#102D38", "#8EEAFF"),
    "Spark": ("#FACC15", "#382E0C", "#FEF08A"),
    "Divine": ("#C084FC", "#2B1840", "#E9D5FF"),
    "None": ("#94A3B8", "#1E2633", "#CBD5E1"),
}

PHYS_COLORS = {
    "Slash": ("#FB7185", "#3A1721", "#FDA4AF"),
    "Sunder": ("#FB7185", "#3A1721", "#FDA4AF"),
    "Crush": ("#F59E0B", "#3A260C", "#FCD34D"),
    "Pierce": ("#34D399", "#103326", "#6EE7B7"),
}


class WinRTOcrClient:
    """Persistent background PowerShell WinRT OCR pipe (~7-50ms per scan)."""

    def __init__(self, script_path: Path):
        self.script_path = script_path
        self.proc = None
        self.lock = threading.Lock()
        self.ready = False

    def start(self) -> bool:
        with self.lock:
            if self.proc and self.proc.poll() is None and self.ready:
                return True
            try:
                creationflags = getattr(subprocess, "CREATE_NO_WINDOW", 0)
                self.proc = subprocess.Popen(
                    [
                        "powershell",
                        "-NoProfile",
                        "-ExecutionPolicy",
                        "Bypass",
                        "-File",
                        str(self.script_path),
                    ],
                    stdin=subprocess.PIPE,
                    stdout=subprocess.PIPE,
                    stderr=subprocess.PIPE,
                    text=True,
                    encoding="utf-8",
                    creationflags=creationflags,
                )
                line = self.proc.stdout.readline().strip()
                self.ready = line == "READY"
                return self.ready
            except Exception:
                self.ready = False
                return False

    def recognize_image(self, image_path: Path) -> list[str]:
        if not self.ready:
            if not self.start():
                return []
        with self.lock:
            if not self.proc or self.proc.poll() is not None:
                self.ready = False
                return []
            try:
                self.proc.stdin.write(str(image_path) + "\n")
                self.proc.stdin.flush()
                resp = self.proc.stdout.readline().strip()
                if resp.startswith("OK:"):
                    raw = resp[3:]
                    return [p.strip() for p in raw.split(" || ") if p.strip()]
            except Exception:
                self.ready = False
        return []

    def stop(self):
        with self.lock:
            if self.proc and self.proc.poll() is None:
                try:
                    self.proc.stdin.write("EXIT\n")
                    self.proc.stdin.flush()
                    self.proc.wait(timeout=2)
                except Exception:
                    try:
                        self.proc.kill()
                    except Exception:
                        pass
            self.proc = None
            self.ready = False


class HotkeyListener(threading.Thread):
    """Registers global F8 / F9 / F10 hotkeys via Win32 RegisterHotKey."""

    def __init__(self, event_queue: queue.Queue):
        super().__init__(daemon=True)
        self.event_queue = event_queue
        self._stop = threading.Event()
        self._thread_id = None

    def run(self):
        user32 = ctypes.windll.user32
        kernel32 = ctypes.windll.kernel32
        self._thread_id = kernel32.GetCurrentThreadId()

        user32.RegisterHotKey(None, HOTKEY_SCAN, 0, VK_F8)
        user32.RegisterHotKey(None, HOTKEY_CLICKTHROUGH, 0, VK_F9)
        user32.RegisterHotKey(None, HOTKEY_TOGGLE_HIDE, 0, VK_F10)

        msg = wintypes.MSG()
        while not self._stop.is_set():
            # Non-blocking poll every 60ms so shutdown is instantaneous
            if user32.PeekMessageW(ctypes.byref(msg), None, 0, 0, 1):
                if msg.message == WM_HOTKEY:
                    self.event_queue.put(int(msg.wParam))
            else:
                time.sleep(0.06)

        user32.UnregisterHotKey(None, HOTKEY_SCAN)
        user32.UnregisterHotKey(None, HOTKEY_CLICKTHROUGH)
        user32.UnregisterHotKey(None, HOTKEY_TOGGLE_HIDE)

    def stop(self):
        self._stop.set()


class RegionSelector(tk.Toplevel):
    """Translucent fullscreen rubber-band selector to calibrate GE2RB's Mission Title OCR box."""

    def __init__(self, master, on_selected):
        super().__init__(master)
        self.on_selected = on_selected
        self.attributes("-fullscreen", True)
        self.attributes("-topmost", True)
        self.attributes("-alpha", 0.32)
        self.configure(bg="#05080D")
        self.overrideredirect(True)

        self.canvas = tk.Canvas(self, bg="#05080D", highlightthickness=0, cursor="crosshair")
        self.canvas.pack(fill="both", expand=True)

        sw = self.winfo_screenwidth()
        self.canvas.create_text(
            sw // 2,
            60,
            text="DRAG OVER THE GE2RB MISSION TITLE AREA  ·  RIGHT-CLICK OR ESC TO CANCEL",
            fill="#F2B705",
            font=("Segoe UI", 14, "bold"),
        )

        self.start_x = 0
        self.start_y = 0
        self.rect_id = None

        self.canvas.bind("<ButtonPress-1>", self._on_down)
        self.canvas.bind("<B1-Motion>", self._on_drag)
        self.canvas.bind("<ButtonRelease-1>", self._on_up)
        self.canvas.bind("<Button-3>", lambda _e: self.destroy())
        self.bind("<Escape>", lambda _e: self.destroy())
        self.focus_force()

    def _on_down(self, event):
        self.start_x, self.start_y = event.x_root, event.y_root
        if self.rect_id:
            self.canvas.delete(self.rect_id)
        self.rect_id = self.canvas.create_rectangle(
            event.x, event.y, event.x, event.y, outline="#E63946", width=3, fill="#E63946", stipple="gray25"
        )

    def _on_drag(self, event):
        if self.rect_id:
            self.canvas.coords(
                self.rect_id,
                self.start_x - self.winfo_rootx(),
                self.start_y - self.winfo_rooty(),
                event.x,
                event.y,
            )

    def _on_up(self, event):
        x1, y1 = min(self.start_x, event.x_root), min(self.start_y, event.y_root)
        x2, y2 = max(self.start_x, event.x_root), max(self.start_y, event.y_root)
        self.destroy()
        if (x2 - x1) >= 40 and (y2 - y1) >= 20:
            self.on_selected([int(x1), int(y1), int(x2), int(y2)])


class NornOverlayApp:
    def __init__(self, initial_mission_query: str = ""):
        # Load local GE2RB datasets (shared directly with the web app!)
        self.missions = json.loads((DATA_DIR / "missions.json").read_text(encoding="utf-8"))
        self.aragami = json.loads((DATA_DIR / "aragami.json").read_text(encoding="utf-8"))
        self.blood_arts = json.loads((DATA_DIR / "bloodArts.json").read_text(encoding="utf-8"))
        self.aragami_by_id = {a["id"]: a for a in self.aragami}
        self.blood_arts_by_id = {b["id"]: b for b in self.blood_arts}
        self.matcher = MissionMatcher(self.missions, self.aragami)

        self.config = self._load_config()
        self.click_through = False
        self.is_hidden = False
        self.compact_mode = False
        self.auto_watch = False
        self.scanning = False
        self.current_mission = None
        self.current_targets = []
        self.current_title = "Waiting for Mission Scan (Press F8)"
        self.current_subtitle = "Select a mission in GE2RB (Borderless Windowed) and press F8, or pick manually below."
        self.last_ocr_raw = ""
        self._banner_tk = None
        self._drag_offset = (0, 0)
        self._scan_seq = 0
        self._tmp_dir = Path(tempfile.gettempdir())

        self.ocr = WinRTOcrClient(OVERLAY_DIR / "ocr_worker.ps1")
        self.hotkey_queue: queue.Queue = queue.Queue()
        self.hotkey_thread = HotkeyListener(self.hotkey_queue)

        # Build Tkinter Frameless Always-On-Top Window
        self.root = tk.Tk()
        self.root.title("NORN Tactical Overlay — GE2:RB")
        self.root.configure(bg=C_BG)
        self.root.overrideredirect(True)
        self.root.attributes("-topmost", True)
        self.root.attributes("-alpha", self.config["opacity"])

        # Position neatly on bottom-right of the GE2RB window so top Mission Title & left HUD stay unobstructed
        game_rect = find_ge2rb_window_rect()
        if game_rect:
            gl, gt, gr, gb = game_rect
            x = max(gl + 16, gr - 470)
            y = max(gt + 125, gb - 685)
        else:
            x, y = self.config["x"], self.config["y"]
        self.root.geometry(f"455x670+{x}+{y}")

        self.blade_var = tk.StringVar(value=self.config["blade"])
        self.gun_var = tk.StringVar(value=self.config["gun"])
        self.state_var = tk.StringVar(value="Normal")
        self.opacity_var = tk.DoubleVar(value=self.config["opacity"])
        self.search_var = tk.StringVar(value="")

        self._style_ttk()
        self._build_ui()

        # Select initial showcase mission so HUD looks alive immediately
        default_query = initial_mission_query or "Black Forest"
        found = next((m for m in self.missions if default_query.lower() in m["name"].lower()), self.missions[6])
        self.set_mission(found, source_label="Loaded — Press F8 in-game to auto-detect")

        # Start OCR worker & global hotkeys cleanly in background
        threading.Thread(target=self.ocr.start, daemon=True).start()
        self.hotkey_thread.start()
        self.root.after(120, self._poll_hotkeys)
        self.root.after(1800, self._auto_watch_tick)
        self.root.after(1500, self._keep_topmost_tick)

    def _load_config(self) -> dict:
        defaults = {
            "x": 36,
            "y": 36,
            "opacity": 0.92,
            "blade": "Short Blade",
            "gun": "Sniper",
            "scan_region": None,
        }
        if CONFIG_PATH.exists():
            try:
                loaded = json.loads(CONFIG_PATH.read_text(encoding="utf-8"))
                defaults.update({k: v for k, v in loaded.items() if k in defaults})
            except Exception:
                pass
        return defaults

    def _save_config(self):
        try:
            self.config["x"] = self.root.winfo_x()
            self.config["y"] = self.root.winfo_y()
            self.config["opacity"] = round(float(self.opacity_var.get()), 2)
            self.config["blade"] = self.blade_var.get()
            self.config["gun"] = self.gun_var.get()
            CONFIG_PATH.write_text(json.dumps(self.config, indent=2), encoding="utf-8")
        except Exception:
            pass

    def _style_ttk(self):
        style = ttk.Style(self.root)
        try:
            style.theme_use("clam")
        except Exception:
            pass
        style.configure(
            "Norn.TCombobox",
            fieldbackground="#0E1520",
            background="#1A2434",
            foreground="#E8EEF8",
            arrowcolor="#F2B705",
            bordercolor=C_BORDER,
            lightcolor=C_BORDER,
            darkcolor=C_BORDER,
        )
        style.map(
            "Norn.TCombobox",
            fieldbackground=[("readonly", "#0E1520")],
            foreground=[("readonly", "#E8EEF8")],
        )
        style.configure(
            "Norn.Vertical.TScrollbar",
            troughcolor="#0B0F15",
            background="#263347",
            bordercolor="#0B0F15",
            arrowcolor="#8FA0B8",
            relief="flat",
        )
        style.map(
            "Norn.Vertical.TScrollbar",
            background=[("active", "#3D5170")],
        )

    def _build_ui(self):
        # Outer border container
        self.outer = tk.Frame(self.root, bg=C_BORDER, padx=1, pady=1)
        self.outer.pack(fill="both", expand=True)

        self.shell = tk.Frame(self.outer, bg=C_BG)
        self.shell.pack(fill="both", expand=True)

        # Crimson Fenrir accent line
        tk.Frame(self.shell, bg=C_CRIMSON, height=3).pack(fill="x")

        # 1. Draggable Title Bar
        title_bar = tk.Frame(self.shell, bg="#101722", padx=10, pady=6)
        title_bar.pack(fill="x")
        title_bar.bind("<ButtonPress-1>", self._start_drag)
        title_bar.bind("<B1-Motion>", self._on_drag)
        title_bar.bind("<ButtonRelease-1>", lambda _e: self._save_config())

        lbl_brand = tk.Label(
            title_bar,
            text="NORN HUD // GE2:RB",
            bg="#101722",
            fg="#FFFFFF",
            font=("Bahnschrift", 11, "bold"),
        )
        lbl_brand.pack(side="left")
        lbl_brand.bind("<ButtonPress-1>", self._start_drag)
        lbl_brand.bind("<B1-Motion>", self._on_drag)

        # Top-right compact window actions
        btn_close = tk.Button(
            title_bar,
            text="×",
            command=self.close,
            bg="#1E2736",
            fg="#FDA4AF",
            activebackground=C_CRIMSON,
            activeforeground="white",
            bd=0,
            padx=6,
            font=("Segoe UI", 10, "bold"),
            cursor="hand2",
        )
        btn_close.pack(side="right", padx=(4, 0))

        self.btn_mini = tk.Button(
            title_bar,
            text="Mini",
            command=self.toggle_compact,
            bg="#1A2434",
            fg="#CBD5E1",
            activebackground="#26344B",
            activeforeground="white",
            bd=0,
            padx=7,
            pady=1,
            font=("Segoe UI", 8, "bold"),
            cursor="hand2",
        )
        self.btn_mini.pack(side="right", padx=2)

        self.btn_lock = tk.Button(
            title_bar,
            text="Lock (F9)",
            command=self.toggle_click_through,
            bg="#1A2434",
            fg="#FCD34D",
            activebackground="#3B2E10",
            activeforeground="#FEF08A",
            bd=0,
            padx=7,
            pady=1,
            font=("Segoe UI", 8, "bold"),
            cursor="hand2",
        )
        self.btn_lock.pack(side="right", padx=2)

        # 2. Control Strip (hidden in Mini mode)
        self.controls_frame = tk.Frame(self.shell, bg=C_PANEL, padx=10, pady=7)
        self.controls_frame.pack(fill="x")

        # Row A: OCR Scan actions
        row_scan = tk.Frame(self.controls_frame, bg=C_PANEL)
        row_scan.pack(fill="x", pady=(0, 6))

        self.btn_scan = tk.Button(
            row_scan,
            text="Scan Mission (F8)",
            command=self.trigger_scan,
            bg=C_CRIMSON,
            fg="white",
            activebackground="#C92A37",
            activeforeground="white",
            bd=0,
            padx=10,
            pady=4,
            font=("Segoe UI", 8, "bold"),
            cursor="hand2",
        )
        self.btn_scan.pack(side="left")

        self.btn_auto = tk.Button(
            row_scan,
            text="Auto (Accept): OFF",
            command=self.toggle_auto_watch,
            bg="#1A2434",
            fg="#CBD5E1",
            activebackground="#233247",
            activeforeground="white",
            bd=0,
            padx=8,
            pady=4,
            font=("Segoe UI", 8, "bold"),
            cursor="hand2",
        )
        self.btn_auto.pack(side="left", padx=(6, 0))

        self.btn_area = tk.Button(
            row_scan,
            text="Area: Custom" if self.config.get("scan_region") else "Set Scan Area",
            command=self.open_region_picker,
            bg="#1A2434",
            fg="#7DD3FC",
            activebackground="#233247",
            activeforeground="white",
            bd=0,
            padx=8,
            pady=4,
            font=("Segoe UI", 8, "bold"),
            cursor="hand2",
        )
        self.btn_area.pack(side="left", padx=(6, 0))

        if self.config.get("scan_region"):
            self._add_clear_region_btn(row_scan)
        self._row_scan = row_scan

        # Row B: Equipped Blade + Gun + Hitzone State
        row_gear = tk.Frame(self.controls_frame, bg=C_PANEL)
        row_gear.pack(fill="x", pady=(0, 6))

        tk.Label(row_gear, text="Blade:", bg=C_PANEL, fg=C_MUTED, font=("Segoe UI", 8, "bold")).pack(side="left")
        cb_blade = ttk.Combobox(
            row_gear,
            textvariable=self.blade_var,
            values=list(BLADE_PROFILES.keys()),
            state="readonly",
            width=13,
            style="Norn.TCombobox",
            font=("Segoe UI", 8),
        )
        cb_blade.pack(side="left", padx=(4, 8))
        cb_blade.bind("<<ComboboxSelected>>", self._on_gear_changed)

        tk.Label(row_gear, text="Gun:", bg=C_PANEL, fg=C_MUTED, font=("Segoe UI", 8, "bold")).pack(side="left")
        cb_gun = ttk.Combobox(
            row_gear,
            textvariable=self.gun_var,
            values=list(GUN_PROFILES.keys()),
            state="readonly",
            width=8,
            style="Norn.TCombobox",
            font=("Segoe UI", 8),
        )
        cb_gun.pack(side="left", padx=(4, 8))
        cb_gun.bind("<<ComboboxSelected>>", self._on_gear_changed)

        cb_state = ttk.Combobox(
            row_gear,
            textvariable=self.state_var,
            values=["Normal", "Unbound", "Enraged"],
            state="readonly",
            width=8,
            style="Norn.TCombobox",
            font=("Segoe UI", 8),
        )
        cb_state.pack(side="right")
        cb_state.bind("<<ComboboxSelected>>", self._on_gear_changed)

        # Row C: Manual Mission Search + Opacity
        row_search = tk.Frame(self.controls_frame, bg=C_PANEL)
        row_search.pack(fill="x")

        tk.Label(row_search, text="Manual:", bg=C_PANEL, fg=C_MUTED, font=("Segoe UI", 8, "bold")).pack(side="left")
        self.entry_search = tk.Entry(
            row_search,
            textvariable=self.search_var,
            bg="#0D131C",
            fg="#FFFFFF",
            insertbackground="#F2B705",
            bd=1,
            relief="solid",
            highlightthickness=0,
            font=("Segoe UI", 8),
        )
        self.entry_search.pack(side="left", fill="x", expand=True, padx=(5, 8))
        self.entry_search.bind("<KeyRelease>", self._on_manual_search)
        self.entry_search.bind("<Return>", self._on_manual_enter)

        tk.Label(row_search, text="Alpha", bg=C_PANEL, fg=C_MUTED, font=("Segoe UI", 7)).pack(side="left")
        scale_alpha = tk.Scale(
            row_search,
            from_=0.45,
            to=0.98,
            resolution=0.03,
            orient="horizontal",
            variable=self.opacity_var,
            command=self._on_opacity_change,
            showvalue=False,
            length=60,
            bg=C_PANEL,
            fg=C_GOLD,
            activebackground=C_GOLD,
            troughcolor="#1C2636",
            highlightthickness=0,
            bd=0,
            sliderlength=12,
        )
        scale_alpha.pack(side="left", padx=(3, 0))

        # Manual search results dropdown frame (hidden unless typing)
        self.dropdown_frame = tk.Frame(self.shell, bg="#172130", padx=8, pady=4)

        # 3. Live Status / Hotkey Banner
        self.status_bar = tk.Label(
            self.shell,
            text="Ready · F8 Scan · F9 Click-Through · F10 Hide",
            bg="#0E141E",
            fg="#94A3B8",
            anchor="w",
            padx=10,
            pady=3,
            font=("Consolas", 8),
        )
        self.status_bar.pack(fill="x")

        # 4. Scrollable Tactical Briefing Content Area
        body_wrap = tk.Frame(self.shell, bg=C_BG)
        body_wrap.pack(fill="both", expand=True)

        self.canvas = tk.Canvas(body_wrap, bg=C_BG, highlightthickness=0)
        self.scrollbar = ttk.Scrollbar(
            body_wrap, orient="vertical", command=self.canvas.yview, style="Norn.Vertical.TScrollbar"
        )
        self.content = tk.Frame(self.canvas, bg=C_BG, padx=10, pady=8)

        self.content_win = self.canvas.create_window((0, 0), window=self.content, anchor="nw")
        self.canvas.configure(yscrollcommand=self.scrollbar.set)

        self.canvas.pack(side="left", fill="both", expand=True)
        self.scrollbar.pack(side="right", fill="y")

        self.content.bind("<Configure>", lambda _e: self.canvas.configure(scrollregion=self.canvas.bbox("all")))
        self.canvas.bind("<Configure>", lambda e: self.canvas.itemconfig(self.content_win, width=e.width))
        self.canvas.bind_all("<MouseWheel>", self._on_mousewheel)

    def _add_clear_region_btn(self, parent):
        if hasattr(self, "btn_clear_area") and self.btn_clear_area.winfo_exists():
            return
        self.btn_clear_area = tk.Button(
            parent,
            text="Full",
            command=self.clear_region,
            bg="#1E293B",
            fg="#94A3B8",
            bd=0,
            padx=6,
            pady=4,
            font=("Segoe UI", 8),
            cursor="hand2",
        )
        self.btn_clear_area.pack(side="left", padx=(4, 0))

    def _on_mousewheel(self, event):
        try:
            self.canvas.yview_scroll(int(-1 * (event.delta / 120)), "units")
        except Exception:
            pass

    def _start_drag(self, event):
        if self.click_through:
            return
        self._drag_offset = (event.x_root - self.root.winfo_x(), event.y_root - self.root.winfo_y())

    def _on_drag(self, event):
        if self.click_through:
            return
        nx = event.x_root - self._drag_offset[0]
        ny = event.y_root - self._drag_offset[1]
        self.root.geometry(f"+{nx}+{ny}")

    def _on_opacity_change(self, _val):
        self.root.attributes("-alpha", float(self.opacity_var.get()))
        self._save_config()

    def _on_gear_changed(self, _event=None):
        self._save_config()
        self._render_briefing()

    def _on_manual_search(self, _event=None):
        q = self.search_var.get().strip().lower()
        for w in self.dropdown_frame.winfo_children():
            w.destroy()
        if len(q) < 2:
            self.dropdown_frame.pack_forget()
            return
        hits = []
        for m in self.missions:
            if q in m["name"].lower() or any(
                q in self.aragami_by_id.get(tid, {}).get("name", "").lower() for tid in m.get("targetIds", [])
            ):
                hits.append(m)
                if len(hits) >= 6:
                    break
        if not hits:
            self.dropdown_frame.pack_forget()
            return

        self.dropdown_frame.pack(fill="x", before=self.status_bar)
        for m in hits:
            rk = f"R{m['rank']:02d}" if m.get("rank") else "R--"
            txt = f"[{rk} {m['category']}] {m['name']}  —  {m.get('field', '')}"
            b = tk.Button(
                self.dropdown_frame,
                text=txt,
                anchor="w",
                bg="#101824",
                fg="#E2E8F0",
                activebackground="#E63946",
                activeforeground="white",
                bd=0,
                padx=8,
                pady=3,
                font=("Segoe UI", 8),
                cursor="hand2",
                command=lambda mission=m: self._pick_manual_mission(mission),
            )
            b.pack(fill="x", pady=1)

    def _on_manual_enter(self, _event=None):
        q = self.search_var.get().strip().lower()
        if len(q) < 2:
            return
        hit = next((m for m in self.missions if q in m["name"].lower()), None)
        if hit:
            self._pick_manual_mission(hit)

    def _pick_manual_mission(self, mission: dict):
        self.search_var.set("")
        self.dropdown_frame.pack_forget()
        self.set_mission(mission, source_label="Manual selection")

    def open_region_picker(self):
        self.root.withdraw()

        def on_done(bbox):
            self.config["scan_region"] = bbox
            self._save_config()
            self.btn_area.configure(text="Area: Custom")
            self._add_clear_region_btn(self._row_scan)
            self.root.deiconify()
            self.status_bar.configure(
                text=f"Scan Area calibrated ({bbox[2]-bbox[0]}x{bbox[3]-bbox[1]}px) · Press F8 to scan",
                fg="#6EE7B7",
            )
            self.trigger_scan()

        sel = RegionSelector(self.root, on_done)
        sel.bind("<Destroy>", lambda _e: self.root.deiconify())

    def clear_region(self):
        self.config["scan_region"] = None
        self._save_config()
        self.btn_area.configure(text="Set Scan Area")
        if hasattr(self, "btn_clear_area") and self.btn_clear_area.winfo_exists():
            self.btn_clear_area.destroy()
        self.status_bar.configure(text="Scan Area reset to Full Screen (overlay auto-masked)", fg="#94A3B8")

    def toggle_auto_watch(self):
        self.auto_watch = not self.auto_watch
        if self.auto_watch:
            self.btn_auto.configure(text="Auto (Accept): ON", bg="#14532D", fg="#86EFAC")
            self.status_bar.configure(
                text="Auto ON — updates only on Mission Accept screen (ignores list scrolling)",
                fg="#86EFAC",
            )
            self.trigger_scan(silent_no_match=True)
        else:
            self.btn_auto.configure(text="Auto (Accept): OFF", bg="#1A2434", fg="#CBD5E1")
            self.status_bar.configure(text="Auto OFF · Press F8 on Mission Confirm or List to scan", fg="#94A3B8")

    def toggle_compact(self):
        self.compact_mode = not self.compact_mode
        if self.compact_mode:
            self.controls_frame.pack_forget()
            self.dropdown_frame.pack_forget()
            self.btn_mini.configure(text="Full", bg=C_CRIMSON, fg="white")
            self.root.geometry(f"370x340+{self.root.winfo_x()}+{self.root.winfo_y()}")
        else:
            self.controls_frame.pack(fill="x", before=self.status_bar)
            self.btn_mini.configure(text="Mini", bg="#1A2434", fg="#CBD5E1")
            self.root.geometry(f"455x670+{self.root.winfo_x()}+{self.root.winfo_y()}")
        self._render_briefing()

    def toggle_click_through(self):
        self.click_through = not self.click_through
        try:
            hwnd = ctypes.windll.user32.GetParent(self.root.winfo_id())
            if not hwnd:
                hwnd = self.root.winfo_id()
            style = ctypes.windll.user32.GetWindowLongW(hwnd, GWL_EXSTYLE)
            if self.click_through:
                ctypes.windll.user32.SetWindowLongW(
                    hwnd, GWL_EXSTYLE, style | WS_EX_LAYERED | WS_EX_TRANSPARENT
                )
                self.btn_lock.configure(text="LOCKED (F9)", bg="#7C2D12", fg="#FED7AA")
                self.status_bar.configure(
                    text="CLICK-THROUGH LOCKED (mouse passes into game) · Press F9 to unlock",
                    fg="#FCD34D",
                )
            else:
                ctypes.windll.user32.SetWindowLongW(
                    hwnd, GWL_EXSTYLE, (style | WS_EX_LAYERED) & ~WS_EX_TRANSPARENT
                )
                self.btn_lock.configure(text="Lock (F9)", bg="#1A2434", fg="#FCD34D")
                self.status_bar.configure(text="Overlay unlocked · F8 Scan | F9 Lock | F10 Hide", fg="#94A3B8")
        except Exception as e:
            self.status_bar.configure(text=f"Click-through unavailable: {e}", fg="#FDA4AF")

    def toggle_hide(self):
        self.is_hidden = not self.is_hidden
        if self.is_hidden:
            self.root.withdraw()
        else:
            self.root.deiconify()
            self.root.attributes("-topmost", True)

    def _poll_hotkeys(self):
        try:
            while True:
                hk = self.hotkey_queue.get_nowait()
                if hk == HOTKEY_SCAN:
                    if self.is_hidden:
                        self.toggle_hide()
                    self.trigger_scan()
                elif hk == HOTKEY_CLICKTHROUGH:
                    self.toggle_click_through()
                elif hk == HOTKEY_TOGGLE_HIDE:
                    self.toggle_hide()
        except queue.Empty:
            pass
        self.root.after(100, self._poll_hotkeys)

    def _keep_topmost_tick(self):
        if not self.is_hidden:
            try:
                hwnd = ctypes.windll.user32.GetParent(self.root.winfo_id()) or self.root.winfo_id()
                ctypes.windll.user32.SetWindowPos(
                    hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE
                )
            except Exception:
                pass
        self.root.after(1500, self._keep_topmost_tick)

    def _auto_watch_tick(self):
        if self.auto_watch and not self.scanning and not self.is_hidden:
            self.trigger_scan(silent_no_match=True)
        self.root.after(1800, self._auto_watch_tick)

    def trigger_scan(self, silent_no_match: bool = False):
        if self.scanning:
            return
        self.scanning = True
        if not silent_no_match:
            self.status_bar.configure(text="Scanning GE2RB screen (WinRT OCR)...", fg="#7DD3FC")

        scan_region = self.config.get("scan_region")
        saved_alpha = float(self.opacity_var.get())

        # Capture unobstructed game screenshot right on the UI thread (35ms invisible snap on manual F8,
        # or always if overlay overlaps scan area) so our HUD NEVER blocks the mission title or reads itself!
        overlay_box = (
            self.root.winfo_x(),
            self.root.winfo_y(),
            self.root.winfo_x() + self.root.winfo_width(),
            self.root.winfo_y() + self.root.winfo_height(),
        )
        grect = find_ge2rb_window_rect()
        target_bbox = tuple(scan_region) if scan_region else grect

        need_blink_hide = not silent_no_match
        if silent_no_match and target_bbox:
            # In Auto-Watch mode, only mask if overlay doesn't cover the custom scan box
            ox1, oy1, ox2, oy2 = overlay_box
            tx1, ty1, tx2, ty2 = target_bbox
            overlaps = not (ox2 < tx1 or ox1 > tx2 or oy2 < ty1 or oy1 > ty2)
            need_blink_hide = False if scan_region and not overlaps else False

        try:
            if need_blink_hide:
                self.root.attributes("-alpha", 0.0)
                self.root.update()
                time.sleep(0.04)

            if target_bbox:
                shot = ImageGrab.grab(bbox=target_bbox, all_screens=True)
            else:
                shot = ImageGrab.grab(all_screens=True)

            if need_blink_hide:
                self.root.attributes("-alpha", saved_alpha)
                self.root.update()
            elif not scan_region:
                # Auto-Watch full-window mode: mask out our own overlay box without flickering
                base_x = target_bbox[0] if target_bbox else 0
                base_y = target_bbox[1] if target_bbox else 0
                rel_box = (
                    overlay_box[0] - base_x,
                    overlay_box[1] - base_y,
                    overlay_box[2] - base_x,
                    overlay_box[3] - base_y,
                )
                ImageDraw.Draw(shot).rectangle(rel_box, fill=(0, 0, 0))
        except Exception as exc:
            if need_blink_hide:
                self.root.attributes("-alpha", saved_alpha)
            self.scanning = False
            if not silent_no_match:
                self.status_bar.configure(text=f"Capture error: {exc}", fg="#FCA5A5")
            return

        def worker(captured_img: Image.Image):
            t0 = time.perf_counter()
            match = None
            lines = []
            try:
                self._scan_seq = (self._scan_seq + 1) % 4
                scan_full_path = self._tmp_dir / f"norn_overlay_full_{self._scan_seq}.png"
                scan_right_path = self._tmp_dir / f"norn_overlay_right_{self._scan_seq}.png"
                img = captured_img
                if scan_region:
                    # User-calibrated custom scan region: OCR directly
                    if img.width < 900:
                        img = img.resize((img.width * 2, img.height * 2), Image.Resampling.LANCZOS)
                    img = ImageEnhance.Contrast(img).enhance(1.3)
                    img.save(scan_full_path, format="PNG")
                    lines = self.ocr.recognize_image(scan_full_path)
                    match = self.matcher.match_ocr_text(
                        lines,
                        context_lines=lines,
                        min_confidence=86 if silent_no_match else 82,
                        allow_aragami_fallback=not silent_no_match,
                    )
                else:
                    # Full GE2RB window scan:
                    # 1) OCR full window to detect screen type (Confirm screen vs Select list) + Rank/Field context
                    full_img = ImageEnhance.Contrast(img).enhance(1.25)
                    full_img.save(scan_full_path, format="PNG")
                    full_lines = self.ocr.recognize_image(scan_full_path)
                    lines = full_lines

                    on_confirm = is_mission_confirm_screen(full_lines)

                    # In Auto-Watch mode, ONLY auto-update on the Mission Accept / Confirm screen
                    # (never hijack or jump randomly while scrolling through the Mission Select list!)
                    if silent_no_match and not on_confirm:
                        match = None
                    else:
                        # Crop ONLY the right-hand Mission Title / Briefing area (x >= 40%)
                        # so the 8 unselected mission names on the left list NEVER cause false matches!
                        w, h = img.size
                        right_crop = img.crop((int(w * 0.40), 0, w, int(h * 0.85)))
                        if right_crop.width < 900:
                            right_crop = right_crop.resize(
                                (right_crop.width * 2, right_crop.height * 2), Image.Resampling.LANCZOS
                            )
                        right_crop = ImageEnhance.Contrast(right_crop).enhance(1.3)
                        right_crop.save(scan_right_path, format="PNG")
                        right_lines = self.ocr.recognize_image(scan_right_path)

                        match = self.matcher.match_ocr_text(
                            right_lines or full_lines,
                            context_lines=full_lines,
                            min_confidence=88 if silent_no_match else 82,
                            allow_aragami_fallback=not silent_no_match,
                        )
            except Exception as exc:
                lines = [f"ERR: {exc}"]
            dt_ms = int((time.perf_counter() - t0) * 1000)
            self.root.after(0, lambda: self._on_scan_complete(match, lines, dt_ms, silent_no_match))

        threading.Thread(target=worker, args=(shot,), daemon=True).start()

    def _on_scan_complete(self, match, lines, dt_ms: int, silent_no_match: bool):
        self.scanning = False
        if match and match["kind"] == "mission":
            m = match["mission"]
            if not self.current_mission or self.current_mission["id"] != m["id"] or not silent_no_match:
                self.set_mission(m, source_label=f"OCR Match {match['confidence']}% ({dt_ms}ms)")
        elif match and match["kind"] == "aragami":
            ars = match["aragami"]
            self.set_direct_aragami(ars, source_label=f"OCR Enemy Detected ({dt_ms}ms)")
        elif not silent_no_match:
            preview = " | ".join(lines[:2])[:55] if lines else "no readable text"
            self.status_bar.configure(
                text=f"No GE2RB mission matched ({dt_ms}ms) · saw: {preview}",
                fg="#FCA5A5",
            )

    def set_mission(self, mission: dict, source_label: str = ""):
        self.current_mission = mission
        self.current_targets = [
            self.aragami_by_id[tid] for tid in mission.get("targetIds", []) if tid in self.aragami_by_id
        ]
        rk = f"R{mission['rank']:02d}" if mission.get("rank") else ""
        num = f"{mission['number']}. " if mission.get("number") else ""
        self.current_title = f"{num}{mission['name']}"
        surv = f" · {len(mission.get('phases', []))}P Survival" if mission.get("isSurvival") else ""
        self.current_subtitle = f"{rk} {mission['category']}{surv}  ·  {mission.get('field', '')}"
        if source_label:
            self.status_bar.configure(text=f"{source_label} · F8 Scan · F9 Lock · F10 Hide", fg="#6EE7B7")
        self._render_briefing()

    def set_direct_aragami(self, aragami_list: list[dict], source_label: str = ""):
        self.current_mission = None
        self.current_targets = aragami_list
        self.current_title = " + ".join(a["name"] for a in aragami_list)
        self.current_subtitle = "Direct Enemy Detection (Mid-Hunt / Terminal)"
        if source_label:
            self.status_bar.configure(text=f"{source_label} · F8 Scan | F9 Lock | F10 Hide", fg="#FCD34D")
        self._render_briefing()

    def _make_pill(self, parent, text: str, fg: str, bg: str, border: str = ""):
        frame = tk.Frame(parent, bg=border or bg, padx=1, pady=1)
        frame.pack(side="left", padx=(0, 4), pady=1)
        tk.Label(
            frame,
            text=text,
            bg=bg,
            fg=fg,
            padx=6,
            pady=1,
            font=("Consolas", 8, "bold"),
        ).pack()

    def _load_flagship_banner_tk(self, aragami: dict):
        # Prefer local Bandai Namco face banner -> local full portrait
        rel_candidates = [aragami.get("bannerImage", ""), aragami.get("image", "")]
        for rel in rel_candidates:
            if not rel:
                continue
            p = PUBLIC_DIR / rel.lstrip("./").replace("/", os.sep)
            if p.exists():
                try:
                    im = Image.open(p).convert("RGB")
                    # Center-crop cleanly to wide 390x66 cut-in strip
                    target_w, target_h = (340, 56) if self.compact_mode else (396, 68)
                    ratio = max(target_w / im.width, target_h / im.height)
                    nw, nh = int(im.width * ratio), int(im.height * ratio)
                    im = im.resize((nw, nh), Image.Resampling.LANCZOS)
                    left = (nw - target_w) // 2
                    top = (nh - target_h) // 2
                    im = im.crop((left, top, left + target_w, top + target_h))
                    # Darken bottom edge slightly for name legibility
                    overlay = Image.new("RGBA", im.size, (0, 0, 0, 0))
                    d = ImageDraw.Draw(overlay)
                    for yy in range(target_h // 2, target_h):
                        alpha = int(190 * ((yy - target_h // 2) / (target_h / 2)))
                        d.line([(0, yy), (target_w, yy)], fill=(10, 14, 20, alpha))
                    im = Image.alpha_composite(im.convert("RGBA"), overlay).convert("RGB")
                    return ImageTk.PhotoImage(im)
                except Exception:
                    pass
        return None

    def _render_briefing(self):
        for w in self.content.winfo_children():
            w.destroy()

        blade = self.blade_var.get()
        gun = self.gun_var.get()
        state_mode = self.state_var.get()
        is_surv = bool(self.current_mission and self.current_mission.get("isSurvival"))

        # Mission / Enemy Title Header Card
        hdr = tk.Frame(self.content, bg=C_PANEL, padx=10, pady=8, highlightbackground=C_BORDER, highlightthickness=1)
        hdr.pack(fill="x", pady=(0, 8))

        tk.Label(
            hdr,
            text=self.current_title,
            bg=C_PANEL,
            fg="#FFFFFF",
            font=("Bahnschrift", 13, "bold"),
            anchor="w",
            justify="left",
        ).pack(fill="x")
        tk.Label(
            hdr,
            text=self.current_subtitle,
            bg=C_PANEL,
            fg="#7DD3FC",
            font=("Segoe UI", 8, "bold"),
            anchor="w",
        ).pack(fill="x", pady=(1, 0))

        if not self.current_targets:
            tk.Label(
                self.content,
                text="Training / no Aragami dossier linked for this mission.",
                bg=C_BG,
                fg=C_MUTED,
                font=("Segoe UI", 9),
            ).pack(pady=12)
            return

        brief = compute_overlay_briefing(
            self.current_targets,
            blade,
            gun,
            self.blood_arts_by_id,
            is_survival=is_surv,
            state_mode=state_mode,
        )

        # Flagship ENEMY Cut-in Banner (local offline asset!)
        flagship = brief["flagship"]
        if flagship:
            self._banner_tk = self._load_flagship_banner_tk(flagship)
            if self._banner_tk:
                bf = tk.Frame(hdr, bg=C_GOLD, padx=1, pady=1)
                bf.pack(fill="x", pady=(6, 0))
                lbl_img = tk.Label(bf, image=self._banner_tk, bg="#080C12", bd=0)
                lbl_img.pack(fill="x")

        # Quick Tactical Summary Box: Weak Element + Defend + Damage + Blood Art for YOUR Blade
        summary = tk.Frame(self.content, bg=C_PANEL, padx=10, pady=8, highlightbackground="#E63946", highlightthickness=1)
        summary.pack(fill="x", pady=(0, 8))

        # Row 1: Weapon Element
        r1 = tk.Frame(summary, bg=C_PANEL)
        r1.pack(fill="x", pady=(0, 4))
        tk.Label(r1, text="WEAK TO:", bg=C_PANEL, fg="#6EE7B7", width=9, anchor="w", font=("Consolas", 8, "bold")).pack(
            side="left"
        )
        if brief["bestElements"]:
            for rec in brief["bestElements"]:
                el = rec["element"]
                c_bor, c_bg, c_fg = ELEM_COLORS[el]
                tag = f"{el.upper()} {rec['weak']}/{len(self.current_targets)}"
                if rec["resist"] > 0:
                    tag += f" (-{rec['resist']})"
                self._make_pill(r1, tag, c_fg, c_bg, c_bor)
        else:
            tk.Label(r1, text="Non-Elemental", bg=C_PANEL, fg=C_MUTED, font=("Segoe UI", 8)).pack(side="left")

        # Row 2: Defend Against
        r2 = tk.Frame(summary, bg=C_PANEL)
        r2.pack(fill="x", pady=(0, 4))
        tk.Label(r2, text="DEFEND:", bg=C_PANEL, fg="#FDA4AF", width=9, anchor="w", font=("Consolas", 8, "bold")).pack(
            side="left"
        )
        if brief["incoming"]:
            for inc in brief["incoming"]:
                el = inc["element"]
                c_bor, c_bg, c_fg = ELEM_COLORS[el]
                self._make_pill(r2, el.upper(), c_fg, c_bg, c_bor)
        else:
            tk.Label(r2, text="Physical only", bg=C_PANEL, fg=C_MUTED, font=("Segoe UI", 8)).pack(side="left")

        # Row 3: Recommended Damage Types
        r3 = tk.Frame(summary, bg=C_PANEL)
        r3.pack(fill="x", pady=(0, 5))
        tk.Label(r3, text="DAMAGE:", bg=C_PANEL, fg="#CBD5E1", width=9, anchor="w", font=("Consolas", 8, "bold")).pack(
            side="left"
        )
        for pt in brief["physicalTypes"]:
            c_bor, c_bg, c_fg = PHYS_COLORS[pt["label"]]
            self._make_pill(r3, f"{pt['label'].upper()} ×{pt['count']}", c_fg, c_bg, c_bor)

        # Row 4: Tailored Blood Art for YOUR Equipped Blade
        if brief["recommendedArt"]:
            rec_art = brief["recommendedArt"]
            art_box = tk.Frame(summary, bg="#181F2E", padx=7, pady=4, highlightbackground="#6B5314", highlightthickness=1)
            art_box.pack(fill="x", pady=(2, 0))
            tk.Label(
                art_box,
                text=f"★ BLOOD ART ({blade}):  {rec_art['art']['name']}  [{rec_art['role']}]",
                bg="#181F2E",
                fg="#FCD34D",
                font=("Segoe UI", 8, "bold"),
                anchor="w",
            ).pack(fill="x")

        # Per-Target Weapon-Specific "WHERE TO HIT" Cards
        tk.Label(
            self.content,
            text=f"WHERE TO HIT WITH  {blade.upper()} ({brief['bladeLabel']})  +  {gun.upper()}",
            bg=C_BG,
            fg="#F2B705",
            font=("Bahnschrift", 9, "bold"),
            anchor="w",
        ).pack(fill="x", pady=(2, 4))

        for tg in brief["targetGuides"]:
            ar = tg["aragami"]
            g = tg["guide"]
            card = tk.Frame(self.content, bg=C_CARD, padx=9, pady=7, highlightbackground=C_BORDER, highlightthickness=1)
            card.pack(fill="x", pady=(0, 6))

            # Target Header: Name + Weak Elements + State
            th = tk.Frame(card, bg=C_CARD)
            th.pack(fill="x", pady=(0, 4))
            tk.Label(
                th,
                text=ar["name"],
                bg=C_CARD,
                fg="#FFFFFF",
                font=("Bahnschrift", 11, "bold"),
            ).pack(side="left")

            state_tag = g["stateUsed"]
            tk.Label(
                th,
                text=f" {ar['size']} · {state_tag} ",
                bg="#182231",
                fg="#94A3B8",
                font=("Consolas", 7),
            ).pack(side="right")

            # Weak Elements inline
            if ar.get("weaknesses"):
                ew = tk.Frame(card, bg=C_CARD)
                ew.pack(fill="x", pady=(0, 4))
                tk.Label(ew, text="Weak:", bg=C_CARD, fg=C_MUTED, font=("Consolas", 8)).pack(side="left", padx=(0, 4))
                for el in ar["weaknesses"]:
                    c_bor, c_bg, c_fg = ELEM_COLORS[el]
                    self._make_pill(ew, el[:3].upper(), c_fg, c_bg, c_bor)

            # BLADE HIT SPOTS (2 per row max so pills never clip on right edge)
            bh = tk.Frame(card, bg=C_CARD)
            bh.pack(fill="x", pady=(1, 2))
            tk.Label(bh, text="BLADE HIT:", bg=C_CARD, fg="#FFE58F", width=10, anchor="nw", font=("Consolas", 8, "bold")).pack(
                side="left", pady=2
            )
            hits_col = tk.Frame(bh, bg=C_CARD)
            hits_col.pack(side="left", fill="x", expand=True)
            for idx_h, h in enumerate(g["bladeHits"]):
                if idx_h % 2 == 0:
                    cur_row = tk.Frame(hits_col, bg=C_CARD)
                    cur_row.pack(fill="x", anchor="w")
                pct = h["dmgPct"]
                if pct is not None and pct >= 70:
                    c_bor, c_bg, c_fg = "#F2B705", "#471820", "#FFE58F"
                elif pct is not None and pct >= 50:
                    c_bor, c_bg, c_fg = "#10B981", "#103227", "#A7F3D0"
                else:
                    c_bor, c_bg, c_fg = "#475569", "#182231", "#E2E8F0"
                txt = f"{h['part']} ({h['type']} {pct}% {h['mult']})" if pct is not None else f"{h['part']} ({h['type']})"
                self._make_pill(cur_row, txt, c_fg, c_bg, c_bor)

            # BLADE AVOID (Hard / Deflect parts)
            if g["bladeAvoid"] and not self.compact_mode:
                av = tk.Frame(card, bg=C_CARD)
                av.pack(fill="x", pady=(1, 2))
                tk.Label(av, text="AVOID:", bg=C_CARD, fg="#94A3B8", width=10, anchor="w", font=("Consolas", 8)).pack(
                    side="left"
                )
                avoid_txt = " · ".join(f"{x['part']} ({x['dmgPct']}%)" for x in g["bladeAvoid"])
                tk.Label(av, text=avoid_txt, bg=C_CARD, fg="#94A3B8", font=("Segoe UI", 8), anchor="w").pack(
                    side="left"
                )

            # GUN HIT SPOTS (2 per row max)
            if g["gunHits"]:
                gh = tk.Frame(card, bg=C_CARD)
                gh.pack(fill="x", pady=(1, 2))
                tk.Label(gh, text="GUN SHOOT:", bg=C_CARD, fg="#7DD3FC", width=10, anchor="nw", font=("Consolas", 8, "bold")).pack(
                    side="left", pady=2
                )
                gw_col = tk.Frame(gh, bg=C_CARD)
                gw_col.pack(side="left", fill="x", expand=True)
                for idx_g, h in enumerate(g["gunHits"]):
                    if idx_g % 2 == 0:
                        g_row = tk.Frame(gw_col, bg=C_CARD)
                        g_row.pack(fill="x", anchor="w")
                    pct = h["dmgPct"]
                    c_bor, c_bg, c_fg = ("#38BDF8", "#0F2A3D", "#BAE6FD") if pct >= 70 else ("#334155", "#17202E", "#CBD5E1")
                    self._make_pill(g_row, f"{h['part']} ({h['type']} {pct}% {h['mult']})", c_fg, c_bg, c_bor)

            # Breakable Bonds
            if ar.get("breakableParts") and not self.compact_mode:
                tk.Label(
                    card,
                    text="Bonds: " + " · ".join(ar["breakableParts"]),
                    bg=C_CARD,
                    fg="#FDE68A",
                    font=("Segoe UI", 8),
                    anchor="w",
                ).pack(fill="x", pady=(2, 0))

    def close(self):
        self._save_config()
        self.hotkey_thread.stop()
        self.ocr.stop()
        self.root.destroy()

    def run(self, screenshot_out: str = ""):
        if screenshot_out:
            self.root.update_idletasks()
            self.root.update()
            time.sleep(0.35)
            x, y = self.root.winfo_x(), self.root.winfo_y()
            w, h = self.root.winfo_width(), self.root.winfo_height()
            shot = ImageGrab.grab(bbox=(x, y, x + w, y + h))
            shot.save(screenshot_out)
            self.close()
            return
        self.root.mainloop()


def main():
    parser = argparse.ArgumentParser(description="NORN Tactical Overlay for God Eater 2: Rage Burst")
    parser.add_argument("--mission", default="", help="Initial mission name to load")
    parser.add_argument("--blade", default="", help="Initial blade weapon")
    parser.add_argument("--screenshot-out", default="", help="Capture overlay screenshot and exit (for verification)")
    args = parser.parse_args()

    app = NornOverlayApp(initial_mission_query=args.mission)
    if args.blade and args.blade in BLADE_PROFILES:
        app.blade_var.set(args.blade)
        app._render_briefing()
    app.run(screenshot_out=args.screenshot_out)


if __name__ == "__main__":
    main()
