# Draws Sweepling's icon (a wizard with a broom) and writes src\Sweepling\Sweepling.ico plus a preview PNG.
# Run from anywhere:  powershell -ExecutionPolicy Bypass -File tools\make-icon.ps1
param([string]$Out = (Join-Path $PSScriptRoot '..\src\Sweepling\Sweepling.ico'), [string]$Preview = (Join-Path $PSScriptRoot 'icon-preview.png'))
Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'

function C($hex, $a = 255) { $c = [Drawing.ColorTranslator]::FromHtml($hex); [Drawing.Color]::FromArgb($a, $c) }
function P([float[]]$xy) { $pts = for ($i = 0; $i -lt $xy.Length; $i += 2) { New-Object Drawing.PointF $xy[$i], $xy[$i + 1] }; [Drawing.PointF[]]$pts }

# Everything is drawn on a 256 x 256 grid and scaled. Small sizes drop fine detail.
function Draw([int]$size) {
    $bmp = New-Object Drawing.Bitmap $size, $size, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'; $g.InterpolationMode = 'HighQualityBicubic'
    $g.ScaleTransform($size / 256, $size / 256)
    $small = $size -le 32

    # Round night-sky badge
    $bg = New-Object Drawing.Drawing2D.LinearGradientBrush (New-Object Drawing.PointF 0, 0), (New-Object Drawing.PointF 0, 256), (C '#2b8fb0'), (C '#123a5e')
    $g.FillEllipse($bg, 4, 4, 248, 248)
    if (-not $small) {
        $star = New-Object Drawing.SolidBrush (C '#fff3b0' 200)
        foreach ($s in @(@(40, 70, 5), @(62, 40, 3), @(205, 120, 4), @(220, 86, 3), @(196, 40, 3))) { $g.FillEllipse($star, $s[0], $s[1], $s[2] * 2, $s[2] * 2) }
    }

    # Broom, behind the wizard: handle from upper right to lower left, bristles sweeping at the bottom left
    $handle = New-Object Drawing.Pen (C '#8a5a2b'), ($(if ($small) { 16 } else { 11 }))
    $handle.StartCap = 'Round'; $handle.EndCap = 'Round'
    $g.DrawLine($handle, 222, 52, 92, 182)
    $bristle = New-Object Drawing.SolidBrush (C '#f2b632')
    $g.FillPolygon($bristle, (P @(78, 170, 104, 196, 70, 246, 40, 236, 24, 214)))
    $tie = New-Object Drawing.Pen (C '#b5452f'), 8
    $g.DrawLine($tie, 76, 168, 106, 196)
    if (-not $small) {
        $line = New-Object Drawing.Pen (C '#c98a1a'), 3
        foreach ($l in @(@(84, 184, 50, 232), @(92, 190, 66, 240), @(78, 180, 36, 222))) { $g.DrawLine($line, $l[0], $l[1], $l[2], $l[3]) }
        # Sparkles of swept dust
        $dust = New-Object Drawing.SolidBrush (C '#fff3b0' 230)
        foreach ($d in @(@(22, 192, 7), @(40, 180, 5), @(14, 222, 4))) { $g.FillEllipse($dust, $d[0], $d[1], $d[2], $d[2]) }
    }

    # Beard (behind the face's lower half)
    $beard = New-Object Drawing.Drawing2D.GraphicsPath
    $beard.AddBezier(86, 142, 80, 185, 102, 222, 128, 236)
    $beard.AddBezier(128, 236, 154, 222, 176, 185, 170, 142)
    $beard.CloseFigure()
    $g.FillPath((New-Object Drawing.SolidBrush (C '#f4f1ea')), $beard)
    $g.DrawPath((New-Object Drawing.Pen (C '#b9b3c9'), 3), $beard)

    # Face
    $g.FillEllipse((New-Object Drawing.SolidBrush (C '#f6c79e')), 96, 112, 64, 54)
    $eye = New-Object Drawing.SolidBrush (C '#2a1f3d')
    $g.FillEllipse($eye, 111, 130, 9, 10); $g.FillEllipse($eye, 136, 130, 9, 10)
    $g.FillEllipse((New-Object Drawing.SolidBrush (C '#e8a07a')), 121, 140, 14, 12)   # nose
    # Moustache
    $mo = New-Object Drawing.SolidBrush (C '#f4f1ea')
    $g.FillEllipse($mo, 102, 148, 28, 14); $g.FillEllipse($mo, 126, 148, 28, 14)

    # Hat: tall cone with a floppy tip, brim, gold band and stars
    $hat = New-Object Drawing.Drawing2D.GraphicsPath
    $hat.AddLine(78, 116, 118, 40)
    $hat.AddBezier(118, 40, 126, 18, 150, 8, 182, 20)
    $hat.AddBezier(182, 20, 160, 26, 146, 44, 150, 60)
    $hat.AddLine(150, 60, 180, 116)
    $hat.CloseFigure()
    $hatBrush = New-Object Drawing.Drawing2D.LinearGradientBrush (New-Object Drawing.PointF 80, 0), (New-Object Drawing.PointF 180, 0), (C '#8a63ff'), (C '#5634d6')
    $g.FillPath($hatBrush, $hat)
    $g.FillRectangle((New-Object Drawing.SolidBrush (C '#f2b632')), 84, 100, 90, 12)    # band
    $g.FillEllipse((New-Object Drawing.SolidBrush (C '#6a45ea')), 56, 106, 146, 26)    # brim
    $g.DrawEllipse((New-Object Drawing.Pen (C '#2e1a8a'), 3), 56, 106, 146, 26)
    $gold = New-Object Drawing.SolidBrush (C '#ffd84a')
    if (-not $small) {
        foreach ($s in @(@(118, 70, 12), @(138, 86, 8), @(104, 92, 7))) {
            $x = $s[0]; $y = $s[1]; $r = $s[2]
            $g.FillPolygon($gold, (P @($x, ($y - $r), ($x + $r / 3), ($y - $r / 3), ($x + $r), $y, ($x + $r / 3), ($y + $r / 3), $x, ($y + $r), ($x - $r / 3), ($y + $r / 3), ($x - $r), $y, ($x - $r / 3), ($y - $r / 3))))
        }
    }
    $g.FillEllipse($gold, 174, 14, 16, 16)    # pom on the tip

    $g.Dispose()
    return $bmp
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$frames = foreach ($s in $sizes) {
    $b = Draw $s
    if ($s -ge 128) {
        $ms = New-Object IO.MemoryStream; $b.Save($ms, [Drawing.Imaging.ImageFormat]::Png); , $ms.ToArray()
    } else {
        # Classic 32-bit DIB frame (BGRA, bottom-up) plus an empty AND mask: every Windows API reads these.
        $ms = New-Object IO.MemoryStream; $w = New-Object IO.BinaryWriter $ms
        $w.Write([int]40); $w.Write([int]$s); $w.Write([int]($s * 2)); $w.Write([int16]1); $w.Write([int16]32)
        $w.Write([int]0); $w.Write([int]0); $w.Write([int]0); $w.Write([int]0); $w.Write([int]0); $w.Write([int]0)
        for ($y = $s - 1; $y -ge 0; $y--) { for ($x = 0; $x -lt $s; $x++) { $p = $b.GetPixel($x, $y); $w.Write([byte]$p.B); $w.Write([byte]$p.G); $w.Write([byte]$p.R); $w.Write([byte]$p.A) } }
        $maskRow = [int]([math]::Ceiling($s / 32.0) * 4)
        $w.Write((New-Object byte[] ($maskRow * $s)))
        $w.Flush(); , $ms.ToArray()
    }
    $b.Dispose()
}

$fs = [IO.File]::Create([IO.Path]::GetFullPath($Out)); $w = New-Object IO.BinaryWriter $fs
$w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $d = $frames[$i]
    $w.Write([byte]($(if ($s -ge 256) { 0 } else { $s }))); $w.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
    $w.Write([byte]0); $w.Write([byte]0); $w.Write([int16]1); $w.Write([int16]32); $w.Write([int]$d.Length); $w.Write([int]$offset)
    $offset += $d.Length
}
foreach ($d in $frames) { $w.Write($d) }
$w.Close()

# Preview: every size side by side on light and dark backgrounds
$pv = New-Object Drawing.Bitmap 760, 300
$g = [Drawing.Graphics]::FromImage($pv); $g.Clear((C '#f3f3f3')); $g.FillRectangle((New-Object Drawing.SolidBrush (C '#202020')), 0, 150, 760, 150)
$x = 10
foreach ($s in 256, 64, 48, 32, 24, 16) {
    $b = Draw $s
    if ($s -eq 256) { $g.DrawImage($b, 10, 10, 128, 128); $g.DrawImage($b, 10, 160, 128, 128); $x = 160 }
    else { $g.DrawImage($b, $x, 20); $g.DrawImage($b, $x, 170); $x += $s + 30 }
    $b.Dispose()
}
# 4x zoom of the 16 px tray size so it can be judged
$t = Draw 16; $g.InterpolationMode = 'NearestNeighbor'; $g.DrawImage($t, 600, 20, 64, 64); $g.DrawImage($t, 600, 170, 64, 64); $t.Dispose()
$g.Dispose(); $pv.Save([IO.Path]::GetFullPath($Preview), [Drawing.Imaging.ImageFormat]::Png)
"Wrote $Out"
