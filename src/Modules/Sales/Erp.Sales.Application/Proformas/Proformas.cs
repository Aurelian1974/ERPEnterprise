using Erp.Core.Contracts;
using Erp.Sales.Application.Orders;
using Erp.Sales.Application.Quotes;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.Proformas;

// Vanzari V3.3 (02.03, V3 3.11): proforma integrala sau de avans, din comanda (PF-CV), din oferta (PF-OV) sau fara sursa (PF-MAN), emiterea (seria PF),
// trimiterea, anularea si incasarile legate (automat din IncasareInregistrata sau manual) care ridica AdvanceHold-ul comenzii.

public sealed record ProformaLineInput(int ItemVariantId, int? UomId, decimal Qty, decimal UnitPrice, string? Description);

/// <summary>
/// Ciorna proformei (V3 3.11). Integrala: liniile deschise ale comenzii, liniile principale (sau acceptate) ale ofertei ori liniile scrise (PF-MAN). Avans:
/// procentul sau suma cu TVA din sursa, repartizate pe cotele de TVA ale sursei proportional cu valoarea (V3-A10); avansurile sursei nu depasesc totalul ei
/// (52219). Scadenta implicita: data + ProformaDueDays. Proforma emisa nu se mai modifica (52220).
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ProformaEdit)]
[Audited("Sales.Proforma.Save")]
public sealed record SaveProforma(long? Id, int? TransactionTypeId, DateOnly DocDate, ProformaKind Kind, int PartnerId, long? SalesOrderId, long? SalesQuoteId,
    decimal? AdvancePct, decimal? AdvanceAmount, string? CurrencyCode, DateOnly? DueDate, string? Email, string? Note, IReadOnlyList<ProformaLineInput>? Lines,
    byte[]? RowVersion) : ICommand<SalesDocumentSaved>;

/// <summary>Emite proforma (numarul din seria PF, ProformaEmisa); cu adresa de email, o trimite si clientului.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ProformaIssue)]
[Audited("Sales.Proforma.Issue")]
public sealed record IssueProforma(long Id, byte[] RowVersion) : ICommand<ProformaState>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ProformaIssue)]
[Audited("Sales.Proforma.Send")]
public sealed record SendProforma(long Id, SendChannel? Channel, string? Recipient) : ICommand<ProformaState>;

/// <summary>Anuleaza proforma in ciorna sau emisa, fara incasari legate (52221).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ProformaCancel)]
[Audited("Sales.Proforma.Cancel")]
public sealed record CancelProforma(long Id, string? Note, byte[] RowVersion) : ICommand<ProformaState>;

/// <summary>Leaga manual o incasare nealocata a clientului (din F3) de proforma emisa.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ProformaLinkPayment)]
[Audited("Sales.Proforma.LinkPayment")]
public sealed record LinkProformaPayment(long Id, string SourceModule, long SourceDocumentId, long SourceLineId, string? Number, DateOnly PaymentDate,
    decimal Amount, decimal AmountRon) : ICommand<ProformaState>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ProformaLinkPayment)]
[Audited("Sales.Proforma.UnlinkPayment")]
public sealed record UnlinkProformaPayment(long Id, long PaymentId) : ICommand<ProformaState>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ProformaView)]
public sealed record GetProformas(ProformaStatus? Status, int? PartnerId, long? SalesOrderId, string? Search) : IQuery<IReadOnlyList<ProformaRow>>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ProformaView)]
public sealed record GetProforma(long Id) : IQuery<ProformaDetail>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ProformaView)]
public sealed record GetProformaPdf(long Id) : IQuery<SalesOrderPdf>;

public sealed record ProformaState(long Id, string? Number, ProformaStatus Status, byte[] RowVersion);

public sealed record ProformaRow(long Id, string? Number, DateOnly DocDate, DateOnly DueDate, ProformaKind Kind, int PartnerId, string PartnerName, long? SalesOrderId,
    string? SalesOrderNumber, string CurrencyCode, decimal TotalAmount, decimal PaidAmount, ProformaStatus Status);

public sealed record ProformaHeaderDto(long Id, string? Number, DateOnly DocDate, DateOnly DueDate, int TransactionTypeId, string TransactionCode, ProformaKind Kind,
    int PartnerId, string PartnerName, long? SalesOrderId, string? SalesOrderNumber, long? SalesQuoteId, string? SalesQuoteNumber, decimal? AdvancePct,
    decimal? AdvanceAmount, string CurrencyCode, decimal ExchangeRate, decimal NetAmount, decimal VatAmount, decimal TotalAmount, decimal TotalAmountRon,
    decimal PaidAmount, ProformaStatus Status, string? Email, string? Note, DateTime? IssuedAt, DateTime? CancelledAt, string? CancelNote, int CreatedBy,
    string CreatedByName, byte[] RowVersion);

