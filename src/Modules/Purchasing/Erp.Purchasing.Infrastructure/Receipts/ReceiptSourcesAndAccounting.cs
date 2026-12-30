using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.Finance.Contracts.Periods;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Infrastructure.Receipts;

/// <summary>
/// Avizul furnizorului ca document sursa pentru legaturi (02.04, A4 6; Nucleu 3.6.2): NIR-ul il consuma pe linie (QtyBase, grupul RECEIVE), iar Nucleul citeste liniile prin
/// aceasta implementare, doar pentru firma ceruta.
/// </summary>
public sealed class DeliveryNoteLinkSource(IDbSession session) : ILinkableDocumentSource
{
    public string Module => PurchaseDocumentTypes.Module;

    public string DocumentType => PurchaseDocumentTypes.SupplierDeliveryNote;

    public async Task<IReadOnlyList<SourceDocumentRow>> FindAvailableAsync(SourceQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        var rows = await session.Connection.QueryAsync<FindRow>(session.Proc("purch.usp_DeliveryNote_Source", new
        {
            CompanyId = query.CompanyId, Mode = (byte)1, Statuses = Tvp.Ids(query.Statuses.Select(s => (int)s), "core.IdList"), query.PartnerId, query.WarehouseId,
        }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new SourceDocumentRow(r.DocumentId, r.Number, r.DocDate, r.Status, r.PartnerId, r.PartnerName, r.CurrencyCode?.Trim()))];
    }

    public async Task<IReadOnlyList<SourceLineRow>> GetLinesAsync(int companyId, IReadOnlyCollection<long> documentIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(documentIds);
        var rows = await session.Connection.QueryAsync<LineRow>(session.Proc("purch.usp_DeliveryNote_Source", new { CompanyId = companyId, Mode = (byte)2, Ids = Tvp.Ids(documentIds, "core.BigIdList") }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new SourceLineRow(r.DocumentId, r.LineId, r.DocumentStatus, r.Qty, null, null, r.Label, r.Unit))];
    }

    private sealed record FindRow(long DocumentId, string Number, DateOnly DocDate, byte Status, int PartnerId, string PartnerName, string? CurrencyCode);

    private sealed record LineRow(long DocumentId, long LineId, byte DocumentStatus, decimal Qty, string Label, string Unit);
}

/// <summary>NIR-ul ca document sursa pentru legaturi (02.04, A4 6): factura (A5), returul (A4.3) si costurile de achizitie (A6) il consuma pe linie, in cantitate acceptata de baza.</summary>
public sealed class GoodsReceiptLinkSource(IDbSession session) : ILinkableDocumentSource
{
    public string Module => PurchaseDocumentTypes.Module;

    public string DocumentType => PurchaseDocumentTypes.GoodsReceipt;

    public async Task<IReadOnlyList<SourceDocumentRow>> FindAvailableAsync(SourceQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        var rows = await session.Connection.QueryAsync<FindRow>(session.Proc("purch.usp_GoodsReceipt_Source", new
        {
            CompanyId = query.CompanyId, Mode = (byte)1, Statuses = Tvp.Ids(query.Statuses.Select(s => (int)s), "core.IdList"), query.PartnerId, query.WarehouseId, query.CurrencyCode,
        }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new SourceDocumentRow(r.DocumentId, r.Number, r.DocDate, r.Status, r.PartnerId, r.PartnerName, r.CurrencyCode.Trim()))];
    }

    public async Task<IReadOnlyList<SourceLineRow>> GetLinesAsync(int companyId, IReadOnlyCollection<long> documentIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(documentIds);
        var rows = await session.Connection.QueryAsync<LineRow>(session.Proc("purch.usp_GoodsReceipt_Source", new { CompanyId = companyId, Mode = (byte)2, Ids = Tvp.Ids(documentIds, "core.BigIdList") }, ct)).ConfigureAwait(false);
        // Marfa facturata inaintea receptiei (NIR-ul facut din factura) nu se mai factureaza o data; dupa nota „se refactureaza” sau stornarea facturii, da (R218).
        return [.. rows.Select(r => new SourceLineRow(r.DocumentId, r.LineId, r.DocumentStatus, r.Qty, null, null, r.Label, r.Unit)
        {
            GroupQty = r.InvoicedBefore == 0m ? null : new Dictionary<string, decimal>(StringComparer.Ordinal)
            {
                [PurchaseConsumptionGroups.Invoice] = Math.Max(0m, r.Qty - r.InvoicedBefore),
            },
        })];
    }

