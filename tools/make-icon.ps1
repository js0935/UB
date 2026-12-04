Add-Type -AssemblyName System.Drawing

$outDir = 'D:\UPLive\UpLive.Win\UpLive.App\Assets'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

function New-IconBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit
    $g.Clear([System.Drawing.Color]::Transparent)

    $pad = [math]::Max(1, [int]($size * 0.03))
    $rect = New-Object System.Drawing.Rectangle $pad, $pad, ($size - 2 * $pad), ($size - 2 * $pad)
    $radius = [single]($size * 0.23)

    $tile = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $radius * 2
    $tile.AddArc($rect.X, $rect.Y, $d, $d, 180, 90)
    $tile.AddArc($rect.Right - $d, $rect.Y, $d, $d, 270, 90)
    $tile.AddArc($rect.Right - $d, $rect.Bottom - $d, $d, $d, 0, 90)
    $tile.AddArc($rect.X, $rect.Bottom - $d, $d, $d, 90, 90)
    $tile.CloseFigure()

    $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, ([System.Drawing.Color]::FromArgb(255, 16, 32, 54)), ([System.Drawing.Color]::FromArgb(255, 6, 12, 22)), 60.0
    $g.FillPath($bg, $tile)
    $bg.Dispose()

    $border = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 38, 78, 128)), ([single][math]::Max(1, $size / 96))
    $g.DrawPath($border, $tile)
    $border.Dispose()

    # Blue uppercase U as a gradient-filled glyph
    $fontSize = [single]($size * 0.62)
    $family = New-Object System.Drawing.FontFamily 'Segoe UI'
    $sf = New-Object System.Drawing.StringFormat
    $sf.Alignment = [System.Drawing.StringAlignment]::Center
    $sf.LineAlignment = [System.Drawing.StringAlignment]::Center

    $glyph = New-Object System.Drawing.Drawing2D.GraphicsPath
    $glyph.AddString('U', $family, [int][System.Drawing.FontStyle]::Bold, $fontSize, (New-Object System.Drawing.PointF 0, 0), $sf)
    $bounds = $glyph.GetBounds()
    $dx = $size / 2 - ($bounds.X + $bounds.Width / 2)
    $dy = $size / 2 - ($bounds.Y + $bounds.Height / 2) - $size * 0.015
    $glyph.Transform((New-Object System.Drawing.Drawing2D.Matrix 1, 0, 0, 1, $dx, $dy))

    $gb = $glyph.GetBounds()
    $uBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush $gb, ([System.Drawing.Color]::FromArgb(255, 125, 211, 252)), ([System.Drawing.Color]::FromArgb(255, 37, 99, 235)), 90.0
    $g.FillPath($uBrush, $glyph)
    $uBrush.Dispose()

    # Soft glow under the glyph for small-size legibility
    $glow = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(60, 59, 130, 246)), ([single][math]::Max(1, $size / 48))
    $g.DrawPath($glow, $glyph)
    $glow.Dispose()

    $sf.Dispose(); $family.Dispose(); $glyph.Dispose(); $tile.Dispose(); $g.Dispose()
    return $bmp
}

$sizes = @(16, 20, 24, 32, 40, 48, 64, 128, 256)
$pngs = @()
foreach ($s in $sizes) {
    $bmp = New-IconBitmap $s
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngs += ,@($s, $ms.ToArray())
    if ($s -eq 256) { $bmp.Save((Join-Path $outDir 'uplive-preview.png'), [System.Drawing.Imaging.ImageFormat]::Png) }
    $bmp.Dispose(); $ms.Dispose()
}

$icoPath = Join-Path $outDir 'uplive.ico'
$fs = [System.IO.File]::Create($icoPath)
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([UInt16]0)
$bw.Write([UInt16]1)
$bw.Write([UInt16]$pngs.Count)

$offset = 6 + 16 * $pngs.Count
foreach ($e in $pngs) {
    $s = $e[0]; $data = $e[1]
    $dim = if ($s -ge 256) { 0 } else { $s }
    $bw.Write([byte]$dim)
    $bw.Write([byte]$dim)
    $bw.Write([byte]0)
    $bw.Write([byte]0)
    $bw.Write([UInt16]1)
    $bw.Write([UInt16]32)
    $bw.Write([UInt32]$data.Length)
    $bw.Write([UInt32]$offset)
    $offset += $data.Length
}
foreach ($e in $pngs) { $bw.Write($e[1]) }
$bw.Flush(); $bw.Dispose(); $fs.Dispose()

$info = Get-Item $icoPath
"icon=$($info.FullName) bytes=$($info.Length)"