public sealed record ProformaLineDto(long Id, short LineNo, long? SourceLineId, int? ItemVariantId, int? ItemId, string? VariantCode, int? UomId, string? UomCode,
    decimal? Qty, decimal? UnitPrice, string Description, int? VatRateId, decimal VatPercent, decimal NetAmount, decimal VatAmount);

public sealed record ProformaDetail(ProformaHeaderDto Header, IReadOnlyList<ProformaLineDto> Lines, IReadOnlyList<ProformaPaymentDto> Payments);

// ---------- Ce scrie aplicatia ----------

public sealed record ProformaLineSave(short LineNo, long? SourceLineId, int? ItemVariantId, int? UomId, decimal? Qty, decimal? UnitPrice, string Description,
    int? VatRateId, decimal VatPercent, decimal NetAmount, decimal VatAmount);

public sealed record ProformaSave(long? Id, int TransactionTypeId, DateOnly DocDate, DateOnly DueDate, ProformaKind Kind, int PartnerId, long? SalesOrderId,
    long? SalesQuoteId, decimal? AdvancePct, decimal? AdvanceAmount, string CurrencyCode, decimal ExchangeRate, decimal NetAmount, decimal VatAmount,
    decimal TotalAmount, decimal TotalAmountRon, string? Email, string? Note, IReadOnlyList<ProformaLineSave> Lines, byte[]? RowVersion);

public sealed record ProformaPaymentWrite(string SourceModule, long SourceDocumentId, long SourceLineId, string? Number, DateOnly PaymentDate, decimal Amount,
    decimal AmountRon, byte MatchedBy);

/// <summary>Rezultatul legarii unei incasari: starea proformei si daca a fost ridicat AdvanceHold-ul comenzii.</summary>
public sealed record ProformaPaymentResult(ProformaState State, long? SalesOrderId, bool AdvanceReleased);

public interface ISalesProformaStore
{
    Task<(long Id, byte[] RowVersion)> SaveAsync(int companyId, ProformaSave proforma, int userId, CancellationToken ct);

    Task<ProformaDetail?> GetAsync(int companyId, long id, int userId, DateOnly today, CancellationToken ct);

    Task<IReadOnlyList<ProformaRow>> ListAsync(int companyId, GetProformas query, int userId, DateOnly today, CancellationToken ct);

    /// <summary>@Action 1 emitere (cu numarul) · 2 anulare.</summary>
    Task<ProformaState> SetStatusAsync(int companyId, long id, byte action, string? number, string? note, byte[]? rowVersion, int userId, CancellationToken ct);

    Task<ProformaPaymentResult> LinkAsync(int companyId, long id, ProformaPaymentWrite payment, int userId, CancellationToken ct);

    Task<ProformaPaymentResult> UnlinkAsync(int companyId, long id, long paymentId, int userId, CancellationToken ct);

    /// <summary>Proforma emisa a clientului al carei numar apare in referinta incasarii: id, moneda si cursul.</summary>
    Task<(long Id, string CurrencyCode, decimal ExchangeRate)?> FindByReferenceAsync(int companyId, int partnerId, string reference, CancellationToken ct);

    Task<IReadOnlyList<long>> OpenForOrderAsync(int companyId, long salesOrderId, CancellationToken ct);
}

public interface IProformaPrinter
{
    byte[] Print(ProformaDetail proforma, CompanySnapshotDto company);
}

/// <summary>O cota de TVA a sursei: valoarea neta si TVA-ul (pentru avans).</summary>
public sealed record VatGroup(int? VatRateId, decimal VatPercent, decimal NetAmount, decimal VatAmount);

