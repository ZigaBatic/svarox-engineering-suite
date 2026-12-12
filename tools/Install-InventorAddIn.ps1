<#
.SYNOPSIS
  Razvojna namestitev Add-Ina za Inventor 2027 (D30). Brez skrbniških pravic.
.DESCRIPTION
  1. Prevede SEM.Inventor.AddIn (zahteva nameščen Inventor 2027 – interop iz Inventor 2027\Bin).
  2. Kopira izhod v %LOCALAPPDATA%\SVAROX\Engineering Suite\AddIn (Inventor ne zaklene datotek v repozitoriju).
  3. Zapiše addin.settings.json (pot do EngineeringManager.exe) in
     %APPDATA%\Autodesk\Inventor 2027\Addins\SVAROX.EngineeringSuite.addin.
  Inventor mora biti zaprt. Odstranitev: tools\Uninstall-InventorAddIn.ps1.
#>
param(
    [ValidateSet('Debug', 'Release')] [string] $Configuration = 'Debug',
    [string] $EngineeringManagerExe
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot

if (Get-Process -Name Inventor -ErrorAction SilentlyContinue) {
    throw 'Inventor teče. Zapri Inventor in ponovi namestitev.'
}

$project = Join-Path $repo 'src\SEM.Inventor.AddIn\SEM.Inventor.AddIn.csproj'
& dotnet build $project -c $Configuration --nologo -v minimal
if ($LASTEXITCODE -ne 0) { throw "Prevajanje Add-Ina ni uspelo (koda $LASTEXITCODE)." }

$output = Join-Path $repo "src\SEM.Inventor.AddIn\bin\$Configuration\net10.0-windows\win-x64"
$target = Join-Path $env:LOCALAPPDATA 'SVAROX\Engineering Suite\AddIn'
New-Item -ItemType Directory -Force -Path $target | Out-Null
# Mapa AddIn pripada samo Add-Inu: /MIR uskladi vsebino z izhodom prevajanja.
& robocopy $output $target /MIR /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "Kopiranje v $target ni uspelo (robocopy $LASTEXITCODE)." }

if (-not $EngineeringManagerExe) {
    $EngineeringManagerExe = Join-Path $repo "src\SEM.App\bin\$Configuration\net10.0-windows\EngineeringManager.exe"
}
if (-not (Test-Path $EngineeringManagerExe)) {
    Write-Warning "EngineeringManager.exe ne obstaja: $EngineeringManagerExe (prevedi SEM.App; gumb ga bo iskal ob zagonu)."
}
@{ EngineeringManagerExe = $EngineeringManagerExe } | ConvertTo-Json | Set-Content -Encoding utf8 (Join-Path $target 'addin.settings.json')

$addinDir = Join-Path $env:APPDATA 'Autodesk\Inventor 2027\Addins'
New-Item -ItemType Directory -Force -Path $addinDir | Out-Null
$assembly = [Security.SecurityElement]::Escape((Join-Path $target 'SEM.Inventor.AddIn.dll'))
$template = Get-Content -Raw -Encoding utf8 (Join-Path $repo 'src\SEM.Inventor.AddIn\SEM.Inventor.AddIn.addin.template')
$addinFile = Join-Path $addinDir 'SVAROX.EngineeringSuite.addin'
$template.Replace('{ASSEMBLY}', $assembly) | Set-Content -Encoding utf8 $addinFile

Write-Host "Add-In nameščen:"
Write-Host "  DLL:    $target"
Write-Host "  .addin: $addinFile"
Write-Host "Zaženi Inventor 2027 – zavihek SVAROX."
