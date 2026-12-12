-- SVAROX Engineering Suite – migracija 0001: začetna shema (DATABASE_SCHEMA.md v0.1)
-- Ključi: TEXT UUID. Čas: UTC ISO 8601 (TEXT). Poti: RootKey + RelativePath (ločilo '/').
-- Tabelo SchemaMigrations vodi MigrationRunner, zato je tukaj ni.

-- ── Sistem ──────────────────────────────────────────────────────────────
CREATE TABLE Users (
    UserID          TEXT PRIMARY KEY,
    WindowsAccount  TEXT NOT NULL UNIQUE COLLATE NOCASE,
    DisplayName     TEXT NOT NULL,
    Initials        TEXT,
    Active          INTEGER NOT NULL DEFAULT 1 CHECK (Active IN (0, 1)),
    CreatedAt       TEXT NOT NULL,
    CreatedBy       TEXT NOT NULL,
    ModifiedAt      TEXT,
    ModifiedBy      TEXT
);

CREATE TABLE Settings (
    SettingID   TEXT PRIMARY KEY,
    Key         TEXT NOT NULL,
    Scope       TEXT NOT NULL CHECK (Scope IN ('MACHINE', 'USER', 'CENTRAL')),
    Value       TEXT,
    UserID      TEXT REFERENCES Users (UserID),
    CreatedAt   TEXT NOT NULL,
    CreatedBy   TEXT NOT NULL,
    ModifiedAt  TEXT,
    ModifiedBy  TEXT
);
CREATE UNIQUE INDEX UX_Settings_Key ON Settings (Key, Scope, IFNULL(UserID, ''));

-- Audit Trail: samo dodajanje (SRS 34). Brez FK na projekte/dokumente – zapis mora preživeti brisanje.
CREATE TABLE AuditEvents (
    EventID      TEXT PRIMARY KEY,
    OccurredAt   TEXT NOT NULL,
    UserID       TEXT,
    Module       TEXT NOT NULL,
    Operation    TEXT NOT NULL,
    EntityType   TEXT,
    EntityID     TEXT,
    ProjectID    TEXT,
    DocumentID   TEXT,
    Result       TEXT NOT NULL,
    DetailsJson  TEXT
);
CREATE INDEX IX_AuditEvents_OccurredAt ON AuditEvents (OccurredAt);
CREATE INDEX IX_AuditEvents_Entity ON AuditEvents (EntityType, EntityID);

CREATE TRIGGER TR_AuditEvents_NoUpdate BEFORE UPDATE ON AuditEvents
BEGIN SELECT RAISE(ABORT, 'AuditEvents je samo za dodajanje (UPDATE ni dovoljen).'); END;
CREATE TRIGGER TR_AuditEvents_NoDelete BEFORE DELETE ON AuditEvents
BEGIN SELECT RAISE(ABORT, 'AuditEvents je samo za dodajanje (DELETE ni dovoljen).'); END;

-- ── Predloge projektov ──────────────────────────────────────────────────
CREATE TABLE ProjectTemplates (
    TemplateID  TEXT PRIMARY KEY,
    Code        TEXT NOT NULL UNIQUE,
    Name        TEXT NOT NULL,
    CreatedAt   TEXT NOT NULL,
    CreatedBy   TEXT NOT NULL,
    ModifiedAt  TEXT,
    ModifiedBy  TEXT
);

CREATE TABLE ProjectTemplateVersions (
    VersionID     TEXT PRIMARY KEY,
    TemplateID    TEXT NOT NULL REFERENCES ProjectTemplates (TemplateID),
    Version       TEXT NOT NULL,
    RootKey       TEXT,
    RelativePath  TEXT,
    Checksum      TEXT,
    ReleasedAt    TEXT,
    CreatedAt     TEXT NOT NULL,
    CreatedBy     TEXT NOT NULL,
    ModifiedAt    TEXT,
    ModifiedBy    TEXT,
    UNIQUE (TemplateID, Version)
);

