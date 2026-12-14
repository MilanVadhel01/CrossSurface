<#
.SYNOPSIS
    Produces standalone single-file distributables in dist/:
      - dist/CrossSurface.exe (self-contained .NET 8 single-file + embedded agent + embedded adb)
      - dist/CrossSurfaceCompanion.apk (signed Android APK)
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
$distDir = Join-Path $repoRoot "dist"
$stageDir = Join-Path $repoRoot "artifacts\dist-stage"

Write-Host "=== 1/4 Building Android Agent JAR ===" -ForegroundColor Cyan
& (Join-Path $PSScriptRoot "build-agent.ps1")
if ($LASTEXITCODE -ne 0) { throw "build-agent failed" }

Write-Host "`n=== 2/4 Building & Signing Android Companion APK ===" -ForegroundColor Cyan
& (Join-Path $PSScriptRoot "build-companion-apk.ps1")
if ($LASTEXITCODE -ne 0) { throw "build-companion-apk failed" }

Write-Host "`n=== 3/4 Running Core Unit Tests (Release) ===" -ForegroundColor Cyan
$sln = Join-Path $repoRoot "windows\CrossSurface.sln"
& dotnet test $sln -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet test failed" }

Write-Host "`n=== 4/4 Publishing Single-File Standalone CrossSurface.exe ===" -ForegroundColor Cyan
$adbToolsDir = if ($env:ANDROID_HOME -and (Test-Path "$env:ANDROID_HOME\platform-tools\adb.exe")) {
    "$env:ANDROID_HOME\platform-tools"
} elseif (Test-Path "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe") {
    "$env:LOCALAPPDATA\Android\Sdk\platform-tools"
} else {
    ""
}

if (Test-Path $stageDir) { Remove-Item $stageDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $distDir, $stageDir | Out-Null

$appProj = Join-Path $repoRoot "windows\src\CrossSurface.App\CrossSurface.App.csproj"
$pubArgs = @(
    "publish", $appProj,
    "-c", "Release",
    "-r", "win-x64",
    "--self-contained", "true",
    "-p:PublishSingleFile=true",
    "-p:IncludeNativeLibrariesForSelfExtract=true",
    "-p:EnableCompressionInSingleFile=true",
    "-p:DebugType=none",
    "-p:DebugSymbols=false",
    "-o", $stageDir,
    "--nologo"
)
if ($adbToolsDir) {
    Write-Host "Embedding ADB tools from $adbToolsDir" -ForegroundColor DarkCyan
    $pubArgs += @("-p:BundleAdb=true", "-p:AdbToolsDir=$adbToolsDir")
}

& dotnet @pubArgs
if ($LASTEXITCODE -ne 0) { throw "Single-file publish failed" }

$exeSrc = Join-Path $stageDir "CrossSurface.exe"
$exeDst = Join-Path $distDir "CrossSurface.exe"
Copy-Item $exeSrc $exeDst -Force

$apkSrc = Join-Path $repoRoot "android-companion\bin\CrossSurfaceCompanion.apk"
$apkDst = Join-Path $distDir "CrossSurfaceCompanion.apk"
Copy-Item $apkSrc $apkDst -Force

$exeSizeMb = [Math]::Round((Get-Item $exeDst).Length / 1MB, 2)
$apkSizeKb = [Math]::Round((Get-Item $apkDst).Length / 1KB, 1)

Write-Host "`n=== Ready to Share ===" -ForegroundColor Green
Write-Host "  Windows : $exeDst ($exeSizeMb MB)"
Write-Host "  Android : $apkDst ($apkSizeKb KB)"
