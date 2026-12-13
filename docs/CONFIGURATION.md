# Centralna konfiguracija (Phase 00)

Verzija 0.1 (12. 12. 2026) · SRS točke 6, 7 · status: **predlog za potrditev**

## Plasti konfiguracije
| Plast | Lokacija | Vsebina |
|---|---|---|
| Privzeto (distribucija) | `%ProgramFiles%\SVAROX\Engineering Suite\EngineeringManager\config\default.json` | relativna imena map, vzorci številk – samo za branje |
| Centralno (poslovno) | `<LibraryRoot>\08_Engineering_Manager\02_Configuration\central.json` | skupna pravila podjetja (imena map, skupine, vzorci) |
| Računalnik | `%LOCALAPPDATA%\SVAROX\Engineering Suite\Configuration\machine.json` | `StorageRoot`, `InventorVersion`, lokacija aktivne baze |
| Uporabnik | `%LOCALAPPDATA%\SVAROX\Engineering Suite\Configuration\user.json` | jezik UI, zadnji projekti |

Vrstni red veljavnosti: uporabnik > računalnik > centralno > privzeto. Absolutna pot se zapiše **samo** v `machine.json` (StorageRoot), vse ostalo je relativno.

### Profil (D33)
Okoljska spremenljivka `SVAROX_SEM_PROFILE` (samo črke, npr. `Test`) izbere ločeno lokalno mapo
`%LOCALAPPDATA%\SVAROX\Engineering Suite (Test)` – svoje `machine.json`/`user.json`, bazo, loge in ERP števec – ter ločena imena pipe-ov.
`%SEM_LOCALROOT%` v konfiguraciji je lokalna mapa trenutnega profila (brez profila `%LOCALAPPDATA%\SVAROX\Engineering Suite`).
V testnem profilu mora biti baza v mapi profila, StorageRoot pa mora vsebovati `SVAROX_TEST_ROOT.txt`; sicer aplikacija ne zažene,
Add-In pa ne piše v bazo. Zagon: `tools\Start-TestProfile.ps1` (privzeti StorageRoot `C:\SVAROX_Test`).

## Ključi (SRS 7) in privzete vrednosti

Vrednosti so iz inventure 12. 12. 2026 (`Inventura_2026-12-12`).

```json
{
  "SchemaVersion": 1,
  "StorageRoot": "C:\\Users\\<uporabnik>\\Dropbox\\01_Svarox Defence",
  "ProjectsRoot": "01_Projekti",
  "DevelopmentProjectsRoot": "{ProjectsRoot}\\01_Razvojni projekti\\{GroupFolder}",
  "CustomerProjectsRoot": "{ProjectsRoot}\\{GroupFolder}",
  "LibraryRoot": "02_Knjižnica",
  "MasterModelsRoot": "{LibraryRoot}\\01_Master_modeli",
  "InventorTemplatesRoot": "{LibraryRoot}\\02_Templates",
  "ExternalRulesRoot": "{LibraryRoot}\\03_iLogic",
  "ReferenceListsRoot": "{LibraryRoot}\\04_Seznami",
  "InventorDesignDataRoot": "{LibraryRoot}\\05_Nastavitve_inventor\\01_Design Data",
  "MaterialLibrariesRoot": "{LibraryRoot}\\05_Nastavitve_inventor\\02_Material Database\\02_Inventor",
  "ApplicationOptionsRoot": "{LibraryRoot}\\05_Nastavitve_inventor\\03_Application Options",
  "ProjectTemplateRoot": "{LibraryRoot}\\06_Projektna_predloga",
  "CalculatorRoot": "{LibraryRoot}\\07_Kalkulatorji",
  "EngineeringManagerRoot": "{LibraryRoot}\\08_Engineering_Manager",
  "ReportTemplatesRoot": "{LibraryRoot}\\09_Predloge_porocil",
  "DocumentationRoot": "{EngineeringManagerRoot}\\04_Documentation",
  "BackupRoot": "{EngineeringManagerRoot}\\05_Backup",
  "CentralConfigFile": "{EngineeringManagerRoot}\\02_Configuration\\central.json",
  "LogsRoot": "%SEM_LOCALROOT%\\Logs",
  "LogRetentionDays": 30,
  "DatabaseProvider": "Sqlite",
  "DatabaseLocation": "%SEM_LOCALROOT%\\Database\\sem.db",
  "InventorVersion": "2027",
  "Numbering": {
    "ProjectNumberPattern": "{TypePrefix}{GroupCode}_{Seq:0000}",
    "TypePrefix": { "Customer": "", "Development": "R" },
    "PartNumberPattern": "{ProjectNumber}-{Levels:00,_}",
    "PartNumberLevelDigits": 2,
    "PartNumberMaxLevels": 3,
    "ProjectFolderPattern": "{ProjectNumber}-{Title}",
    "FolderTitleMaxLength": 40,
    "SequenceScope": "GroupAndType"
  },
  "Revisions": { "FirstRevision": 1, "Format": "Numeric", "NewRevisionNewErpNumber": true },
  "Erp": { "NumberPattern": "{Seq:000000}", "Source": "EngineeringManager", "Target": "e-racuni", "Sync": "ExportFile", "ExportFormat": "xlsx", "ExportSchedule": "Weekly", "ExportFolder": null, "FirstNumber": 1 },
  "Company": { "Ncage": null },
  "CadProperties": { "RequiredCustom": [ "Description_SLO", "Description_ENG", "Postopek_izdelave", "ERP_koda", "Gabariti", "Brez_risbe" ] }
}
```

