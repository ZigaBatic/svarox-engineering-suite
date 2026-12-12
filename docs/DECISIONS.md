# Odločitve in odprta vprašanja (Phase 00)

Verzija 0.2 (12. 12. 2026 – faza 02: D3/D13 vezaj, D25–D28, O-5 zaprto). Vsaka odločitev ima oznako; programska koda se sklicuje na oznako.

## Potrjeno

| # | Tema | Odločitev | Datum |
|---|---|---|---|
| D1 | Številke | Samo številke, brez črk – **izjema: razvojni projekti imajo predpono `R`**. Strankin projekt `GG_NNNN` (npr. `30_0001`), razvojni `RGG_NNNN` (npr. `R30_0001`); kos `30_0001-01_01_01` oz. `R30_0001-01_01_01`; polja za projektom 2-mestna. | 12. 12. 2026 |
| D2 | Skupine | 10 = 5,56; 20 = 7,62; 30 = 12,7; ostale po šifrantu (prej 100–800). Nazivi skupin v bazi. | 12. 12. 2026 |
| D3 | Mape | **Projekti strank**: v mapi skupine na vrhu `01_Projekti`, npr. `01_Projekti\30_12_7x99\30_0001-<stranka>` – v mapah skupin so samo strankini projekti. **Razvojni projekti**: enak sistem v podmapi `01_Projekti\01_Razvojni projekti\30_12_7x99\R30_0001-<naziv>`. Ločilo med številko in nazivom je vezaj (sprememba 12. 12. 2026, faza 02). | 12. 12. 2026 |
| D4 | Revizije | Številke od 1 (Inventor Revision Number). | 12. 12. 2026 |
| D5 | Vault | Se ne uporablja. | SRS 1 |
| D6 | Stari projekti | Številčenje P300/P7001 se ni uveljavilo – ni ohranjanja. | 12. 12. 2026 |
| D7 | Master modeli | Izhodiščni modeli se preselijo v knjižnico `01_Master_modeli`. | 12. 12. 2026 |
| D8 | Naziv | Vgrajeni `Description` = SLO; dodatno custom polja SLO/ENG. | 12. 12. 2026 |
| D9 | Predloge | Model_SVAROX.ipt, Assembly_SVAROX.iam, Drawing_SVAROX.idw. | 12. 12. 2026 |
| D10 | IPJ | Vsak projekt svoj `.ipj` v `02_CAD`. | 12. 12. 2026 |
| D11 | Predloge | Brez predloge za pločevino in varjenec. | 12. 12. 2026 |
| D13 | Ime mape projekta | Številka + **vezaj** + naziv: strankin `30_0001-<stranka>`, razvojni `R30_0001-<naziv>`; IPJ ima enako ime kot mapa (`30_0001-<stranka>.ipj`). Naziv se zapiše po D25. (Prej podčrtaj – spremenjeno v fazi 02.) | 12. 12. 2026 |
| D14 | Naziv – pravilo | `Description` se ob shranjevanju vedno nastavi na `Description_SLO` (en vnos). Custom polji `Description_SLO` + `Description_ENG`. | 12. 12. 2026 |
| D15 | Knjižnica = ERP številka | Ob izdaji razvojni kos dobi revizijo 1 in **ERP številko**, ki postane ime datoteke in Part Number; kos se preimenuje in prestavi v knjižnico (`01_Master_modeli`), sestavi razvojnega projekta se preusmerijo nanj. Ena številka za CAD, risbo in zalogo. Razvojna številka ostane v iProperty `Razvojna_stevilka` (npr. `R30_0001-01_01_03`). Strankini projekti kose kličejo iz knjižnice; po projektu se imenujejo samo sestavi (`30_0001-…`). | 12. 12. 2026 |
| D16 | Oblika ERP številke | Zaporedna številka brez pomena (6 mest, `000001` …), dodeljuje Engineering Manager iz enega števca, dokler ni lastnega ERP. | 12. 12. 2026 |
| D17 | Nova revizija knjižničnega kosa | Nova revizija dobi **novo ERP številko** (nova datoteka); stara ERP številka dobi status neuporabna in je **zaklenjena za dodajanje v projekte**, obstoječi projekti jo še naprej uporabljajo nespremenjeno. Povezava stara → nova v bazi (`Nadomesca`). | 12. 12. 2026 |
| D18 | Knjižnica po kalibrih | `02_Knjižnica\01_Master_modeli\<skupina>\`, npr. `01_Master_modeli\30\000123.ipt`; v knjižnici so samo kosi z ERP številkami. | 12. 12. 2026 |
| D19 | ERP številke in e-računi | ERP številke generira Engineering Manager (en števec, začetek 000001 – v e-računih še ni artiklov). Paket BASIC vodi zalogo in omogoča uvoz artiklov iz Excela, nima pa API. Engineering Manager 1× tedensko pripravi Excel z novimi in spremenjenimi artikli od zadnjega izvoza (tudi zaklenjene stare revizije); uporabnik ga uvozi v e-računi. Vsak izvoz se zabeleži (ErpSyncLog), artikel se ne izvozi dvakrat. | 12. 12. 2026 |
| D20 | NATO kodifikacija na ravni končnega chuta | NSN se nanaša na končni sestav chuta (izdelek, ki se proda). Ob izdaji dobi ERP številko in gre v knjižnico; ta številka + NCAGE = referenčna številka za NSN. Rezervni del je cel chute – posamezni kosi in podsestavi ne dobijo NSN. Enak chute za drugo stranko = ista ERP številka (potrjeno). | 12. 12. 2026 |
| D21 | Izdaja strankinega chuta | Po odobritvi strankinega projekta se glavni sestav chuta preimenuje v ERP številko (ime datoteke + Part Number) in prestavi v knjižnico `01_Master_modeli\<skupina>\`; zaloga se vodi po tej številki. Projektna številka ostane v iProperty in v povezavi projekt–dokument. Nov projekt z enakim chutom kliče obstoječi knjižnični chute. Glavni sestav ima samo knjižnične komponente z ERP številkami: začetek, konec in vmesni linki (če je začetek/konec sam sestav, je tudi ta izdan v knjižnico po D15). Projektnih podsestavov ni. Drugačno število linkov (dolžina) = drug chute = nova ERP številka. | 12. 12. 2026 |
| D22 | Kupljeni in standardni kosi | Vijaki, zatiči, vzmeti in drugi kupljeni kosi dobijo ERP številko iz istega števca (D16) – brez tega ni zaloge v e-računih. | 12. 12. 2026 |
| D23 | Imena map skupin | `10_5_56x45`, `20_7_62x51`, `30_12_7x99`, `70_30x173`, `80_40x53` (GMG = 40×53 mm HV). | 12. 12. 2026 |
| D24 | Varnostni popravki | Varnostne popravke odvisnosti izvajamo sproti in čim hitreje. Prevajanje se ustavi, če je katerikoli paket (tudi posredni) ranljiv (NuGet Audit = napaka). Dependabot tedensko preveri pakete in GitHub Actions. | 12. 12. 2026 |
| D25 | Naziv v imenu mape | ASCII: č→c, š→s, ž→z, ć→c, đ→d, ostali diakritiki odstranjeni; presledki in vezaji → `_`; dovoljeni so samo znaki `A–Z a–z 0–9 _`, vsi ostali (pike, vejice, `\/:*?"<>|` …) se odstranijo; zaporedni `_` se združijo, `_` na začetku in koncu odstranjen; največja dolžina konfigurabilna (`Numbering.FolderTitleMaxLength`, privzeto 40). Velike/male črke ostanejo. Pravi naziv ostane v bazi. Wizard pokaže predogled, ročno skrajšanje je dovoljeno. Npr. »Žična tovarna d.o.o.« → `30_0001-Zicna_tovarna_doo`. | 12. 12. 2026 |
| D26 | Projektna predloga | Ena predloga v `02_Knjižnica\06_Projektna_predloga` z manifestom `template.json` (Code, Version, mape samo za strankine projekte, IPJ po vrsti projekta, preimenovanja). Hierarhija map ni v kodi. Mape: `01_Projektno_vodenje`, `02_CAD`, `03_Podatki\01_Vhodni_podatki`, `03_Podatki\02_Izhodni_podatki`, `04_Izracuni`, `05_Kvaliteta`, `99_Arhiv`; strankin projekt dodatno `06_Porocila\01_Draft`, `02_Released`, `99_Arhiv`. Obrazec `03_Podatki\01_Vhodni_podatki\Opis_projekta.docx` (pripravi uporabnik) se kopira kot `<številka>_Opis_projekta.docx`; program vsebine ne ureja. | 12. 12. 2026 |
| D27 | IPJ v fazi 02 | Wizard kopira predložni IPJ (`02_CAD\Project.ipj`, en za obe vrsti projekta; manifest dovoli ločen IPJ po vrsti) in ga preimenuje v ime projekta; vsebine ne spreminja. Predložni IPJ pripravi uporabnik v Inventorju: Single User, Workspace `.`, Style Library Read-Only, **brez knjižnic in brez absolutnih poti**. Poti do knjižnic (in Templates, Design Data, Content Center) so nastavljene globalno v Inventorju – Application Options – ker se lokalne (projektne) nastavitve ob premikih zlomijo. Diagnostika: absolutna pot = napaka, knjižnica v IPJ ali Workspace ≠ `.` = opozorilo. Validacija in aktiviranje prek Inventor API ter preverjanje Application Options v fazi 03. | 12. 12. 2026 (dopolnjeno istega dne: brez knjižnic v IPJ) |
| D28 | Stranke | Register strank: nova stranka = Naziv + Država + Kontakt. Strankin projekt: naziv projekta = naziv stranke, ime mape iz naziva (D25). Opis projekta je dokument v vhodnih podatkih (D26), ne polje v bazi. | 12. 12. 2026 |
| D29 | Popravek ustvarjenega projekta | Register (02d): naziv, stranka, kontakt in status se urejajo v bazi (Audit). Funkcija »Preimenuj mapo«: preimenuje mapo projekta in IPJ po novem nazivu (D25), številka ostane; predogled, opozorilo »zapri Inventor«, preverjanje zaklenjenih datotek, potrditev, Audit; nič se ne briše. Napačna skupina ali vrsta: številke se ne spreminjajo – projekt se arhivira, ustvari se nov (številka ostane porabljena). | 12. 12. 2026 |
| D30 | Faza 03 – Inventor Add-In | Add-In CAD datoteke v fazi 03 **samo bere** (iProperties, Model State, reference); zapisovanje in evidenca dokumentov v bazi sta v fazi 04. Ukazi poznejših faz (Master Library, Revision Manager, Calculators) so do svojih faz skriti. Interop `Autodesk.Inventor.Interop.dll` iz `Inventor 2027\Bin` (pot v MSBuild lastnosti `InventorBin`, ne kopira se); Add-In se prevaja samo lokalno (ločena rešitev), CI gradi ostalo. Razvojna namestitev: `.addin` v `%APPDATA%\Autodesk\Inventor 2027\Addins` (brez skrbniških pravic, odstranitev = izbris datoteke); končna namestitev v fazi 08. Ločen AssemblyLoadContext (`UseInventorAssemblyContext` = 0, `SupportedSoftwareVersionGreaterThan` 30.. – tako ima Autodeskov Add-In v 2027). O-13 v fazi 03 samo branje in prikaz v Diagnostiki. Testi: branje na SIDEC, aktivacija IPJ na testnem projektu. **03b:** »Odpri projekt« doda IPJ na seznam (`DesignProjects.AddExisting`) in ga aktivira brez spremembe privzetega projekta (`Activate(false)`); ob odprtih dokumentih se ustavi. Add-In bere register samo za branje; edino pisanje v bazo je Audit `PROJECT_ACTIVATE` (po dogovoru z uporabnikom). | 12. 12. 2026 |
| D31 | Povezava aplikacija ↔ Inventor | Lokalni named pipe (`SEM.Core.Ipc.LocalPipe`): samo ta računalnik in samo trenutni uporabnik (`PipeOptions.CurrentUserOnly`), ena zahteva JSON in en odgovor na povezavo, brez omrežja. Add-In posluša na `SVAROX.SEM.Inventor.<uporabnik>` (ukaz `ActivateProject` – ista pravila kot »Odpri projekt«, opozorila IPJ potrdi uporabnik v aplikaciji, ob odprtih dokumentih zavrne; Audit `PROJECT_ACTIVATE` z virom). Aplikacija posluša na `SVAROX.SEM.App.<uporabnik>` (ukaz `ShowProject`) in teče v eni instanci (mutex); argument `--project <ProjectID>`. Aplikacija Inventorja ne zaganja in ga ne referencira. | 13. 12. 2026 |
| D12 | Runtime | `net10.0-windows` (Inventor 2027 teče na .NET 10). | 12. 12. 2026 (predlog) |

