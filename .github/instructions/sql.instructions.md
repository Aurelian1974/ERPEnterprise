---
description: 'Reguli SQL Server case sensitive, proceduri stocate si migratii DbUp.'
applyTo: '**/*.sql,**/*.Infrastructure/**/*.cs'
---
# SQL si DbUp

Surse (citeste numai fisierul atins, inclusiv nivelul O/R), in [01_SQLServer](../../Docs/arhitectura/bune-practici/01_SQLServer/DatabaseDesign.md): `Naming`, `DataTypes`, `DatabaseDesign`, `IndexingStandard`, `Collation` (`SQL-*`); `StoredProcedures`, `TSQLCoding`, `Transactions_ErrorHandling` (cu plajele de erori), `Security` (`SP-*`); `Migrations` (`MIG-*`). O regula se gaseste cautand `## <ID>`.

- Schema modulului obligatorie; nimic propriu in `dbo`. Tabele singular/PascalCase, coloane PascalCase, PK `Id`, FK `<Entitate>Id`; constrangeri/indecsi numiti explicit.
- Preturi/cantitati/cursuri `decimal(19,6)`, valori/TVA `decimal(19,2)`; zile `date`, momente `datetime2(3)` UTC; „azi” = `CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'GTB Standard Time' AS date)` (`NET-29`). Audit si `RowVersion` pe tabelele aplicabile.
- Index pe fiecare coloana filtrata de proceduri, inclusiv coloanele de rol si cele spre `core`, cu `CompanyId` in fata (`SQL-16`); procedurile pe tabele pe firma filtreaza dupa `@CompanyId`, iar fiecare alt identificator primit (parametru, JSON, TVP) se verifica separat pe firma (`SP-25`).
- Mutarile masive exclud conflictele indecsilor unici; CTE-urile recursive au garda; rapoartele citesc inregistrarea efectiva (`SP-22`-`SP-24`); cifrele de stare/fel explicate in antet (`SP-29`).
- PK clustered `int`/`bigint IDENTITY` dupa volum; GUID extern ca identificator unic, nu clustered. FK declarate; indexate, in afara celor spre nomenclatoare nesterse (`SQL-16a`); fara cascada pe date business, exceptia ciornelor conform `SQL-15`.
- Baza: `Latin1_General_100_CS_AS_SC_UTF8`, neschimbabil dupa creare; `READ_COMMITTED_SNAPSHOT ON`. Majuscule exacte, inclusiv `core.[User]` si parametrii.
- Text in `#temp`: `COLLATE DATABASE_DEFAULT`. Coduri utilizator: `CodeKey AS UPPER(Code) PERSISTED` cu index unic; nume utilizator lowercase; coduri tehnice comparate exact.
- Cautare nume: `NameSearch` calculat/persistat cu collation CI_AI si index, cautare prefix SARGable. Nu aplica functii/`COLLATE` coloanei in `WHERE`.
- Scrieri prin `schema.usp_Entitate_Actiune`; `SET NOCOUNT ON; SET XACT_ABORT ON;`, tranzactia aplicatiei, coloane explicite, TVP `<schema>.<Nume>List` pentru liste, SQL parametrizat si operatii pe seturi.
- `THROW` (`%%` in mesaj) din sub-plaja partii, in plaja modulului (`Transactions_ErrorHandling`); nu deduce plajele din ordinea modulelor. Verifica `RowVersion` si blocarea pentru actualizari concurente. Fara apeluri externe in tranzactie, erori inghitite cu `TRY…CATCH` sau `ROLLBACK` al tranzactiei apelantului (`SP-03`, `SP-27`).
- Calculele fiscale sunt in C# cu `IPrecisionService`; SQL stocheaza/verifica, nu implementeaza alte rotunjiri.
- Migrare noua in `Database/Migrations` (`AAAA.LL.NNN_Descriere.sql`), forward-only; nu edita scripturi livrate. `Programmability` separat cu `CREATE OR ALTER`; seed idempotent; modificari compatibile cu datele existente.
- Valideaza pe SQL Server real: baza CS pe un server case sensitive cu alt collation (`SQL_Latin1_General_CP1_CS_AS`; serverele CI sunt refuzate, D33), instalare curata si upgrade. Nu substitui SQLite/in-memory.
- Exceptiile installer-ului pentru DDL si obiectele bibliotecilor sunt strict cele din [sectiunea 15](../../Docs/arhitectura/08-instalare-actualizare/INSTALARE_ACTUALIZARE.md).
