using System.Globalization;
using Erp.Core.Contracts;
using Erp.Purchasing.Application.Needs;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Suppliers;
using Erp.Purchasing.Contracts;
using FluentValidation;

namespace Erp.Purchasing.Application.Quotations;

// Cererile de oferta (02.04 A2 3.4, 4.3 pasul 4, 4.4; pasul A2.3): ciorna manuala (CO-MAN) sau din necesar (CO-NC, cate una pe achizitor), furnizorii invitati,
// trimiterea cu numarul CO si Excelul de raspuns semnat, refuzul si „fara raspuns” la termen.

public static class RfqStatus
{
    public const byte Draft = 1;
    public const byte Sent = 3;
    public const byte Closed = 4;
    public const byte Awarded = 5;
    public const byte Cancelled = 9;
}

public static class RfqSupplierStatus
{
    public const byte ToSend = 1;
    public const byte Sent = 2;
    public const byte Responded = 3;
    public const byte Declined = 4;
    public const byte NoResponse = 5;
}

public sealed record RfqHeaderDto(long Id, string? Number, DateOnly DocDate, int TransactionTypeId, string TransactionCode, int BuyerUserId, string? BuyerName,
    DateOnly ResponseDueAt, int? DeliveryWarehouseId, DateOnly? DeliveryDate, string? CurrencyCode, string? Incoterm, string? MessageToSuppliers, string Language,
    decimal EstimatedValueRon, byte Status, DateTime? SentAt, DateTime? AwardedAt, string? CancelReason, byte[] RowVersion);

public sealed record RfqLineDto(long Id, short LineNumber, int? ItemVariantId, string? VariantCode, string? VariantName, string? Description, int UomId, string UomCode,
    decimal UomFactor, decimal Qty, DateOnly? NeededBy, string? Specification, long? NeedLineId, long? NeedId, int? NeedWarehouseId, decimal? EstimatedUnitPriceRon);

public sealed record RfqSupplierDto(long Id, int PartnerId, string PartnerName, string? FiscalCode, string? ContactEmail, string Language, byte Status, DateTime? SentAt,
    DateTime? RespondedAt, string? DeclineReason, long? QuotationId, bool IsBlocked);

public sealed record RfqDetail(RfqHeaderDto Header, IReadOnlyList<RfqLineDto> Lines, IReadOnlyList<RfqSupplierDto> Suppliers);

public sealed record RfqRow(long Id, string? Number, DateOnly DocDate, string? BuyerName, DateOnly ResponseDueAt, byte Status, int LineCount, int SupplierCount,
    int QuotationCount, decimal EstimatedValueRon);

public sealed record RfqLineInput(int? ItemVariantId, string? Description, int? UomId, decimal Qty, DateOnly? NeededBy, string? Specification,
    decimal? EstimatedUnitPriceRon);

public sealed record RfqSupplierInput(int PartnerId, string? ContactEmail, string? Language);

/// <summary>Randul de salvat (UM-ul si factorul rezolvate, legatura cu necesarul).</summary>
public sealed record RfqLineSave(short LineNumber, int? ItemVariantId, string? Description, int UomId, decimal UomFactor, decimal Qty, DateOnly? NeededBy,
    string? Specification, long? NeedLineId, decimal? EstimatedUnitPriceRon);

public sealed record RfqSave(long? Id, int TransactionTypeId, DateOnly DocDate, int BuyerUserId, DateOnly ResponseDueAt, int? DeliveryWarehouseId, DateOnly? DeliveryDate,
    string? CurrencyCode, string? Incoterm, string? MessageToSuppliers, string Language, IReadOnlyList<RfqLineSave> Lines, IReadOnlyList<RfqSupplierInput> Suppliers,
    byte[]? RowVersion);

/// <summary>O linie de necesar de pus in cererea de oferta (purch.usp_Rfq_NeedLines): UM-ul rezolvat si valoarea estimata in lei pe UM-ul liniei.</summary>
public sealed record RfqNeedLine(long NeedLineId, int? ItemVariantId, string? Description, int? WarehouseId, int UomId, decimal UomFactor, decimal QtyBase, DateOnly NeededBy,
    int? BuyerUserId, decimal? UnitPrice, string? CurrencyCode, decimal DiscountPct);

