# Projektna predloga – navodila za pripravo (faza 02b)

Predloga je v `<StorageRoot>\02_Knjižnica\06_Projektna_predloga\` (ključ `ProjectTemplateRoot`). Program jo samo bere in kopira; ničesar v njej ne spreminja (D26, D27).

## 1. Mape

Pripravi jih ročno (npr. kopija `01_Projekti\00_Struktura projekta template` s poenotenimi imeni). Prazne mape so dovoljene.

```text
06_Projektna_predloga\
├── template.json                      (iz tega repozitorija: assets\ProjectTemplate\template.json)
├── 01_Projektno vodenje\
├── 02_CAD\
│   ├── Project_DEV.ipj                (za razvojne projekte)
│   └── Project_CUS.ipj                (za strankine projekte)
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

Dva IPJ, ker so razvojni projekti en nivo globlje kot strankini in se relativna pot do knjižnice razlikuje.

| Nastavitev | Vrednost |
|---|---|
| Type | Single User |
| Workspace | `.` |
| Included file | prazno |
| Use Style Library | Read-Only |
| Libraries | `01_Master_modeli` z **relativno** potjo (spodaj) |
| Templates, Design Data, Content Center | Default (iz Application Options) |

Relativna pot knjižnice glede na mapo `02_CAD` bodočega projekta:

| IPJ | Projekt bo v | Library pot |
|---|---|---|
| `Project_CUS.ipj` | `01_Projekti\30_12_7x99\30_0001-…\02_CAD` | `..\..\..\..\02_Knjižnica\01_Master_modeli` |
| `Project_DEV.ipj` | `01_Projekti\01_Razvojni projekti\30_12_7x99\R30_0001-…\02_CAD` | `..\..\..\..\..\02_Knjižnica\01_Master_modeli` |

Predlog postopka: v Inventorju ustvari nov projekt neposredno v ciljni testni mapi (npr. `01_Projekti\30_12_7x99\TEST\02_CAD`), nastavi knjižnico, shrani, preveri, da pot ostane relativna, nato IPJ kopiraj v predlogo kot `Project_CUS.ipj`. Enako za razvojnega. Testne mape potem izbriši sam.

Inventor ob shranjevanju IPJ ustvari mapo `OldVersions` – program jo pri kopiranju in kontrolni vsoti ignorira.

## 3. Preverjanje

Engineering Manager → **Diagnostika** → vrstice »Predloga: …«:

- napaka (rdeče) – predloge ni mogoče uporabiti (manjka manifest, IPJ, obrazec, napačen Version …);
- opozorilo – npr. IPJ nima knjižnice ali knjižnica ne bo kazala na `01_Master_modeli`;
- »Register predlog« – verzija se vpiše v bazo ob prvem novem projektu (faza 02c). Če vsebino spremeniš brez povečanja `Version`, Diagnostika to javi kot napako.

Opomba: IPJ program prebere kot XML (format ni uradno dokumentiran). Uradna validacija in aktiviranje prek Inventor API sta v fazi 03.
