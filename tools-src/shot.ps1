# Dev helper: screenshot TubeSaver's windows from the screen (works with WPF GPU rendering).
#   shot.ps1 -Name home [-Enter] [-Keys "^{TAB}"]
param([string]$Name = "shot", [switch]$Enter, [string]$Keys = "", [int]$Wait = 1, [string]$Process = "VideoDesk")
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root ".build\screens"
New-Item -ItemType Directory -Force $out | Out-Null
Add-Type @"
using System; using System.Text; using System.Runtime.InteropServices; using System.Collections.Generic;
public static class W2 {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  public delegate bool EnumProc(IntPtr h, IntPtr p);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc f, IntPtr p);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int s);
  public static List<IntPtr> For(uint pid) {
    var l = new List<IntPtr>();
    EnumWindows((h, p) => { uint q; GetWindowThreadProcessId(h, out q); if (q == pid && IsWindowVisible(h)) l.Add(h); return true; }, IntPtr.Zero);
    return l;
  }
  public static string Title(IntPtr h) { var s = new StringBuilder(256); GetWindowText(h, s, 256); return s.ToString(); }
}
"@
Add-Type -AssemblyName System.Drawing
$proc = Get-Process $Process -ErrorAction Stop | Select-Object -First 1
$wins = [W2]::For([uint32]$proc.Id)
$target = $wins | Where-Object { [W2]::Title($_) -ne "" } | Select-Object -First 1
foreach ($h in $wins) { Write-Host ("window: '{0}'" -f [W2]::Title($h)) }
[W2]::ShowWindow($target, 9) | Out-Null
[W2]::SetForegroundWindow($target) | Out-Null
Start-Sleep -Milliseconds 600
if ($Enter) { (New-Object -ComObject WScript.Shell).SendKeys("{ENTER}"); Start-Sleep -Seconds $Wait }
if ($Keys) { (New-Object -ComObject WScript.Shell).SendKeys($Keys); Start-Sleep -Seconds $Wait }
$wins = [W2]::For([uint32]$proc.Id)
$target = $wins | Where-Object { [W2]::Title($_) -ne "" } | Select-Object -First 1
[W2]::SetForegroundWindow($target) | Out-Null
Start-Sleep -Milliseconds 400
$r = New-Object W2+RECT
[W2]::DwmGetWindowAttribute($target, 9, [ref]$r, 16) | Out-Null
$bmp = New-Object System.Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($r.L, $r.T, 0, 0, $bmp.Size)
$g.Dispose()
$path = Join-Path $out "$Name.png"; $bmp.Save($path); $bmp.Dispose()
Write-Host "saved $path ('$([W2]::Title($target))')"
