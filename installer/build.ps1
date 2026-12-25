# Builds dist\EveryPlayer-Setup-<version>.msi. The .NET runtime is included, so the target PC needs nothing else.
#
# The package is English with a Korean language transform embedded: Windows Installer applies the transform by
# itself on Korean Windows. Both languages are built with the same product code and differ only in their texts.
#
# -SkipPublish reuses the app published by the previous run (for changes to the installer only).
param([switch]$SkipPublish)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$app = Join-Path $PSScriptRoot 'obj\app\'
$project = Join-Path $PSScriptRoot 'EveryPlayer.Installer.wixproj'

if (-not $SkipPublish) {
    if (Test-Path $app) { Remove-Item $app -Recurse -Force }
    dotnet publish "$root\src\EveryPlayer\EveryPlayer.csproj" -c Release -r win-x64 -p:SelfContained=true -p:PublishSingleFile=true -p:DebugType=embedded -o $app --nologo -v q
    if ($LASTEXITCODE) { throw 'publish failed' }
}

dotnet restore $project -v q
if ($LASTEXITCODE) { throw 'restore failed' }

# Side by side. Only the English package is shipped, so the Korean one skips the slow compression.
# Rebuild: WiX does not notice a changed version number on its own.
$product = [guid]::NewGuid().ToString('B').ToUpperInvariant()
$builds = foreach ($b in @(@('en-US', 'high'), @('ko-KR', 'none'))) {
    $dir = Join-Path $PSScriptRoot "obj\$($b[0])"
    if (Test-Path $dir) { Remove-Item $dir -Recurse -Force }
    New-Item -ItemType Directory -Force $dir | Out-Null
    $arguments = 'build', "`"$project`"", '--no-restore', '-t:Rebuild', '-c', 'Release', '--nologo', '-v', 'q',
        "-p:Cultures=$($b[0])", "-p:Compression=$($b[1])", "-p:ProductCode=$product",
        "-p:IntermediateOutputPath=obj\$($b[0])\", "-p:OutputPath=bin\$($b[0])\"
    $p = Start-Process dotnet -ArgumentList $arguments -NoNewWindow -PassThru -RedirectStandardOutput "$dir\build.log"
    $null = $p.Handle   # keeps ExitCode available after the process ends
    @{ Culture = $b[0]; Process = $p; Log = "$dir\build.log" }
}
foreach ($b in $builds) {
    $b.Process.WaitForExit()
    if ($b.Process.ExitCode) { Get-Content $b.Log -Encoding UTF8; throw "installer build failed ($($b.Culture))" }
}

# By exact name: packages of earlier versions stay in bin.
[xml]$props = Get-Content "$root\Directory.Build.props"
$version = ($props.Project.PropertyGroup.Version | Select-Object -First 1).Trim()
function Get-Msi($culture) {
    $msi = Get-ChildItem "$PSScriptRoot\bin\$culture" -Recurse -Filter "EveryPlayer-Setup-$version.msi" | Select-Object -First 1
    if (-not $msi) { throw "EveryPlayer-Setup-$version.msi was not built ($culture)" }
    $msi.FullName
}
& "$PSScriptRoot\merge-languages.ps1" -English (Get-Msi 'en-US') -Korean (Get-Msi 'ko-KR') -OutDir "$root\dist"
