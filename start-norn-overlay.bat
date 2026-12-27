@echo off
title NORN Tactical HUD v2 — God Eater 2: Rage Burst
cd /d "%~dp0"

set "HOST_EXE=overlay\host\bin\Release\net8.0-windows10.0.19041.0\NornOverlayHost.exe"
if not exist "%HOST_EXE%" (
    echo [NORN] Building transparent WebView2 HUD host...
    dotnet build "overlay\host\NornOverlayHost.csproj" -c Release --nologo
)

echo [NORN] Launching transparent WebView2 Tactical HUD (Read-Only GE2RB Memory Sync)...
echo        F8 = Combat Mini / Prep HUD  ^|  Shift+F8 = Force Sync / OCR  ^|  F9 = Click-Through Lock  ^|  F10 = Hide/Show
start "" "%HOST_EXE%"
exit
