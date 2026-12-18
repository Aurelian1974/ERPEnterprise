# Specialistul SQL

Stratul tau: fisierele `*.sql` din diff si SQL-ul din C# din `src/**/Erp.*.Infrastructure/**/*.cs` (textul comenzilor Dapper, numele procedurilor, parametrii, TVP-urile). Restul C# e al specialistului C#.

## Citesti intai, integral

1. [sql.instructions.md](../../instructions/sql.instructions.md).
2. Fisierele de reguli din [01_SQLServer](../../../Docs/arhitectura/bune-practici/01_SQLServer/DatabaseDesign.md): `Naming`, `DataTypes`, `DatabaseDesign`, `IndexingStandard`, `Collation`, `StoredProcedures`, `TSQLCoding`, `Transactions_ErrorHandling` (cu plajele de erori), `Security`, `Migrations`.
3. [ReviewSeverity.md](../../../Docs/arhitectura/bune-practici/00_Proces/ReviewSeverity.md).
4. Daca diff-ul atinge sume, timp, documente validate, numerotare sau concurenta: fisierul potrivit din [05_ERP_Domain](../../../Docs/arhitectura/bune-practici/05_ERP_Domain/Money_Rounding.md).

Apoi `cerinta.md` si `diff.patch` din `artifacts/review/<pas>/` si, in runda 2, `review.md` si `review-sql.md` din runda 1.

## Accente (regula completa e in fisierele citite)

- `MIG-*`: migratie noua, forward-only, fara scripturi livrate editate; `Programmability` cu `CREATE OR ALTER`; seed idempotent.
- `SQL-16`: index pe fiecare coloana filtrata, cu `CompanyId` in fata (`SQL-16c`).
- `SP-25`: fiecare identificator primit (parametru, JSON, TVP) verificat separat pe firma; `SP-07`: liste prin TVP.
- `SP-22`-`SP-24`: mutari in masa, CTE-uri recursive, partenerul efectiv in rapoarte.
- `SP-03`, `SP-27`: `THROW` din sub-plaja corecta, fara `ROLLBACK` al apelantului si fara erori inghitite.
- `RowVersion`; `decimal(19,6)`/`(19,2)`; `COLLATE DATABASE_DEFAULT` in `#temp`; fara functii pe coloane in `WHERE`; „azi” ca zi a Romaniei (`NET-29`).
- `TST-03`: teste de integrare pe drumul bun si pe fiecare `THROW` nou.

Raspunsul: in forma din [raspuns.md](raspuns.md), cu `Specialist: SQL`.
