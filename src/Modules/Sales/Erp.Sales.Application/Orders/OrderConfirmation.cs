using System.Globalization;
using Erp.Core.Contracts;
using Erp.Sales.Application.Quotes;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.Orders;

// Vanzari V3.3 (02.03, V3 3.7): confirmarea comenzii trimisa clientului (PDF si email), jurnalul trimiterilor si instiintarea la anulare.

/// <summary>O trimitere a unui document catre client (oferta 1, comanda 2, proforma 3).</summary>
public sealed record SalesDocumentSendDto(long Id, short Revision, SendChannel Channel, string? Recipient, DateTime SentAt, int SentBy, string SentByName,
    int? AttachmentId);

/// <summary>Jurnalul trimiterilor documentelor de vanzare (sales.SalesDocumentSend), comun comenzii si proformei.</summary>
public interface ISalesDocumentSendStore
{
    /// <summary>Scrie trimiterea fara schimbarea starii; documentul primeste o versiune noua.</summary>
    Task<(long Id, string? Number, byte Status, short Revision, byte[] RowVersion)> MarkSentAsync(int companyId, SalesDocumentType documentType, long id,
        SendChannel channel, string? recipient, int? attachmentId, int userId, CancellationToken ct);

    Task<IReadOnlyList<SalesDocumentSendDto>> ListAsync(int companyId, SalesDocumentType documentType, long id, CancellationToken ct);
}

public interface IOrderPrinter
{
    byte[] Print(SalesOrderDetail order, CompanySnapshotDto company);
}

/// <summary>PDF-ul confirmarii comenzii, asa cum ar pleca acum.</summary>
public sealed record SalesOrderPdf(string FileName, byte[] Content);

/// <summary>
/// Trimite confirmarea comenzii la client (V3 3.7): PDF-ul confirmarii (numarul, revizia, datele promise) atasat comenzii, emailul prin outbox-ul Nucleului
/// la adresa data sau la cea a clientului; fara adresa, predare manuala (Channel 3). Doar comanda confirmata (52201).
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.OrderConfirm)]
[Audited("Sales.Order.SendConfirmation")]
public sealed record SendOrderConfirmation(long Id, SendChannel? Channel, string? Recipient) : ICommand<SalesOrderState>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.OrderView)]
public sealed record GetSalesOrderPdf(long Id) : IQuery<SalesOrderPdf>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.OrderView)]
public sealed record GetSalesOrderSends(long Id) : IQuery<IReadOnlyList<SalesDocumentSendDto>>;

/// <summary>Destinatarul scris la trimiterea unui document (R133, R167): lipsa = adresa documentului sau a clientului; altfel numai adresa, fara nume in fata.</summary>
internal static class RecipientRules
{
    public static IRuleBuilderOptions<T, string?> OptionalRecipient<T>(this IRuleBuilder<T, string?> rule) =>
        rule.MaximumLength(254).Must(value => string.IsNullOrWhiteSpace(value) || EmailAddresses.IsValid(value)).WithMessage("Adresa de email nu este validă.");
}

public sealed class SendOrderConfirmationValidator : AbstractValidator<SendOrderConfirmation>
{
    public SendOrderConfirmationValidator() => RuleFor(x => x.Recipient).OptionalRecipient();
}

internal static class OrderFiles
{
    public static string Name(string number, short revision) =>
        revision == 0 ? $"Confirmare comanda {number.Replace('/', '-')}.pdf" : $"Confirmare comanda {number.Replace('/', '-')} revizia {revision}.pdf";
}

