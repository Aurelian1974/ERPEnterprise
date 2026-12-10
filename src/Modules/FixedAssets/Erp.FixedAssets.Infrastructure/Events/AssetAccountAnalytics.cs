using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;

namespace Erp.FixedAssets.Infrastructure.Events;

/// <summary>
/// Analiticul de loc si gestiune al fiselor (02.15 M4 3.1, pasul M4.1b): la contarea unui eveniment, componentele cu fisa si fara analitic
/// primesc analiticul fisei la data contarii (fa.usp_AssetAccountAnalytic_List). Componentele care il au deja (bonul de miscare, amortizarea)
/// raman neschimbate; un analitic gol inseamna „contul grupei”.
/// </summary>
public sealed class AssetAccountAnalytics(IDbSession session)
{
    public async Task<AccountingPayload> ApplyAsync(int companyId, AccountingPayload payload, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(payload);
        var assets = payload.Components.Where(c => c.AccountAnalytic is null && c.AssetId is not null).Select(c => c.AssetId!.Value).Distinct().ToList();
        if (assets.Count == 0)
        {
            return payload;
        }

        var table = new DataTable();
        table.Columns.Add("Id", typeof(long));
        foreach (var id in assets)
        {
            table.Rows.Add(id);
        }

        var rows = await session.Connection.QueryAsync<Row>(new CommandDefinition("fa.usp_AssetAccountAnalytic_List",
            new { CompanyId = companyId, Date = payload.AccountingDate.ToDateTime(TimeOnly.MinValue), Assets = table.AsTableValuedParameter("fa.AssetIdList") },
            session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
        var analytics = rows.ToDictionary(r => r.AssetId, r => r.AccountAnalytic);
        if (analytics.Count == 0)
        {
            return payload;
        }

        return payload with
        {
            Components = [.. payload.Components.Select(c => c.AccountAnalytic is null && c.AssetId is { } id && analytics.TryGetValue(id, out var analytic)
                ? c with { AccountAnalytic = analytic }
                : c)],
        };
    }

    private sealed record Row(long AssetId, string AccountAnalytic);
}
