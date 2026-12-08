using System.Text.Json;
using Erp.Core.Contracts;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Application.Orders;

/// <summary>
/// Exceptiile A3 in jurnalul A7 (A3 „Jurnalul de exceptii”, A7 3.5), scrise in tranzactia care le aproba: pretul manual sau peste pretul propus (lista, contractul,
/// ultimul pret, oferta) la aprobarea comenzii si revizia unei comenzi confirmate de furnizor, la trimiterea ei (direct sau dupa reaprobare).
/// </summary>
public sealed class PurchaseOrderExceptions(IPurchaseOrderStore store, IPurchaseExceptionWriter exceptions, IPrecisionService precision, ICurrentContext context)
{
    /// <summary>La aprobarea comenzii (ultimul nivel sau fara aprobare ceruta): cate o exceptie pe linia cu pret manual sau peste cel propus.</summary>
    public async Task RecordPriceOverridesAsync(long orderId, CancellationToken ct)
    {
        var companyId = context.CompanyId;
        var detail = await store.GetAsync(companyId, orderId, ct).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        var h = detail.Header;
        var overridden = detail.Lines.Where(l => PurchaseOrderExceptionRules.IsPriceOverride(l.PriceSource, l.UnitPrice, l.ProposedUnitPrice)).ToList();
        if (overridden.Count == 0)
        {
            return;
        }

        var info = await precision.ResolveAsync(companyId, null, null, ct).ConfigureAwait(false);
        var rate = h.NetAmount == 0m ? 0m : h.NetAmountRon / h.NetAmount;
        foreach (var line in overridden)
        {
            var amountRon = precision.RoundAmount(PurchaseOrderExceptionRules.OverrideShare(line.NetAmount, line.UnitPrice, line.ProposedUnitPrice, line.PriceSource) * rate, info);
            var details = JsonSerializer.Serialize(new { line.LineNumber, line.VariantCode, Source = line.PriceSource.ToString(), line.ProposedUnitPrice, line.UnitPrice, h.CurrencyCode });
            await exceptions.WriteAsync(new PurchaseExceptionDto(companyId, PurchaseExceptionCodes.OrderPriceOverride, PurchaseDocumentTypes.PurchaseOrder, h.Id, line.Id,
                h.PartnerId, amountRon, details, h.SubmittedBy ?? h.CreatedBy, context.UserId,
                string.IsNullOrWhiteSpace(line.PriceReason) ? PurchaseOrderExceptionRules.DefaultPriceReason(line.PriceSource) : line.PriceReason.Trim()), ct).ConfigureAwait(false);
        }
    }

    /// <summary>La trimiterea reviziei unei comenzi deja confirmate de furnizor: cine a revizuit, cine a aprobat (el insusi fara reaprobare), motivul si diferenta in lei.</summary>
    public async Task RecordRevisionAfterConfirmationAsync(long orderId, CancellationToken ct)
    {
        var companyId = context.CompanyId;
        var detail = await store.GetAsync(companyId, orderId, ct).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        var h = detail.Header;
        // Doar confirmarea furnizorului conteaza: fara confirmare ceruta, trimiterea marcheaza singura comanda ca confirmata (A3 4.3).
        if (!h.ConfirmationRequired || h.ConfirmedAt is null)
        {
            return;
        }

        var revision = (await store.ListRevisionsAsync(companyId, orderId, ct).ConfigureAwait(false)).OrderByDescending(r => r.Revision).FirstOrDefault();
        if (revision is null)
        {
            return;
        }

        var details = JsonSerializer.Serialize(new { revision.Revision, revision.NetAmountRonBefore, revision.NetAmountRonAfter, revision.RequiredReapproval });
        await exceptions.WriteAsync(new PurchaseExceptionDto(companyId, PurchaseExceptionCodes.OrderRevisedAfterConfirmation, PurchaseDocumentTypes.PurchaseOrder, h.Id, null,
            h.PartnerId, revision.NetAmountRonAfter - revision.NetAmountRonBefore, details, revision.ChangedBy, context.UserId, revision.Reason), ct).ConfigureAwait(false);
    }
}

/// <summary>Regulile pure ale exceptiilor A3.</summary>
public static class PurchaseOrderExceptionRules
{
    /// <summary>Peste pretul propus, sau manual cand nu exista propunere; un pret manual sub propunere nu e o abatere.</summary>
    public static bool IsPriceOverride(OrderPriceSource source, decimal unitPrice, decimal? proposed) =>
        proposed is { } p ? unitPrice > p : source == OrderPriceSource.Manual;

    /// <summary>Valoarea abaterii in moneda comenzii: toata linia la pretul manual fara propunere, altfel partea de peste pretul propus.</summary>
    public static decimal OverrideShare(decimal netAmount, decimal unitPrice, decimal? proposed, OrderPriceSource source) =>
        proposed is { } p && unitPrice > 0m && unitPrice > p ? netAmount * (unitPrice - p) / unitPrice
        : source == OrderPriceSource.Manual && proposed is null ? netAmount : 0m;

    public static string DefaultPriceReason(OrderPriceSource source) =>
        source == OrderPriceSource.Manual ? "Preț introdus manual" : "Preț peste prețul propus";
}
