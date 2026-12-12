# SVAROX Engineering Suite – arhitektura (Phase 00)

Verzija dokumenta: 0.1 (12. 12. 2026) · osnova: MASTER_SPECIFICATION.md (SRS v0.2) · status: **predlog za potrditev**

Pokriva SRS točko 38: (1) končna arhitektura, (2) združljivost z Inventorjem 2027, (3) Visual Studio Solution, (5) centralna konfiguracija (povzetek, podrobno CONFIGURATION.md), (6) povezovanje modulov.

---

## 1. Načela

| Načelo | Posledica v arhitekturi |
|---|---|
| Local First – Server Ready | Poslovna logika ne pozna SQLite ali poti na disku neposredno; dostopa prek vmesnikov `IDatabaseProvider`, `IStorageProvider`. Prva implementacija: SQLite + lokalni datotečni sistem. Kasneje PostgreSQL + strežniški disk brez sprememb poslovne logike. |
| En namestitveni paket | Vse komponente (aplikacija, Add-In, skupne knjižnice, Inventor okolje) v enem `SVAROX_Engineering_Setup.exe`. |
| Glavna aplikacija deluje brez Inventorja | `SEM.App` ne referencira Inventor interop knjižnic. Vse, kar potrebuje Inventor, je v `SEM.Inventor.AddIn` (in po potrebi v izoliranem `SEM.Inventor.Interop`). |
| Add-In je tanek | Add-In ne vsebuje poslovne logike; kliče iste servise (`SEM.Core`, `SEM.Projects` …) kot aplikacija. Daljše operacije in UI odpre v glavni aplikaciji. |
| Obstoječe ostane | iLogic pravila ostanejo VB.NET v `03_iLogic`; predloge, Design Data in materialna knjižnica se distribuirajo kot vsebina (assets), ne prepisujejo. |
| Brez fiksnih poti | Vse poti izhajajo iz `StorageRoot` v konfiguraciji; v bazi relativne poti. |

## 2. Združljivost z Inventorjem 2027 (SRS 38/2)

Ugotovitve (vir: Autodesk dokumentacija in blog, december 2026):

| Tema | Ugotovitev | Posledica |
|---|---|---|
| Runtime Inventorja | Inventor 2025 in 2026 tečeta na .NET 8; **Inventor 2027 na .NET 10**. Add-Ini, prevedeni za .NET 8, v 2027 delujejo brez ponovnega prevajanja (binarna združljivost), Autodesk pa priporoča prevod za .NET 10. | Ciljni okvir: **`net10.0-windows`** za vse projekte (Add-In, WPF aplikacija, skupne knjižnice). Ena verzija runtime-a za celoten paket. |
| Konflikti odvisnosti | Od 2025 Add-Ini privzeto tečejo v istem kontekstu kot Inventor → konflikt verzij NuGet paketov z Inventorjem ali drugimi Add-Ini povzroči napako. Inventor 2027 omogoča ločen AssemblyLoadContext z elementom `<UseInventorAssemblyContext>0</UseInventorAssemblyContext>` v `.addin` datoteki. | `.addin` uporablja ločen AssemblyLoadContext. Število NuGet paketov v Add-Inu minimalno. **Test v fazi 03** (SQLite native knjižnica v procesu Inventorja). |
| Interop | `Autodesk.Inventor.interop.dll` iz `C:\Program Files\Autodesk\Inventor 2027\Bin\` (Embed Interop Types = False, Copy Local po Autodeskovih navodilih) ali NuGet `Autodesk.Inventor.Sdk` (podpira 2025–2027). | Pot do Inventorja se ne zapiše trdno; MSBuild lastnost `InventorBin`. Odločitev med lokalno referenco in NuGet SDK v fazi 03. |
| Razvojno okolje | Visual Studio z .NET 10 SDK. | **Preveriti** zahtevano verzijo Visual Studia za .NET 10 in Autodeskov Add-In wizard za 2027 (SDK v `Inventor 2027\SDK`). |
| Zero Document ribbon | Inventor ima ribbon brez odprtega dokumenta (`ZeroDoc`). | Zavihek SVAROX tudi na ZeroDoc – **preveriti v fazi 03** (SRS 25). |
| IPJ API | `DesignProjectManager` (seznam, ustvarjanje, aktiviranje projektov, library paths). Aktivacija ni mogoča, če so odprti dokumenti. | Add-In pred aktivacijo preveri `Documents.Count`; nikoli ne zapira dokumentov (SRS 14). |

Odprto za fazo 03 (ni preverjeno): API za nastavitev Application Options iz XML, lokacija in format iLogic Event Triggers (`RulesOnEvents.xml`), iLogic External Rule Directories prek API.

## 3. Komponente in odvisnosti

```mermaid
flowchart TB
  subgraph Procesi
    APP[SEM.App<br/>WPF - Engineering Manager]
    ADDIN[SEM.Inventor.AddIn<br/>v procesu Inventor.exe]
    INST[Installer<br/>SVAROX_Engineering_Setup.exe]
  end
  subgraph Knjiznice
    CORE[SEM.Core<br/>konfiguracija, poti, rezultati, uporabnik]
    DOM[SEM.Domain<br/>entitete, pravila številčenja]
    LOG[SEM.Logging<br/>Logger + AuditTrail]
    DB[SEM.Database<br/>IDatabaseProvider, SQLite, migracije]
    STO[SEM.Storage<br/>IStorageProvider, kontrolne vsote]
    PRJ[SEM.Projects]
    LIB[SEM.Library]
    REV[SEM.Revisions]
    ASM[SEM.Assemblies]
    CAL[SEM.Calculators]
    REP[SEM.Reporting]
    DOC[SEM.Documents]
    INV[SEM.Inventor.Interop<br/>IPJ, iProperties, reference]
  end
  APP --> PRJ & LIB & REV & ASM & CAL & REP & DOC
  ADDIN --> PRJ & LIB & REV & ASM & INV
  ASM --> INV
  PRJ & LIB & REV & ASM & CAL & REP & DOC --> DOM & DB & STO & LOG & CORE
  DB & STO & LOG --> CORE
  DOM --> CORE
  INST -.konfigurira.-> CORE
