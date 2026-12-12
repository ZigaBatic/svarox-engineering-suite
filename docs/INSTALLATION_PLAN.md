# Načrt enotnega namestitvenega paketa (Phase 00)

Verzija 0.1 (12. 12. 2026) · SRS točke 30–33 · status: **predlog za potrditev**

## Orodje
**Predlog: Inno Setup** (brezplačen, tudi za komercialno rabo; en `.exe`, čarovnik s lastnimi stranmi, Pascal skripte za preverjanja, namestitveni log). Alternativa: WiX Toolset (MSI) – zmogljivejši za podjetniško distribucijo, a zahtevnejši; **preveriti aktualne licenčne pogoje** pred izbiro. Odločitev: O-7 v DECISIONS.md.

Izhod: `SVAROX_Engineering_Setup_<verzija>.exe`, podpisan (če bo na voljo certifikat), brez prenosov z interneta (SRS 30).

## Vsebina paketa → cilj

| Komponenta | Cilj | Način |
|---|---|---|
| Engineering Manager (WPF, .NET 10, self-contained ali z runtime) | `%ProgramFiles%\SVAROX\Engineering Suite\EngineeringManager` | kopija |
| .NET 10 Desktop Runtime | sistem | **self-contained objava** (brez ločenega runtime installerja) – preveriti velikost in delovanje Add-Ina (Add-In teče na runtime-u Inventorja, ne na našem) |
| Inventor Add-In (DLL + odvisnosti) | `%ProgramFiles%\SVAROX\Engineering Suite\InventorAddIn` | kopija |
| `.addin` manifest | `%ProgramData%\Autodesk\Inventor 2027\Addins\SVAROX.Addin` | generiran s pravo potjo do DLL; `<UseInventorAssemblyContext>0</UseInventorAssemblyContext>` |
| Predloge, Design Data, materialna knjižnica, iLogic, seznami, projektna predloga, predloge poročil | poslovna lokacija `<StorageRoot>\02_Knjižnica\…` | **samo pri Clean Installation** ali ko ciljna datoteka ne obstaja; obstoječe se ne prepiše – razlike v poročilo |
| Application Options | Inventor (uporabnik) | po varnostni kopiji trenutnih nastavitev; mehanizem uvoza **preveriti** (API / izvoženi XML) |
| Event Triggers (`RulesOnEvents.xml`) | lokacija, ki jo bere iLogic | **preveriti** lokacijo za Inventor 2027 |
| Baza (shema) | `%LOCALAPPDATA%\…\Database\sem.db` | ustvari ali migrira |
| Konfiguracija | `machine.json`, `central.json` | iz izbir v čarovniku |
| Dokumentacija | `…\Documentation` + `08_Engineering_Manager\04_Documentation` | kopija (HTML/PDF) |
| Diagnostika | `…\Maintenance\SEM.Diagnostics.exe` | kopija |
| Release Manifest | `…\Maintenance\Release_Manifest.json` + kopija v `08_Engineering_Manager\06_Releases` | generiran ob gradnji (verzije + SHA-256) |

## Koraki čarovnika (SRS 31) in preverjanja

| # | Korak | Preverjanje / dejanje | Napaka → |
|---|---|---|---|
| 1 | Welcome | verzija paketa | – |
| 2 | Windows | Windows 11, 64-bit, administratorske pravice | ustavi |
| 3 | Inventor | Inventor 2027 nameščen (register / `Inventor.exe`), verzija ≥ 2027.0 | ustavi |
| 4 | Združljivost | Inventor ne teče (Add-In in nastavitve) | prosi za zaprtje, brez prisilnega zapiranja |
| 5 | Obstoječa namestitev | Release_Manifest prejšnje verzije → predlaga Upgrade/Repair | – |
| 6 | Poslovna lokacija | izbira `StorageRoot` (Clean) ali obstoječe (Connect) | – |
| 7 | Validacija map | primerjava z `FOLDER_STRUCTURE.md`; manjkajoče mape samo ustvari, nič ne premika | poročilo |
| 8 | Varnostna kopija | Application Options (izvoz), obstoječi `.addin`, `machine.json`, baza | ustavi, če kopija ne uspe |
| 9–10 | Programi, Add-In | kopija + `.addin` | povrnitev datotek |
| 11–14 | Predloge, Design Data, materiali, iLogic | samo manjkajoče / novejše po manifestu; spremenjene datoteke uporabnika ostanejo | poročilo |
| 15–16 | Inventor poti, Event Triggers | Templates, Design Data, External Rule Directories, triggerji | povrnitev iz kopije |
| 17 | Baza | `VACUUM INTO` kopija → migracije | povrnitev kopije |
| 18–19 | Dokumentacija, diagnostika | zagon `SEM.Diagnostics.exe --post-install` | opozorilo |
| 20 | Poročilo | `Install_Report_<čas>.html` + log | – |

## Načini (SRS 32)
| Način | Programi | Poslovna knjižnica | Baza | Inventor nastavitve |
|---|---|---|---|---|
| Clean Installation | namesti | ustvari strukturo + vsebino | nova | nastavi |
| Connect Existing | namesti | samo preveri | nova ali obstoječa lokalna | nastavi na obstoječo lokacijo |
| Upgrade | posodobi | samo nove datoteke po manifestu | migracija | posodobi spremenjeno |
| Repair | ponovno kopira po manifestu (SHA-256) | ne spreminja | preveri integriteto | ponovno nastavi |
| Uninstall | odstrani programe in `.addin` | **ne briše** | **ne briše** | ponudi povrnitev varnostne kopije |

## Verzioniranje (SRS 33)
`Release_Manifest.json`: SuiteVersion, komponente (Engineering Manager, Add-In, vsako iLogic pravilo, predloge, Design Data, materialna knjižnica, projektna predloga, shema baze, dokumentacija) z verzijo in SHA-256. Pravilo: datoteka v poslovni knjižnici, katere SHA-256 se razlikuje od prejšnjega manifesta, je **spremenjena pri uporabniku** → se ne prepiše, nova verzija se shrani ob njej (`<ime>.new`) in navede v poročilu.
