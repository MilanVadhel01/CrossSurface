<#
.SYNOPSIS
    Checks local toolchain prerequisites and connected Android devices for CrossSurface.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Continue'

function Find-Tool {
    param([string]$Name, [string[]]$ExtraPaths = @())
    $cmd = Get-Command $Name -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    foreach ($p in $ExtraPaths) {
        $resolved = Get-ChildItem -Path $p -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($resolved) { return $resolved.FullName }
    }
    return $null
}

Write-Host "=== CrossSurface Environment Check ===" -ForegroundColor Cyan

# 1. .NET SDKs
$sdks = & dotnet --list-sdks 2>$null
if ($sdks) {
    $hasNet8 = $sdks | Where-Object { $_ -match '^8\.' }
    Write-Host "[OK] .NET SDKs: $($sdks -join '; ')" -ForegroundColor Green
    if (-not $hasNet8) {
        Write-Host "[WARN] .NET 8 SDK not found (needed for Milestone 2+ Windows host)." -ForegroundColor Yellow
    }
} else {
    Write-Host "[WARN] No .NET SDK installed (needed for Milestone 2+: winget install Microsoft.DotNet.SDK.8)." -ForegroundColor Yellow
}

# 2. ADB
$adbPath = Find-Tool -Name 'adb.exe' -ExtraPaths @(
    "$env:ANDROID_HOME\platform-tools\adb.exe",
    "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe"
)
if ($adbPath) {
    $adbVer = (& $adbPath version 2>&1 | Select-Object -First 1)
    Write-Host "[OK] ADB: $adbPath ($adbVer)" -ForegroundColor Green
} else {
    Write-Host "[MISSING] adb.exe not found." -ForegroundColor Red
}

# 3. scrcpy (Milestone 1 backend)
$scrcpyPath = Find-Tool -Name 'scrcpy.exe' -ExtraPaths @(
    "$env:LOCALAPPDATA\Microsoft\WinGet\Packages\Genymobile.scrcpy*\*\scrcpy.exe",
    "$env:LOCALAPPDATA\Microsoft\WinGet\Links\scrcpy.exe"
)
if ($scrcpyPath) {
    $scrcpyVer = (& $scrcpyPath --version 2>&1 | Select-Object -First 1)
    Write-Host "[OK] scrcpy: $scrcpyPath ($scrcpyVer)" -ForegroundColor Green
} else {
    Write-Host "[MISSING] scrcpy.exe not found (needed for Milestone 1: winget install Genymobile.scrcpy)." -ForegroundColor Red
}

# 4. Java & Android SDK
$javaCmd = Get-Command 'java.exe' -ErrorAction SilentlyContinue
if ($javaCmd) {
    $javaVer = (& java -version 2>&1 | Select-Object -First 1)
    Write-Host "[OK] Java: $javaVer" -ForegroundColor Green
} else {
    Write-Host "[WARN] Java not found on PATH." -ForegroundColor Yellow
}

$sdkRoot = if ($env:ANDROID_HOME) { $env:ANDROID_HOME } elseif (Test-Path "$env:LOCALAPPDATA\Android\Sdk") { "$env:LOCALAPPDATA\Android\Sdk" } else { $null }
if ($sdkRoot) {
    $envNote = if ($env:ANDROID_HOME) { "ANDROID_HOME set" } else { "ANDROID_HOME unset (found at default path)" }
    Write-Host "[OK] Android SDK: $sdkRoot ($envNote)" -ForegroundColor Green
} else {
    Write-Host "[WARN] Android SDK directory not found." -ForegroundColor Yellow
}

# 5. Connected Android Devices
if ($adbPath) {
    Write-Host "`n--- Connected ADB Devices ---" -ForegroundColor Cyan
    & $adbPath devices -l
}