/// <summary>
/// Repartizarea avansului pe cotele de TVA ale sursei (V3 3.11, V3-A10): cu procent, pe fiecare cota neta = rotunjit(neta cotei × procent), TVA =
/// rotunjit(neta × cota); cu suma (cu TVA), proportional cu totalul cu TVA al fiecarei cote, ultima cota primind restul ca suma sa iasa exact.
/// </summary>
public static class AdvanceSplitter
{
    public static IReadOnlyList<VatGroup> Split(IReadOnlyList<VatGroup> source, decimal? pct, decimal? amount, int decimals, MidpointRounding rounding)
    {
        ArgumentNullException.ThrowIfNull(source);
        decimal R(decimal v) => PrecisionRounding.Round(v, decimals, rounding);
        var groups = source.Where(g => g.NetAmount != 0).OrderBy(g => g.VatPercent).ToList();
        if (pct is { } p)
        {
            return [.. groups.Select(g => { var net = R(g.NetAmount * p / 100m); return g with { NetAmount = net, VatAmount = R(net * g.VatPercent / 100m) }; })];
        }

        var total = groups.Sum(g => g.NetAmount + g.VatAmount);
        var wanted = amount ?? 0m;
        var result = new List<VatGroup>();
        var allocated = 0m;
        for (var i = 0; i < groups.Count; i++)
        {
            var g = groups[i];
            var share = i == groups.Count - 1 ? wanted - allocated : R((g.NetAmount + g.VatAmount) * wanted / total);
            var net = R(share / (1 + g.VatPercent / 100m));
            result.Add(g with { NetAmount = net, VatAmount = share - net });
            allocated += share;
        }

        return result;
    }
}

internal static class ProformaErrors
{
    public static ErpException NotFound() => new(ErpErrorKind.NotFound, "SALES_NOT_FOUND", "Proforma nu există sau nu este în portofoliul dumneavoastră.");

    public static string FileName(string? number) => $"Proforma {(number ?? "ciorna").Replace('/', '-')}.pdf";
}

public sealed class SaveProformaValidator : AbstractValidator<SaveProforma>
{
    public SaveProformaValidator()
    {
        RuleFor(x => x.PartnerId).GreaterThan(0);
        RuleFor(x => x).Must(x => x.SalesOrderId is null || x.SalesQuoteId is null).WithMessage("Proforma are cel mult un document sursă.");
        RuleFor(x => x).Must(x => x.Kind == ProformaKind.Full || x.SalesOrderId is not null || x.SalesQuoteId is not null)
            .WithMessage("Proforma de avans se face dintr-o comandă sau o ofertă.");
        RuleFor(x => x).Must(x => x.Kind == ProformaKind.Full || (x.AdvancePct is > 0 and <= 100) ^ (x.AdvanceAmount is > 0))
            .WithMessage("Avansul are fie un procent (0–100], fie o sumă pozitivă.");
        RuleFor(x => x).Must(x => x.SalesOrderId is not null || x.SalesQuoteId is not null || x.Lines is { Count: > 0 })
            .WithMessage("Proforma fără sursă cere cel puțin o linie.");
        RuleForEach(x => x.Lines).Must(l => l.Qty > 0 && l.UnitPrice >= 0).WithMessage("Liniile au cantitate pozitivă și preț.");
        RuleFor(x => x.Email).MaximumLength(254).Must(EmailAddresses.IsValid).When(x => !string.IsNullOrWhiteSpace(x.Email))
            .WithMessage("Adresa de email nu este validă.");
        RuleFor(x => x.Note).MaximumLength(1000);
        RuleFor(x => x).Must(x => x.DueDate is null || x.DueDate >= x.DocDate).WithMessage("Scadența nu poate fi înaintea datei proformei.");
        RuleFor(x => x.RowVersion).NotEmpty().When(x => x.Id is not null);
    }
}

public sealed class SendProformaValidator : AbstractValidator<SendProforma>
{
    public SendProformaValidator() => RuleFor(x => x.Recipient).OptionalRecipient();
}

public sealed class LinkProformaPaymentValidator : AbstractValidator<LinkProformaPayment>
{
    public LinkProformaPaymentValidator()
    {
        RuleFor(x => x.SourceModule).NotEmpty().MaximumLength(30);
        RuleFor(x => x.Amount).GreaterThan(0);
        RuleFor(x => x.AmountRon).GreaterThan(0);
    }
}

