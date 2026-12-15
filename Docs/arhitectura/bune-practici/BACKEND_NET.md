# Bune practici · Backend .NET (`NET-`)

Parte din [Bune practici](BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo. Se citește la cod C#, proiecte .NET, contracte și endpoint-uri. Reguli legate: [tranzacții și erori SQL](01_SQLServer/Transactions_ErrorHandling.md) (erorile `THROW`, tranzacțiile), [securitate](SECURITATE.md), [teste](TESTE.md) (`TST-04`).

Trimiteri scurte: „02.01” = [Nucleu](../02-module-principale/01-nucleu/NUCLEU.md) (pipeline-ul comenzilor: flux 4.1); „08” = [Instalare și actualizare](../08-instalare-actualizare/INSTALARE_ACTUALIZARE.md).

## 1. Structură și dependențe

| ID | Nivel | Regulă |
| --- | --- | --- |
| `NET-01` | O | Fiecare modul de business are proiectele `Erp.<Modul>.Contracts` (interfețe publice, DTO-uri, evenimente), `Erp.<Modul>.Domain` (entități, reguli de business și stări, fără acces la date), `Erp.<Modul>.Application` (comenzi, interogări, handler-e, validatori), `Erp.<Modul>.Infrastructure` (Dapper, scripturile SQL ale modulului, joburi, integrări), `Erp.<Modul>.Api` (endpoint-uri) și `Erp.<Modul>.Tests`, în `src/Modules/<Modul>/`. Un modul vede din altul doar `.Contracts` (P1); regula e verificată de teste NetArchTest (`TST-04`). Proiectele tehnice (`src/Auth`, `src/Setup`, `src/Shared`, `src/Tools`) nu urmează mecanic acest șablon. |
| `NET-02` | O | Organizare pe funcționalități, nu pe straturi tehnice: în `Application`, un folder per zonă funcțională (`Invoices/`, `Needs/`, `Orders/`) cu comenzile, interogările, validatorii și handler-ele ei; un fișier poate grupa cazurile de utilizare înrudite ale zonei. Fără foldere tehnice globale (`Commands/`, `Handlers/`). Endpoint-urile stau în `.Api`, grupate pe aceleași zone. |
| `NET-03` | O | Endpoint-urile sunt subțiri: primesc cererea, trimit comanda prin MediatR, întorc rezultatul. Nicio regulă de business și niciun acces la date în endpoint. |
| `NET-04` | O | Fiecare comandă declară modulul și permisiunea (`[Module(PurchasingModule.Code)]`, `[RequiresPermission(PurchasingPermissions.PerformanceView)]`, cu constantele modulului, nu cu text scris de mână) și, dacă schimbă date de business, `[Audited]`. O comandă fără permisiune declarată e refuzată la pornire (test automat). |
| `NET-05` | O | Comenzile și interogările sunt `record`-uri imutabile; numele spune intenția la imperativ: `ValidateInvoice`, `GetInvoiceById`, `SearchPartners`. |

## 2. Acces la date cu Dapper

| ID | Nivel | Regulă |
| --- | --- | --- |
| `NET-06` | O | Accesul la date stă în clase de acces ale modulului (`InvoiceStore`, `InvoiceQueries`) din `Infrastructure`; handler-ul folosește interfața lor, nu Dapper direct. Textul SQL nu apare în `Application`. |
| `NET-07` | O | Toate apelurile folosesc conexiunea și tranzacția curentă din `IDbSession` (furnizat de `TransactionBehavior`); nimeni nu deschide `SqlConnection` pe cont propriu în handler. Mereu `CommandType.StoredProcedure` pentru proceduri și parametri Dapper pentru valori (niciodată concatenare). |
| `NET-08` | O | Parametrii au tipuri explicite când contează: `DbType.String` cu lungime pentru `nvarchar`, `DbType.AnsiString` pentru `varchar`, `decimal` cu precizie și scală (`SP-09`). TVP-urile se construiesc cu un helper comun, nu manual în fiecare modul. |
| `NET-22` | O | Consumatorii de evenimente (`IIntegrationEventHandler<T>`) lucrează în tranzacția deschisă de dispecerul outbox-ului, aceeași cu revendicarea din inbox, deci efectul și marcarea mesajului ca procesat sunt atomice și idempotente. Consumatorul nu deschide altă tranzacție și cere explicit tranzacția curentă (`session.RequireTransaction()`) înainte de prima scriere: lipsa ei e o eroare de programare (500), nu o regulă de business, deci nu se verifică cu `THROW` în procedură. Procedurile apelate respectă `SP-03`. |
| `NET-23` | O | Fără identificatori literali în cod pentru utilizator, firmă, rol sau alte înregistrări (`UserId = 1`, `?? 1`). Utilizatorul vine din `ICurrentContext`; în consumatori și joburi, contextul e al sistemului (`SystemEventContext`). Utilizatorul sistem are o singură constantă cu nume, în Nucleu, folosită numai unde nu există context; fără constante duplicate prin module. Un eveniment care produce modificări în numele cuiva poartă utilizatorul care l-a declanșat (de exemplu `MergedBy` pe `PartenerUnificat`), consumatorul îl folosește pentru audit, iar un test verifică faptul că evenimentul publicat îl conține. Revenirea la utilizatorul contextului e permisă numai pentru mesajele vechi, fără câmp (`NET-24`). |
| `NET-24` | O | Contractele evenimentelor evoluează aditiv: un câmp nou are valoare implicită care înseamnă „lipsă” (`init`, `0`/`null`), iar consumatorul tratează mesajele publicate înainte de schimbare, rămase în outbox. Schimbarea de sens sau eliminarea unui câmp cere o versiune nouă a evenimentului. |

## 3. Erori, validare și răspunsuri

| ID | Nivel | Regulă |
| --- | --- | --- |
| `NET-09` | O | Erorile de business au un cod stabil, în format `<MODUL>_<EROARE>` (`SALES_INVOICE_NOT_DRAFT`), și un mesaj în română. Codurile `THROW 5xxxx` din SQL (`SP-04`) se mapează la aceste coduri într-un singur tabel per modul. |
| `NET-10` | O | API-ul întoarce erorile ca ProblemDetails (RFC 9457): 400 validare (cu erorile pe câmp), 403 drepturi sau licență, 404 inexistent, 409 conflict (perioadă închisă, `RowVersion`, stare greșită), 500 doar pentru erori neprevăzute, fără detalii tehnice către client. |
| `NET-25` | O | Sumele, prețurile, cantitățile și cursurile circulă în contractele API, în cereri și în răspunsuri, ca text zecimal cu punct, nu ca număr JSON (perechea lui `UI-05`); în cod sunt `decimal` (`NET-14`), convertite cu cultura invariantă. Serializarea numerelor e strictă (`JsonNumberHandling.Strict`), ca un număr trimis ca text greșit să fie refuzat cu 400, nu ghicit. |
| `NET-26` | R | Rutele sunt `/api/<modul>/<resursă>`, cu litere mici, cratimă și plural (`/api/inventory/retail-price-changes`); o acțiune pe un document e o sub-resursă cu `POST` (`…/{id}/validate`). Numele operației din OpenAPI e numele comenzii sau al interogării (`NET-05`), iar listele sunt paginate (`SP-10`). |
| `NET-11` | O | Validarea de formă (obligatoriu, lungime, format CUI, IBAN) e în FluentValidation; regulile care cer date (stoc disponibil, limită de credit) sunt în handler; constrângerile de integritate sunt și în bază (`SQL-16`). |
| `NET-12` | O | Excepțiile nu se folosesc pentru fluxul normal și nu se înghit: fără `catch {}` gol, fără `catch (Exception)` care continuă ca și cum nimic nu s-ar fi întâmplat. |

## 4. Cod C#

| ID | Nivel | Regulă |
| --- | --- | --- |
| `NET-13` | O | `<Nullable>enable</Nullable>`, `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`, analizoare .NET la nivel recomandat (`AnalysisMode` `Recommended` în `Directory.Build.props`) și un `.editorconfig` comun pentru toată soluția. O regulă de analiză se dezactivează numai în `.editorconfig`, cu motivul scris lângă ea; o excepție locală se face cu `SuppressMessage` și `Justification`. |
| `NET-14` | O | Bani, prețuri, cantități, cursuri: doar `decimal`. Rotunjirea doar prin `IPrecisionService` (P7); niciun `Math.Round` împrăștiat prin cod. |
| `NET-15` | O | Timpul vine din `TimeProvider` injectat, niciodată din `DateTime.Now`. Momentele în UTC (`DateTime` cu `Kind.Utc` sau `DateTimeOffset`), zilele ca `DateOnly`. |
| `NET-16` | O | Tot I/O-ul e asincron, cu `CancellationToken` transmis până la Dapper; fără `.Result`, `.Wait()` sau `async void`. |
| `NET-17` | O | Configurarea prin Options pattern, validată la pornire (`ValidateOnStart`). Fără secrete în `appsettings.json`: parolele și cheile stau criptate cu ASP.NET Core Data Protection, cu inelul de chei în bază, protejat cu certificatul instalării și cu cheie de recuperare (08, secțiunea 5.12). |
| `NET-18` | O | Jurnale structurate (Serilog) cu `CorrelationId`, utilizator, firmă și modul. Fără date personale (CNP, IBAN complet, salarii) și fără tokenuri în jurnale. |
| `NET-19` | R | Cod și identificatori în engleză; termenii fiscali românești fără echivalent păstrează numele românesc din glosarul din 01 (`Saft`, `Revisal`, `D394`). Mesajele pentru utilizator în română, în fișiere de resurse. |
| `NET-20` | R | Mapster pentru mapare DTO ↔ obiecte doar unde maparea e mecanică; logica de calcul nu se ascunde în configurări de mapare. |
| `NET-21` | O | Comparațiile de text în C# urmează regulile bazei (`SQL-24`): codurile tehnice (permisiuni, roluri, chei de setări) cu `StringComparer.Ordinal`; codurile introduse de utilizatori după normalizare, cu `StringComparer.OrdinalIgnoreCase`. Niciodată comparații dependente de cultura curentă pentru coduri. |

## 5. Exemplu de caz de utilizare complet

(Fostul „Bune practici 4.5”.) Ilustrează regulile; numele concrete (permisiuni, servicii) se iau din modul.

```csharp
// Erp.Sales.Application/Invoices/ValidateInvoice.cs (NET-02)
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceValidate)]
[Audited(SalesPermissions.InvoiceValidate)]
public sealed record ValidateInvoice(int InvoiceId, byte[] RowVersion) : ICommand<ValidateInvoiceResult>;

public sealed record ValidateInvoiceResult(int InvoiceId, string Number, byte[] RowVersion);

public sealed class ValidateInvoiceValidator : AbstractValidator<ValidateInvoice>
{
    public ValidateInvoiceValidator()
    {
        RuleFor(x => x.InvoiceId).GreaterThan(0);
        RuleFor(x => x.RowVersion).NotEmpty();
    }
}

internal sealed class ValidateInvoiceHandler(
    IInvoiceStore invoices,
    INumberSeriesService numbers,
    IOutbox outbox,
    ICurrentContext context) : ICommandHandler<ValidateInvoice, ValidateInvoiceResult>
{
    public async Task<ValidateInvoiceResult> Handle(ValidateInvoice cmd, CancellationToken ct)
    {
        var invoice = await invoices.GetForValidationAsync(context.CompanyId, cmd.InvoiceId, ct)   // firma din context (SP-25, SEC-07)
            ?? throw new NotFoundError("SALES_INVOICE_NOT_FOUND");

        invoice.EnsureCanValidate();                       // reguli de business, în domeniu

        var number = await numbers.NextAsync(
            context.CompanyId, DocumentTypes.SalesInvoice, invoice.DocumentDate, ct);

        var result = await invoices.ValidateAsync(context.CompanyId, cmd.InvoiceId, number, cmd.RowVersion, ct);

        await outbox.EnqueueAsync(new FacturaValidata
        {
            CompanyId = context.CompanyId,
            CorrelationId = context.CorrelationId,
            InvoiceId = result.InvoiceId,
            Number = result.Number
        }, ct);                                            // aceeași tranzacție (P8)

        return result;
    }
}

// Erp.Sales.Api: endpoint subțire (NET-03)
app.MapPost("/api/sales/invoices/{id:int}/validate",
    (int id, ValidateRequest body, ISender sender, CancellationToken ct) =>
        sender.Send(new ValidateInvoice(id, body.RowVersion), ct));
```
