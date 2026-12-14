<#
.SYNOPSIS
    Builds and signs CrossSurfaceCompanion.apk using Android SDK aapt2, javac, d8, zipalign, and apksigner.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path $PSScriptRoot -Parent
$sdkRoot = if ($env:ANDROID_HOME) { $env:ANDROID_HOME } else { "$env:LOCALAPPDATA\Android\Sdk" }

$androidJar = (Get-ChildItem "$sdkRoot\platforms\*\android.jar" | Sort-Object FullName -Descending | Select-Object -First 1).FullName
$buildToolsDir = (Get-ChildItem "$sdkRoot\build-tools\*" -Directory | Sort-Object FullName -Descending | Select-Object -First 1).FullName
$aapt2 = Join-Path $buildToolsDir "aapt2.exe"
$d8 = Join-Path $buildToolsDir "d8.bat"
$zipalign = Join-Path $buildToolsDir "zipalign.exe"
$apksigner = Join-Path $buildToolsDir "apksigner.bat"

$compRoot = Join-Path $repoRoot "android-companion"
$objDir = Join-Path $compRoot "obj"
$classesDir = Join-Path $objDir "classes"
$dexDir = Join-Path $objDir "dex"
$binDir = Join-Path $compRoot "bin"
New-Item -ItemType Directory -Force -Path $objDir, $classesDir, $dexDir, $binDir | Out-Null

$manifest = Join-Path $compRoot "AndroidManifest.xml"
$unsignedApk = Join-Path $objDir "unsigned.apk"
$alignedApk = Join-Path $objDir "aligned.apk"
$finalApk = Join-Path $binDir "CrossSurfaceCompanion.apk"

Write-Host "Linking manifest with aapt2..." -ForegroundColor Cyan
& $aapt2 link -I $androidJar --manifest $manifest -o $unsignedApk
if ($LASTEXITCODE -ne 0) { throw "aapt2 link failed" }

[string[]]$javaFiles = @(Get-ChildItem (Join-Path $compRoot "src") -Recurse -Filter "*.java" | ForEach-Object { $_.FullName })
Write-Host "Compiling companion Java sources..." -ForegroundColor Cyan
& javac -source 11 -target 11 -classpath $androidJar -d $classesDir $javaFiles
if ($LASTEXITCODE -ne 0) { throw "javac failed" }

[string[]]$classFiles = @(Get-ChildItem $classesDir -Recurse -Filter "*.class" | ForEach-Object { $_.FullName })
Write-Host "Dexing with d8..." -ForegroundColor Cyan
& $d8 --min-api 26 --lib $androidJar --output $dexDir $classFiles
if ($LASTEXITCODE -ne 0) { throw "d8 failed" }

# Inject classes.dex into the linked APK archive using JDK jar tool
& jar uf $unsignedApk -C $dexDir classes.dex
if ($LASTEXITCODE -ne 0) { throw "jar uf failed" }

& $zipalign -f 4 $unsignedApk $alignedApk
if ($LASTEXITCODE -ne 0) { throw "zipalign failed" }

$keystore = Join-Path $env:USERPROFILE ".android\debug.keystore"
if (-not (Test-Path $keystore)) {
    New-Item -ItemType Directory -Force -Path (Split-Path $keystore -Parent) | Out-Null
    & keytool -genkeypair -v -keystore $keystore -storepass android -alias androiddebugkey -keypass android -keyalg RSA -keysize 2048 -validity 10000 -dname "CN=Android Debug,O=Android,C=US"
}

& $apksigner sign --ks $keystore --ks-pass pass:android --key-pass pass:android --out $finalApk $alignedApk
if ($LASTEXITCODE -ne 0) { throw "apksigner failed" }

Write-Host "Built and signed $finalApk" -ForegroundColor Green
