<#
  Draws the app icon, a gold twenty-sided die showing 20 on a dark tile, at every size Windows uses, and writes it as
  Icons\App.ico (PNG images inside). The small sizes leave the number out so the die stays readable.
  Run scripts\make_msix_assets.ps1 afterwards to redraw the Store pictures from it.
#>
param([string]$Out = "$PSScriptRoot\..\Icons\App.ico")
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function Get-Point([double]$x, [double]$y) { New-Object System.Drawing.PointF([single]$x, [single]$y) }

function Draw-Die([int]$size) {
    $bitmap = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bitmap)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit
    $g.Clear([System.Drawing.Color]::Transparent)

    # The tile: the app's dark panel colour, rounded like Windows 11 icons.
    $pad = [Math]::Max(1, $size * 0.04); $edge = $size - 2 * $pad; $r = $edge * 0.22
    $tile = New-Object System.Drawing.Drawing2D.GraphicsPath
    $tile.AddArc($pad, $pad, 2 * $r, 2 * $r, 180, 90)
    $tile.AddArc($pad + $edge - 2 * $r, $pad, 2 * $r, 2 * $r, 270, 90)
    $tile.AddArc($pad + $edge - 2 * $r, $pad + $edge - 2 * $r, 2 * $r, 2 * $r, 0, 90)
    $tile.AddArc($pad, $pad + $edge - 2 * $r, 2 * $r, 2 * $r, 90, 90)
    $tile.CloseFigure()
    $fill = New-Object System.Drawing.Drawing2D.LinearGradientBrush((Get-Point 0 0), (Get-Point 0 $size),
        [System.Drawing.Color]::FromArgb(255, 0x2A, 0x2F, 0x3A), [System.Drawing.Color]::FromArgb(255, 0x12, 0x14, 0x19))
    $g.FillPath($fill, $tile)

    # The die: a hexagon outline, the front face (a triangle) and the edges between them.
    $cx = $size / 2; $cy = $size / 2; $R = $size * 0.36
    $outer = 0..5 | ForEach-Object { $a = [Math]::PI / 180 * (-90 + 60 * $_); Get-Point ($cx + $R * [Math]::Cos($a)) ($cy + $R * [Math]::Sin($a)) }
    $fy = $cy + $R * 0.12; $fr = $R * 0.6
    $front = @((Get-Point $cx ($fy - $fr)), (Get-Point ($cx + $fr * 0.866) ($fy + $fr * 0.5)), (Get-Point ($cx - $fr * 0.866) ($fy + $fr * 0.5)))
    $gold = [System.Drawing.Color]::FromArgb(255, 0xE0, 0xAE, 0x55)
    $faceFill = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(70, 0xE0, 0xAE, 0x55))
    $g.FillPolygon($faceFill, [System.Drawing.PointF[]]$front)
    $thick = New-Object System.Drawing.Pen($gold, [single][Math]::Max(1.2, $size * 0.045)); $thick.LineJoin = 'Round'
    $thin = New-Object System.Drawing.Pen($gold, [single][Math]::Max(0.9, $size * 0.025))
    foreach ($pair in @(@(0, 0), @(0, 1), @(0, 5), @(1, 1), @(1, 2), @(1, 3), @(2, 3), @(2, 4), @(2, 5))) {
        $g.DrawLine($thin, $front[$pair[0]], $outer[$pair[1]])
    }
    $g.DrawPolygon($thick, [System.Drawing.PointF[]]$front)
    $g.DrawPolygon($thick, [System.Drawing.PointF[]]$outer)

    if ($size -ge 48) {
        $font = New-Object System.Drawing.Font('Bahnschrift', [single]($size * 0.15), [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
        $format = New-Object System.Drawing.StringFormat; $format.Alignment = 'Center'; $format.LineAlignment = 'Center'
        $text = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 0xF4, 0xF1, 0xEA))
        $g.DrawString('20', $font, $text, (New-Object System.Drawing.RectangleF([single]($cx - $fr), [single]($fy - $fr * 0.15), [single](2 * $fr), [single]($fr * 0.8))), $format)
    }
    $g.Dispose()
    $stream = New-Object IO.MemoryStream
    $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
    $bitmap.Dispose()
    , $stream.ToArray()
}

# An .ico is a small table of contents followed by the images (PNG is allowed for every size since Windows Vista).
$sizes = 16, 24, 32, 48, 64, 128, 256
$images = foreach ($s in $sizes) { , (Draw-Die $s) }
$file = New-Object IO.MemoryStream
$w = New-Object IO.BinaryWriter($file)
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $data = $images[$i]
    $w.Write([byte]($s % 256)); $w.Write([byte]($s % 256)); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32); $w.Write([UInt32]$data.Length); $w.Write([UInt32]$offset)
    $offset += $data.Length
}
foreach ($data in $images) { $w.Write($data) }
$w.Flush()
[IO.File]::WriteAllBytes((Join-Path (Resolve-Path (Split-Path $Out)) (Split-Path $Out -Leaf)), $file.ToArray())
"Wrote $Out ($($sizes -join ', ') px)"