/// <summary>Un furnizor nou trimis: datele Excelului de raspuns.</summary>
public sealed record RfqSentSupplier(long RfqSupplierId, int PartnerId, string PartnerName, string? ContactEmail, string Language);

public sealed record RfqSent(long Id, string Number, int SentSuppliers, int Emailed);

/// <summary>O linie a Excelului de raspuns, cu codul furnizorului din catalog cand exista (A1 3.5).</summary>
public sealed record RfqResponseLine(long RfqLineId, short LineNumber, string? VariantCode, string? SupplierCode, string Name, string UomCode, decimal Qty, DateOnly? NeededBy,
    string? Specification);

/// <summary>Continutul Excelului de raspuns pentru un furnizor; Token e identificatorul semnat al cererii si al furnizorului (foaia ascunsa).</summary>
public sealed record RfqResponseSheet(string RfqNumber, string CompanyName, string SupplierName, DateOnly ResponseDueAt, string? CurrencyCode, string Language, string Token,
    IReadOnlyList<RfqResponseLine> Lines);

/// <summary>Un rand completat de furnizor; AlternativeDescription umplut inseamna produs propus in locul celui cerut.</summary>
public sealed record RfqResponseRow(int RowNumber, long RfqLineId, decimal? UnitPrice, decimal? DiscountPct, decimal? MinQty, short? LeadTimeDays, string? Notes,
    string? AlternativeDescription);

public sealed record RfqResponseContent(string? Token, string? SupplierReference, DateOnly? QuoteDate, DateOnly? ValidUntil, string? CurrencyCode, short? PaymentTermDays,
    short? LeadTimeDays, string? Incoterm, string? IncotermPlace, decimal? FreightAmount, decimal? MinOrderAmount, string? Notes, IReadOnlyList<RfqResponseRow> Rows);

/// <summary>Excelul de raspuns (A2 3.4, 4.4): scrierea pentru furnizor si citirea la import (ErpValidationException pe „file” pentru un fisier necitibil).</summary>
public interface IRfqResponseFile
{
    byte[] Write(RfqResponseSheet sheet);

    RfqResponseContent Read(byte[] content);
}

public interface IRfqStore
{
    Task<long> SaveAsync(int companyId, RfqSave rfq, int userId, CancellationToken ct);

    Task<RfqDetail?> GetAsync(int companyId, long id, CancellationToken ct);

    Task<IReadOnlyList<RfqRow>> ListAsync(int companyId, byte? status, DateOnly? from, DateOnly? to, bool all, CancellationToken ct);

    Task<IReadOnlyList<RfqNeedLine>> GetNeedLinesAsync(int companyId, long needId, CancellationToken ct);

    Task<IReadOnlyList<RfqSentSupplier>> SendAsync(int companyId, long id, string? number, DateOnly today, int userId, CancellationToken ct);

    Task InviteSupplierAsync(int companyId, long id, RfqSupplierInput supplier, CancellationToken ct);

    Task SetSupplierStatusAsync(int companyId, long id, int partnerId, byte status, string? reason, CancellationToken ct);

    Task CancelAsync(int companyId, long id, string reason, int userId, CancellationToken ct);

    Task<IReadOnlyList<ExpiredRfq>> ExpireResponsesAsync(int companyId, DateOnly today, CancellationToken ct);

    Task<IReadOnlyList<RfqResponseLine>> GetResponseLinesAsync(int companyId, long id, int partnerId, CancellationToken ct);
}

/// <summary>Regulile cererii: termenul de raspuns propus in zile lucratoare si verificarea lui (53117), identificatorul semnat al Excelului.</summary>
public static class RfqRules
{
    public const string ResponsePurpose = "Purchasing.RfqResponse.v1";

    public static DateOnly AddWorkingDays(DateOnly from, int days)
    {
        var date = from;
        while (days > 0)
        {
            date = date.AddDays(1);
            if (date.DayOfWeek is not DayOfWeek.Saturday and not DayOfWeek.Sunday)
            {
                days--;
            }
        }

        return date;
    }

    public static void CheckDueDate(DateOnly due, DateOnly today, DateOnly? delivery)
    {
        if (due < today || (delivery is { } d && due > d))
        {
            throw new ErpException(ErpErrorKind.Validation, QuotationErrorCodes.DueDateInvalid, "Termenul de răspuns e în trecut sau după data de livrare dorită.");
        }
    }

