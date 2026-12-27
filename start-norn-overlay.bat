@echo off
title NORN Tactical HUD (Lightweight Native WPF) — God Eater 2: Rage Burst
cd /d "%~dp0"

set "HOST_EXE=overlay\host\bin\Release\net8.0-windows\NornOverlayHost.exe"
if not exist "%HOST_EXE%" (
    echo [NORN] Building Lightweight Native WPF HUD host ^(zero Chromium / zero WebView2^)...
    dotnet build "overlay\host\NornOverlayHost.csproj" -c Release --nologo
)

echo [NORN] Launching Lightweight Native WPF Tactical HUD ^(Read-Only GE2RB Memory Sync^)...
echo        F7 = Edit Layout  ^|  F8 = Combat Mini / Prep HUD  ^|  Shift+F8 = Force Sync / OCR  ^|  F9 = Click-Through Lock  ^|  F10 = Hide/Show
start "" "%HOST_EXE%"
exit
