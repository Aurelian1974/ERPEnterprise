using System.Globalization;
using Erp.Core.Contracts;
using Erp.Sales.Application.Customers;
using Erp.Sales.Application.EInvoices;
using Erp.Sales.Application.Orders;
using Erp.Sales.Application.Quotes;
using Erp.Sales.Application.Settings;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.Invoices;

// Vanzari V5.6 (02.03, V5 3.2 pasul 6, 3.7 „Fisierele”, 3.10, 5.1): PDF-ul facturii, trimiterea pe email (la validare, dupa setarea firmei si a clientului,
// sau la cerere), jurnalul trimiterilor, FacturaTrimisaEmail si PDF-ul pastrat ca atasament al facturii. Emailul pleaca din outbox dupa commit.

/// <summary>PDF-ul facturii: datele facturii (liniile, TVA-ul, scadentele) si partile, cum intra si in e-Factura (adresele, IBAN-ul).</summary>
public interface IInvoicePrinter
{
    byte[] Print(SalesInvoiceDetail invoice, EInvoiceSource parties);
}

/// <summary>Trimite factura validata pe email (adresa data, InvoiceEmail din conditiile clientului sau emailul partenerului) ori o marcheaza predata manual.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceValidate)]
[Audited("Sales.Invoice.SendEmail")]
public sealed record SendInvoiceEmail(long Id, SendChannel? Channel = null, string? Recipient = null) : ICommand<InvoiceState>;

/// <summary>PDF-ul facturii, asa cum ar pleca acum (ciorna are mentiunea ca nu este document fiscal).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceView)]
public sealed record GetInvoicePdf(long Id) : IQuery<SalesOrderPdf>;

/// <summary>Trimiterile facturii catre client, cea mai recenta prima.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceView)]
public sealed record GetInvoiceSends(long Id) : IQuery<IReadOnlyList<SalesDocumentSendDto>>;

public sealed class SendInvoiceEmailValidator : AbstractValidator<SendInvoiceEmail>
{
    public SendInvoiceEmailValidator() => RuleFor(x => x.Recipient).OptionalRecipient();
}

public static class InvoiceFiles
{
    public static string PdfName(string? number) => $"Factura {(number ?? "ciorna").Replace('/', '-')}.pdf";
}

