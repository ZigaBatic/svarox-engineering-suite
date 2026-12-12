# SVAROX Engineering Suite
## Master Software Requirements Specification
### Version 0.2

# 1. Namen projekta

Razvijamo celotno programsko okolje SVAROX Engineering Suite za standardizacijo in upravljanje inženirskih projektov.

Programsko okolje vključuje:

- SVAROX Engineering Manager.
- SVAROX Inventor Add-In.
- Centralno podatkovno bazo.
- Project Manager.
- Master Model Library.
- Revision Manager.
- Assembly Manager.
- Calculator Framework.
- Customer Report Manager.
- Document Manager.
- Obstoječe in prihodnje iLogic funkcionalnosti.
- Inventor predloge in nastavitve.
- Materialne knjižnice.
- Dokumentacijo.
- Enoten namestitveni paket.

Uporabljamo Autodesk Inventor Professional 2027 na Windows 11.

Autodesk Vaulta ne uporabljamo.

Celotno okolje mora biti mogoče namestiti z enim namestitvenim paketom.

# 2. Osnovna arhitektura

Načelo razvoja:

**Local First – Server Ready**

Prva verzija mora delovati:

- Lokalno.
- Brez strežnika.
- Brez Dropboxa.
- Brez obvezne internetne povezave.
- Brez obveznih spletnih storitev.
- Za enega lokalnega uporabnika.

Kasneje bo omogočena selitev podatkovne baze in poslovnih datotek na lasten strežnik.

Strežniške infrastrukture v prvi fazi ne implementiramo.

Programsko arhitekturo pripravimo tako, da kasnejša selitev ne zahteva ponovnega razvoja celotnega programa.

# 3. Programske tehnologije

Potrjeni programski jezik:

**C#**

Predvidene tehnologije:

- C# za poslovno logiko.
- WPF za Windows uporabniški vmesnik.
- Autodesk Inventor .NET API.
- SQLite za lokalno podatkovno bazo.
- PostgreSQL za prihodnjo strežniško podatkovno bazo.
- JSON za konfiguracijske datoteke in manifeste.
- DOCX za predloge poročil.
- Git za verzioniranje programske kode.
- Windows namestitveni paket.

Pred začetkom razvoja preveri dejansko zahtevano različico .NET za Inventor 2027 in združljivost med samostojno aplikacijo, skupnimi knjižnicami in Inventor Add-Inom.

Obstoječa iLogic pravila ostanejo v VB.NET, dokler ni utemeljenega razloga za njihovo zamenjavo.

Ne uporabljaj dodatnih plačljivih programskih knjižnic brez odobritve.

# 4. Struktura programskega repozitorija

```text
SVAROX_Engineering_Suite/
├── src/
│   ├── SEM.App/
│   ├── SEM.Core/
│   ├── SEM.Domain/
│   ├── SEM.Database/
│   ├── SEM.Storage/
│   ├── SEM.Projects/
│   ├── SEM.Library/
│   ├── SEM.Revisions/
│   ├── SEM.Assemblies/
│   ├── SEM.Calculators/
│   ├── SEM.Reporting/
│   ├── SEM.Documents/
│   ├── SEM.Logging/
│   └── SEM.Inventor.AddIn/
├── assets/
│   ├── InventorTemplates/
│   ├── InventorSettings/
│   ├── DesignData/
│   ├── MaterialLibraries/
│   ├── ExternalRules/
│   ├── ProjectTemplates/
│   ├── ReportTemplates/
│   └── ReferenceLists/
├── config/
├── database/
│   └── migrations/
├── tests/
│   ├── UnitTests/
│   ├── IntegrationTests/
│   ├── InventorTests/
│   └── InstallationTests/
├── installer/
├── tools/
├── docs/
├── README.md
└── CHANGELOG.md
```

Razdelitev predstavlja funkcionalne module znotraj enega programskega paketa.

Ni nujno, da je vsak modul samostojen izvršljiv program.

# 5. Poslovna struktura map

Osnovna lokacija poslovnih podatkov je nastavljiva.

```text
SVAROX Defence/
├── 01_Projekti/
│   ├── 01_Razvojni projekti/
│   └── 02_Projekti strank/
│
└── 02_Knjižnica/
    ├── 01_Master_modeli/
    ├── 02_Templates/
    ├── 03_iLogic/
    ├── 04_Seznami/
    ├── 05_Nastavitve_inventor/
    │   ├── 01_Design data/
    │   └── 02_Material Database/
    ├── 06_Projektna_predloga/
    ├── 07_Kalkulatorji/
    ├── 08_Engineering_Manager/
    ├── 09_Predloge_porocil/
    └── 99_Arhiv/
```

Obstoječo strukturo map ohrani.

Mape 07, 08 in 09 so predvidene razširitve.

