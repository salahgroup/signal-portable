param([string]$Path = (Join-Path $PSScriptRoot 'SignalPortable.ico'))
Add-Type -AssemblyName System.Drawing

function New-Frame([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $u = $s / 64.0
    $blue = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 42, 110, 230))
    $white = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::White)
    $g.FillEllipse($blue, 4*$u, 4*$u, 52*$u, 48*$u)
    $tail = [System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF (12*$u), (40*$u)),
        (New-Object System.Drawing.PointF (6*$u), (60*$u)),
        (New-Object System.Drawing.PointF (26*$u), (48*$u)))
    $g.FillPolygon($blue, $tail)
    $g.FillRectangle($white, 20*$u, 22*$u, 18*$u, 14*$u)
    $g.FillRectangle($white, 38*$u, 25*$u, 7*$u, 8*$u)
    $g.FillRectangle($blue, 40*$u, 27*$u, 2*$u, 2*$u)
    $g.FillRectangle($blue, 40*$u, 30*$u, 2*$u, 1.5*$u)
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return ,$ms.ToArray()
}

$sizes = 16, 24, 32, 48, 64, 128, 256
$frames = $sizes | ForEach-Object { ,(New-Frame $_) }
$fs = [System.IO.File]::Create($Path)
$w = New-Object System.IO.BinaryWriter $fs
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $d = $frames[$i]
    $w.Write([byte]($s % 256)); $w.Write([byte]($s % 256)); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$d.Length); $w.Write([uint32]$offset)
    $offset += $d.Length
}
foreach ($d in $frames) { $w.Write($d) }
$w.Close()
Write-Host "Icone -> $Path"
