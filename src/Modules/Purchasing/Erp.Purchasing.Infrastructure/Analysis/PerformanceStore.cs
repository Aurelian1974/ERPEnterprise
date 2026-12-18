using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Periods;
using Erp.Purchasing.Application.Analysis;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Infrastructure.Analysis;

/// <summary>Instantaneele lunare, scorurile si propunerile de termen (purch.usp_SupplierPerformance_*, usp_LeadTimeProposal_*), 02.04 A7.2.</summary>
public sealed class SupplierPerformanceStore(IDbSession session) : ISupplierPerformanceStore
{
    private static DateTime At(DateOnly d) => d.ToDateTime(TimeOnly.MinValue);

    public async Task<IReadOnlyList<int>> BuildAsync(int companyId, DateOnly month, DateOnly today, bool force, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<int>(Command("purch.usp_SupplierPerformance_Build", new
        {
            CompanyId = companyId, Month = At(month), Today = At(today), Force = force,
        }, ct, 300)).ConfigureAwait(false)];

    public async Task<IReadOnlyList<PerformanceMonthRow>> GetMonthsAsync(int companyId, DateOnly from, DateOnly to, IReadOnlyList<int>? partnerIds, int? buyerId,
        CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<MonthRow>(Command("purch.usp_SupplierPerformance_Months", new
            {
                CompanyId = companyId, From = At(from), To = At(to), PartnerIds = partnerIds is null ? null : JsonSerializer.Serialize(partnerIds), BuyerId = buyerId,
            }, ct)).ConfigureAwait(false))
            .Select(r => new PerformanceMonthRow(r.PartnerId, r.PartnerName, DateOnly.FromDateTime(r.Month), new PerformanceSums(r.Deliveries, r.OnTimeDeliveries,
                r.InFullDeliveries, r.OtifDeliveries, r.ReceivedQtyBase, r.IssueQtyBase, r.DiscrepancyReports, r.RejectedLots, r.Recalls, r.InvoicedNetRon, r.PriceDeviationRon,
                r.InvoicesWithOrder, r.InvoicesMatched, r.RfqSent, r.RfqAnswered, r.ConfirmDaysSum, r.Confirmations, r.LeadTimeDaysWeighted, r.LeadTimeValueRon), r.Score,
                (SupplierClass)r.Class, r.IsFrozen))];

    public Task SetScoresAsync(int companyId, DateOnly month, IReadOnlyList<(int PartnerId, decimal? Score, SupplierClass Class)> scores, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_SupplierPerformance_SetScores", new
        {
            CompanyId = companyId, Month = At(month), Scores = JsonSerializer.Serialize(scores.Select(s => new { s.PartnerId, s.Score, Class = (byte)s.Class })),
        }, ct));

    public Task FreezeAsync(int companyId, DateOnly month, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_SupplierPerformance_Freeze", new { CompanyId = companyId, Month = At(month) }, ct));

    public async Task<IReadOnlyList<(long Id, int PartnerId, int? ItemVariantId, short DeclaredDays, decimal ActualDays)>> RefreshProposalsAsync(int companyId, DateOnly since,
        decimal threshold, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<(long, int, int?, short, decimal)>(Command("purch.usp_LeadTimeProposal_Refresh", new
        {
            CompanyId = companyId, Since = At(since), Threshold = threshold,
        }, ct)).ConfigureAwait(false)];

    public async Task<IReadOnlyList<LeadTimeProposalDto>> ListProposalsAsync(int companyId, byte? status, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<LeadTimeProposalDto>(Command("purch.usp_LeadTimeProposal_List", new { CompanyId = companyId, Status = status }, ct))
            .ConfigureAwait(false)];

    public Task<int> DecideProposalAsync(int companyId, long id, bool accept, int userId, CancellationToken ct) =>
        session.Connection.ExecuteScalarAsync<int>(Command("purch.usp_LeadTimeProposal_Decide", new { CompanyId = companyId, Id = id, Accept = accept, UserId = userId }, ct));

    public async Task<BuyerScope> GetBuyerScopeAsync(int companyId, int userId, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<(byte Scope, bool IsBuyer, bool HasAssignments)>(Command("purch.usp_Buyer_Scope",
            new { CompanyId = companyId, UserId = userId }, ct)).ConfigureAwait(false);
        return new BuyerScope(r.Scope, r.IsBuyer);
    }

    public Task<ScoreSettings> GetScoreSettingsAsync(int companyId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<ScoreSettings>(Command("purch.usp_SupplierPerformance_Settings", new { CompanyId = companyId }, ct));

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct, int? timeout = null) =>
        new(procedure, parameters, session.Transaction, timeout, CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record MonthRow(int PartnerId, string PartnerName, DateTime Month, int Deliveries, int OnTimeDeliveries, int InFullDeliveries, int OtifDeliveries,
        decimal ReceivedQtyBase, decimal IssueQtyBase, int DiscrepancyReports, int RejectedLots, int Recalls, decimal InvoicedNetRon, decimal PriceDeviationRon,
        int InvoicesWithOrder, int InvoicesMatched, int RfqSent, int RfqAnswered, decimal ConfirmDaysSum, int Confirmations, decimal LeadTimeDaysWeighted,
        decimal LeadTimeValueRon, decimal? Score, byte Class, bool IsFrozen);
}

/// <summary>Inchiderea lunii in Finante (PerioadaContabilaInchisa): instantaneele de performanta ale lunii se ingheata (A7 4.1 pasul 2).</summary>
public sealed class FreezeSupplierPerformance(IDbSession session, ISupplierPerformanceStore store) : IIntegrationEventHandler<PerioadaContabilaInchisa>
{
    public async Task HandleAsync(PerioadaContabilaInchisa evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        for (var month = new DateOnly(evt.StartDate.Year, evt.StartDate.Month, 1); month <= evt.EndDate; month = month.AddMonths(1))
        {
            await store.FreezeAsync(evt.CompanyId, month, ct).ConfigureAwait(false);
        }
    }
}
