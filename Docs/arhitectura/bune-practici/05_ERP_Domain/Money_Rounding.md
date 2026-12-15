# Bune practici · Bani, cantități și rotunjiri (`SP-, NET-, UI-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: orice calcul sau transport de sume, prețuri, cantități, cursuri sau TVA, în SQL, C#, API și interfață.
- Reguli legate: tipurile din bază (`SQL-07`), perechea din interfață (`UI-05`), principiul P7 și `IPrecisionService`.

Fișier în lucru: are regulile mutate din SQL (T3) și din backend (T5); cele din interfață vin la T6, iar trimiterile la specificații și regulile candidate la T7 ([plan](../PLAN-STANDARDE.md)). Specificațiile rămân sursa pentru domeniu (decizia DS3).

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
- Detalii: Bani, prețuri, cantități, cursuri: doar `decimal`. Rotunjirea doar prin `IPrecisionService` (P7); niciun `Math.Round` împrăștiat prin cod.
- Motiv: `double` nu reprezintă exact zecimalele, iar rotunjirile făcute în locuri diferite dau totaluri care nu se potrivesc.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Corect: `precisionService.RoundAmount(value, precision)` (`IPrecisionService`)
- Greșit: `double price`; `Math.Round(value, 2)` în handler
- Verificare: manual la revizuire

## NET-25 — Sumele, prețurile, cantitățile și cursurile circulă în API ca text zecimal, nu ca număr JSON
- Nivel: O
- Detalii: Sumele, prețurile, cantitățile și cursurile circulă în contractele API, în cereri și în răspunsuri, ca text zecimal cu punct, nu ca număr JSON (perechea lui `UI-05`); în cod sunt `decimal` (`NET-14`), convertite cu cultura invariantă. Serializarea numerelor e strictă (`JsonNumberHandling.Strict`), ca un număr trimis ca text greșit să fie refuzat cu 400, nu ghicit.
- Motiv: Un număr JSON trece în browser printr-un tip binar și poate pierde zecimale.
- Sursă: DECIZIE-PROPRIE: regulă validată de Aurelian pe 15.12.2026 (DR5, DR8)
- Corect: `"netAmount": "1234.56"`
- Greșit: `"netAmount": 1234.56`
- Verificare: `DecimalText` din `Erp.Core.Api` (convertorul JSON și regula din schema OpenAPI, pentru orice tip `Erp.*`); în interfață `npm run check:decimal`
