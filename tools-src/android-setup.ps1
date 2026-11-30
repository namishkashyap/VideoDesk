<#
  One-time download of the Android build toolchain into .build\android (nothing goes to C:):
    - Eclipse Temurin JDK 21
    - Android SDK command-line tools, platform-tools (adb), platform 36, build-tools 36.1.0
    - Gradle 8.14.3
  Downloading the SDK accepts the Android SDK license terms.

  Usage: powershell -ExecutionPolicy Bypass -File tools-src\android-setup.ps1
#>
# Native tools (java, sdkmanager) print notices on stderr, which PowerShell 5.1 would treat as fatal under "Stop";
# failures are detected through exit codes and the -ErrorAction Stop on downloads instead.
$ErrorActionPreference = "Continue"
$ProgressPreference = "SilentlyContinue"   # Invoke-WebRequest is very slow with the progress bar
. (Join-Path $PSScriptRoot "android-env.ps1")

$dl = Join-Path $AndRoot "downloads"
New-Item -ItemType Directory -Force -Path $dl | Out-Null

function Get-File([string]$url, [string]$name) {
    $file = Join-Path $dl $name
    if (-not (Test-Path $file)) {
        Write-Host "Downloading $name ..." -ForegroundColor Cyan
        Invoke-WebRequest -UseBasicParsing $url -OutFile "$file.part" -ErrorAction Stop
        Move-Item "$file.part" $file
    }
    return $file
}

function Expand-Into([string]$zip, [string]$target) {
    $staging = "$target.unzip"
    if (Test-Path $staging) { Remove-Item -Recurse -Force $staging }
    Expand-Archive -LiteralPath $zip -DestinationPath $staging -ErrorAction Stop
    $inner = Get-ChildItem $staging
    if (Test-Path $target) { Remove-Item -Recurse -Force $target }
    # Archives usually hold one top folder; move its content up so $target is the tool's root.
    if ($inner.Count -eq 1 -and $inner[0].PSIsContainer) { Move-Item $inner[0].FullName $target; Remove-Item $staging }
    else { Move-Item $staging $target }
}

# JDK 21
if (-not (Test-Path "$Jdk\bin\java.exe")) {
    $zip = Get-File "https://api.adoptium.net/v3/binary/latest/21/ga/windows/x64/jdk/hotspot/normal/eclipse" "temurin-jdk21.zip"
    Expand-Into $zip $Jdk
}
& "$Jdk\bin\java.exe" -version 2>&1 | Select-Object -First 1 | ForEach-Object { Write-Host "JDK: $_" }

# Gradle
$gradleHome = Join-Path $GradleDir "gradle-8.14.3"
if (-not (Test-Path "$gradleHome\bin\gradle.bat")) {
    $zip = Get-File "https://services.gradle.org/distributions/gradle-8.14.3-bin.zip" "gradle-8.14.3-bin.zip"
    New-Item -ItemType Directory -Force -Path $GradleDir | Out-Null
    Expand-Into $zip $gradleHome
}
$env:PATH = "$gradleHome\bin;" + $env:PATH

# Android SDK command-line tools (must live in sdk\cmdline-tools\latest)
$latest = Join-Path $Sdk "cmdline-tools\latest"
if (-not (Test-Path "$latest\bin\sdkmanager.bat")) {
    $zip = Get-File "https://dl.google.com/android/repository/commandlinetools-win-16111833_latest.zip" "cmdline-tools.zip"
    New-Item -ItemType Directory -Force -Path (Split-Path $latest) | Out-Null
    Expand-Into $zip $latest
}

# Since 2026 the command-line tools ship the "android" CLI (sdkmanager is a deprecated wrapper that only
# installs the first package). One package per call, usage metrics off.
$android = "$latest\bin\android.exe"
foreach ($pkg in @("platform-tools", "platforms/android-36", "build-tools/36.1.0")) {
    $dir = Join-Path $Sdk ($pkg -replace '/', '\')
    if (Test-Path $dir) { Write-Host "Already installed: $pkg"; continue }
    Write-Host "Installing $pkg ..." -ForegroundColor Cyan
    cmd /c "`"$android`" --no-metrics --sdk=`"$Sdk`" sdk install $pkg 2>&1" | Select-Object -Last 2
    if (-not (Test-Path $dir)) { throw "Couldn't install $pkg" }
}

Write-Host ""
Write-Host "Android toolchain ready in $AndRoot" -ForegroundColor Green
