# SVAROX Engineering Suite

Programski paket SVAROX DEFENCE: **Engineering Manager** (WPF aplikacija) + **Inventor Add-In** + SQLite + en namestitveni paket.
Specifikacija: `docs/MASTER_SPECIFICATION.md` (SRS v0.2). Odločitve: `docs/DECISIONS.md`.

## Stanje

| Faza | Vsebina | Stanje |
|---|---|---|
| 00 | Arhitektura, inventura, odločitve D1–D23 | zaključena |
| 01 | Temelji: Core, konfiguracija, PathResolver, Logger, Storage, SQLite + migracije, WPF lupina | CI zelen (38 testov), čaka ročni test aplikacije |
| 02 | Project Manager | – |

## Struktura

```
src/
  SEM.Core        konfiguracija (plasti), PathResolver, Result, diagnostika ob zagonu
  SEM.Logging     tehnični log (dnevne datoteke, arhiv), vmesnik Audit Trail
  SEM.Storage     datoteke, SHA-256, sprememba osnovne lokacije, Relink
  SEM.Database    SQLite (WAL, FK), migracije z varnostno kopijo, Audit Trail, uporabniki
  SEM.App         Engineering Manager (WPF): Pregled, Nastavitve, Diagnostika, Log
tests/
  SEM.UnitTests         Core, Logging, Storage
  SEM.IntegrationTests  baza SQLite in datotečni sistem
config/default.json            privzeta konfiguracija (samo za branje, gre poleg EXE)
database/migrations/sqlite/    0001_initial.sql (shema), 0002_reference_data.sql (šifranti)
.github/workflows/build.yml    prevajanje + testi na Windows ob vsaki spremembi
```

## Prevajanje na svojem računalniku

Potrebno: Windows 11, .NET 10 SDK (Visual Studio 2026 ga vsebuje). Inventor ni potreben.

```
dotnet build SVAROX_Engineering_Suite.sln
dotnet test SVAROX_Engineering_Suite.sln
dotnet run --project src/SEM.App
```

Ali v Visual Studiu: odpri `SVAROX_Engineering_Suite.sln`, nastavi `SEM.App` kot zagonski projekt, F5.

## Kje program kaj zapiše

| Kaj | Kje |
|---|---|
| Nastavitve računalnika (StorageRoot) | `%LOCALAPPDATA%\SVAROX\Engineering Suite\Configuration\machine.json` (+ `Backup\`) |
| Baza | `%LOCALAPPDATA%\SVAROX\Engineering Suite\Database\sem.db` (+ `Backup\` pred migracijami) |
| Log | `%LOCALAPPDATA%\SVAROX\Engineering Suite\Logs\SEM_<datum>.log` (+ `Archive\` po 30 dneh) |

Program v fazi 01 v osnovni lokaciji (Dropbox) ničesar ne ustvarja, ne premika in ne briše.
