-- SVAROX Engineering Suite – migracija 0005: lastnosti izdane revizije za stran »Knjižnica« (04d-2).
-- Ob izdaji se iz iProperties knjižnične kopije zapišejo gabariti (pravilo Gabariti), material in postopek izdelave.
-- Revizije, izdane pred to migracijo, imajo te vrednosti prazne.

ALTER TABLE DocumentRevisions ADD COLUMN Gabariti TEXT;
ALTER TABLE DocumentRevisions ADD COLUMN Material TEXT;
ALTER TABLE DocumentRevisions ADD COLUMN PostopekIzdelave TEXT;