Pred implementacijo preveri dejansko poimenovanje obstoječih map.

Ne preimenuj ali premikaj obstoječih projektov samodejno.

# 6. Ločevanje programa in poslovnih podatkov

Nameščena programska oprema mora biti fizično ločena od poslovnih podatkov.

Predlagana lokacija izvršljivih datotek:

```text
%ProgramFiles%/SVAROX/Engineering Suite/
├── EngineeringManager/
├── InventorAddIn/
├── Dependencies/
├── Documentation/
└── Maintenance/
```

Lokalni uporabniški podatki:

```text
%LOCALAPPDATA%/SVAROX/Engineering Suite/
├── Configuration/
├── Database/
├── Cache/
└── Logs/
```

Centralni poslovni podatki:

```text
08_Engineering_Manager/
├── 01_Database/
├── 02_Configuration/
├── 03_Logs/
├── 04_Documentation/
├── 05_Backup/
├── 06_Releases/
├── 07_Migration/
└── 99_Arhiv/
```

Aktivna SQLite baza mora biti na lokalnem disku.

Določiti je treba eno avtoritativno aktivno podatkovno bazo. Ne uporabljaj dveh neodvisnih aktivnih kopij.

Centralna poslovna mapa lahko vsebuje konsistentne varnostne kopije in izvoze podatkovne baze.

# 7. Centralna konfiguracija

Pripravi konfiguracijski sistem, ki vsebuje:

- StorageRoot
- ProjectsRoot
- DevelopmentProjectsRoot
- CustomerProjectsRoot
- LibraryRoot
- MasterModelsRoot
- InventorTemplatesRoot
- InventorDesignDataRoot
- MaterialLibrariesRoot
- ExternalRulesRoot
- ProjectTemplateRoot
- CalculatorRoot
- ReportTemplatesRoot
- DocumentationRoot
- DatabaseProvider
- DatabaseLocation
- BackupRoot
- LogsRoot
- InventorVersion

Ne uporabljaj fiksnega uporabniškega imena, črke diska ali Dropbox poti.

Podpiraj lokalne in UNC omrežne poti, presledke in slovenske znake.

Podrejene poti naj se izračunajo iz osnovnih lokacij.

V podatkovni bazi uporabljaj relativne poti, kjer je mogoče.

Ob spremembi osnovne lokacije mora biti mogoče ponovno povezati poslovne datoteke brez ročnega popravljanja vsakega projekta.

# 8. Glavni uporabniški vmesnik

Glavni moduli aplikacije:

- Projects
- Master Model Library
- Revisions
- Calculators
- Documents
- Settings
- Logs
- Help & Documentation

Report Manager ni samostojen glavni modul. Dostopen je znotraj posameznega Customer Projecta.

Začetni zaslon naj prikazuje:

- Zadnje odprte projekte.
- Aktivne razvojne projekte.
- Aktivne projekte strank.
- Dokumente v preverjanju.
- Nedavno izdane revizije.
- Opozorila.
- Hitre ukaze za ustvarjanje projekta in odpiranje Inventorja.

Uporabniški vmesnik naj podpira slovenščino in angleščino.

Programska koda in interna podatkovna polja naj bodo v angleščini.

# 9. Projektne skupine

Prejšnje skupine 100–900 nadomestimo s skupinami:

| Group Code |
|---|
| 10 |
| 20 |
| 30 |
| 40 |
| 50 |
| 60 |
| 70 |
| 80 |
| 90 |

Skupina 90 ostane rezervna.

Projektne skupine se definirajo v podatkovni bazi, ne neposredno v programski kodi.

Za posamezno skupino evidentiraj:

- GroupID.
- GroupCode.
- Name_SLO.
- Name_ENG.
- Description.
- Active.
- DefaultProjectTemplate.
- AvailableDocumentTemplates.
- AvailableCalculatorRecords.

Dejanske nazive skupin prevzemi iz obstoječega potrjenega šifranta.

Omogoči dodajanje skupin brez ponovnega prevajanja aplikacije.

# 10. Številčenje

Interna identifikacija mora biti ločena od uporabniško vidnih številk.

Uporabljamo:

- ProjectID.
- DocumentID.
- RevisionID.
- ReportID.
- CalculationID.

Predlagana interna identifikacija je UUID/GUID.

Uporabniško vidna projektna številka je konfigurabilna.

Predlagan format:

`30-0001`

Končnega formata ne zakleni v programsko kodo, dokler ni potrjen.

Obstoječe številčenje Partov in Assemblyjev ohrani.

Prehod na nove projektne skupine ne sme samodejno spreminjati obstoječih imen CAD datotek, Part Numberjev ali njihovih referenc.

# 11. Vrste projektov

## Development Project

Interni razvojni projekt.

Funkcionalnosti:

