# Bune practici · SQL Server: migrații DbUp și versionarea bazei (`MIG-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: orice script nou sau modificat din `Database/Migrations`, `Database/Programmability` sau `Database/Seed`.
- Versiune țintă: SQL Server 2022+
- Reguli legate: [denumiri](Naming.md), [proceduri](StoredProcedures.md), testul de actualizare (`TST-03`, [anexa de rulare](../00_Proces/Verificari_Rulare.md), secțiunea 3.4).

Trimiteri scurte: „02.01” = [Nucleu](../../02-module-principale/01-nucleu/NUCLEU.md); „07” = [Stack tehnologic](../../07-stack-tehnologic/STACK_TEHNOLOGIC.md); „08” = [Instalare și actualizare](../../08-instalare-actualizare/INSTALARE_ACTUALIZARE.md). Regulile au fost mutate pe 15.12.2026 din `SQL_MIGRATII.md`, cu textul neschimbat în „Detalii”; sursele din bibliografie au fost adăugate la pasul T4, unde confirmă regula ([raport](../RAPORT-BIBLIOGRAFIE-SQL.md)).

## MIG-01 — Orice modificare de schemă e un script DbUp în proiectul care deține schema, numit `<AAAA.LL.NNN>_<Descriere>.sql`
- Nivel: O
- Detalii: Toate modificările de schemă sunt scripturi DbUp în proiectul care deține schema: `<proiect>/Database/Migrations/<AAAA.LL.NNN>_<Descriere>.sql` (de exemplu `src/Modules/Core/Erp.Core.Infrastructure/Database/Migrations/2026.11.010_Create_Partner.sql`; pentru `ids`, `src/Auth/Erp.Auth/Database/Migrations`). Kitul le rulează în ordinea prefixului `AAAA.LL.NNN`, iar la prefix egal în ordinea fixă a modulelor; două fișiere cu același prefix în același modul opresc build-ul kitului (08, 5.9).
- Motiv: Ordinea de rulare la client vine din numele fișierului, deci numele trebuie să fie unic și ordonabil.
- Sursă: DECIZIE-PROPRIE: documentul inițial (14.11.2026), precizat la revizuirea din 03.12.2026
- Corect: `src/Modules/Core/Erp.Core.Infrastructure/Database/Migrations/2026.11.010_Create_Partner.sql`
- Greșit: `AddPartner.sql`; două scripturi cu același prefix în același modul
- Verificare: `build/check-sql-scripts.ps1`, din hook-ul pre-commit și din build-ul kitului

## MIG-02 — Un script deja livrat la un client nu se modifică niciodată
- Nivel: O
- Detalii: Un script deja livrat la un client nu se modifică niciodată. O corectură e un script nou. Până la primul tag de versiune, o migrare încă nelivrată se poate corecta: baza de dezvoltare se reconstruiește singură (07, „Mediul de dezvoltare”), iar verificarea din build (08, 5.9) o blochează după tag.
- Motiv: DbUp nu îl mai rulează la clienții care îl au, deci bazele lor ar ajunge diferite de o instalare nouă.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: `build/check-sql-scripts.ps1`, din hook-ul pre-commit și din build-ul kitului (compară cu ultima versiune livrată)

## MIG-03 — Migrațiile merg doar înainte
- Nivel: O
- Detalii: Migrațiile merg doar înainte. Pentru fiecare livrare există un backup automat înainte de actualizare (08), nu scripturi de întoarcere.
- Motiv: Un script de întoarcere netestat e mai riscant decât restaurarea backup-ului făcut automat înaintea actualizării.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: manual la revizuire

