using System.Text.Json;
using Erp.Core.Contracts;
using Erp.Sales.Application.Invoices;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.EInvoices;

// Vanzari V5.3 (02.03, V5 3.7, 4.3, 5.1; decizia 2 din plan): e-Factura emisa. XML-ul UBL CIUS-RO din datele facturii validate, verificat local; fiecare
// trimitere e o incercare noua cu XML-ul ei (acelasi numar si aceeasi data). Fara portul Integrarilor, XML-ul se incarca manual in SPV, iar indexul si
// raspunsul ANAF se inregistreaza pe factura (acelasi punct de intrare pe care il vor folosi evenimentele EFacturaTrimisa/Validata/Respinsa). Corectia dupa
// respingere schimba doar datele nefiscale; valorile, cantitatile si cotele se corecteaza prin stornare (52550).

/// <summary>O incercare de incarcare (EInvoiceSubmission); XML-urile doar la cererea unei incercari anume.</summary>
public sealed record EInvoiceSubmissionDto(long Id, short Attempt, SalesEInvoiceStatus Status, long? UploadIndex, long? DownloadId, IReadOnlyList<string> Messages,
    DateTime CreatedAt, string CreatedByName, DateTime? SentAt, DateTime? RespondedAt, string? XmlContent, string? SignedXml);

/// <summary>XML-ul e-Factura al facturii (previzualizare din datele curente) si problemele gasite local.</summary>
public sealed record EInvoiceXml(string FileName, string Xml, IReadOnlyList<string> Errors);

/// <summary>Starea e-Factura dupa o actiune: starea facturii, incercarea si indexul de incarcare.</summary>
public sealed record EInvoiceState(long InvoiceId, SalesEInvoiceStatus Status, short Attempt, long? UploadIndex);

/// <summary>Rezultatul inregistrarii unui raspuns (sales.usp_EInvoice_SaveResponse).</summary>
public sealed record EInvoiceResponseSaved(string Number, short Attempt, SalesEInvoiceStatus Status, long? UploadIndex);

/// <summary>O factura trecuta in Intarziata.</summary>
public sealed record EInvoiceLate(long InvoiceId, string? Number, long? UploadIndex);

/// <summary>Corectia unei linii: codul articolului la client; cantitatea, pretul sau cota date si diferite de ale liniei sunt refuzate (52550).</summary>
public sealed record EInvoiceLineCorrection(long LineId, string? CustomerItemCode, decimal? Qty = null, decimal? UnitPrice = null, int? VatRateId = null);

/// <summary>Accesul la date al e-Facturii (sales.usp_EInvoice_*).</summary>
public interface IEInvoiceStore
{
    Task<EInvoiceSource?> GetSourceAsync(int companyId, long invoiceId, CancellationToken ct);

    /// <summary>Incercarea noua cu XML-ul ei; factura revine in „De trimis”. Validata de ANAF: 52551.</summary>
    Task<short> EnqueueAsync(int companyId, long invoiceId, string xml, int userId, CancellationToken ct);

    Task<EInvoiceResponseSaved> SaveResponseAsync(int companyId, long invoiceId, short? attempt, SalesEInvoiceStatus status, long? uploadIndex, long? downloadId,
        IReadOnlyList<string>? messages, string? signedXml, int userId, CancellationToken ct);

    Task<byte[]> CorrectAsync(int companyId, long invoiceId, string? buyerReference, IReadOnlyList<EInvoiceLineCorrection> lines, byte[] rowVersion, int userId,
        CancellationToken ct);

    Task<IReadOnlyList<EInvoiceSubmissionDto>> SubmissionsAsync(int companyId, long invoiceId, short? attempt, CancellationToken ct);

    Task<IReadOnlyList<EInvoiceLate>> MarkLateAsync(int companyId, DateOnly today, CancellationToken ct);
}

internal static class EInvoiceErrors
{
    public static ErpException NotFound() => new(ErpErrorKind.NotFound, "SALES_NOT_FOUND", "Factura nu există sau nu este validată.");

    public static ErpException AlreadyValid() =>
        new(ErpErrorKind.Conflict, "SALES_EINV_ALREADY_VALID", "Factura este deja validată de ANAF; nu se mai retrimite.");

