# Builds dist\store\EveryPlayer-<version>.msix for upload to Partner Center. It is unsigned: the Store signs it.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$root = Split-Path $PSScriptRoot
$layout = Join-Path $PSScriptRoot 'obj\layout'
$kit = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64\makeappx.exe" | Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -Last 1
if (-not $kit) { throw 'The Windows SDK is required (makeappx.exe).' }
if (Test-Path $layout) { Remove-Item $layout -Recurse -Force }

dotnet publish "$root\src\EveryPlayer\EveryPlayer.csproj" -c Release -r win-x64 -p:SelfContained=true -p:PublishSingleFile=false -p:DebugType=none -o $layout --nologo -v q
if ($LASTEXITCODE) { throw 'publish failed' }

[xml]$props = Get-Content "$root\Directory.Build.props"
$version = ($props.Project.PropertyGroup.Version | Select-Object -First 1).Trim()
[xml]$manifest = Get-Content "$PSScriptRoot\AppxManifest.xml" -Encoding UTF8
$manifest.Package.Identity.Version = "$version.0"      # the Store reserves the fourth number

# One file type association per format, copied from the one in the manifest.
$formats = Get-ChildItem "$root\src\EveryPlayer\Assets\FileIcons\*.ico"
$template = $manifest.SelectSingleNode("//*[local-name()='FileTypeAssociation']").ParentNode
foreach ($format in $formats | Where-Object BaseName -ne 'mp3') {
    $copy = $template.CloneNode($true)
    $association = $copy.SelectSingleNode("*[local-name()='FileTypeAssociation']")
    $association.SetAttribute('Name', "everyplayer.$($format.BaseName)")
    $association.SelectSingleNode("*[local-name()='Logo']").InnerText = "Assets\FileTypes\$($format.BaseName).png"
    $association.SelectSingleNode(".//*[local-name()='FileType']").InnerText = ".$($format.BaseName)"
    [void]$template.ParentNode.AppendChild($copy)
}
$manifest.Save("$layout\AppxManifest.xml")

# Icons, from the largest picture in app.ico (stored as PNG).
$ico = [System.IO.File]::ReadAllBytes("$root\src\EveryPlayer\Assets\app.ico")
$entry = 6 + 16 * ([BitConverter]::ToUInt16($ico, 4) - 1)
$art = New-Object System.Drawing.Bitmap (New-Object System.IO.MemoryStream $ico, ([BitConverter]::ToInt32($ico, $entry + 12)), ([BitConverter]::ToInt32($ico, $entry + 8)))
New-Item -ItemType Directory -Force "$layout\Assets" | Out-Null
function Save-Icon([int]$size, [double]$fill, [string]$name) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'
    $s = $size * $fill; $o = ($size - $s) / 2
    $g.DrawImage($art, [single]$o, [single]$o, [single]$s, [single]$s)
    $bmp.Save("$layout\Assets\$name.png", [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
}
foreach ($scale in 100, 125, 150, 200, 400) {
    Save-Icon ([math]::Round(50 * $scale / 100)) 1 "StoreLogo.scale-$scale"
    Save-Icon ([math]::Round(44 * $scale / 100)) 1 "Square44x44Logo.scale-$scale"
    Save-Icon ([math]::Round(150 * $scale / 100)) 0.6 "Square150x150Logo.scale-$scale"
}
foreach ($size in 16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 256) {
    Save-Icon $size 1 "Square44x44Logo.targetsize-$size"
    Save-Icon $size 1 "Square44x44Logo.targetsize-${size}_altform-unplated"
    Save-Icon $size 1 "Square44x44Logo.targetsize-${size}_altform-lightunplated"
}

# File type icons: the pictures inside the .ico files, one PNG per size.
New-Item -ItemType Directory -Force "$layout\Assets\FileTypes" | Out-Null
foreach ($format in $formats) {
    $bytes = [System.IO.File]::ReadAllBytes($format.FullName)
    for ($i = 0; $i -lt [BitConverter]::ToUInt16($bytes, 4); $i++) {
        $at = 6 + 16 * $i
        $size = if ($bytes[$at]) { $bytes[$at] } else { 256 }
        $png = New-Object byte[] ([BitConverter]::ToInt32($bytes, $at + 8))
        [Array]::Copy($bytes, [BitConverter]::ToInt32($bytes, $at + 12), $png, 0, $png.Length)
        [System.IO.File]::WriteAllBytes("$layout\Assets\FileTypes\$($format.BaseName).targetsize-$size.png", $png)
    }
}

# Resource index: picks the icon size and the description language.
Copy-Item "$PSScriptRoot\Strings" $layout -Recurse
$makepri = Join-Path $kit.DirectoryName 'makepri.exe'
$config = Join-Path $PSScriptRoot 'obj\priconfig.xml'
& $makepri createconfig /cf $config /dq en-US /pv 10.0.0 /o | Out-Null
if ($LASTEXITCODE) { throw 'makepri createconfig failed' }
# Keep everything in one resources.pri instead of splitting it for resource packages.
[xml]$pri = Get-Content $config; $split = $pri.resources.SelectSingleNode('packaging'); if ($split) { [void]$pri.resources.RemoveChild($split); $pri.Save($config) }
& $makepri new /pr $layout /cf $config /mn "$layout\AppxManifest.xml" /of "$layout\resources.pri" /o | Out-Null
if ($LASTEXITCODE) { throw 'makepri failed' }
Remove-Item "$layout\Strings" -Recurse -Force

New-Item -ItemType Directory -Force "$root\dist\store" | Out-Null
$out = "$root\dist\store\EveryPlayer-$version.msix"
$log = & $kit.FullName pack /d $layout /p $out /o 2>&1
if ($LASTEXITCODE) { $log | Select-Object -Last 15; throw 'makeappx failed' }
Get-Item $out | Select-Object Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } }
