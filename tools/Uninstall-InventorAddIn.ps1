<#
.SYNOPSIS
  Odstrani razvojno namestitev Add-Ina (D30): izbriše SVAROX.EngineeringSuite.addin.
  Z -RemoveFiles izbriše tudi mapo %LOCALAPPDATA%\SVAROX\Engineering Suite\AddIn.
  Baze, konfiguracije, logov in projektov ne spreminja.
#>
param([switch] $RemoveFiles)
$ErrorActionPreference = 'Stop'

if (Get-Process -Name Inventor -ErrorAction SilentlyContinue) {
    throw 'Inventor teče. Zapri Inventor in ponovi.'
}
$addinFile = Join-Path $env:APPDATA 'Autodesk\Inventor 2027\Addins\SVAROX.EngineeringSuite.addin'
if (Test-Path $addinFile) { Remove-Item $addinFile; Write-Host "Odstranjeno: $addinFile" }
else { Write-Host "Ni nameščeno: $addinFile" }

if ($RemoveFiles) {
    $target = Join-Path $env:LOCALAPPDATA 'SVAROX\Engineering Suite\AddIn'
    if (Test-Path $target) { Remove-Item -Recurse -Force $target; Write-Host "Odstranjeno: $target" }
}