    public static ErpException LocalInvalid(IReadOnlyList<string> errors) =>
        new(ErpErrorKind.Validation, "SALES_EINV_LOCAL_INVALID", "XML-ul e-Factura nu trece verificarea locală: " + string.Join(" ", errors));

    public static FacturaEFacturaStare Event(int companyId, Guid correlationId, long invoiceId, string? number, SalesEInvoiceStatus status, long? uploadIndex,
        IReadOnlyList<string>? messages) =>
        new(invoiceId, number, status, uploadIndex, messages ?? []) { CompanyId = companyId, CorrelationId = correlationId };

    public static string FileName(string? number) =>
        $"e-Factura_{string.Concat((number ?? "ciorna").Where(c => char.IsLetterOrDigit(c) || c is '-' or '_'))}.xml";

    /// <summary>Un XML e-Factura ca atasament Nucleu al facturii („Sales.Invoice”), cu numele curatat; o singura data pe nume.</summary>
    public static async Task AttachAsync(IAttachmentStore attachments, long invoiceId, string name, string xml, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(attachments);
        var file = $"e-Factura_{string.Concat(name.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_'))}.xml";
        // Acelasi raspuns inregistrat din nou nu dubleaza fisierul (raspunsurile sunt idempotente).
        if ((await attachments.ListAsync("Sales.Invoice", invoiceId, ct).ConfigureAwait(false)).Any(a => a.FileName == file))
        {
            return;
        }

        using var content = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(xml));
        await attachments.SaveAsync("Sales.Invoice", invoiceId, file, "application/xml", content, ct).ConfigureAwait(false);
    }
}

// ---------- Cereri ----------

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.EInvoiceView)]
public sealed record GetEInvoiceXml(long InvoiceId) : IQuery<EInvoiceXml>;

/// <summary>
/// „Valideaza la ANAF” (02.14, 4.5; V6): XML-ul facturii trimis serviciului public de validare, FCN pentru nota de credit UBL 381, FACT1 altfel. Problemele
/// locale se intorc fara apel. Interogare: apelul ANAF e sincron, fara tranzactie.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.EInvoiceView)]
public sealed record ValidateEInvoiceAtAnaf(long InvoiceId) : IQuery<Erp.Integrations.Contracts.EInvoiceValidation>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.EInvoiceView)]
public sealed record GetEInvoiceSubmissions(long InvoiceId) : IQuery<IReadOnlyList<EInvoiceSubmissionDto>>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.EInvoiceView)]
public sealed record GetEInvoiceSubmission(long InvoiceId, short Attempt) : IQuery<EInvoiceSubmissionDto>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.EInvoiceView)]
public sealed record GetEInvoiceIssues : IQuery<IReadOnlyList<EInvoiceIssueDto>>;

/// <summary>Trimite (sau retrimite dupa respingere) factura: XML-ul din datele curente, verificat local, ca incercare noua; prin port, daca exista.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.EInvoiceResubmit)]
[Audited("Sales.EInvoice.Submit")]
public sealed record SubmitEInvoice(long InvoiceId) : ICommand<EInvoiceState>;

/// <summary>Raspunsul SPV al ultimei incercari (sau al celei date): incarcata cu indexul, validata, respinsa cu mesajele, eroare de transmitere.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.EInvoiceResubmit)]
[Audited("Sales.EInvoice.Response")]
public sealed record RecordEInvoiceResponse(long InvoiceId, SalesEInvoiceStatus Status, long? UploadIndex = null, long? DownloadId = null,
    IReadOnlyList<string>? Messages = null, string? SignedXml = null, short? Attempt = null) : ICommand<EInvoiceState>;

/// <summary>Corectia datelor nefiscale dupa respingere (referinta cumparatorului, codul articolului la client); adresa se corecteaza pe partener.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.EInvoiceCorrect)]
[Audited("Sales.EInvoice.Correct")]
public sealed record CorrectEInvoice(long InvoiceId, string? BuyerReference, IReadOnlyList<EInvoiceLineCorrection>? Lines, byte[] RowVersion)
    : ICommand<SalesDocumentSaved>;

