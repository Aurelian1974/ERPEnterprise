using Erp.Core.Contracts;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Application.Quotations;

// Ofertele furnizorilor (02.04 A2 3.5, 4.4; pasul A2.3): din cerere (OF-CO, cu legaturile QUOTE) sau manuale (OF-MAN), versiunile (regula 7, 53111, 53112),
// importul Excelului de raspuns semnat si prelungirea valabilitatii.

public static class QuotationStatus
{
    public const byte Draft = 1;
    public const byte Registered = 3;
    public const byte Closed = 4;
    public const byte Accepted = 5;
    public const byte Rejected = 6;
    public const byte Replaced = 8;
    public const byte Cancelled = 9;
}

public sealed record QuotationLineInput(long? RfqLineId, int? ItemVariantId, string? Description, int? UomId, decimal Qty, decimal MinQty, decimal UnitPrice,
    decimal DiscountPct, short? LeadTimeDays, bool IsAlternative, string? Notes);

public sealed record QuotationLineSave(short LineNumber, long? RfqLineId, int? ItemVariantId, string? Description, int UomId, decimal UomFactor, decimal Qty, decimal MinQty,
    decimal UnitPrice, decimal DiscountPct, short? LeadTimeDays, bool IsAlternative, string? Notes);

public sealed record QuotationSave(long? Id, int TransactionTypeId, int PartnerId, long? RfqId, string? Number, string? SupplierReference, DateOnly QuoteDate,
    DateOnly ValidUntil, string CurrencyCode, short? PaymentTermDays, short? LeadTimeDays, string? Incoterm, string? IncotermPlace, decimal FreightAmount,
    decimal? MinOrderAmount, string? Notes, byte Source, bool Register, bool ReplaceActive, IReadOnlyList<QuotationLineSave> Lines, byte[]? RowVersion);

/// <summary>Rezultatul salvarii: oferta, numarul si versiunea; ReplacedId e versiunea veche trecuta in „Inlocuita”.</summary>
public sealed record QuotationSaved(long Id, string? Number, short Version, long? ReplacedId);

public sealed record QuotationHeaderDto(long Id, string? Number, int TransactionTypeId, string? SupplierReference, int PartnerId, string PartnerName, long? RfqId,
    string? RfqNumber, short Version, DateOnly QuoteDate, DateOnly ValidUntil, string CurrencyCode, short? PaymentTermDays, short? LeadTimeDays, string? Incoterm,
    string? IncotermPlace, decimal FreightAmount, decimal? MinOrderAmount, string? Notes, byte Source, long? ReplacedById, byte Status, byte[] RowVersion);

public sealed record QuotationLineDto(long Id, short LineNumber, long? RfqLineId, int? ItemVariantId, string? VariantCode, string? VariantName, string? Description,
    int UomId, string UomCode, decimal UomFactor, decimal Qty, decimal MinQty, decimal UnitPrice, decimal DiscountPct, short? LeadTimeDays, bool IsAlternative,
    string? Notes, byte Decision);

public sealed record QuotationDetail(QuotationHeaderDto Header, IReadOnlyList<QuotationLineDto> Lines);

public sealed record QuotationRow(long Id, string? Number, string? SupplierReference, int PartnerId, string PartnerName, long? RfqId, string? RfqNumber, short Version,
    DateOnly QuoteDate, DateOnly ValidUntil, string CurrencyCode, byte Status, decimal NetAmount);

public interface IQuotationStore
{
    Task<QuotationSaved> SaveAsync(int companyId, QuotationSave quotation, int userId, CancellationToken ct);

    Task<QuotationDetail?> GetAsync(int companyId, long id, CancellationToken ct);

    Task<IReadOnlyList<QuotationRow>> ListAsync(int companyId, long? rfqId, int? partnerId, CancellationToken ct);

    Task ExtendAsync(int companyId, long id, DateOnly validUntil, int userId, CancellationToken ct);
}

internal static class QuotationErrors
{
    public static ErpException NotFound() => new(ErpErrorKind.NotFound, "PURCH_NOT_FOUND", "Oferta nu există.");
}

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.RfqManage)]
public sealed record ListSupplierQuotations(long? RfqId = null, int? PartnerId = null) : IQuery<IReadOnlyList<QuotationRow>>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.RfqManage)]
public sealed record GetSupplierQuotation(long Id) : IQuery<QuotationDetail>;

