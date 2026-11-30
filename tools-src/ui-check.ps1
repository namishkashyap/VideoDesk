# Dev helper: launches TubeSaver with a link, dismisses the first-run notice, and saves window
# screenshots to .build\screens so the UI can be checked without clicking through it by hand.
param([string]$Url = "https://www.youtube.com/playlist?list=PLBCF2DAC6FFB574DE", [string]$Theme = "")
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$app = Join-Path $root "app\TubeSaver.exe"
$out = Join-Path $root ".build\screens"
New-Item -ItemType Directory -Force $out | Out-Null

Add-Type @"
using System; using System.Runtime.InteropServices;
public static class Win {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string t);
}
"@
Add-Type -AssemblyName System.Drawing

function Save-Shot([IntPtr]$h, [string]$name) {
    $r = New-Object Win+RECT
    [Win]::GetWindowRect($h, [ref]$r) | Out-Null
    $w = $r.R - $r.L; $hgt = $r.B - $r.T
    $bmp = New-Object System.Drawing.Bitmap $w, $hgt
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $hdc = $g.GetHdc(); [Win]::PrintWindow($h, $hdc, 2) | Out-Null; $g.ReleaseHdc($hdc); $g.Dispose()
    $path = Join-Path $out "$name.png"; $bmp.Save($path); $bmp.Dispose()
    Write-Host "saved $path"
}

$p = Start-Process $app -ArgumentList $Url -PassThru
Start-Sleep -Seconds 3
$notice = [Win]::FindWindow($null, "Before you start")
if ($notice -ne [IntPtr]::Zero) {
    Save-Shot $notice "0-notice"
    [Win]::SetForegroundWindow($notice) | Out-Null
    (New-Object -ComObject WScript.Shell).SendKeys("{ENTER}")
}
Start-Sleep -Seconds 9
$p.Refresh()
Save-Shot $p.MainWindowHandle "1-home"
$p.Id