    public static string Payload(int companyId, long rfqId, int partnerId) =>
        string.Create(CultureInfo.InvariantCulture, $"rfq:{companyId}:{rfqId}:{partnerId}");

    public static (int CompanyId, long RfqId, int PartnerId)? Parse(string? payload)
    {
        var parts = payload?.Split(':');
        return parts is ["rfq", var c, var r, var p] && int.TryParse(c, CultureInfo.InvariantCulture, out var company)
            && long.TryParse(r, CultureInfo.InvariantCulture, out var rfq) && int.TryParse(p, CultureInfo.InvariantCulture, out var partner)
            ? (company, rfq, partner) : null;
    }
}

internal static class RfqErrors
{
    public static ErpException NotFound() => new(ErpErrorKind.NotFound, "PURCH_NOT_FOUND", "Cererea de ofertă nu există.");

    public static ErpException NotEditable() => new(ErpErrorKind.Conflict, "PURCH_INVALID_DATA", "Cererea de ofertă nu mai e în ciornă.");

    public static async Task<TransactionTypeDto> TransactionAsync(ITransactionTypeService transactions, int companyId, string documentType, string code, CancellationToken ct) =>
        (await transactions.ListForUserAsync(companyId, documentType, ct).ConfigureAwait(false)).FirstOrDefault(t => t.Code == code)
        ?? throw new ErpException(ErpErrorKind.Conflict, "PURCH_INVALID_DATA", $"Tranzacția {code} nu e activă pentru utilizator.");
}

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.RfqManage)]
public sealed record ListRfqs(byte? Status = null, DateOnly? From = null, DateOnly? To = null, bool All = false) : IQuery<IReadOnlyList<RfqRow>>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.RfqManage)]
public sealed record GetRfq(long Id) : IQuery<RfqDetail>;

/// <summary>Cererea manuala (CO-MAN) in ciorna: liniile codificate sau descrise, furnizorii invitati; termenul implicit DocDate + RfqResponseDays lucratoare.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.RfqManage)]
[Audited("Purch.Rfq.Save")]
public sealed record SaveRfq(long? Id, DateOnly? ResponseDueAt, int? DeliveryWarehouseId, DateOnly? DeliveryDate, string? CurrencyCode, string? Incoterm,
    string? MessageToSuppliers, string? Language, IReadOnlyList<RfqLineInput> Lines, IReadOnlyList<RfqSupplierInput> Suppliers, byte[]? RowVersion) : ICommand<long>;

internal sealed class SaveRfqValidator : AbstractValidator<SaveRfq>
{
    public SaveRfqValidator() => RuleForEach(x => x.Suppliers).ChildRules(supplier => supplier.RuleFor(s => s.ContactEmail).OptionalEmail());
}

/// <summary>CO-NC (4.3 pasul 4): liniile „Cerere de oferta” ale necesarului validat devin cate o cerere pe achizitor, cu legaturile RFQ.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.NeedManage)]
[Audited("Purch.Rfq.FromNeed")]
public sealed record GenerateRfqFromNeed(long NeedId, IReadOnlyList<long>? LineIds = null) : ICommand<IReadOnlyList<long>>;

/// <summary>Un furnizor adaugat dupa trimitere (cererea ramane deschisa pana la atribuire).</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.RfqManage)]
[Audited("Purch.Rfq.Invite")]
public sealed record InviteRfqSupplier(long RfqId, int PartnerId, string? ContactEmail, string? Language) : ICommand<int>;

internal sealed class InviteRfqSupplierValidator : AbstractValidator<InviteRfqSupplier>
{
    public InviteRfqSupplierValidator() => RuleFor(x => x.ContactEmail).OptionalEmail();
}

/// <summary>Trimiterea (4.4 pasul 2): numarul CO la prima trimitere, Excelul de raspuns semnat ca atasament si emailul prin outbox, pentru furnizorii netrimisi.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.RfqManage)]
[Audited("Purch.Rfq.Send")]
public sealed record SendRfq(long Id) : ICommand<RfqSent>;

/// <summary>Refuzul furnizorului (4.4 pasul 3), cu motiv.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.RfqManage)]
[Audited("Purch.Rfq.SupplierStatus")]
public sealed record DeclineRfq(long RfqId, int PartnerId, string Reason) : ICommand<int>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.RfqManage)]
[Audited("Purch.Rfq.Cancel")]
/// <remarks>Cu <c>NotifySuppliers</c>, furnizorii invitati care nu au refuzat primesc emailul de anulare (optional); numai pentru o cerere deja trimisa.</remarks>
public sealed record CancelRfq(long Id, string Reason, bool NotifySuppliers = false) : ICommand<int>;

