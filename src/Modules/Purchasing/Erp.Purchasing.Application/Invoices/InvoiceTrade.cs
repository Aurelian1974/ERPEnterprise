using Erp.Core.Contracts;
using Erp.Purchasing.Contracts;
using FluentValidation;

namespace Erp.Purchasing.Application.Invoices;

// Datele de comert exterior ale facturii de furnizor (02.04 A6 4.1, 4.1.1; pasul A6.2): achizitia intracomunitara (VIES, exigibilitatea TVA, Incoterm,
// transportul) si factura de import din afara UE (fara TVA pe factura, tarile si codul NC8 pe linii, pentru DVI).

/// <summary>Regulile TVA ale achizitiei intracomunitare (Codul fiscal art. 285).</summary>
public static class IntraEuVatRules
{
    public static readonly IReadOnlySet<string> IntraEuTypes = new HashSet<string>(StringComparer.Ordinal) { "A-IC-B", "A-IC-S" };

    /// <summary>Tipurile cu autolichidare (4426 = 4427): taxarea inversa interna si achizitia intracomunitara.</summary>
    public static readonly IReadOnlySet<string> ReverseChargeTypes = new HashSet<string>(StringComparer.Ordinal) { "A-AE", "A-IC-B", "A-IC-S" };

    public const string Import = "A-IMP";

    /// <summary>
    /// Exigibilitatea TVA la achizitia intracomunitara de bunuri: data facturii, daca e emisa pana pe 15 ale lunii urmatoare livrarii; altfel 15 ale lunii
    /// urmatoare livrarii.
    /// </summary>
    public static DateOnly ExigibilityDate(DateOnly invoiceDate, DateOnly supplyDate)
    {
        var deadline = new DateOnly(supplyDate.Year, supplyDate.Month, 15).AddMonths(1);
        return invoiceDate <= deadline ? invoiceDate : deadline;
    }

    /// <summary>Codul de tara VIES (Grecia e „EL”) si numarul fara prefixul tarii, fara spatii si separatori.</summary>
    public static (string Country, string Number) ViesNumber(string countryCode, string fiscalCode) => ViesNumbers.Split(countryCode, fiscalCode);
}

public sealed record ViesCheckDto(long Id, int PartnerId, string CountryCode, string VatNumber, DateOnly RequestDate, bool? IsValid, string? TraderName,
    string? TraderAddress, string? ConsultationNumber, string? ErrorMessage, DateTime CheckedAt);

public sealed record InvoiceLineTradeDto(long LineId, short LineNumber, int ItemVariantId, string VatOperationType, string? OriginCountryCode, string? CnCode,
    decimal? NetMassKg, decimal? SupplementaryQty);

/// <summary>Datele de comert exterior ale facturii; ViesCheck = verificarea folosita ca dovada a taxarii inverse.</summary>
public sealed record InvoiceTradeDto(long InvoiceId, string PartnerCountryCode, bool PartnerIsEu, DateOnly DocumentDate, string? Incoterm, string? IncotermPlace,
    string? TransportModeCode, string? TransactionNatureCode, string? ContainerOrVehicleNo, string? DispatchCountryCode, DateOnly? SupplyDate, DateOnly? VatExigibilityDate,
    string? ReverseChargeReason, ViesCheckDto? ViesCheck, IReadOnlyList<InvoiceLineTradeDto> Lines);

public sealed record InvoiceLineTradeInput(long LineId, string? OriginCountryCode, string? CnCode, decimal? NetMassKg, decimal? SupplementaryQty);

public sealed record InvoiceTradeSave(string? Incoterm, string? IncotermPlace, string? TransportModeCode, string? TransactionNatureCode, string? ContainerOrVehicleNo,
    string? DispatchCountryCode, DateOnly? SupplyDate, IReadOnlyList<InvoiceLineTradeInput> Lines);

/// <summary>O linie pastrata la modificarea ciornei: numarul de acum, cel dinainte si cantitatea de baza dinainte.</summary>
public sealed record InvoiceKeptLine(short LineNumber, short OldLineNumber, decimal OldQtyBase);

public sealed record ViesPartner(int PartnerId, string CountryCode, bool IsEu, string? FiscalCode);

