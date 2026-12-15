# Bune practici · Bani, cantități și rotunjiri (`SP-, NET-, UI-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: orice calcul cu sume, prețuri, cantități, cursuri sau TVA, în SQL, C# și interfață.
- Reguli legate: tipurile din bază (`SQL-07`), principiul P7 și `IPrecisionService`.

Fișier în lucru: are deocamdată numai regula mutată din SQL la pasul T3; regulile din backend și interfață vin la T5–T6, iar trimiterile la specificații și regulile candidate la T7 ([plan](../PLAN-STANDARDE.md)). Specificațiile rămân sursa pentru domeniu (decizia DS3).

## SP-13 — Calculele fiscale și contabile se fac într-un singur loc: în C#, cu `IPrecisionService`
- Nivel: O
- Detalii: Calculele fiscale și contabile (TVA, rotunjiri, totaluri) se fac într-un singur loc: în C#, în handler, cu `IPrecisionService`. Procedura stochează și verifică (de exemplu `CHECK` că totalul = suma liniilor), nu recalculează cu alte reguli.
- Motiv: Două locuri care rotunjesc după reguli diferite dau totaluri care nu se mai potrivesc între ele.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Corect: `CHECK` sau verificare în procedură că totalul e suma liniilor
- Greșit: `ROUND(@Net * @VatRate, 2)` în procedură
- Verificare: manual la revizuire
