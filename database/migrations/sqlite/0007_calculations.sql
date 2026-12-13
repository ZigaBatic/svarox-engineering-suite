-- SVAROX Engineering Suite – migracija 0007: ogrodje kalkulatorjev (faza 05a, D37/D38, SRS 20).
-- Kalkulator velja za vrste projektov (DEV, CUS ali obe); izračun ima številko <Projekt>-IZnn in opombo.
-- CalculationRecords se ne spreminjajo in ne brišejo (prožilca iz 0001).

ALTER TABLE Calculators ADD COLUMN ProjectTypes TEXT;
ALTER TABLE CalculationRecords ADD COLUMN CalculationNumber TEXT;
ALTER TABLE CalculationRecords ADD COLUMN Note TEXT;
CREATE UNIQUE INDEX UX_CalculationRecords_Number ON CalculationRecords (CalculationNumber);