-- ── Projekti ────────────────────────────────────────────────────────────
CREATE TABLE ProjectGroups (
    GroupID                   TEXT PRIMARY KEY,
    GroupCode                 TEXT NOT NULL UNIQUE,
    Name_SLO                  TEXT NOT NULL,
    Name_ENG                  TEXT,
    Description               TEXT,
    FolderName                TEXT NOT NULL UNIQUE,
    Active                    INTEGER NOT NULL DEFAULT 1 CHECK (Active IN (0, 1)),
    DefaultProjectTemplateID  TEXT REFERENCES ProjectTemplates (TemplateID),
    CreatedAt                 TEXT NOT NULL,
    CreatedBy                 TEXT NOT NULL,
    ModifiedAt                TEXT,
    ModifiedBy                TEXT
);

CREATE TABLE ProjectTypes (
    TypeID        TEXT PRIMARY KEY,
    Code          TEXT NOT NULL UNIQUE,
    NumberPrefix  TEXT NOT NULL DEFAULT '',
    Name_SLO      TEXT NOT NULL,
    Name_ENG      TEXT
);

CREATE TABLE ProjectStatuses (
    StatusID  TEXT PRIMARY KEY,
    Code      TEXT NOT NULL UNIQUE,
    Name_SLO  TEXT NOT NULL,
    Name_ENG  TEXT,
    IsClosed  INTEGER NOT NULL DEFAULT 0 CHECK (IsClosed IN (0, 1))
);

CREATE TABLE Customers (
    CustomerID  TEXT PRIMARY KEY,
    Code        TEXT UNIQUE,
    Name        TEXT NOT NULL,
    Country     TEXT,
    Contact     TEXT,
    CreatedAt   TEXT NOT NULL,
    CreatedBy   TEXT NOT NULL,
    ModifiedAt  TEXT,
    ModifiedBy  TEXT
);

CREATE TABLE Projects (
    ProjectID                 TEXT PRIMARY KEY,
    ProjectNumber             TEXT NOT NULL UNIQUE,
    GroupID                   TEXT NOT NULL REFERENCES ProjectGroups (GroupID),
    TypeID                    TEXT NOT NULL REFERENCES ProjectTypes (TypeID),
    StatusID                  TEXT NOT NULL REFERENCES ProjectStatuses (StatusID),
    Title                     TEXT NOT NULL,
    CustomerID                TEXT REFERENCES Customers (CustomerID),
    ProjectTemplateVersionID  TEXT REFERENCES ProjectTemplateVersions (VersionID),
    RootKey                   TEXT,
    RelativePath              TEXT,
    IpjRelativePath           TEXT,
    CreatedAt                 TEXT NOT NULL,
    CreatedBy                 TEXT NOT NULL,
    ModifiedAt                TEXT,
    ModifiedBy                TEXT
);
CREATE INDEX IX_Projects_Group ON Projects (GroupID, TypeID);

-- Števec projektnih številk po skupini in vrsti (SequenceScope = GroupAndType, O-2).
CREATE TABLE ProjectCounters (
    GroupID     TEXT NOT NULL REFERENCES ProjectGroups (GroupID),
    TypeID      TEXT NOT NULL REFERENCES ProjectTypes (TypeID),
    NextValue   INTEGER NOT NULL DEFAULT 1 CHECK (NextValue >= 1),
    ModifiedAt  TEXT,
    ModifiedBy  TEXT,
    PRIMARY KEY (GroupID, TypeID)
);

-- ── Dokumenti in revizije ───────────────────────────────────────────────
CREATE TABLE DocumentTypes (
    TypeID  TEXT PRIMARY KEY,
    Code    TEXT NOT NULL UNIQUE,
    Name    TEXT NOT NULL,
    IsCad   INTEGER NOT NULL DEFAULT 0 CHECK (IsCad IN (0, 1))
);

