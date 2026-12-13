-- SVAROX Engineering Suite – migracija 0004: zapisi o spremembah SP-nnnn (D17, D35, faza 04c).
-- Ena vrstica na izdano spremembo (zamenljiva = nova revizija iste ERP številke, nezamenljiva = nova ERP številka).

CREATE TABLE ChangeRecords (
    ChangeID               TEXT PRIMARY KEY,
    ChangeNumber           TEXT NOT NULL UNIQUE,
    DevelopmentDocumentID  TEXT NOT NULL REFERENCES Documents (DocumentID),
    PreviousDocumentID     TEXT NOT NULL REFERENCES Documents (DocumentID),
    PreviousRevisionID     TEXT NOT NULL REFERENCES DocumentRevisions (RevisionID),
    NewDocumentID          TEXT NOT NULL REFERENCES Documents (DocumentID),
    NewRevisionID          TEXT NOT NULL REFERENCES DocumentRevisions (RevisionID),
    Kind                   TEXT NOT NULL CHECK (Kind IN ('INTERCHANGEABLE', 'NON_INTERCHANGEABLE')),
    ProposedKind           TEXT NOT NULL CHECK (ProposedKind IN ('INTERCHANGEABLE', 'NON_INTERCHANGEABLE')),
    ChangeClass            TEXT NOT NULL CHECK (ChangeClass IN ('I', 'II')),
    Reason                 TEXT NOT NULL,
    Description            TEXT NOT NULL,
    AnswersJson            TEXT NOT NULL,
    OverrideJustification  TEXT,
    StockDisposition       TEXT,
    CustomerImpact         TEXT,
    CustomerApprovalRef    TEXT,
    Verification           TEXT,
    ApprovedBy             TEXT NOT NULL,
    MfgApprovedBy          TEXT NOT NULL,
    CreatedAt              TEXT NOT NULL,
    CreatedBy              TEXT NOT NULL
);
CREATE INDEX IX_ChangeRecords_PreviousDocument ON ChangeRecords (PreviousDocumentID);
CREATE INDEX IX_ChangeRecords_NewDocument ON ChangeRecords (NewDocumentID);

-- Dokumenti zapisa (interni .docx, .pdf za stranke – 04c-2).
CREATE TABLE ChangeFiles (
    FileID        TEXT PRIMARY KEY,
    ChangeID      TEXT NOT NULL REFERENCES ChangeRecords (ChangeID),
    FileName      TEXT NOT NULL,
    RootKey       TEXT NOT NULL,
    RelativePath  TEXT NOT NULL,
    Sha256        TEXT,
    CreatedAt     TEXT NOT NULL,
    CreatedBy     TEXT NOT NULL
);
CREATE INDEX IX_ChangeFiles_Change ON ChangeFiles (ChangeID);

-- Števec številk sprememb (D35) – ista tabela števcev kot ERP (ločen Scope).
INSERT INTO ErpCounters (Scope, NextValue, ModifiedAt, ModifiedBy) VALUES ('SP', 1, strftime('%Y-%m-%dT%H:%M:%fZ','now'), 'SYSTEM');
