# Copies the English package to OutDir and embeds the Korean texts as a language transform (called by build.ps1).
param([string]$English, [string]$Korean, [string]$OutDir)
$ErrorActionPreference = 'Stop'

function Invoke-Com($object, [string]$name, [object[]]$arguments, [string]$kind = 'InvokeMethod') {
    # COM rejects PowerShell's object wrappers, so hand over the bare values.
    $plain = New-Object object[] $arguments.Count
    for ($i = 0; $i -lt $arguments.Count; $i++) { $plain[$i] = $arguments[$i].PSObject.BaseObject }
    , $object.GetType().InvokeMember($name, $kind, $null, $object, $plain)
}

New-Item -ItemType Directory -Force $OutDir | Out-Null
$target = Join-Path $OutDir (Split-Path $English -Leaf)
$transform = Join-Path $PSScriptRoot 'obj\1042.mst'
Remove-Item $transform -ErrorAction SilentlyContinue
Copy-Item $English $target -Force

$installer = New-Object -ComObject WindowsInstaller.Installer
$en = Invoke-Com $installer 'OpenDatabase' @($English, 0)
$ko = Invoke-Com $installer 'OpenDatabase' @($Korean, 0)
if (-not (Invoke-Com $ko 'GenerateTransform' @($en, $transform))) { throw 'the two languages do not differ' }
Invoke-Com $ko 'CreateTransformSummaryInfo' @($en, $transform, 32, 0) | Out-Null   # 32: the code page may change

$db = Invoke-Com $installer 'OpenDatabase' @($target, 1)
$view = Invoke-Com $db 'OpenView' @('INSERT INTO `_Storages` (`Name`, `Data`) VALUES (?, ?)')
$record = Invoke-Com $installer 'CreateRecord' @(2)
Invoke-Com $record 'StringData' @(1, '1042') 'SetProperty' | Out-Null
Invoke-Com $record 'SetStream' @(2, $transform) | Out-Null
Invoke-Com $view 'Execute' @($record) | Out-Null
Invoke-Com $view 'Close' @() | Out-Null
$summary = Invoke-Com $db 'SummaryInformation' @(1) 'GetProperty'
Invoke-Com $summary 'Property' @(7, 'x64;1033,1042') 'SetProperty' | Out-Null      # 7: platform and languages
Invoke-Com $summary 'Persist' @() | Out-Null
Invoke-Com $db 'Commit' @() | Out-Null
foreach ($o in $summary, $record, $view, $db, $ko, $en, $installer) { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($o.PSObject.BaseObject) }

Get-Item $target | Select-Object Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } }
