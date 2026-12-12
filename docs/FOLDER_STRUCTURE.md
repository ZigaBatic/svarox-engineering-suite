# Poslovna struktura map (Phase 00)

Verzija 0.1 (12. 12. 2026) · SRS točke 5, 13 · usklajeno z inventuro 12. 12. 2026 in odločitvami 12. 12. · status: **predlog za potrditev**

## Stanje danes (inventura) → ciljno stanje

```text
<StorageRoot>\                               (danes: Dropbox\01_Svarox Defence)
├── 01_Projekti\
│   ├── 00_Struktura projekta template\      → premakne uporabnik v 02_Knjižnica\06_Projektna_predloga (ročno)
│   ├── 01_Razvojni projekti\                razvojni projekti – enak sistem map skupin (D3)
│   │   ├── 30_12_7x99\                      mapa skupine (danes: obstoječi projekt z IPJ + CAD – O-5)
│   │   │   └── R30_0001_<naziv>\            razvojni projekt
│   │   └── 70_30x173\                       mapa skupine (danes: SolidWorks podatki)
│   ├── 10_5_56x45\                          mapa skupine – samo projekti strank (D23)
│   ├── 20_7_62x51\                          mapa skupine (ime potrditi)
│   ├── 30_12_7x99\                          mapa skupine (obstaja od 12. 12. 2026)
│   │   ├── 30_0001_<stranka>\               projekt stranke (D13) – v mapah skupin samo strankini
│   │   └── 30_0002_<stranka>\
│   └── …
└── 02_Knjižnica\
    ├── 01_Master_modeli\                    izhodiščni in izdani modeli (D7)
    ├── 02_Templates\                        Model_SVAROX.ipt, Assembly_SVAROX.iam, Drawing_SVAROX.idw
    ├── 03_iLogic\                           zunanja pravila
    ├── 04_Seznami\                          Kooperanti.txt …
    ├── 05_Nastavitve_inventor\
    │   ├── 01_Design Data\
    │   ├── 02_Material Database\
    │   ├── 03_Application Options\
    │   └── 04_Bliznjice\
    ├── 06_Projektna_predloga\               (danes prazna)
    ├── 07_Kalkulatorji\                     nova (faza 05)
    ├── 08_Engineering_Manager\              nova (faza 01)
    ├── 09_Predloge_porocil\                 nova (faza 06)
    ├── STEP-i municije\                     obstaja – ni v SRS (O-11)
    └── 99_Arhiv\
```

Program **nikoli samodejno ne premika ali preimenuje** obstoječih map (SRS 5, 10). Zgornji premiki so ročni koraki uporabnika, ki jih program le predlaga in preveri.

## Projekt (iz 06_Projektna_predloga)

Razvojni projekt (inventura: obstoječa predloga ima v 03_Podatki dve podmapi):
```text
01_Razvojni projekti\30_12_7x99\R30_0001_<naziv>\
├── 01_Projektno vodenje\
├── 02_CAD\
│   └── R30_0001_<naziv>.ipj           (ime IPJ = ime mape projekta, D13)
├── 03_Podatki\
│   ├── 01_Vhodni_podatki\
│   └── 02_Izhodni_podatki\
├── 04_Izracuni\
├── 05_Kvaliteta\
└── 99_Arhiv\
```
Strankin projekt (`30_12_7x99\30_0001_<stranka>\`): enako + `06_Porocila\01_Draft`, `02_Released`, `99_Arhiv` (SRS 13, 22).

Opombe iz inventure (uskladiti v predlogi): obstoječa predloga ima `01_Projektno Vodenje` (veliki V) in `01_Vhodni Podatki` / `02_Izhodni_podatki` (mešano presledek/podčrtaj) → predlog: poenotiti na `01_Projektno vodenje`, `01_Vhodni_podatki`, `02_Izhodni_podatki`.

## CAD v 02_CAD
- Vse IPT/IAM/IDW v `02_CAD` (SRS 13). Plosko (dogovor 3. 12.) – obstoječi 30_12_7x99 ima podmape (01_CAD, 02_Orodja za zvijanje) → ostane, dokler ga uporabnik ne umesti.
- Ime datoteke = Part Number = številka risbe: `30_0001-01_01_03.ipt` (strankin) oz. `R30_0001-01_01_03.ipt` (razvojni), risba z enakim imenom `.idw`.

## IPJ (SRS 14)
| Parameter | Vrednost |
|---|---|
| Type | Single User |
| Workspace | `.` (mapa 02_CAD) |
| Included file | prazno |
| Libraries | `01_Master_modeli` (relativno iz StorageRoot – pot generira program) |
| Templates, Design Data, Content Center Files | Default (iz Application Options) – ne ponavljati poti v IPJ |
| Use Style Library | Read-Only |
| Material libraries | `SVAROX_Materials.adsklib` (preveriti, ali se nastavi v IPJ ali v Application Options) |