Opombe:
- `{GroupFolder}` = `ProjectGroups.FolderName` (npr. `30_12_7x99`). Projekti strank so v mapi skupine pod `01_Projekti`, razvojni projekti v enaki mapi skupine pod `01_Razvojni projekti` (D3 – povsod enak sistem). Ključa sta ločena, da se struktura lahko spremeni brez kode (SRS 7).
- `ProjectFolderPattern`: `{Title}` = naziv stranke pri strankinem projektu, kratek naziv pri razvojnem (D13, ločilo vezaj); zapis naziva po D25, največ `FolderTitleMaxLength` znakov. `SequenceScope: GroupAndType` = ločen števec za razvojne (`R30_…`) in strankine (`30_…`) projekte v vsaki skupini (O-2). `TypePrefix` = predpona po vrsti projekta (D1).
- `StorageRoot` danes kaže v Dropbox; SRS 2 zahteva delovanje brez Dropboxa – program Dropboxa ne potrebuje, uporabnik lahko izbere katerokoli lokalno ali UNC pot.
- `PartNumberMaxLevels: 3` = tri polja `-CC_LL_PP` (chute, link, kos – D36, O-1 zaprto 13. 12. 2026).
- `ProjectAssembly.DualFeedGroups` = skupine z dual feed (razvojni projekt dobi 2 chuta – D23, D36).

## CadProperties (faza 03c)
`CadProperties.RequiredCustom` – custom iProperties, ki jih ima vsak kos/sestav iz predloge SVAROX (postavi jih iLogic pravilo `Pripravi_predlogo`). Add-In (gumb »Dokument«) opozori, če katera manjka. `Machined`/`Assembly` je vrednost polja `Postopek_izdelave`, ne samostojna iProperty. Revision Number je v Summary (privzeto `1`).

## Validation (faza 01)
`Validation.RequiredFolders`, `Validation.OptionalFolders`, `Validation.RequiredFiles` – seznami za okno Diagnostika (predloge, `SVAROX_Materials.adsklib`). V `default.json` je `StorageRoot` prazen (null): ob prvem zagonu ga izbere uporabnik.

## PathResolver
- Razrešuje `{Ključ}` in `%OKOLJSKE%` spremenljivke, normalizira (`Path.GetFullPath`), podpira UNC, presledke, šumnike (`02_Knjižnica`).
- `Relativize(absolutna)` → (`RootKey`, `RelativePath`) za zapis v bazo; `Resolve(RootKey, RelativePath)` → absolutna pot.
- Premik `StorageRoot` = sprememba ene vrednosti v `machine.json`; ukaz »Relink« preveri obstoj vseh registriranih datotek in kontrolnih vsot (SRS 7, 34).

## Validacija ob zagonu
Obstoj korenskih map, pravice pisanja, verzija sheme baze, prisotnost predlog (Model_SVAROX.ipt, Assembly_SVAROX.iam, Drawing_SVAROX.idw), materialne knjižnice (`SVAROX_Materials.adsklib`) – rezultat v oknu Diagnostika in v logu.
