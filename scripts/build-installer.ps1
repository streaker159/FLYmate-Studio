# Builds the FLYmate Studio installer for distribution.
#
# Usage:   .\scripts\build-installer.ps1 -Version 0.1.0
# Output:  out\releases\FLYmateStudio-win-Setup.exe  → send this file to testers
#
# To ship an UPDATE: bump -Version (e.g. 0.1.1), run this script again, then
# upload the ENTIRE contents of out\releases to your hosting location
# (e.g. a GitHub release). Installed apps detect it and offer a one-click update.
param(
    [string]$Version = "0.1.0"
)

$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$publishDir = Join-Path $root "out\publish"
$releaseDir = Join-Path $root "out\releases"

Write-Host "=== FLYmate Studio installer build v$Version ===" -ForegroundColor Cyan

# 1. Run tests first — never ship a broken build.
dotnet test (Join-Path $root "FlightStudio.slnx") -c Release -v minimal --nologo
if ($LASTEXITCODE -ne 0) { throw "Tests failed - aborting installer build." }

# 2. Self-contained publish: testers need nothing installed (no .NET, no SDKs).
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
dotnet publish (Join-Path $root "src\Desktop\FlightStudio.Desktop.csproj") `
    -c Release -r win-x64 --self-contained true `
    -o $publishDir "/p:Version=$Version"
if ($LASTEXITCODE -ne 0) { throw "Publish failed." }

# 3. Package with Velopack (installer + delta updates).
vpk pack `
    --packId FLYmateStudio `
    --packVersion $Version `
    --packDir $publishDir `
    --mainExe FLYmateStudio.exe `
    --packTitle "FLYmate Studio" `
    --runtime win-x64 `
    --icon (Join-Path $root "assets\app.ico") `
    --outputDir $releaseDir
if ($LASTEXITCODE -ne 0) { throw "vpk pack failed." }

Write-Host ""
Write-Host "Done! Send this file to beta testers:" -ForegroundColor Green
Write-Host "  $releaseDir\FLYmateStudio-win-Setup.exe" -ForegroundColor Yellow