```

Pravila odvisnosti:
- `SEM.Core`, `SEM.Domain` – brez zunanjih odvisnosti (razen .NET).
- Samo `SEM.Inventor.Interop` in `SEM.Inventor.AddIn` referencirata Inventor interop.
- `SEM.App` ne referencira `SEM.Inventor.*` → aplikacija se zažene brez Inventorja. Funkcije, ki potrebujejo Inventor (npr. pregled referenc), aplikacija zahteva prek Add-Ina (glej točko 5).
- Moduli med seboj komunicirajo prek vmesnikov v `SEM.Domain` (npr. `IProjectService`), ne prek konkretnih razredov.

## 4. Visual Studio Solution (SRS 38/3)

```
SVAROX_Engineering_Suite.sln
├── src/
│   ├── SEM.Core               (net10.0)          konfiguracija, PathResolver, Result<T>, uporabnik, verzija
│   ├── SEM.Domain             (net10.0)          entitete, vrednostni tipi (ProjectNumber, PartNumber, RevisionNumber), vmesniki servisov
│   ├── SEM.Logging            (net10.0)          ILogger, ILogSink (datoteka, rotacija), IAuditTrail (baza)
│   ├── SEM.Database           (net10.0)          IDatabaseProvider, SqliteProvider, MigrationRunner, repozitoriji
│   ├── SEM.Storage            (net10.0)          IStorageProvider, LocalFileStorage, SHA-256, relativne poti
│   ├── SEM.Projects           (net10.0)          register, New Project Wizard logika, predloge projektov, IPJ opis
│   ├── SEM.Library            (net10.0)          Master Model Library
│   ├── SEM.Revisions          (net10.0)          Revision Manager
│   ├── SEM.Assemblies         (net10.0)          Assembly Manager (podatki; branje strukture prek Interop)
│   ├── SEM.Calculators        (net10.0)          Calculator Framework
│   ├── SEM.Reporting          (net10.0)          Customer Report Manager (DOCX/PDF)
│   ├── SEM.Documents          (net10.0)          Document Manager
│   ├── SEM.Inventor.Interop   (net10.0-windows)  ovoj okoli Inventor API (IPJ, iProperties, reference, BOM)
│   ├── SEM.Inventor.AddIn     (net10.0-windows)  ApplicationAddInServer, Ribbon, ukazi, .addin manifest
│   └── SEM.App                (net10.0-windows, WPF, MVVM)
├── tests/
│   ├── UnitTests              (xUnit) – Core, Domain, številčenje, migracije na SQLite v pomnilniku
│   ├── IntegrationTests       – baza + datotečni sistem v začasni mapi
│   ├── InventorTests          – ročno sprožen testni Add-In ukaz + protokol (Inventor ni na CI)
│   └── InstallationTests      – kontrolni seznam + skripte (PowerShell)
├── assets/                    (glej FOLDER_STRUCTURE.md – vsebina za namestitev)
├── config/                    privzeta konfiguracija (JSON) + shema
├── database/migrations/       sqlite/ in postgresql/ (SQL skripte, številčene)
├── installer/                 Inno Setup skripta (predlog, glej INSTALLATION_PLAN.md)
├── tools/                     inventura, preverjanje kontrolnih vsot, izvoz manifesta
└── docs/
```

Predlagane brezplačne odvisnosti (brez plačljivih – SRS 3):

| Paket | Namen | Licenca |
|---|---|---|
| Microsoft.Data.Sqlite | SQLite dostop | MIT |
| Dapper | preslikava SQL ↔ objekti (lažja od EF Core; manj konfliktov v procesu Inventorja) | Apache 2.0 |
| CommunityToolkit.Mvvm | MVVM v WPF | MIT |
| DocumentFormat.OpenXml | DOCX poročila | MIT |
| xUnit | testi | Apache 2.0 |
| Npgsql | PostgreSQL – šele v fazi 10 | PostgreSQL |

PDF iz DOCX: odprto (Word prek COM, če je nameščen, ali brezplačna knjižnica) – odločitev v fazi 06.

## 5. Povezovanje modulov (SRS 38/6)

### Aplikacija ↔ Add-In
- Oba uporabljata isto bazo in iste servise. Aktivna baza je ena (lokalni disk, `%LOCALAPPDATA%\SVAROX\Engineering Suite\Database\sem.db`), SQLite v načinu WAL (sočasno branje aplikacije in Add-Ina na istem računalniku).
- Ukazi iz Add-Ina, ki potrebujejo UI (New Project, Master Library …), zaženejo `SEM.App.exe` z argumentom (`--open project <ProjectID>`). Če aplikacija že teče, se argument preda obstoječi instanci (named pipe `SVAROX.SEM.<uporabnik>`).
- Operacije, ki potrebujejo Inventor, a jih sproži aplikacija (pregled referenc, branje iProperties neodprtih datotek), gredo prek istega named pipe v obratni smeri; če Inventor ne teče, aplikacija to jasno sporoči (SRS 25: aplikacija deluje brez Inventorja). Alternativa za branje iProperties brez Inventorja: Apprentice Server – **preveriti** razpoložljivost v .NET 10.

### Plasti znotraj modula
`ViewModel (App/AddIn) → Service (SEM.<Modul>) → Repository (SEM.Database) / Storage (SEM.Storage)`; vsak servis piše tehnični log (`ILogger`) in, kjer gre za poslovni dogodek, AuditEvent (`IAuditTrail`).

### Transakcije in obnova (SRS 12)
New Project Wizard: (1) validacija → (2) rezervacija številke v transakciji → (3) kopiranje predloge v začasno mapo `<cilj>.tmp` → (4) preimenovanje v končno mapo → (5) IPJ → (6) zapis v register (commit). Napaka v korakih 3–5 → brisanje `.tmp`, rollback; napaka po koraku 4 → mapa ostane, zapis `RECOVERY_REQUIRED` v AuditEvents in jasno sporočilo.

## 6. Centralna konfiguracija (povzetek)
Glej `CONFIGURATION.md`. Ena osnovna lokacija `StorageRoot`; ostale poti relativne nanjo; lokalna konfiguracija uporabnika v `%LOCALAPPDATA%`, skupna v `02_Knjižnica\08_Engineering_Manager\02_Configuration`.

## 7. Logiranje
- Tehnični log: `%LOCALAPPDATA%\SVAROX\Engineering Suite\Logs\SEM_<datum>.log`, rotacija dnevno, hramba 30 dni, nato zip v `Logs\Archive`.
- Format vrstice: `čas | nivo | verzija | modul | operacija | uporabnik | projekt | dokument | rezultat | trajanje ms | sporočilo` (+ exception in stack trace v naslednjih vrsticah).
- Audit Trail: tabela `AuditEvents` (trajno, ne rotira).
- iLogic pravila: skupna knjižnica `SVAROX_Log.vb` (AddVbFile) z enakim formatom v `Logs\iLogic_<datum>.log` – faza 07.
- Namestitveni log: `%TEMP%\SVAROX_Setup_<čas>.log` + kopija v `Logs\Install`.
