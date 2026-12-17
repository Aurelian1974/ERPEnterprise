# Bune practici · Timp, limbă și comparații de text (`NET-, UI-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: date și ore, texte pentru utilizator, comparații de coduri, în C# și în interfață.
- Reguli legate: tipurile de dată din bază (`SQL-08`), codurile și căutarea fără majuscule (`SQL-24`, `SQL-25`), formatul românesc din interfață (`UI-06`).

Trimiteri (decizia DS3: specificațiile rămân sursa pentru domeniu): glosarul termenilor în [01 Scop și principii](../../01-scop-si-principii/SCOP_SI_PRINCIPII.md); regulile interfeței în [Nucleu](../../02-module-principale/01-nucleu/NUCLEU.md), secțiunea 11.

## NET-15 — Timpul vine din `TimeProvider` injectat; momentele în UTC, zilele ca `DateOnly`
- Nivel: O
- Detalii: Timpul vine din `TimeProvider` injectat, niciodată din `DateTime.Now`, `UtcNow` sau `Today` (nici din `DateTimeOffset.Now`, `UtcNow`). Momentele în UTC (`DateTime` cu `Kind.Utc` sau `DateTimeOffset`), zilele ca `DateOnly`. Duratele se măsoară cu `Stopwatch`. Testele pot citi ceasul direct.
- Motiv: Codul care citește ceasul direct nu se poate testa, iar ora locală a serverului nu e ora utilizatorului.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Corect: `clock.GetUtcNow()` pe un `TimeProvider` injectat, `DateOnly DocumentDate`
- Greșit: `DateTime.Now`, `DateTime.Today` pentru data documentului
- Verificare: automată la compilare: analizorul de API-uri interzise (`RS0030`, lista din `build/BannedSymbols.txt`), în toate proiectele în afara celor de teste

## NET-29 — Ziua de lucru („azi”) vine dintr-un singur ajutor comun, în fusul `Europe/Bucharest`
- Nivel: O
- Detalii: Data implicită a unui document, termenele și comparațiile cu „azi” folosesc ziua României, luată din ajutorul comun `RomaniaTime` (`Erp.Core.Contracts`) peste `TimeProvider`. Nu se ia din data UTC și nici din ora locală a serverului. Fusul orar nu se caută în alt loc. Momentele rămân în UTC (`NET-15`). În SQL, o procedură poate calcula singură „azi”, dar numai ca zi a României: `CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'GTB Standard Time' AS date)`, cu același nume de fus peste tot. Excepție: licența compară cu data locală a calculatorului, în toate cele patru locuri care o citesc, ca să dea același răspuns despre expirare: `LicenseReader` (`Erp.Licensing`, comun cu installer-ul și cu generatorul, fără acces la Nucleu), `LicenseInfo` și `LicenseRefresher` din Nucleu și `GeneratorViewModel` din generatorul de licențe.
- Motiv: Între miezul nopții și ora 02:00 sau 03:00, ora României, data UTC e încă ziua de ieri, iar ora serverului depinde de cum e configurat.
- Sursă: DECIZIE-PROPRIE: decizia lui Aurelian din 15.12.2026 (DS25), după candidata K1 din raportul pasului T7; calculul în SQL și întinderea excepției de licență, acceptate de Aurelian la 17.12.2026 (pasul G51)
- Corect: `RomaniaTime.Today(time)`, `RomaniaTime.Zone`; în SQL, `CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'GTB Standard Time' AS date)`
- Greșit: `DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime)` pentru data unui document; o copie privată a `TimeZoneInfo`; în SQL, `CAST(SYSUTCDATETIME() AS date)` sau `GETDATE()` ca zi
- Verificare: automată la compilare pentru fus: analizorul de API-uri interzise (`RS0030`) refuză `TimeZoneInfo.FindSystemTimeZoneById` în afara lui `RomaniaTime`. Automată la testele de arhitectură pentru zi: `TodaySourceTests` refuză ziua scoasă direct din ceasul UTC sau al serverului, în C# și în obiectele SQL din `Programmability`, precum și fusul `E. Europe Standard Time` în SQL. Rămân la revizuire: ziua scoasă printr-o variabilă intermediară, `.Year` și `ToString("yyyy-MM-dd")` pe ceas, conversia implicită (`DECLARE @d date = SYSUTCDATETIME()`), `DATEADD` peste ceas și SQL-ul scris în fișierele `.cs`

## NET-19 — Cod și identificatori în engleză; termenii fiscali românești păstrează numele din glosar; mesajele pentru utilizator în română, în resurse
- Nivel: R
- Detalii: Cod și identificatori în engleză; termenii fiscali românești fără echivalent păstrează numele românesc din glosarul din 01 (`Saft`, `Revisal`, `D394`). Mesajele pentru utilizator în română, în fișiere de resurse.
- Motiv: Un termen fiscal tradus forțat nu mai poate fi regăsit în legislație și în documentele ANAF.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: manual la revizuire

## NET-21 — Comparațiile de text urmează regulile bazei: `Ordinal` pentru codurile tehnice, `OrdinalIgnoreCase` pentru codurile de utilizator normalizate
- Nivel: O
- Detalii: Comparațiile de text în C# urmează regulile bazei (`SQL-24`): codurile tehnice (permisiuni, roluri, chei de setări) cu `StringComparer.Ordinal`; codurile introduse de utilizatori după normalizare, cu `StringComparer.OrdinalIgnoreCase`. Niciodată comparații dependente de cultura curentă pentru coduri.
- Motiv: O comparație după cultura curentă dă alt rezultat decât baza și se poate schimba de la un server la altul.
- Sursă: DECIZIE-PROPRIE: decizia lui Aurelian din 14.11.2026 (baza case sensitive)
- Corect: `StringComparer.Ordinal` pentru permisiuni; `StringComparer.OrdinalIgnoreCase` pentru codul de partener
- Greșit: `string.Compare(a, b, true)`, `ToUpper()` fără cultură
- Verificare: manual la revizuire

## UI-06 — Format românesc la afișare; toate textele prin fișierul de traduceri
- Nivel: O
- Detalii: Format românesc la afișare: `1.234,567890` (zecimale după politica de precizie), date `zz.ll.aaaa`, fus orar Europe/Bucharest. Toate textele prin fișierul de traduceri (`src/i18n/ro.ts`, română implicit), nu scrise direct în componente.
- Motiv: Utilizatorul citește sumele și datele în forma românească, iar textele strânse într-un loc pot fi corectate și traduse.
- Sursă: DECIZIE-PROPRIE: documentul inițial (14.11.2026), precizat la revizuirea din 03.12.2026
- Corect: `1.234,567890`, `15.12.2026`; text luat din `src/i18n/ro.ts`
- Greșit: `1,234.56`, `2026-12-15` pe ecran; text scris direct în componentă
- Verificare: manual la revizuire
