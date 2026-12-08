using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Application.Settings;

namespace Erp.Purchasing.Infrastructure.Settings;

/// <summary>Marcajul de achizitie al articolului prin purch.usp_ItemPurchaseSettings_* (A5 regula 3, A6 4.3).</summary>
public sealed class ItemPurchaseSettingsStore(IDbSession session) : IItemPurchaseSettingsStore
{
    public async Task<ItemPurchaseSettingsDto?> GetAsync(int itemId, CancellationToken ct)
    {
        var row = await session.Connection.QuerySingleOrDefaultAsync<Row>(new CommandDefinition("purch.usp_ItemPurchaseSettings_Get", new { ItemId = itemId },
            session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
        return row is null ? null : new ItemPurchaseSettingsDto(row.ItemId, row.IsStockable, (InvoiceLineKind?)row.InvoiceLineKind, row.RowVersion);
    }

    public Task SaveAsync(SaveItemPurchaseSettings settings, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(new CommandDefinition("purch.usp_ItemPurchaseSettings_Save", new
        {
            settings.ItemId, InvoiceLineKind = (byte?)settings.InvoiceLineKind, settings.RowVersion, UserId = userId,
        }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct));

    private sealed record Row(int ItemId, bool IsStockable, byte? InvoiceLineKind, byte[]? RowVersion);
}