/// <summary>La termen, furnizorii trimisi fara raspuns trec in „Fara raspuns” (4.4 pasul 5); rulat zilnic de Worker.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.RfqManage)]
public sealed record ExpireRfqResponses : ICommand<int>;

/// <summary>O cerere de oferta ale carei raspunsuri au expirat: cumparatorul ei e anuntat (A1.3).</summary>
public sealed record ExpiredRfq(long RfqId, string Number, int BuyerUserId, int Suppliers);

/// <summary>Excelul de raspuns al unui furnizor invitat, pentru descarcare.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.RfqManage)]
public sealed record GetRfqResponseFile(long RfqId, int PartnerId) : IQuery<RfqResponseFileDto>;

/// <summary>PDF-ul cererii de oferta pentru un furnizor invitat (cu codurile lui din catalog), pentru previzualizare sau descarcare.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.RfqManage)]
public sealed record GetRfqPdf(long RfqId, int PartnerId) : IQuery<RfqResponseFileDto>;

public sealed record RfqResponseFileDto(string FileName, byte[] Content);

internal sealed class ListRfqsHandler(IRfqStore store, ICurrentContext context) : IQueryHandler<ListRfqs, IReadOnlyList<RfqRow>>
{
    public Task<IReadOnlyList<RfqRow>> Handle(ListRfqs request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.Status, request.From, request.To, request.All, cancellationToken);
}

internal sealed class GetRfqHandler(IRfqStore store, Suppliers.SupplierBlockGuard blocks, ICurrentContext context) : IQueryHandler<GetRfq, RfqDetail>
{
    public async Task<RfqDetail> Handle(GetRfq request, CancellationToken cancellationToken)
    {
        var rfq = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw RfqErrors.NotFound();
        var blocked = await blocks.BlockedAsync(rfq.Suppliers.Select(s => s.PartnerId), cancellationToken).ConfigureAwait(false);
        return blocked.Count == 0 ? rfq : rfq with { Suppliers = [.. rfq.Suppliers.Select(s => s with { IsBlocked = s.IsBlocked || blocked.ContainsKey(s.PartnerId) })] };
    }
}

