# Draws StormKeeper's branding from branding\stormkeeper-mark.svg: the icons in src\, and the other pictures in branding\ (the icon, the
# mark, the logo, the README's banner, and the picture GitHub shows with a link). Run it again only to change them.
# The mark is a castle cut by StormAmp's bolt, drawn by Codex to go with StormAmp's own; the colours and the heavy lettering are
# StormAmp's too. "-dark" is for a light background. Needs Windows' Impact font.
Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$out = "$root\branding"; New-Item -ItemType Directory -Force $out | Out-Null
$orange = [Drawing.Color]::FromArgb(0xE5, 0xA0, 0x0D); $ink = [Drawing.Color]::FromArgb(0x1C, 0x1A, 0x16); $white = [Drawing.Color]::White

# The svg's two shapes (its paths only use M, L, C and Z, all absolute).
function Shape($id) {
    $d = ([xml](Get-Content "$out\stormkeeper-mark.svg" -Raw)).svg.path | Where-Object id -eq $id | ForEach-Object d
    $p = [Drawing.Drawing2D.GraphicsPath]::new([Drawing.Drawing2D.FillMode]::Winding); $at = $null
    foreach ($m in [regex]::Matches($d, '([MLCZ])([^MLCZ]*)')) {
        $n = @([regex]::Matches($m.Groups[2].Value, '-?[\d.]+') | ForEach-Object { [single]::Parse($_.Value, [cultureinfo]::InvariantCulture) })
        switch ($m.Groups[1].Value) {
            'M' { $p.StartFigure(); $at = $n }
            'L' { $p.AddLine($at[0], $at[1], $n[0], $n[1]); $at = $n }
            'C' { $p.AddBezier($at[0], $at[1], $n[0], $n[1], $n[2], $n[3], $n[4], $n[5]); $at = $n[4..5] }
            'Z' { $p.CloseFigure() }
        }
    }
    , $p
}
$castle = Shape 'castle'; $bolt = Shape 'bolt'

