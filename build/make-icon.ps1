<#
.SYNOPSIS
    Draws Saraj's icon file (src\Saraj.App\Assets\saraj.ico): the saffron hexagon with an indigo pointer, the same
    shapes the tray icon draws at run time (src\Saraj.App\Tray\IconFactory.cs), at the sizes Windows asks for.
#>
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$root = Split-Path -Parent $PSScriptRoot
$target = Join-Path $root 'src\Saraj.App\Assets\saraj.ico'

$hexagon = @(@(14, 1), @(25.3, 7.5), @(25.3, 20.5), @(14, 27), @(2.7, 20.5), @(2.7, 7.5))
$pointer = @(@(10, 7), @(10, 20), @(13.2, 17), @(15.6, 22), @(17.6, 21), @(15.2, 16.2), @(19.5, 16))
$saffron = [System.Drawing.Color]::FromArgb(0xFF, 0x9F, 0x1C)
$indigo = [System.Drawing.Color]::FromArgb(0x1E, 0x1B, 0x3A)

function Points($shape, [float]$scale) {
    [System.Drawing.PointF[]]($shape | ForEach-Object { New-Object System.Drawing.PointF ([float]($_[0] * $scale)), ([float]($_[1] * $scale)) })
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 256
$images = foreach ($size in $sizes) {
    $bitmap = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bitmap)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)
    $scale = $size / 28.0
    $g.FillPolygon((New-Object System.Drawing.SolidBrush $saffron), (Points $hexagon $scale))
    $g.FillPolygon((New-Object System.Drawing.SolidBrush $indigo), (Points $pointer $scale))
    $g.Dispose()
    if ($size -ge 256) {
        # The large size as PNG, as Windows expects.
        $png = New-Object System.IO.MemoryStream
        $bitmap.Save($png, [System.Drawing.Imaging.ImageFormat]::Png)
        $bitmap.Dispose()
        , $png.ToArray()
        continue
    }

    # Smaller sizes as 32-bit bitmaps (BITMAPINFOHEADER, bottom-up BGRA rows, then an all-zero AND mask), which
    # every icon reader understands.
    $data = $bitmap.LockBits((New-Object System.Drawing.Rectangle 0, 0, $size, $size), [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $rows = New-Object byte[] ($size * $size * 4)
    [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $rows, 0, $rows.Length)
    $bitmap.UnlockBits($data); $bitmap.Dispose()
    $maskRow = [int][Math]::Ceiling($size / 32.0) * 4
    $dib = New-Object System.IO.MemoryStream
    $d = New-Object System.IO.BinaryWriter $dib
    $d.Write([uint32]40); $d.Write([int32]$size); $d.Write([int32]($size * 2)); $d.Write([uint16]1); $d.Write([uint16]32)
    $d.Write([uint32]0); $d.Write([uint32]($rows.Length + ($maskRow * $size))); $d.Write([int32]0); $d.Write([int32]0); $d.Write([uint32]0); $d.Write([uint32]0)
    for ($y = $size - 1; $y -ge 0; $y--) { $d.Write($rows, $y * $size * 4, $size * 4) }
    $d.Write((New-Object byte[] ($maskRow * $size)))
    $d.Flush()
    , $dib.ToArray()
}

# ICO file: a 6-byte header, a 16-byte entry per image, then the images.
$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $out
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + (16 * $sizes.Count)
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $edge = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
    $w.Write([byte]$edge); $w.Write([byte]$edge); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$images[$i].Length); $w.Write([uint32]$offset)
    $offset += $images[$i].Length
}
foreach ($image in $images) { $w.Write([byte[]]$image) }
$w.Flush()
New-Item -ItemType Directory -Force (Split-Path -Parent $target) | Out-Null
[System.IO.File]::WriteAllBytes($target, $out.ToArray())
Write-Host ("Wrote {0} ({1:N0} bytes, sizes {2})" -f $target, $out.Length, ($sizes -join ', '))
