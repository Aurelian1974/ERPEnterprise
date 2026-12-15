# Bune practici · Timp, limbă și comparații de text (`NET-, UI-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: date și ore, texte pentru utilizator, comparații de coduri, în C# și în interfață.
- Reguli legate: tipurile de dată din bază (`SQL-08`), codurile și căutarea fără majuscule (`SQL-24`, `SQL-25`), formatul românesc din interfață (`UI-06`).

Fișier în lucru: are regulile mutate din SQL (T3) și din backend (T5); cele din interfață vin la T6, iar trimiterile la specificații și regulile candidate la T7 ([plan](../PLAN-STANDARDE.md)). Specificațiile rămân sursa pentru domeniu (decizia DS3).

## NET-15 — Timpul vine din `TimeProvider` injectat; momentele în UTC, zilele ca `DateOnly`
- Nivel: O
- Detalii: Timpul vine din `TimeProvider` injectat, niciodată din `DateTime.Now`. Momentele în UTC (`DateTime` cu `Kind.Utc` sau `DateTimeOffset`), zilele ca `DateOnly`.
- Motiv: Codul care citește ceasul direct nu se poate testa, iar ora locală a serverului nu e ora utilizatorului.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Corect: `clock.GetUtcNow()` pe un `TimeProvider` injectat, `DateOnly DocumentDate`
- Greșit: `DateTime.Now`, `DateTime.Today` pentru data documentului
- Verificare: manual la revizuire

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
