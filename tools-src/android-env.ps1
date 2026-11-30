<#
  Dot-source this ( . .\tools-src\android-env.ps1 ) to point Java, Gradle, the Android SDK, adb and every
  cache/temp folder they use at .build\android inside this project, so nothing is written to C:.
#>
$Root    = Split-Path $PSScriptRoot -Parent
$AndRoot = Join-Path $Root ".build\android"
$Jdk     = Join-Path $AndRoot "jdk"
$Sdk     = Join-Path $AndRoot "sdk"
$GradleDir = Join-Path $AndRoot "gradle"
$UserHome  = Join-Path $AndRoot "home"          # stands in for C:\Users\<you> for these tools
$Tmp       = Join-Path $AndRoot "tmp"

foreach ($d in @($AndRoot, $UserHome, "$UserHome\.android", $Tmp)) { New-Item -ItemType Directory -Force -Path $d | Out-Null }

$env:JAVA_HOME          = $Jdk
$env:ANDROID_HOME       = $Sdk
$env:ANDROID_SDK_ROOT   = $Sdk
$env:ANDROID_USER_HOME  = "$UserHome\.android"   # avd, adb keys, analytics
$env:ANDROID_SDK_HOME   = $UserHome               # older tools: parent of .android
$env:ANDROID_EMULATOR_HOME = "$UserHome\.android"
$env:GRADLE_USER_HOME   = "$UserHome\.gradle"
$env:KONAN_DATA_DIR     = "$UserHome\.konan"
$env:TEMP               = $Tmp
$env:TMP                = $Tmp
# Every JVM (Gradle, Kotlin, sdkmanager) sees this folder as its home and temp directory.
$env:JAVA_TOOL_OPTIONS  = "-Duser.home=`"$UserHome`" -Djava.io.tmpdir=`"$Tmp`" -Dfile.encoding=UTF-8"
$env:GRADLE_OPTS        = "-Dorg.gradle.daemon=false"

$paths = @("$Jdk\bin", "$Sdk\platform-tools", "$Sdk\cmdline-tools\latest\bin", (Get-ChildItem $GradleDir -Directory -ErrorAction SilentlyContinue | Select-Object -First 1 | ForEach-Object { "$($_.FullName)\bin" }))
$env:PATH = (($paths | Where-Object { $_ }) -join ";") + ";" + $env:PATH