public interface IInvoiceTradeStore
{
    /// <summary>Propune datele lipsa (din comanda, din conditiile furnizorului, din articole), fara sa le schimbe pe cele existente; intoarce datele.</summary>
    Task<InvoiceTradeDto?> EnsureAsync(int companyId, long invoiceId, int userId, CancellationToken ct);

    /// <summary>Datele existente, dupa modificarea ciornei: urmeaza furnizorul, data si liniile ei.</summary>
    Task FollowAsync(int companyId, long invoiceId, int oldPartnerId, DateOnly oldDocumentDate, IReadOnlyList<InvoiceKeptLine> lines, int userId, CancellationToken ct);

    Task<InvoiceTradeDto?> GetAsync(int companyId, long invoiceId, CancellationToken ct);

    Task SaveAsync(int companyId, long invoiceId, InvoiceTradeSave save, int userId, CancellationToken ct);

    Task SetComputedAsync(long invoiceId, DateOnly? exigibility, long? viesCheckId, CancellationToken ct);

    Task SetReverseChargeReasonAsync(long invoiceId, string reason, int userId, CancellationToken ct);

    Task<ViesPartner?> GetViesPartnerAsync(int partnerId, CancellationToken ct);

    Task<long> AddViesCheckAsync(int companyId, int partnerId, string countryCode, string vatNumber, ViesResult result, int userId, CancellationToken ct);

    Task<ViesCheckDto?> GetViesCheckAsync(long id, CancellationToken ct);

    Task<IReadOnlyList<ViesCheckDto>> ListViesChecksAsync(int companyId, int? partnerId, CancellationToken ct);
}

public static class InvoiceTradeErrorCodes
{
    public const string ViesInvalid = "PURCH_VIES_INVALID";
}

