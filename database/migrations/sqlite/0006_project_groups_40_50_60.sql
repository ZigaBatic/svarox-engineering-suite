-- SVAROX Engineering Suite – migracija 0006: nove projektne skupine po šifrantu (D23, 13. 12. 2026).
-- 40 = 20 mm, 50 = 25×137 mm, 60 = 30×113 mm (oba dual feed – konfiguracija ProjectAssembly.DualFeedGroups).
-- Skupine 10, 20, 30, 70, 80 ostanejo nespremenjene. ID-ji so stalni (enaki na vseh namestitvah).

INSERT INTO ProjectGroups (GroupID, GroupCode, Name_SLO, Name_ENG, FolderName, CreatedAt, CreatedBy) VALUES
  ('5af76b5d-3c9a-4095-aaaf-bfd7813395b7', '40', '20 mm', '20 mm', '40_20', strftime('%Y-%m-%dT%H:%M:%fZ','now'), 'SYSTEM'),
  ('3225c52e-7057-4823-a9ab-52685ed844c0', '50', '25×137', '25×137 mm', '50_25x137', strftime('%Y-%m-%dT%H:%M:%fZ','now'), 'SYSTEM'),
  ('0027890d-60ef-4e40-af3a-b40a0e09b2ad', '60', '30×113', '30×113 mm', '60_30x113', strftime('%Y-%m-%dT%H:%M:%fZ','now'), 'SYSTEM');