- Evidenca delovnih CAD dokumentov.
- Upravljanje razvojnih revizij.
- Evidenca parametrov in dokumentacije.
- Evidenca izračunov.
- Zgodovina sprememb.
- Evidenca izvedenih testov.
- Evidentiranje izdanih dokumentov.
- Prenos odobrenih dokumentov v centralno knjižnico.

Razvojni dokumenti ostanejo zapisljivi.

## Customer Project

Projekt posamezne stranke.

Funkcionalnosti:

- Podatki stranke.
- Projektne zahteve.
- Izbira odobrene dokumentacije.
- Evidenca uporabljenih revizij.
- Pregled sestavov in referenc.
- Projektni dokumenti.
- Evidenca izračunov in preverjanj.
- Izdelovanje poročil za stranko.
- Arhiviranje izdane dokumentacije.

Odobreni knjižnični CAD dokumenti se znotraj strankinega projekta ne smejo spreminjati.

# 12. Project Manager

Project Manager mora omogočati:

- Ustvarjanje novega projekta.
- Odpiranje projekta.
- Uvoz obstoječega projekta v register.
- Iskanje in filtriranje.
- Urejanje podatkov.
- Upravljanje projektnega statusa.
- Pregled dokumentacije.
- Pregled izračunov.
- Pregled revizij.
- Arhiviranje.

New Project Wizard mora omogočati:

1. Izbiro vrste projekta.
2. Izbiro projektne skupine.
3. Določitev projektne številke.
4. Vnos naziva.
5. Izbiro oziroma vnos stranke, kadar je relevantna.
6. Izbiro projektne predloge.
7. Predogled imena projekta.
8. Predogled ciljne lokacije.
9. Validacijo podatkov.
10. Ustvarjanje projektne strukture.
11. Registracijo projekta.
12. Pripravo in po možnosti aktiviranje IPJ.

Obstoječih projektov ne prepisuj.

Pri napaki med ustvarjanjem projekta zagotovi varno povrnitev začetnega stanja oziroma evidentirano obnovitev.

# 13. Projektna struktura

Osnova:

`02_Knjižnica/06_Projektna_predloga/`

Predlagana struktura razvojnega projekta:

```text
Development_Project/
├── 01_Projektno vodenje/
├── 02_CAD/
│   └── Project.ipj
├── 03_Podatki/
├── 04_Izracuni/
├── 05_Kvaliteta/
└── 99_Arhiv/
```

Predlagana struktura strankinega projekta:

```text
Customer_Project/
├── 01_Projektno vodenje/
├── 02_CAD/
│   └── Project.ipj
├── 03_Podatki/
├── 04_Izracuni/
├── 05_Kvaliteta/
├── 06_Porocila/
└── 99_Arhiv/
```

Dejansko hierarhijo map prevzemi iz centralne projektne predloge.

Ne zapisuj celotne hierarhije neposredno v programsko kodo.

Projektni predlogi naj imata evidentirano različico.

CAD dokumenti IPT, IAM in IDW ostanejo znotraj mape 02_CAD v skladu z obstoječo organizacijo.

# 14. Inventor Project Files

Vsak projekt ima svoj IPJ.

Predvidene nastavitve:

| Parameter | Vrednost |
|---|---|
| Project Type | Single User |
| Workspace | . |
| Included Project | Prazno |
| Templates | Default |
| Design Data | Default |
| Presets | Default |
| Content Center Files | Default |
| Style Library | Read-Only |
| Master Model Library | Centralna Library Path |

Program mora omogočati registracijo, validacijo in aktiviranje IPJ.

Če so odprti CAD dokumenti, ne izvajaj prisilnega zapiranja dokumentov.

Pred spremembo aktivnega projekta preveri stanje Inventorja.

Obstoječe nastavitve Default.ipj so bile popravljene zaradi starih relativnih poti. Ne uvajaj ponovno napačnih povezav na 01_Templates.

# 15. Master Model Library

Lokacija:

`02_Knjižnica/01_Master_modeli/`

Knjižnica vsebuje izdane in odobrene CAD dokumente.

Predlagana organizacija:

```text
01_Master_modeli/
├── 10/
├── 20/
├── 30/
│   └── DOCUMENT_ID/
│       ├── Rev_01/
│       │   ├── CAD/
│       │   └── Release_Manifest.json
│       └── Rev_02/
│           ├── CAD/
│           └── Release_Manifest.json
├── 40/
├── 50/
├── 60/
├── 70/
├── 80/
└── 90/
```

Struktura je predlagana in jo je treba uskladiti z obstoječimi CAD referencami.

Za vsak knjižnični dokument evidentiraj:

- DocumentID.
- Part Number.
- Revision Number.
- Document Type.
- Description_SLO.
- Description_ENG.
- Model State.
- FileName.
- RelativePath.
- ReleaseStatus.
- FileChecksum.
- ReleaseDate.
- ReleasedBy.

