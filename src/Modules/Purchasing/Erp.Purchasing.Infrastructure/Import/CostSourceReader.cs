using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.Purchasing.Application.Import;

namespace Erp.Purchasing.Infrastructure.Import;

/// <summary>Documentele de ales pentru costurile de import, prin purch.usp_CostSource_* (02.04 A6 4.4, 4.5).</summary>
public sealed class CostSourceReader(IDbSession session) : ICostSourceReader
{
    public async Task<CostSourcePage<CostSourceInvoice>> InvoicesAsync(int companyId, CostSourceSearch search, CancellationToken ct)
    {
        var rows = (await session.Connection.QueryAsync<InvoiceRow>(session.Proc("purch.usp_CostSource_Invoices", Page(companyId, search), ct)).ConfigureAwait(false)).ToList();
        return new(rows.Count == 0 ? 0 : rows[0].Total,
            [.. rows.Select(r => new CostSourceInvoice(r.Id, r.Number, r.SupplierDocNo, r.PartnerName, r.DocumentDate))]);
    }

    public async Task<CostSourcePage<CostSourceDeclaration>> DeclarationsAsync(int companyId, CostSourceSearch search, CancellationToken ct)
    {
        var rows = (await session.Connection.QueryAsync<DeclarationRow>(session.Proc("purch.usp_CostSource_Declarations", Page(companyId, search), ct))
            .ConfigureAwait(false)).ToList();
        return new(rows.Count == 0 ? 0 : rows[0].Total,
            [.. rows.Select(r => new CostSourceDeclaration(r.Id, r.Number, r.Mrn, r.PartnerName, r.DeclarationDate))]);
    }

    public async Task<IReadOnlyList<int>> ReceiptWarehousesAsync(int companyId, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<int>(session.Proc("purch.usp_CostSource_Warehouses", new { CompanyId = companyId }, ct)).ConfigureAwait(false)];

    public async Task<CostSourcePage<CostSourceReceipt>> ReceiptsAsync(int companyId, IReadOnlyCollection<int> warehouseIds, CostSourceSearch search, CancellationToken ct)
    {
        var parameters = Page(companyId, search);
        parameters.Add("WarehouseIds", Tvp.Ids(warehouseIds, "core.IdList"));
        var rows = (await session.Connection.QueryAsync<ReceiptRow>(session.Proc("purch.usp_CostSource_Receipts", parameters, ct)).ConfigureAwait(false)).ToList();
        return new(rows.Count == 0 ? 0 : rows[0].Total,
            [.. rows.Select(r => new CostSourceReceipt(r.Id, r.Number, r.PartnerName, r.ReceiptDate, r.SupplierDocNo, r.NetAmountRon))]);
    }

    public async Task<IReadOnlyList<CostInvoiceLineData>> InvoiceLinesAsync(int companyId, long invoiceId, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<LineRow>(session.Proc("purch.usp_CostSource_InvoiceLines", new { CompanyId = companyId, InvoiceId = invoiceId }, ct))
            .ConfigureAwait(false)).Select(r => new CostInvoiceLineData(new CostInvoiceLine(r.Id, r.LineNumber, r.VariantName, r.NetAmountRon,
                (CostLineConsumerKind?)r.ConsumerKind, r.ConsumerId, r.ConsumerNumber, r.ConsumerDate), r.ConsumerWarehouseId))];

    private static DynamicParameters Page(int companyId, CostSourceSearch search) =>
        new(new { CompanyId = companyId, Search = search.Text, search.Skip, search.Take });

    private sealed record InvoiceRow(long Id, string? Number, string SupplierDocNo, string PartnerName, DateOnly DocumentDate, int Total);

    private sealed record DeclarationRow(long Id, string? Number, string Mrn, string PartnerName, DateOnly DeclarationDate, int Total);

    private sealed record ReceiptRow(long Id, string? Number, string PartnerName, DateOnly ReceiptDate, string? SupplierDocNo, decimal NetAmountRon, int Total);

    private sealed record LineRow(long Id, short LineNumber, string VariantName, decimal NetAmountRon, byte? ConsumerKind, long? ConsumerId, string? ConsumerNumber,
        DateOnly? ConsumerDate, int? ConsumerWarehouseId);
}
