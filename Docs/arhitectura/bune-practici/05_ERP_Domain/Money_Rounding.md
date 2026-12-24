# Bune practici · Bani, cantități și rotunjiri (`SP-, NET-, UI-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: orice calcul sau transport de sume, prețuri, cantități, cursuri sau TVA, în SQL, C#, API și interfață.
- Reguli legate: tipurile din bază (`SQL-07`), perechea din interfață (`UI-05`), principiul P7 și `IPrecisionService`.

Trimiteri (decizia DS3: specificațiile rămân sursa pentru domeniu): principiul P7 în [01 Scop și principii](../../01-scop-si-principii/SCOP_SI_PRINCIPII.md); `IPrecisionService` în [Nucleu](../../02-module-principale/01-nucleu/NUCLEU.md), secțiunea 6; criteriul A10 în secțiunea 12. TVA-ul se exprimă în lei oricare ar fi moneda facturii (`CF-319`, alin. (23)); e-Factura admite cel mult 2 zecimale la valori (`RO-CIUS`, `BR-RO-Z2`).

## SP-13 — Calculele fiscale și contabile se fac într-un singur loc: în C#, cu `IPrecisionService`
- Nivel: O
- Detalii: Calculele fiscale și contabile (TVA, rotunjiri, totaluri) se fac într-un singur loc: în C#, în handler, cu `IPrecisionService`. Procedura stochează și verifică (de exemplu `CHECK` că totalul = suma liniilor), nu recalculează cu alte reguli.
- Motiv: Două locuri care rotunjesc după reguli diferite dau totaluri care nu se mai potrivesc între ele.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Corect: `CHECK` sau verificare în procedură că totalul e suma liniilor
- Greșit: `ROUND(@Net * @VatRate, 2)` în procedură
- Verificare: manual la revizuire

## NET-14 — Bani, prețuri, cantități, cursuri: numai `decimal`, rotunjite numai prin `IPrecisionService`
- Nivel: O
- Detalii: Bani, prețuri, cantități, cursuri: doar `decimal`. Rotunjirea doar prin `IPrecisionService` (P7); niciun `Math.Round` împrăștiat prin cod. Codul fără acces la serviciu folosește ajutoarele comune din `Erp.Core.Contracts`: `PrecisionRounding`, `DecimalScale`, `Indicator`.
- Motiv: `double` nu reprezintă exact zecimalele, iar rotunjirile făcute în locuri diferite dau totaluri care nu se potrivesc.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Corect: `precisionService.RoundAmount(value, precision)` (`IPrecisionService`)
- Greșit: `double price`; `Math.Round(value, 2)` în handler
- Verificare: automat, testul de arhitectură `RoundingTests` (`Math.Round` și `decimal.Round` numai în ajutoarele comune sau marcate `NET-14, exceptie:`); manual la revizuire: motivul excepției, `double`/`float`, `Floor`/`Ceiling`/`Truncate` pe bani și cantități

## NET-25 — Sumele, prețurile, cantitățile și cursurile circulă în API ca text zecimal, nu ca număr JSON
- Nivel: O
- Detalii: Sumele, prețurile, cantitățile și cursurile circulă în contractele API, în cereri și în răspunsuri, ca text zecimal cu punct, nu ca număr JSON (perechea lui `UI-05`); în cod sunt `decimal` (`NET-14`), convertite cu cultura invariantă. Acolo unde un câmp e declarat text în contract, citirea lui înapoi în `decimal` se face cu ajutorul comun `TextDecimal` din `Erp.Core.Contracts`, nu cu `decimal.Parse`/`TryParse` scris de mână: `Parse` pentru textul scris de server, `TryParseNumber` pentru același text când poate să nu fie număr (aceeași formă largă ca `Parse`, fără excepție), `TryParse` pentru forma strictă a unei valori primite (semn, cifre, punct) și `TryParse` cu zecimale și limită pentru valoarea unei coloane (`Money` în Finanțe și `Quantity` în Stocuri deleagă la el). Rămân scrise local numai citirile cu altă semantică: fără semn, cu virgula acceptată, cu cultura `ro-RO` sau din fișiere externe. Serializarea numerelor e strictă (`JsonNumberHandling.Strict`), ca un număr trimis ca text greșit să fie refuzat cu 400, nu ghicit.
- Motiv: Un număr JSON trece în browser printr-un tip binar și poate pierde zecimale.
- Sursă: DECIZIE-PROPRIE: regulă validată de Aurelian pe 15.12.2026 (DR5, DR8); ajutorul comun `TextDecimal` și forma `TryParseNumber` cerute de Aurelian pe 22.12.2026
- Corect: `"netAmount": "1234.56"`; `TextDecimal.Parse(row.Amount)`; `Money.TryParse(command.Amount, out var amount)`
- Greșit: `"netAmount": 1234.56`; `decimal.Parse(row.Amount, CultureInfo.InvariantCulture)` scris în fiecare clasă
- Verificare: `DecimalText` din `Erp.Core.Api` (convertorul JSON și regula din schema OpenAPI, pentru orice tip `Erp.*`); `TextDecimalTests` (Nucleu) pentru ajutorul comun, folosirea lui manual la revizuire; în interfață `npm run check:decimal`

## UI-05 — Sume, prețuri, cantități: nu se calculează în JavaScript cu `number`
- Nivel: O
- Detalii: Sume, prețuri, cantități: nu se calculează în JavaScript cu `number`. Totalurile afișate în timpul editării vin de la server (endpoint de calcul) sau dintr-o bibliotecă zecimală (`decimal.js`) cu aceleași reguli de rotunjire; valoarea salvată e mereu cea calculată de server. Valorile circulă în JSON ca string.
- Motiv: `number` e binar (`0.1 + 0.2` nu dă `0.3`), deci totalul afișat ar putea diferi de cel salvat.
- Sursă: DECIZIE-PROPRIE: documentul inițial (14.11.2026); verificarea automată din 15.12.2026 (R15 din planul revizuirii)
- Corect: `sumAmounts(lines.map(l => l.netAmount))`; totalul venit de la server
- Greșit: `line.netAmount + line.vatAmount` între două texte; `a.price > b.price`
- Verificare: `npm run check:decimal` în `ci-web.yml` și hook-ul pre-commit (adunare, comparație, egalitate și test de adevăr între două texte zecimale)
