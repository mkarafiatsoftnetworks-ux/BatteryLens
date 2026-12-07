# Draws the BatteryLens icon (original artwork) and writes src/BatteryLens.App/Assets/app.ico.
# Run in Windows PowerShell or PowerShell 7 on Windows:  ./build/make-icon.ps1
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$root = Split-Path -Parent $PSScriptRoot
$outDir = Join-Path $root 'src\BatteryLens.App\Assets'
New-Item -ItemType Directory -Force $outDir | Out-Null
$outFile = Join-Path $outDir 'app.ico'

function New-RoundedRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function New-IconPng([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)
    $s = $size / 64.0

    # Tile
    $tile = New-RoundedRect (2 * $s) (2 * $s) (60 * $s) (60 * $s) (13 * $s)
    $tileBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.PointF(0, 0)), (New-Object System.Drawing.PointF($size, $size)),
        [System.Drawing.Color]::FromArgb(255, 14, 116, 144), [System.Drawing.Color]::FromArgb(255, 21, 94, 117))
    $g.FillPath($tileBrush, $tile)

    # Battery body and terminal
    $white = [System.Drawing.Color]::FromArgb(255, 255, 255, 255)
    $pen = New-Object System.Drawing.Pen($white, [Math]::Max(1.6, 4 * $s))
    $pen.LineJoin = 'Round'
    $body = New-RoundedRect (11 * $s) (21 * $s) (37 * $s) (22 * $s) (5 * $s)
    $g.DrawPath($pen, $body)
    $terminal = New-RoundedRect (49.5 * $s) (27 * $s) (4.5 * $s) (10 * $s) (1.8 * $s)
    $g.FillPath((New-Object System.Drawing.SolidBrush($white)), $terminal)

    # Two charge segments: a full one and a partly used one, for "more than one reading"
    $level = [System.Drawing.Color]::FromArgb(255, 163, 230, 53)
    $levelBrush = New-Object System.Drawing.SolidBrush($level)
    $g.FillPath($levelBrush, (New-RoundedRect (16 * $s) (26 * $s) (11.5 * $s) (12 * $s) (2 * $s)))
    $g.FillPath($levelBrush, (New-RoundedRect (30 * $s) (26 * $s) (6.5 * $s) (12 * $s) (2 * $s)))

    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return ,$ms.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$images = foreach ($size in $sizes) { ,(New-IconPng $size) }

$stream = [System.IO.File]::Create($outFile)
$writer = New-Object System.IO.BinaryWriter($stream)
$writer.Write([uint16]0)
$writer.Write([uint16]1)
$writer.Write([uint16]$sizes.Count)

$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $dimension = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
    $writer.Write([byte]$dimension)
    $writer.Write([byte]$dimension)
    $writer.Write([byte]0)
    $writer.Write([byte]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]32)
    $writer.Write([uint32]$images[$i].Length)
    $writer.Write([uint32]$offset)
    $offset += $images[$i].Length
}
foreach ($image in $images) { $writer.Write([byte[]]$image) }
$writer.Dispose()
$stream.Dispose()

Write-Host "Wrote $outFile"
