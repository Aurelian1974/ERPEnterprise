using System.Globalization;
using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Application.Receipts;

internal static class ReceiptErrors
{
    public static ErpException NotFound() => new(ErpErrorKind.NotFound, "PURCH_NOT_FOUND", "NIR-ul nu există.");

    public static ErpException NotEditable() => new(ErpErrorKind.Conflict, PurchaseReceiptErrorCodes.ReceiptNotEditable, "NIR-ul nu se mai poate modifica în starea lui actuală.");

    public static ErpException WarehouseInvalid() => new(ErpErrorKind.Conflict, PurchaseReceiptErrorCodes.ReceiptWarehouseInvalid,
        "Gestiunea nu există în firmă, este inactivă sau blocată.");

    public static ErpException OverTolerance(string message) => new(ErpErrorKind.Conflict, PurchaseReceiptErrorCodes.ReceiptOverTolerance, message);

    public static ErpException Invalid(string message) => new(ErpErrorKind.Validation, "PURCH_INVALID_DATA", message);

    public static ErpException Reference(string message) => new(ErpErrorKind.Validation, "PURCH_INVALID_REFERENCE", message);
}

/// <summary>Gestiunea unui NIR: din firma curentă, activă și neblocată (A4 3.2, 53302).</summary>
/// <summary>Luna contabilă a documentelor de recepție (P4): închisă = refuz, cu același cod ca pipeline-ul Nucleului.</summary>
internal static class ReceiptPeriods
{
    public static async Task EnsureOpenAsync(IPeriodLock periods, int companyId, DateOnly date, CancellationToken ct)
    {
        if (await periods.IsClosedAsync(companyId, date, ct).ConfigureAwait(false))
        {
            throw ErpException.Conflict(CoreErrorCodes.PeriodClosed, $"Luna datei {date:dd.MM.yyyy} este închisă.");
        }
    }
}

internal static class ReceiptWarehouses
{
    /// <summary>Gestiunea de recepție: a firmei, activă, neblocată și permisă utilizatorului (DimensionScope, A4 8).</summary>
    public static async Task EnsureUsableAsync(IWarehouseLookup warehouses, ICurrentContext context, int warehouseId, CancellationToken ct)
    {
        var warehouse = await warehouses.GetAsync(warehouseId, ct).ConfigureAwait(false);
        if (warehouse is null || warehouse.CompanyId != context.CompanyId || !warehouse.IsActive || warehouse.IsBlocked
            || !context.HasPermission(PurchasingPermissions.ReceiptView, new DimensionRef(DimensionTypes.Warehouse, warehouse.DimensionValueId)))
        {
            throw ReceiptErrors.WarehouseInvalid();
        }
    }

    /// <summary>Depozitul ales pe document e al firmei curente (R115); tabela e a Stocurilor, deci se verifică prin contractul lor.</summary>
    public static async Task EnsureDepotAsync(IWarehouseLookup warehouses, int companyId, int? depotId, CancellationToken ct)
    {
        if (depotId is { } id && (await warehouses.GetDepotAsync(id, ct).ConfigureAwait(false))?.CompanyId != companyId)
        {
            throw ReceiptErrors.Reference("Depozitul nu există în firmă.");
        }
    }

    /// <summary>
    /// Gestiunile propuse pe un document fără mișcare de stoc (referat, cerere de ofertă, condițiile furnizorului) sunt ale firmei curente (R115). Starea lor nu se cere:
    /// o ciornă se salvează și după ce gestiunea a fost dezactivată.
    /// </summary>
    public static async Task EnsureOfCompanyAsync(IWarehouseLookup warehouses, int companyId, IEnumerable<int?> warehouseIds, CancellationToken ct)
    {
        foreach (var id in warehouseIds.OfType<int>().Distinct())
        {
            if ((await warehouses.GetAsync(id, ct).ConfigureAwait(false))?.CompanyId != companyId)
            {
                throw ReceiptErrors.Reference("Gestiunea aleasă nu există în firmă.");
            }
        }
    }
}

/// <summary>O linie rezolvată a NIR-ului, înainte de calculul valorilor: tot ce vine din sursă, din comandă sau din utilizator.</summary>
public sealed record ReceiptLineDraft(long? Id, int ItemVariantId, int UomId, decimal UomFactor, decimal? DocQty, decimal? ExpectedQty, decimal CountedQty, decimal RefusedQty,
    decimal UnitPrice, decimal DiscountPct, int VatRateId, decimal VatPercent, int? CostCenterId, int? ProjectId, bool CloseSourceRemainder, string? OverToleranceReason, string? Notes,
    IReadOnlyList<ReceiptTrackingInput> Tracking, byte NonStockAssetKind = 0, InvoicedValue? Invoiced = null);

/// <summary>
/// Valoarea fără TVA a liniei de factură, în moneda ei și în lei. NIR-ul facturii cu recepție o ia întocmai, odată cu cantitatea: recalculată din preț, diferența ar rămâne
/// pe 408 (A5 4.3).
/// </summary>
public sealed record InvoicedValue(decimal NetAmount, decimal NetAmountRon);