Master Model Library mora omogočati iskanje, pregled revizij, pregled metapodatkov, odpiranje dokumentov za ogled in preverjanje integritete.

# 16. Revision Manager

Revision Manager upravlja revizije CAD in drugih registriranih dokumentov.

Predvideni statusi:

- Development.
- Testing.
- Released.
- Superseded.
- Obsolete.

Inventorjev Revision Number ostane osnovna uporabniško vidna oznaka revizije.

Začetna revizija je 1.

Interna identifikacija revizije je ločena od oznake Revision Number.

Stare izdane revizije morajo ostati dostopne.

Izdaja nove revizije ne sme avtomatično spremeniti dokumentov, ki jih uporabljajo obstoječi projekti.

Revision Manager mora evidentirati:

- Revizijo dokumenta.
- Predhodno revizijo.
- Status.
- Datum izdaje.
- Avtorja.
- Potrjevalca.
- Opis spremembe.
- Lokacijo.
- Povezane dokumente.
- Kontrolno vsoto.

Model State in revizija sta ločena podatka.

Pred izdajo preveri skladnost dokumentacijskih referenc.

# 17. Zaščita izdanih CAD dokumentov

V prvi verziji uporabljamo Inventor Library Path.

Dodatnih Windows oziroma NTFS datotečnih pravic zaenkrat ne implementiramo.

Ne razvijamo ločenega Lock Manager Add-Ina.

Predvideni dodatni nadzor:

- Preverjanje statusa dokumenta.
- Preverjanje knjižnične lokacije.
- Preverjanje lastnosti IsModifiable.
- Preverjanje SHA-256 kontrolne vsote.
- Zaznavanje sprememb izdanih datotek.
- Opozorila in logiranje.

Library Path ne predstavlja popolne zaščite zunaj Inventorja.

Kontrolna vsota zazna spremembo, vendar je ne prepreči.

Pred uporabo na produkcijskih dokumentih preizkusi:

- Urejanje knjižničnega Parta.
- Urejanje knjižničnega Assemblyja.
- Edit In Place.
- Spreminjanje iProperties.
- Save All.
- Model States.
- Enaka imena datotek različnih revizij.
- Odpiranje starih projektov.

Teste izvajaj na nevtralnih demonstracijskih CAD modelih.

# 18. Struktura CAD modelov in iProperties

Podprti dokumenti:

- IPT.
- IAM.
- IDW.
- Sheet Metal.
- Weldment.
- Model States.

Obstoječe ključne iProperties:

- Part Number.
- Revision Number.
- Description_SLO.
- Description_ENG.
- Machined.

Ohrani obstoječe iProperties in poimenovanje dokumentov.

Pred dodajanjem novih polj preglej obstoječe predloge in iLogic pravila.

Podatki o CAD dokumentih se evidentirajo v centralni podatkovni bazi.

Podatkovna baza mora razlikovati med dokumentom, njegovo fizično datoteko, revizijo in Model State.

# 19. Assembly Manager

Splošni administrativni modul za upravljanje sestavov in knjižničnih referenc.

Funkcionalnosti:

- Pregled sestavov.
- Pregled drevesne strukture.
- Pregled uporabljenih dokumentov.
- Pregled Part Numberjev.
- Pregled revizij.
- Pregled Model States.
- Pregled BOM.
- Zaznavanje manjkajočih referenc.
- Zaznavanje neujemanja revizij.
- Evidenca uporabljenih knjižničnih dokumentov.

Projektni Assemblyji in odobreni knjižnični dokumenti morajo ostati jasno ločeni.

Za demonstracijo splošnih CAD funkcionalnosti uporabi nevtralne sestave.

# 20. Calculator Framework

Kalkulatorji uporabljajo skupno programsko in podatkovno infrastrukturo.

Lokacija:

```text
07_Kalkulatorji/
├── 01_Registry/
├── 02_Definitions/
├── 03_Templates/
├── 04_Tests/
├── 05_Documentation/
└── 99_Arhiv/
```

Funkcionalnosti:

- Registracija kalkulatorja.
- Verzioniranje.
- Povezava s projektom.
- Evidenca vhodnih dokumentov.
- Evidenca rezultatov.
- Uvoz Excel dokumentov.
- Izvoz podatkov.
- Zgodovina izračunov.
- Arhiviranje.
- Povezava s Customer Report Managerjem.

Obstoječe Excel dokumente ohrani.

Verzija kalkulatorja je neodvisna od revizije CAD dokumentov.

Stari rezultati ne smejo biti prepisani ob nadgradnji kalkulatorja.

Splošno programsko infrastrukturo loči od specializirane računske logike.

Za razvoj in testiranje ogrodja uporabljaj nevtralne inženirske primere.

# 21. Customer Report Manager

