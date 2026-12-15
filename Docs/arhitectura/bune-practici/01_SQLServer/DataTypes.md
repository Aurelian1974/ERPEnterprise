# Bune practici · SQL Server: tipuri de date (`SQL-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: coloane noi sau modificate, parametri de proceduri, tipuri tabelă.
- Versiune țintă: SQL Server 2022+
- Reguli legate: [denumiri](Naming.md) (`SQL-06`), [bani și rotunjiri](../05_ERP_Domain/Money_Rounding.md) (`SP-13`), concurența la editare (`SP-18`).

Trimiteri scurte: „02.01” = [Nucleu](../../02-module-principale/01-nucleu/NUCLEU.md); „07” = [Stack tehnologic](../../07-stack-tehnologic/STACK_TEHNOLOGIC.md); „08” = [Instalare și actualizare](../../08-instalare-actualizare/INSTALARE_ACTUALIZARE.md). Regulile au fost mutate pe 15.12.2026 din `SQL_SCHEMA.md`, cu textul neschimbat în „Detalii”; sursele din bibliografie au fost adăugate la pasul T4, unde confirmă regula ([raport](../RAPORT-BIBLIOGRAFIE-SQL.md)).

## SQL-07 — Prețuri, cantități și cursuri `decimal(19,6)`; valori și TVA `decimal(19,2)`; niciodată `float`, `real` sau `money`
- Nivel: O
- Detalii: **Prețuri și cantități:** `decimal(19,6)`; afișarea și rotunjirea se fac după politica de precizie (P7, `IPrecisionService`). **Valori și TVA:** `decimal(19,2)` în moneda documentului și în RON. **Cursuri:** `decimal(19,6)`. Niciodată `float`, `real` sau `money`.
- Motiv: Tipurile binare și `money` pierd precizie la calcule, iar o diferență de un ban într-un document fiscal nu se mai poate explica.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Corect: `UnitPrice decimal(19,6)`, `VatAmount decimal(19,2)`
- Greșit: `UnitPrice float`, `Amount money`
- Verificare: manual la revizuire

## SQL-08 — Ziua fără oră e `date`; momentul e `datetime2(3)` în UTC, cu sufixul `At`
- Nivel: O
- Detalii: **Zi fără oră** (dată document, dată contabilă, scadență): `date`. **Moment** (creare, validare, sincronizare): `datetime2(3)` în UTC, cu sufixul `At`. Niciodată `datetime` sau `smalldatetime`. Ora locală se calculează doar la afișare (Europe/Bucharest).
- Motiv: Ora locală păstrată în bază dă zile greșite în jurul miezului nopții și la schimbarea orei.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Corect: `DocumentDate date`, `CreatedAt datetime2(3)` completat cu `SYSUTCDATETIME()`
- Greșit: `DocumentDate datetime`, `CreatedAt` completat cu `GETDATE()`
- Verificare: manual la revizuire

## SQL-09 — Text `nvarchar(n)` cu lungime realistă; `nvarchar(max)` numai pentru conținut lung
- Nivel: O
- Detalii: Text: `nvarchar(n)` cu lungime realistă (cod 20–50, denumire 200–250, adresă 500). `nvarchar(max)` doar pentru conținut lung (note, XML, JSON). `varchar`/`char` doar pentru coduri ASCII fixe (`char(3)` monedă, `char(2)` țară).
- Motiv: Lungimea e o regulă de integritate, iar o coloană `max` nu poate fi cheie de index.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Corect: `Code nvarchar(50)`, `Name nvarchar(250)`, `CurrencyCode char(3)`
- Greșit: `Name nvarchar(max)`, `Code varchar(50)` pentru un cod introdus de utilizator
- Verificare: manual la revizuire

## SQL-10 — Enumerările sunt `tinyint` sau `smallint` cu `CHECK` și enum C# cu aceleași valori explicite, niciodată renumerotate
- Nivel: O
- Detalii: Enumerări: `tinyint` sau `smallint` cu `CHECK` pe valorile permise și enum C# cu aceleași valori explicite; nu se renumerotează niciodată. Pentru liste pe care clientul le extinde: tabelă nomenclator, nu enum.
- Motiv: Valoarea din bază și cea din cod trebuie să însemne același lucru și peste ani, în date deja salvate.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Corect: `Status tinyint NOT NULL CONSTRAINT CK_<Tabel>_Status CHECK (Status IN (1, 2, 3))`
- Greșit: `Status nvarchar(20)`; un enum C# fără valori explicite
- Verificare: manual la revizuire

## SQL-11 — Boolean `bit NOT NULL` cu valoare implicită; `RowVersion rowversion` pe orice tabelă editabilă din interfață
- Nivel: O
- Detalii: Boolean: `bit NOT NULL` cu valoare implicită. Concurență optimistă: coloană `RowVersion rowversion` pe orice tabelă editabilă din interfață (verificarea: `SP-18`).
- Motiv: Un `bit` care admite `NULL` are trei stări, iar fără `RowVersion` două salvări simultane se suprascriu fără ca cineva să afle.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: manual la revizuire; refuzul la versiune schimbată e acoperit de testele de integrare ale procedurilor de salvare (`SP-18`, `TST-03`)

## SQL-12 — JSON în `nvarchar(max)` cu `CHECK (ISJSON(...) = 1)`, numai pentru date fără căutări frecvente
- Nivel: R
- Detalii: JSON în `nvarchar(max)` cu `CHECK (ISJSON(...) = 1)`, doar pentru date fără căutări frecvente (scope de drepturi, setări, atribute libere). Ce se filtrează sau se agregă stă în coloane.
- Motiv: Ce stă în JSON nu se poate filtra și agrega eficient.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: manual la revizuire