/// <summary>Antetul NIR-ului de calculat (fără valori): sursa lui (Id și tranzacție) și datele documentului furnizorului.</summary>
public sealed record ReceiptHeaderDraft(long? Id, int? TransactionTypeId, int PartnerId, int? DepotId, int WarehouseId, DateOnly ReceiptDate, string CurrencyCode,
    SupplierDocKind DocKind, string? SupplierDocNo, DateOnly? SupplierDocDate, string? Notes, byte[]? RowVersion);

/// <summary>
/// Calculează NIR-ul de salvat (A4 3.2–3.3, SP-13): cantitatea acceptată = numărată − refuzată, valorile rotunjite prin IPrecisionService, valoarea în lei la cursul zilei
/// recepției (decizia 10), costul de intrare în lei pe UM de bază, la precizia de stocare (valoarea intrării e cea a liniei), și rândurile de urmărire. Linia facturii cu
/// recepție are cantitatea și valoarea facturii, fără altă rotunjire.
/// </summary>
public sealed class GoodsReceiptBuilder(IPrecisionService precision, IExchangeRateProvider rates, ICurrentContext context)
{
    /// <summary>Cursul BNR al zilei recepției; lipsa lui blochează NIR-ul în valută (A4 3.2, 53313).</summary>
    public async Task<(decimal Rate, DateOnly? RateDate)> RateAsync(string currency, DateOnly date, CancellationToken ct)
    {
        if (string.Equals(currency, "RON", StringComparison.Ordinal))
        {
            return (1m, null);
        }

        try
        {
            var rate = await rates.GetRateAsync(currency, date, ct).ConfigureAwait(false);
            return (rate.PerUnit, rate.RateDate);
        }
        catch (ErpException)
        {
            throw new ErpException(ErpErrorKind.Conflict, PurchaseReceiptErrorCodes.ReceiptExchangeRateMissing,
                $"Nu există curs BNR pentru {currency} la data recepției {date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)}.");
        }
    }

    /// <summary>Cantitatea acceptată (numărată − refuzată) și valoarea ei fără TVA, cu reducerea; aceleași la salvare și în estimarea din formular.</summary>
    private (decimal Accepted, decimal Net) LineAmounts(decimal counted, decimal refused, decimal unitPrice, decimal discountPct, PrecisionInfo info)
    {
        var accepted = precision.RoundQuantity(counted - refused, info);
        return (accepted, precision.RoundAmount(accepted * unitPrice * ((100m - discountPct) / 100m), info));
    }

    public async Task<IReadOnlyList<ReceiptLineAmounts>> PreviewAsync(IReadOnlyList<ReceiptAmountLine> lines, CancellationToken ct)
    {
        var info = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        return [.. lines.Select(l => LineAmounts(l.CountedQty, Math.Min(l.RefusedQty, l.CountedQty), l.UnitPrice, l.DiscountPct, info))
            .Select(x => new ReceiptLineAmounts(x.Accepted, x.Net))];
    }

    public async Task<ReceiptSave> BuildAsync(ReceiptHeaderDraft header, decimal rate, DateOnly? rateDate, IReadOnlyList<ReceiptLineDraft> lines, CancellationToken ct)
    {
        var info = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        var saved = new List<ReceiptLineSave>();
        decimal net = 0m, netRon = 0m, vatRon = 0m;
        var number = 0;
        foreach (var line in lines)
        {
            number++;
            var invoiced = line.Invoiced;
            var (accepted, lineNet) = invoiced is null ? LineAmounts(line.CountedQty, line.RefusedQty, line.UnitPrice, line.DiscountPct, info)
                : (line.CountedQty, invoiced.NetAmount);
            var factor = (100m - line.DiscountPct) / 100m;
            var lineNetRon = invoiced?.NetAmountRon ?? (header.CurrencyCode == "RON" ? lineNet : precision.RoundAmount(lineNet * rate, info));
            var lineVat = precision.RoundAmount(lineNetRon * line.VatPercent / 100m, info);
            var unitCost = PrecisionRounding.Stored(line.UnitPrice * factor * rate / line.UomFactor);
            var tracking = accepted <= 0m
                ? []
                : line.Tracking.Select((t, i) => new ReceiptTrackingSave(t.Seq ?? (short)(i + 1),
                    invoiced is null ? precision.RoundQuantity(t.Qty, info) : t.Qty, t.LotCode, t.ProductionDate, t.ExpiryDate,
                    t.SerialNo, t.Gs1Raw)).ToList();
            saved.Add(new ReceiptLineSave(line.Id, number, line.ItemVariantId, line.UomId, line.UomFactor, line.DocQty, line.ExpectedQty, line.CountedQty, accepted, line.RefusedQty,
                line.UnitPrice, line.DiscountPct, line.VatRateId, lineNet, lineNetRon, lineVat, unitCost, line.CostCenterId, line.ProjectId, line.CloseSourceRemainder,
                line.OverToleranceReason, line.Notes, tracking, line.NonStockAssetKind));
            net += lineNet;
            netRon += lineNetRon;
            vatRon += lineVat;
        }

        return new ReceiptSave(header.Id, header.TransactionTypeId, header.PartnerId, header.DepotId, header.WarehouseId, header.ReceiptDate, header.CurrencyCode, rate, rateDate,
            (byte)header.DocKind, header.SupplierDocNo, header.SupplierDocDate, header.Notes, net, netRon, vatRon, saved, header.RowVersion);
    }
}