Report Manager je dostopen izključno znotraj Customer Project Managerja.

Njegov namen je izdelovanje dokumentacije za stranke.

Razvojni projekti lahko hranijo interne dokumente, testne zapise in rezultate, vendar ne potrebujejo posebnega modula za generiranje poročil v prvi verziji.

Report Manager omogoča:

- Izbiro predloge poročila.
- Izbiro jezika.
- Vnos dodatnih podatkov.
- Uvoz potrjenih projektnih podatkov.
- Dodajanje tabel in slik.
- Dodajanje obstoječih rezultatov.
- Predogled.
- Urejanje osnutka.
- Izvoz DOCX in PDF.
- Izdajo poročila.
- Upravljanje revizij.
- Arhiviranje.

Predvidene vrste poročil:

- Customer Project Overview.
- Customer Technical Report.
- Calculation Summary.
- Validation Summary.
- Test Summary.
- Documentation Package.

Poročila naj bodo zasnovana tako, da se njihova vsebina in struktura lahko prilagajata z urejanjem predloge brez sprememb programske kode.

# 22. Predloge in revizije poročil

Centralne predloge:

```text
09_Predloge_porocil/
├── 01_SLO/
├── 02_ENG/
├── 03_Assets/
└── 99_Arhiv/
```

Projektna poročila:

```text
06_Porocila/
├── 01_Draft/
├── 02_Released/
└── 99_Arhiv/
```

Vsako poročilo vsebuje:

- Logotip.
- Podatke podjetja.
- Podatke stranke.
- Projektno številko.
- Naziv projekta.
- Številko poročila.
- Revizijo.
- Datum.
- Avtorja.
- Potrjevalca.
- Status.
- Referenčne dokumente.
- Uporabljene revizije dokumentov.
- Vsebino poročila.

Izdana poročila morajo ostati nespremenjena.

Nova izdaja ustvarja novo revizijo.

Evidentiraj tudi verzijo uporabljene predloge.

Pred izdelavo poročila preveri popolnost podatkov.

Manjkajočih vrednosti, rezultatov ali odobritev ne izmišljaj.

# 23. Document Manager

Upravlja projektne dokumente:

- CAD datoteke.
- Risbe.
- Word dokumente.
- Excel dokumente.
- PDF.
- Slike.
- Dokumente strank.
- Testne zapise.
- Poročila.
- Ostale projektne priloge.

Za vsak dokument evidentiraj identiteto, revizijo, tip, projekt, lokacijo, status, avtorstvo in kontrolno vsoto.

Omogoči odpiranje dokumenta v pripadajoči aplikaciji.

Dokumentov ne spreminjaj brez izrecne uporabniške operacije.

# 24. Podatkovna baza

Uporabi SQLite za prvo lokalno verzijo.

Predvidene tabele:

- ProjectGroups.
- Projects.
- ProjectStatuses.
- Customers.
- Documents.
- DocumentRevisions.
- DocumentReferences.
- ProjectDocumentLinks.
- MasterModels.
- MasterModelRevisions.
- Calculators.
- CalculatorVersions.
- CalculationRecords.
- ReportTemplates.
- ReportTemplateVersions.
- Reports.
- ReportRevisions.
- Users.
- Settings.
- AuditEvents.
- SchemaMigrations.

Pred izdelavo baze pripravi ER diagram.

Preveri, ali lahko določene entitete združimo brez izgube sledljivosti.

Uporabi primarne in tuje ključe, transakcije, indekse in Unique Constraints.

Podatkovna shema mora podpirati nadgradnje.

Predvidi prihodnjo migracijo v PostgreSQL.

Za prvo verzijo ne razvijaj kompleksnega sistema uporabniških dovoljenj.

Zadostuje lokalna identifikacija uporabnika in evidentiranje avtorstva.

# 25. Inventor Add-In

Razvij enoten C# Add-In za Inventor 2027.

Predvideni Ribbon:

```text
SVAROX
├── Engineering Manager
├── New Project
├── Open Project
├── Project Dashboard
├── Master Library
├── Revision Manager
├── Calculators
├── Diagnostics
├── Settings
└── Help
```

Add-In mora biti dostopen tudi brez odprtega CAD dokumenta.

Preveri Zero Document Ribbon.

Neposredno dodajanje ukazov na Home stran uporabi samo, če je uradno podprto.

Add-In zagotavlja povezavo med Inventorjem in glavno aplikacijo.

Funkcionalnosti prve verzije:

- Zagon Engineering Managerja.
- Branje aktivnega projekta.
- Branje aktivnega dokumenta.
- Branje iProperties.
- Branje revizij.
- Odpiranje registriranih dokumentov.
- Upravljanje IPJ.
- Pregled referenc.
- Preverjanje knjižničnih poti.
- Diagnostika.
- Logiranje.

