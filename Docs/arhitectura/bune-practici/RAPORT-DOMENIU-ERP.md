# Bune practici · Raportul domeniului ERP și al surselor fiscale (pasul T7)

Parte din [planul restructurării](PLAN-STANDARDE.md), pasul T7, 15.12.2026. Confruntă fișierele din [05_ERP_Domain](05_ERP_Domain/Fiscal_eFactura_SAFT.md) cu sursele fiscale de nivel 1 din [SURSE.md](SURSE.md) și cu codul. Nu e o parte cu reguli: se retrage când deciziile din secțiunile 3–5 sunt luate. **Stare: închis.** Punctele din secțiunile 3–5 au fost aprobate de Aurelian pe 15.12.2026 cu recomandările de mai jos (decizia DS25; schimbările pe reguli, în [jurnal](CHANGELOG.md#domeniul-erp-și-sursele-fiscale-din-15122026)): K1 a devenit `NET-29`, K2 a devenit `NET-30` și e aplicată în `UblInvoiceWriter`, `TST-06` a primit precizarea de la A2, K3 nu a devenit regulă. Codul e aliniat la `NET-29` (ajutorul `RomaniaTime` din `Erp.Core.Contracts`); cele 4 locuri ale licenței au rămas pe data locală a serverului, ca excepție scrisă în regulă.

## 1. Ce s-a citit

| Sursă | Cât | Observații |
| --- | --- | --- |
| `CF-319` | Art. 319 integral în forma publicată în 2015; în forma consolidată la 25.10.2026 alin. (1), (1^1), (2), (12), (20), (21), (23), (24), (29) și notele de modificare de la (5), (6), (10) | Consolidarea din 11.12.2026 nu s-a deschis (eroare 500 a portalului); între cele două consolidări nu am verificat ce s-a schimbat |
| `OMFP-2634` | Normele generale, pct. 1–26, în forma consolidată la 01.08.2024; pct. 24 comparat cu forma de bază: neschimbat | Restul normelor (formularele, arhivarea) necitit |
| `RO-CIUS` | Integral: art. 1–3 și tabelul regulilor `BR-RO`, în forma consolidată la 29.12.2022 | Textul standardului SR EN 16931-1 nu e public și nu a fost citit |
| `MF-EFACTURA` | Pagina de informații tehnice | Artefactele de validare Schematron `ro16931-ubl-1.0.9` (valabile din 05.06.2024) nu au fost descărcate și citite; nici prezentarea API (actualizată la 13.02.2025) |
| `ANAF-SAFT` | Pagina; XSD-ul `Ro_SAFT_Schema_v249_2025.xsd` descărcat și comparat cu cel din depozit | Validatorul DUK și schema XLS (republicate la 19.02.2026) nu au fost deschise |

Necitite, deși specificațiile le citează: OPANAF 1783/2021 (SAF-T), OUG 120/2021 (e-Factura), Legea contabilității 82/1991.

## 2. Confirmări (nimic de schimbat)

| Ce | Sursa | Unde e în proiect |
| --- | --- | --- |
| Factura are număr de ordine pe serii, care o identifică unic | `CF-319` alin. (20) lit. a) | Nucleu 4.2; indexul unic `UX_SI_Number` (firmă, serie, număr) |
| Număr secvențial, pe structură organizatorică; primul număr pe exercițiu | `OMFP-2634` pct. 24 | `NumberSeries` (`BranchId`, `Year`, `NextNumber`); criteriile A2 și A3; în scripturile SQL nu există numerotare prin `MAX + 1` |
| Identificatorul specificației (BT-24) | `RO-CIUS` art. 2 | `UblInvoiceWriter.CustomizationId` are exact valoarea din ordin |
| TVA în lei când factura e în valută | `CF-319` alin. (23); `RO-CIUS` `BR-RO-030` | `TaxCurrencyCode` = `RON` când moneda nu e leul |
| În București localitatea e sectorul | `RO-CIUS` `BR-RO-100` | `UblInvoiceWriter`, cu eroare pentru utilizator |
| XSD-ul SAF-T din teste e cel oficial | `ANAF-SAFT` | Fișierul din `Erp.Finance.Tests/Declarations/Schemas` e identic octet cu octet cu cel publicat (15.12.2026) |

## 3. Unde codul nu acoperă regula `TST-06`

| Nr. | Constatare | Dovadă | Recomandare |
| --- | --- | --- | --- |
| A1 | D406 lunar nu e validat cu XSD-ul oficial și scrie versiunea 2.4.8; schema în vigoare e 2.4.9 | `SaftFileGenerator.cs` (`AuditFileVersion`); numai D406 active are teste cu XSD | E deja punctul 4.3 din [Rămase la Finanțe](../02-module-principale/02-finante-contabilitate/RAMAS-DE-FACUT.md). Rămâne acolo; aici e trecut ca abatere cunoscută de la `TST-06` |
| A2 | XML-ul e-Factura nu e validat în niciun test cu artefactele oficiale (Schematron); se verifică prin reguli proprii, prin simulator și, manual, prin „Validează la ANAF” | Niciun fișier `.sch` sau XSD UBL în depozit; `UblInvoiceWriterTests` verifică elemente alese | Decizie: fie un test cu Schematronul oficial (cere un procesor XSLT 2.0, pe care .NET nu îl are; ar fi o dependență nouă, numai în teste), fie regula spune explicit că e-Factura se probează manual, la serviciul public de validare, înaintea fiecărei livrări care atinge XML-ul. Recomand a doua variantă acum și prima la pasul de e-Factura din Vânzări |

## 4. Unde codul face altceva decât cere sursa

| Nr. | Constatare | Dovadă | Recomandare |
| --- | --- | --- | --- |
| B1 | Textele mai lungi decât limita RO_CIUS se taie fără avertisment: denumirea liniei la 100, adresa la 150, notele și mențiunile legale la 300 de caractere | `UblInvoiceWriter.cs`, funcția `Cut`; limitele sunt `BR-RO-L100`, `L150`, `L300` | XML-ul trimis diferă de factura validată, iar o mențiune obligatorie (art. 319 alin. (20) lit. l)–p)) poate fi tăiată. Recomand refuzul la pregătirea e-Facturii, cu mesaj pe câmp; vezi candidata K2 |
| B2 | Tipurile de factură scrise sunt 380 și 381; `BR-RO-020` mai admite 389 (autofactură), 384 și 751 | `UblInvoiceWriter.cs` | Nu e abatere: nu am verificat dacă autofactura e în perimetrul Vânzărilor. De lămurit la specificație, nu aici |
| B3 | „Azi” se calculează în trei feluri: ziua României (6 funcții `Today` pe module, 19 copii private ale fusului `Europe/Bucharest`), data UTC (15 locuri) și ora locală a serverului (8 locuri) | Căutare în `src`, fără teste | Între 00:00 și 02:00–03:00, ora României, data UTC e încă ziua de ieri. Unele locuri sunt tehnice (licență, joburi) și pot rămâne; pentru date de document, vezi candidata K1 |

