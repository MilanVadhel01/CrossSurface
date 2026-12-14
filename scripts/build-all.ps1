<#
.SYNOPSIS
    Builds and tests the complete CrossSurface suite (Android agent, Companion APK, Windows Release publish).
#>
[CmdletBinding()]
param(
    [switch]$SkipPublish
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent

Write-Host "=== 1/4 Building Android UHID Agent ===" -ForegroundColor Cyan
& (Join-Path $PSScriptRoot "build-agent.ps1")
if ($LASTEXITCODE -ne 0) { throw "build-agent failed" }

Write-Host "`n=== 2/4 Building & Signing Android Companion APK ===" -ForegroundColor Cyan
& (Join-Path $PSScriptRoot "build-companion-apk.ps1")
if ($LASTEXITCODE -ne 0) { throw "build-companion-apk failed" }

Write-Host "`n=== 3/4 Building & Testing Windows Solution (Release) ===" -ForegroundColor Cyan
$sln = Join-Path $repoRoot "windows\CrossSurface.sln"
& dotnet build $sln -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet build Release failed" }

& dotnet test $sln -c Release --no-build --nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet test Release failed" }

if (-not $SkipPublish) {
    Write-Host "`n=== 4/4 Publishing Windows Host Bundle ===" -ForegroundColor Cyan
    $appProj = Join-Path $repoRoot "windows\src\CrossSurface.App\CrossSurface.App.csproj"
    $outDir = Join-Path $repoRoot "artifacts\CrossSurface-win-x64"
    & dotnet publish $appProj -c Release -r win-x64 --self-contained false -o $outDir --nologo
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

    Copy-Item (Join-Path $repoRoot "android-agent\bin\crosssurface-agent.jar") $outDir -Force
    Copy-Item (Join-Path $repoRoot "android-companion\bin\CrossSurfaceCompanion.apk") $outDir -Force
    Write-Host "Published bundle to $outDir" -ForegroundColor Green
}

Write-Host "`nCrossSurface build-all completed successfully." -ForegroundColor Green
