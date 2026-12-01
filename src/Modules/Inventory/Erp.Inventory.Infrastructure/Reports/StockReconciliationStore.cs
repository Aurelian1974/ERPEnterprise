using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Periods;
using Erp.Inventory.Application.Reports;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.Inventory.Infrastructure.Reports;

/// <summary>Concordanta stoc–contabilitate (02.05, S7 3.3), prin inv.usp_Reconciliation_*, inv.usp_ReconciliationLine_Explain.</summary>
public sealed class StockReconciliationStore(IDbSession session) : IStockReconciliationStore
{
    private static readonly InventorySqlErrors Errors = new();

    private static DateTime Date(DateOnly date) => date.ToDateTime(TimeOnly.MinValue);

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct, commandTimeout: 300);

    public async Task<IReadOnlyList<SubledgerBalance>> StockBalancesAsync(int companyId, DateOnly atDate, CancellationToken ct) =>
        (await session.Connection.QueryAsync<SubledgerBalance>(Command("inv.usp_StockSubledger_Balance", new { CompanyId = companyId, AsOf = Date(atDate) }, ct))
            .ConfigureAwait(false)).ToList();

    public async Task<IReadOnlyList<PendingStockEvents>> PendingEventsAsync(int companyId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<PendingStockEvents>(Command("inv.usp_Reconciliation_PendingEvents", new { CompanyId = companyId }, ct))
            .ConfigureAwait(false)).ToList();

    public Task<int> SaveAsync(int companyId, DateOnly atDate, byte runKind, IReadOnlyList<StockReconciliationLineInput> lines, int userId, CancellationToken ct)
    {
        var table = new DataTable();
        table.Columns.Add("WarehouseId", typeof(int));
        table.Columns.Add("Accounts", typeof(string));
        table.Columns.Add("StockValue", typeof(decimal));
        table.Columns.Add("LedgerValue", typeof(decimal));
        table.Columns.Add("Causes", typeof(string));
        foreach (var l in lines)
        {
            table.Rows.Add(l.WarehouseId, (object?)l.Accounts ?? DBNull.Value, l.StockValue, l.LedgerValue, (object?)l.Causes ?? DBNull.Value);
        }

        return session.Connection.QuerySingleAsync<int>(Command("inv.usp_Reconciliation_Save", new
        {
            CompanyId = companyId, AtDate = Date(atDate), RunKind = runKind, Lines = table.AsTableValuedParameter("inv.tt_ReconciliationLine"), UserId = userId,
        }, ct));
    }

    public async Task<(StockReconciliationRunHead? Head, IReadOnlyList<StockReconciliationLineRow> Lines)> GetAsync(int companyId, DateOnly? atDate, int? runId,
        CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("inv.usp_Reconciliation_Get", new
        {
            CompanyId = companyId, AtDate = atDate is { } d ? Date(d) : (DateTime?)null, RunId = runId,
        }, ct)).ConfigureAwait(false);
        var head = await grid.ReadSingleOrDefaultAsync<StockReconciliationRunHead>().ConfigureAwait(false);
        var lines = (await grid.ReadAsync<StockReconciliationLineRow>().ConfigureAwait(false)).ToList();
        return (head, lines);
    }

    public async Task<int> ExplainAsync(int companyId, long lineId, string reason, string? document, byte[] rowVersion, int userId, CancellationToken ct)
    {
        try
        {
            return await session.Connection.QuerySingleAsync<int>(Command("inv.usp_ReconciliationLine_Explain", new
            {
                CompanyId = companyId, Id = lineId, Reason = reason, Document = document, RowVersion = rowVersion, UserId = userId,
            }, ct)).ConfigureAwait(false);
        }
        catch (SqlException e) when (Errors.Errors.TryGetValue(e.Number, out var error))
        {
            throw new ErpException(error.Kind, error.Code, e.Message, e);
        }
    }

    public async Task<IReadOnlyDictionary<int, decimal>> ExplainedAsync(int companyId, DateOnly asOf, CancellationToken ct) =>
        (await session.Connection.QueryAsync<(int KeyId, decimal Difference)>(Command("inv.usp_Reconciliation_Explained",
            new { CompanyId = companyId, AsOf = Date(asOf) }, ct)).ConfigureAwait(false)).ToDictionary(r => r.KeyId, r => r.Difference);
}