internal sealed class SaveRfqHandler(IRfqStore store, IPurchaseOrderStore orders, IPurchaseSettingsProvider settings, ITransactionTypeService transactions,
    Erp.Inventory.Contracts.IWarehouseLookup warehouses, Suppliers.SupplierBlockGuard blocks, ICurrentContext context, TimeProvider time) : ICommandHandler<SaveRfq, long>
{
    public async Task<long> Handle(SaveRfq request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var today = OrderDays.Today(time);
        RfqDetail? existing = null;
        if (request.Id is { } id)
        {
            existing = await store.GetAsync(companyId, id, cancellationToken).ConfigureAwait(false) ?? throw RfqErrors.NotFound();
            if (existing.Header.Status != RfqStatus.Draft)
            {
                throw RfqErrors.NotEditable();
            }
        }

        if (request.Lines.Count == 0 || request.Lines.Any(l => l.Qty <= 0m || (l.ItemVariantId is null && (string.IsNullOrWhiteSpace(l.Description) || l.UomId is null))))
        {
            throw new ErpValidationException(new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                ["lines"] = ["Fiecare linie are o variantă sau o descriere cu unitatea de măsură, și o cantitate pozitivă."],
            });
        }

        await Receipts.ReceiptWarehouses.EnsureOfCompanyAsync(warehouses, companyId, [request.DeliveryWarehouseId], cancellationToken).ConfigureAwait(false);
        await blocks.EnsureNoneBlockedAsync(request.Suppliers.Select(s => s.PartnerId), cancellationToken).ConfigureAwait(false);
        var config = await settings.GetAsync(companyId, cancellationToken).ConfigureAwait(false);
        var docDate = existing?.Header.DocDate ?? today;
        var due = request.ResponseDueAt ?? RfqRules.AddWorkingDays(docDate, config.RfqResponseDays);
        RfqRules.CheckDueDate(due, today, request.DeliveryDate);
        var transaction = existing?.Header.TransactionTypeId
            ?? (await RfqErrors.TransactionAsync(transactions, companyId, PurchaseDocumentTypes.RequestForQuotation, "CO-MAN", cancellationToken).ConfigureAwait(false)).Id;

        // Liniile din necesar isi pastreaza legatura (cererea CO-NC editata in ciorna); UM-ul liniilor codificate se rezolva ca la comenzi.
        var coded = request.Lines.Where(l => l.ItemVariantId is not null).Select(l => new OrderItemKey(l.ItemVariantId!.Value, l.UomId)).Distinct().ToList();
        var items = coded.Count == 0 ? new Dictionary<(int, int?), OrderItemData>()
            : (await orders.LoadLineDataAsync(companyId, 0, coded, cancellationToken).ConfigureAwait(false)).Items.ToDictionary(i => (i.ItemVariantId, i.RequestedUomId));
        var lines = new List<RfqLineSave>();
        short number = 0;
        foreach (var line in request.Lines)
        {
            number++;
            var previous = existing?.Lines.FirstOrDefault(l => l.LineNumber == number && l.ItemVariantId == line.ItemVariantId);
            if (line.ItemVariantId is { } variant)
            {
                if (!items.TryGetValue((variant, line.UomId), out var item) || item.FactorToBase is not { } factor || factor <= 0m)
                {
                    throw new ErpException(ErpErrorKind.Validation, "PURCH_UOM_NOT_IN_ITEM_SET", "O linie are o variantă inexistentă sau o unitate de măsură din afara setului articolului.");
                }

                lines.Add(new RfqLineSave(number, variant, line.Description?.Trim(), item.UomId, factor, line.Qty, line.NeededBy, line.Specification?.Trim(), previous?.NeedLineId,
                    line.EstimatedUnitPriceRon));
            }
            else
            {
                lines.Add(new RfqLineSave(number, null, line.Description!.Trim(), line.UomId!.Value, previous?.UomFactor ?? 1m, line.Qty, line.NeededBy, line.Specification?.Trim(),
                    previous?.NeedLineId, line.EstimatedUnitPriceRon));
            }
        }

        var save = new RfqSave(request.Id, transaction, docDate, existing?.Header.BuyerUserId ?? context.UserId, due, request.DeliveryWarehouseId, request.DeliveryDate,
            request.CurrencyCode?.Trim().ToUpperInvariant(), request.Incoterm?.Trim().ToUpperInvariant(), request.MessageToSuppliers?.Trim(),
            request.Language is "en" ? "en" : "ro", lines, Distinct(request.Suppliers), request.RowVersion);
        return await store.SaveAsync(companyId, save, context.UserId, cancellationToken).ConfigureAwait(false);
    }

    private static List<RfqSupplierInput> Distinct(IReadOnlyList<RfqSupplierInput> suppliers) =>
        [.. suppliers.GroupBy(s => s.PartnerId).Select(g => g.First() with { ContactEmail = g.First().ContactEmail?.Trim(), Language = g.First().Language is "en" ? "en" : "ro" })];
}

