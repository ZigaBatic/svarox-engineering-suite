# Podatkovna baza – ER diagram (Phase 00)

Verzija 0.1 (12. 12. 2026) · SRS točke 10, 15, 16, 18, 24 · status: **predlog za potrditev**

## Splošno
- Ključi: `TEXT` UUID (GUID) za vse glavne entitete (SRS 10). Uporabniško vidne številke so ločeni stolpci z `UNIQUE`.
- Čas: UTC v ISO 8601 (`TEXT`), prikaz v lokalnem času.
- Poti: relativne na koren iz konfiguracije (`RootKey` + `RelativePath`, ločilo `/`).
- Vsaka tabela: `CreatedAt`, `CreatedBy`, `ModifiedAt`, `ModifiedBy`.
- Šifranti (statusi, vrste) kot tabele, ne kot enum v kodi → razširljivo brez prevajanja.
- SQLite: `PRAGMA foreign_keys = ON`, `journal_mode = WAL`. Tipi izbrani tako, da se 1:1 preslikajo v PostgreSQL (`TEXT`→`uuid/text`, `INTEGER`, `REAL`→`double precision`).

## ER diagram

```mermaid
erDiagram
  ProjectGroups ||--o{ Projects : vsebuje
  ProjectTypes ||--o{ Projects : vrsta
  ProjectStatuses ||--o{ Projects : status
  Customers |o--o{ Projects : "stranka (samo strankin)"
  ProjectTemplates ||--o{ Projects : "ustvarjen iz"
  ProjectTemplates ||--o{ ProjectTemplateVersions : verzije

  Projects ||--o{ ProjectDocumentLinks : uporablja
  Documents ||--o{ DocumentRevisions : revizije
  DocumentRevisions ||--o{ DocumentFiles : datoteke
  DocumentRevisions ||--o{ DocumentModelStates : "model states"
  DocumentRevisions ||--o{ DocumentReferences : "referencira (parent)"
  DocumentRevisions ||--o{ DocumentReferences : "je referenciran (child)"
  DocumentRevisions ||--o{ ProjectDocumentLinks : "revizija v projektu"
  DocumentTypes ||--o{ Documents : tip
  RevisionStatuses ||--o{ DocumentRevisions : status
  Projects |o--o{ Documents : "nastal v (izvor številke)"

  Calculators ||--o{ CalculatorVersions : verzije
  CalculatorVersions ||--o{ CalculationRecords : izracuni
  Projects ||--o{ CalculationRecords : "v projektu"

  ReportTemplates ||--o{ ReportTemplateVersions : verzije
  Projects ||--o{ Reports : "porocila (strankin)"
  Reports ||--o{ ReportRevisions : revizije
  ReportTemplateVersions ||--o{ ReportRevisions : "uporabljena predloga"

  Users ||--o{ AuditEvents : avtor
  Settings }o--|| Users : "uporabniska nastavitev (opcijsko)"
```

## Tabele

### Projekti
| Tabela | Ključni stolpci | Opomba |
|---|---|---|
| ProjectGroups | GroupID, GroupCode (UNIQUE, »30«), Name_SLO, Name_ENG, Description, FolderName (»30_12_7x99«), Active, DefaultProjectTemplateID | FolderName = ime mape skupine za projekte strank (D3) |
| ProjectTypes | TypeID, Code (DEV, CUS), NumberPrefix (»R« / »«), Name_SLO, Name_ENG | Development / Customer |
| ProjectStatuses | StatusID, Code, Name_SLO, Name_ENG, IsClosed | npr. Active, OnHold, Closed, Archived |
| Projects | ProjectID, ProjectNumber (UNIQUE, »30_0001« / »R30_0001«), GroupID, TypeID, StatusID, Title, CustomerID?, ProjectTemplateVersionID, RootKey, RelativePath, IpjRelativePath | ProjectNumber = `[R]GroupCode_NNNN`; števec po skupini in vrsti (format konfigurabilen) |
| Customers | CustomerID, Code, Name, Country, Contact | |
| ProjectCounters | GroupID, TypeID, NextValue | števec projektnih številk po skupini in vrsti (O-2), dodelitev v transakciji |
| ProjectTemplates / ProjectTemplateVersions | TemplateID, Code, Name · VersionID, Version (»1.0.0«), RelativePath, Checksum, ReleasedAt | SRS 13: predloga ima verzijo |

