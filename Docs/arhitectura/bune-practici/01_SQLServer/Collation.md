# Bune practici · SQL Server: collation și majuscule (`SQL-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: orice SQL cu text: tabele temporare, coduri introduse de utilizatori, căutări după denumire, comparații.
- Versiune țintă: SQL Server 2022+
- Reguli legate: [denumiri](Naming.md) (`SQL-22`, scrierea exactă a identificatorilor), comparațiile din C# (`NET-21`), condițiile SARGable (`SP-09`).

Trimiteri scurte: „02.01” = [Nucleu](../../02-module-principale/01-nucleu/NUCLEU.md); „07” = [Stack tehnologic](../../07-stack-tehnologic/STACK_TEHNOLOGIC.md); „08” = [Instalare și actualizare](../../08-instalare-actualizare/INSTALARE_ACTUALIZARE.md). Regulile au fost mutate pe 15.12.2026 din `SQL_SCHEMA.md`, cu textul neschimbat în „Detalii”; sursele din bibliografie au fost adăugate la pasul T4, unde confirmă regula ([raport](../RAPORT-BIBLIOGRAFIE-SQL.md)).

Decizia lui Aurelian (14.11.2026): baza de date a clientului este **case sensitive**. Installer-ul o creează cu collation-ul de mai jos (08, secțiunea 9).

## SQL-21 — Baza are collation `Latin1_General_100_CS_AS_SC_UTF8`, setat la creare și neschimbat după
- Nivel: O
- Detalii: Baza are collation **`Latin1_General_100_CS_AS_SC_UTF8`** (case și accent sensitive, UTF-8 pentru `varchar`; ales de Aurelian 14.11.2026), setat la `CREATE DATABASE` de installer și verificat la fiecare actualizare. Nu se schimbă niciodată după creare. Coloanele nu primesc alt `COLLATE`, cu excepția coloanelor calculate de căutare (`SQL-25`).
- Motiv: Schimbarea collation-ului după creare cere reconstruirea fiecărei coloane de text și a fiecărui index pe ea.
- Sursă: DECIZIE-PROPRIE: decizia lui Aurelian din 14.11.2026 (baza case sensitive)
- Verificare: installer-ul îl setează la `CREATE DATABASE` și îl verifică la fiecare actualizare (08, secțiunea 9)

## SQL-23 — În tabelele temporare, coloanele text se declară `COLLATE DATABASE_DEFAULT`
- Nivel: O
- Detalii: În tabelele temporare (`#t`) coloanele text se declară `COLLATE DATABASE_DEFAULT`: `tempdb` are collation-ul serverului (case sensitive, dar diferit de al bazei, de exemplu `SQL_Latin1_General_CP1_CS_AS`; serverele case insensitive sunt refuzate de installer, 08 D33), iar fără clauză join-urile cu tabelele ERP dau „Cannot resolve the collation conflict”. Se preferă parametrii tabelă (`SP-07`) și variabilele tabelă, care iau collation-ul bazei.
- Motiv: `tempdb` are collation-ul serverului, iar fără clauză join-urile cu tabelele ERP dau „Cannot resolve the collation conflict”.
- Sursă: DECIZIE-PROPRIE: decizia lui Aurelian din 14.11.2026 (baza case sensitive)
- Corect: `CREATE TABLE #Codes (Code nvarchar(50) COLLATE DATABASE_DEFAULT NOT NULL)`
- Greșit: `CREATE TABLE #Codes (Code nvarchar(50) NOT NULL)`
- Verificare: integrarea SQL pe un server cu alt collation decât baza (`TST-09`)

## SQL-24 — Codurile introduse de utilizatori sunt unice fără diferență de majuscule, prin `CodeKey`
- Nivel: O
- Detalii: Codurile introduse de utilizatori (partener, articol, gestiune, dimensiune, serie) sunt unice **fără diferență de majuscule**: coloană calculată persistată `CodeKey AS UPPER(Code) PERSISTED` cu index unic `UX_<Tabel>_CodeKey` (în locul UQ pe `Code`); valoarea afișată rămâne cum a scris-o utilizatorul. Numele de utilizator se salvează doar cu litere mici (`CHECK (UserName = LOWER(UserName))`); autentificarea caută după forma normalizată. CUI, IBAN, coduri ISO se normalizează la salvare (majuscule, fără spații). Codurile tehnice livrate (permisiuni, roluri, chei de setări) se compară exact. În C#: `NET-21`.
- Motiv: Pe o bază case sensitive, `ABC` și `abc` ar fi două coduri diferite, ceea ce utilizatorul nu așteaptă.
- Sursă: DECIZIE-PROPRIE: decizia lui Aurelian din 14.11.2026 (baza case sensitive)
- Corect: `CodeKey AS UPPER(Code) PERSISTED` cu `UX_Partner_CodeKey`
- Greșit: `CONSTRAINT UQ_Partner_Code UNIQUE (Code)`
- Verificare: manual la revizuire

## SQL-25 — Căutarea după denumire nu ține cont de majuscule și diacritice și rămâne SARGable, prin `NameSearch`
- Nivel: O
- Detalii: Căutarea după denumire din ecrane nu ține cont de majuscule și diacritice și rămâne SARGable: coloană calculată persistată `NameSearch AS (Name COLLATE Latin1_General_100_CI_AI_SC_UTF8) PERSISTED`, cu index (`INCLUDE` coloanele listei), folosită ca `WHERE NameSearch LIKE @Term + N'%'`. Fără `UPPER()`/`LOWER()` sau `COLLATE` pe coloană în `WHERE` (`SP-09`).
- Motiv: Utilizatorul scrie „stefan” și așteaptă „Ștefan”, iar o funcție pe coloană în `WHERE` ar parcurge toată tabela.
- Sursă: DECIZIE-PROPRIE: decizia lui Aurelian din 14.11.2026 (baza case sensitive)
- Corect: `WHERE NameSearch LIKE @Term + N'%'`
- Greșit: `WHERE UPPER(Name) LIKE UPPER(@Term) + N'%'`, `WHERE Name COLLATE … LIKE …`
- Verificare: manual la revizuire