internal sealed class GenerateRfqFromNeedHandler(IRfqStore store, IPurchaseNeedStore needs, IDocumentLinkService links, IPurchaseSettingsProvider settings,
    IExchangeRateProvider rates, ITransactionTypeService transactions, ICurrentContext context, TimeProvider time, IAuditScope audit)
    : ICommandHandler<GenerateRfqFromNeed, IReadOnlyList<long>>
{
    public async Task<IReadOnlyList<long>> Handle(GenerateRfqFromNeed request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var today = OrderDays.Today(time);
        var need = await needs.GetAsync(companyId, request.NeedId, cancellationToken).ConfigureAwait(false)
            ?? throw new ErpException(ErpErrorKind.NotFound, "PURCH_NOT_FOUND", "Necesarul nu există.");
        if (need.Header.Status != 3)
        {
            throw new ErpException(ErpErrorKind.Conflict, "PURCH_INVALID_DATA", "Cererile de ofertă se generează dintr-un necesar validat.");
        }

        var transaction = await RfqErrors.TransactionAsync(transactions, companyId, PurchaseDocumentTypes.RequestForQuotation, "CO-NC", cancellationToken).ConfigureAwait(false);
        var chosen = need.Lines.Where(l => l.Action == NeedAction.RequestQuotation && (request.LineIds is null || request.LineIds.Contains(l.Id))).Select(l => l.Id).ToHashSet();

        // Grupurile RFQ sunt informative (decizia 9): o linie deja pusa intr-o cerere activa nu se mai propune.
        var keys = chosen.Select(id => new SourceLineKey(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.PurchaseNeed, need.Header.Id, id, PurchaseConsumptionGroups.Rfq))
            .ToList();
        var taken = keys.Count == 0 ? [] : (await links.GetAvailableAsync(keys, cancellationToken).ConfigureAwait(false))
            .Where(a => a.Consumed + a.InDraft > 0m).Select(a => a.Line.LineId!.Value).ToHashSet();
        var lines = (await store.GetNeedLinesAsync(companyId, need.Header.Id, cancellationToken).ConfigureAwait(false))
            .Where(l => chosen.Contains(l.NeedLineId) && !taken.Contains(l.NeedLineId)).ToList();
        var config = await settings.GetAsync(companyId, cancellationToken).ConfigureAwait(false);
        var due = RfqRules.AddWorkingDays(today, config.RfqResponseDays);
        var created = new List<long>();
        foreach (var group in lines.GroupBy(l => l.BuyerUserId ?? context.UserId))
        {
            var groupLines = group.ToList();
            var warehouses = groupLines.Select(l => l.WarehouseId).Distinct().ToList();
            var saves = new List<RfqLineSave>();
            short number = 0;
            foreach (var l in groupLines)
            {
                decimal? estimate = null;
                if (l.UnitPrice is { } price)
                {
                    var rate = (l.CurrencyCode ?? "RON") == "RON" ? 1m : (await rates.GetRateAsync(l.CurrencyCode!, today, cancellationToken).ConfigureAwait(false)).PerUnit;
                    estimate = price * (1 - l.DiscountPct / 100m) * rate;
                }

                saves.Add(new RfqLineSave(++number, l.ItemVariantId, l.Description, l.UomId, l.UomFactor, l.QtyBase / l.UomFactor, l.NeededBy, null, l.NeedLineId, estimate));
            }

            var neededBy = groupLines.Min(l => l.NeededBy);
            var save = new RfqSave(null, transaction.Id, today, group.Key, neededBy < due ? today : due, warehouses.Count == 1 ? warehouses[0] : null, neededBy, null, null,
                $"Din necesarul {need.Header.Number}", "ro", saves, [], null);
            var id = await store.SaveAsync(companyId, save, context.UserId, cancellationToken).ConfigureAwait(false);
            var rfq = (await store.GetAsync(companyId, id, cancellationToken).ConfigureAwait(false))!;
            var requests = rfq.Lines.Where(l => l.NeedLineId is not null).Select(l => new LinkRequest(new SourceLineKey(PurchaseDocumentTypes.Module,
                PurchaseDocumentTypes.PurchaseNeed, need.Header.Id, l.NeedLineId, PurchaseConsumptionGroups.Rfq), l.Id, l.Qty * l.UomFactor, null, null)).ToList();
            await links.ConsumeAsync(companyId, new DocumentRef(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.RequestForQuotation, id), transaction.Id, requests,
                LinkState.Active, cancellationToken).ConfigureAwait(false);
            created.Add(id);
        }

        audit.Describe("Purch.PurchaseNeed", need.Header.Id, new { Rfqs = created });
        return created;
    }
}

internal sealed class InviteRfqSupplierHandler(IRfqStore store, Suppliers.SupplierBlockGuard blocks, ICurrentContext context) : ICommandHandler<InviteRfqSupplier, int>
{
    public async Task<int> Handle(InviteRfqSupplier request, CancellationToken cancellationToken)
    {
        await blocks.EnsureNotBlockedAsync(request.PartnerId, cancellationToken).ConfigureAwait(false);
        await store.InviteSupplierAsync(context.CompanyId, request.RfqId, new RfqSupplierInput(request.PartnerId, request.ContactEmail?.Trim(),
            request.Language is "en" ? "en" : "ro"), cancellationToken).ConfigureAwait(false);
        return 1;
    }
}

