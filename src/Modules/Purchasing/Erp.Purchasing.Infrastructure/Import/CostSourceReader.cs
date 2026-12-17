using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Purchasing.Application.Import;

namespace Erp.Purchasing.Infrastructure.Import;

/// <summary>Documentele de ales pentru costurile de import, prin purch.usp_CostSource_* (02.04 A6 4.4, 4.5).</summary>
public sealed class CostSourceReader(IDbSession session) : ICostSourceReader
{
    public async Task<CostSourcePage<CostSourceInvoice>> InvoicesAsync(int companyId, CostSourceSearch search, CancellationToken ct)
    {
        var rows = (await session.Connection.QueryAsync<InvoiceRow>(Command("purch.usp_CostSource_Invoices", Page(companyId, search), ct)).ConfigureAwait(false)).ToList();
        return new(rows.Count == 0 ? 0 : rows[0].Total,
            [.. rows.Select(r => new CostSourceInvoice(r.Id, r.Number, r.SupplierDocNo, r.PartnerName, DateOnly.FromDateTime(r.DocumentDate)))]);
    }

    public async Task<CostSourcePage<CostSourceDeclaration>> DeclarationsAsync(int companyId, CostSourceSearch search, CancellationToken ct)
    {
        var rows = (await session.Connection.QueryAsync<DeclarationRow>(Command("purch.usp_CostSource_Declarations", Page(companyId, search), ct))
            .ConfigureAwait(false)).ToList();
        return new(rows.Count == 0 ? 0 : rows[0].Total,
            [.. rows.Select(r => new CostSourceDeclaration(r.Id, r.Number, r.Mrn, r.PartnerName, DateOnly.FromDateTime(r.DeclarationDate)))]);
    }

    public async Task<IReadOnlyList<int>> ReceiptWarehousesAsync(int companyId, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<int>(Command("purch.usp_CostSource_Warehouses", new { CompanyId = companyId }, ct)).ConfigureAwait(false)];

    public async Task<CostSourcePage<CostSourceReceipt>> ReceiptsAsync(int companyId, IReadOnlyCollection<int> warehouseIds, CostSourceSearch search, CancellationToken ct)
    {
        using var table = new DataTable();
        table.Columns.Add("Id", typeof(int));
        foreach (var id in warehouseIds)
        {
            table.Rows.Add(id);
        }

        var parameters = Page(companyId, search);
        parameters.Add("WarehouseIds", table.AsTableValuedParameter("core.IdList"));
        var rows = (await session.Connection.QueryAsync<ReceiptRow>(Command("purch.usp_CostSource_Receipts", parameters, ct)).ConfigureAwait(false)).ToList();
        return new(rows.Count == 0 ? 0 : rows[0].Total,
            [.. rows.Select(r => new CostSourceReceipt(r.Id, r.Number, r.PartnerName, DateOnly.FromDateTime(r.ReceiptDate), r.SupplierDocNo, r.NetAmountRon))]);
    }

    private static DynamicParameters Page(int companyId, CostSourceSearch search) =>
        new(new { CompanyId = companyId, Search = search.Text, search.Skip, search.Take });

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record InvoiceRow(long Id, string? Number, string SupplierDocNo, string PartnerName, DateTime DocumentDate, int Total);

    private sealed record DeclarationRow(long Id, string? Number, string Mrn, string PartnerName, DateTime DeclarationDate, int Total);

    private sealed record ReceiptRow(long Id, string? Number, string PartnerName, DateTime ReceiptDate, string? SupplierDocNo, decimal NetAmountRon, int Total);
}
