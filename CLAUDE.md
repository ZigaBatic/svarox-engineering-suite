# CLAUDE.md – SVAROX Engineering Suite

Navodila za Claude Code v tem repozitoriju.

## Sodelovanje
- Uporabnik: Žiga Batič, SVAROX DEFENCE (dovodi streliva – chute). Komunikacija v **slovenščini, tikanje**.
- **Preden karkoli generiraš ali spremeniš, se dogovori.** Odločitve so v `docs/DECISIONS.md` (D1–D23, odprta vprašanja O-x). Nova odločitev → najprej vprašaj, nato zapiši v DECISIONS.md.
- Delo po korakih; vsak korak uporabnik testira. Ne razvijaj vseh modulov naenkrat (SRS).
- Okolje uporabnika: Windows 11, Autodesk Inventor Professional 2027.1, angleški Excel.

## Obvezne omejitve (SRS v0.2, `docs/MASTER_SPECIFICATION.md`)
- Ne preimenuj in ne premikaj obstoječih projektov samodejno. Odstranitev ne sme brisati projektov, baze ali knjižnice.
- Brez plačljivih knjižnic brez odobritve. Brez novih standardov številčenja brez potrditve.
- Ohrani delujoče obstoječe funkcionalnosti (iLogic pravila v `02_Knjižnica\03_iLogic`, predloge, materialna knjižnica – materialnih podatkov ne razvijaj znova).
- Uporabniških poti ne kopiraj slepo; nobenih fiksnih uporabniških imen v poteh. Vse poti iz konfiguracije (`StorageRoot` + relativni ključi).
- Nastavitev ne prepisuj brez validacije in varnostne kopije. Dokumentov ne spreminjaj brez izrecne uporabnikove operacije.
- Manjkajočih vrednosti, rezultatov ali odobritev ne izmišljaj. Ničesar ne predstavljaj kot preizkušenega v Inventorju, če test ni bil izveden.
- Teste izvajaj na nevtralnih demonstracijskih modelih. Aktivna SQLite baza samo na lokalnem disku (ne na omrežju).
- Nedokumentiranih Inventor API metod ne uporabljaj brez obrazložitve.

