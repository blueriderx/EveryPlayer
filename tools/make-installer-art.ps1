# Draws the two setup wizard pictures from the app icon: dialog.bmp (first/last page) and banner.bmp (page header).
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$out = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\installer'))
# The .ico holds PNG images, which System.Drawing.Icon cannot decode; take the last (largest) one directly.
$ico = [System.IO.File]::ReadAllBytes([System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\src\EveryPlayer\Assets\app.ico')))
$entry = 6 + 16 * ([BitConverter]::ToUInt16($ico, 4) - 1)
$png = New-Object System.IO.MemoryStream $ico, ([BitConverter]::ToInt32($ico, $entry + 12)), ([BitConverter]::ToInt32($ico, $entry + 8))
$art = New-Object System.Drawing.Bitmap $png

function Save-Art([int]$w, [int]$h, [string]$name, [scriptblock]$draw) {
    $bmp = New-Object System.Drawing.Bitmap $w, $h, ([System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.InterpolationMode = 'HighQualityBicubic'; $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::White)
    & $draw $g
    $bmp.Save((Join-Path $out $name), [System.Drawing.Imaging.ImageFormat]::Bmp)
    $g.Dispose(); $bmp.Dispose()
}

Save-Art 493 312 'dialog.bmp' {
    param($g)
    $panel = New-Object System.Drawing.Rectangle 0, 0, 164, 312
    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush $panel, ([System.Drawing.Color]::FromArgb(236, 231, 255)), ([System.Drawing.Color]::FromArgb(214, 239, 255)), 90.0
    $g.FillRectangle($brush, $panel)
    $g.DrawImage($art, 34, 108, 96, 96)
}
Save-Art 493 58 'banner.bmp' { param($g) $g.DrawImage($art, 443, 11, 36, 36) }
Get-Item "$out\*.bmp" | Select-Object Name, Length
