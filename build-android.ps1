<#
  Builds the VideoDesk Android app into .\dist\android.

    powershell -ExecutionPolicy Bypass -File .\build-android.ps1            # signed release APKs
    powershell -ExecutionPolicy Bypass -File .\build-android.ps1 -Install   # ...and install on the connected phone
    powershell -ExecutionPolicy Bypass -File .\build-android.ps1 -Debug     # debug build (faster, unminified)

  First run: tools-src\android-setup.ps1 downloads the JDK, Android SDK and Gradle into .build\android.
  The release signing key is created once in android\keystore (ignored by git: back it up, because
  updates to an installed app must be signed with the same key).
#>
param(
    [switch]$Install,
    [switch]$Debug
)

$ErrorActionPreference = "Continue"   # native tools print notices on stderr; exit codes are checked instead
$Root = $PSScriptRoot
. (Join-Path $Root "tools-src\android-env.ps1")

if (-not (Test-Path "$Jdk\bin\java.exe") -or -not (Test-Path "$Sdk\platforms\android-36")) {
    & powershell -ExecutionPolicy Bypass -File (Join-Path $Root "tools-src\android-setup.ps1")
    . (Join-Path $Root "tools-src\android-env.ps1")
}
$gradle = Get-ChildItem "$GradleDir\gradle-*\bin\gradle.bat" | Select-Object -First 1
if (-not $gradle) { throw "Gradle not found. Run tools-src\android-setup.ps1" }

$android = Join-Path $Root "android"
Set-Content -Path (Join-Path $android "local.properties") -Value ("sdk.dir=" + ($Sdk -replace '\\', '\\')) -Encoding ascii

# Release signing key (once)
$ks = Join-Path $android "keystore"
$props = Join-Path $ks "keystore.properties"
if (-not $Debug -and -not (Test-Path $props)) {
    New-Item -ItemType Directory -Force -Path $ks | Out-Null
    $chars = [char[]]"ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789"
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    $bytes = New-Object byte[] 24; $rng.GetBytes($bytes)
    $pass = -join ($bytes | ForEach-Object { $chars[$_ % $chars.Length] })
    Write-Host "Creating the release signing key ..." -ForegroundColor Cyan
    & "$Jdk\bin\keytool.exe" -genkeypair -v -keystore (Join-Path $ks "videodesk-release.jks") -alias videodesk `
        -keyalg RSA -keysize 4096 -validity 10000 -storepass $pass -keypass $pass `
        -dname "CN=VideoDesk, OU=VideoDesk, O=VideoDesk, C=US" 2>&1 | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "keytool failed ($LASTEXITCODE)" }
    @("storeFile=videodesk-release.jks", "storePassword=$pass", "keyAlias=videodesk", "keyPassword=$pass") |
        Set-Content -Path $props -Encoding ascii
}

$task = if ($Debug) { "assembleDebug" } else { "assembleRelease" }
Write-Host "Building VideoDesk for Android ($task) ..." -ForegroundColor Cyan
Push-Location $android
& $gradle.FullName $task --no-daemon --console=plain --warning-mode=summary
$code = $LASTEXITCODE
Pop-Location
if ($code -ne 0) { throw "Gradle build failed ($code)" }

# Collect the APKs
$type = if ($Debug) { "debug" } else { "release" }
$version = (Select-String -Path (Join-Path $android "app\build.gradle.kts") -Pattern 'versionName = "([^"]+)"').Matches[0].Groups[1].Value
$out = Join-Path $Root "dist\android"
New-Item -ItemType Directory -Force -Path $out | Out-Null
Get-ChildItem (Join-Path $android "app\build\outputs\apk\$type") -Filter *.apk | ForEach-Object {
    $abi = ($_.BaseName -replace "^app-", "" -replace "-$type$", "")
    $name = "VideoDesk-$version-$abi" + $(if ($Debug) { "-debug" } else { "" }) + ".apk"
    Copy-Item $_.FullName (Join-Path $out $name) -Force
}
Get-ChildItem $out -Filter "VideoDesk-$version-*.apk" | ForEach-Object { "{0,-45} {1,8:N1} MB" -f $_.Name, ($_.Length / 1MB) }

if ($Install) {
    $devices = (& adb devices) -match "\tdevice$"
    if (-not $devices) { throw "No phone found. Turn on USB debugging (Settings > Developer options), connect it by USB and allow this PC." }
    $abiOnPhone = (& adb shell getprop ro.product.cpu.abi).Trim()
    $apk = Get-ChildItem $out -Filter "VideoDesk-$version-$abiOnPhone*.apk" | Select-Object -First 1
    if (-not $apk) { $apk = Get-ChildItem $out -Filter "VideoDesk-$version-universal*.apk" | Select-Object -First 1 }
    Write-Host "Installing $($apk.Name) ($abiOnPhone) ..." -ForegroundColor Cyan
    & adb install -r $apk.FullName
    if ($LASTEXITCODE -ne 0) { throw "adb install failed ($LASTEXITCODE)" }
    & adb shell monkey -p app.videodesk -c android.intent.category.LAUNCHER 1 | Out-Null
}
Write-Host "Done: $out" -ForegroundColor Green