Glavna aplikacija mora delovati tudi brez zagnanega Inventorja.

# 26. Obstoječe Inventor okolje

Obvezno ohrani in vključi v končni namestitveni paket:

## Inventor Templates

- Model_SVAROX.ipt.
- Assembly_SVAROX.iam.
- Drawing_SVAROX.idw.
- Prihodnje potrjene predloge.

Tehnične risbe uporabljajo IDW format.

## Design Data

Vključi obstoječe:

- Stile.
- Standarde.
- Tolerance.
- Okvirje.
- Glave risb.
- Tabele.
- Simbole.
- Ostale potrjene nastavitve.

## Material Libraries

Materialna knjižnica je že izdelana.

Ne razvijaj ponovno materialnih podatkov ali materialnega uvoza.

Obstoječe potrjene datoteke vključi v namestitev in pravilno konfiguriraj njihovo lokacijo.

## Application Options

Vključi potrjene nastavitve Inventorja.

Uporabniških poti ne kopiraj slepo iz obstoječega računalnika. Prilagodi jih izbrani namestitveni lokaciji.

Ne prepisuj vseh uporabniških nastavitev brez validacije in varnostne kopije.

## Project Templates

Vključi projektne predloge in pripadajoče IPJ.

# 27. Obstoječa iLogic pravila

Preglej dejanski seznam pravil v 03_iLogic.

Evidentirana pravila:

- Datum_risbe
- Diagnostika
- Gabariti
- Hrapavosti
- Izberi_kooperanta
- Izvoz_kosovnice
- Jezik_glave
- Kosovnica
- Listi_komponent
- Modeliran_navoj
- Nastavi_mape
- Okvirji
- Popravi_poti
- Preimenuj_profile
- Preveri_poti
- Pripravi_predlogo
- Risbe_komponent
- Tabela_ISO2768
- Tabela_ujemov
- Ustvari_risbo

Popravi_poti je bilo predvideno za arhiviranje.

Vsa potrjena pravila morajo biti vključena v enoten namestitveni paket.

Preglej tudi:

- RulesOnEvents.xml.
- Global Forms, če obstajajo.
- Event Triggers.
- Odvisnosti med pravili.
- Uporabljene poti.
- Zahtevane iProperties.

Obstoječih delujočih pravil ne prepisuj brez razloga.

Dodatne splošne funkcionalnosti razvij postopoma.

# 28. Centralno logiranje

Logiranje je obvezno od prve razvojne faze.

Vsi moduli uporabljajo skupni Logger.

Nivoji:

- DEBUG.
- INFO.
- WARNING.
- ERROR.
- CRITICAL.

Evidentiraj:

- Čas.
- Verzijo programa.
- Modul.
- Operacijo.
- Uporabnika.
- Projekt.
- Dokument.
- Rezultat.
- Trajanje.
- Napake.
- Exception.
- Stack Trace.

Loči tehnične loge od trajnega poslovnega Audit Traila.

Predvidi avtomatsko rotacijo in arhiviranje tehničnih logov.

Napake pri namestitvi morajo imeti svoj namestitveni log.

# 29. Backup Manager

Omogoči varnostno kopiranje:

- Podatkovne baze.
- Konfiguracije.
- Registra projektov.
- Poslovnih podatkov.
- Manifesta nameščene verzije.

Pri SQLite uporabi dokumentiran konsistenten način izdelovanja varnostne kopije aktivne baze.

Pred vsako nadgradnjo podatkovne sheme izdelaj kopijo.

Omogoči obnovitev in preverjanje integritete.

Ne enači kopije podatkovne baze z varnostno kopijo vseh CAD in projektnih datotek.

# 30. Single Installer

Celotna programska oprema in Inventor okolje morata biti distribuirana kot en namestitveni paket.

Predvideno ime:

`SVAROX_Engineering_Setup.exe`

Uporabnik ne sme ročno nameščati posameznih SVAROX modulov, Add-Ina ali iLogic pravil.

Namestitveni paket mora vsebovati:

- Engineering Manager.
- Inventor Add-In.
- Potrebne dovoljene programske odvisnosti.
- Inventor Templates.
- Design Data.
- Materialne knjižnice.
- Application Options konfiguracijo.
- iLogic pravila.
- Event Triggers.
- Global Forms, če obstajajo.
- Projektne predloge.
- IPJ konfiguracijo.
- Centralne sezname.
- Predloge poročil.
- Podatkovno shemo.
- Konfiguracijske datoteke.
- Diagnostična orodja.
- Dokumentacijo.

Inventor kot licenciran Autodesk program je predpogoj, ne del našega namestitvenega paketa.

Namestitev mora biti izvedljiva brez spletnega prenosa dodatnih SVAROX komponent.

# 31. Installation Wizard

Namestitev naj poteka po naslednjih korakih:

