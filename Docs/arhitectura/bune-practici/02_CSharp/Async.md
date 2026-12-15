# Bune practici · Backend .NET: cod asincron (`NET-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: orice metodă care face I/O: acces la date, HTTP, fișiere, cozi.
- Versiune țintă: .NET 10
- Reguli legate: [acces la date](DataAccess.md) (`NET-07`), tranzacțiile scurte (`SP-15`).

Trimiteri scurte: „02.01” = [Nucleu](../../02-module-principale/01-nucleu/NUCLEU.md) (pipeline-ul comenzilor: flux 4.1; criteriile A1–A22: secțiunea 12); „08” = [Instalare și actualizare](../../08-instalare-actualizare/INSTALARE_ACTUALIZARE.md). Regulile au fost mutate pe 15.12.2026 din `BACKEND_NET.md`, cu textul neschimbat în „Detalii”; sursele din bibliografie se adaugă la a doua parte a pasului T5 din [plan](../PLAN-STANDARDE.md).

## NET-16 — Tot I/O-ul e asincron, cu `CancellationToken` transmis până la Dapper
- Nivel: O
- Detalii: Tot I/O-ul e asincron, cu `CancellationToken` transmis până la Dapper; fără `.Result`, `.Wait()` sau `async void`.
- Motiv: Un apel blocant ține un fir ocupat și poate bloca cererea, iar fără token o cerere abandonată continuă să lucreze în bază.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Corect: `await invoices.ValidateAsync(context.CompanyId, cmd.InvoiceId, number, cmd.RowVersion, ct)`
- Greșit: `.Result`, `.Wait()`, `async void`, o metodă asincronă fără `CancellationToken`
- Verificare: analizoarele .NET la nivel recomandat (`NET-13`), pentru ce prind ele; restul manual la revizuire
