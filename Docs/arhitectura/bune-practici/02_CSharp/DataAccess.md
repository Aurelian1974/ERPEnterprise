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
- Detalii: Toate apelurile folosesc conexiunea și tranzacția curentă din `IDbSession` (furnizat de `TransactionBehavior`); nimeni nu deschide `SqlConnection` pe cont propriu în handler. Mereu `CommandType.StoredProcedure` pentru proceduri și parametri Dapper pentru valori (niciodată concatenare). Comanda se construiește cu ajutorul comun din `src/Shared/Erp.Data`: `session.Proc("schema.usp_...", parametri, ct)` pentru proceduri și `session.Sql("SELECT ...", parametri, ct)` pentru citirile text, cu `commandTimeout` numai unde e nevoie (rapoartele). Ajutorul pune tranzacția curentă, tipul comenzii și anularea; nu se mai scrie `new CommandDefinition(...)` și nici un ajutor `Command(...)` propriu în fiecare clasă de acces. Lucrul de fundal cu conexiune și tranzacție proprii (dispecerul outbox-ului, joburile, `NET-27`) folosește forma statică `DbCommands.Proc("schema.usp_...", parametri, tranzacție, ct)` / `DbCommands.Sql(...)`, cu tranzacția deschisă de el sau `null`. Excepție: consumatorii de evenimente, care cer tranzacția explicit (`NET-22`). Zilele calendaristice rămân `DateOnly` până în SQL: un parametru `DateOnly` pleacă drept `date`, iar o coloană `date` se citește direct într-un câmp `DateOnly` al rândului (și în constructorul unui record), prin `DapperTypes` din `Erp.Data` (înregistrat la pornirea Host/Worker și la prima comandă); fără `ToDateTime(TimeOnly.MinValue)` sau `DateOnly.FromDateTime(...)` la granița Dapper. Momentele (`datetime2` cu oră, UTC) rămân `DateTime`. Rezultatul se citește direct în tipul final (DTO-ul sau recordul aplicației) când coloanele îi corespund: același număr, aceeași ordine, aceleași nume și tipuri ca parametrii constructorului, un enum fiind acceptat când coloana are tipul lui de bază; un rând intermediar (`private sealed record Row`) se scrie numai dacă transformă ceva (o sumă formatată ca text, `Trim()`, un câmp calculat, liste încărcate separat, alt nume sau alt tip).
- Motiv: O conexiune deschisă pe cont propriu iese din tranzacția pipeline-ului, deci din atomicitatea documentului. Un ajutor copiat în 170 de clase poate uita tranzacția sau tipul comenzii într-una singură; cel comun nu.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026; ajutorul comun și `DateOnly` direct cerute de Aurelian pe 21.12.2026; citirea directă a DTO-ului cerută de Aurelian pe 22.12.2026
- Corect: `session.Connection.ExecuteAsync(session.Proc("inv.usp_Depot_Save", new { ... }, ct))`; `new { DocDate = command.DocDate }` cu `DocDate` de tip `DateOnly`; `private sealed record Row(DateOnly DocDate, ...)`; `QueryAsync<DepotDto>(session.Proc(...))` când coloanele sunt chiar câmpurile DTO-ului
- Greșit: `new SqlConnection(...)` într-un handler sau store; valori concatenate în textul comenzii; `new CommandDefinition(..., session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)` scris în store; `DocDate = command.DocDate.ToDateTime(TimeOnly.MinValue)` sau `Row(DateTime DocDate)` urmat de `DateOnly.FromDateTime(r.DocDate)`; `QueryAsync<Row>(...)` urmat de `.Select(r => new Dto(r.Id, r.Code, (Kind)r.Kind))`, care doar copiază coloanele
- Verificare: `Erp.Architecture.Tests` (`DataAccessHelperTests`) refuză `new CommandDefinition` în proiectele `Infrastructure` ale modulelor, Auth și Worker; `DateOnlyDapperIntegrationTests` (Nucleu) arată parametrul `date` și citirea directă; rândurile intermediare care doar copiază coloanele și restul, manual la revizuire

## NET-08 — Parametrii au tipuri explicite când contează, iar TVP-urile se construiesc cu helperul comun
- Nivel: O
- Detalii: Parametrii au tipuri explicite când contează: `DbType.String` cu lungime pentru `nvarchar`, `DbType.AnsiString` pentru `varchar`, `decimal` cu precizie și scală (`SP-09`). TVP-urile se construiesc cu ajutorul comun `Tvp` din `src/Shared/Erp.Data`, nu manual în fiecare modul: `Tvp.Ids(ids, "core.IdList")` pentru listele de identificatori (fără dubluri, tipurile au cheie primară pe `Id`), `Tvp.Create(("Coloana", typeof(int)), ...)` cu coloanele în ordinea din `CREATE TYPE`, apoi `AddRow(...)` (`null` trimis ca `DBNull`, un `DateOnly` într-o coloană `DateTime` trimis ca miezul nopții) și `AsTableValuedParameter("schema.Tip")`.
- Motiv: Un parametru de alt tip decât coloana produce o conversie implicită, care scoate indexul din joc (`SP-09`). Tabelele construite de mână în fiecare clasă repetă coloanele și conversiile la `DBNull`.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026; ajutorul `Tvp` cerut de Aurelian pe 21.12.2026
- Greșit: `var table = new DataTable(); table.Columns.Add(...)` în store
- Verificare: `Erp.Architecture.Tests` (`DataAccessHelperTests`) refuză `new DataTable` în modulele trecute pe ajutor; tipurile parametrilor, manual la revizuire

## NET-22 — Consumatorii de evenimente lucrează în tranzacția dispecerului și o cer explicit
- Nivel: O
- Detalii: Consumatorii de evenimente (`IIntegrationEventHandler<T>`) lucrează în tranzacția deschisă de dispecerul outbox-ului, aceeași cu revendicarea din inbox, deci efectul și marcarea mesajului ca procesat sunt atomice și idempotente. Consumatorul nu deschide altă tranzacție și cere explicit tranzacția curentă (`session.RequireTransaction()`) înainte de prima scriere: lipsa ei e o eroare de programare (500), nu o regulă de business, deci nu se verifică cu `THROW` în procedură. Procedurile apelate respectă `SP-03`.
- Motiv: Efectul și marcarea mesajului ca procesat trebuie să fie atomice; altfel o reluare produce efecte duble.
- Sursă: DECIZIE-PROPRIE: revizuirea din 15.12.2026, validată de Aurelian
- Corect: `session.RequireTransaction()` înaintea primei scrieri
- Greșit: O tranzacție nouă deschisă în consumator; `@@TRANCOUNT` și `THROW` în procedură pentru lipsa tranzacției
- Verificare: automat, testul de arhitectură `ConsumerTransactionTests` (fiecare consumator cere tranzacția); manual la revizuire: cererea stă înaintea primei scrieri, iar consumatorul nu deschide altă tranzacție
