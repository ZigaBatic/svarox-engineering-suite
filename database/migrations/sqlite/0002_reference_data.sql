-- SVAROX Engineering Suite – migracija 0002: šifranti (potrjene odločitve D1, D2, D16, D23)
-- ID-ji so stalni (UUID v5), da so enaki na vseh namestitvah in ob prehodu na strežnik.

INSERT INTO ProjectTypes (TypeID, Code, NumberPrefix, Name_SLO, Name_ENG) VALUES
  ('a5cf288c-e382-5701-a79f-8eecb87ebd8a', 'DEV', 'R', 'Razvojni projekt', 'Development project'),
  ('9c5549c2-1135-52ae-9724-6ce0e169bd8b', 'CUS', '',  'Strankin projekt', 'Customer project');

INSERT INTO ProjectStatuses (StatusID, Code, Name_SLO, Name_ENG, IsClosed) VALUES
  ('a5be3335-9638-5791-b3ec-6158c93f521e', 'ACTIVE', 'Aktiven', 'Active', 0),
  ('d67120c9-dcbd-5cae-87e1-679341df4bae', 'ON_HOLD', 'Na čakanju', 'On hold', 0),
  ('f400c95d-859b-536e-bb97-2deb019c9ebf', 'CLOSED', 'Zaključen', 'Closed', 1),
  ('87aa9bee-75d9-5a08-ba05-455b90b19047', 'ARCHIVED', 'Arhiviran', 'Archived', 1);

INSERT INTO RevisionStatuses (StatusID, Code, Name_SLO, Name_ENG, AllowsEdit) VALUES
  ('262c27b9-48c7-5a49-a70d-1c02a5fbb67d', 'DEVELOPMENT', 'V razvoju', 'Development', 1),
  ('a291de31-309b-54b6-8d83-74b1188f2f2a', 'TESTING', 'V testiranju', 'Testing', 1),
  ('9f81ce36-745b-5d55-9263-61a07b7593ce', 'RELEASED', 'Izdan', 'Released', 0),
  ('57403daf-fa32-55e5-aef0-7c5e4db597eb', 'SUPERSEDED', 'Nadomeščen', 'Superseded', 0),
  ('076ca1ee-0233-5410-bb2b-7baf7078352f', 'OBSOLETE', 'Opuščen', 'Obsolete', 0);

INSERT INTO DocumentTypes (TypeID, Code, Name, IsCad) VALUES
  ('e39c873f-73d3-5c51-8087-aa4c637af773', 'IPT', 'Inventor part', 1),
  ('99feec05-127b-5d57-87b9-63c3151ef833', 'IAM', 'Inventor assembly', 1),
  ('0ddb8098-178d-54ca-ab6b-2210734acb88', 'IDW', 'Inventor drawing', 1),
  ('407012cd-36c2-57b9-8f8a-c35874f729f4', 'PDF', 'PDF', 0),
  ('57e860d6-8941-5da2-956a-b1c696661d26', 'DOCX', 'Word', 0),
  ('3cc1a528-883c-57d0-ac5d-fac0554467a6', 'XLSX', 'Excel', 0),
  ('cd4bf979-6921-5729-b6b4-031b2a257260', 'STEP', 'STEP', 1),
  ('006130ae-ff9d-5a86-bdda-c41dedae7be6', 'DXF', 'DXF', 1),
  ('7114b2b6-5691-5777-8908-039c177c18f9', 'IMG', 'Slika', 0),
  ('141c10cb-f66b-5c47-bc91-064befc79437', 'OTHER', 'Drugo', 0);

INSERT INTO ProjectGroups (GroupID, GroupCode, Name_SLO, Name_ENG, FolderName, CreatedAt, CreatedBy) VALUES
  ('52e33c70-9499-5d96-b2a1-28f6754a3b76', '10', '5,56×45', '5.56×45 mm', '10_5_56x45', strftime('%Y-%m-%dT%H:%M:%fZ','now'), 'SYSTEM'),
  ('4cc5c982-3433-5b52-b481-3cadb9c6af76', '20', '7,62×51', '7.62×51 mm', '20_7_62x51', strftime('%Y-%m-%dT%H:%M:%fZ','now'), 'SYSTEM'),
  ('e7700c08-f341-5f1b-b7b3-965fc2c2e7fa', '30', '12,7×99', '12.7×99 mm', '30_12_7x99', strftime('%Y-%m-%dT%H:%M:%fZ','now'), 'SYSTEM'),
  ('249f7c9d-175a-5d55-939e-22e45fe032f9', '70', '30×173', '30×173 mm', '70_30x173', strftime('%Y-%m-%dT%H:%M:%fZ','now'), 'SYSTEM'),
  ('eb30d5d6-5be0-5ebf-9235-e0b9e4e95341', '80', '40×53 (GMG)', '40×53 mm HV (GMG)', '80_40x53', strftime('%Y-%m-%dT%H:%M:%fZ','now'), 'SYSTEM');

-- En števec ERP številk; prva številka 000001 (D16, D19).
INSERT INTO ErpCounters (Scope, NextValue, ModifiedAt, ModifiedBy) VALUES ('ERP', 1, strftime('%Y-%m-%dT%H:%M:%fZ','now'), 'SYSTEM');