CREATE TABLE RevisionStatuses (
    StatusID    TEXT PRIMARY KEY,
    Code        TEXT NOT NULL UNIQUE,
    Name_SLO    TEXT NOT NULL,
    Name_ENG    TEXT,
    AllowsEdit  INTEGER NOT NULL DEFAULT 0 CHECK (AllowsEdit IN (0, 1))
);

-- DocumentNumber = Part Number = ime datoteke (delovna številka ali po izdaji ERP številka – D15).
CREATE TABLE Documents (
    DocumentID            TEXT PRIMARY KEY,
    DocumentNumber        TEXT NOT NULL UNIQUE,
    ErpNumber             TEXT UNIQUE,
    DevelopmentNumber     TEXT,
    TypeID                TEXT NOT NULL REFERENCES DocumentTypes (TypeID),
    OriginProjectID       TEXT REFERENCES Projects (ProjectID),
    Description_SLO       TEXT,
    Description_ENG       TEXT,
    SupersedesDocumentID  TEXT REFERENCES Documents (DocumentID),
    LockedForNewUse       INTEGER NOT NULL DEFAULT 0 CHECK (LockedForNewUse IN (0, 1)),
    Nsn                   TEXT,
    NsnAssignedAt         TEXT,
    ItemNameNcs           TEXT,
    CreatedAt             TEXT NOT NULL,
    CreatedBy             TEXT NOT NULL,
    ModifiedAt            TEXT,
    ModifiedBy            TEXT
);
CREATE INDEX IX_Documents_DevelopmentNumber ON Documents (DevelopmentNumber);

CREATE TABLE DocumentRevisions (
    RevisionID           TEXT PRIMARY KEY,
    DocumentID           TEXT NOT NULL REFERENCES Documents (DocumentID),
    RevisionNumber       INTEGER NOT NULL CHECK (RevisionNumber >= 1),
    PreviousRevisionID   TEXT REFERENCES DocumentRevisions (RevisionID),
    StatusID             TEXT NOT NULL REFERENCES RevisionStatuses (StatusID),
    ChangeDescription    TEXT,
    ReleasedAt           TEXT,
    ReleasedBy           TEXT,
    ApprovedBy           TEXT,
    LibraryRootKey       TEXT,
    LibraryRelativePath  TEXT,
    CreatedAt            TEXT NOT NULL,
    CreatedBy            TEXT NOT NULL,
    ModifiedAt           TEXT,
    ModifiedBy           TEXT,
    UNIQUE (DocumentID, RevisionNumber)
);

CREATE TABLE DocumentFiles (
    FileID        TEXT PRIMARY KEY,
    RevisionID    TEXT NOT NULL REFERENCES DocumentRevisions (RevisionID),
    FileName      TEXT NOT NULL,
    RootKey       TEXT NOT NULL,
    RelativePath  TEXT NOT NULL,
    SizeBytes     INTEGER,
    Sha256        TEXT,
    CapturedAt    TEXT,
    CreatedAt     TEXT NOT NULL,
    CreatedBy     TEXT NOT NULL,
    ModifiedAt    TEXT,
    ModifiedBy    TEXT
);
CREATE INDEX IX_DocumentFiles_Sha256 ON DocumentFiles (Sha256);
CREATE INDEX IX_DocumentFiles_Revision ON DocumentFiles (RevisionID);

CREATE TABLE DocumentModelStates (
    ModelStateID  TEXT PRIMARY KEY,
    RevisionID    TEXT NOT NULL REFERENCES DocumentRevisions (RevisionID),
    Name          TEXT NOT NULL,
    IsPrimary     INTEGER NOT NULL DEFAULT 0 CHECK (IsPrimary IN (0, 1)),
    UNIQUE (RevisionID, Name)
);

