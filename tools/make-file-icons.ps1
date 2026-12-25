# Draws one icon per file format (a page in the format's colour, with the play mark and the format's name)
# into src\EveryPlayer\Assets\FileIcons. The Store package takes its pictures from the same files.
param([string]$OutDir = (Join-Path $PSScriptRoot '..\src\EveryPlayer\Assets\FileIcons'))

Add-Type -AssemblyName System.Drawing
$formats = [ordered]@{
    mp3 = '#7C5CFF', '#00A8FF'; flac = '#F59E0B', '#EF4444'; wav = '#0EA5A4', '#22C55E'; m4a = '#EC4899', '#A855F7'
    aac = '#D946EF', '#6366F1'; wma = '#2563EB', '#0891B2'; ogg = '#65A30D', '#0D9488'; opus = '#475569', '#0EA5E9'
}
# The rarer ones share a colour per family. The names are those in MediaFiles.cs, which a test compares.
$families = @(
    @('#8B5CF6', '#3B82F6', 'oga spx m4b m4r mka weba mp2 mpga 3ga ra amr'),         # lossy
    @('#F59E0B', '#DB2777', 'ape wv tta tak mpc shn dsf dff'),                       # lossless and high resolution
    @('#0891B2', '#10B981', 'aiff aif aifc caf au snd w64 rf64 voc'),                # uncompressed
    @('#334155', '#7C3AED', 'ac3 eac3 dts'),                                         # surround
    @('#E11D48', '#F97316', 'mp4 m4v mkv webm avi mov wmv asf flv f4v m2ts mpg mpeg vob 3gp 3g2 ogv rm rmvb divx'),  # video
    @('#475569', '#94A3B8', 'm3u m3u8 pls cue xspf wpl')                             # playlists
)
foreach ($family in $families) { foreach ($name in $family[2].Split(' ')) { $formats[$name] = $family[0], $family[1] } }
$sizes = 16, 20, 24, 32, 40, 48, 64, 96, 128, 256

function New-Page([int]$s, [string]$name, [string[]]$colors) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'; $g.TextRenderingHint = 'AntiAliasGridFit'
    $g.Clear([System.Drawing.Color]::Transparent)

    # The page, with its top right corner folded.
    $l = $s * 0.14; $t = $s * 0.04; $r = $s * 0.86; $b = $s * 0.96; $d = $s * 0.14; $fold = $s * 0.22
    $page = New-Object System.Drawing.Drawing2D.GraphicsPath
    $page.AddArc($l, $t, $d, $d, 180, 90)
    $page.AddLine(($r - $fold), $t, $r, ($t + $fold))
    $page.AddArc(($r - $d), ($b - $d), $d, $d, 0, 90)
    $page.AddArc($l, ($b - $d), $d, $d, 90, 90)
    $page.CloseFigure()
    $rect = New-Object System.Drawing.RectangleF 0, 0, $s, $s
    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, `
        ([System.Drawing.ColorTranslator]::FromHtml($colors[0])), ([System.Drawing.ColorTranslator]::FromHtml($colors[1])), 60.0
    $g.FillPath($brush, $page)
    $corner = [System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF ($r - $fold), $t), (New-Object System.Drawing.PointF $r, ($t + $fold)),
        (New-Object System.Drawing.PointF ($r - $fold), ($t + $fold)))
    $g.FillPolygon((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(150, 255, 255, 255))), $corner)

    # The name needs 32 pixels to be readable; below that the play mark has the page to itself.
    $label = $s -ge 32
    $cy = if ($label) { $s * 0.43 } else { $s * 0.58 }
    $h = if ($label) { $s * 0.15 } else { $s * 0.20 }
    $mark = [System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF ($s * 0.5 - $h * 0.75), ($cy - $h)), (New-Object System.Drawing.PointF ($s * 0.5 - $h * 0.75), ($cy + $h)),
        (New-Object System.Drawing.PointF ($s * 0.5 + $h * 1.05), $cy))
    $g.FillPolygon([System.Drawing.Brushes]::White, $mark)
    if ($label) {
        $size = $s * $(if ($name.Length -gt 3) { 0.19 } else { 0.23 })
        $font = New-Object System.Drawing.Font 'Segoe UI', $size, ([System.Drawing.FontStyle]::Bold), ([System.Drawing.GraphicsUnit]::Pixel)
        $format = New-Object System.Drawing.StringFormat ([System.Drawing.StringFormat]::GenericTypographic)
        $format.Alignment = 'Center'; $format.LineAlignment = 'Center'; $format.FormatFlags = 'NoWrap'
        $g.DrawString($name.ToUpperInvariant(), $font, [System.Drawing.Brushes]::White,
            (New-Object System.Drawing.RectangleF 0, ($s * 0.62), $s, ($s * 0.30)), $format)
    }

    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
    return , $ms.ToArray()
}

$out = [System.IO.Path]::GetFullPath($OutDir)
[System.IO.Directory]::CreateDirectory($out) | Out-Null
foreach ($name in $formats.Keys) {
    $images = foreach ($s in $sizes) { , (New-Page $s $name $formats[$name]) }
    $fs = [System.IO.File]::Create("$out\$name.ico")
    $bw = New-Object System.IO.BinaryWriter $fs
    $bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $bw.Write([byte]($sizes[$i] % 256)); $bw.Write([byte]($sizes[$i] % 256)); $bw.Write([uint16]0)
        $bw.Write([uint16]1); $bw.Write([uint16]32)
        $bw.Write([uint32]$images[$i].Length); $bw.Write([uint32]$offset)
        $offset += $images[$i].Length
    }
    foreach ($image in $images) { $bw.Write([byte[]]$image) }
    $bw.Dispose(); $fs.Dispose()
}
Get-ChildItem $out | Select-Object Name, Length
