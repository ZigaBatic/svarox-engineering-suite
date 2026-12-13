-- SVAROX Engineering Suite – migracija 0008: register strelivnih členov (ammunition links) po kalibrskih skupinah (D39).
-- Vrednosti uporablja kalkulator linka za primerjavo s trakom streliva (FAN). Ob izračunu se kopirajo v zapis izračuna.
-- Vnaprej je vpisan samo M9 (skupina 30, 12,7×99) z vrednostmi iz Excela generic_3D_link_geometry.xlsx V8.38;
-- ostale člene vpiše uporabnik (vrednosti se ne izmišljajo).

CREATE TABLE AmmoLinks (
    AmmoLinkID   TEXT PRIMARY KEY,
    GroupID      TEXT NOT NULL REFERENCES ProjectGroups (GroupID),
    Code         TEXT NOT NULL,
    Name         TEXT NOT NULL,
    Pitch        REAL NOT NULL,      -- korak (razdalja med naboji) [mm]
    FanTipMax    REAL NOT NULL,      -- največji kot FAN TIP [°]
    FanButtMax   REAL NOT NULL,      -- največji kot FAN BUTT [°]
    Source       TEXT,
    Note         TEXT,
    IsActive     INTEGER NOT NULL DEFAULT 1,
    CreatedAt    TEXT NOT NULL,
    CreatedBy    TEXT NOT NULL,
    ModifiedAt   TEXT,
    ModifiedBy   TEXT,
    UNIQUE (GroupID, Code)
);

INSERT INTO AmmoLinks (AmmoLinkID, GroupID, Code, Name, Pitch, FanTipMax, FanButtMax, Source, CreatedAt, CreatedBy)
SELECT '7c1e2f4a-58d3-4b0e-9a61-3f2d8c5b9e17', GroupID, 'M9', 'M9 (12,7×99)', 23.585, 15.75, 2.5,
       'Global Ordnance M9 drawing (Excel generic_3D_link_geometry V8.38, Calculator C31:C33)',
       strftime('%Y-%m-%dT%H:%M:%fZ','now'), 'SYSTEM'
FROM ProjectGroups WHERE GroupCode = '30';
