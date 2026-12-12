# NATO kodifikacija – vpliv na Engineering Suite

Verzija 0.1 (12. 12. 2026) · povzetek javnih virov NATO (AC/135, NSPA) in nacionalnih kodifikacijskih uradov.

## Kako deluje
- **NSN (NATO Stock Number)**: 13-mestna številka (NSC 4 + koda države 2 + zaporedna 7), ki trajno identificira eno »item of supply«.
- NSN dodeli **nacionalni kodifikacijski urad (NCB)** države proizvajalca – v Sloveniji MORS, Sektor za standardizacijo, kodifikacijo in kakovost.
- Kodifikacija je **med vladami**: NSN zahteva oborožena sila / vlada kupca, ne proizvajalec. Proizvajalec dostavi tehnično dokumentacijo in potrdi referenčno številko.
- Kos v katalogu NATO je zapisan kot **NCAGE + referenčna številka** (part number proizvajalca). NCAGE je 5-mestna koda podjetja; dodelitev je brezplačna (prek NSPA NCAGE Tool, posreduje se NCB).
- Ko se kos spremeni tako, da ni več zamenljiv (oblika, prileganje, funkcija), se uporabi nova referenčna številka in praviloma nov NSN; zamenljive spremembe se v katalogu vodijo kot sprememba referenčne številke istega NSN.

## Posledice za sistem
1. **Podjetje potrebuje NCAGE** – pridobiti čim prej (pogoj za NATO razpise in kodifikacijsko klavzulo v pogodbah).
2. **Referenčna številka = ERP številka** izdanega kosa/sestava (D15, D16). Mora biti stalna in vedno pomeniti enak kos – to že zagotavljata D15 in D17 (nova revizija = nova ERP številka, stara zaklenjena).
3. **NSN dobi končni sestav chuta** (D20). Ob izdaji dobi ERP številko in gre v knjižnico; delovna številka strankinega projekta (`30_0001-…`) ostane za mapo in delovne sestave.
4. **Rezervni del je cel chute** – stranka ga ne razstavlja, zato posamezni členi in podsestavi ne dobijo NSN.
5. **Enak chute za drugo stranko/državo = ista ERP številka** in isti NSN – druga država se na obstoječi NSN le doda kot uporabnik. Nova ERP številka samo, če se chute spremeni (dolžina, kaliber, priključki, material …).
6. V bazi: `Settings.Company.Ncage`, pri dokumentu `Nsn`, `NsnAssignedAt`, `ItemNameNcs` (ime po NATO katalogu); NSN vpiše uporabnik, ko ga dodeli NCB.
7. Dokumentacija za NCB (risbe, tehnične lastnosti, enota mere, cena) pride iz knjižnice izdanih revizij – Document Manager / Report Manager (paket dokumentacije).