/// <summary>Construirea PDF-ului facturii si trimiterea lui; folosit de validare (EmailOnValidation), de SendInvoiceEmail si de e-Factura (PDF-ul in UBL).</summary>
public sealed class InvoiceSender(IInvoiceStore store, IEInvoiceStore einvoices, IInvoicePrinter printer, ISalesDocumentSendStore sends,
    ICustomerTermsStore terms, ISalesSettingsStore salesSettings, ISalesInvoicingSettingsStore settings, IAttachmentStore attachments, IEmailOutbox email, IOutbox outbox,
    ICurrentContext context, TimeProvider time)
{
    private static readonly CultureInfo Romanian = CultureInfo.GetCultureInfo("ro-RO");

    /// <summary>PDF-ul facturii date (ciorna sau validata).</summary>
    public async Task<SalesOrderPdf> PdfAsync(SalesInvoiceDetail invoice, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        var parties = await einvoices.GetSourceAsync(context.CompanyId, invoice.Header.Id, ct).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
        return new SalesOrderPdf(InvoiceFiles.PdfName(invoice.Header.Number), printer.Print(invoice, parties));
    }

    public async Task<SalesOrderPdf> PdfAsync(long id, CancellationToken ct)
    {
        var invoice = await store.GetAsync(context.CompanyId, id, context.UserId, SalesDays.Today(time), ct).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
        return await PdfAsync(invoice, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// La validare (V5 3.2 pasul 6): PDF-ul pleaca daca EmailOnValidation al firmei e pornit, clientul nu l-a oprit si exista o adresa (InvoiceEmail
    /// sau emailul partenerului). Fara adresa, factura ramane netrimisa (se trimite din fisa). Intoarce versiunea noua cand a trimis.
    /// </summary>
    public async Task<InvoiceState?> SendOnValidationAsync(long id, CancellationToken ct)
    {
        var companyId = context.CompanyId;
        // O firma fara setari de vanzari inca (evenimentul FirmaModificata neconsumat) le primeste aici, altfel validarea ar cadea cu 500.
        await salesSettings.EnsureAsync(companyId, context.UserId, ct).ConfigureAwait(false);
        if (!(await settings.GetAsync(companyId, ct).ConfigureAwait(false)).EmailOnValidation)
        {
            return null;
        }

        var invoice = await store.GetAsync(companyId, id, 0, SalesDays.Today(time), ct).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
        var customer = await terms.GetAsync(companyId, invoice.Header.PartnerId, ct).ConfigureAwait(false);
        if (customer.EmailOnValidation == false)
        {
            return null;
        }

        var parties = await einvoices.GetSourceAsync(companyId, id, ct).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
        var to = Recipient(null, customer, parties);
        return to is null ? null : await SendAsync(invoice, parties, SendChannel.Email, to, ct).ConfigureAwait(false);
    }

    /// <summary>Trimiterea la cerere (SendInvoiceEmail): doar factura validata (52201); pe email cere o adresa (SALES_CONTACT_INVALID).</summary>
    public async Task<InvoiceState> SendAsync(long id, SendChannel? channel, string? recipient, CancellationToken ct)
    {
        var companyId = context.CompanyId;
        var invoice = await store.GetAsync(companyId, id, context.UserId, SalesDays.Today(time), ct).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
        if (invoice.Header.Status is SalesInvoiceStatus.Draft or SalesInvoiceStatus.Cancelled || invoice.Header.Number is null)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_DOCUMENT_LOCKED", "Se trimite doar o factură validată.");
        }

        var customer = await terms.GetAsync(companyId, invoice.Header.PartnerId, ct).ConfigureAwait(false);
        var parties = await einvoices.GetSourceAsync(companyId, id, ct).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
        var to = Recipient(recipient, customer, parties);
        var how = channel ?? (to is null ? SendChannel.Manual : SendChannel.Email);
        if (how == SendChannel.Email && to is null)
        {
            throw new ErpException(ErpErrorKind.Validation, "SALES_CONTACT_INVALID",
                "Clientul nu are adresă de email pentru facturi; completați-o sau predați factura manual.");
        }

        return await SendAsync(invoice, parties, how, to, ct).ConfigureAwait(false);
    }

    private async Task<InvoiceState> SendAsync(SalesInvoiceDetail invoice, EInvoiceSource parties, SendChannel how, string? to, CancellationToken ct)
    {
        var companyId = context.CompanyId;
        var h = invoice.Header;
        var number = h.Number!;
        // PDF-ul trimis se pastreaza ca atasament al facturii (V5 3.7), cu retentia documentelor contabile.
        int attachmentId;
        using (var pdf = new MemoryStream(printer.Print(invoice, parties), writable: false))
        {
            attachmentId = await attachments.SaveAsync(SalesDocumentTypes.Invoice, h.Id, InvoiceFiles.PdfName(number), "application/pdf", pdf, ct)
                .ConfigureAwait(false);
        }

        if (how == SendChannel.Email)
        {
            // XML-ul semnat de ANAF, daca a venit deja, pleaca impreuna cu PDF-ul (V5 3.7 „Fisierele”).
            var signed = (await attachments.ListAsync(SalesDocumentTypes.Invoice, h.Id, ct).ConfigureAwait(false))
                .Where(a => a.FileName.EndsWith("_semnat_ANAF.xml", StringComparison.Ordinal)).OrderByDescending(a => a.Id).Select(a => a.Id).Take(1);
            var due = h.AmountDue > 0 ? $" Vă rugăm să efectuați plata până la {h.DueDate.ToString("dd.MM.yyyy", Romanian)}, cu numărul facturii în detaliile plății." : string.Empty;
            var body = $"""
                Stimați parteneri,

                Vă transmitem atașat factura {number} din {h.DocDate.ToString("dd.MM.yyyy", Romanian)}, în valoare de {h.TotalAmount.ToString("N2", Romanian)} {h.CurrencyCode}.{due}

                Cu stimă,
                {parties.Seller.Name}
                """;
            await email.EnqueueAsync(new EmailRequest(to!, null, $"Factura {number} · {parties.Seller.Name}", body, false, [attachmentId, .. signed],
                SalesDocumentTypes.Invoice, h.Id), ct).ConfigureAwait(false);
        }

        var sent = await sends.MarkSentAsync(companyId, SalesDocumentType.SalesInvoice, h.Id, how, how == SendChannel.Email ? to : null, attachmentId,
            context.UserId, ct).ConfigureAwait(false);
        if (how == SendChannel.Email)
        {
            await outbox.EnqueueAsync(new FacturaTrimisaEmail(h.Id, number, h.PartnerId, to!, time.GetUtcNow().UtcDateTime)
                { CompanyId = companyId, CorrelationId = context.CorrelationId }, ct).ConfigureAwait(false);
        }

        return new InvoiceState(h.Id, number, (SalesInvoiceStatus)sent.Status, sent.RowVersion, []);
    }

    /// <summary>
    /// PDF-ul facturii in UBL (AdditionalDocumentReference) cand EInvoiceAttachPdf al firmei e pornit (V5 3.10); altfel documentul ramane neschimbat.
    /// </summary>
    public async Task<EInvoiceDocumentDto> WithPdfAsync(EInvoiceDocumentDto document, EInvoiceSource parties, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (!(await settings.GetAsync(context.CompanyId, ct).ConfigureAwait(false)).EInvoiceAttachPdf)
        {
            return document;
        }

        var invoice = await store.GetAsync(context.CompanyId, document.InvoiceId, 0, SalesDays.Today(time), ct).ConfigureAwait(false)
            ?? throw InvoiceErrors.NotFound();
        return document with { Pdf = new EInvoiceAttachmentDto(InvoiceFiles.PdfName(document.Number), "application/pdf", printer.Print(invoice, parties)) };
    }

    private static string? Recipient(string? given, CustomerTermsDetail customer, EInvoiceSource parties) =>
        new[] { given, customer.InvoiceEmail, parties.Buyer.Email }.Select(v => v?.Trim()).FirstOrDefault(v => !string.IsNullOrEmpty(v));
}

internal sealed class SendInvoiceEmailHandler(InvoiceSender sender, IAuditScope audit) : ICommandHandler<SendInvoiceEmail, InvoiceState>
{
    public async Task<InvoiceState> Handle(SendInvoiceEmail request, CancellationToken cancellationToken)
    {
        var state = await sender.SendAsync(request.Id, request.Channel, request.Recipient, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Invoice", request.Id, new { Sent = true, request.Channel, request.Recipient });
        return state;
    }
}

internal sealed class GetInvoicePdfHandler(InvoiceSender sender) : IQueryHandler<GetInvoicePdf, SalesOrderPdf>
{
    public Task<SalesOrderPdf> Handle(GetInvoicePdf request, CancellationToken cancellationToken) => sender.PdfAsync(request.Id, cancellationToken);
}

internal sealed class GetInvoiceSendsHandler(IInvoiceStore store, ISalesDocumentSendStore sends, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetInvoiceSends, IReadOnlyList<SalesDocumentSendDto>>
{
    public async Task<IReadOnlyList<SalesDocumentSendDto>> Handle(GetInvoiceSends request, CancellationToken cancellationToken)
    {
        _ = await store.GetAsync(context.CompanyId, request.Id, context.UserId, SalesDays.Today(time), cancellationToken).ConfigureAwait(false)
            ?? throw InvoiceErrors.NotFound();
        return await sends.ListAsync(context.CompanyId, SalesDocumentType.SalesInvoice, request.Id, cancellationToken).ConfigureAwait(false);
    }
}
