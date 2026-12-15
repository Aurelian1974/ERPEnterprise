# Bune practici · Backend .NET: acces la date cu Dapper (`NET-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: clasele de acces din `*.Infrastructure` (store-uri, interogări), consumatorii de evenimente, apelurile de proceduri.
- Versiune țintă: .NET 10
- Reguli legate: [proceduri SQL](../01_SQLServer/StoredProcedures.md), [tranzacții și erori SQL](../01_SQLServer/Transactions_ErrorHandling.md), [scrierea interogărilor](../01_SQLServer/TSQLCoding.md), intrările nesigure (`SEC-01`).

Trimiteri scurte: „02.01” = [Nucleu](../../02-module-principale/01-nucleu/NUCLEU.md) (pipeline-ul comenzilor: flux 4.1; criteriile A1–A22: secțiunea 12); „08” = [Instalare și actualizare](../../08-instalare-actualizare/INSTALARE_ACTUALIZARE.md). Regulile au fost mutate pe 15.12.2026 din `BACKEND_NET.md`, cu textul neschimbat în „Detalii”; sursele din bibliografie se adaugă la a doua parte a pasului T5 din [plan](../PLAN-STANDARDE.md).

## NET-06 — Accesul la date stă în clasele de acces ale modulului din `Infrastructure`; textul SQL nu apare în `Application`
- Nivel: O
- Detalii: Accesul la date stă în clase de acces ale modulului (`InvoiceStore`, `InvoiceQueries`) din `Infrastructure`; handler-ul folosește interfața lor, nu Dapper direct. Textul SQL nu apare în `Application`.
- Motiv: Handler-ul rămâne testabil fără bază, iar tot SQL-ul unui modul se găsește într-un singur strat.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Corect: Handler-ul primește `IInvoiceStore`
- Greșit: `connection.QueryAsync(...)` într-un handler
- Verificare: `Erp.Architecture.Tests` (NetArchTest, `TST-04`): `Application` nu conține acces la date

## NET-07 — Toate apelurile folosesc conexiunea și tranzacția curentă din `IDbSession`
- Nivel: O
- Detalii: Toate apelurile folosesc conexiunea și tranzacția curentă din `IDbSession` (furnizat de `TransactionBehavior`); nimeni nu deschide `SqlConnection` pe cont propriu în handler. Mereu `CommandType.StoredProcedure` pentru proceduri și parametri Dapper pentru valori (niciodată concatenare).
- Motiv: O conexiune deschisă pe cont propriu iese din tranzacția pipeline-ului, deci din atomicitatea documentului.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Greșit: `new SqlConnection(...)` într-un handler sau store; valori concatenate în textul comenzii
- Verificare: manual la revizuire

## NET-08 — Parametrii au tipuri explicite când contează, iar TVP-urile se construiesc cu helperul comun
- Nivel: O
- Detalii: Parametrii au tipuri explicite când contează: `DbType.String` cu lungime pentru `nvarchar`, `DbType.AnsiString` pentru `varchar`, `decimal` cu precizie și scală (`SP-09`). TVP-urile se construiesc cu un helper comun, nu manual în fiecare modul.
- Motiv: Un parametru de alt tip decât coloana produce o conversie implicită, care scoate indexul din joc (`SP-09`).
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: manual la revizuire

## NET-22 — Consumatorii de evenimente lucrează în tranzacția dispecerului și o cer explicit
- Nivel: O
- Detalii: Consumatorii de evenimente (`IIntegrationEventHandler<T>`) lucrează în tranzacția deschisă de dispecerul outbox-ului, aceeași cu revendicarea din inbox, deci efectul și marcarea mesajului ca procesat sunt atomice și idempotente. Consumatorul nu deschide altă tranzacție și cere explicit tranzacția curentă (`session.RequireTransaction()`) înainte de prima scriere: lipsa ei e o eroare de programare (500), nu o regulă de business, deci nu se verifică cu `THROW` în procedură. Procedurile apelate respectă `SP-03`.
- Motiv: Efectul și marcarea mesajului ca procesat trebuie să fie atomice; altfel o reluare produce efecte duble.
- Sursă: DECIZIE-PROPRIE: revizuirea din 15.12.2026, validată de Aurelian
- Corect: `session.RequireTransaction()` înaintea primei scrieri
- Greșit: O tranzacție nouă deschisă în consumator; `@@TRANCOUNT` și `THROW` în procedură pentru lipsa tranzacției
- Verificare: manual la revizuire