/// <summary>
/// Completarea datelor de comert exterior la salvarea facturii (A6 4.1 pasul 3, 4.1.1 pasul 3): datele lipsa propuse, verificarea VIES a furnizorului din UE
/// (daca setarea o cere si factura n-are una) si exigibilitatea TVA a liniilor intracomunitare; la validare, taxarea inversa cu un cod invalid cere motivul (53660).
/// Ruleaza in tranzactia comenzii care salveaza factura.
/// </summary>
public sealed class InvoiceTradeService(IInvoiceTradeStore store, IViesClient vies, IPurchaseSettingsProvider settings, ICurrentContext context, TimeProvider time)
{
    /// <summary>
    /// Dupa modificarea ciornei, inainte de <see cref="EnsureAsync"/>: datele ei urmeaza furnizorul, data facturii si liniile (R315). Fara ele, factura s-ar valida cu
    /// verificarea VIES a altui furnizor, iar DVI-ul ar lua masele cantitatilor vechi.
    /// </summary>
    public Task FollowAsync(long invoiceId, SupplierInvoiceDetail before, IReadOnlyList<SupplierInvoiceLineInput> lines, IReadOnlyList<InvoiceLineSave> saved,
        CancellationToken ct)
    {
        var old = before.Lines.ToDictionary(l => l.Id);
        var kept = new List<InvoiceKeptLine>();
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].Id is { } id && old.TryGetValue(id, out var line))
            {
                kept.Add(new InvoiceKeptLine(saved[i].LineNumber, line.LineNumber, line.QtyBase));
            }
        }

        return store.FollowAsync(context.CompanyId, invoiceId, before.Header.PartnerId, before.Header.DocumentDate, kept, context.UserId, ct);
    }

    public async Task<InvoiceTradeDto?> EnsureAsync(long invoiceId, int partnerId, CancellationToken ct)
    {
        var partner = await store.GetViesPartnerAsync(partnerId, ct).ConfigureAwait(false);
        if (partner is null || partner.CountryCode == "RO")
        {
            return null;
        }

        var trade = await store.EnsureAsync(context.CompanyId, invoiceId, context.UserId, ct).ConfigureAwait(false);
        if (trade is null)
        {
            return null;
        }

        long? checkId = trade.ViesCheck?.Id;
        var intraEu = trade.Lines.Any(l => IntraEuVatRules.IntraEuTypes.Contains(l.VatOperationType));
        if (partner.IsEu && intraEu && checkId is null && (await settings.GetAsync(context.CompanyId, ct).ConfigureAwait(false)).ViesCheckOnInvoice)
        {
            checkId = (await CheckAsync(partner, ct).ConfigureAwait(false))?.Id;
        }

        await store.SetComputedAsync(invoiceId, Exigibility(trade), checkId, ct).ConfigureAwait(false);
        return await store.GetAsync(context.CompanyId, invoiceId, ct).ConfigureAwait(false);
    }

    /// <summary>Exigibilitatea doar pentru bunurile intracomunitare; data livrarii lipsa = data facturii.</summary>
    public static DateOnly? Exigibility(InvoiceTradeDto trade) =>
        trade.Lines.Any(l => l.VatOperationType == "A-IC-B") ? IntraEuVatRules.ExigibilityDate(trade.DocumentDate, trade.SupplyDate ?? trade.DocumentDate) : null;

    public async Task<ViesCheckDto?> CheckAsync(ViesPartner partner, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(partner.FiscalCode))
        {
            return null;
        }

        var (country, number) = IntraEuVatRules.ViesNumber(partner.CountryCode, partner.FiscalCode);
        ViesResult result;
        try
        {
            result = await vies.CheckAsync(country, number, ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            result = new ViesResult(null, RomaniaTime.Today(time), null, null, null, "Serviciul VIES nu răspunde: " + e.Message);
        }

        var id = await store.AddViesCheckAsync(context.CompanyId, partner.PartnerId, country, number, result, context.UserId, ct).ConfigureAwait(false);
        return await store.GetViesCheckAsync(id, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Verificarile de la validare: taxarea inversa intracomunitara pastrata cu un cod de TVA invalid in VIES cere motivul aprobat cu Purch.Invoice.EditVat (53660);
    /// fara verificare sau cu serviciul indisponibil ramane doar avertizarea.
    /// </summary>
    public async Task CheckBeforeValidationAsync(long invoiceId, ICollection<string> warnings, CancellationToken ct)
    {
        var trade = await store.GetAsync(context.CompanyId, invoiceId, ct).ConfigureAwait(false);
        if (trade is null || !trade.Lines.Any(l => IntraEuVatRules.IntraEuTypes.Contains(l.VatOperationType)))
        {
            return;
        }

        switch (trade.ViesCheck?.IsValid)
        {
            case false when string.IsNullOrWhiteSpace(trade.ReverseChargeReason):
                throw new ErpException(ErpErrorKind.Conflict, InvoiceTradeErrorCodes.ViesInvalid,
                    $"Codul de TVA al furnizorului e invalid în VIES (verificat pe {trade.ViesCheck.RequestDate:dd.MM.yyyy}); taxarea inversă se păstrează doar cu motiv aprobat (Purch.Invoice.EditVat).");
            case false:
                warnings.Add("Codul de TVA al furnizorului e invalid în VIES; taxarea inversă e păstrată cu motiv aprobat.");
                break;
            case null:
                warnings.Add("Codul de TVA al furnizorului nu a fost verificat în VIES.");
                break;
        }
    }
}

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InvoiceView)]
public sealed record GetSupplierInvoiceTrade(long InvoiceId) : IQuery<InvoiceTradeDto?>;

/// <summary>Datele de comert exterior corectate de utilizator pe ciorna facturii; exigibilitatea se recalculeaza.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InvoiceEdit)]
[Audited("Purch.SupplierInvoice.Trade")]
public sealed record SaveSupplierInvoiceTrade(long InvoiceId, InvoiceTradeSave Trade) : ICommand<InvoiceTradeDto?>;

/// <summary>O verificare VIES noua pentru furnizorul facturii, legata de factura (dovada taxarii inverse).</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InvoiceEdit)]
[Audited("Purch.SupplierInvoice.Vies")]
public sealed record CheckSupplierInvoiceVies(long InvoiceId) : ICommand<ViesCheckDto?>;

/// <summary>O verificare VIES a unui furnizor, in afara facturilor (raportul „Verificari VIES”).</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InvoiceEdit)]
[Audited("Purch.Supplier.Vies")]
public sealed record CheckSupplierVies(int PartnerId) : ICommand<ViesCheckDto?>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InvoiceView)]
public sealed record ListViesChecks(int? PartnerId) : IQuery<IReadOnlyList<ViesCheckDto>>;

/// <summary>Taxarea inversa pastrata cu un cod de TVA invalid in VIES (A6 4.7): motivul, cu dreptul de a schimba tipul TVA.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InvoiceEditVat)]
[Audited("Purch.SupplierInvoice.KeepReverseCharge")]
public sealed record KeepInvoiceReverseCharge(long InvoiceId, string Reason) : ICommand<int>;