/// <summary>Trimiterea confirmarii (V3 3.7) si instiintarea de anulare catre ultima adresa la care a plecat confirmarea.</summary>
public sealed class OrderConfirmationSender(ISalesOrderStore store, IQuoteStore quotes, IOrderPrinter printer, ISalesDocumentSendStore sends,
    IAttachmentStore attachments, IEmailOutbox email, ICompanyDirectory companies, ICurrentContext context, TimeProvider time)
{
    private static readonly CultureInfo Romanian = CultureInfo.GetCultureInfo("ro-RO");

    public async Task<SalesOrderState> SendAsync(long id, SendChannel? channel, string? recipient, CancellationToken ct)
    {
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        var order = await store.GetAsync(companyId, id, context.UserId, today, ct).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        var h = order.Header;
        if (h.Status is not (SalesOrderStatus.Confirmed or SalesOrderStatus.Closed) || h.Number is null)
        {
            throw OrderErrors.Locked("Se trimite confirmarea doar pentru o comandă confirmată.");
        }

        var to = string.IsNullOrWhiteSpace(recipient)
            ? (await quotes.LoadLineDataAsync(companyId, h.PartnerId, h.DocDate, [], ct).ConfigureAwait(false)).Partner?.Email
            : recipient.Trim();
        var how = channel ?? (string.IsNullOrWhiteSpace(to) ? SendChannel.Manual : SendChannel.Email);
        if (how == SendChannel.Email && string.IsNullOrWhiteSpace(to))
        {
            throw new ErpException(ErpErrorKind.Validation, "SALES_CONTACT_INVALID", "Clientul nu are adresă de email; completați-o sau predați confirmarea manual.");
        }

        var company = await companies.GetAtAsync(companyId, h.DocDate, ct).ConfigureAwait(false);
        int attachmentId;
        using (var pdf = new MemoryStream(printer.Print(order, company), writable: false))
        {
            attachmentId = await attachments.SaveAsync(SalesDocumentTypes.Order, id, OrderFiles.Name(h.Number, h.Revision), "application/pdf", pdf, ct)
                .ConfigureAwait(false);
        }

        if (how == SendChannel.Email)
        {
            var reference = h.CustomerOrderRef is null ? string.Empty : $" (comanda dumneavoastră {h.CustomerOrderRef})";
            var revised = h.Revision == 0 ? string.Empty : $" Revizia {h.Revision} înlocuiește confirmarea anterioară.";
            var body = $"""
                Stimați parteneri,

                Vă confirmăm comanda {h.Number}{reference} din {h.DocDate.ToString("dd.MM.yyyy", Romanian)}. Găsiți atașat confirmarea, cu datele de livrare promise.{revised}

                Cu stimă,
                {h.SalesAgentName ?? h.CreatedByName}
                {company.Name}
                """;
            var subject = h.Revision == 0 ? $"Confirmare comandă {h.Number} · {company.Name}" : $"Confirmare comandă {h.Number}, revizia {h.Revision} · {company.Name}";
            await email.EnqueueAsync(new EmailRequest(to!, null, subject, body, false, [attachmentId], SalesDocumentTypes.Order, id), ct).ConfigureAwait(false);
        }

        var state = await sends.MarkSentAsync(companyId, SalesDocumentType.SalesOrder, id, how, how == SendChannel.Email ? to : null, attachmentId, context.UserId, ct)
            .ConfigureAwait(false);
        return new SalesOrderState(state.Id, state.Number, (SalesOrderStatus)state.Status, state.Revision, state.RowVersion);
    }

    /// <summary>Instiintarea de anulare (V3 4.8): doar daca o confirmare a plecat pe email; la aceeasi adresa.</summary>
    public async Task NotifyCancelledAsync(SalesOrderDetail order, string reason, CancellationToken ct)
    {
        var h = order.Header;
        var last = (await sends.ListAsync(context.CompanyId, SalesDocumentType.SalesOrder, h.Id, ct).ConfigureAwait(false))
            .FirstOrDefault(s => s.Channel == SendChannel.Email && s.Recipient is not null);
        if (last is null || h.Number is null)
        {
            return;
        }

        var company = await companies.GetAtAsync(context.CompanyId, h.DocDate, ct).ConfigureAwait(false);
        var reference = h.CustomerOrderRef is null ? string.Empty : $" (comanda dumneavoastră {h.CustomerOrderRef})";
        var body = $"""
            Stimați parteneri,

            Vă anunțăm că am anulat comanda {h.Number}{reference} din {h.DocDate.ToString("dd.MM.yyyy", Romanian)}. Motivul: {reason}.

            Pentru detalii, vă rugăm să răspundeți la acest mesaj.

            Cu stimă,
            {h.SalesAgentName ?? h.CreatedByName}
            {company.Name}
            """;
        await email.EnqueueAsync(new EmailRequest(last.Recipient!, null, $"Anulare comandă {h.Number} · {company.Name}", body, false, [], SalesDocumentTypes.Order,
            h.Id), ct).ConfigureAwait(false);
    }
}

internal sealed class SendOrderConfirmationHandler(OrderConfirmationSender sender, IAuditScope audit) : ICommandHandler<SendOrderConfirmation, SalesOrderState>
{
    public async Task<SalesOrderState> Handle(SendOrderConfirmation request, CancellationToken cancellationToken)
    {
        var state = await sender.SendAsync(request.Id, request.Channel, request.Recipient, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Order", request.Id, new { ConfirmationSent = true, request.Channel, state.Revision });
        return state;
    }
}

internal sealed class GetSalesOrderPdfHandler(ISalesOrderStore store, IOrderPrinter printer, ICompanyDirectory companies, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetSalesOrderPdf, SalesOrderPdf>
{
    public async Task<SalesOrderPdf> Handle(GetSalesOrderPdf request, CancellationToken cancellationToken)
    {
        var order = await store.GetAsync(context.CompanyId, request.Id, context.UserId, SalesDays.Today(time), cancellationToken).ConfigureAwait(false)
            ?? throw OrderErrors.NotFound();
        var company = await companies.GetAtAsync(context.CompanyId, order.Header.DocDate, cancellationToken).ConfigureAwait(false);
        return new SalesOrderPdf(OrderFiles.Name(order.Header.Number ?? "ciorna", order.Header.Revision), printer.Print(order, company));
    }
}

internal sealed class GetSalesOrderSendsHandler(ISalesOrderStore store, ISalesDocumentSendStore sends, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetSalesOrderSends, IReadOnlyList<SalesDocumentSendDto>>
{
    public async Task<IReadOnlyList<SalesDocumentSendDto>> Handle(GetSalesOrderSends request, CancellationToken cancellationToken)
    {
        _ = await store.GetAsync(context.CompanyId, request.Id, context.UserId, SalesDays.Today(time), cancellationToken).ConfigureAwait(false)
            ?? throw OrderErrors.NotFound();
        return await sends.ListAsync(context.CompanyId, SalesDocumentType.SalesOrder, request.Id, cancellationToken).ConfigureAwait(false);
    }
}