## Zaprta odprta vprašanja

| # | Tema | Rešitev | Datum |
|---|---|---|---|
| O-5 | Obstoječi `01_Razvojni projekti\30_12_7x99` (IPJ + 190 CAD) | Uredi ga funkcija »Uvoz z ureditvijo« (faza 02e: suhi tek, ZIP varnostna kopija, izvedba po potrditvi, Audit): vsebina → `30_12_7x99\R30_0001-12_7_SIDEC_2026\`, IPJ → `R30_0001-12_7_SIDEC_2026.ipj`, `01_Projektno Vodenje`→`01_Projektno_vodenje`, `01_Vhodni Podatki`→`01_Vhodni_podatki`; manjkajoče mape iz predloge se dodajo, nič se ne briše; imena CAD datotek ostanejo. IPJ ima samo Workspace `.` (preverjeno) – preizkus v Inventorju po ureditvi obvezen. Ime `R30_0001-12_7_SIDEC_2026` potrdil uporabnik. **Izvedeno 12. 12. 2026** (Uvoz z ureditvijo, preizkus v Inventorju uspešen). | 12. 12. 2026 |

## Predpostavke (veljajo do preklica)

| # | Tema | Predpostavka | Alternativa |
|---|---|---|---|
| O-2 | Števca projektov | Ločena števca na skupino: razvojni `R30_0001, R30_0002 …`, strankini `30_0001, 30_0002 …` (predpona R loči obe vrsti). Kosi razvojnega projekta nosijo predpono R (`R30_0001-01_01`) in jo obdržijo tudi po izdaji v knjižnico (številka pove, kje je kos nastal). | – |

## Odprto (odločitev potrebna pred navedeno fazo)

| # | Tema | Faza | Opomba |
|---|---|---|---|
| O-1 | Globina številke kosa (fiksno 3 polja ali spremenljivo) | 02 | odloči se ob sestavljanju prvega projekta; v programu konfigurabilno (`PartNumberMaxLevels`) |
| O-6 | Imena map ostalih skupin (40–60) po šifrantu | 02 | ko bo prvi projekt v skupini |
| O-7 | Installer: Inno Setup ali WiX (licenca) | 00/08 | predlog Inno Setup |
| O-9 | Format številke projekta v SRS (`30-0001`) vs D1 (`30_0001`) | 00 | velja D1; SRS posodobiti |
| O-10 | PDF iz DOCX (Word COM ali knjižnica) | 06 | |
| O-11 | Mapa `STEP-i municije` v knjižnici | 02 | ostane ali v 01_Master_modeli |
| O-12 | Pravila, ki manjkajo v 03_iLogic (Naziv, kopiranje master modelov, chute pravila) – vključiti ali opustiti | 07 | glej INVENTORY.md |
| O-13 | Lokacija Event Triggers (`RulesOnEvents.xml`) in uvoz Application Options v Inventorju 2027 | 03 | raziskati |
| O-15 | Kos, ki nastane v strankinem projektu (npr. zaklep po meri stranke) | 02 | predlog: med delom `30_0001-…`, ob izdaji ERP številka in knjižnica – isto pravilo kot D15 |
| O-19 | Oblika izvoza artiklov za e-računi (stolpci, enota mere, vrsta artikla, neaktiven artikel) | 03 | določi se ob vzpostavitvi ERP; do takrat izvoz ni implementiran |
| O-20 | Projektni urejevalnik lastnosti: pregledno (tabelarično) urejanje iProperties vseh kosov in sestavov projekta naenkrat – material, opisi SLO/ENG, način obdelave … (izkušnja: urejanje parametrov na koncu projekta je bilo vedno težava) | 04 ali po 03 | zahteva zapisovanje v CAD (Inventor, varnostna kopija, Audit); določi se po fazi 03 |
| O-16 | Prenos razvojnega kosa v knjižnico: reference v razvojnem sestavu se preusmerijo na knjižnico (premik z ohranitvijo referenc) | 04 | del modula Library/Revisions |