/// <summary>Jobul zilnic: facturile netrimise, respinse sau cu eroare trecute de termen devin Intarziate. Rulat in contextul de sistem.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.EInvoiceResubmit)]
public sealed record MarkLateEInvoices(DateOnly Today) : ICommand<int>;

public sealed class RecordEInvoiceResponseValidator : AbstractValidator<RecordEInvoiceResponse>
{
    public RecordEInvoiceResponseValidator()
    {
        RuleFor(x => x.InvoiceId).GreaterThan(0);
        RuleFor(x => x.Status).Must(s => s is SalesEInvoiceStatus.Sent or SalesEInvoiceStatus.Valid or SalesEInvoiceStatus.Rejected
            or SalesEInvoiceStatus.TransmissionError).WithMessage("Răspunsul e-Factura este: încărcată, validată, respinsă sau eroare de transmitere.");
        RuleFor(x => x.UploadIndex).NotNull().GreaterThan(0).When(x => x.Status == SalesEInvoiceStatus.Sent)
            .WithMessage("Indexul de încărcare SPV este obligatoriu.");
        RuleFor(x => x.Messages).NotEmpty().When(x => x.Status is SalesEInvoiceStatus.Rejected or SalesEInvoiceStatus.TransmissionError)
            .WithMessage("Mesajele ANAF sunt obligatorii la respingere sau eroare.");
    }
}

public sealed class CorrectEInvoiceValidator : AbstractValidator<CorrectEInvoice>
{
    public CorrectEInvoiceValidator()
    {
        RuleFor(x => x.InvoiceId).GreaterThan(0);
        RuleFor(x => x.RowVersion).NotEmpty();
        RuleFor(x => x.BuyerReference).MaximumLength(100);
        RuleForEach(x => x.Lines).ChildRules(l => l.RuleFor(c => c.CustomerItemCode).MaximumLength(50));
    }
}

// ---------- Handlere ----------

internal sealed class GetEInvoiceXmlHandler(IEInvoiceStore store, InvoiceSender sender, ICurrentContext context) : IQueryHandler<GetEInvoiceXml, EInvoiceXml>
{
    public async Task<EInvoiceXml> Handle(GetEInvoiceXml request, CancellationToken cancellationToken)
    {
        var source = await store.GetSourceAsync(context.CompanyId, request.InvoiceId, cancellationToken).ConfigureAwait(false) ?? throw EInvoiceErrors.NotFound();
        var (document, errors) = EInvoiceDocuments.Build(context.CompanyId, source);
        if (errors.Count == 0 && source.Header.Number is not null)
        {
            document = await sender.WithPdfAsync(document, source, cancellationToken).ConfigureAwait(false);
        }

        return new EInvoiceXml(EInvoiceErrors.FileName(document.Number), UblInvoiceWriter.Write(document), errors);
    }
}