function Canvas($w, $h) { $b = [Drawing.Bitmap]::new([int]$w, [int]$h); $g = [Drawing.Graphics]::FromImage($b); $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'; $g.InterpolationMode = 'HighQualityBicubic'; $b, $g }

# The mark in its own 1024 square, see-through.
function Mark($size, $colour) {
    $big = [Math]::Max(1024, $size * 4)
    $b, $g = Canvas $big $big
    $g.ScaleTransform($big / 1024, $big / 1024)
    $g.FillPath([Drawing.SolidBrush]::new($colour), $castle)
    $g.FillPath([Drawing.SolidBrush]::new($orange), $bolt)
    $g.Dispose()
    $s, $g = Canvas $size $size
    $g.DrawImage($b, 0, 0, [int]$size, [int]$size); $g.Dispose(); $b.Dispose()
    $s
}

function Icon($size) {
    $b, $g = Canvas $size $size
    $e = $size / 1024; $d = 400 * $e; $far = $size - $d
    $p = [Drawing.Drawing2D.GraphicsPath]::new(); $p.AddArc(0, 0, $d, $d, 180, 90); $p.AddArc($far, 0, $d, $d, 270, 90); $p.AddArc($far, $far, $d, $d, 0, 90); $p.AddArc(0, $far, $d, $d, 90, 90); $p.CloseFigure()
    $g.FillPath([Drawing.SolidBrush]::new($ink), $p)
    $m = Mark 1024 $white
    $g.DrawImage($m, [Drawing.RectangleF]::new(0, 0, $size, $size)); $m.Dispose(); $g.Dispose()
    $b
}

# STORM in one colour and KEEPER in orange, as STORMAMP is. Returns how wide it is.
function Word($g, $x, $y, $height, $first, [switch]$Measure) {
    $f = [Drawing.FontFamily]::new('Impact')
    foreach ($c in 'STORMKEEPER'.ToCharArray()) {
        $p = [Drawing.Drawing2D.GraphicsPath]::new()
        $p.AddString([string]$c, $f, 0, 1000, [Drawing.PointF]::new(0, 0), [Drawing.StringFormat]::GenericTypographic)
        $r = $p.GetBounds()
        if (-not $scale) { $q = [Drawing.Drawing2D.GraphicsPath]::new(); $q.AddString('E', $f, 0, 1000, [Drawing.PointF]::new(0, 0), [Drawing.StringFormat]::GenericTypographic); $cap = $q.GetBounds(); $scale = $height / $cap.Height; $n = 0; $x0 = $x }
        if (-not $Measure) {
            $m = [Drawing.Drawing2D.Matrix]::new(); $m.Translate($x, $y); $m.Scale($scale, $scale); $m.Translate(-$r.X, -$cap.Y); $p.Transform($m)
            $g.FillPath([Drawing.SolidBrush]::new($(if ($n -lt 5) { $first } else { $orange })), $p)
        }
        $x += $r.Width * $scale + $height * 0.085; $n++
    }
    $x - $x0 - $height * 0.085
}

function Save($b, $name) { $b.Save("$out\$name", [Drawing.Imaging.ImageFormat]::Png); $b.Dispose() }

Save (Icon 1024) 'stormkeeper-icon-1024.png'
foreach ($v in @{ end = ''; ink = $white }, @{ end = '-dark'; ink = $ink }) {
    Save (Mark 1024 $v.ink) "stormkeeper-mark$($v.end).png"
    $b, $g = Canvas 1200 860
    $m = Mark 640 $v.ink; $g.DrawImage($m, 280, 0, 640, 640); $m.Dispose()
    $w = Word $g 0 0 150 $v.ink -Measure
    [void](Word $g ((1200 - $w) / 2) 650 150 $v.ink); $g.Dispose()
    Save $b "stormkeeper-logo$($v.end).png"
}

function Banner($w, $h, $mark, $letters, $name) {
    $b, $g = Canvas $w $h
    $g.Clear($ink)
    $wide = Word $g 0 0 $letters $white -Measure
    # (the mark is 63.5% of its square, from 18.3% in and 14% down; its tower is 69% high, and the name is centred on that)
    $gap = $mark * 0.16; $x = ($w - 0.635 * $mark - $gap - $wide) / 2; $top = ($h - 0.69 * $mark) / 2
    $m = Mark $mark $white; $g.DrawImage($m, [int]($x - 0.183 * $mark), [int]($top - 0.14 * $mark), $mark, $mark); $m.Dispose()
    [void](Word $g ($x + 0.635 * $mark + $gap) (($h - $letters) / 2) $letters $white); $g.Dispose()
    Save $b $name
}
Banner 1280 320 260 124 'stormkeeper-banner.png'
Banner 1280 640 330 124 'stormkeeper-social.png'

# The small ones, up to 48 dots, are just the castle and the bolt, as large as they'll go, with nothing behind them (as StormDock's
# are). The castle's straight edges are put on whole dots, so they're sharp, and the gap round the bolt is
# see-through and as wide as StormDock's: wider than in the svg, and more so in the tiniest.
# $edge: a thin line round it in the opposite colour, so it shows on the other background too. The dark one is true
# black, which can just be seen on Windows' dark greys, or the bolt would seem to stick out above the castle there.
Add-Type -AssemblyName PresentationCore, WindowsBase
$paths = @{}; ([xml](Get-Content "$out\stormkeeper-mark.svg" -Raw)).svg.path | ForEach-Object { $paths[$_.id] = $_.d }
function Fit($v, $from, $to) { for ($i = 1; $i -lt $from.Count - 1 -and $v -gt $from[$i]; $i++) { }; $to[$i - 1] + ($v - $from[$i - 1]) * ($to[$i] - $to[$i - 1]) / ($from[$i] - $from[$i - 1]) }
function Lines($id, $x, $toX, $y, $toY, $path = $paths[$id]) {
    $script:nth = 0
    [Windows.Media.Geometry]::Parse('F1 ' + [regex]::Replace($path, '-?[\d.]+', {
        param($m) $v = [double]::Parse($m.Value, [cultureinfo]::InvariantCulture)
        $(if ($script:nth++ % 2) { Fit $v $y $toY } else { Fit $v $x $toX }).ToString('0.####', [cultureinfo]::InvariantCulture) }))
}
function Wider($shape, $by) { $p = [Windows.Media.Pen]::new([Windows.Media.Brushes]::Black, 2 * $by); $p.MiterLimit = 3; [Windows.Media.CombinedGeometry]::new('Union', $shape, $shape.GetWidenedPathGeometry($p, .001, 'Absolute')) }
function Paint($c) { [Windows.Media.SolidColorBrush]::new([Windows.Media.Color]::FromRgb($c.R, $c.G, $c.B)) }
function Small($size, $colour, [switch]$edge) {
    $in = $(if ($edge) { [Math]::Max(1, [Math]::Round($size / 32)) } else { 0 }); $h = $size - 2 * $in
    $w = 2 * [Math]::Round(650 / 737 * $h / 2); $left = ($size - $w) / 2
    # (where the castle's straight edges are in the svg, and the dots they go to)
    $x = 187, 258, 301, 455, 524, 630, 723, 766, 837; $toX = $x | ForEach-Object { $left + [Math]::Round(($_ - 187) * $w / 650, [MidpointRounding]::AwayFromZero) }
    $y = 143, 256, 452, 510, 720, 849, 880; $toY = $y | ForEach-Object { $in + [Math]::Round(($_ - 143) * $h / 737, [MidpointRounding]::AwayFromZero) }
    $toY[5] = [Math]::Min($toY[5], $toY[6] - 1)
    # (with the dark line round it, the bolt goes on up at its own slant, to start where the line does and not a dot below)
    $bolt = $paths.bolt
    if ($edge -and $colour -ne $ink) {
        $up = $in * 737 / $h
        $bolt = $bolt.Replace('M 586.20 143.00 L 739.17 143.00', [string]::Format([cultureinfo]::InvariantCulture, 'M 586.20 143.00 L {0:0.##} {2:0.##} L {1:0.##} {2:0.##} L 739.17 143.00', (586.2 + .603 * $up), (739.17 + .617 * $up), (143 - $up)))
    }
    $b = Lines 'bolt' (187, 837) ($left, ($left + $w)) (143, 880) ($in, ($in + $h)) $bolt
    $gap = $size * $(if ($size -le 24) { .068 } else { .043 }); $around = Wider $b $gap
    $c = [Windows.Media.CombinedGeometry]::new('Exclude', (Lines 'castle' $x $toX $y $toY), $around)
    $v = [Windows.Media.DrawingVisual]::new(); $d = $v.RenderOpen()
    if ($edge) { $d.DrawGeometry((Paint $(if ($colour -eq $ink) { $white } else { [Drawing.Color]::Black })), $null, [Windows.Media.CombinedGeometry]::new('Exclude', (Wider $c $in), (Wider $b ($gap + .7)))) }      # (a little short of the gap, or a grey line shows in it)
    $d.DrawGeometry((Paint $colour), $null, $c); $d.DrawGeometry((Paint $orange), $null, $b); $d.Close()
    $t = [Windows.Media.Imaging.RenderTargetBitmap]::new($size, $size, 96, 96, [Windows.Media.PixelFormats]::Pbgra32); $t.Render($v)
    $e = [Windows.Media.Imaging.PngBitmapEncoder]::new(); $e.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($t))
    $m = [IO.MemoryStream]::new(); $e.Save($m); , $m.ToArray()
}
function Large($size) { $b = Icon $size; $m = [IO.MemoryStream]::new(); $b.Save($m, [Drawing.Imaging.ImageFormat]::Png); $b.Dispose(); , $m.ToArray() }

