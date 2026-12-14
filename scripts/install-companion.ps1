<#
.SYNOPSIS
    Installs CrossSurfaceCompanion.apk onto the connected Android smartphone via ADB.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
$apk = Join-Path $repoRoot "android-companion\bin\CrossSurfaceCompanion.apk"
if (-not (Test-Path $apk)) {
    & (Join-Path $PSScriptRoot "build-companion-apk.ps1")
}

$adb = (Get-Command adb.exe -ErrorAction SilentlyContinue)?.Source
if (-not $adb) { $adb = "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe" }
if (-not (Test-Path $adb)) { throw "adb.exe not found." }

& $adb install -r $apk
exit $LASTEXITCODE