internal sealed class SendRfqHandler(IRfqStore store, ISupplierTermsStore supplierTerms, RfqSupplierDocuments documents, IAttachmentStore attachments,
    IEmailOutbox email, INumberSeriesService numbers, ICompanyDirectory companies, Suppliers.SupplierBlockGuard blocks, ICurrentContext context, TimeProvider time)
    : ICommandHandler<SendRfq, RfqSent>
{
    private static readonly CultureInfo Romanian = CultureInfo.GetCultureInfo("ro-RO");

    public async Task<RfqSent> Handle(SendRfq request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var today = OrderDays.Today(time);
        var rfq = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw RfqErrors.NotFound();
        // Numai cei care primesc cererea acum: unul care a primit-o inainte de blocare nu opreste trimiterea catre ceilalti.
        await blocks.EnsureNoneBlockedAsync(rfq.Suppliers.Where(s => s.Status == RfqSupplierStatus.ToSend).Select(s => s.PartnerId), cancellationToken).ConfigureAwait(false);
        var number = rfq.Header.Number;
        if (number is null && rfq.Lines.Count > 0 && rfq.Suppliers.Count > 0 && rfq.Header.Status == RfqStatus.Draft)
        {
            RfqRules.CheckDueDate(rfq.Header.ResponseDueAt, today, rfq.Header.DeliveryDate);
            number = (await numbers.NextAsync(companyId, PurchaseDocumentTypes.RequestForQuotation, rfq.Header.DocDate, cancellationToken).ConfigureAwait(false)).Formatted;
        }

        var sent = await store.SendAsync(companyId, rfq.Header.Id, number, today, context.UserId, cancellationToken).ConfigureAwait(false);
        var company = await companies.GetAtAsync(companyId, today, cancellationToken).ConfigureAwait(false);
        var emailed = 0;
        foreach (var supplier in sent)
        {
            // PDF-ul cererii si Excelul de raspuns, amandoua cu codurile furnizorului din catalog (A2 3.4 „Trimiterea”).
            var (excel, pdf) = await documents.BuildAsync(rfq, (supplier.PartnerId, supplier.PartnerName, supplier.Language), number!, cancellationToken).ConfigureAwait(false);
            int pdfId, attachmentId;
            using (var stream = new MemoryStream(pdf.Content, writable: false))
            {
                pdfId = await attachments.SaveAsync(PurchaseDocumentTypes.RequestForQuotation, rfq.Header.Id, pdf.FileName, "application/pdf", stream, cancellationToken)
                    .ConfigureAwait(false);
            }

            using (var stream = new MemoryStream(excel.Content, writable: false))
            {
                attachmentId = await attachments.SaveAsync(PurchaseDocumentTypes.RequestForQuotation, rfq.Header.Id, excel.FileName,
                    "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", stream, cancellationToken).ConfigureAwait(false);
            }

            var terms = await supplierTerms.GetAsync(companyId, supplier.PartnerId, cancellationToken).ConfigureAwait(false);
            var recipient = new[] { supplier.ContactEmail, terms.OrderEmail, terms.PartnerEmail }.FirstOrDefault(e => !string.IsNullOrWhiteSpace(e));
            if (recipient is null)
            {
                continue;
            }

            var body = supplier.Language == "en"
                ? $"""
                    Dear partners,

                    Please find attached our request for quotation {number}. Kindly fill in the attached Excel file (prices, discounts, lead times) and send it back by {rfq.Header.ResponseDueAt.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)}, replying to this message.

                    {rfq.Header.MessageToSuppliers}

                    Best regards,
                    {rfq.Header.BuyerName}
                    {company.Name}
                    """
                : $"""
                    Stimați parteneri,

                    Vă transmitem cererea de ofertă {number}. Vă rugăm să completați fișierul Excel atașat (prețuri, reduceri, termene de livrare) și să ni-l trimiteți până la {rfq.Header.ResponseDueAt.ToString("dd.MM.yyyy", Romanian)}, răspunzând la acest mesaj.

                    {rfq.Header.MessageToSuppliers}

                    Cu stimă,
                    {rfq.Header.BuyerName}
                    {company.Name}
                    """;
            await email.EnqueueAsync(new EmailRequest(recipient.Trim(), null, $"Cerere de ofertă {number} · {company.Name}", body, false, [pdfId, attachmentId],
                PurchaseDocumentTypes.RequestForQuotation, rfq.Header.Id), cancellationToken).ConfigureAwait(false);
            emailed++;
        }

        return new RfqSent(rfq.Header.Id, number!, sent.Count, emailed);
    }
}