function SaveIcon($name, $sizes, $draw) {
    $pngs = foreach ($s in $sizes) { , (& $draw $s) }
    $o = [IO.MemoryStream]::new(); $w = [IO.BinaryWriter]::new($o); $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
    $at = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) { $n = $sizes[$i] % 256; $w.Write([byte]$n); $w.Write([byte]$n); $w.Write([byte]0); $w.Write([byte]0); $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$at); $at += $pngs[$i].Length }
    foreach ($p in $pngs) { $w.Write([byte[]]$p) }
    [IO.File]::WriteAllBytes("$root\src\$name", $o.ToArray())
}
# app.ico is the program's own, seen on any background, and light.ico the one its shortcuts have while Windows is light
# (src\Shortcuts.cs), which goes beside the program; the other two are for the tray and the window, which know what's behind them
# (src\AppIcon.cs): a white castle for dark, a black one for light.
SaveIcon 'app.ico' (16, 20, 24, 28, 32, 40, 48, 64, 128, 256) { param($s) $(if ($s -le 48) { Small $s $white -edge } else { Large $s }) }
SaveIcon 'light.ico' (16, 20, 24, 28, 32, 40, 48, 64, 128, 256) { param($s) $(if ($s -le 48) { Small $s $ink -edge } else { Large $s }) }
$all = 16, 20, 24, 28, 32, 36, 40, 48, 56, 64
SaveIcon 'small.ico' $all { param($s) Small $s $white }
SaveIcon 'small-dark.ico' $all { param($s) Small $s $ink }