CREATE TABLE DocumentReferences (
    ReferenceID          TEXT PRIMARY KEY,
    ParentRevisionID     TEXT NOT NULL REFERENCES DocumentRevisions (RevisionID),
    ChildRevisionID      TEXT REFERENCES DocumentRevisions (RevisionID),
    ChildDocumentNumber  TEXT,
    ChildModelState      TEXT,
    ReferencedPath       TEXT,
    IsResolved           INTEGER NOT NULL DEFAULT 0 CHECK (IsResolved IN (0, 1))
);
CREATE INDEX IX_DocumentReferences_Parent ON DocumentReferences (ParentRevisionID);
CREATE INDEX IX_DocumentReferences_ChildNumber ON DocumentReferences (ChildDocumentNumber);

CREATE TABLE ProjectDocumentLinks (
    LinkID      TEXT PRIMARY KEY,
    ProjectID   TEXT NOT NULL REFERENCES Projects (ProjectID),
    RevisionID  TEXT NOT NULL REFERENCES DocumentRevisions (RevisionID),
    LinkType    TEXT NOT NULL CHECK (LinkType IN ('CREATED', 'USED', 'RELEASED_FROM')),
    Notes       TEXT,
    CreatedAt   TEXT NOT NULL,
    CreatedBy   TEXT NOT NULL,
    ModifiedAt  TEXT,
    ModifiedBy  TEXT
);
CREATE INDEX IX_ProjectDocumentLinks_Project ON ProjectDocumentLinks (ProjectID);
CREATE INDEX IX_ProjectDocumentLinks_Revision ON ProjectDocumentLinks (RevisionID);

-- ── ERP ─────────────────────────────────────────────────────────────────
-- En števec za ERP številke (D16); dodelitev v transakciji.
CREATE TABLE ErpCounters (
    Scope       TEXT PRIMARY KEY,
    NextValue   INTEGER NOT NULL CHECK (NextValue >= 1),
    ModifiedAt  TEXT,
    ModifiedBy  TEXT
);

CREATE TABLE ErpSyncLog (
    SyncID      TEXT PRIMARY KEY,
    DocumentID  TEXT REFERENCES Documents (DocumentID),
    ErpNumber   TEXT NOT NULL,
    Target      TEXT NOT NULL,
    Method      TEXT NOT NULL CHECK (Method IN ('ExportFile', 'Api')),
    ExportFile  TEXT,
    Status      TEXT NOT NULL,
    Response    TEXT,
    SyncedAt    TEXT NOT NULL
);
CREATE INDEX IX_ErpSyncLog_Document ON ErpSyncLog (DocumentID);

-- ── Kalkulatorji ────────────────────────────────────────────────────────
CREATE TABLE Calculators (
    CalculatorID  TEXT PRIMARY KEY,
    Code          TEXT NOT NULL UNIQUE,
    Name_SLO      TEXT NOT NULL,
    Name_ENG      TEXT,
    GroupID       TEXT REFERENCES ProjectGroups (GroupID),
    CreatedAt     TEXT NOT NULL,
    CreatedBy     TEXT NOT NULL,
    ModifiedAt    TEXT,
    ModifiedBy    TEXT
);

CREATE TABLE CalculatorVersions (
    VersionID         TEXT PRIMARY KEY,
    CalculatorID      TEXT NOT NULL REFERENCES Calculators (CalculatorID),
    Version           TEXT NOT NULL,
    FileRelativePath  TEXT,
    Sha256            TEXT,
    ReleasedAt        TEXT,
    CreatedAt         TEXT NOT NULL,
    CreatedBy         TEXT NOT NULL,
    ModifiedAt        TEXT,
    ModifiedBy        TEXT,
    UNIQUE (CalculatorID, Version)
);

-- Izračuni se nikoli ne prepišejo (SRS 20).
CREATE TABLE CalculationRecords (
    RecordID                TEXT PRIMARY KEY,
    ProjectID               TEXT NOT NULL REFERENCES Projects (ProjectID),
    CalculatorVersionID     TEXT NOT NULL REFERENCES CalculatorVersions (VersionID),
    InputsJson              TEXT,
    ResultsJson             TEXT,
    ResultFileRelativePath  TEXT,
    Sha256                  TEXT,
    CreatedAt               TEXT NOT NULL,
    CreatedBy               TEXT NOT NULL
);
CREATE INDEX IX_CalculationRecords_Project ON CalculationRecords (ProjectID);

