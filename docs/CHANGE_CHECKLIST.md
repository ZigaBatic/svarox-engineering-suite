# Kontrolni seznam spremembe (D17, D35)

Verzija 0.1 (13. 12. 2026) · **osnutek za preizkus** – vprašanja se bodo po preizkusih spreminjala.
Uporablja ga vprašalnik ob izdaji nove revizije ali nove ERP številke (faza 04c). (S) = izpolni program.

Ozadje: pravilo zamenljivosti Form–Fit–Function (ASME Y14.35/Y14.100, ISO 10007, MIL-HDBK-61);
ISO 9001:2015 8.3.6 (spremembe), AQAP 2110 (upravljanje konfiguracije, razred I/II). Skladnost presodi presoja –
program zagotavlja zapis in sledljivost, interni postopek mora biti opisan v sistemu kakovosti.

## A. Identifikacija
- Številka spremembe `SP-nnnn` (S), kos in trenutna revizija (S), predlagatelj (S), datum (S)
- Razlog: napaka na risbi / izboljšava / zahteva stranke / proizvodnja / dobavitelj / drugo
- Opis spremembe

## B. Oblika (Form)
1. Ali se spremenijo zunanje mere (gabariti)?
2. Ali se spremeni videz, pomemben za naročnika (oznake, barva)?

(Masa ni kriterij – odločitev 13. 12. 2026.)

## C. Prileganje (Fit)
3. Ali se spremenijo stične ploskve, luknje, navoji ali njihove lege?
4. Ali se spremenijo tolerance na stičnih merah?
5. Ali stari kos NE gre na mesto novega (ali obratno) v kateremkoli sestavu?
6. Ali se spremenijo orodja ali priprave za izdelavo ali montažo (npr. orodja za zvijanje, O-21)?

## D. Funkcija (Function)
7. Ali se spremeni material?
8. Ali se spremeni toplotna obdelava ali površinska zaščita?
9. Ali se spremenijo mere, pomembne za trdnost ali delovanje (dovod streliva)?
10. Ali sprememba vpliva na varnost?
11. Ali so potrebni ponovni preizkusi (funkcionalni, trdnostni)?

Odgovori: Da / Ne / Ni znano.

## E. Vpliv
- Projekti in sestavi, ki kos uporabljajo (S)
- Zaloga starih kosov: porabi / predelaj / izloči
- Ali sprememba vpliva na dokumentacijo za naročnika ali NSN?
- Ali pogodba zahteva obvestilo ali odobritev naročnika? (sklic na odobritev)

## F. Preverjanje
- Dokazi (priložene datoteke: meritve, preizkus, izračun), kdo je preveril, datum

## G. Odločitev
- Vsak »Da« ali »Ni znano« v B1, C ali D → **nezamenljiva** (nova ERP številka, razred I).
- Vse »Ne« → **zamenljiva** (revizija +1, razred II).
- Potrjevalec lahko odloči drugače samo z obvezno utemeljitvijo (zapiše se).

## H. Odobritev
- Eng. potrjevalec, Mfg. potrjevalec, datum; odobritev naročnika, če je zahtevana.

## Izhod
- Zapis v bazi; `<ERP>_SP-nnnn.docx` (interni) in `.pdf` (za stranke) v `_Revizije` ob kosu.
