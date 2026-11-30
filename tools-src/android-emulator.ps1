<#
  Starts the test emulator (Android 15, created in .build\android\home\.android\avd) and installs the
  x86_64 release APK. The emulator writes a console token into the user profile, so the profile
  folder is pointed at .build\android\home for this process too.

    powershell -ExecutionPolicy Bypass -File tools-src\android-emulator.ps1            # windowed
    powershell -ExecutionPolicy Bypass -File tools-src\android-emulator.ps1 -Headless  # no window
#>
param([switch]$Headless)
$ErrorActionPreference = "Continue"
. (Join-Path $PSScriptRoot "android-env.ps1")
$env:JAVA_TOOL_OPTIONS = $null
$env:ANDROID_AVD_HOME = "$UserHome\.android\avd"
$env:USERPROFILE = $UserHome
$env:HOME = $UserHome

$emuArgs = @("-avd", "vd35", "-no-audio", "-no-boot-anim", "-no-snapshot", "-gpu", "swiftshader_indirect", "-memory", "3072")
if ($Headless) { $emuArgs += "-no-window" }
Start-Process -FilePath "$Sdk\emulator\emulator.exe" -ArgumentList $emuArgs -WindowStyle Hidden | Out-Null

$deadline = (Get-Date).AddMinutes(6)
do { Start-Sleep 5; $boot = (cmd /c "adb shell getprop sys.boot_completed 2>&1") } while ((Get-Date) -lt $deadline -and "$boot".Trim() -ne "1")
if ("$boot".Trim() -ne "1") { throw "The emulator didn't boot within 6 minutes." }

$apk = Get-ChildItem (Join-Path $Root "dist\android") -Filter "VideoDesk-*-x86_64.apk" | Select-Object -First 1
if ($apk) {
    & adb install -r $apk.FullName
    & adb shell monkey -p app.videodesk -c android.intent.category.LAUNCHER 1 | Out-Null
}
Write-Host "Emulator running. Stop it with: adb emu kill" -ForegroundColor Green
