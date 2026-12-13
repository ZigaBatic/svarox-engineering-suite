-- SVAROX Engineering Suite – migracija 0003: proizvodni potrjevalec izdaje (D32, faza 04b).
-- Mfg. Approved By v Inventorju; potrjevalec konstrukcije ostane v ApprovedBy.

ALTER TABLE DocumentRevisions ADD COLUMN MfgApprovedBy TEXT;
