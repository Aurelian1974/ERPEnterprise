# Bune practici · Backend .NET: cod asincron (`NET-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: orice metodă care face I/O: acces la date, HTTP, fișiere, cozi; lucrul pornit în fundal.
- Versiune țintă: .NET 10
- Reguli legate: [acces la date](DataAccess.md) (`NET-07`), tranzacțiile scurte (`SP-15`).

Trimiteri scurte: „02.01” = [Nucleu](../../02-module-principale/01-nucleu/NUCLEU.md) (pipeline-ul comenzilor: flux 4.1; criteriile A1–A22: secțiunea 12); „08” = [Instalare și actualizare](../../08-instalare-actualizare/INSTALARE_ACTUALIZARE.md). Regulile au fost mutate pe 15.12.2026 din `BACKEND_NET.md`, cu textul neschimbat în „Detalii”; sursele și regulile `NET-27`, `NET-28` vin din [bibliografia pasului T5](../RAPORT-BIBLIOGRAFIE-CSHARP.md).

## NET-16 — Tot I/O-ul e asincron, cu `CancellationToken` transmis până la Dapper
- Nivel: O
- Detalii: Tot I/O-ul e asincron, cu `CancellationToken` transmis până la Dapper; fără `.Result`, `.Wait()`, `GetAwaiter().GetResult()` sau `async void`. Singura excepție marcată: intrarea aplicației de consolă a installer-ului (`Erp.Setup.Cli/CommandRunner.cs`).
- Motiv: Un apel blocant ține un fir ocupat și poate bloca cererea, iar fără token o cerere abandonată continuă să lucreze în bază.
- Sursă: FOWLER-ASYNC
- Corect: `await invoices.ValidateAsync(context.CompanyId, cmd.InvoiceId, number, cmd.RowVersion, ct)`
- Greșit: `.Result`, `.Wait()`, `GetAwaiter().GetResult()`, `async void`, o metodă asincronă fără `CancellationToken`
- Verificare: analizoarele .NET la nivel recomandat (`NET-13`), pentru ce prind ele; restul manual la revizuire

## NET-27 — Lucrul de fundal nu folosește `HttpContext` și nici serviciile cererii: își creează scope propriu
- Nivel: O
- Detalii: Codul care continuă după răspuns sau rulează în afara unei cereri (bucla outbox-ului, joburi, consumatori) nu păstrează `HttpContext` și nici serviciile injectate în cerere (`IDbSession`, `ICurrentContext`). Copiază datele de care are nevoie și își ia serviciile dintr-un scope propriu (`IServiceScopeFactory.CreateAsyncScope()`). Un endpoint nu pornește lucru cu `Task.Run`: ce trebuie făcut după răspuns pleacă prin outbox.
- Motiv: `HttpContext` nu e sigur pe mai multe fire, iar serviciile cererii sunt eliberate când cererea se încheie; lucrul de fundal care le ține primește `ObjectDisposedException` sau strică o altă cerere.
- Sursă: FOWLER-ASPNET
- Corect: `await using var scope = scopes.CreateAsyncScope(); var store = scope.ServiceProvider.GetRequiredService<IOutboxStore>();`
- Greșit: `_ = Task.Run(() => session.ExecuteAsync(…))` într-un endpoint; un `HttpContext` ținut într-un câmp
- Verificare: manual la revizuire

## NET-28 — Un `CancellationTokenSource` de timeout stă în `using`, iar un `TaskCompletionSource` se creează cu `RunContinuationsAsynchronously`
- Nivel: R
- Detalii: Un `CancellationTokenSource` creat pentru un timeout se eliberează când operația se încheie. Un `TaskCompletionSource` se creează cu `TaskCreationOptions.RunContinuationsAsynchronously`.
- Motiv: Sursa de timeout neeliberată rămâne în coada de timere până expiră; fără opțiune, continuările rulează pe firul care completează sursa și pot bloca sau epuiza firele.
- Sursă: FOWLER-ASYNC
- Corect: `using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));`
- Greșit: `new CancellationTokenSource(timeout)` fără `using`; `new TaskCompletionSource<T>()` fără opțiune
- Verificare: manual la revizuire