/// <summary>
/// Oferta din cerere (RfqId: OF-CO) sau manuala (OF-MAN). Register = inregistrata (numarul OF); ReplaceActive = versiune noua care inlocuieste oferta activa a
/// furnizorului la aceeasi cerere (altfel 53112).
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.RfqManage)]
[Audited("Purch.SupplierQuotation.Save")]
public sealed record SaveSupplierQuotation(long? Id, int PartnerId, long? RfqId, string? SupplierReference, DateOnly QuoteDate, DateOnly ValidUntil, string CurrencyCode,
    short? PaymentTermDays, short? LeadTimeDays, string? Incoterm, string? IncotermPlace, decimal FreightAmount, decimal? MinOrderAmount, string? Notes,
    IReadOnlyList<QuotationLineInput> Lines, bool Register = true, bool ReplaceActive = false, byte[]? RowVersion = null) : ICommand<QuotationSaved>;

/// <summary>Excelul de raspuns importat (4.4 pasul 4): foaia semnata identifica cererea si furnizorul, liniile se recunosc dupa identificatorul liniei de cerere.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.RfqManage)]
[Audited("Purch.SupplierQuotation.Import")]
public sealed record ImportSupplierQuotation(byte[] Content, bool ReplaceActive = false) : ICommand<QuotationSaved>;

/// <summary>Prelungirea valabilitatii confirmata de furnizor (3.5): oferta expirata se poate accepta din nou.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.RfqManage)]
[Audited("Purch.SupplierQuotation.Extend")]
public sealed record ExtendSupplierQuotation(long Id, DateOnly ValidUntil, string Reason) : ICommand<int>;

internal sealed class ListSupplierQuotationsHandler(IQuotationStore store, ICurrentContext context) : IQueryHandler<ListSupplierQuotations, IReadOnlyList<QuotationRow>>
{
    public Task<IReadOnlyList<QuotationRow>> Handle(ListSupplierQuotations request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.RfqId, request.PartnerId, cancellationToken);
}

internal sealed class GetSupplierQuotationHandler(IQuotationStore store, ICurrentContext context) : IQueryHandler<GetSupplierQuotation, QuotationDetail>
{
    public async Task<QuotationDetail> Handle(GetSupplierQuotation request, CancellationToken cancellationToken) =>
        await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw QuotationErrors.NotFound();
}

