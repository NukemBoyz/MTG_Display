<#
  Draws the MSIX tile and taskbar pictures in installer\msix\Assets from the app icon (Icons\App.ico).
  Run it again after changing the icon. The small sizes (16 to 48) are the icon's own hand-sized images; the rest are
  scaled from its 256-pixel image.
#>
param([string]$Icon = "$PSScriptRoot\..\Icons\App.ico", [string]$Out = "$PSScriptRoot\..\installer\msix\Assets")
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

# Every image inside the .ico, by width (they are stored as PNG).
$bytes = [IO.File]::ReadAllBytes((Resolve-Path $Icon))
$frames = @{}
for ($i = 0; $i -lt [BitConverter]::ToUInt16($bytes, 4); $i++) {
    $entry = 6 + 16 * $i
    $width = if ($bytes[$entry] -eq 0) { 256 } else { [int]$bytes[$entry] }
    $length = [BitConverter]::ToUInt32($bytes, $entry + 8); $offset = [BitConverter]::ToUInt32($bytes, $entry + 12)
    $stream = New-Object IO.MemoryStream(, $bytes[$offset..($offset + $length - 1)])
    $frames[$width] = [System.Drawing.Image]::FromStream($stream)
}
if (-not $frames[256]) { throw "The icon has no 256-pixel image." }
New-Item -ItemType Directory -Force $Out | Out-Null

function Save-Picture([string]$name, [int]$width, [int]$height, [double]$fill = 1.0) {
    $bitmap = New-Object System.Drawing.Bitmap($width, $height, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bitmap)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)
    $side = [int][Math]::Round([Math]::Min($width, $height) * $fill)
    $source = if ($frames.ContainsKey($side)) { $frames[$side] } else { $frames[256] }
    $g.DrawImage($source, [int](($width - $side) / 2), [int](($height - $side) / 2), $side, $side)
    $g.Dispose()
    $bitmap.Save((Join-Path $Out $name), [System.Drawing.Imaging.ImageFormat]::Png)
    $bitmap.Dispose()
}

# Start menu, taskbar and title bar: plain sizes, and "unplated" ones so the taskbar shows the icon without a tile behind it.
foreach ($size in 16, 24, 32, 48, 256) {
    Save-Picture "Square44x44Logo.targetsize-$size.png" $size $size
    Save-Picture "Square44x44Logo.targetsize-${size}_altform-unplated.png" $size $size
}
Save-Picture 'Square44x44Logo.scale-100.png' 44 44
Save-Picture 'Square44x44Logo.scale-200.png' 88 88
# Tiles keep a margin, as Windows' own tiles do.
Save-Picture 'Square150x150Logo.scale-100.png' 150 150 0.66
Save-Picture 'Square150x150Logo.scale-200.png' 300 300 0.66
Save-Picture 'Wide310x150Logo.scale-100.png' 310 150 0.66
Save-Picture 'Wide310x150Logo.scale-200.png' 620 300 0.66
Save-Picture 'StoreLogo.scale-100.png' 50 50
Save-Picture 'StoreLogo.scale-200.png' 100 100
"Wrote $((Get-ChildItem $Out -Filter *.png).Count) pictures to $Out"
