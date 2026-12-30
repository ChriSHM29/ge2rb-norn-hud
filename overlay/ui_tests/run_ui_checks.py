"""
Builds a copy of the window with UiChecks.cs inside, opens it against a made-up save and clicks through every tab.
It needs neither the game nor the overlay closed, and does not touch their settings.

    python overlay/ui_tests/run_ui_checks.py [group]     only the groups with that text, such as "search"
"""
from __future__ import annotations

import json
import os
from pathlib import Path
import shutil
import socket
import subprocess
import sys
import tempfile
import time

HERE = Path(__file__).resolve().parent
HOST = HERE.parent / "host"
WORK = Path(tempfile.gettempdir()) / "norn_ui_checks"
LIMIT_SEC = 150


def free_port() -> int:
    with socket.socket() as s:
        s.bind(("127.0.0.1", 0))
        return s.getsockname()[1]


def swap(path: Path, old: str, new: str):
    text = path.read_text(encoding="utf-8-sig")
    if text.count(old) != 1:
        raise SystemExit(f"{path.name} changed: '{old}' should be there once")
    path.write_text(text.replace(old, new), encoding="utf-8")


def build(port: int) -> Path:
    source = WORK / "source"
    source.mkdir(parents=True, exist_ok=True)
    for old in [*source.glob("*.cs"), *source.glob("*.xaml")]:
        old.unlink()
    for pattern in ("*.cs", "*.xaml", "*.csproj", "*.ico"):
        for f in HOST.glob(pattern):
            shutil.copy2(f, source)
    shutil.copy2(HERE / "UiChecks.cs", source)
    # Its own port and its own "already running" mark, so it lives next to the user's overlay
    swap(source / "MainWindow.xaml.cs", "Port = 17420;", f"Port = {port};")
    swap(source / "App.xaml.cs", "NornHudGe2rbSingleInstance", f"NornUiChecks{port}")
    # The shortcut keys belong to the user's overlay
    swap(source / "MainWindow.Shell.cs", "if (inUse && _capturingKey == null) HoldKeys();", "if (false) HoldKeys();")
    done = subprocess.run(["dotnet", "build", "-c", "Release", "--nologo", "-v", "q"], cwd=source, capture_output=True, text=True, errors="replace")
    if done.returncode:
        print("\n".join(sorted({line for line in done.stdout.splitlines() if "error" in line})))
        raise SystemExit("The window did not build")
    return next((source / "bin" / "Release").rglob("NornOverlayHost.exe"))


def main() -> int:
    sys.stdout.reconfigure(encoding="utf-8")
    port = free_port()
    exe = build(port)
    run = Path(tempfile.mkdtemp(prefix="run_", dir=WORK))
    results = run / "results.json"
    env = {**os.environ, "LOCALAPPDATA": str(run), "NORN_UI_CHECKS": str(results), "NORN_UI_ONLY": " ".join(sys.argv[1:]), "PYTHONUTF8": "1"}
    started = time.monotonic()
    with open(run / "bridge.log", "w", encoding="utf-8") as log:
        bridge = subprocess.Popen([sys.executable, "-B", str(HERE / "fake_bridge.py"), str(port), str(run)], stdout=log, stderr=log, env=env)
        window = None
        try:
            while time.monotonic() - started < 30 and bridge.poll() is None:
                with socket.socket() as s:
                    if s.connect_ex(("127.0.0.1", port)) == 0:
                        break
                time.sleep(0.2)
            window = subprocess.Popen([str(exe)], cwd=run, env=env)
            while not results.exists() and window.poll() is None and time.monotonic() - started < LIMIT_SEC:
                time.sleep(0.3)
            time.sleep(0.5)
        finally:
            for p in (window, bridge):
                if p and p.poll() is None:
                    p.kill()
                    p.wait()
    if not results.exists():
        print(f"The checks did not finish. See {run}")
        return 1
    checks = json.loads(results.read_text(encoding="utf-8-sig"))
    failed = [c for c in checks if not c["ok"]]
    for c in failed:
        print(f"FAILED  {c['group']}: {c['name']}  {c['detail']}")
    print(f"{len(checks) - len(failed)} of {len(checks)} checks passed in {time.monotonic() - started:.0f} s")
    if failed or not checks:
        print(f"Logs in {run}")
        return 1
    shutil.rmtree(run, ignore_errors=True)
    return 0


if __name__ == "__main__":
    sys.exit(main())