CREATE TRIGGER TR_CalculationRecords_NoUpdate BEFORE UPDATE ON CalculationRecords
BEGIN SELECT RAISE(ABORT, 'Izračuna ni dovoljeno prepisati – shrani nov izračun.'); END;
CREATE TRIGGER TR_CalculationRecords_NoDelete BEFORE DELETE ON CalculationRecords
BEGIN SELECT RAISE(ABORT, 'Izračuna ni dovoljeno izbrisati.'); END;

-- ── Poročila ────────────────────────────────────────────────────────────
CREATE TABLE ReportTemplates (
    TemplateID  TEXT PRIMARY KEY,
    Code        TEXT NOT NULL UNIQUE,
    Name        TEXT NOT NULL,
    Language    TEXT,
    CreatedAt   TEXT NOT NULL,
    CreatedBy   TEXT NOT NULL,
    ModifiedAt  TEXT,
    ModifiedBy  TEXT
);

CREATE TABLE ReportTemplateVersions (
    VersionID     TEXT PRIMARY KEY,
    TemplateID    TEXT NOT NULL REFERENCES ReportTemplates (TemplateID),
    Version       TEXT NOT NULL,
    RelativePath  TEXT,
    Sha256        TEXT,
    ReleasedAt    TEXT,
    CreatedAt     TEXT NOT NULL,
    CreatedBy     TEXT NOT NULL,
    ModifiedAt    TEXT,
    ModifiedBy    TEXT,
    UNIQUE (TemplateID, Version)
);

CREATE TABLE Reports (
    ReportID      TEXT PRIMARY KEY,
    ProjectID     TEXT NOT NULL REFERENCES Projects (ProjectID),
    ReportNumber  TEXT NOT NULL UNIQUE,
    TemplateID    TEXT REFERENCES ReportTemplates (TemplateID),
    Language      TEXT,
    Title         TEXT NOT NULL,
    CreatedAt     TEXT NOT NULL,
    CreatedBy     TEXT NOT NULL,
    ModifiedAt    TEXT,
    ModifiedBy    TEXT
);

CREATE TABLE ReportRevisions (
    RevisionID               TEXT PRIMARY KEY,
    ReportID                 TEXT NOT NULL REFERENCES Reports (ReportID),
    RevisionNumber           INTEGER NOT NULL CHECK (RevisionNumber >= 1),
    StatusID                 TEXT NOT NULL REFERENCES RevisionStatuses (StatusID),
    TemplateVersionID        TEXT REFERENCES ReportTemplateVersions (VersionID),
    DocxRelativePath         TEXT,
    PdfRelativePath          TEXT,
    Sha256                   TEXT,
    ReleasedAt               TEXT,
    ReleasedBy               TEXT,
    ApprovedBy               TEXT,
    ReferencedRevisionsJson  TEXT,
    CreatedAt                TEXT NOT NULL,
    CreatedBy                TEXT NOT NULL,
    ModifiedAt               TEXT,
    ModifiedBy               TEXT,
    UNIQUE (ReportID, RevisionNumber)
);

-- Pogled za modul Master Model Library (knjižnični dokumenti = izdane revizije s potjo v knjižnici).
CREATE VIEW vMasterModels AS
SELECT d.DocumentID, d.DocumentNumber, d.ErpNumber, d.DevelopmentNumber, d.Description_SLO, d.Description_ENG,
       d.LockedForNewUse, d.Nsn, r.RevisionID, r.RevisionNumber, s.Code AS RevisionStatus,
       r.LibraryRootKey, r.LibraryRelativePath, r.ReleasedAt
FROM Documents d
JOIN DocumentRevisions r ON r.DocumentID = d.DocumentID
JOIN RevisionStatuses s ON s.StatusID = r.StatusID
WHERE r.LibraryRelativePath IS NOT NULL;