1. Welcome.
2. Preverjanje Windows okolja.
3. Preverjanje Autodesk Inventorja.
4. Preverjanje programske združljivosti.
5. Zaznavanje obstoječe SVAROX namestitve.
6. Izbira poslovne lokacije.
7. Validacija obstoječe strukture map.
8. Varnostna kopija obstoječih nastavitev.
9. Namestitev programske opreme.
10. Registracija Inventor Add-Ina.
11. Namestitev predlog.
12. Namestitev Design Data.
13. Namestitev materialnih knjižnic.
14. Namestitev iLogic pravil.
15. Konfiguracija Inventor poti.
16. Namestitev Event Triggers.
17. Inicializacija oziroma nadgradnja baze.
18. Namestitev dokumentacije.
19. Diagnostika.
20. Končno poročilo namestitve.

Če je del postopka neuspešen, mora namestitveni program jasno prikazati napako in omogočiti varno obnovitev.

# 32. Načini namestitve

Enoten namestitveni paket naj podpira:

## Clean Installation

Namestitev na nov računalnik in vzpostavitev novega okolja.

## Connect Existing Environment

Namestitev programske opreme in povezava z že obstoječo poslovno knjižnico.

## Upgrade

Posodobitev programske opreme in pripadajočih konfiguracij brez izgube podatkov.

## Repair

Ponovna namestitev manjkajočih oziroma poškodovanih programskih komponent.

## Uninstall

Odstranitev aplikacije in Add-Ina.

Odstranitev ne sme samodejno izbrisati projektov, podatkovne baze ali poslovne knjižnice.

# 33. Verzioniranje namestitvenega paketa

Vsaka izdaja Engineering Suite ima skupno verzijo.

Primer:

`SVAROX Engineering Suite 1.0.0`

Posamezne komponente lahko imajo tudi lastne verzije.

Za vsako izdajo pripravi Release Manifest, ki evidentira:

- Verzijo Engineering Managerja.
- Verzijo Inventor Add-Ina.
- Verzije iLogic pravil.
- Verzije predlog.
- Verzijo Design Data.
- Verzijo materialne knjižnice.
- Verzijo projektne predloge.
- Verzijo podatkovne sheme.
- Verzijo dokumentacije.
- Kontrolne vsote distribuiranih datotek.

Namestitev mora vedeti, katere komponente so nameščene in katere je treba posodobiti.

Novejša namestitev ne sme prepisovati spremenjenih poslovnih dokumentov ali izdanih CAD revizij.

# 34. Prihodnja selitev na strežnik

Strežnika v prvi verziji ne potrebujemo.

Kasneje predvidimo:

- PostgreSQL.
- Centralni datotečni strežnik.
- Več uporabnikov.
- Centralne uporabniške račune.
- Strežniška dovoljenja.
- Centralni backup.

Že sedaj loči:

- Database Provider.
- Storage Provider.
- Poslovno logiko.
- Uporabniški vmesnik.

Migracija mora omogočati izvoz podatkov, prenos datotek, preverjanje relativnih poti, kontrolnih vsot in referenc.

Ne uporabljaj aktivne SQLite baze kot večuporabniške baze na omrežnem disku.

Strežniška implementacija se izvede šele, ko bo infrastruktura dejansko na voljo.

# 35. Dokumentacija

Dokumentacija je sestavni del programskega paketa.

Ne pripravljaj samo navodil za Engineering Manager, temveč dokumentiraj celotno obstoječe in prihodnje SVAROX Inventor okolje.

```text
docs/
├── MASTER_SPECIFICATION.md
├── ARCHITECTURE.md
├── DATABASE_SCHEMA.md
├── FOLDER_STRUCTURE.md
├── INSTALLATION.md
├── USER_GUIDE.md
├── ADMINISTRATION_GUIDE.md
├── INVENTOR_CONFIGURATION.md
├── INVENTOR_TEMPLATES.md
├── ILOGIC_RULES.md
├── EVENT_TRIGGERS.md
├── MATERIAL_LIBRARIES.md
├── PROJECT_MANAGER.md
├── MASTER_LIBRARY.md
├── REVISION_POLICY.md
├── CALCULATOR_FRAMEWORK.md
├── REPORT_MANAGER.md
├── BACKUP_RECOVERY.md
├── MIGRATION_GUIDE.md
├── TEST_PLAN.md
├── TROUBLESHOOTING.md
├── DECISIONS.md
└── KNOWN_ISSUES.md
```

Pripravi tudi uporabniku prijazno dokumentacijo v PDF oziroma lokalnem HTML formatu.

Dokumentacija mora biti dostopna iz aplikacije in Inventor Add-Ina.

Uporabniška dokumentacija naj vsebuje praktične postopke s slikami uporabniškega vmesnika, ko bodo te na voljo.