    private sealed record FindRow(long DocumentId, string Number, DateOnly DocDate, byte Status, int PartnerId, string PartnerName, string CurrencyCode);

    private sealed record LineRow(long DocumentId, long LineId, byte DocumentStatus, decimal Qty, string Label, string Unit, decimal InvoicedBefore);
}

/// <summary>Cate avize au fost create cu o tranzactie: o tranzactie folosita nu-si schimba comportamentul (Nucleu 3.6.1, 50047).</summary>
public sealed class DeliveryNoteUsageProbe(IDbSession session) : ITransactionUsageProbe
{
    public Task<int> CountDocumentsAsync(int transactionTypeId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(session.Proc("purch.usp_DeliveryNote_Source", new { CompanyId = 0, Mode = (byte)3, TransactionTypeId = transactionTypeId }, ct));
}

/// <summary>Cate NIR-uri au fost create cu o tranzactie (Nucleu 3.6.1, 50047).</summary>
public sealed class GoodsReceiptUsageProbe(IDbSession session) : ITransactionUsageProbe
{
    public Task<int> CountDocumentsAsync(int transactionTypeId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(session.Proc("purch.usp_GoodsReceipt_Source", new { CompanyId = 0, Mode = (byte)3, TransactionTypeId = transactionTypeId }, ct));
}

/// <summary>Citirea NIR-urilor de catre A5 si A6 (A4 6): rezumatul si liniile pentru factura.</summary>
public sealed class GoodsReceiptReader(IGoodsReceiptStore store, ICurrentContext context) : IGoodsReceiptReader
{
    public async Task<GoodsReceiptSummaryDto?> GetAsync(long receiptId, CancellationToken ct)
    {
        var detail = await store.GetAsync(context.CompanyId, receiptId, ct).ConfigureAwait(false);
        if (detail is null)
        {
            return null;
        }

        // Procentul facturat, ca in lista (purch.usp_GoodsReceipt_List): fara liniile stornate.
        var kept = detail.Lines.Where(l => !l.IsReversed).ToList();
        var accepted = kept.Sum(l => l.AcceptedQtyBase);
        var invoiced = kept.Sum(l => Math.Min(l.InvoicedBase, l.AcceptedQtyBase));
        return new GoodsReceiptSummaryDto(detail.Header.Id, detail.Header.Number, detail.Header.PartnerId, detail.Header.WarehouseId, detail.Header.ReceiptDate, detail.Header.Status,
            detail.Header.CurrencyCode, detail.Header.NetAmount, detail.Header.NetAmountRon, accepted == 0m ? 0m : invoiced * 100m / accepted, false);
    }

    public async Task<IReadOnlyList<GoodsReceiptLineForInvoiceDto>> GetLinesForInvoiceAsync(long receiptId, CancellationToken ct)
    {
        var detail = await store.GetAsync(context.CompanyId, receiptId, ct).ConfigureAwait(false);
        if (detail is null)
        {
            return [];
        }

        var tracking = detail.Tracking.ToLookup(t => t.LineId);
        var orderLines = detail.Sources.Where(s => s.SourceDocumentType == PurchaseDocumentTypes.PurchaseOrder).ToDictionary(s => s.LineId, s => s.SourceLineId);
        return [.. detail.Lines.Where(l => l.AcceptedQty > 0m).Select(l => new GoodsReceiptLineForInvoiceDto(l.Id, l.ItemVariantId, l.UomId, l.AcceptedQty, l.UnitPrice, l.DiscountPct,
            l.VatRateId, l.UnitCostRon, orderLines.TryGetValue(l.Id, out var orderLine) ? orderLine : null,
            [.. tracking[l.Id].Where(t => t.StockMovementId is not null).Select(t => t.StockMovementId!.Value)]))];
    }
}

/// <summary>
/// „Recepționat și nefacturat” (A4 4.7, 6): NIR-urile validate cu valoarea încă nefacturată, pe furnizor; și evidența operativă a contului 408 pentru concordanța C3 (rolul
/// SupplierInvoicesToReceive, zona 5). Soldul contabil al lui 408 e creditor (D − C negativ), deci evidența întoarce suma cu minus.
/// </summary>
public sealed class ReceivedNotInvoiced(IGoodsReceiptStore store) : IReceivedNotInvoiced, ISubledgerBalanceProvider
{
    public byte Area => 5;