internal sealed class GetSupplierInvoiceTradeHandler(IInvoiceTradeStore store, ICurrentContext context) : IQueryHandler<GetSupplierInvoiceTrade, InvoiceTradeDto?>
{
    public Task<InvoiceTradeDto?> Handle(GetSupplierInvoiceTrade request, CancellationToken cancellationToken) =>
        store.GetAsync(context.CompanyId, request.InvoiceId, cancellationToken);
}

internal sealed class SaveSupplierInvoiceTradeValidator : AbstractValidator<SaveSupplierInvoiceTrade>
{
    public SaveSupplierInvoiceTradeValidator()
    {
        RuleFor(x => x.Trade).NotNull();
        RuleFor(x => x.Trade.Incoterm).Length(3).When(x => !string.IsNullOrEmpty(x.Trade?.Incoterm)).WithMessage("Termenul de livrare are 3 litere.");
        RuleFor(x => x.Trade.IncotermPlace).MaximumLength(100);
        RuleFor(x => x.Trade.ContainerOrVehicleNo).MaximumLength(40);
        RuleFor(x => x.Trade.DispatchCountryCode).Length(2).When(x => !string.IsNullOrEmpty(x.Trade?.DispatchCountryCode));
        RuleForEach(x => x.Trade.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.CnCode).Must(c => c!.Replace(" ", string.Empty, StringComparison.Ordinal) is { Length: 8 or 10 } d && d.All(char.IsAsciiDigit))
                .When(l => l.CnCode is not null).WithMessage("Codul NC are 8 sau 10 cifre.");
            line.RuleFor(l => l.NetMassKg).GreaterThanOrEqualTo(0m).When(l => l.NetMassKg is not null);
            line.RuleFor(l => l.SupplementaryQty).GreaterThanOrEqualTo(0m).When(l => l.SupplementaryQty is not null);
        });
    }
}

