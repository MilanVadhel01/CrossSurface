<#
.SYNOPSIS
    Milestone 1 Prototype: Controls a USB-connected Android smartphone using
    the laptop's mouse and keyboard WITHOUT screen or audio mirroring.

.DESCRIPTION
    Uses scrcpy in control-only mode (--no-video --no-audio) with UHID mouse and
    keyboard emulation by default so Android renders its native OS cursor on
    the physical phone screen.

.PARAMETER Mode
    'uhid' (default): USB ADB + Linux /dev/uhid virtual mouse & keyboard (native cursor).
    'otg': USB AOAv2 OTG HID mode (no ADB required; Windows-only driver dependent).

.PARAMETER Serial
    Optional ADB device serial when multiple Android devices are attached.

.EXAMPLE
    .\scripts\m1-usb-control.ps1
    .\scripts\m1-usb-control.ps1 -Mode otg
#>
[CmdletBinding()]
param(
    [ValidateSet('uhid', 'otg')]
    [string]$Mode = 'uhid',

    [string]$Serial
)

$ErrorActionPreference = 'Stop'

function Resolve-Binary {
    param([string]$ExeName, [string[]]$SearchPatterns)
    $cmd = Get-Command $ExeName -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    foreach ($pattern in $SearchPatterns) {
        $match = Get-ChildItem -Path $pattern -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($match) { return $match.FullName }
    }
    return $null
}

$scrcpyExe = Resolve-Binary -ExeName 'scrcpy.exe' -SearchPatterns @(
    "$env:LOCALAPPDATA\Microsoft\WinGet\Packages\Genymobile.scrcpy*\*\scrcpy.exe",
    "$env:LOCALAPPDATA\Microsoft\WinGet\Links\scrcpy.exe"
)
if (-not $scrcpyExe) {
    throw "scrcpy.exe was not found. Run 'winget install Genymobile.scrcpy' first."
}

$adbExe = Resolve-Binary -ExeName 'adb.exe' -SearchPatterns @(
    "$env:ANDROID_HOME\platform-tools\adb.exe",
    "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe",
    (Join-Path (Split-Path $scrcpyExe -Parent) 'adb.exe')
)

$argsList = @(
    '--window-title=CrossSurface M1 - USB Control (No Mirroring)'
)

if ($Mode -eq 'otg') {
    $argsList += @('--otg')
    Write-Host "Starting Milestone 1 in OTG HID mode (no mirroring, no ADB required)..." -ForegroundColor Cyan
} else {
    if (-not $adbExe) {
        throw "adb.exe was not found. Ensure Android platform-tools are installed."
    }

    $rawDevices = & $adbExe devices 2>&1
    $deviceLines = $rawDevices | Where-Object { $_ -match '^\S+\s+(device|unauthorized|offline)$' }

    if (-not $deviceLines) {
        Write-Host "No Android device detected over ADB." -ForegroundColor Yellow
        Write-Host "1. Connect your Android phone via USB cable."
        Write-Host "2. Enable Developer Options -> USB Debugging on Android."
        Write-Host "3. Accept the 'Allow USB debugging' prompt on the phone."
        exit 1
    }

    if ($deviceLines -match 'unauthorized') {
        Write-Host "Android device is unauthorized. Unlock your phone and accept the USB debugging prompt." -ForegroundColor Yellow
        exit 1
    }

    if ($Serial) {
        $argsList += @("--serial=$Serial")
    } else {
        $argsList += @('--select-usb')
    }

    $argsList += @(
        '--no-video',
        '--no-audio',
        '--mouse=uhid',
        '--keyboard=uhid'
    )

    Write-Host "Starting Milestone 1 in UHID control-only mode (no video, no audio)..." -ForegroundColor Cyan
}

Write-Host "Controls:" -ForegroundColor Green
Write-Host "  - Click inside the small CrossSurface capture window to grab mouse & keyboard."
Write-Host "  - Move mouse, left/right/middle click, scroll wheel, drag, and type directly on Android."
Write-Host "  - Press Left Alt (or Super) to release mouse capture back to Windows."
Write-Host "  - Close the capture window (or Alt+Q inside it) to stop."

& $scrcpyExe @argsList
exit $LASTEXITCODE
