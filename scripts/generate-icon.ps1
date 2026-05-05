# Generates app.ico in the project root — a speaker + sound waves on the
# app's purple accent (#7C3AED). Produces a multi-size ICO (16/32/48/128/256)
# with PNG-compressed entries.

param(
    [string]$OutputPath = (Join-Path $PSScriptRoot '..\app.ico')
)

Add-Type -AssemblyName System.Drawing

function New-TtsBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality

    # Rounded square background (accent purple)
    $radius = [single]($size * 0.22)
    $d = $radius * 2.0
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc(0.0, 0.0, $d, $d, 180, 90)
    $path.AddArc($size - $d, 0.0, $d, $d, 270, 90)
    $path.AddArc($size - $d, $size - $d, $d, $d, 0, 90)
    $path.AddArc(0.0, $size - $d, $d, $d, 90, 90)
    $path.CloseFigure()

    # Gradient fill: #7C3AED top-left to #5B21B6 bottom-right
    $bgRect = New-Object System.Drawing.RectangleF(0, 0, $size, $size)
    $c1 = [System.Drawing.Color]::FromArgb(255, 124, 58, 237)
    $c2 = [System.Drawing.Color]::FromArgb(255,  91, 33, 182)
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush($bgRect, $c1, $c2, 135.0)
    $g.FillPath($grad, $path)

    $white = [System.Drawing.Color]::FromArgb(255, 255, 255, 255)
    $whiteBrush = New-Object System.Drawing.SolidBrush($white)

    $cx = [single]($size / 2.0)
    $cy = [single]($size / 2.0)

    # Shift the speaker left so waves fit to the right
    $shiftX = -($size * 0.08)

    # Speaker body (small rectangle)
    $bodyW = [single]($size * 0.12)
    $bodyH = [single]($size * 0.22)
    $bodyX = [single]($cx + $shiftX - $size * 0.22)
    $bodyY = [single]($cy - $bodyH / 2.0)
    $bodyRect = New-Object System.Drawing.RectangleF($bodyX, $bodyY, $bodyW, $bodyH)
    $g.FillRectangle($whiteBrush, $bodyRect)

    # Speaker cone (trapezoid via polygon)
    $coneLeft   = [single]($bodyX + $bodyW)
    $coneTopY   = [single]($cy - $bodyH / 2.0)
    $coneBotY   = [single]($cy + $bodyH / 2.0)
    $coneRightX = [single]($cx + $shiftX - $size * 0.02)
    $coneOuterTop = [single]($cy - $size * 0.22)
    $coneOuterBot = [single]($cy + $size * 0.22)

    $pts = @(
        (New-Object System.Drawing.PointF($coneLeft,   $coneTopY)),
        (New-Object System.Drawing.PointF($coneRightX, $coneOuterTop)),
        (New-Object System.Drawing.PointF($coneRightX, $coneOuterBot)),
        (New-Object System.Drawing.PointF($coneLeft,   $coneBotY))
    )
    $g.FillPolygon($whiteBrush, $pts)

    # Sound waves — three arcs radiating from the cone tip
    $penWidth = [single]([Math]::Max(1.5, $size * 0.05))
    $pen = New-Object System.Drawing.Pen($white, $penWidth)
    $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.EndCap   = [System.Drawing.Drawing2D.LineCap]::Round

    $waveCenterX = [single]($coneRightX - $size * 0.02)
    for ($i = 1; $i -le 3; $i++) {
        $r = [single]($size * (0.10 + $i * 0.09))
        $arcRect = New-Object System.Drawing.RectangleF(
            [single]($waveCenterX - $r),
            [single]($cy - $r),
            [single]($r * 2),
            [single]($r * 2))
        $g.DrawArc($pen, $arcRect, -38, 76)
    }

    $pen.Dispose()
    $whiteBrush.Dispose()
    $grad.Dispose()
    $path.Dispose()
    $g.Dispose()
    return $bmp
}

function Write-IcoFile([string]$outputPath, [System.Drawing.Bitmap[]]$bitmaps) {
    $ms = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter($ms)

    $bw.Write([uint16]0)
    $bw.Write([uint16]1)
    $bw.Write([uint16]$bitmaps.Count)

    $pngs = @()
    foreach ($bmp in $bitmaps) {
        $pngMs = New-Object System.IO.MemoryStream
        $bmp.Save($pngMs, [System.Drawing.Imaging.ImageFormat]::Png)
        $pngs += ,$pngMs.ToArray()
        $pngMs.Dispose()
    }

    $offset = 6 + ($bitmaps.Count * 16)
    for ($i = 0; $i -lt $bitmaps.Count; $i++) {
        $bmp = $bitmaps[$i]
        $w = if ($bmp.Width  -ge 256) { 0 } else { $bmp.Width  }
        $h = if ($bmp.Height -ge 256) { 0 } else { $bmp.Height }

        $bw.Write([byte]$w)
        $bw.Write([byte]$h)
        $bw.Write([byte]0)
        $bw.Write([byte]0)
        $bw.Write([uint16]1)
        $bw.Write([uint16]32)
        $bw.Write([uint32]$pngs[$i].Length)
        $bw.Write([uint32]$offset)
        $offset += $pngs[$i].Length
    }

    foreach ($data in $pngs) { $bw.Write($data) }

    [System.IO.File]::WriteAllBytes($outputPath, $ms.ToArray())
    $bw.Dispose()
    $ms.Dispose()
}

$sizes = 16, 32, 48, 64, 128, 256
$bitmaps = @()
foreach ($s in $sizes) { $bitmaps += (New-TtsBitmap $s) }

$full = [System.IO.Path]::GetFullPath($OutputPath)
Write-IcoFile $full $bitmaps
foreach ($b in $bitmaps) { $b.Dispose() }

Write-Host "Icon written: $full  ($([System.IO.FileInfo]::new($full).Length) bytes)"
