# Inventura obstoječega okolja (Phase 00)

Vir: `inventura.csv` (PowerShell, 12. 12. 2026, `Dropbox\01_Svarox Defence\02_Knjižnica` + `01_Projekti`) – 293 map, 1831 datotek. SRS točka 38/8.

## 02_Knjižnica

| Mapa | Vsebina | Opomba |
|---|---|---|
| 01_Master_modeli\01_Orodje za zvijanje | Sp_del_surovec.ipt/.stp, Zg_del_surovec.ipt/.stp (+ OldVersions) | izhodiščna dela za sestav orodja za zvijanje |
| 01_Master_modeli\02_Projektna mapa | prazno | |
| 02_Templates | Model_SVAROX.ipt (11. 12.), Assembly_SVAROX.iam (11. 12.), Drawing_SVAROX.idw (31. 10.) | D9 |
| 02_Templates\99_Arhiv | Autodeskove ISO/Standard/Sheet Metal/Weldment/Mold, Orodja za zvijanje.iam | |
| 03_iLogic | 21 pravil + RulesOnEvents.xml (30. 10.) | glej spodaj |
| 04_Seznami | Kooperanti.txt | |
| 05_Nastavitve_inventor\01_Design Data | slogi (XML, 31. 10.), Materials, Design Accelerator, iLogic … (1369 datotek) | celotna kopija Design Data |
| 05_Nastavitve_inventor\02_Material Database | baza v0.4.1, SVAROX_Materials.adsklib, mapping, logi, backupi | v `02_Inventor` je odvečna začasna datoteka `gs4rl5` |
| 05_Nastavitve_inventor\03_Application Options | SVAROX_Inventor_2027_Application_Options.xml (11. 12.) | |
| 05_Nastavitve_inventor\04_Bliznjice | prazno | |
| 06_Projektna_predloga | prazno | SRS 13 |
| 99_Arhiv | Ustvari_glavi.vb, iLogic_kopija_20261031_1729, 02_iLogic\Preveri_poti.txt | |
| STEP-i municije | 30mx173, Strelivo (32 datotek) | ni v SRS (O-11) |

### Pravila v 03_iLogic (21)
Datum_risbe, Diagnostika, Export_CAE_MaterialMapping, Gabariti, Hrapavosti, Izberi_kooperanta, Izvoz_kosovnice, Jezik_glave, Kosovnica, Listi_komponent, Modeliran_navoj, Nastavi_mape, Okvirji, Preimenuj_profile, Preveri_poti, Pripravi_predlogo, Risbe_komponent, Tabela_ISO2768, Tabela_ujemov, Ustvari_risbo, Uvoz_materialov_SVAROX.

- Glede na SRS 27 (20 pravil): dodatno Export_CAE_MaterialMapping in Uvoz_materialov_SVAROX; Popravi_poti ni več v 03_iLogic (arhiviran).
- Manjkajo (načrtovana, niso v 03_iLogic – O-12): Naziv, kopiranje master modelov v nov sestav, Ustvari_predlogo_chute, Nov_projekt_chute, Master_KS, Postavi_clene, Geometrija_v_clen, Kalkulator_v_ModelState, Priprava_parametrov (zadnja tri verjetno notranja pravila v dokumentih).

## 01_Projekti

| Mapa | Vsebina |
|---|---|
| 00_Struktura projekta template | samo mape: 01_Projektno Vodenje, 02_CAD, 03_Podatki (01_Vhodni Podatki, 02_Izhodni_podatki), 04_Izracuni, 05_Kvaliteta, 99_Arhiv |
| 01_Razvojni projekti\30_12_7x99 | delujoč projekt: 30_12_7x99.ipj, 138 ipt, 52 iam, 4 idw, kalkulator v `02_CAD\01_CAD`; podmape 01_CAD (Chute, Side_guide, Zaklep …), 02_Orodja za zvijanje; imena niso po številčenju |
| 01_Razvojni projekti\70_30x173 | SolidWorks (69 sldprt, 29 sldasm), STL/3MF/DXF |
| 30_12_7x99 (vrh) | nova mapa skupine (12. 12. 2026) |

## Ugotovitve
1. Imena predlog v SRS so pravilna (D9).
2. `06_Projektna_predloga` je prazna; obstoječa predloga map je v `01_Projekti\00_Struktura projekta template` (brez IPJ), z nekonsistentnimi imeni (`Projektno Vodenje`, `01_Vhodni Podatki`).
3. Obstoječi razvojni projekt `01_Razvojni projekti\30_12_7x99` ima ime enako kot nova mapa skupine – zamenljivo; predlog preimenovanja v O-5.
4. CAD v obstoječem projektu ni plosk in ni po številčenju (ne spreminjamo samodejno).
5. Pravila za chute in Naziv niso v 03_iLogic (O-12).
