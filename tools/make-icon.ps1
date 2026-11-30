# Génère AstraHub\Assets\app.ico (dégradé violet → cyan, éclair découpé transparent), aux tailles 16 à 256 px.
# Usage : powershell -ExecutionPolicy Bypass -File tools\make-icon.ps1
Add-Type -AssemblyName System.Drawing

$out = Join-Path $PSScriptRoot "..\AstraHub\Assets\app.ico"
New-Item -ItemType Directory -Force (Split-Path $out) | Out-Null

function New-IconPng([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)

    # Carré arrondi en dégradé
    $r = [single]($size * 0.24)
    $d = $r * 2
    $w = [single]($size - 1)
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc(0, 0, $d, $d, 180, 90)
    $path.AddArc($w - $d, 0, $d, $d, 270, 90)
    $path.AddArc($w - $d, $w - $d, $d, $d, 0, 90)
    $path.AddArc(0, $w - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    $rect = New-Object System.Drawing.RectangleF 0, 0, $size, $size
    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, ([System.Drawing.Color]::FromArgb(255, 124, 92, 255)), ([System.Drawing.Color]::FromArgb(255, 34, 211, 238)), 45
    # Éclair découpé : il est ajouté au même tracé, et le remplissage « pair-impair » le laisse transparent.
    $pts = @(
        (New-Object System.Drawing.PointF ($size * 0.58), ($size * 0.14)),
        (New-Object System.Drawing.PointF ($size * 0.27), ($size * 0.56)),
        (New-Object System.Drawing.PointF ($size * 0.47), ($size * 0.56)),
        (New-Object System.Drawing.PointF ($size * 0.41), ($size * 0.86)),
        (New-Object System.Drawing.PointF ($size * 0.73), ($size * 0.43)),
        (New-Object System.Drawing.PointF ($size * 0.53), ($size * 0.43))
    )
    $path.AddPolygon([System.Drawing.PointF[]]$pts)
    $path.FillMode = [System.Drawing.Drawing2D.FillMode]::Alternate
    $g.FillPath($brush, $path)

    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
    return ,$ms.ToArray()
}

$sizes = 16, 24, 32, 48, 64, 128, 256
$images = foreach ($s in $sizes) { ,(New-IconPng $s) }

$fs = [System.IO.File]::Create($out)
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]
    $dim = if ($s -ge 256) { 0 } else { $s }
    $bw.Write([byte]$dim); $bw.Write([byte]$dim); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$images[$i].Length); $bw.Write([uint32]$offset)
    $offset += $images[$i].Length
}
foreach ($img in $images) { $bw.Write($img) }
$bw.Close(); $fs.Close()
"Icône écrite : $out ($((Get-Item $out).Length) octets)"