internal sealed class DeclineRfqHandler(IRfqStore store, ICurrentContext context) : ICommandHandler<DeclineRfq, int>
{
    public async Task<int> Handle(DeclineRfq request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            throw new ErpValidationException(new Dictionary<string, string[]>(StringComparer.Ordinal) { ["reason"] = ["Motivul refuzului este obligatoriu."] });
        }

        await store.SetSupplierStatusAsync(context.CompanyId, request.RfqId, request.PartnerId, RfqSupplierStatus.Declined, request.Reason.Trim(), cancellationToken)
            .ConfigureAwait(false);
        return 1;
    }
}

internal sealed class CancelRfqHandler(IRfqStore store, IDocumentLinkService links, RfqSupplierMails mails, ICurrentContext context) : ICommandHandler<CancelRfq, int>
{
    public async Task<int> Handle(CancelRfq request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            throw new ErpValidationException(new Dictionary<string, string[]>(StringComparer.Ordinal) { ["reason"] = ["Motivul anulării este obligatoriu."] });
        }

        var wasSent = request.NotifySuppliers
            && (await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false))?.Header.SentAt is not null;
        await store.CancelAsync(context.CompanyId, request.Id, request.Reason.Trim(), context.UserId, cancellationToken).ConfigureAwait(false);
        if (wasSent)
        {
            await mails.NotifyCancelledAsync(request.Id, request.Reason.Trim(), cancellationToken).ConfigureAwait(false);
        }

        await links.DeactivateAsync(new DocumentRef(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.RequestForQuotation, request.Id), cancellationToken).ConfigureAwait(false);
        return 1;
    }
}

internal sealed class ExpireRfqResponsesHandler(IRfqStore store, INotificationService notifications, ICurrentContext context, TimeProvider time)
    : ICommandHandler<ExpireRfqResponses, int>
{
    public async Task<int> Handle(ExpireRfqResponses request, CancellationToken cancellationToken)
    {
        var expired = await store.ExpireResponsesAsync(context.CompanyId, OrderDays.Today(time), cancellationToken).ConfigureAwait(false);
        foreach (var rfq in expired)
        {
            await notifications.NotifyUsersAsync([rfq.BuyerUserId], new NotificationDto("Purch.RfqResponseOverdue", $"Cererea de ofertă {rfq.Number}: termen depășit",
                $"{rfq.Suppliers} furnizori nu au răspuns până la termen. Reluați sau închideți cererea.", $"/achizitii/cereri-oferta/{rfq.RfqId}", "Rfq", rfq.RfqId,
                $"rfq-overdue:{rfq.RfqId}"), cancellationToken).ConfigureAwait(false);
        }

        return expired.Sum(r => r.Suppliers);
    }
}

internal sealed class GetRfqResponseFileHandler(IRfqStore store, RfqSupplierDocuments documents, ICurrentContext context)
    : IQueryHandler<GetRfqResponseFile, RfqResponseFileDto>, IQueryHandler<GetRfqPdf, RfqResponseFileDto>
{
    public async Task<RfqResponseFileDto> Handle(GetRfqResponseFile request, CancellationToken cancellationToken) =>
        Dto((await BuildAsync(request.RfqId, request.PartnerId, cancellationToken).ConfigureAwait(false)).Excel);

    public async Task<RfqResponseFileDto> Handle(GetRfqPdf request, CancellationToken cancellationToken) =>
        Dto((await BuildAsync(request.RfqId, request.PartnerId, cancellationToken).ConfigureAwait(false)).Pdf);

    private static RfqResponseFileDto Dto(RfqSupplierFile file) => new(file.FileName, file.Content);

    private async Task<(RfqSupplierFile Excel, RfqSupplierFile Pdf)> BuildAsync(long rfqId, int partnerId, CancellationToken ct)
    {
        var rfq = await store.GetAsync(context.CompanyId, rfqId, ct).ConfigureAwait(false) ?? throw RfqErrors.NotFound();
        var supplier = rfq.Suppliers.FirstOrDefault(s => s.PartnerId == partnerId)
            ?? throw new ErpException(ErpErrorKind.Conflict, QuotationErrorCodes.SupplierNotInvited, "Furnizorul nu e invitat la cerere.");
        return await documents.BuildAsync(rfq, (supplier.PartnerId, supplier.PartnerName, supplier.Language), rfq.Header.Number ?? $"CO-ciorna-{rfq.Header.Id}", ct).ConfigureAwait(false);
    }
}