## Ključne odločitve (povzetek, podrobno v DECISIONS.md)
- Projekti: strankin `30_0001`, razvojni `R30_0001`; deli `30_0001-01_01_01` (2-mestna polja). Revizije numerične od 1.
- Mape skupin: `10_5_56x45`, `20_7_62x51`, `30_12_7x99`, `70_30x173`, `80_40x53`. Razvojni projekti v `01_Projekti\01_Razvojni projekti\<skupina>\`.
- ERP številka: 6-mestna zaporedna, en števec v Engineering Managerju. Ob izdaji kos dobi ERP številko (ime datoteke + Part Number) in gre v knjižnico `02_Knjižnica\01_Master_modeli\<skupina>\`. Nova revizija = nova ERP številka, stara zaklenjena.
- Odobren strankin chute: glavni sestav → ERP številka → knjižnica; to je referenčna številka za NATO NSN (`docs/NATO_CODIFICATION.md`). Enak chute = ista ERP številka.
- Kupljeni/standardni kosi tudi dobijo ERP številko. Izvoz v e-računi: format se določi ob vzpostavitvi ERP (O-19).
- Brez Vaulta. Vsak projekt ima svoj .ipj v 02_CAD.

## Tehnično
- .NET 10 (`net10.0`, aplikacija `net10.0-windows` WPF). Knjižnice: Microsoft.Data.Sqlite, Dapper, CommunityToolkit.Mvvm, xUnit (verzije v `Directory.Packages.props`).
- Arhitektura: `docs/ARCHITECTURE.md`. `SEM.App` ne sme referencirati Inventorja. Poslovna logika gre prek vmesnikov (`IDatabaseProvider`, `IStorageProvider`).
- Baza: migracije v `database/migrations/sqlite/NNNN_ime.sql` (vgrajene v SEM.Database). **Izvedene migracije se nikoli ne spreminjajo** – vedno nova datoteka.
- Poti v bazi: `RootKey` + `RelativePath` z ločilom `/`.
- Log: `%LOCALAPPDATA%\SVAROX\Engineering Suite\Logs`, format v ARCHITECTURE.md §7. Poslovni dogodki → `AuditEvents` (samo dodajanje).
- UI besedila v slovenščini.

## Ukazi
```
dotnet build SVAROX_Engineering_Suite.sln
dotnet test SVAROX_Engineering_Suite.sln
dotnet run --project src/SEM.App
dotnet build SVAROX_Engineering_Suite.Inventor.sln        # Add-In, samo lokalno (zahteva Inventor 2027)
powershell -ExecutionPolicy Bypass -File tools\Install-InventorAddIn.ps1    # razvojna namestitev (Inventor zaprt)
powershell -ExecutionPolicy Bypass -File tools\Uninstall-InventorAddIn.ps1
powershell -ExecutionPolicy Bypass -File tools\Start-TestProfile.ps1      # testni profil D33 (ločena baza, C:\SVAROX_Test)
```
CI: `.github/workflows/build.yml` (Windows, build + test + publish) ob vsakem push na `main`.

## Stanje
- Faza 00 zaključena. Faza 01 (temelji) zaključena 12. 12. 2026: CI zelen (39 testov), ročni test pri uporabniku uspešen (StorageRoot nastavljen, Diagnostika 0 napak / 3 opozorila – mape 07_Kalkulatorji, 08_Engineering_Manager, 09_Predloge_porocil še ne obstajajo, pričakovano; Log in Audit delujeta). Varnostni popravek SQLite (D24).
- Faza 02 (Project Manager) zaključena: 02a številčenje, 02b projektna predloga (`02_Knjižnica\06_Projektna_predloga`, en `Project.ipj` brez knjižnic – D27), 02c čarovnik »Nov projekt« – ročni test 12. 12. 2026 uspešen (R20_0001-Test_tockovno_varjenje; IPJ v Inventorju ročno naložen in deluje). 02d register projektov + »Preimenuj mapo« (D29) – ročni test 12. 12. 2026 uspešen. 02e uvoz (na mestu / z ureditvijo, ZIP, razveljavitev) – test na kopiji SIDEC (R10_0001) uspešen, sestav v Inventorju brez Resolve Link. Pravi SIDEC urejen 12. 12. 2026 → `30_12_7x99\R30_0001-12_7_SIDEC_2026` (276 datotek, ZIP v lokalni Backup), sestav v Inventorju brez Resolve Link. 70_30x173 uvožen 12. 12. 2026 kot `R70_0001-Prototip_30_Nobles` (SolidWorks, brez IPJ in obrazca), status Arhiviran. **Faza 02 zaključena 12. 12. 2026.**
- Faza 03 (Inventor Add-In, D30/D31) zaključena 13. 12. 2026, vsi koraki ročno preizkušeni v Inventorju 2027.1: 03a ogrodje (zavihek SVAROX, Diagnostika, SQLite v procesu Inventorja deluje), 03b Odpri projekt (AddExisting + Activate(false), Audit PROJECT_ACTIVATE), 03c Dokument (iProperties po `Pripravi_predlogo`, `CadProperties.RequiredCustom`), 03d Reference (izvor datotek, manjkajoče, drevo), 03e named pipe aplikacija ↔ Add-In (Odpri v Inventorju, ena instanca, `--project`). Apprentice ni registriran – iProperties neodprtih datotek samo prek Inventorja. Add-In: `SVAROX_Engineering_Suite.Inventor.sln`, namestitev `tools\Install-InventorAddIn.ps1`.
- Odprto za kasneje: ikona logotipa na belem ozadju (zdaj slabo vidna v temni temi), O-20 projektni urejevalnik lastnosti.
- Faza 04 (Library and Revision Management) v teku – odločitve D15/D18 posodobljeni, D32 (izdaja s potrjevalcem in risbo), D33 (testni profil), O-21 (orodja za zvijanje). 04a register dokumentov (gumb »Registriraj« v Add-Inu, stran »Dokumenti«, SHA-256) – ročni test 13. 12. 2026 uspešen na R20_0002.
- 04b izdaja kosa v knjižnico (gumb »Izdaj«, D32: ERP številka, kopija modela + obvezne risbe, iProperties Status Released, potrjevalec Eng./Mfg., migracija 0003) in testni profil D33 (`tools\Start-TestProfile.ps1`, `C:\SVAROX_Test`) – ročni test 13. 12. 2026 v testnem profilu uspešen (000001–000003).
- 04c-1 nova revizija po pravilu FFF (D17 spremenjen), vprašalnik spremembe SP-nnnn (D35, `docs/CHANGE_CHECKLIST.md` v0.1 osnutek), migracija 0004, arhiv `_Revizije`, stare datoteke Status = Superseded – ročni test 13. 12. 2026 v testnem profilu uspešen.
- 04d-1 nadomeščeni kosi v `<skupina>\_Nadomesceni` (D17), knjižnične datoteke samo za branje (D32), gabariti obvezni (pravilo iLogic `Gabariti`, format `Ø premer x dolžina` za rotacijske kose) – ročni test 13. 12. 2026 v testnem profilu uspešen.
- 04d-2 stran »Knjižnica« v EM (samo veljavni kosi, iskanje po gabaritih/materialu/postopku – migracija 0005, stikalo za nadomeščene, Vstavi v sestav / Odpri prek Add-Ina – ukaza `PlaceComponent`, `OpenLibraryDocument`) – ročni test 13. 12. 2026 v testnem profilu uspešen.
- Sestav projekta iz predloge (D36: glavni sestav → chute 1..n → 3 link sestavi, gumb »Sestav projekta«, ponudba ob odprtju projekta; manifest predloge 1.1.0) in skupine 40/50/60 (D23, migracija 0006) – ročni test 13. 12. 2026 v testnem profilu uspešen.
- **Prednost (dogovor 13. 12. 2026): faza 05 kalkulatorji (D37)** – ogrodje → kalkulator linka (Excel `generic_3D_link_geometry.xlsx` V8.38 je referenca) → kalkulator poti za stranko. Faza 04 (04c-2, 04c-3, 04e) se dokonča kasneje.
- 05a ogrodje kalkulatorjev (D38: `SEM.Calculators`, stran »Kalkulatorji«, izračuni `<Projekt>-IZnn` nespremenljivi, primerjava, nevtralni primer upogib konzole, migracija 0007) – ročni test 13. 12. 2026 v testnem profilu uspešen. Naslednje: 05b kalkulator linka (referenčni primeri iz Excela V8.38 prek COM na kopiji).
- 05b kalkulator linka (D39: Excel V8.38 1:1, 10 nevtralnih referenčnih primerov 1e-9 iz `tools\Export-LinkReference.ps1`, poljubno število definicij/instanc kontaktov, uvoz iz Excela, register strelivnih členov – migracija 0008, samo M9 za skupino 30) – ročni test 13. 12. 2026 v testnem profilu uspešen (uvoz SIDEC Excela, rezultati enaki Excelu). Naslednje: 05b-2 povezava z ogrodjem linka (D40: standardno ogrodje s poimenovanimi parametri, branje/zapis prek Add-Ina, shrani uporabnik), nato 05b-3 družina linkov (D41). BEND M9 kot/zasuk in kinematika glavnega sestava → nivo sestava chuta (kasneje).
- 05b-2a pomočnik »Kote linka« v Add-Inu (D40: povezovanje kot z uporabniškimi parametri D40, predlogi iz izračuna/Excela, kotirana skica linka od izhodišča, nemodalno okno) – ročni test 22. 12. 2026 v testnem profilu uspešen. Naslednje: »Ustvari ogrodje« (novo standardno ogrodje iz izračuna), nato 05b-2b branje/zapis iz EM.
- **Sprememba smeri 23. 12. 2026 (D42, D39)**: živi kalkulator linka iz skic modela (kalkulator v model ne piše), Excel ni več referenca – preverjanje z grafi. 05b-4a grafi v kalkulatorju linka (EM, razdelek »Grafi«: geometrija, največji zasuk, sloti, ponovljeni členi, TWIST; uvoz Excela odpre mapo projekta) – ročni test 23. 12. 2026 v testnem profilu uspešen. Naslednje: 05b-4b splošen obris telesa, nato branje skic in živo okno v Add-Inu, začetna skica (predelano »Ogrodje linka« iz `git stash`).
- Odloženo: 04c-2 dokument o spremembi (.docx iz predloge + PDF prek Worda), 04c-3 prikaz zgodovine; D34 zamrznjena kopija ob zaključku strankinega projekta.
- Ideje za prihodnost: O-20 urejevalnik lastnosti, O-21 orodja za zvijanje, O-22 samodejna risba, O-23 standardni kosi s spletnih katalogov.
