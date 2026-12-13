<#
.SYNOPSIS
  Zagon testnega profila (D33): Engineering Manager in Inventor z ločeno bazo, logi in StorageRoot.
.DESCRIPTION
  Testni profil uporablja %LOCALAPPDATA%\SVAROX\Engineering Suite (Test) (baza, konfiguracija, logi, ERP števec)
  in lasten StorageRoot (privzeto C:\SVAROX_Test). Prava baza in prave ERP številke ostanejo nedotaknjene.

  Ob prvem zagonu:
  1. Ustvari testni StorageRoot z oznako SVAROX_TEST_ROOT.txt in strukturo 01_Projekti + 02_Knjižnica.
  2. Iz pravega StorageRoot KOPIRA (samo bere) 02_Knjižnica brez vsebine 01_Master_modeli, 99_Arhiv in STEP-i municije.
  3. Zapiše machine.json testnega profila (StorageRoot = testna mapa).
  Nato zažene aplikacijo in Inventor s SVAROX_SEM_PROFILE=Test (Inventor mora biti zaprt).
  Testne mape se ne brišejo samodejno; za nov začetek ročno pobriši testno mapo in mapo »Engineering Suite (Test)«.
#>
param(
    [string] $TestRoot = 'C:\SVAROX_Test',
    [ValidateSet('Debug', 'Release')] [string] $Configuration = 'Debug',
    [switch] $NoInventor,
    [switch] $NoApp
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$marker = 'SVAROX_TEST_ROOT.txt'
$profileName = 'Test'
$localRoot = Join-Path $env:LOCALAPPDATA "SVAROX\Engineering Suite ($profileName)"
$realMachine = Join-Path $env:LOCALAPPDATA 'SVAROX\Engineering Suite\Configuration\machine.json'

if (-not $NoInventor -and (Get-Process -Name Inventor -ErrorAction SilentlyContinue)) {
    throw 'Inventor teče. Zapri Inventor – testni profil mora Inventor zagnati sam (okoljska spremenljivka).'
}

# 1. Testni StorageRoot
if (Test-Path $TestRoot) {
    if (-not (Test-Path (Join-Path $TestRoot $marker))) {
        throw "Mapa $TestRoot obstaja, a nima oznake $marker – ni testna mapa, ne uporabim je."
    }
} else {
    if (-not (Test-Path $realMachine)) { throw "Pravi machine.json ne obstaja ($realMachine) – ne vem, od kod kopirati knjižnico." }
    $source = (Get-Content -Raw -Encoding utf8 $realMachine | ConvertFrom-Json).StorageRoot
    if (-not $source -or -not (Test-Path $source)) { throw "Pravi StorageRoot ne obstaja: $source" }
    $sourceFull = [IO.Path]::GetFullPath($source).TrimEnd('\')
    $testFull = [IO.Path]::GetFullPath($TestRoot).TrimEnd('\')
    if ($testFull.StartsWith($sourceFull, [StringComparison]::OrdinalIgnoreCase) -or $sourceFull.StartsWith($testFull, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Testna mapa $TestRoot ne sme biti v pravem StorageRoot ali obratno."
    }

    $library = Get-ChildItem -LiteralPath $source -Directory | Where-Object { $_.Name -like '02_Knji*' } | Select-Object -First 1
    if (-not $library) { throw "V $source ni mape 02_Knjižnica." }

    Write-Host "Ustvarjam testni StorageRoot $TestRoot ..."
    New-Item -ItemType Directory -Force -Path $TestRoot | Out-Null
    "SVAROX Engineering Suite – testni StorageRoot (D33). Ustvarjeno $(Get-Date -Format s) iz $source." |
        Set-Content -Encoding utf8 (Join-Path $TestRoot $marker)
    New-Item -ItemType Directory -Force -Path (Join-Path $TestRoot '01_Projekti\01_Razvojni projekti') | Out-Null
    $target = Join-Path $TestRoot $library.Name
    # Kopija (vir se samo bere). Master modeli, arhiv in STEP-i municije se ne kopirajo.
    & robocopy $library.FullName $target /E /XD (Join-Path $library.FullName '01_Master_modeli') (Join-Path $library.FullName '99_Arhiv') (Join-Path $library.FullName 'STEP-i municije') OldVersions /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "Kopiranje knjižnice ni uspelo (robocopy $LASTEXITCODE)." }
    New-Item -ItemType Directory -Force -Path (Join-Path $target '01_Master_modeli') | Out-Null
    Write-Host "  knjižnica kopirana v $target"
}

# 2. Konfiguracija testnega profila (samo če še ne obstaja – nastavitev se ne prepisuje)
$configDir = Join-Path $localRoot 'Configuration'
$machine = Join-Path $configDir 'machine.json'
if (-not (Test-Path $machine)) {
    New-Item -ItemType Directory -Force -Path $configDir | Out-Null
    [ordered]@{ SchemaVersion = 1; StorageRoot = $TestRoot } | ConvertTo-Json | Set-Content -Encoding utf8 $machine
    Write-Host "Zapisan $machine"
}

# 3. Zagon s profilom
$env:SVAROX_SEM_PROFILE = $profileName
if (-not $NoApp) {
    $exe = Join-Path $repo "src\SEM.App\bin\$Configuration\net10.0-windows\EngineeringManager.exe"
    if (-not (Test-Path $exe)) { throw "EngineeringManager.exe ne obstaja: $exe (prevedi SEM.App)." }
    Start-Process -FilePath $exe
    Write-Host "Zagnan Engineering Manager (profil $profileName)."
}
if (-not $NoInventor) {
    $inventor = Join-Path $env:ProgramFiles 'Autodesk\Inventor 2027\Bin\Inventor.exe'
    if (-not (Test-Path $inventor)) { throw "Inventor 2027 ni najden: $inventor" }
    Start-Process -FilePath $inventor
    Write-Host "Zagnan Inventor 2027 (profil $profileName) – zavihek SVAROX TEST."
}
Write-Host "Testni profil: $localRoot  |  StorageRoot: $TestRoot"
