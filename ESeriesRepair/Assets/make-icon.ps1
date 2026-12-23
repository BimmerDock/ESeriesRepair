# Generates app.ico (and a PNG preview) for ESeries Repair, in the family look of the other BimmerDock apps:
# orange "E" in the top-left half, the app's own colour (turquoise) and sign (a wrench) in the bottom-right half.
# Usage (Windows PowerShell, STA):  powershell -STA -File make-icon.ps1 -OutDir .\Assets
param([string]$OutDir)
Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase
$ErrorActionPreference = 'Stop'

function New-Brush($c1, $c2) {
    $b = New-Object System.Windows.Media.LinearGradientBrush
    $b.StartPoint = New-Object System.Windows.Point(0, 0)
    $b.EndPoint = New-Object System.Windows.Point(1, 1)
    $b.GradientStops.Add((New-Object System.Windows.Media.GradientStop([System.Windows.Media.ColorConverter]::ConvertFromString($c1), 0)))
    $b.GradientStops.Add((New-Object System.Windows.Media.GradientStop([System.Windows.Media.ColorConverter]::ConvertFromString($c2), 1)))
    $b.Freeze(); $b
}

function P($x, $y) { New-Object System.Windows.Point($x, $y) }

function Render([int]$size) {
    $dv = New-Object System.Windows.Media.DrawingVisual
    $dc = $dv.RenderOpen()
    $s = $size / 256.0
    $dc.PushTransform((New-Object System.Windows.Media.ScaleTransform($s, $s)))

    $small = $size -lt 48
    $margin = if ($small) { 4 } else { 10 }
    $side = 256 - 2 * $margin
    $rect = [System.Windows.Rect]::new($margin, $margin, $side, $side)
    $clip = New-Object System.Windows.Media.RectangleGeometry($rect, 52, 52)
    $dc.PushClip($clip)

    $orange = New-Brush '#FF8A3D' '#D9480F'
    $own = New-Brush '#22D3EE' '#0E7490'
    $white = [System.Windows.Media.Brushes]::White

    # Split along the diagonal: top-left orange (E-series), bottom-right turquoise (Repair)
    $dc.DrawRectangle($own, $null, $rect)
    $tri = New-Object System.Windows.Media.StreamGeometry
    $tc = $tri.Open()
    $tc.BeginFigure((P 0 0), $true, $true)
    $tc.LineTo((P 256 0), $true, $false)
    $tc.LineTo((P 0 256), $true, $false)
    $tc.Close()
    $dc.DrawGeometry($orange, $null, $tri)
    $dc.Pop()

    $typeface = New-Object System.Windows.Media.Typeface(
        (New-Object System.Windows.Media.FontFamily('Segoe UI')),
        [System.Windows.FontStyles]::Normal, [System.Windows.FontWeights]::Black, [System.Windows.FontStretches]::Normal)

    function Draw-Text($text, $em, $cx, $cy) {
        $ft = New-Object System.Windows.Media.FormattedText($text, [Globalization.CultureInfo]::InvariantCulture,
            [System.Windows.FlowDirection]::LeftToRight, $typeface, $em, $white, 1.0)
        $geo = $ft.BuildGeometry((P 0 0))
        $bb = $geo.Bounds
        $geo.Transform = New-Object System.Windows.Media.TranslateTransform(($cx - $bb.X - $bb.Width / 2), ($cy - $bb.Y - $bb.Height / 2))
        $dc.DrawGeometry($white, $null, $geo)
    }

    # An open-ended wrench along the other diagonal: the head is a disc with a slot, pointing to the middle
    function Draw-Wrench($cx, $cy, $head, $slot, $shaft, $length) {
        $disc = New-Object System.Windows.Media.EllipseGeometry((P 0 0), $head, $head)
        $jaw = New-Object System.Windows.Media.RectangleGeometry([System.Windows.Rect]::new(-$slot / 2, -$head - 4, $slot, $head + 4 + $slot * 0.1))
        $bar = New-Object System.Windows.Media.RectangleGeometry([System.Windows.Rect]::new(-$shaft / 2, $head * 0.6, $shaft, $length), ($shaft / 2), ($shaft / 2))
        $open = New-Object System.Windows.Media.CombinedGeometry([System.Windows.Media.GeometryCombineMode]::Exclude, $disc, $jaw)
        $all = New-Object System.Windows.Media.CombinedGeometry([System.Windows.Media.GeometryCombineMode]::Union, $open, $bar)
        $group = New-Object System.Windows.Media.TransformGroup
        $group.Children.Add((New-Object System.Windows.Media.RotateTransform(-45)))
        $group.Children.Add((New-Object System.Windows.Media.TranslateTransform($cx, $cy)))
        $all.Transform = $group
        $dc.DrawGeometry($white, $null, $all)
    }
    if ($small) {
        Draw-Text 'E' 150 84 84
        Draw-Wrench 158 158 46 36 34 74
    }
    else {
        Draw-Text 'E' 100 68 66
        Draw-Wrench 148 148 40 30 27 86
    }

    $dc.Pop()
    $dc.Close()
    $bmp = New-Object System.Windows.Media.Imaging.RenderTargetBitmap($size, $size, 96, 96, [System.Windows.Media.PixelFormats]::Pbgra32)
    $bmp.Render($dv)
    $enc = New-Object System.Windows.Media.Imaging.PngBitmapEncoder
    $enc.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($bmp))
    $ms = New-Object System.IO.MemoryStream
    $enc.Save($ms)
    , $ms.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$pngs = @{}
foreach ($sz in $sizes) { $pngs[$sz] = Render $sz }
# Only the preview the app uses is kept as a PNG file
foreach ($sz in @(256)) { [IO.File]::WriteAllBytes((Join-Path $OutDir "icon_$sz.png"), $pngs[$sz]) }

# Build the ICO from PNG entries
$ms = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter($ms)
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
foreach ($sz in $sizes) {
    $d = if ($sz -ge 256) { 0 } else { $sz }
    $bw.Write([byte]$d); $bw.Write([byte]$d); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$pngs[$sz].Length); $bw.Write([UInt32]$offset)
    $offset += $pngs[$sz].Length
}
foreach ($sz in $sizes) { $bw.Write($pngs[$sz]) }
$bw.Flush()
[IO.File]::WriteAllBytes((Join-Path $OutDir 'app.ico'), $ms.ToArray())
"ok"