Tehnična dokumentacija naj vsebuje arhitekturo, API integracijo, podatkovno shemo, konfiguracijo in vzdrževanje.

# 36. Testiranje

Pripravi ločeno testno okolje.

Uporabljaj nevtralne CAD modele in demonstracijske podatke.

Obvezni testi:

- Namestitev na čistem Windows računalniku z nameščenim Inventorjem.
- Namestitev brez internetne povezave.
- Prvi zagon.
- Inicializacija baze.
- Registracija Add-Ina.
- Delovanje brez odprtega CAD dokumenta.
- Pravilna konfiguracija Inventor poti.
- Dostopnost predlog.
- Dostopnost materialne knjižnice.
- Delovanje iLogic pravil.
- Delovanje Event Triggers.
- Ustvarjanje razvojnega projekta.
- Ustvarjanje strankinega projekta.
- Zaznavanje podvojenih projektnih številk.
- Validacija IPJ.
- Branje CAD metapodatkov.
- Preverjanje knjižničnih referenc.
- Pregled starih revizij.
- Generiranje poročila za stranko.
- Izdaja nove revizije poročila.
- Varnostna kopija.
- Obnovitev podatkov.
- Posodobitev namestitve.
- Repair.
- Uninstall brez izgube poslovnih podatkov.
- Premik osnovne poslovne lokacije.

Za vsak test vodi pričakovani rezultat, dejanski rezultat, PASS/FAIL, verzijo in opombe.

# 37. Razvojne faze

## Phase 00 – Architecture and Inventory

- Pregled specifikacije.
- Pregled obstoječih datotek.
- Evidenca obstoječih Inventor nastavitev.
- Izbira .NET različice.
- Programska arhitektura.
- ER diagram.
- Načrt namestitvenega paketa.
- Evidenca odprtih odločitev.

## Phase 01 – Application Foundation

- Osnovni WPF uporabniški vmesnik.
- Shared Core.
- SQLite.
- Settings Manager.
- Storage Manager.
- Logger.

## Phase 02 – Project Manager

- Projektne skupine.
- Številčenje.
- Register.
- Razvojni projekti.
- Projekti strank.
- Projektne predloge.

## Phase 03 – Inventor Integration

- C# Add-In.
- Ribbon.
- IPJ.
- iProperties.
- Pregled dokumentov in referenc.

## Phase 04 – Library and Revision Management

- Master Model Library.
- Document Manager.
- Revision Manager.
- Evidenca izdanih dokumentov.
- Preverjanje zaščite in referenc.

## Phase 05 – Calculator Framework

- Register kalkulatorjev.
- Verzioniranje.
- Evidenca izračunov.
- Projektni arhiv rezultatov.
- Nevtralni testni primeri.

## Phase 06 – Customer Report Manager

- Predloge.
- DOCX.
- PDF.
- Predogled.
- Revizije poročil.
- Arhiviranje.

## Phase 07 – Inventor Environment Standardization

- Pregled obstoječih iLogic pravil.
- Dokončanje splošnih CAD avtomatizacij.
- Preverjanje predlog.
- Preverjanje Event Triggers.
- Standardizacija konfiguracije.

## Phase 08 – Single Installer

- Enoten Setup.exe.
- Clean Installation.
- Connect Existing Environment.
- Upgrade.
- Repair.
- Uninstall.
- Namestitvena diagnostika.

Namestitveno arhitekturo načrtuj že v Phase 00. Razvoj in testiranje namestitve izvajaj postopoma skozi projekt.

## Phase 09 – Documentation and Validation

- Celovito testiranje.
- Uporabniška dokumentacija.
- Tehnična dokumentacija.
- Namestitvena dokumentacija.
- Navodila za vzdrževanje.
- Prva stabilna lokalna izdaja.

## Phase 10 – Server Migration

Izvede se kasneje, ko bo strežnik dejansko na voljo.

# 38. Prva naloga za Claude

Pred programiranjem pripravi:

1. Končno arhitekturo C# aplikacije.
2. Preverjanje združljivosti z Inventorjem 2027.
3. Strukturo Visual Studio Solution.
4. ER diagram podatkovne baze.
5. Centralno konfiguracijo.
6. Načrt povezovanja modulov.
7. Načrt enotnega namestitvenega paketa.
8. Inventuro obstoječih Inventor datotek.
9. Seznam odprtih odločitev.
10. Razvojni in testni načrt.

Ne razvijaj vseh modulov naenkrat.

Ne uvajaj novih standardov številčenja brez potrditve.

Ohrani delujoče obstoječe funkcionalnosti.

Vsako razvojno fazo dokumentiraj in testiraj.

Končni rezultat mora biti enoten namestitveni paket, ki vzpostavi celotno SVAROX Engineering okolje na računalniku z Autodesk Inventorjem.