/// <summary>Salvarea comuna a ofertei (manuala si din Excel): UM-urile, numarul, versiunile si legaturile QUOTE.</summary>
public sealed class QuotationWriter(IQuotationStore store, IRfqStore rfqs, IPurchaseOrderStore orders, IDocumentLinkService links, INumberSeriesService numbers,
    ITransactionTypeService transactions, ICurrentContext context)
{
    public async Task<QuotationSaved> SaveAsync(SaveSupplierQuotation request, byte source, CancellationToken ct)
    {
        var companyId = context.CompanyId;
        QuotationDetail? existing = null;
        if (request.Id is { } id)
        {
            existing = await store.GetAsync(companyId, id, ct).ConfigureAwait(false) ?? throw QuotationErrors.NotFound();
            if (existing.Header.Status is not (QuotationStatus.Draft or QuotationStatus.Registered))
            {
                throw new ErpException(ErpErrorKind.Conflict, "PURCH_INVALID_DATA", "Oferta nu mai poate fi modificată.");
            }
        }

        if (request.Lines.Count == 0 || request.Lines.Any(l => l.Qty <= 0m || l.UnitPrice < 0m || l.MinQty < 0m || l.DiscountPct is < 0m or > 100m)
            || request.ValidUntil < request.QuoteDate || request.FreightAmount < 0m)
        {
            throw new ErpValidationException(new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                ["lines"] = ["Oferta are cel puțin o linie cu cantitate pozitivă și preț; valabilitatea nu e înaintea datei ofertei."],
            });
        }

        RfqDetail? rfq = null;
        if (request.RfqId is { } rfqId)
        {
            rfq = await rfqs.GetAsync(companyId, rfqId, ct).ConfigureAwait(false) ?? throw RfqErrors.NotFound();
            if (rfq.Header.Status != RfqStatus.Sent)
            {
                throw new ErpException(ErpErrorKind.Conflict, "PURCH_INVALID_DATA", "Ofertele se înregistrează pe o cerere trimisă și neatribuită.");
            }

            if (request.Lines.Any(l => l.RfqLineId is null || rfq.Lines.All(r => r.Id != l.RfqLineId)))
            {
                throw new ErpException(ErpErrorKind.Validation, "PURCH_INVALID_REFERENCE", "Fiecare linie a ofertei din cerere e legată de o linie a cererii.");
            }
        }

        var code = rfq is null ? "OF-MAN" : "OF-CO";
        var transaction = existing?.Header.TransactionTypeId
            ?? (await RfqErrors.TransactionAsync(transactions, companyId, PurchaseDocumentTypes.SupplierQuotation, code, ct).ConfigureAwait(false)).Id;

        // UM-ul: liniile codificate ca la comenzi (setul articolului); cele descrise iau UM-ul liniei de cerere sau cel scris.
        var coded = request.Lines.Where(l => l.ItemVariantId is not null).Select(l => new OrderItemKey(l.ItemVariantId!.Value, l.UomId ?? Rfq(rfq, l)?.UomId)).Distinct().ToList();
        var items = coded.Count == 0 ? new Dictionary<(int, int?), OrderItemData>()
            : (await orders.LoadLineDataAsync(companyId, request.PartnerId, coded, ct).ConfigureAwait(false)).Items.ToDictionary(i => (i.ItemVariantId, i.RequestedUomId));
        var lines = new List<QuotationLineSave>();
        short number = 0;
        foreach (var l in request.Lines)
        {
            number++;
            var rfqLine = Rfq(rfq, l);
            if (l.ItemVariantId is { } variant)
            {
                var uom = l.UomId ?? rfqLine?.UomId;
                if (!items.TryGetValue((variant, uom), out var item) || item.FactorToBase is not { } factor || factor <= 0m)
                {
                    throw new ErpException(ErpErrorKind.Validation, "PURCH_UOM_NOT_IN_ITEM_SET", "O linie are o variantă inexistentă sau o unitate de măsură din afara setului articolului.");
                }

                lines.Add(new QuotationLineSave(number, l.RfqLineId, variant, l.Description?.Trim(), item.UomId, factor, l.Qty, l.MinQty, l.UnitPrice, l.DiscountPct, l.LeadTimeDays,
                    l.IsAlternative, l.Notes?.Trim()));
            }
            else
            {
                var uom = l.UomId ?? rfqLine?.UomId;
                var description = l.Description?.Trim() ?? rfqLine?.Description ?? rfqLine?.VariantName;
                if (uom is null || string.IsNullOrWhiteSpace(description))
                {
                    throw new ErpValidationException(new Dictionary<string, string[]>(StringComparer.Ordinal) { ["lines"] = ["Linia fără variantă are descriere și UM."] });
                }

                var factor = rfqLine is not null && rfqLine.UomId == uom ? rfqLine.UomFactor : 1m;
                lines.Add(new QuotationLineSave(number, l.RfqLineId, null, description, uom.Value, factor, l.Qty, l.MinQty, l.UnitPrice, l.DiscountPct, l.LeadTimeDays,
                    l.IsAlternative || (rfqLine?.ItemVariantId is not null), l.Notes?.Trim()));
            }
        }

        var quoteNumber = existing?.Header.Number;
        if (request.Register && quoteNumber is null)
        {
            quoteNumber = (await numbers.NextAsync(companyId, PurchaseDocumentTypes.SupplierQuotation, request.QuoteDate, ct).ConfigureAwait(false)).Formatted;
        }

        var saved = await store.SaveAsync(companyId, new QuotationSave(request.Id, transaction, request.PartnerId, request.RfqId, quoteNumber, request.SupplierReference?.Trim(),
            request.QuoteDate, request.ValidUntil, request.CurrencyCode.Trim().ToUpperInvariant(), request.PaymentTermDays, request.LeadTimeDays,
            request.Incoterm?.Trim().ToUpperInvariant(), request.IncotermPlace?.Trim(), request.FreightAmount, request.MinOrderAmount, request.Notes?.Trim(), source,
            request.Register || existing?.Header.Status == QuotationStatus.Registered, request.ReplaceActive, lines, request.RowVersion), context.UserId, ct).ConfigureAwait(false);

        // Legaturile QUOTE (informative, decizia 9): versiunea inlocuita si liniile vechi ale aceleiasi oferte se dezactiveaza.
        if (saved.ReplacedId is { } replaced)
        {
            await links.DeactivateAsync(new DocumentRef(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.SupplierQuotation, replaced), ct).ConfigureAwait(false);
        }

        var dest = new DocumentRef(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.SupplierQuotation, saved.Id);
        if (rfq is not null)
        {
            await links.DeactivateAsync(dest, ct).ConfigureAwait(false);
            var detail = (await store.GetAsync(companyId, saved.Id, ct).ConfigureAwait(false))!;
            var requests = detail.Lines.Where(l => l.RfqLineId is not null).Select(l => new LinkRequest(new SourceLineKey(PurchaseDocumentTypes.Module,
                PurchaseDocumentTypes.RequestForQuotation, rfq.Header.Id, l.RfqLineId, PurchaseConsumptionGroups.Quote), l.Id, l.Qty * l.UomFactor, null, null)).ToList();
            await links.ConsumeAsync(companyId, dest, transaction, requests, detail.Header.Status == QuotationStatus.Draft ? LinkState.Draft : LinkState.Active, ct)
                .ConfigureAwait(false);
        }

        return saved;
    }

    private static RfqLineDto? Rfq(RfqDetail? rfq, QuotationLineInput line) => rfq?.Lines.FirstOrDefault(r => r.Id == line.RfqLineId);
}

