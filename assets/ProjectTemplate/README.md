# Projektna predloga – navodila za pripravo (faza 02b)

Predloga je v `<StorageRoot>\02_Knjižnica\06_Projektna_predloga\` (ključ `ProjectTemplateRoot`). Program jo samo bere in kopira; ničesar v njej ne spreminja (D26, D27).

## 1. Mape

Pripravi jih ročno (npr. kopija `01_Projekti\00_Struktura projekta template` s poenotenimi imeni). Prazne mape so dovoljene.

```text
06_Projektna_predloga\
├── template.json                      (iz tega repozitorija: assets\ProjectTemplate\template.json)
├── 01_Projektno vodenje\
├── 02_CAD\
│   └── Project.ipj                    (za razvojne in strankine projekte)
├── 03_Podatki\
│   ├── 01_Vhodni_podatki\
│   │   └── Opis_projekta.docx         (tvoj obrazec; kopira se kot <številka>_Opis_projekta.docx)
│   └── 02_Izhodni_podatki\
├── 04_Izracuni\
├── 05_Kvaliteta\
├── 06_Porocila\                       (samo strankini projekti – OnlyFor.Customer)
│   ├── 01_Draft\
│   ├── 02_Released\
│   └── 99_Arhiv\
└── 99_Arhiv\
```

## 2. IPJ (v Inventorju, Inventor naj bo brez odprtih dokumentov)

En IPJ za obe vrsti projekta. Poti do knjižnic **niso** v IPJ – nastavljene so globalno v Inventorju (Application Options), ker se projektne nastavitve ob premikih zlomijo (D27).

| Nastavitev | Vrednost |
|---|---|
| Type | Single User |
| Workspace | `.` |
| Included file | prazno |
| Use Style Library | Read-Only |
| Libraries | brez |
| Templates, Design Data, Content Center | Default (iz Application Options) |

Predlog postopka: v Inventorju ustvari nov projekt (Single User) v testni mapi, nastavi zgornje vrednosti, shrani, nato IPJ kopiraj v predlogo kot `02_CAD\Project.ipj`. Testno mapo potem izbriši sam.

Inventor ob shranjevanju IPJ ustvari mapo `OldVersions` – program jo pri kopiranju in kontrolni vsoti ignorira.

## 3. Preverjanje

Engineering Manager → **Diagnostika** → vrstice »Predloga: …«:

- napaka (rdeče) – predloge ni mogoče uporabiti (manjka manifest, IPJ, obrazec, napačen Version, absolutna pot v IPJ …);
- opozorilo – IPJ vsebuje knjižnico (spada v Application Options) ali Workspace ni `.`;
- »Register predlog« – verzija se vpiše v bazo ob prvem novem projektu (faza 02c). Če vsebino spremeniš brez povečanja `Version`, Diagnostika to javi kot napako.

Opomba: IPJ program prebere kot XML (format ni uradno dokumentiran). Uradna validacija in aktiviranje prek Inventor API sta v fazi 03.
