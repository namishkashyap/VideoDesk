<#
  Builds VideoDesk into .\app (VideoDesk.exe + tools\yt-dlp.exe).
  With -Installer it also builds .\dist\VideoDesk-Setup-<version>.exe.

  Everything the build touches stays inside this folder: the .NET CLI home, the NuGet
  package caches and the temp directory are redirected to .\.build, so nothing is written
  to the user profile on the system drive.

  Usage:   powershell -ExecutionPolicy Bypass -File .\build.ps1
           powershell -ExecutionPolicy Bypass -File .\build.ps1 -Installer
#>
param(
    [string]$Configuration = "Release",
    [switch]$Installer
)

$ErrorActionPreference = "Stop"
$Root  = $PSScriptRoot
$Build = Join-Path $Root ".build"
$App   = Join-Path $Root "app"
$Dist  = Join-Path $Root "dist"

foreach ($d in @("$Build\dotnet-home", "$Build\nuget\packages", "$Build\nuget\http-cache", "$Build\nuget\plugins-cache", "$Build\tmp", "$App\tools")) {
    New-Item -ItemType Directory -Force -Path $d | Out-Null
}

$env:DOTNET_CLI_HOME                    = "$Build\dotnet-home"
$env:NUGET_PACKAGES                     = "$Build\nuget\packages"
$env:NUGET_HTTP_CACHE_PATH              = "$Build\nuget\http-cache"
$env:NUGET_PLUGINS_CACHE_PATH           = "$Build\nuget\plugins-cache"
$env:DOTNET_CLI_TELEMETRY_OPTOUT        = "1"
$env:DOTNET_NOLOGO                      = "1"
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE  = "1"
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = "false"
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH    = "false"
$env:MSBUILDDISABLENODEREUSE            = "1"
$env:TEMP                               = "$Build\tmp"
$env:TMP                                = "$Build\tmp"

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw "The .NET SDK (10 or newer) is required: https://dotnet.microsoft.com/download"
}

$project = "$Root\src\TubeSaver\TubeSaver.csproj"
$version = ([xml](Get-Content $project)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1

# 1. Portable app (framework-dependent: needs the .NET 10 Desktop Runtime, which this PC has).
Write-Host "Publishing VideoDesk $version ($Configuration) to $App ..." -ForegroundColor Cyan
& dotnet publish $project -c $Configuration -o $App `
    -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=none -nodeReuse:false
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

$ytdlp = Join-Path $App "tools\yt-dlp.exe"
if (-not (Test-Path $ytdlp)) {
    Write-Host "Downloading yt-dlp.exe ..." -ForegroundColor Cyan
    Invoke-WebRequest -UseBasicParsing "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe" -OutFile $ytdlp
}
Write-Host "Done: $App\VideoDesk.exe" -ForegroundColor Green

if (-not $Installer) { return }

# 2. Installer payload: a self-contained build, so the target PC doesn't need .NET installed.
$payload    = Join-Path $Build "payload"
$payloadApp = Join-Path $payload "app"
$payloadZip = Join-Path $payload "payload.zip"
if (Test-Path $payload) { Remove-Item -Recurse -Force $payload }
New-Item -ItemType Directory -Force -Path "$payloadApp\tools" | Out-Null

Write-Host ""
Write-Host "Publishing self-contained VideoDesk for the installer ..." -ForegroundColor Cyan
& dotnet publish $project -c $Configuration -o $payloadApp `
    -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -nodeReuse:false
if ($LASTEXITCODE -ne 0) { throw "self-contained publish failed ($LASTEXITCODE)" }
Copy-Item $ytdlp "$payloadApp\tools\yt-dlp.exe"

Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($payloadApp, $payloadZip, [System.IO.Compression.CompressionLevel]::Optimal, $false)

# 3. Setup.exe (.NET Framework 4.8) with the payload embedded.
Write-Host ""
Write-Host "Building VideoDesk-Setup ..." -ForegroundColor Cyan
$setupOut = Join-Path $Build "setup-out"
& dotnet build "$Root\src\TubeSaver.Setup\TubeSaver.Setup.csproj" -c $Configuration -o $setupOut `
    "-p:PayloadZip=$payloadZip" "-p:Version=$version" -nodeReuse:false
if ($LASTEXITCODE -ne 0) { throw "Setup build failed ($LASTEXITCODE)" }

New-Item -ItemType Directory -Force -Path $Dist | Out-Null
$setupExe = Join-Path $Dist "VideoDesk-Setup-$version.exe"
Copy-Item "$setupOut\VideoDesk-Setup.exe" $setupExe -Force
$mb = [math]::Round((Get-Item $setupExe).Length / 1MB, 1)
Write-Host "Done: $setupExe ($mb MB)" -ForegroundColor Green