## MIG-04 — Obiectele programabile stau în fișiere separate, cu `CREATE OR ALTER`, un singur fișier per obiect
- Nivel: O
- Detalii: Obiectele programabile stau în fișiere separate, rulate la fiecare actualizare cu `CREATE OR ALTER`, în `<proiect>/Database/Programmability/{Procedures,Functions,Views}/<schemă>.<Obiect>.sql`; tabelele, tipurile tabelă și transformările de date, în scripturi de migrare rulate o singură dată (datele livrate: `MIG-06`). Un singur fișier per obiect, fără numere de versiune în nume: versiunea e automată (numărul de commituri care au schimbat fișierul) și se vede în `core.v_ScriptVersionCurrent` (08, 5.9). Ordinea de rulare e: modulul, apoi funcțiile, vederile și procedurile, apoi numele; o funcție nu folosește o vedere din `Programmability`, iar o vedere care folosește altă vedere a aceleiași scheme se bazează pe ordinea numelor sau conține logica ei (de exemplu lanțul din `core.v_ItemVariantEffective`).
- Motiv: Procedura se vede întreagă într-un singur fișier, cu istoricul ei în Git, nu împrăștiată prin migrații.
- Sursă: DBUP
- Corect: `Database/Programmability/Procedures/sales.usp_Invoice_Validate.sql`, începând cu `CREATE OR ALTER PROCEDURE`
- Greșit: `sales.usp_Invoice_Validate_v2.sql`; o procedură creată într-un script de migrare
- Verificare: `build/check-sql-scripts.ps1`, din hook-ul pre-commit și din build-ul kitului (cere `CREATE OR ALTER`); ordinea de rulare e verificată de construirea bazei la integrarea SQL

## MIG-05 — Modificările pe tabele mari sunt compatibile în urmă
- Nivel: O
- Detalii: Modificările pe tabele mari sunt compatibile în urmă: coloană nouă nullable sau cu valoare implicită, apoi completare în loturi, apoi `NOT NULL` într-o versiune ulterioară. Fără redenumiri de coloane folosite; se adaugă coloana nouă și se retrage cea veche.
- Motiv: Actualizarea nu trebuie să blocheze tabele mari și nici să rupă codul sau datele care folosesc încă forma veche.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: manual la revizuire

## MIG-06 — Datele livrate cu produsul stau în `Seed`, rulează la fiecare actualizare și se încarcă idempotent
- Nivel: O
- Detalii: Datele livrate cu produsul (cote TVA, UM, țări, județe, permisiuni) stau în `<proiect>/Database/Seed/`, rulează la fiecare actualizare și se încarcă idempotent cu `MERGE` pe cheia naturală (`Code`), ca rularea repetată să nu dubleze nimic și să nu șteargă rândurile create de client (08, 5.9).
- Motiv: Rularea repetată nu trebuie să dubleze nimic și nici să șteargă rândurile create de client.
- Sursă: DECIZIE-PROPRIE: documentul inițial (14.11.2026), precizat la revizuirea din 03.12.2026
- Verificare: manual la revizuire

## MIG-07 — Fiecare migrare rulează la integrarea SQL pe o bază goală și pe baza din kitul versiunii anterioare
- Nivel: O
- Detalii: Fiecare migrare rulează la integrarea SQL (`GIT-04`) pe o bază goală și pe baza instalată din kitul versiunii anterioare, cu datele ei demonstrative (testul de actualizare `ReleasedKitUpgradeIntegrationTests`, `TST-03`), care trebuie să ajungă la aceeași schemă ca o instalare nouă.
- Motiv: O migrare care merge numai pe bază goală strică actualizarea clienților existenți.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: `ReleasedKitUpgradeIntegrationTests` și construirea bazei-șablon, la integrarea SQL (`GIT-04`)

## MIG-08 — Migrațiile rulează cu tranzacție pe script
- Nivel: O
- Detalii: DbUp e configurat cu `WithTransactionPerScript()` (`MigrationRunner`); strategia nu se schimbă. Un script care nu poate rula în tranzacție e o excepție scrisă în documentul modulului.
- Motiv: Implicit, DbUp nu folosește nicio tranzacție: un script picat la jumătate ar lăsa baza între două versiuni, iar actualizarea nu s-ar putea relua.
- Sursă: DBUP
- Verificare: manual la revizuire, la orice schimbare în `MigrationRunner`
