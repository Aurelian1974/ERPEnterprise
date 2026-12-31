---
description: 'Reguli pentru backend .NET, contracte, pipeline si autentificare ERP.'
applyTo: '**/*.cs,**/*.csproj,**/*.props,**/*.razor,**/*.cshtml'
---
# Backend

Surse: [02_CSharp](../../Docs/arhitectura/bune-practici/02_CSharp/Architecture.md) (`NET-01`-`NET-30`: `Architecture`, `Api_Endpoints`, `DataAccess`, `ErrorHandling_Logging`, `Async`; o regula se gaseste cautand `## <ID>`), [securitate](../../Docs/arhitectura/bune-practici/02_CSharp/Security.md) (`SEC-*`), [bani](../../Docs/arhitectura/bune-practici/05_ERP_Domain/Money_Rounding.md) si [timp/text](../../Docs/arhitectura/bune-practici/05_ERP_Domain/Localization.md); [Nucleu](../../Docs/arhitectura/02-module-principale/01-nucleu/NUCLEU.md), sectiunile 4-6.

- Proiecte `Erp.<Modul>.Contracts`, `.Domain`, `.Application`, `.Infrastructure`, `.Api`; organizare vertical slice. Nu aplica mecanic acest sablon proiectelor tehnice Auth/Setup/Shared.
- Endpoint-uri subtiri -> MediatR. `Application` nu contine SQL/Dapper; handler-ele folosesc interfete de store/query, implementate in `Infrastructure`, cu `IDbSession` comun; comenzile cu `session.Proc`/`session.Sql`, TVP-urile cu `Tvp` (`src/Shared/Erp.Data`, `NET-07`, `NET-08`); DTO-ul se citeste direct, rand intermediar numai daca transforma ceva.
- Comenzi/query/DTO-uri imutabile (`record`). Comenzile declara modul, permisiune si audit pentru modificari de business. Foloseste pipeline-ul comun, nu verificari duplicate in controllere.
- Pastreaza ordinea din Nucleu 4.1: corelare, licenta, autorizare, validare, perioada, tranzactie, handler, audit, commit. Query-urile trec prin primii patru pasi (validarea formei, daca au validator), fara tranzactie de scriere.
- `TransactionBehavior` detine tranzactia si idempotenta; document, numar, outbox si audit se salveaza atomic. Fara HTTP/fisiere in tranzactie. Consumatori cu inbox/idempotenta, retry si esec vizibil; lucreaza in tranzactia dispecerului (`RequireTransaction`), iar contractele evenimentelor evolueaza aditiv (`NET-22`, `NET-24`).
- Fara ID-uri literale de utilizator, firma sau rol: vin din `ICurrentContext` sau din eveniment (`NET-23`). Firma nu se ia din cerere (`SEC-07`); sumele circula in API ca text, citit inapoi cu `TextDecimal` (`NET-25`).
- FluentValidation pentru forma; handler pentru reguli cu date; integritate si in SQL. O regula fara `WithMessage` are textul comun romanesc (`ValidationTexts`), cu numele campului din `FieldLabels`; `Must` cere mesaj propriu. ProblemDetails: 400/401/403/404/409/503 conform `NET-10`, mesajul in `detail`, 500 numai neprevazut. Mapeaza erorile SQL la coduri stabile per modul.
- `Nullable` si warnings-as-errors; I/O async cu `CancellationToken`; `TimeProvider` (`DateTime.Now`/`UtcNow` sunt erori de compilare), UTC si `DateOnly`; „azi” = ziua Romaniei, din ajutorul comun (`NET-29`); lucru de fundal cu scope propriu, fara `HttpContext` (`NET-27`); rotunjire numai prin `IPrecisionService`.
- Compara coduri tehnice cu `Ordinal`, coduri utilizator normalizate cu `OrdinalIgnoreCase`. Options validate la pornire; Serilog cu corelare, fara date sensibile.

## Autentificare

La modificari Auth, citeste [specificatia](../../Docs/arhitectura/08-instalare-actualizare/INSTALARE_ACTUALIZARE.md), sectiunea 8 si 5.12 (cheile Data Protection).

- Identity cu Dapper in `ids`, pagini Razor `/account/*`, cookie securizat; nu `MapIdentityApi` sau tokenuri browser in locul cookie-ului.
- Pastreaza antiforgery pentru scrieri autentificate cu cookie, 401/403 fara redirect pe API, revocarea sesiunilor si verificarea `SecurityStamp`.
- Installer-ul creeaza exact un administrator; upgrade/repair/recover nu modifica utilizatori. Pastreaza schimbarea parolei, 2FA si protectia ultimului administrator.
