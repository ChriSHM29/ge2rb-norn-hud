@echo off
setlocal
cd /d "%~dp0"
call "C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars32.bat" >nul
if errorlevel 1 (
    echo [ERROR] VS 2022 Build Tools x86 environment not found.
    exit /b 1
)

cl /nologo /O2 /W4 /LD /MT norn_dmg_observer.c /Fe:norn_dmg_observer32.dll /link /OPT:REF /OPT:ICF
if errorlevel 1 exit /b 1

cl /nologo /O2 /W4 /MT norn_injector.c /Fe:norn_injector32.exe /link /OPT:REF /OPT:ICF
if errorlevel 1 exit /b 1

del /q *.obj *.exp *.lib 2>nul
echo [OK] Built norn_dmg_observer32.dll and norn_injector32.exe (32-bit x86)
