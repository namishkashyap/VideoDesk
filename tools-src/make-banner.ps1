# Builds docs\banner.png, the picture at the top of README.md, from the real app screenshots in docs\screenshots.
#   powershell -ExecutionPolicy Bypass -File tools-src\make-banner.ps1
param(
    [string]$Desktop = "windows-advanced.png",
    [string]$Phone = "android-home.png"
)
Add-Type -AssemblyName System.Drawing
$root = Split-Path $PSScriptRoot -Parent
$shots = Join-Path $root "docs\screenshots"
$out = Join-Path $root "docs\banner.png"

$W = 1600; $H = 860
$bmp = New-Object System.Drawing.Bitmap $W, $H
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = "AntiAlias"; $g.InterpolationMode = "HighQualityBicubic"; $g.TextRenderingHint = "AntiAliasGridFit"
$C = { param($a, $r, $gr, $b) [System.Drawing.Color]::FromArgb($a, $r, $gr, $b) }

function New-Round([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $p.AddArc($x, $y, $r * 2, $r * 2, 180, 90)
    $p.AddArc($x + $w - $r * 2, $y, $r * 2, $r * 2, 270, 90)
    $p.AddArc($x + $w - $r * 2, $y + $h - $r * 2, $r * 2, $r * 2, 0, 90)
    $p.AddArc($x, $y + $h - $r * 2, $r * 2, $r * 2, 90, 90)
    $p.CloseFigure(); return $p
}

# Background: deep indigo gradient with a soft glow behind the screenshots.
$bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush ((New-Object System.Drawing.Point 0, 0), (New-Object System.Drawing.Point $W, $H), (& $C 255 16 14 34), (& $C 255 40 30 100))
$g.FillRectangle($bg, 0, 0, $W, $H)
$glow = New-Object System.Drawing.Drawing2D.GraphicsPath
$glow.AddEllipse(560, 40, 1100, 820)
$gb = New-Object System.Drawing.Drawing2D.PathGradientBrush $glow
$gb.CenterColor = & $C 110 124 92 255; $gb.SurroundColors = @(& $C 0 124 92 255)
$g.FillPath($gb, $glow)

function Draw-Shot([string]$file, [single]$x, [single]$y, [single]$w, [single]$radius) {
    $img = [System.Drawing.Image]::FromFile((Join-Path $shots $file))
    $h = [single]($w * $img.Height / $img.Width)
    for ($i = 1; $i -le 8; $i++) {
        $s = New-Round ($x - $i * 2 + 6) ($y - $i * 2 + 18) ($w + $i * 4) ($h + $i * 4) ($radius + $i * 2)
        $g.FillPath((New-Object System.Drawing.SolidBrush (& $C 14 0 0 0)), $s)
    }
    $clip = New-Round $x $y $w $h $radius
    $g.SetClip($clip); $g.DrawImage($img, $x, $y, $w, $h); $g.ResetClip()
    $g.DrawPath((New-Object System.Drawing.Pen (& $C 70 255 255 255), 1.5), $clip)
    $img.Dispose()
}
Draw-Shot $Desktop 740 120 810 12
Draw-Shot $Phone 570 272 262 28

# App icon: indigo rounded square with a white down arrow (same as the app icon).
$ix = 84; $iy = 230; $is = 84
$g.FillPath((New-Object System.Drawing.SolidBrush (& $C 255 124 92 255)), (New-Round $ix $iy $is $is 20))
$pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::White), 8
$pen.StartCap = "Round"; $pen.EndCap = "Round"; $pen.LineJoin = "Round"
$cx = $ix + $is / 2
$g.DrawLine($pen, $cx, $iy + 20, $cx, $iy + 62)
$g.DrawLines($pen, [System.Drawing.PointF[]]@((New-Object System.Drawing.PointF ($cx - 17), ($iy + 45)), (New-Object System.Drawing.PointF $cx, ($iy + 62)), (New-Object System.Drawing.PointF ($cx + 17), ($iy + 45))))

$white = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::White)
$soft = New-Object System.Drawing.SolidBrush (& $C 255 196 192 230)
$g.DrawString("VideoDesk", (New-Object System.Drawing.Font "Segoe UI", 46, ([System.Drawing.FontStyle]::Bold)), $white, 80, 330)
$g.DrawString("Download YouTube videos, audio,`ntranscripts and thumbnails.", (New-Object System.Drawing.Font "Segoe UI", 19), $soft, 84, 425)

# Platform chips.
$chipFont = New-Object System.Drawing.Font "Segoe UI Semibold", 14
$x = 86
foreach ($label in "Windows", "Android") {
    $tw = $g.MeasureString($label, $chipFont).Width
    $chip = New-Round $x 535 ($tw + 26) 38 19
    $g.FillPath((New-Object System.Drawing.SolidBrush (& $C 60 124 92 255)), $chip)
    $g.DrawPath((New-Object System.Drawing.Pen (& $C 160 160 140 255), 1.2), $chip)
    $g.DrawString($label, $chipFont, $white, $x + 12, 541)
    $x += $tw + 40
}
$g.DrawString("A fun side project, made for testing and learning.", (New-Object System.Drawing.Font "Segoe UI", 13, ([System.Drawing.FontStyle]::Italic)), (New-Object System.Drawing.SolidBrush (& $C 255 150 146 190)), 84, 610)

$g.Dispose()
New-Item -ItemType Directory -Force (Split-Path $out) | Out-Null
$bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
Write-Host "saved $out"