Necomparat: lista mențiunilor obligatorii de la art. 319 alin. (20) cu validatorul și tiparul facturii, câmp cu câmp; codul beneficiarului pe factura simplificată (alin. (21) lit. f), din 01.01.2025).

## 5. Reguli candidate din cod (`DE CONFIRMAT`)

La scrierea raportului nu aveau identificator; după decizia DS25, K1 e `NET-29`, iar K2 e `NET-30`.

| Nr. | Enunț propus | Nivel | De unde | Verificare posibilă | Recomandare |
| --- | --- | --- | --- | --- | --- |
| K1 | Ziua de lucru („azi”) pentru datele documentelor vine dintr-un singur ajutor comun, în fusul `Europe/Bucharest`; nu din data UTC și nu din ora locală a serverului | O | B3 | Analizorul de API-uri interzise: `TimeZoneInfo.FindSystemTimeZoneById` permis numai în ajutorul comun | Da. Cere un pas de cod: ajutorul în Nucleu (`Contracts`), cele 6 funcții și 19 copii înlocuite, cele 23 de locuri cu UTC sau oră locală judecate unul câte unul |
| K2 | Un text care depășește limita unui format fiscal se refuză cu eroare pe câmp; nu se taie | O | B1 | Test pe generator | Da, împreună cu B1 |
| K3 | Numărul unui document se ia numai prin `INumberSeriesService`, în tranzacția validării | O | Confirmarea din secțiunea 2 | Test de arhitectură | Nu ca regulă nouă: e deja în Nucleu 4.2 (decizia DS3), iar codul o respectă |

## 6. Ce nu ating sursele citite

Auditul (`SQL-19`, `SP-21`, `NET-04`, `SEC-03`), concurența (`SQL-11`, `SP-16`–`SP-18`, `SP-22`), rotunjirile (`NET-14`, `SP-13`) și documentele validate (`SQL-20`, `UI-08`) nu au sursă fiscală citită: rămân decizii proprii. Reconstituirea și păstrarea documentelor (normele OMFP 2634/2015, secțiunile următoare) nu au fost citite.