internal sealed class ValidateEInvoiceAtAnafHandler(IEInvoiceStore store, InvoiceSender sender, ICurrentContext context,
    Erp.Integrations.Contracts.IEInvoiceXmlTools tools) : IQueryHandler<ValidateEInvoiceAtAnaf, Erp.Integrations.Contracts.EInvoiceValidation>
{
    public async Task<Erp.Integrations.Contracts.EInvoiceValidation> Handle(ValidateEInvoiceAtAnaf request, CancellationToken cancellationToken)
    {
        var source = await store.GetSourceAsync(context.CompanyId, request.InvoiceId, cancellationToken).ConfigureAwait(false) ?? throw EInvoiceErrors.NotFound();
        var (document, errors) = EInvoiceDocuments.Build(context.CompanyId, source);
        if (errors.Count > 0)
        {
            return new Erp.Integrations.Contracts.EInvoiceValidation(false, errors);
        }

        if (source.Header.Number is not null)
        {
            document = await sender.WithPdfAsync(document, source, cancellationToken).ConfigureAwait(false);
        }

        var standard = document.InvoiceTypeCode == UblInvoiceWriter.CreditNoteTypeCode
            ? Erp.Integrations.Contracts.EInvoiceStandard.Fcn : Erp.Integrations.Contracts.EInvoiceStandard.Fact1;
        return await tools.ValidateAsync(standard, UblInvoiceWriter.Write(document), cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class GetEInvoiceSubmissionsHandler(IEInvoiceStore store, ICurrentContext context)
    : IQueryHandler<GetEInvoiceSubmissions, IReadOnlyList<EInvoiceSubmissionDto>>
{
    public Task<IReadOnlyList<EInvoiceSubmissionDto>> Handle(GetEInvoiceSubmissions request, CancellationToken cancellationToken) =>
        store.SubmissionsAsync(context.CompanyId, request.InvoiceId, null, cancellationToken);
}

internal sealed class GetEInvoiceSubmissionHandler(IEInvoiceStore store, ICurrentContext context) : IQueryHandler<GetEInvoiceSubmission, EInvoiceSubmissionDto>
{
    public async Task<EInvoiceSubmissionDto> Handle(GetEInvoiceSubmission request, CancellationToken cancellationToken) =>
        (await store.SubmissionsAsync(context.CompanyId, request.InvoiceId, request.Attempt, cancellationToken).ConfigureAwait(false)).SingleOrDefault()
        ?? throw EInvoiceErrors.NotFound();
}

internal sealed class GetEInvoiceIssuesHandler(ISalesInvoiceQueries queries, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetEInvoiceIssues, IReadOnlyList<EInvoiceIssueDto>>
{
    public Task<IReadOnlyList<EInvoiceIssueDto>> Handle(GetEInvoiceIssues request, CancellationToken cancellationToken) =>
        queries.GetEInvoiceIssuesAsync(context.CompanyId, SalesDays.Today(time), cancellationToken);
}

internal sealed class SubmitEInvoiceHandler(EInvoiceSubmitter submitter, IAuditScope audit) : ICommandHandler<SubmitEInvoice, EInvoiceState>
{
    public async Task<EInvoiceState> Handle(SubmitEInvoice request, CancellationToken cancellationToken)
    {
        var (state, gateway) = await submitter.SubmitAsync(request.InvoiceId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Trimiterea manuală întoarce mereu starea.");
        audit.Describe("Sales.Invoice", request.InvoiceId, new { EInvoiceAttempt = state.Attempt, state.Status, Gateway = gateway });
        return state;
    }
}

/// <summary>
/// Trimiterea e-Factura a unei facturi validate (V5 3.7; 02.14 4.3, decizia 3): XML-ul UBL din datele curente, verificat local, ca incercare noua, atasat
/// facturii; prin portul Integrarilor cand firma are serviciul pornit (cererea intra in coada, in tranzactia curenta, fara HTTP). Apelata de „Trimite” si,
/// cu portul pornit, la validarea facturii si a notei de credit.
/// </summary>
public sealed class EInvoiceSubmitter(IEInvoiceStore store, IEInvoiceGateway gateway, IOutbox outbox, ICurrentContext context, IAttachmentStore attachments,
    InvoiceSender sender)
{
    /// <summary>Trimiterea ceruta de utilizator: erorile (validata, in asteptare, XML invalid) se intorc ca exceptii. Intoarce starea si daca a mers prin port.</summary>
    public Task<(EInvoiceState State, bool Gateway)?> SubmitAsync(long invoiceId, CancellationToken ct) => SubmitAsync(invoiceId, false, ct);

    /// <summary>
    /// La validare (02.14 4.3 pasul 1): doar cu portul pornit si factura „De trimis”; un XML cu probleme locale nu opreste validarea, factura ramane
    /// „De trimis” si apare in problemele e-Factura. Null cand nu s-a trimis nimic.
    /// </summary>
    public async Task<EInvoiceState?> SubmitOnValidationAsync(long invoiceId, CancellationToken ct) =>
        await gateway.IsEnabledAsync(context.CompanyId, ct).ConfigureAwait(false)
            ? (await SubmitAsync(invoiceId, true, ct).ConfigureAwait(false))?.State
            : null;

    private async Task<(EInvoiceState State, bool Gateway)?> SubmitAsync(long invoiceId, bool onValidation, CancellationToken ct)
    {
        var companyId = context.CompanyId;
        var source = await store.GetSourceAsync(companyId, invoiceId, ct).ConfigureAwait(false) ?? throw EInvoiceErrors.NotFound();
        var h = source.Header;
        if (h.Status == SalesInvoiceStatus.Draft || h.Number is null)
        {
            throw EInvoiceErrors.NotFound();
        }

        if (onValidation && h.EInvoiceStatus != SalesEInvoiceStatus.ToSend)
        {
            return null;
        }

        switch (h.EInvoiceStatus)
        {
            case SalesEInvoiceStatus.Valid:
                throw EInvoiceErrors.AlreadyValid();
            case SalesEInvoiceStatus.NotSent:
                throw new ErpException(ErpErrorKind.Conflict, "SALES_EINV_NOT_REQUIRED", "Factura nu se trimite în e-Factura (clientul este în afara regulii).");
            case SalesEInvoiceStatus.Sent:
                throw new ErpException(ErpErrorKind.Conflict, "SALES_EINV_PENDING",
                    "Factura este încărcată și așteaptă răspunsul ANAF; înregistrați răspunsul înainte de retrimitere.");
        }

        var (document, errors) = EInvoiceDocuments.Build(companyId, source);
        if (errors.Count > 0)
        {
            return onValidation ? null : throw EInvoiceErrors.LocalInvalid(errors);
        }

        document = await sender.WithPdfAsync(document, source, ct).ConfigureAwait(false);
        var xml = UblInvoiceWriter.Write(document);
        var attempt = await store.EnqueueAsync(companyId, h.Id, xml, context.UserId, ct).ConfigureAwait(false);
        // XML-ul trimis se pastreaza si ca atasament al facturii (V5 3.7 „Fisierele”, V5.5), cu retentia documentelor contabile.
        await EInvoiceErrors.AttachAsync(attachments, h.Id, $"{h.Number}_incercarea_{attempt}", xml, ct).ConfigureAwait(false);
        var state = new EInvoiceState(h.Id, SalesEInvoiceStatus.ToSend, attempt, null);
        var viaGateway = await gateway.IsEnabledAsync(companyId, ct).ConfigureAwait(false);
        if (viaGateway)
        {
            // Cu Integrarile cererea intra in coada (fara index): factura ramane „De trimis” pana la EFacturaTrimisa.
            var upload = await gateway.SubmitAsync(document, xml, attempt, ct).ConfigureAwait(false);
            if (upload.UploadIndex is { } index)
            {
                var saved = await store.SaveResponseAsync(companyId, h.Id, attempt, SalesEInvoiceStatus.Sent, index, null, null, null, context.UserId, ct)
                    .ConfigureAwait(false);
                state = new EInvoiceState(h.Id, saved.Status, saved.Attempt, saved.UploadIndex);
            }
        }

        await outbox.EnqueueAsync(EInvoiceErrors.Event(companyId, context.CorrelationId, h.Id, h.Number, state.Status, state.UploadIndex, null), ct)
            .ConfigureAwait(false);
        return (state, viaGateway);
    }
}

internal sealed class RecordEInvoiceResponseHandler(EInvoiceResponses responses, IAuditScope audit) : ICommandHandler<RecordEInvoiceResponse, EInvoiceState>
{
    public async Task<EInvoiceState> Handle(RecordEInvoiceResponse request, CancellationToken cancellationToken)
    {
        var state = await responses.ApplyAsync(request.InvoiceId, request.Attempt, request.Status, request.UploadIndex, request.DownloadId, request.Messages,
            request.SignedXml, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Invoice", request.InvoiceId, new { EInvoiceAttempt = state.Attempt, state.Status, state.UploadIndex, request.DownloadId });
        return state;
    }
}

/// <summary>
/// Raspunsul SPV al unei incercari (V5 3.7): starea incercarii si a facturii, XML-ul semnat atasat la validare, FacturaEFacturaStare. Acelasi punct de
/// intrare pentru inregistrarea manuala si pentru evenimentele Integrarilor (02.14, 5); idempotent pe incercare si stare.
/// </summary>
public sealed class EInvoiceResponses(IEInvoiceStore store, IOutbox outbox, ICurrentContext context, IAttachmentStore attachments)
{
    public async Task<EInvoiceState> ApplyAsync(long invoiceId, short? attempt, SalesEInvoiceStatus status, long? uploadIndex, long? downloadId,
        IReadOnlyList<string>? messages, string? signedXml, CancellationToken ct)
    {
        var clean = messages?.Where(m => !string.IsNullOrWhiteSpace(m)).Select(m => m.Trim()).ToList();
        var saved = await store.SaveResponseAsync(context.CompanyId, invoiceId, attempt, status, uploadIndex, downloadId, clean is { Count: > 0 } ? clean : null,
            signedXml, context.UserId, ct).ConfigureAwait(false);
        if (saved.Status == SalesEInvoiceStatus.Valid && !string.IsNullOrWhiteSpace(signedXml))
        {
            // XML-ul semnat de ANAF, atasat facturii (V5 3.7, V5.5).
            await EInvoiceErrors.AttachAsync(attachments, invoiceId, $"{saved.Number}_semnat_ANAF", signedXml, ct).ConfigureAwait(false);
        }

        await outbox.EnqueueAsync(EInvoiceErrors.Event(context.CompanyId, context.CorrelationId, invoiceId, saved.Number, saved.Status, saved.UploadIndex, clean), ct)
            .ConfigureAwait(false);
        return new EInvoiceState(invoiceId, saved.Status, saved.Attempt, saved.UploadIndex);
    }
}

internal sealed class CorrectEInvoiceHandler(IEInvoiceStore store, IInvoiceStore invoices, ICurrentContext context, IAuditScope audit, TimeProvider time)
    : ICommandHandler<CorrectEInvoice, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(CorrectEInvoice request, CancellationToken cancellationToken)
    {
        var invoice = await invoices.GetAsync(context.CompanyId, request.InvoiceId, context.UserId, SalesDays.Today(time), cancellationToken).ConfigureAwait(false)
            ?? throw EInvoiceErrors.NotFound();
        var lines = invoice.Lines.ToDictionary(l => l.Id);
        var changes = request.Lines ?? [];
        foreach (var c in changes)
        {
            if (!lines.TryGetValue(c.LineId, out var line))
            {
                throw EInvoiceErrors.NotFound();
            }

            if ((c.Qty is { } q && q != line.Qty) || (c.UnitPrice is { } p && p != line.UnitPrice) || (c.VatRateId is { } v && v != line.VatRateId))
            {
                throw new ErpException(ErpErrorKind.Conflict, "SALES_EINV_NOT_CORRECTABLE",
                    $"Linia {line.LineNo}: cantitatea, prețul sau cota nu se corectează după respingere; stornați factura și emiteți alta.");
            }
        }

        var rowVersion = await store.CorrectAsync(context.CompanyId, request.InvoiceId, request.BuyerReference, changes, request.RowVersion, context.UserId,
            cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Invoice", request.InvoiceId, new
        {
            EInvoiceCorrection = true,
            BuyerReference = new { Before = invoice.Header.BuyerReference, After = request.BuyerReference },
            Lines = changes.Select(c => new { c.LineId, Before = lines[c.LineId].CustomerItemCode, After = c.CustomerItemCode }),
        });
        return new SalesDocumentSaved(request.InvoiceId, rowVersion, []);
    }
}

internal sealed class MarkLateEInvoicesHandler(IEInvoiceStore store, IOutbox outbox, ICurrentContext context) : ICommandHandler<MarkLateEInvoices, int>
{
    public async Task<int> Handle(MarkLateEInvoices request, CancellationToken cancellationToken)
    {
        var late = await store.MarkLateAsync(context.CompanyId, request.Today, cancellationToken).ConfigureAwait(false);
        foreach (var l in late)
        {
            await outbox.EnqueueAsync(EInvoiceErrors.Event(context.CompanyId, context.CorrelationId, l.InvoiceId, l.Number, SalesEInvoiceStatus.Late, l.UploadIndex,
                null), cancellationToken).ConfigureAwait(false);
        }

        return late.Count;
    }
}

/// <summary>Mesajele unei incercari, din JSON-ul pastrat.</summary>
public static class EInvoiceMessages
{
    public static string? ToJson(IReadOnlyList<string>? messages) => messages is { Count: > 0 } ? JsonSerializer.Serialize(messages) : null;

    public static IReadOnlyList<string> FromJson(string? json) =>
        string.IsNullOrWhiteSpace(json) ? [] : JsonSerializer.Deserialize<List<string>>(json) ?? [];
}
