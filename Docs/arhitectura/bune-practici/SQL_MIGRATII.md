# Bune practici · Migrații DbUp și versionarea bazei (`MIG-`)

Parte din [Bune practici](BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo. Se citește la orice script nou sau modificat din `Database/Migrations` sau `Database/Programmability`. Reguli legate: [schema](SQL_SCHEMA.md) (`SQL-`), [proceduri](SQL_PROCEDURI.md) (`SP-`).

Trimiteri scurte: „07” = [Stack tehnologic](../07-stack-tehnologic/STACK_TEHNOLOGIC.md); „08” = [Instalare și actualizare](../08-instalare-actualizare/INSTALARE_ACTUALIZARE.md).

| ID | Nivel | Regulă |
| --- | --- | --- |
| `MIG-01` | O | Toate modificările de schemă sunt scripturi DbUp în proiectul care deține schema: `<proiect>/Database/Migrations/<AAAA.LL.NNN>_<Descriere>.sql` (de exemplu `src/Modules/Core/Erp.Core.Infrastructure/Database/Migrations/2026.11.010_Create_Partner.sql`; pentru `ids`, `src/Auth/Erp.Auth/Database/Migrations`). Kitul le rulează în ordinea prefixului `AAAA.LL.NNN`, iar la prefix egal în ordinea fixă a modulelor; două fișiere cu același prefix în același modul opresc build-ul kitului (08, 5.9). |
| `MIG-02` | O | Un script deja livrat la un client nu se modifică niciodată. O corectură e un script nou. Până la primul tag de versiune, o migrare încă nelivrată se poate corecta: baza de dezvoltare se reconstruiește singură (07, „Mediul de dezvoltare”), iar verificarea din build (08, 5.9) o blochează după tag. |
| `MIG-03` | O | Migrațiile merg doar înainte. Pentru fiecare livrare există un backup automat înainte de actualizare (08), nu scripturi de întoarcere. |
| `MIG-04` | O | Obiectele programabile stau în fișiere separate, rulate la fiecare actualizare cu `CREATE OR ALTER`, în `<proiect>/Database/Programmability/{Procedures,Functions,Views}/<schemă>.<Obiect>.sql`; tabelele, tipurile tabelă și transformările de date, în scripturi de migrare rulate o singură dată (datele livrate: `MIG-06`). Un singur fișier per obiect, fără numere de versiune în nume: versiunea e automată (numărul de commituri care au schimbat fișierul) și se vede în `core.v_ScriptVersionCurrent` (08, 5.9). |
| `MIG-05` | O | Modificările pe tabele mari sunt compatibile în urmă: coloană nouă nullable sau cu valoare implicită, apoi completare în loturi, apoi `NOT NULL` într-o versiune ulterioară. Fără redenumiri de coloane folosite; se adaugă coloana nouă și se retrage cea veche. |
| `MIG-06` | O | Datele livrate cu produsul (cote TVA, UM, țări, județe, permisiuni) stau în `<proiect>/Database/Seed/`, rulează la fiecare actualizare și se încarcă idempotent cu `MERGE` pe cheia naturală (`Code`), ca rularea repetată să nu dubleze nimic și să nu șteargă rândurile create de client (08, 5.9). |
| `MIG-07` | O | Fiecare migrare rulează în CI pe o bază goală și pe o copie cu date din versiunea anterioară (test de actualizare). |