/// <summary>
/// Portul de citire al stocului pentru Raportare si C3 (S7 6): soldurile pe gestiune si cont si concordanta la o data, calculata fara a o salva.
/// </summary>
public sealed class StockReportQuery(IStockReconciliationStore store, ISubledgerLedgerQuery ledger) : IStockReportQuery
{
    public async Task<IReadOnlyList<StockAccountBalanceDto>> GetAccountBalancesAsync(int companyId, DateOnly atDate, CancellationToken ct)
    {
        var accounts = (await ledger.GetBalancesAsync(companyId, atDate, ["StockAccount"], ct).ConfigureAwait(false)).ToLookup(a => a.KeyId);
        return (await store.StockBalancesAsync(companyId, atDate, ct).ConfigureAwait(false))
            .Select(b => new StockAccountBalanceDto(b.KeyId, accounts[b.KeyId].Select(a => a.AccountCode).FirstOrDefault() ?? string.Empty, 0, b.Amount, null))
            .ToList();
    }

    public async Task<StockReconciliationResult> ReconcileAsync(int companyId, DateOnly atDate, CancellationToken ct)
    {
        var stock = (await store.StockBalancesAsync(companyId, atDate, ct).ConfigureAwait(false)).ToDictionary(b => b.KeyId, b => b.Amount);
        var accounts = (await ledger.GetBalancesAsync(companyId, atDate, StockReconciliationService.LedgerRoles, ct).ConfigureAwait(false)).ToLookup(a => a.KeyId);
        var explained = await store.ExplainedAsync(companyId, atDate, ct).ConfigureAwait(false);
        var lines = stock.Keys.Union(accounts.Select(g => g.Key)).Where(k => k != 0).Order().Select(k =>
        {
            var s = stock.GetValueOrDefault(k);
            var l = accounts[k].Sum(a => a.Amount);
            return new StockReconciliationResultLine(k, string.Join(", ", accounts[k].Select(a => a.AccountCode).Distinct()), s, l, l - s, [],
                explained.TryGetValue(k, out var d) && d == l - s);
        }).ToList();
        return new StockReconciliationResult(atDate, lines.All(l => l.Difference == 0 || l.IsExplained), lines);
    }
}

/// <summary>
/// Jobul zilnic al concordantei (S7 3.3): ruleaza orar (minutul 20, ora Romaniei) si calculeaza concordanta pentru firmele a caror ora
/// (StockSettings.ReconciliationTime) este ora curenta, in contextul de sistem, in tranzactia proprie (RunKind 1).
/// </summary>
public sealed class StockReconciliationJob(IServiceScopeFactory scopes, TimeProvider time, ILogger<StockReconciliationJob> log)
{
    public const string JobId = "inv-stock-reconciliation";

    public const string Schedule = "20 * * * *";

    private static readonly TimeZoneInfo Romania = TimeZoneInfo.FindSystemTimeZoneById("Europe/Bucharest");

    public async Task<int> RunAsync(CancellationToken ct)
    {
        var now = TimeZoneInfo.ConvertTime(time.GetUtcNow(), Romania);
        IReadOnlyList<int> companies;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var session = scope.ServiceProvider.GetRequiredService<IDbSession>();
            companies = (await session.Connection.QueryAsync<int>(new CommandDefinition(
                "SELECT CompanyId FROM inv.StockSettings WHERE DATEPART(HOUR, ReconciliationTime) = @Hour", new { Hour = now.Hour },
                session.Transaction, cancellationToken: ct)).ConfigureAwait(false)).ToList();
        }

        foreach (var company in companies)
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ISystemContextScope>().Enter(company);
            var result = await scope.ServiceProvider.GetRequiredService<MediatR.ISender>()
                .Send(new RunStockReconciliation(DateOnly.FromDateTime(now.DateTime), 1), ct).ConfigureAwait(false);
            if (!result.IsBalanced)
            {
                log.LogWarning("Concordanța stoc–contabilitate a firmei {CompanyId} are diferențe la {AtDate}.", company, result.AtDate);
            }
        }

        return companies.Count;
    }
}
