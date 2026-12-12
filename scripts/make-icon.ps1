# Draws PlanDeck's icon (a purple calendar page with two rings and a warm tick) as icon-256.png + a multi-size icon.ico.
param([string]$Out = (Join-Path $PSScriptRoot '..\PlanDeck\Assets'))
Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'

function New-Frame([int]$s) {
  $bmp = New-Object System.Drawing.Bitmap $s, $s
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.SmoothingMode = 'AntiAlias'; $g.Clear([System.Drawing.Color]::Transparent)
  $f = $s / 256.0
  function RoundRect($x, $y, $w, $h, $r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $p.AddArc([float]$x, [float]$y, [float]($r * 2), [float]($r * 2), 180, 90)
    $p.AddArc([float]($x + $w - $r * 2), [float]$y, [float]($r * 2), [float]($r * 2), 270, 90)
    $p.AddArc([float]($x + $w - $r * 2), [float]($y + $h - $r * 2), [float]($r * 2), [float]($r * 2), 0, 90)
    $p.AddArc([float]$x, [float]($y + $h - $r * 2), [float]($r * 2), [float]($r * 2), 90, 90)
    $p.CloseFigure(); $p
  }
  # the calendar page: a purple rounded square filling the icon
  $page = RoundRect (10 * $f) (22 * $f) (236 * $f) (224 * $f) (44 * $f)
  $p0 = New-Object System.Drawing.PointF 0, 0
  $p1 = New-Object System.Drawing.PointF 0, ([float](256 * $f))
  $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush $p0, $p1, ([System.Drawing.Color]::FromArgb(255, 0x9A, 0x82, 0xFF)), ([System.Drawing.Color]::FromArgb(255, 0x62, 0x3F, 0xF0))
  $g.FillPath($grad, $page)
  # its top band, a little darker
  $g.SetClip($page)
  $band = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(70, 0x10, 0x08, 0x40))
  $g.FillRectangle($band, [float]0, [float](22 * $f), [float]$s, [float](58 * $f))
  $g.ResetClip()
  # two rings
  $ring = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 0xF2, 0xF2, 0xF7))
  foreach ($cx in 76, 180) { $r = RoundRect (($cx - 12) * $f) (6 * $f) (24 * $f) (52 * $f) (12 * $f); $g.FillPath($ring, $r) }
  # a warm tick
  if ($s -ge 24) { $w = [float](30 * $f) } else { $w = [float](36 * $f) }
  $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 0xFF, 0xD3, 0x6E)), $w
  $pen.StartCap = 'Round'; $pen.EndCap = 'Round'; $pen.LineJoin = 'Round'
  $pts = @((New-Object System.Drawing.PointF ([float](70 * $f)), ([float](156 * $f))),
           (New-Object System.Drawing.PointF ([float](112 * $f)), ([float](196 * $f))),
           (New-Object System.Drawing.PointF ([float](190 * $f)), ([float](112 * $f))))
  $g.DrawLines($pen, [System.Drawing.PointF[]]$pts)
  $g.Dispose(); $bmp
}

$big = New-Frame 256; $big.Save((Join-Path $Out 'icon-256.png'), [System.Drawing.Imaging.ImageFormat]::Png)
$sizes = 16, 24, 32, 48, 64, 128, 256
$pngs = foreach ($s in $sizes) { $ms = New-Object IO.MemoryStream; (New-Frame $s).Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); ,$ms.ToArray() }
$fs = [IO.File]::Create((Join-Path $Out 'icon.ico')); $w = New-Object IO.BinaryWriter $fs
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
  $d = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
  $w.Write([byte]$d); $w.Write([byte]$d); $w.Write([byte]0); $w.Write([byte]0); $w.Write([uint16]1); $w.Write([uint16]32)
  $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$offset); $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Close()
"icon written to $Out"