    public string AreaName => "Recepții nefacturate (408)";

    public IReadOnlyList<string> LedgerRoles { get; } = ["SupplierInvoicesToReceive"];

    public Task<IReadOnlyList<ReceivedNotInvoicedRow>> GetAsync(int companyId, DateOnly asOf, CancellationToken ct) => store.GetReceivedNotInvoicedAsync(companyId, asOf, ct);

    public async Task<IReadOnlyList<SubledgerBalance>> GetBalancesAsync(int companyId, DateOnly asOf, CancellationToken ct)
    {
        var rows = await GetAsync(companyId, asOf, ct).ConfigureAwait(false);
        var total = rows.Sum(r => r.NetAmountRon + r.VatAmountRon);
        return total == 0m ? [] : [new SubledgerBalance(0, null, -total)];
    }
}

/// <summary>
/// Contarea NIR-ului validat (A4 4.7; C2 4.1): blocul Accounting al evenimentului ajunge la C2 prin IEventAccountingPort (modelul tipului de eveniment, idempotent pe EventId,
/// coada „De contat” la esec). Fără bloc nu se conteaza nimic.
/// </summary>
public sealed class PostReceiptEvents(IDbSession session, Erp.Finance.Contracts.Accounting.IEventAccountingPort accounting) : IIntegrationEventHandler<ReceptieNIRValidata>
{
    public Task HandleAsync(ReceptieNIRValidata evt, CancellationToken ct)
    {
        session.RequireTransaction();
        return evt.Accounting is null || evt.Accounting.Components.Count == 0 ? Task.CompletedTask : accounting.PostAsync(evt.EventId, nameof(ReceptieNIRValidata), evt.CompanyId, evt.Accounting, ct);
    }
}

/// <summary>
/// Contarea TVA-ului neexigibil al marfii redevenite nefacturate (A4 5.1; R218): „4428 = 408” la stornarea interna a facturii din care s-a facut NIR-ul, cu minus la
/// stornarea acelui NIR.
/// </summary>
public sealed class PostUninvoicedReceiptVatEvents(IDbSession session, Erp.Finance.Contracts.Accounting.IEventAccountingPort accounting)
    : IIntegrationEventHandler<TvaReceptieNefacturata>
{
    public Task HandleAsync(TvaReceptieNefacturata evt, CancellationToken ct)
    {
        session.RequireTransaction();
        return evt.Accounting is null || evt.Accounting.Components.Count == 0
            ? Task.CompletedTask
            : accounting.PostAsync(evt.EventId, nameof(TvaReceptieNefacturata), evt.CompanyId, evt.Accounting, ct);
    }
}

/// <summary>Contarea NIR-ului de stornare (A4 4.10): blocul Accounting cu semn opus ajunge la C2 cu modelul tipului de eveniment ReceptieNIRStornata.</summary>
public sealed class PostReceiptReversalEvents(IDbSession session, Erp.Finance.Contracts.Accounting.IEventAccountingPort accounting) : IIntegrationEventHandler<ReceptieNIRStornata>
{
    public Task HandleAsync(ReceptieNIRStornata evt, CancellationToken ct)
    {
        session.RequireTransaction();
        return evt.Accounting is null || evt.Accounting.Components.Count == 0 ? Task.CompletedTask : accounting.PostAsync(evt.EventId, nameof(ReceptieNIRStornata), evt.CompanyId, evt.Accounting, ct);
    }
}