/// <summary>
/// Construirea, emiterea, trimiterea si incasarile proformei (V3 3.11). Folosita de handlere, de confirmarea comenzii (avansul automat), de anularea
/// comenzii si de consumatorul IncasareInregistrata.
/// </summary>
public sealed class ProformaService(ISalesProformaStore store, ISalesOrderStore orders, IQuoteStore quotes, ITransactionTypeService transactions,
    INumberSeriesService numbers, IPrecisionService precision, IExchangeRateProvider rates, IProformaPrinter printer, ISalesDocumentSendStore sends,
    IAttachmentStore attachments, IEmailOutbox email, ICompanyDirectory companies, IOutbox outbox, ICurrentContext context, TimeProvider time)
{
    public async Task<ProformaSave> BuildAsync(SaveProforma request, ProformaDetail? previous, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        var amounts = await precision.ResolveAsync(companyId, null, null, ct).ConfigureAwait(false);
        decimal R(decimal v) => PrecisionRounding.Amount(v, amounts);
        var settings = await orders.LoadSettingsAsync(companyId, 0, ct).ConfigureAwait(false);

        string currency;
        decimal rate;
        string behavior;
        string sourceNumber;
        var lines = new List<ProformaLineSave>();
        List<VatGroup> groups;
        if (request.SalesOrderId is { } orderId)
        {
            var order = await orders.GetAsync(companyId, orderId, context.UserId, today, ct).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
            var h = order.Header;
            if (h.Status is not (SalesOrderStatus.Confirmed or SalesOrderStatus.Closed) || h.PartnerId != request.PartnerId)
            {
                throw SalesErrors.InvalidReference("Proforma se face dintr-o comandă confirmată a aceluiași client.");
            }

            (currency, rate, behavior, sourceNumber) = (h.CurrencyCode, h.ExchangeRate, "Proforma.FromOrder", $"comanda {h.Number}");
            var items = order.Lines.Where(l => l.Kind == QuoteLineKind.Item && l.QtyBase is > 0).ToList();
            groups = Groups(items.Select(l => (l.VatRateId, l.VatPercent ?? 0m, l.NetAmount, l.VatAmount)));
            foreach (var l in items.Where(l => l.OpenQtyBase > 0))
            {
                var share = l.OpenQtyBase / l.QtyBase!.Value;
                var net = R(l.NetAmount * share);
                lines.Add(new ProformaLineSave(0, l.Id, l.ItemVariantId, l.UomId, PrecisionRounding.Stored(l.Qty!.Value * share), l.UnitPrice,
                    l.Description ?? $"{l.VariantCode} {l.VariantName}".Trim(), l.VatRateId, l.VatPercent ?? 0m, net, R(net * (l.VatPercent ?? 0m) / 100m)));
            }
        }
        else if (request.SalesQuoteId is { } quoteId)
        {
            var quote = await quotes.GetAsync(companyId, quoteId, context.UserId, today, ct).ConfigureAwait(false) ?? throw QuoteErrors.NotFound();
            var h = quote.Header;
            if (h.Status is not (QuoteStatus.Approved or QuoteStatus.Sent or QuoteStatus.Accepted) || h.PartnerId != request.PartnerId)
            {
                throw SalesErrors.InvalidReference("Proforma se face dintr-o ofertă aprobată, trimisă sau acceptată a aceluiași client.");
            }

            currency = h.CurrencyCode;
            rate = currency == "RON" ? 1m : (await rates.GetRateAsync(currency, request.DocDate, ct).ConfigureAwait(false)).PerUnit;
            (behavior, sourceNumber) = ("Proforma.FromQuote", $"oferta {h.Number}");
            var accepted = h.Status == QuoteStatus.Accepted;
            var items = quote.Lines.Where(l => l.Kind == QuoteLineKind.Item && l.Qty is > 0
                && (accepted ? l.IsAccepted == true : l.IsPrincipal && !l.IsOptional)).ToList();
            var quoteLines = items.Select(l =>
            {
                var share = accepted && l.AcceptedQty is { } a ? a / l.Qty!.Value : 1m;
                var net = R(l.NetAmount * share);
                return new ProformaLineSave(0, l.Id, l.ItemVariantId, l.UomId, PrecisionRounding.Stored(l.Qty!.Value * share), l.UnitPrice,
                    l.Description ?? $"{l.VariantCode} {l.VariantName}".Trim(), l.VatRateId, l.VatPercent ?? 0m, net, R(net * (l.VatPercent ?? 0m) / 100m));
            }).ToList();
            lines.AddRange(quoteLines);
            groups = Groups(quoteLines.Select(l => (l.VatRateId, l.VatPercent, l.NetAmount, l.VatAmount)));
        }
        else
        {
            var data = await quotes.LoadLineDataAsync(companyId, request.PartnerId, request.DocDate,
                [.. request.Lines!.Select(l => (l.ItemVariantId, l.UomId)).Distinct()], ct).ConfigureAwait(false);
            if (data.Partner is not { IsCustomer: true })
            {
                throw new ErpException(ErpErrorKind.Conflict, "SALES_PARTNER_NOT_CUSTOMER", "Partenerul nu are rolul de client.");
            }

            currency = (request.CurrencyCode ?? "RON").ToUpperInvariant();
            rate = currency == "RON" ? 1m : (await rates.GetRateAsync(currency, request.DocDate, ct).ConfigureAwait(false)).PerUnit;
            (behavior, sourceNumber) = ("Proforma.Manual", string.Empty);
            var items = data.Items.ToDictionary(i => (i.ItemVariantId, i.RequestedUomId));
            foreach (var input in request.Lines!)
            {
                var item = items.GetValueOrDefault((input.ItemVariantId, input.UomId))
                    ?? throw SalesErrors.InvalidReference($"Articolul {input.ItemVariantId} nu există sau nu se vinde.");
                if (item.FactorToBase is not > 0m)
                {
                    throw new ErpException(ErpErrorKind.Validation, "SALES_LINE_QTY_INVALID", $"Unitatea de măsură a liniei {item.VariantCode} nu e în setul articolului.");
                }

                var net = R(input.Qty * input.UnitPrice);
                lines.Add(new ProformaLineSave(0, null, input.ItemVariantId, item.UomId, input.Qty, input.UnitPrice,
                    input.Description ?? item.VariantCode, item.VatRateId, item.VatPercent, net, R(net * item.VatPercent / 100m)));
            }

            groups = Groups(lines.Select(l => (l.VatRateId, l.VatPercent, l.NetAmount, l.VatAmount)));
        }

        if (request.Kind == ProformaKind.Advance)
        {
            var split = AdvanceSplitter.Split(groups, request.AdvancePct, request.AdvanceAmount, amounts.AmountDecimals, amounts.Rounding);
            var label = request.AdvancePct is { } p ? $"Avans {p:0.##}% pentru {sourceNumber}" : $"Avans pentru {sourceNumber}";
            lines = [.. split.Select(g => new ProformaLineSave(0, null, null, null, null, null, split.Count > 1 ? $"{label} (TVA {g.VatPercent:0.##}%)" : label,
                g.VatRateId, g.VatPercent, g.NetAmount, g.VatAmount))];
        }

        if (lines.Count == 0)
        {
            throw new ErpException(ErpErrorKind.Validation, "SALES_INVALID_DATA", "Sursa nu are linii deschise de cuprins în proformă.");
        }

        var transactionTypeId = previous?.Header.TransactionTypeId ?? await TransactionAsync(request.TransactionTypeId, behavior, ct).ConfigureAwait(false);
        var numbered = lines.Select((l, i) => l with { LineNo = (short)(i + 1) }).ToList();
        var netTotal = numbered.Sum(l => l.NetAmount);
        var vatTotal = numbered.Sum(l => l.VatAmount);
        var total = netTotal + vatTotal;
        return new ProformaSave(request.Id, transactionTypeId, request.DocDate, request.DueDate ?? request.DocDate.AddDays(settings.ProformaDueDays), request.Kind,
            request.PartnerId, request.SalesOrderId, request.SalesQuoteId, request.Kind == ProformaKind.Advance ? request.AdvancePct : null,
            request.Kind == ProformaKind.Advance ? request.AdvanceAmount : null, currency, rate, netTotal, vatTotal, total, R(total * rate),
            string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim(), string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(), numbered,
            request.RowVersion);
    }

    /// <summary>Proforma de avans in ciorna la confirmarea comenzii cu avans (AutoProformaOnAdvance); fara tranzactie PF-CV permisa, nu se creeaza.</summary>
    public async Task<long?> CreateAdvanceFromOrderAsync(SalesOrderDetail order, decimal advancePct, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(order);
        var visible = await transactions.ListForUserAsync(context.CompanyId, SalesDocumentTypes.Proforma, ct).ConfigureAwait(false);
        if (!visible.Any(t => t.Behavior == "Proforma.FromOrder") || advancePct <= 0)
        {
            return null;
        }

        var h = order.Header;
        var today = SalesDays.Today(time);
        var email = (await quotes.LoadLineDataAsync(context.CompanyId, h.PartnerId, h.DocDate, [], ct).ConfigureAwait(false)).Partner?.Email;
        var request = new SaveProforma(null, null, today, ProformaKind.Advance, h.PartnerId, h.Id, null, advancePct, null, null, null, email,
            null, null, null);
        var build = await BuildAsync(request, null, ct).ConfigureAwait(false);
        var (id, _) = await store.SaveAsync(context.CompanyId, build, context.UserId, ct).ConfigureAwait(false);
        return id;
    }

    public async Task<ProformaState> IssueAsync(long id, byte[] rowVersion, CancellationToken ct)
    {
        var companyId = context.CompanyId;
        var proforma = await store.GetAsync(companyId, id, context.UserId, SalesDays.Today(time), ct).ConfigureAwait(false) ?? throw ProformaErrors.NotFound();
        var h = proforma.Header;
        var number = h.Number ?? (await numbers.NextAsync(companyId, SalesDocumentTypes.Proforma, h.DocDate, ct,
            choice: new NumberSeriesChoice(UserId: context.UserId)).ConfigureAwait(false)).Formatted;
        var state = await store.SetStatusAsync(companyId, id, 1, number, null, rowVersion, context.UserId, ct).ConfigureAwait(false);
        var source = h.SalesOrderNumber is not null ? $"CV {h.SalesOrderNumber}" : h.SalesQuoteNumber is not null ? $"OV {h.SalesQuoteNumber}" : null;
        await outbox.EnqueueAsync(new ProformaEmisa(id, number, h.PartnerId, source, h.CurrencyCode, h.TotalAmount, h.DueDate, h.Kind)
            { CompanyId = companyId, CorrelationId = context.CorrelationId }, ct).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(h.Email))
        {
            state = await SendAsync(id, SendChannel.Email, h.Email, ct).ConfigureAwait(false);
        }

        return state;
    }

    public async Task<ProformaState> SendAsync(long id, SendChannel? channel, string? recipient, CancellationToken ct)
    {
        var companyId = context.CompanyId;
        var proforma = await store.GetAsync(companyId, id, context.UserId, SalesDays.Today(time), ct).ConfigureAwait(false) ?? throw ProformaErrors.NotFound();
        var h = proforma.Header;
        if (h.Status is not (ProformaStatus.Issued or ProformaStatus.Paid) || h.Number is null)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_DOCUMENT_LOCKED", "Se trimite doar o proformă emisă.");
        }

        var to = string.IsNullOrWhiteSpace(recipient) ? h.Email : recipient.Trim();
        var how = channel ?? (string.IsNullOrWhiteSpace(to) ? SendChannel.Manual : SendChannel.Email);
        if (how == SendChannel.Email && string.IsNullOrWhiteSpace(to))
        {
            throw new ErpException(ErpErrorKind.Validation, "SALES_CONTACT_INVALID", "Proforma nu are adresă de email; completați-o sau predați-o manual.");
        }

        var company = await companies.GetAtAsync(companyId, h.DocDate, ct).ConfigureAwait(false);
        int attachmentId;
        using (var pdf = new MemoryStream(printer.Print(proforma, company), writable: false))
        {
            attachmentId = await attachments.SaveAsync(SalesDocumentTypes.Proforma, id, ProformaErrors.FileName(h.Number), "application/pdf", pdf, ct)
                .ConfigureAwait(false);
        }

        if (how == SendChannel.Email)
        {
            var body = string.Create(System.Globalization.CultureInfo.GetCultureInfo("ro-RO"), $"""
                Stimați parteneri,

                Vă transmitem atașat factura proformă {h.Number}, în valoare de {h.TotalAmount:N2} {h.CurrencyCode}, cu plata până la {h.DueDate:dd.MM.yyyy}.
                Vă rugăm să menționați numărul proformei în detaliile plății.

                Cu stimă,
                {company.Name}
                """);
            await email.EnqueueAsync(new EmailRequest(to!, null, $"Factură proformă {h.Number} · {company.Name}", body, false, [attachmentId],
                SalesDocumentTypes.Proforma, id), ct).ConfigureAwait(false);
        }

        var sent = await sends.MarkSentAsync(companyId, SalesDocumentType.SalesProforma, id, how, how == SendChannel.Email ? to : null, attachmentId,
            context.UserId, ct).ConfigureAwait(false);
        return new ProformaState(sent.Id, sent.Number, (ProformaStatus)sent.Status, sent.RowVersion);
    }

    /// <summary>La anularea comenzii: proformele ei in ciorna sau emise, fara incasari, se anuleaza.</summary>
    public async Task CancelOpenForOrderAsync(long salesOrderId, string note, CancellationToken ct)
    {
        foreach (var id in await store.OpenForOrderAsync(context.CompanyId, salesOrderId, ct).ConfigureAwait(false))
        {
            await store.SetStatusAsync(context.CompanyId, id, 2, null, note, null, context.UserId, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Leaga o incasare; cand acopera avansul comenzii, comanda isi pierde AdvanceHold (ComandaVanzareModificata).</summary>
    public async Task<ProformaState> LinkAsync(long id, ProformaPaymentWrite payment, CancellationToken ct)
    {
        var result = await store.LinkAsync(context.CompanyId, id, payment, context.UserId, ct).ConfigureAwait(false);
        await AfterPaymentAsync(result, ct).ConfigureAwait(false);
        return result.State;
    }

    public async Task<ProformaState> UnlinkAsync(long id, long paymentId, CancellationToken ct)
    {
        var result = await store.UnlinkAsync(context.CompanyId, id, paymentId, context.UserId, ct).ConfigureAwait(false);
        return result.State;
    }

    private async Task AfterPaymentAsync(ProformaPaymentResult result, CancellationToken ct)
    {
        if (!result.AdvanceReleased || result.SalesOrderId is not { } orderId)
        {
            return;
        }

        var order = await orders.GetAsync(context.CompanyId, orderId, context.UserId, SalesDays.Today(time), ct).ConfigureAwait(false);
        if (order is not null)
        {
            await OrderEvents.ModifiedAsync(outbox, context, order, "AdvanceReleased", ct).ConfigureAwait(false);
        }
    }

    private async Task<int> TransactionAsync(int? chosen, string behavior, CancellationToken ct)
    {
        var visible = (await transactions.ListForUserAsync(context.CompanyId, SalesDocumentTypes.Proforma, ct).ConfigureAwait(false))
            .Where(t => t.Behavior == behavior).ToList();
        var transaction = (chosen is { } id ? visible.FirstOrDefault(t => t.Id == id) : visible.FirstOrDefault(t => t.IsDefault) ?? visible.FirstOrDefault())
            ?? throw new ErpException(ErpErrorKind.Conflict, "SALES_NO_ACTIVE_TRANSACTION", "Nu aveți o tranzacție activă pentru acest tip de proformă.");
        return transaction.Id;
    }

    private static List<VatGroup> Groups(IEnumerable<(int? VatRateId, decimal VatPercent, decimal Net, decimal Vat)> lines) =>
        [.. lines.GroupBy(l => l.VatPercent).Select(g => new VatGroup(g.First().VatRateId, g.Key, g.Sum(x => x.Net), g.Sum(x => x.Vat)))];
}

internal sealed class SaveProformaHandler(ProformaService service, ISalesProformaStore store, ICurrentContext context, IAuditScope audit, TimeProvider time,
    Orders.DraftPriceCheck? priceCheck = null)
    : ICommandHandler<SaveProforma, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(SaveProforma request, CancellationToken cancellationToken)
    {
        ProformaDetail? previous = null;
        if (request.Id is { } id)
        {
            previous = await store.GetAsync(context.CompanyId, id, context.UserId, SalesDays.Today(time), cancellationToken).ConfigureAwait(false)
                ?? throw ProformaErrors.NotFound();
            if (previous.Header.Status != ProformaStatus.Draft)
            {
                throw new ErpException(ErpErrorKind.Conflict, "SALES_PROFORMA_ISSUED", "Proforma emisă nu se modifică; anulați-o și emiteți alta.");
            }
        }

        var build = await service.BuildAsync(request, previous, cancellationToken).ConfigureAwait(false);
        var (proformaId, rowVersion) = await store.SaveAsync(context.CompanyId, build, context.UserId, cancellationToken).ConfigureAwait(false);
        if (priceCheck is not null && build.SalesOrderId is null && build.SalesQuoteId is null)
        {
            // PF-MAN (V2 3.9): preturile scrise se compara cu lista, costul si marja; comanda si oferta sursa au trecut deja prin aprobare.
            rowVersion = await priceCheck.WriteAsync(SalesDocumentType.SalesProforma, proformaId, build.PartnerId, null, build.TransactionTypeId, build.CurrencyCode,
                build.DocDate, [.. build.Lines.Where(l => l.ItemVariantId is not null && l.Qty is > 0 && l.UnitPrice is not null)
                    .Select(l => new Orders.DraftPriceCheck.Line(l.LineNo, l.ItemVariantId!.Value, l.UomId, l.Qty!.Value, null, l.UnitPrice))],
                cancellationToken).ConfigureAwait(false);
        }

        audit.Describe("Sales.Proforma", proformaId, new { build.Kind, build.PartnerId, build.SalesOrderId, build.SalesQuoteId, build.TotalAmount });
        return new SalesDocumentSaved(proformaId, rowVersion, []);
    }
}

internal sealed class IssueProformaHandler(ProformaService service, IAuditScope audit, Orders.DraftPriceCheck? priceCheck = null)
    : ICommandHandler<IssueProforma, ProformaState>
{
    public async Task<ProformaState> Handle(IssueProforma request, CancellationToken cancellationToken)
    {
        if (priceCheck is not null)
        {
            await priceCheck.EnsureApprovedAsync(SalesDocumentType.SalesProforma, request.Id, cancellationToken).ConfigureAwait(false);
        }

        var state = await service.IssueAsync(request.Id, request.RowVersion, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Proforma", request.Id, new { Issued = state.Number });
        return state;
    }
}

internal sealed class SendProformaHandler(ProformaService service, IAuditScope audit) : ICommandHandler<SendProforma, ProformaState>
{
    public async Task<ProformaState> Handle(SendProforma request, CancellationToken cancellationToken)
    {
        var state = await service.SendAsync(request.Id, request.Channel, request.Recipient, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Proforma", request.Id, new { Sent = true, request.Channel });
        return state;
    }
}

internal sealed class CancelProformaHandler(ISalesProformaStore store, ICurrentContext context, IAuditScope audit, TimeProvider time)
    : ICommandHandler<CancelProforma, ProformaState>
{
    public async Task<ProformaState> Handle(CancelProforma request, CancellationToken cancellationToken)
    {
        _ = await store.GetAsync(context.CompanyId, request.Id, context.UserId, SalesDays.Today(time), cancellationToken).ConfigureAwait(false)
            ?? throw ProformaErrors.NotFound();
        var state = await store.SetStatusAsync(context.CompanyId, request.Id, 2, null, request.Note, request.RowVersion, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Sales.Proforma", request.Id, new { Cancelled = true, request.Note });
        return state;
    }
}

internal sealed class LinkProformaPaymentHandler(ProformaService service, ISalesProformaStore store, ICurrentContext context, IAuditScope audit, TimeProvider time)
    : ICommandHandler<LinkProformaPayment, ProformaState>
{
    public async Task<ProformaState> Handle(LinkProformaPayment request, CancellationToken cancellationToken)
    {
        _ = await store.GetAsync(context.CompanyId, request.Id, context.UserId, SalesDays.Today(time), cancellationToken).ConfigureAwait(false)
            ?? throw ProformaErrors.NotFound();
        var state = await service.LinkAsync(request.Id, new ProformaPaymentWrite(request.SourceModule, request.SourceDocumentId, request.SourceLineId, request.Number,
            request.PaymentDate, request.Amount, request.AmountRon, 2), cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Proforma", request.Id, new { Linked = request.SourceLineId, request.Amount });
        return state;
    }
}

internal sealed class UnlinkProformaPaymentHandler(ProformaService service, IAuditScope audit) : ICommandHandler<UnlinkProformaPayment, ProformaState>
{
    public async Task<ProformaState> Handle(UnlinkProformaPayment request, CancellationToken cancellationToken)
    {
        var state = await service.UnlinkAsync(request.Id, request.PaymentId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Proforma", request.Id, new { Unlinked = request.PaymentId });
        return state;
    }
}

internal sealed class GetProformasHandler(ISalesProformaStore store, ICurrentContext context, TimeProvider time) : IQueryHandler<GetProformas, IReadOnlyList<ProformaRow>>
{
    public Task<IReadOnlyList<ProformaRow>> Handle(GetProformas request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request, context.UserId, SalesDays.Today(time), cancellationToken);
}

internal sealed class GetProformaHandler(ISalesProformaStore store, ICurrentContext context, TimeProvider time) : IQueryHandler<GetProforma, ProformaDetail>
{
    public async Task<ProformaDetail> Handle(GetProforma request, CancellationToken cancellationToken) =>
        await store.GetAsync(context.CompanyId, request.Id, context.UserId, SalesDays.Today(time), cancellationToken).ConfigureAwait(false)
        ?? throw ProformaErrors.NotFound();
}

internal sealed class GetProformaPdfHandler(ISalesProformaStore store, IProformaPrinter printer, ICompanyDirectory companies, ICurrentContext context,
    TimeProvider time) : IQueryHandler<GetProformaPdf, SalesOrderPdf>
{
    public async Task<SalesOrderPdf> Handle(GetProformaPdf request, CancellationToken cancellationToken)
    {
        var proforma = await store.GetAsync(context.CompanyId, request.Id, context.UserId, SalesDays.Today(time), cancellationToken).ConfigureAwait(false)
            ?? throw ProformaErrors.NotFound();
        var company = await companies.GetAtAsync(context.CompanyId, proforma.Header.DocDate, cancellationToken).ConfigureAwait(false);
        return new SalesOrderPdf(ProformaErrors.FileName(proforma.Header.Number), printer.Print(proforma, company));
    }
}
