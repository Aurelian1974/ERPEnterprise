# Bune practici · Timp, limbă și comparații de text (`NET-, UI-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: date și ore, texte pentru utilizator, comparații de coduri, în C# și în interfață.
- Reguli legate: tipurile de dată din bază (`SQL-08`), codurile și căutarea fără majuscule (`SQL-24`, `SQL-25`), formatul românesc din interfață (`UI-06`).

Fișier în lucru: are regulile mutate din SQL, backend și interfață (T3, T5, T6); trimiterile la specificații și regulile candidate vin la T7 ([plan](../PLAN-STANDARDE.md)). Specificațiile rămân sursa pentru domeniu (decizia DS3).

## NET-15 — Timpul vine din `TimeProvider` injectat; momentele în UTC, zilele ca `DateOnly`
- Nivel: O
- Detalii: Timpul vine din `TimeProvider` injectat, niciodată din `DateTime.Now`, `UtcNow` sau `Today` (nici din `DateTimeOffset.Now`, `UtcNow`). Momentele în UTC (`DateTime` cu `Kind.Utc` sau `DateTimeOffset`), zilele ca `DateOnly`. Duratele se măsoară cu `Stopwatch`. Testele pot citi ceasul direct.
- Motiv: Codul care citește ceasul direct nu se poate testa, iar ora locală a serverului nu e ora utilizatorului.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Corect: `clock.GetUtcNow()` pe un `TimeProvider` injectat, `DateOnly DocumentDate`
- Greșit: `DateTime.Now`, `DateTime.Today` pentru data documentului
- Verificare: automată la compilare: analizorul de API-uri interzise (`RS0030`, lista din `build/BannedSymbols.txt`), în toate proiectele în afara celor de teste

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
