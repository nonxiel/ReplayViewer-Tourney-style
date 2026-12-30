param(
    [switch]$SelfContained = $true
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$proj = Join-Path $root 'OsuReplayTourney.csproj'
$dist = Join-Path $root 'dist'
$portableDir = Join-Path $dist 'portable'
$zipPath = Join-Path $dist 'ReplayViewer-portable-win-x64.zip'

if (Test-Path $portableDir) { Remove-Item $portableDir -Recurse -Force }
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
New-Item -ItemType Directory -Force -Path $portableDir | Out-Null

Write-Host "Publishing ReplayViewer (win-x64, SelfContained=$SelfContained)..." -ForegroundColor Cyan
dotnet publish $proj `
    -c Release `
    -r win-x64 `
    --self-contained $SelfContained.ToString().ToLower() `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -o $portableDir

if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

# Never include personal local config or test logs in release artifacts
Remove-Item (Join-Path $portableDir 'tourney_config.json'),(Join-Path $portableDir 'selftest*'),(Join-Path $portableDir 'crash.log') -ErrorAction SilentlyContinue

# Include README & LICENSE inside the portable folder
Copy-Item (Join-Path $root 'README.md') (Join-Path $portableDir 'README.md') -Force
Copy-Item (Join-Path $root 'LICENSE') (Join-Path $portableDir 'LICENSE') -Force

Write-Host "Creating portable zip: $zipPath" -ForegroundColor Cyan
Compress-Archive -Path (Join-Path $portableDir '*') -DestinationPath $zipPath -Force

# Build Inno Setup installer automatically if ISCC.exe is installed
$isccCmd = Get-Command iscc.exe -ErrorAction SilentlyContinue
$iscc = if ($isccCmd) { $isccCmd.Source } else { $null }
if (-not $iscc) {
    $candidates = @(
        "$env:ProgramFiles(x86)\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    )
    $iscc = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
}

if ($iscc) {
    Write-Host "Building installer with Inno Setup: $iscc" -ForegroundColor Cyan
    & $iscc (Join-Path $PSScriptRoot 'ReplayViewer.iss')
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup build failed ($LASTEXITCODE)" }
} else {
    Write-Host "Inno Setup (ISCC.exe) not found — skipped installer .exe (install Inno Setup 6 to build ReplayViewer-Setup-win-x64.exe)." -ForegroundColor Yellow
}

Write-Host "Done! Artifacts in: $dist" -ForegroundColor Green
Get-ChildItem $dist -File | Select-Object Name, @{N='SizeMB';E={[math]::Round($_.Length/1MB,2)}}