/// <summary>
/// Legăturile RECEIVE în ciornă ale unui NIR generat din surse (A4 4.2 pasul 3): se refac din sursele liniilor și din cantitățile acceptate la fiecare salvare. Peste
/// disponibil plus toleranța tranzacției doar cine are Purch.Receipt.AcceptOverTolerance acceptă, cu motiv pe linie (decizia 6, 53303).
/// </summary>
public sealed class ReceiptLinker(IGoodsReceiptStore store, IDocumentLinkService links, ITransactionTypeService transactions, ITransactionBehaviorCatalog behaviors,
    ICurrentContext context)
{
    private static readonly string Module = PurchaseDocumentTypes.Module;

    public async Task<TransactionTypeDto> TransactionAsync(int transactionTypeId, CancellationToken ct) =>
        await transactions.GetAsync(transactionTypeId, ct).ConfigureAwait(false);

    /// <summary>Refă legăturile în ciornă ale NIR-ului; intoarce documentele sursă atinse (comenzi și avize), pentru reluarea stării lor.</summary>
    public async Task<IReadOnlyList<(string DocumentType, long DocumentId)>> SyncDraftAsync(GoodsReceiptDetail receipt, TransactionTypeDto transaction, CancellationToken ct)
    {
        var companyId = context.CompanyId;
        var sources = await store.GetSourcesAsync(companyId, receipt.Header.Id, ct).ConfigureAwait(false);
        var touched = sources.Select(s => (s.SourceDocumentType, s.SourceDocumentId)).Distinct().ToList();
        var group = transaction.ConsumptionGroup ?? PurchaseConsumptionGroups.Receive;
        var lines = receipt.Lines.ToDictionary(l => l.Id);
        var requests = sources.Where(s => lines[s.DestLineId].AcceptedQtyBase > 0m)
            .Select(s => new LinkRequest(new SourceLineKey(Module, s.SourceDocumentType, s.SourceDocumentId, s.SourceLineId, group), s.DestLineId,
                lines[s.DestLineId].AcceptedQtyBase, null, null)).ToList();
        var dest = new DocumentRef(Module, PurchaseDocumentTypes.GoodsReceipt, receipt.Header.Id);
        if (requests.Count == 0)
        {
            await links.DeactivateAsync(dest, ct).ConfigureAwait(false);
            return touched;
        }

        var allowOver = false;
        if (transaction.LimitsConsumption)
        {
            var tolerance = behaviors.Find(transaction.Behavior) is { ForbidsTolerance: true } ? 0m : transaction.OverTolerancePct;
            var available = (await links.GetAvailableAsync([.. requests.Select(r => r.Source)], ct).ConfigureAwait(false))
                .ToDictionary(a => (a.Line.DocumentType, a.Line.DocumentId, a.Line.LineId));
            var overLines = new HashSet<long>();
            foreach (var request in requests)
            {
                var a = available[(request.Source.DocumentType, request.Source.DocumentId, request.Source.LineId)];
                var own = sources.Where(s => s.DestLineId == request.DestLineId && s.SourceDocumentType == request.Source.DocumentType && s.SourceLineId == request.Source.LineId)
                    .Sum(s => s.DraftQty);
                if (GoodsReceiptRules.Ceiling(true, a.Total, a.Available, own, tolerance) is { } ceiling && request.Qty > ceiling)
                {
                    overLines.Add(request.DestLineId!.Value);
                }
            }

            if (overLines.Count > 0)
            {
                // Doar cine are dreptul acceptă peste toleranță, cu motiv pe fiecare linie în cauză (decizia 6); ceilalți primesc 53303.
                if (!context.HasPermission(PurchasingPermissions.ReceiptAcceptOverTolerance))
                {
                    throw ReceiptErrors.OverTolerance("Cantitatea acceptată depășește restul sursei plus toleranța tranzacției; acceptarea cere dreptul Purch.Receipt.AcceptOverTolerance.");
                }

                if (overLines.Any(id => string.IsNullOrWhiteSpace(lines[id].OverToleranceReason)))
                {
                    throw ReceiptErrors.OverTolerance("Indicați motivul acceptării peste toleranță pe linia în cauză.");
                }

                allowOver = true;
            }
        }

        await links.ConsumeAsync(context.CompanyId, dest, transaction.Id, requests, LinkState.Draft, ct, allowOver).ConfigureAwait(false);
        return touched;
    }
}
