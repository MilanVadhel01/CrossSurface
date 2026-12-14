<#
.SYNOPSIS
    Builds crosssurface-agent.jar (DEX-packaged for Android app_process).
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path $PSScriptRoot -Parent
$sdkRoot = if ($env:ANDROID_HOME) { $env:ANDROID_HOME } else { "$env:LOCALAPPDATA\Android\Sdk" }

$androidJar = Get-ChildItem "$sdkRoot\platforms\*\android.jar" | Sort-Object FullName -Descending | Select-Object -First 1
if (-not $androidJar) { throw "android.jar not found under $sdkRoot\platforms" }

$d8Bat = Get-ChildItem "$sdkRoot\build-tools\*\d8.bat" | Sort-Object FullName -Descending | Select-Object -First 1
if (-not $d8Bat) { throw "d8.bat not found under $sdkRoot\build-tools" }

$srcDir = Join-Path $repoRoot "android-agent\src"
$objDir = Join-Path $repoRoot "android-agent\obj"
$binDir = Join-Path $repoRoot "android-agent\bin"

New-Item -ItemType Directory -Force -Path $objDir, $binDir | Out-Null
Get-ChildItem $objDir -Recurse -File -ErrorAction SilentlyContinue | Remove-Item -Force

[string[]]$javaFiles = @(Get-ChildItem $srcDir -Recurse -Filter "*.java" | ForEach-Object { $_.FullName })
Write-Host "Compiling Android agent with $($androidJar.FullName)..." -ForegroundColor Cyan
& javac -source 11 -target 11 -classpath $androidJar.FullName -d $objDir $javaFiles
if ($LASTEXITCODE -ne 0) { throw "javac failed with exit code $LASTEXITCODE" }

[string[]]$classFiles = @(Get-ChildItem $objDir -Recurse -Filter "*.class" | ForEach-Object { $_.FullName })
$outJar = Join-Path $binDir "crosssurface-agent.jar"
Write-Host "Dexing with $($d8Bat.FullName)..." -ForegroundColor Cyan
& $d8Bat.FullName --min-api 26 --output $outJar $classFiles
if ($LASTEXITCODE -ne 0) { throw "d8 failed with exit code $LASTEXITCODE" }

Write-Host "Built $outJar" -ForegroundColor Green