### Dokumenti in revizije
| Tabela | Ključni stolpci | Opomba |
|---|---|---|
| DocumentTypes | TypeID, Code (IPT, IAM, IDW, PDF, DOCX, XLSX, STEP, DXF, IMG, OTHER), IsCad | |
| Documents | DocumentID, DocumentNumber (UNIQUE, = Part Number = ime datoteke: delovna številka »R30_0001-01_01_03« / »30_0001-01« ali po izdaji ERP številka »000123«), ErpNumber (UNIQUE, NULL do izdaje), DevelopmentNumber, TypeID, OriginProjectID, Description_SLO, Description_ENG, SupersedesDocumentID?, LockedForNewUse, Nsn?, NsnAssignedAt?, ItemNameNcs? | D15–D17: nova revizija knjižničnega kosa = nov Document z novo ERP številko; stari `LockedForNewUse = 1` |
| RevisionStatuses | StatusID, Code (DEVELOPMENT, TESTING, RELEASED, SUPERSEDED, OBSOLETE), AllowsEdit | SRS 16 |
| DocumentRevisions | RevisionID, DocumentID, RevisionNumber (INTEGER, od 1), PreviousRevisionID?, StatusID, ChangeDescription, ReleasedAt, ReleasedBy, ApprovedBy, LibraryRootKey, LibraryRelativePath | UNIQUE(DocumentID, RevisionNumber); Inventorjev »Revision Number« = RevisionNumber |
| DocumentFiles | FileID, RevisionID, FileName, RootKey, RelativePath, SizeBytes, Sha256, CapturedAt | fizična datoteka (lahko več: .ipt + .pdf + .step) |
| DocumentModelStates | ModelStateID, RevisionID, Name, IsPrimary | SRS 18: model state ločen od revizije |
| DocumentReferences | ReferenceID, ParentRevisionID, ChildRevisionID?, ChildDocumentNumber, ChildModelState, ReferencedPath, IsResolved | zaznavanje manjkajočih referenc in neujemanja revizij |
| ProjectDocumentLinks | LinkID, ProjectID, RevisionID, LinkType (CREATED, USED, RELEASED_FROM), Notes | strankin projekt: katere izdane revizije uporablja |

Revizijska veriga knjižničnega kosa: `Documents.SupersedesDocumentID` (stara ERP → nova ERP), `DocumentRevisions.RevisionNumber` teče naprej (1, 2 …) po verigi. Ker ima vsaka revizija svojo ERP številko in datoteko, v knjižnici ni istoimenskih datotek (prej odprto O-8).

Tabela `ErpCounters` (Scope, NextValue) – en števec za ERP številke (D16), dodelitev v transakciji.

`MasterModels` / `MasterModelRevisions` iz SRS 24 sta **združeni** v Documents / DocumentRevisions: knjižnični dokument je dokument, katerega revizija ima `LibraryRelativePath` in status RELEASED. Sledljivost ostane popolna, izognemo se podvajanju (SRS 24: »preveri, ali lahko entitete združimo«). Pogled `vMasterModels` za modul Master Model Library.

### Kalkulatorji in poročila
| Tabela | Ključni stolpci |
|---|---|
| Calculators | CalculatorID, Code, Name_SLO, Name_ENG, GroupID? |
| CalculatorVersions | VersionID, CalculatorID, Version, FileRelativePath, Sha256, ReleasedAt |
| CalculationRecords | RecordID, ProjectID, CalculatorVersionID, InputsJson, ResultsJson, ResultFileRelativePath, Sha256, CreatedAt (nikoli prepisano – SRS 20) |
| ReportTemplates / ReportTemplateVersions | TemplateID, Code, Language · VersionID, Version, RelativePath, Sha256 |
| Reports | ReportID, ProjectID, ReportNumber (UNIQUE), TemplateID, Language, Title |
| ReportRevisions | RevisionID, ReportID, RevisionNumber, StatusID, TemplateVersionID, DocxRelativePath, PdfRelativePath, Sha256, ReleasedAt, ReleasedBy, ApprovedBy, ReferencedRevisionsJson |

### Sistem
| Tabela | Ključni stolpci |
|---|---|
| Users | UserID, WindowsAccount (UNIQUE), DisplayName, Initials, Active (lokalna identifikacija – SRS 24) |
| Settings | Key, Scope (MACHINE/USER/CENTRAL), Value, UserID? (npr. `Company.Ncage`) |
| ErpSyncLog | SyncID, DocumentID, ErpNumber, Target (»e-racuni«), Method (ExportFile/Api), ExportFile?, Status, Response, SyncedAt |
| AuditEvents | EventID, OccurredAt, UserID, Module, Operation, EntityType, EntityID, ProjectID?, DocumentID?, Result, DetailsJson (append-only, brez UPDATE/DELETE) |
| SchemaMigrations | Version, Name, AppliedAt, Checksum, AppVersion (vodi MigrationRunner) |

## Indeksi in omejitve (izbor)
- UNIQUE: Projects.ProjectNumber, Documents.DocumentNumber, DocumentRevisions(DocumentID, RevisionNumber), Reports.ReportNumber.
- Indeks: DocumentFiles.Sha256, DocumentReferences.ChildDocumentNumber, AuditEvents(OccurredAt), AuditEvents(EntityType, EntityID).
- CHECK: RevisionNumber ≥ 1; ProjectNumber ujema konfiguriran vzorec (preverja aplikacija, ne SQL – vzorec je konfigurabilen).

## Migracije
- Izvedeno v fazi 01: `0001_initial.sql` (shema), `0002_reference_data.sql` (vrste in statusi projektov, statusi revizij, vrste dokumentov, skupine D23, števec ERP). Sprožilca blokirata UPDATE/DELETE na `AuditEvents` in `CalculationRecords`.
- `database/migrations/sqlite/0001_initial.sql`, `0002_…` – vsaka v transakciji; pred vsako varnostna kopija (`VACUUM INTO` – dokumentiran konsistenten način za aktivno bazo).
- Ista številka migracije v `postgresql/` (faza 10).
