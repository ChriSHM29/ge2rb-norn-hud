param(
    [ValidateSet("Auto", "Lightweight", "WebView2")]
    [string]$Edition = "Auto",
    [string]$PythonExe = "E:\Python\python.exe",
    [string]$OutDir = ""
)

$ErrorActionPreference = "Stop"
$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
Set-Location $RepoRoot

$Csproj = Join-Path $RepoRoot "overlay\host\NornOverlayHost.csproj"
$CsprojText = Get-Content $Csproj -Raw
if ($Edition -eq "Auto") {
    if ($CsprojText -match "Microsoft\.Web\.WebView2") {
        $Edition = "WebView2"
    } else {
        $Edition = "Lightweight"
    }
}

if ([string]::IsNullOrWhiteSpace($OutDir)) {
    $OutDir = Join-Path $RepoRoot "release"
}
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

$ExeName = if ($Edition -eq "Lightweight") { "NORN-HUD-Lightweight.exe" } else { "NORN-HUD-WebView2.exe" }
$WorkRoot = Join-Path $RepoRoot "build\pkg_$Edition"
$PyDistDir = Join-Path $WorkRoot "pydist"
$PyBuildDir = Join-Path $WorkRoot "pybuild"
$StageDir = Join-Path $WorkRoot "payload"
$PublishDir = Join-Path $WorkRoot "publish"
$PayloadZip = Join-Path $RepoRoot "overlay\host\payload.zip"

Write-Host "=== [1/5] Cleaning staging workspace for $Edition ===" -ForegroundColor Cyan
Remove-Item -Recurse -Force $WorkRoot, $PayloadZip -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $StageDir | Out-Null

if ($Edition -eq "WebView2") {
    Write-Host "=== [1b/5] Building React dist/ bundle for WebView2 edition ===" -ForegroundColor Cyan
    npm run build
    if ($LASTEXITCODE -ne 0) { throw "npm run build failed" }
}

Write-Host "=== [2/5] Freezing Python telemetry bridge (norn_bridge.exe via PyInstaller --onedir) ===" -ForegroundColor Cyan
$pyArgs = @(
    "-m", "PyInstaller",
    "--noconfirm",
    "--clean",
    "--onedir",
    "--noconsole",
    "--name", "norn_bridge",
    "--distpath", $PyDistDir,
    "--workpath", $PyBuildDir,
    "--specpath", $WorkRoot,
    "--paths", (Join-Path $RepoRoot "overlay"),
    "--hidden-import", "uvicorn.logging",
    "--hidden-import", "uvicorn.loops",
    "--hidden-import", "uvicorn.loops.auto",
    "--hidden-import", "uvicorn.protocols",
    "--hidden-import", "uvicorn.protocols.http",
    "--hidden-import", "uvicorn.protocols.http.auto",
    "--hidden-import", "uvicorn.protocols.http.h11_impl",
    "--hidden-import", "uvicorn.protocols.websockets",
    "--hidden-import", "uvicorn.protocols.websockets.auto",
    "--hidden-import", "uvicorn.protocols.websockets.websockets_impl",
    "--hidden-import", "uvicorn.lifespan",
    "--hidden-import", "uvicorn.lifespan.on",
    "--hidden-import", "websockets",
    "--hidden-import", "starlette",
    "--hidden-import", "anyio._backends._asyncio",
    "--exclude-module", "tkinter",
    "--exclude-module", "unittest",
    "--exclude-module", "test",
    "--exclude-module", "pytest",
    "--exclude-module", "matplotlib",
    "--exclude-module", "numpy",
    "--exclude-module", "scipy",
    (Join-Path $RepoRoot "overlay\overlay_server.py")
)
& $PythonExe @pyArgs
if ($LASTEXITCODE -ne 0) { throw "PyInstaller build failed" }

Write-Host "=== [3/5] Staging runtime payload & compressing payload.zip ===" -ForegroundColor Cyan
Copy-Item -Recurse -Force (Join-Path $PyDistDir "norn_bridge") (Join-Path $StageDir "bridge")

New-Item -ItemType Directory -Force -Path (Join-Path $StageDir "observer") | Out-Null
Copy-Item -Force (Join-Path $RepoRoot "overlay\observer\norn_hit_observer32.dll") (Join-Path $StageDir "observer\")
Copy-Item -Force (Join-Path $RepoRoot "overlay\observer\norn_injector32.exe") (Join-Path $StageDir "observer\")
Copy-Item -Force (Join-Path $RepoRoot "overlay\ocr_worker.ps1") (Join-Path $StageDir "ocr_worker.ps1")

New-Item -ItemType Directory -Force -Path (Join-Path $StageDir "data") | Out-Null
Copy-Item -Force (Join-Path $RepoRoot "src\data\missions.json") (Join-Path $StageDir "data\")
Copy-Item -Force (Join-Path $RepoRoot "src\data\aragami.json") (Join-Path $StageDir "data\")
Copy-Item -Force (Join-Path $RepoRoot "src\data\bloodArts.json") (Join-Path $StageDir "data\")
Copy-Item -Force (Join-Path $RepoRoot "src\data\bloodArtAdvice.json") (Join-Path $StageDir "data\")
Copy-Item -Force (Join-Path $RepoRoot "src\data\planner.json") (Join-Path $StageDir "data\")

if (Test-Path (Join-Path $RepoRoot "public\images\banners")) {
    New-Item -ItemType Directory -Force -Path (Join-Path $StageDir "public\images") | Out-Null
    Copy-Item -Recurse -Force (Join-Path $RepoRoot "public\images\banners") (Join-Path $StageDir "public\images\banners")
}
if (Test-Path (Join-Path $RepoRoot "public\images\aragami")) {
    New-Item -ItemType Directory -Force -Path (Join-Path $StageDir "public\images") | Out-Null
    Copy-Item -Recurse -Force (Join-Path $RepoRoot "public\images\aragami") (Join-Path $StageDir "public\images\aragami")
}

if ($Edition -eq "WebView2") {
    Copy-Item -Recurse -Force (Join-Path $RepoRoot "dist") (Join-Path $StageDir "dist")
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory(
    $StageDir,
    $PayloadZip,
    [System.IO.Compression.CompressionLevel]::Optimal,
    $false
)
$zipMB = [math]::Round((Get-Item $PayloadZip).Length / 1MB, 2)
Write-Host "  Embedded payload.zip size: $zipMB MB" -ForegroundColor Green

Write-Host "=== [4/5] Publishing self-contained single-file $ExeName ===" -ForegroundColor Cyan
dotnet publish $Csproj `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -o $PublishDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

$BuiltExe = Join-Path $PublishDir "NornOverlayHost.exe"
$FinalExe = Join-Path $OutDir $ExeName
Copy-Item -Force $BuiltExe $FinalExe

Write-Host "=== [5/5] Cleaning temporary staging files ===" -ForegroundColor Cyan
Remove-Item -Force $PayloadZip -ErrorAction SilentlyContinue
Remove-Item -Recurse -Force $WorkRoot -ErrorAction SilentlyContinue

$exeMB = [math]::Round((Get-Item $FinalExe).Length / 1MB, 2)
Write-Host "SUCCESS: $FinalExe ($exeMB MB)" -ForegroundColor Green
