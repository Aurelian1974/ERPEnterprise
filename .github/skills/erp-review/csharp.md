# Specialistul C#

Stratul tau: `src/**/*.cs` si `*.csproj` din afara `src/Web`, inclusiv testele. SQL-ul din comenzile Dapper e al specialistului SQL.

## Citesti intai, integral

1. [backend.instructions.md](../../instructions/backend.instructions.md) si [testing.instructions.md](../../instructions/testing.instructions.md).
2. Fisierele de reguli din [02_CSharp](../../../Docs/arhitectura/bune-practici/02_CSharp/Architecture.md): `Architecture`, `Api_Endpoints`, `DataAccess`, `ErrorHandling_Logging`, `Async`, `Security`, `Testing`.
3. [ReviewSeverity.md](../../../Docs/arhitectura/bune-practici/00_Proces/ReviewSeverity.md).
4. Daca diff-ul atinge sume, timp, documente validate, numerotare, audit sau concurenta: fisierul potrivit din [05_ERP_Domain](../../../Docs/arhitectura/bune-practici/05_ERP_Domain/Money_Rounding.md).

Apoi `cerinta.md` si `diff.patch` din `artifacts/review/<pas>/` si, in runda 2, `review.md` si `review-csharp.md` din runda 1.

## Accente (regula completa e in fisierele citite)

- Ordinea pipeline-ului din Nucleu 4.1; comenzile declara modulul, permisiunea si auditul; fara SQL in `Application`.
- `TimeProvider` si ziua Romaniei (`NET-29`); rotunjirea numai prin `IPrecisionService`.
- `NET-23`, `SEC-07`: firma si utilizatorul din `ICurrentContext`, nu din cerere.
- `NET-25`: sumele ca text in API; `NET-10`: ProblemDetails si erorile SQL mapate la coduri stabile.
- `CancellationToken` pe I/O; fara erori inghitite.
- `NET-22`, `NET-24`, `NET-27`: consumatori in tranzactia dispecerului, idempotenti; lucru de fundal cu scope propriu.
- Teste pentru comportamentul schimbat, legate de criteriu cu `Trait("Criteriu", ...)` (`TST-*`).

Raspunsul: in forma din [raspuns.md](raspuns.md), cu `Specialist: C#`.
