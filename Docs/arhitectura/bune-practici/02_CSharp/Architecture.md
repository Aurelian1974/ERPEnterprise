# Bune practici · Backend .NET: structură, module și contracte (`NET-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: proiecte .NET, comenzi, interogări, contracte și evenimente ale modulelor.
- Versiune țintă: .NET 10
- Reguli legate: [endpoint-uri](Api_Endpoints.md), [acces la date](DataAccess.md), [erori și jurnale](ErrorHandling_Logging.md), [teste](Testing.md) (`TST-04`).

Trimiteri scurte: „02.01” = [Nucleu](../../02-module-principale/01-nucleu/NUCLEU.md) (pipeline-ul comenzilor: flux 4.1; criteriile A1–A22: secțiunea 12); „08” = [Instalare și actualizare](../../08-instalare-actualizare/INSTALARE_ACTUALIZARE.md). Regulile au fost mutate pe 15.12.2026 din `BACKEND_NET.md`, cu textul neschimbat în „Detalii”; sursele din bibliografie se adaugă la a doua parte a pasului T5 din [plan](../PLAN-STANDARDE.md).

## NET-01 — Fiecare modul de business are proiectele `Contracts`, `Domain`, `Application`, `Infrastructure`, `Api` și `Tests`, iar un modul vede din altul doar `.Contracts`
- Nivel: O
- Detalii: Fiecare modul de business are proiectele `Erp.<Modul>.Contracts` (interfețe publice, DTO-uri, evenimente), `Erp.<Modul>.Domain` (entități, reguli de business și stări, fără acces la date), `Erp.<Modul>.Application` (comenzi, interogări, handler-e, validatori), `Erp.<Modul>.Infrastructure` (Dapper, scripturile SQL ale modulului, joburi, integrări), `Erp.<Modul>.Api` (endpoint-uri) și `Erp.<Modul>.Tests`, în `src/Modules/<Modul>/`. Un modul vede din altul doar `.Contracts` (P1); regula e verificată de teste NetArchTest (`TST-04`). Proiectele tehnice (`src/Auth`, `src/Setup`, `src/Shared`, `src/Tools`) nu urmează mecanic acest șablon.
- Motiv: Granițele dintre module se țin numai dacă dependențele greșite sunt oprite automat (P1).
- Sursă: DECIZIE-PROPRIE: documentul inițial (14.11.2026), precizat la revizuirea din 03.12.2026
- Verificare: `Erp.Architecture.Tests` (NetArchTest, `TST-04`)

## NET-02 — Organizare pe funcționalități, nu pe straturi tehnice
- Nivel: O
- Detalii: Organizare pe funcționalități, nu pe straturi tehnice: în `Application`, un folder per zonă funcțională (`Invoices/`, `Needs/`, `Orders/`) cu comenzile, interogările, validatorii și handler-ele ei; un fișier poate grupa cazurile de utilizare înrudite ale zonei. Fără foldere tehnice globale (`Commands/`, `Handlers/`). Endpoint-urile stau în `.Api`, grupate pe aceleași zone.
- Motiv: Tot ce ține de un caz de utilizare se găsește și se schimbă într-un singur loc.
- Sursă: DECIZIE-PROPRIE: documentul inițial (14.11.2026), precizat la revizuirea din 03.12.2026
- Corect: `Erp.Sales.Application/Invoices/ValidateInvoice.cs`
- Greșit: Foldere globale `Commands/`, `Handlers/`, `Validators/`
- Verificare: manual la revizuire

## NET-04 — Fiecare comandă declară modulul și permisiunea, iar dacă schimbă date de business, și auditul
- Nivel: O
- Detalii: Fiecare comandă declară modulul și permisiunea (`[Module(PurchasingModule.Code)]`, `[RequiresPermission(PurchasingPermissions.PerformanceView)]`, cu constantele modulului, nu cu text scris de mână) și, dacă schimbă date de business, `[Audited]`. O comandă fără permisiune declarată e refuzată la pornire (test automat).
- Motiv: Licența, drepturile și auditul se aplică în pipeline pe baza declarațiilor; o comandă nedeclarată ar trece neverificată.
- Sursă: DECIZIE-PROPRIE: documentul inițial (14.11.2026), precizat la revizuirea din 03.12.2026
- Corect: `[Module(PurchasingModule.Code)]`, `[RequiresPermission(PurchasingPermissions.PerformanceView)]`
- Greșit: `[RequiresPermission("Purchasing.Performance.View")]`, cu textul scris de mână
- Verificare: `Erp.Architecture.Tests` (NetArchTest, `TST-04`): orice comandă își declară modulul și permisiunea

## NET-05 — Comenzile și interogările sunt `record`-uri imutabile, cu numele la imperativ
- Nivel: O
- Detalii: Comenzile și interogările sunt `record`-uri imutabile; numele spune intenția la imperativ: `ValidateInvoice`, `GetInvoiceById`, `SearchPartners`.
- Motiv: O cerere care nu se poate schimba pe drum trece prin pipeline exact cum a fost validată.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Corect: `public sealed record ValidateInvoice(int InvoiceId, byte[] RowVersion)`
- Greșit: `class InvoiceValidationCommand` cu proprietăți `set`
- Verificare: manual la revizuire

## NET-13 — `Nullable`, avertismente ca erori, analizoare la nivel recomandat și un `.editorconfig` comun
- Nivel: O
- Detalii: `<Nullable>enable</Nullable>`, `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`, analizoare .NET la nivel recomandat (`AnalysisMode` `Recommended` în `Directory.Build.props`) și un `.editorconfig` comun pentru toată soluția. O regulă de analiză se dezactivează numai în `.editorconfig`, cu motivul scris lângă ea; o excepție locală se face cu `SuppressMessage` și `Justification`.
- Motiv: Ce oprește compilatorul nu mai depinde de atenția celui care scrie sau revizuiește.
- Sursă: DECIZIE-PROPRIE: documentul inițial (14.11.2026); `.editorconfig` și `AnalysisMode` aplicate pe 15.12.2026 (DR3, DR6 din planul revizuirii)
- Verificare: compilarea Release fără avertismente (`dotnet build Erp.slnx -c Release`, `GIT-04`)

## NET-20 — Mapster numai unde maparea e mecanică
- Nivel: R
- Detalii: Mapster pentru mapare DTO ↔ obiecte doar unde maparea e mecanică; logica de calcul nu se ascunde în configurări de mapare.
- Motiv: O regulă de calcul ascunsă într-o configurare de mapare nu se vede la revizuire și nu se testează.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: manual la revizuire

## NET-24 — Contractele evenimentelor evoluează aditiv
- Nivel: O
- Detalii: Contractele evenimentelor evoluează aditiv: un câmp nou are valoare implicită care înseamnă „lipsă” (`init`, `0`/`null`), iar consumatorul tratează mesajele publicate înainte de schimbare, rămase în outbox. Schimbarea de sens sau eliminarea unui câmp cere o versiune nouă a evenimentului.
- Motiv: Mesajele publicate înaintea schimbării sunt încă în outbox și trebuie să poată fi procesate.
- Sursă: DECIZIE-PROPRIE: revizuirea din 15.12.2026, validată de Aurelian
- Verificare: manual la revizuire

## Exemplu de caz de utilizare complet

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
