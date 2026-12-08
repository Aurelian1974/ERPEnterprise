using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Purchasing.Application.Analysis;

namespace Erp.Purchasing.Infrastructure.Analysis;

/// <summary>Setarile performantei si criteriile evaluarii (purch.usp_PerformanceSettings_*, usp_EvaluationCriterionDef_*), 02.04 A7 3.3, 3.6.</summary>
public sealed class PerformanceSettingsStore(IDbSession session) : IPerformanceSettingsStore
{
    public Task<PerformanceSettingsDto> GetAsync(int companyId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<PerformanceSettingsDto>(Command("purch.usp_PerformanceSettings_Get", new { CompanyId = companyId }, ct));

    public Task<byte[]> SaveAsync(int companyId, PerformanceSettingsDto s, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("purch.usp_PerformanceSettings_Save", new
        {
            CompanyId = companyId, s.OtdEarlyDays, s.OtdLateDays, s.CompleteTolerancePct, s.ScoreWeightDelivery, s.ScoreWeightQuality, s.ScoreWeightPrice, s.ScoreWeightInvoicing,
            s.ScoreWeightResponsiveness, s.ClassAMin, s.ClassBMin, s.MinDeliveriesForScore, s.LeadTimeProposalDays, s.EvaluationFrequencyMonths, s.EvaluationMinSpendRon,
            s.AutoWeightPct, s.BuyerDataScope, s.SingleSourceSharePct, s.RowVersion, UserId = userId,
        }, ct));

    public async Task<IReadOnlyList<EvaluationCriterionDefDto>> ListCriteriaAsync(int companyId, CancellationToken ct)
    {
        await session.Connection.ExecuteAsync(Command("purch.usp_EvaluationCriterionDef_Ensure", new { CompanyId = companyId }, ct)).ConfigureAwait(false);
        return [.. await session.Connection.QueryAsync<EvaluationCriterionDefDto>(Command("purch.usp_EvaluationCriterionDef_List", new { CompanyId = companyId }, ct))
            .ConfigureAwait(false)];
    }

    public Task<int> SaveCriteriaAsync(int companyId, IReadOnlyList<EvaluationCriterionDefDto> criteria, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(Command("purch.usp_EvaluationCriterionDef_Save", new
        {
            CompanyId = companyId,
            Criteria = JsonSerializer.Serialize(criteria.Select(c => new { c.Id, c.Code, c.Name, c.IsRequired, c.HasExpiry, c.SortOrder, c.IsActive })),
        }, ct));

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, null, CommandType.StoredProcedure, cancellationToken: ct);
}