internal sealed class SaveSupplierInvoiceTradeHandler(IInvoiceTradeStore store, ISupplierInvoiceStore invoices, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SaveSupplierInvoiceTrade, InvoiceTradeDto?>
{
    public async Task<InvoiceTradeDto?> Handle(SaveSupplierInvoiceTrade request, CancellationToken cancellationToken)
    {
        var invoice = await invoices.GetAsync(context.CompanyId, request.InvoiceId, cancellationToken).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
        if (invoice.Header.Status is not (SupplierInvoiceStatus.Draft or SupplierInvoiceStatus.InApproval))
        {
            throw InvoiceErrors.Conflict("PURCH_INVOICE_NOT_EDITABLE", "Datele de comerț exterior se corectează doar pe ciornă.");
        }

        var t = request.Trade;
        var clean = t with
        {
            Incoterm = Upper(t.Incoterm), TransportModeCode = Upper(t.TransportModeCode), TransactionNatureCode = Upper(t.TransactionNatureCode),
            DispatchCountryCode = Upper(t.DispatchCountryCode), IncotermPlace = t.IncotermPlace?.Trim(), ContainerOrVehicleNo = t.ContainerOrVehicleNo?.Trim(),
            Lines = [.. t.Lines.Select(l => l with { OriginCountryCode = Upper(l.OriginCountryCode), CnCode = l.CnCode?.Replace(" ", string.Empty, StringComparison.Ordinal) })],
        };
        await store.SaveAsync(context.CompanyId, request.InvoiceId, clean, context.UserId, cancellationToken).ConfigureAwait(false);
        var trade = await store.GetAsync(context.CompanyId, request.InvoiceId, cancellationToken).ConfigureAwait(false);
        if (trade is not null)
        {
            await store.SetComputedAsync(request.InvoiceId, InvoiceTradeService.Exigibility(trade), trade.ViesCheck?.Id, cancellationToken).ConfigureAwait(false);
        }

        audit.Describe("Purch.SupplierInvoice", request.InvoiceId, new { clean.Incoterm, clean.TransportModeCode, clean.DispatchCountryCode, clean.SupplyDate, Lines = clean.Lines.Count });
        return await store.GetAsync(context.CompanyId, request.InvoiceId, cancellationToken).ConfigureAwait(false);
    }

    private static string? Upper(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToUpperInvariant();
}

internal sealed class CheckSupplierInvoiceViesHandler(IInvoiceTradeStore store, ISupplierInvoiceStore invoices, InvoiceTradeService trade, ICurrentContext context)
    : ICommandHandler<CheckSupplierInvoiceVies, ViesCheckDto?>
{
    public async Task<ViesCheckDto?> Handle(CheckSupplierInvoiceVies request, CancellationToken cancellationToken)
    {
        var invoice = await invoices.GetAsync(context.CompanyId, request.InvoiceId, cancellationToken).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
        var partner = await store.GetViesPartnerAsync(invoice.Header.PartnerId, cancellationToken).ConfigureAwait(false);
        if (partner is null || !partner.IsEu || partner.CountryCode == "RO")
        {
            throw new ErpException(ErpErrorKind.Validation, "PURCH_INVALID_DATA", "Verificarea VIES se face pentru furnizorii din alte state UE.");
        }

        var current = await store.EnsureAsync(context.CompanyId, request.InvoiceId, context.UserId, cancellationToken).ConfigureAwait(false);
        var check = await trade.CheckAsync(partner, cancellationToken).ConfigureAwait(false);
        if (current is not null)
        {
            await store.SetComputedAsync(request.InvoiceId, InvoiceTradeService.Exigibility(current), check?.Id, cancellationToken).ConfigureAwait(false);
        }

        return check;
    }
}

internal sealed class CheckSupplierViesHandler(IInvoiceTradeStore store, InvoiceTradeService trade) : ICommandHandler<CheckSupplierVies, ViesCheckDto?>
{
    public async Task<ViesCheckDto?> Handle(CheckSupplierVies request, CancellationToken cancellationToken)
    {
        var partner = await store.GetViesPartnerAsync(request.PartnerId, cancellationToken).ConfigureAwait(false);
        if (partner is null || !partner.IsEu || partner.CountryCode == "RO")
        {
            throw new ErpException(ErpErrorKind.Validation, "PURCH_INVALID_DATA", "Verificarea VIES se face pentru furnizorii din alte state UE.");
        }

        return await trade.CheckAsync(partner, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class ListViesChecksHandler(IInvoiceTradeStore store, ICurrentContext context) : IQueryHandler<ListViesChecks, IReadOnlyList<ViesCheckDto>>
{
    public Task<IReadOnlyList<ViesCheckDto>> Handle(ListViesChecks request, CancellationToken cancellationToken) =>
        store.ListViesChecksAsync(context.CompanyId, request.PartnerId, cancellationToken);
}

internal sealed class KeepInvoiceReverseChargeValidator : AbstractValidator<KeepInvoiceReverseCharge>
{
    public KeepInvoiceReverseChargeValidator() =>
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500).WithMessage("Motivul păstrării taxării inverse este obligatoriu.");
}

internal sealed class KeepInvoiceReverseChargeHandler(IInvoiceTradeStore store, ISupplierInvoiceStore invoices, IPurchaseExceptionWriter exceptions, ICurrentContext context,
    IAuditScope audit)
    : ICommandHandler<KeepInvoiceReverseCharge, int>
{
    public async Task<int> Handle(KeepInvoiceReverseCharge request, CancellationToken cancellationToken)
    {
        var invoice = await invoices.GetAsync(context.CompanyId, request.InvoiceId, cancellationToken).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
        if (invoice.Header.Status is not (SupplierInvoiceStatus.Draft or SupplierInvoiceStatus.InApproval))
        {
            throw InvoiceErrors.Conflict("PURCH_INVOICE_NOT_EDITABLE", "Motivul se dă înainte de validare.");
        }

        await store.EnsureAsync(context.CompanyId, request.InvoiceId, context.UserId, cancellationToken).ConfigureAwait(false);
        await store.SetReverseChargeReasonAsync(request.InvoiceId, request.Reason.Trim(), context.UserId, cancellationToken).ConfigureAwait(false);
        await exceptions.WriteAsync(new PurchaseExceptionDto(context.CompanyId, PurchaseExceptionCodes.ReverseChargeKept, PurchaseDocumentTypes.SupplierInvoice, request.InvoiceId,
            null, invoice.Header.PartnerId, invoice.Header.VatAmountRon, null, invoice.Header.CreatedBy, context.UserId, request.Reason.Trim()), cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.SupplierInvoice", request.InvoiceId, new { ReverseChargeReason = request.Reason });
        return 1;
    }
}
