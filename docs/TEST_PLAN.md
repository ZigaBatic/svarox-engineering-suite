# Razvojni in testni načrt (Phase 00)

Verzija 0.1 (12. 12. 2026) · SRS točke 36, 37 · status: **predlog za potrditev**

## Delitev dela
| Kje | Kaj |
|---|---|
| Claude (oblak, ta projekt) | specifikacije, arhitektura, koda knjižnic brez Inventorja (Core, Domain, Database, Storage, Logging, Projects …), unit testi, SQL migracije, installer skripta, dokumentacija |
| Razvojni računalnik uporabnika (Windows 11, Visual Studio, Inventor 2027) | prevajanje Add-Ina proti Inventor API, InventorTests, namestitveni testi, WPF pregled. Priporočeno: Claude Code na tem računalniku za fazo 01 dalje (prevajanje + testi na mestu). |
| Testno okolje | ločen Windows uporabnik ali VM z Inventorjem 2027; testna `StorageRoot` (npr. `D:\SVAROX_TEST`), nevtralni CAD modeli (kocka, plošča, sestav 3 nivojev) – nikoli produkcijski modeli chuta |

Git: repozitorij `SVAROX_Engineering_Suite` (lokalno ali GitHub private), veja na fazo, oznaka (tag) ob zaključku faze.

## Faze, rezultati in merila sprejema

| Faza | Rezultat | Merilo sprejema |
|---|---|---|
| 00 Arhitektura | ta mapa `docs/` | uporabnik potrdi DECISIONS (D1–D14; O-1 se odloči ob prvem projektu) |
| 01 Temelji | Solution, Core (PathResolver, konfiguracija), Logging, Database (SQLite + migracija 0001), Storage, prazna WPF lupina z nastavitvami in logom | unit testi zeleni; aplikacija se zažene brez Inventorja; premik StorageRoot v testu |
| 02 Project Manager | skupine, številčenje (D1; globina iz konfiguracije, O-1), register, wizard, predloga projekta iz `06_Projektna_predloga`, IPJ datoteka (brez aktivacije) | ustvari razvojni + strankin projekt; zavrne podvojeno številko; ob napaki povrne stanje |
| 03 Inventor | Add-In, ribbon (tudi ZeroDoc), aktivacija IPJ, branje iProperties in referenc | InventorTests protokol PASS; Add-In v ločenem AssemblyLoadContext |
| 04 Knjižnica in revizije | Master Library, Revision Manager, Document Manager, SHA-256 | testi SRS 17 na nevtralnih modelih |
| 05 Kalkulatorji | register, verzije, zapisi izračunov | stari rezultati ostanejo nespremenjeni |
| 06 Poročila | DOCX/PDF, revizije poročil | izdano poročilo nespremenljivo; nova izdaja = nova revizija |
| 07 Inventor okolje | pregled 21 pravil, skupni iLogic log, Event Triggers, predloge | kontrolni list »Stanje_Inventor« vse PASS |
| 08 Installer | Setup.exe, 5 načinov | namestitveni testi SRS 36 |
| 09 Dokumentacija | USER_GUIDE, ADMIN_GUIDE … | prva stabilna lokalna izdaja 1.0.0 |

Installer se gradi postopoma: od faze 01 dalje vsaka faza doda svoj del (SRS 37, faza 08).

## Testni zapis (SRS 36)
Vsak test: ID, opis, pričakovano, dejansko, PASS/FAIL, verzija, datum, tester, opomba. Hramba: `tests/<vrsta>/Results/<verzija>.csv` in povzetek v `08_Engineering_Manager\04_Documentation`.

## Seznam obveznih testov (SRS 36) → faza

| Test | Faza |
|---|---|
| prvi zagon, inicializacija baze, premik osnovne lokacije | 01 |
| razvojni / strankin projekt, podvojena številka, validacija IPJ | 02 |
| registracija Add-Ina, delovanje brez dokumenta, Inventor poti, branje metapodatkov, knjižnične reference | 03 |
| stare revizije | 04 |
| poročilo, nova revizija poročila | 06 |
| predloge, materialna knjižnica, iLogic, Event Triggers | 07 |
| čista namestitev, brez interneta, varnostna kopija, obnovitev, posodobitev, repair, uninstall brez izgube | 08 |
