<#
.SYNOPSIS
  Referenčni primeri kalkulatorja linka (05b, D38): vhode iz JSON vpiše v KOPIJO Excela V8.38, Excel izračuna,
  rezultati se zapišejo v JSON za teste (tests/SEM.UnitTests/LinkReference/expected).
.DESCRIPTION
  Original se samo kopira (nikoli ne odpre za pisanje). Uporabi lastno nevidno instanco Excela in jo na koncu zapre.
  Vhodi v primerih so nevtralni (izmišljene mere, ne izdelki).
.EXAMPLE
  powershell -ExecutionPolicy Bypass -File D:\Dev\svarox-engineering-suite\tools\Export-LinkReference.ps1 -Workbook "<pot>\generic_3D_link_geometry.xlsx"
#>
param(
    [Parameter(Mandatory = $true)][string]$Workbook,
    [string]$Cases = '',
    [string]$Output = ''
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $Cases) { $Cases = Join-Path $root '..\tests\SEM.UnitTests\LinkReference\cases' }
if (-not $Output) { $Output = Join-Path $root '..\tests\SEM.UnitTests\LinkReference\expected' }
if (-not (Test-Path -LiteralPath $Workbook)) { throw "Delovni zvezek ne obstaja: $Workbook" }
New-Item -ItemType Directory -Force -Path $Output | Out-Null
$temp = Join-Path ([IO.Path]::GetTempPath()) ("SEM_LinkReference_" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp | Out-Null
$copy = Join-Path $temp 'link_copy.xlsx'
Copy-Item -LiteralPath $Workbook -Destination $copy

function Convert-Cell($v) {
    if ($null -eq $v) { return $null }
    if ($v -is [int] -and $v -lt -2146820000) { return '#ERR' }   # Excelova napaka (#N/A, #DIV/0! …)
    if ($v -is [string] -and $v -eq '') { return $null }
    if ($v -is [bool]) { return $v }
    return $v
}
function Read-Range($sheet, [string]$address) {
    $vals = $sheet.Range($address).Value2
    $rows = $vals.GetLength(0); $cols = $vals.GetLength(1)
    $out = @()
    for ($r = 1; $r -le $rows; $r++) {
        $row = @()
        for ($c = 1; $c -le $cols; $c++) { $row += , (Convert-Cell $vals[$r, $c]) }
        $out += , $row
    }
    return , $out
}
function Placement([string]$p) { switch ($p) { 'PlusY' { '+Y' } 'MinusY' { '-Y' } default { 'Both' } } }

$excel = New-Object -ComObject Excel.Application
$excel.Visible = $false
$excel.DisplayAlerts = $false
$excel.ScreenUpdating = $false
try {
    $wb = $excel.Workbooks.Open($copy, 0, $false)
    $g = $wb.Worksheets.Item('Geometry_3D')
    $calc = $wb.Worksheets.Item('Calculator')
    $solver = $wb.Worksheets.Item('Solver_Adaptive')
    $export = $wb.Worksheets.Item('iLogic_Export')
    $geom = $wb.Worksheets.Item('iLogic_Geometry')
    $version = [string]$export.Range('A1').Value2

    foreach ($file in Get-ChildItem -LiteralPath $Cases -Filter *.json | Sort-Object Name) {
        $case = Get-Content -LiteralPath $file.FullName -Raw -Encoding UTF8 | ConvertFrom-Json
        $b = $case.Body
        $g.Range('B3').Value2 = [double]$b.HeightZ; $g.Range('B4').Value2 = [double]$b.WidthX; $g.Range('B5').Value2 = [double]$b.TopTaperHeightXZ
        $g.Range('B6').Value2 = [double]$b.TopWidthX; $g.Range('B7').Value2 = [double]$b.BottomZ
        $g.Range('E3').Value2 = [double]$b.WidthY; $g.Range('E5').Value2 = [double]$b.TopWidthY; $g.Range('E6').Value2 = [double]$b.TaperYZStart

        $calc.Range('D3').Value2 = [double]$case.BodyClearance   # definicija BODY01 ostane
        $rows = @(7, 8)
        for ($n = 0; $n -lt 2; $n++) {
            $r = $rows[$n]; $s = $case.SlotLimiters[$n]
            $calc.Range("A$r").Value2 = $s.Id
            $calc.Range("D$r").Value2 = [double]$s.SlotX; $calc.Range("E$r").Value2 = [double]$s.SlotZ
            $calc.Range("F$r").Value2 = [double]$s.SlotOffsetX; $calc.Range("G$r").Value2 = [double]$s.SlotOffsetZ
            $calc.Range("H$r").Value2 = [double]$s.LimiterX; $calc.Range("I$r").Value2 = [double]$s.LimiterZ
            $calc.Range("J$r").Value2 = [double]$s.LimiterOffsetX; $calc.Range("K$r").Value2 = [double]$s.LimiterOffsetZ
            $calc.Range("M$r").Value2 = [double]$s.DY; $calc.Range("O$r").Value2 = [double]$s.Thickness
        }
        $rows = @(11, 12)
        for ($n = 0; $n -lt 2; $n++) {
            $r = $rows[$n]; $v = $case.VSlots[$n]
            $calc.Range("A$r").Value2 = $v.Id
            $calc.Range("D$r").Value2 = [double]$v.OuterX; $calc.Range("E$r").Value2 = [double]$v.OuterZ; $calc.Range("F$r").Value2 = [double]$v.InnerDistance
            $calc.Range("G$r").Value2 = [double]$v.InnerX; $calc.Range("H$r").Value2 = [double]$v.InnerZ; $calc.Range("I$r").Value2 = [double]$v.Clearance
            $calc.Range("L$r").Value2 = [double]$v.DY; $calc.Range("O$r").Value2 = [double]$v.Thickness
        }
        for ($n = 0; $n -lt 10; $n++) {
            $r = 16 + $n
            $i = if ($n -lt $case.Instances.Count) { $case.Instances[$n] } else { $null }
            if ($null -eq $i) {
                foreach ($col in 'A', 'B', 'C', 'E', 'F', 'H') { [void]$calc.Range("$col$r").ClearContents() }
                continue
            }
            $calc.Range("A$r").Value2 = $(if ($i.Active) { 'Y' } else { 'N' })
            $calc.Range("B$r").Value2 = $i.Name; $calc.Range("C$r").Value2 = $i.DefinitionId
            $calc.Range("E$r").Value2 = [double]$i.RefX; $calc.Range("F$r").Value2 = (Placement $i.Placement); $calc.Range("H$r").Value2 = [double]$i.RefZ
        }
        $st = $case.Settings
        $solver.Range('B3').Value2 = [double]$st.XySearchMin; $solver.Range('B4').Value2 = [double]$st.XySearchMax
        $solver.Range('B5').Value2 = [double]$st.ZSearchMin; $solver.Range('B6').Value2 = [double]$st.ZSearchMax
        $solver.Range('B7').Value2 = [double]$st.CoarseSegments
        $solver.Range('B9').Value2 = $(if ($st.Strategy -eq 'NominalClamped') { 'Nominal clamped' } else { 'Maximum feasible extension' })
        $solver.Range('B10').Value2 = [double]$st.NominalPivotX
        $m = $case.M9
        $calc.Range('C31').Value2 = [double]$m.Pitch; $calc.Range('C32').Value2 = [double]$m.FanTipMax; $calc.Range('C33').Value2 = [double]$m.FanButtMax
        $calc.Range('C34').Value2 = [double]$m.PitchLineX; $calc.Range('C36').Value2 = [double]$m.PitchLineZ
        $export.Range('B2').Value2 = [double]$case.TargetAngle

        $excel.CalculateFull()
        $result = [ordered]@{
            Case = $file.BaseName
            Workbook = $version
            Solver = Read-Range $solver 'D3:J8'
            Selection = Read-Range $solver 'AS3:AX8'
            Kinematics = Read-Range $calc 'A48:W53'
            M9 = Read-Range $calc 'K32:L40'
            ILogicExport = Read-Range $export 'A5:Y10'
            Geometry = Read-Range $geom 'A6:B59'
        }
        $json = $result | ConvertTo-Json -Depth 6
        [IO.File]::WriteAllText((Join-Path $Output ($file.BaseName + '.json')), $json, (New-Object Text.UTF8Encoding($false)))
        Write-Host "  $($file.BaseName): OK"
    }
    $wb.Close($false)
}
catch { Write-Host ($_.InvocationInfo.PositionMessage); throw }
finally {
    $excel.Quit()
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($excel)
    [GC]::Collect(); [GC]::WaitForPendingFinalizers()
    Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue
}
Write-Host "Referenčni rezultati: $Output"
