using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.Finance.Application.Settlement;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Domain.Settlement;

namespace Erp.Finance.Infrastructure.Settlement;

/// <summary>Importul soldurilor initiale prin fin.usp_OpeningBalance_* (NET-06), in tranzactia pipeline-ului.</summary>
public sealed class OpeningBalanceStore(IDbSession session) : IOpeningBalanceStore
{
    public async Task<(IReadOnlyDictionary<int, OpeningLookupRow> Rows, IReadOnlySet<string> Currencies)> LookupAsync(int companyId,
        IReadOnlyList<(string Partner, OpeningItemRow Item)> rows, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(rows.Select(r => new
        {
            row = r.Item.RowNumber, partner = r.Partner, role = (byte)r.Item.Role, key = r.Item.LineKey, date = r.Item.DocumentDate, currency = r.Item.CurrencyCode,
            amount = r.Item.Amount,
        }));
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("fin.usp_OpeningBalance_Lookup", new { CompanyId = companyId, Keys = json }, ct, commandTimeout: 300)).ConfigureAwait(false);
        var found = (await grid.ReadAsync<OpeningLookupRow>().ConfigureAwait(false)).ToDictionary(r => r.RowNumber);
        var currencies = (await grid.ReadAsync<string>().ConfigureAwait(false)).Select(c => c.Trim()).ToHashSet(StringComparer.Ordinal);
        return (found, currencies);
    }

    public async Task<int> ImportAsync(int companyId, IReadOnlyList<OpeningItemRow> rows, int userId, CancellationToken ct)
    {
        using var table = Tvp.Create(
            ("RowNumber", typeof(int)), ("PartnerId", typeof(int)), ("Role", typeof(byte)), ("Kind", typeof(byte)), ("LineKey", typeof(string)),
            ("DocumentNo", typeof(string)), ("DocumentDate", typeof(DateTime)), ("DueDate", typeof(DateTime)), ("CurrencyCode", typeof(string)),
            ("ExchangeRate", typeof(decimal)), ("Amount", typeof(decimal)), ("AmountRon", typeof(decimal)), ("VatAmountRon", typeof(decimal)),
            ("IsVatOnCollection", typeof(bool)), ("GlAccountCode", typeof(string)));

        foreach (var r in rows)
        {
            var gl = r.Kind == OpenItemKind.OpeningBalance ? SettlementRules.InvoiceGlAccount(r.Role == PartnerRole.Customer) : null;
            table.AddRow(r.RowNumber, r.PartnerId, (byte)r.Role, (byte)r.Kind, r.LineKey, r.DocumentNo, r.DocumentDate,
                r.DueDate, r.CurrencyCode, r.ExchangeRate, r.Amount, r.AmountRon, r.VatAmountRon, r.IsVatOnCollection,
                gl);
        }

        return await session.Connection.ExecuteScalarAsync<int>(session.Proc("fin.usp_OpeningBalance_Import",
            new { CompanyId = companyId, Rows = table.AsTableValuedParameter("fin.OpeningItemList"), UserId = userId }, ct, commandTimeout: 300)).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<OpeningCompareRow>> CompareAsync(int companyId, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<(byte Role, DateOnly? StartDate, decimal? BalanceRon, decimal ExistingRon)>(session.Proc(
            "fin.usp_OpeningBalance_Compare", new { CompanyId = companyId }, ct))
            .ConfigureAwait(false)).Select(r => new OpeningCompareRow((PartnerRole)r.Role, r.StartDate, r.BalanceRon,
            r.ExistingRon))];
}