internal sealed class SaveSupplierQuotationHandler(QuotationWriter writer, IAuditScope audit) : ICommandHandler<SaveSupplierQuotation, QuotationSaved>
{
    public async Task<QuotationSaved> Handle(SaveSupplierQuotation request, CancellationToken cancellationToken)
    {
        var saved = await writer.SaveAsync(request, 1, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.SupplierQuotation", saved.Id, new { saved.Number, saved.Version, saved.ReplacedId });
        return saved;
    }
}

internal sealed class ImportSupplierQuotationHandler(QuotationWriter writer, IRfqStore rfqs, IRfqResponseFile files, IPayloadSigner signer, ICurrentContext context,
    TimeProvider time, IAuditScope audit) : ICommandHandler<ImportSupplierQuotation, QuotationSaved>
{
    public async Task<QuotationSaved> Handle(ImportSupplierQuotation request, CancellationToken cancellationToken)
    {
        var content = files.Read(request.Content);
        var identity = content.Token is null ? null : RfqRules.Parse(signer.Unprotect(RfqRules.ResponsePurpose, content.Token));
        if (identity is not { } id || id.CompanyId != context.CompanyId)
        {
            throw new ErpException(ErpErrorKind.Validation, QuotationErrorCodes.ResponseFileInvalid,
                "Fișierul nu este Excelul de răspuns al unei cereri de ofertă a firmei sau semnătura lui a fost modificată.");
        }

        var rfq = await rfqs.GetAsync(id.CompanyId, id.RfqId, cancellationToken).ConfigureAwait(false) ?? throw RfqErrors.NotFound();
        var lines = new List<QuotationLineInput>();
        foreach (var row in content.Rows.Where(r => r.UnitPrice is not null))
        {
            var rfqLine = rfq.Lines.FirstOrDefault(l => l.Id == row.RfqLineId) ?? throw new ErpException(ErpErrorKind.Validation, QuotationErrorCodes.ResponseFileInvalid,
                $"Rândul {row.RowNumber} nu aparține cererii de ofertă.");
            var alternative = !string.IsNullOrWhiteSpace(row.AlternativeDescription);
            lines.Add(new QuotationLineInput(rfqLine.Id, alternative ? null : rfqLine.ItemVariantId, alternative ? row.AlternativeDescription : rfqLine.Description,
                rfqLine.UomId, rfqLine.Qty, row.MinQty ?? 0m, row.UnitPrice!.Value, row.DiscountPct ?? 0m, row.LeadTimeDays, alternative, row.Notes));
        }

        if (lines.Count == 0)
        {
            throw new ErpException(ErpErrorKind.Validation, QuotationErrorCodes.ResponseFileInvalid, "Fișierul nu are niciun preț completat.");
        }

        var today = OrderDays.Today(time);
        var quoteDate = content.QuoteDate ?? today;
        var saved = await writer.SaveAsync(new SaveSupplierQuotation(null, id.PartnerId, rfq.Header.Id, content.SupplierReference, quoteDate,
            content.ValidUntil ?? quoteDate.AddDays(30), content.CurrencyCode ?? rfq.Header.CurrencyCode ?? "RON", content.PaymentTermDays, content.LeadTimeDays,
            content.Incoterm, content.IncotermPlace, content.FreightAmount ?? 0m, content.MinOrderAmount, content.Notes, lines, true, request.ReplaceActive), 2,
            cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.SupplierQuotation", saved.Id, new { saved.Number, Imported = true, Rfq = rfq.Header.Number });
        return saved;
    }
}

internal sealed class ExtendSupplierQuotationHandler(IQuotationStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<ExtendSupplierQuotation, int>
{
    public async Task<int> Handle(ExtendSupplierQuotation request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            throw new ErpValidationException(new Dictionary<string, string[]>(StringComparer.Ordinal) { ["reason"] = ["Confirmarea furnizorului (motivul) este obligatorie."] });
        }

        await store.ExtendAsync(context.CompanyId, request.Id, request.ValidUntil, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.SupplierQuotation", request.Id, new { request.ValidUntil, Reason = request.Reason.Trim() });
        return 1;
    }
}
