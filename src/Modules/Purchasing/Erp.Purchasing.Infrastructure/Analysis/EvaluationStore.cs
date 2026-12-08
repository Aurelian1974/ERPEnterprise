using System.Data;
using System.Globalization;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Purchasing.Application.Analysis;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Infrastructure.Analysis;

/// <summary>Evaluarile furnizorilor si campaniile (purch.usp_SupplierEvaluation_*, usp_SupplierEvaluationCampaign_Create), 02.04 A7.3.</summary>
public sealed class SupplierEvaluationStore(IDbSession session) : ISupplierEvaluationStore
{
    private static DateTime At(DateOnly d) => d.ToDateTime(TimeOnly.MinValue);

    private static string? Day(DateOnly? d) => d?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public Task<long> CreateAsync(int companyId, int? campaignId, int partnerId, DateOnly from, DateOnly to, EvaluationIndicators indicators, int userId, CancellationToken ct) =>
        session.Connection.ExecuteScalarAsync<long>(Command("purch.usp_SupplierEvaluation_Create", new
        {
            CompanyId = companyId, CampaignId = campaignId, PartnerId = partnerId, PeriodFrom = At(from), PeriodTo = At(to),
            Indicators = JsonSerializer.Serialize(new[] { indicators }), UserId = userId,
        }, ct));

    public Task SetIndicatorsAsync(int companyId, long id, EvaluationIndicators indicators, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_SupplierEvaluation_SetIndicators", new
        {
            CompanyId = companyId, Id = id, Indicators = JsonSerializer.Serialize(new[] { indicators }),
        }, ct));

    public async Task<SupplierEvaluationDetail?> GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("purch.usp_SupplierEvaluation_Get", new { CompanyId = companyId, Id = id }, ct)).ConfigureAwait(false);
        var h = await grid.ReadSingleOrDefaultAsync<HeaderRow>().ConfigureAwait(false);
        if (h is null)
        {
            return null;
        }

        var criteria = (await grid.ReadAsync<CriterionRow>().ConfigureAwait(false)).Select(c => new EvaluationCriterionDto(c.Id, c.CriterionId, c.Code, c.Name, c.IsRequired,
            c.HasExpiry, c.Rating, c.Notes, c.ExpiresOn is { } e ? DateOnly.FromDateTime(e) : null)).ToList();
        var actions = (await grid.ReadAsync<ActionRow>().ConfigureAwait(false)).Select(a => new EvaluationActionDto(a.Id, a.Description, a.ResponsibleSide, a.Responsible,
            DateOnly.FromDateTime(a.DueDate), a.Status)).ToList();
        return new SupplierEvaluationDetail(new EvaluationHeaderDto(h.Id, h.Number, h.CampaignId, h.PartnerId, h.PartnerName, h.BuyerUserId, DateOnly.FromDateTime(h.PeriodFrom),
            DateOnly.FromDateTime(h.PeriodTo), h.Deliveries, h.OtdPct, h.InFullPct, h.OtifPct, h.QualityIssuePct, h.PriceDeviationPct, h.InvoiceMatchPct, h.RfqResponsePct,
            h.ActualLeadTimeDays, h.SpendRon, h.CalculatedScore, h.CalculatedClass, h.ManualScore, h.FinalScore, h.FinalClass, h.ProposedDecision, h.Decision, h.DecisionReason,
            h.NextEvaluationDate is { } n ? DateOnly.FromDateTime(n) : null, h.Status, h.SubmittedAt, h.ApprovedBy, h.ApprovedAt, h.ReturnComment, h.RowVersion,
            h.SupplierBlocked, h.SupplierBlockReason), criteria, actions);
    }

    public async Task<IReadOnlyList<SupplierEvaluationRow>> ListAsync(int companyId, byte? status, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<ListRow>(Command("purch.usp_SupplierEvaluation_List", new { CompanyId = companyId, Status = status }, ct)).ConfigureAwait(false))
            .Select(r => new SupplierEvaluationRow(r.Id, r.Number, r.PartnerId, r.PartnerName, DateOnly.FromDateTime(r.PeriodFrom), DateOnly.FromDateTime(r.PeriodTo),
                r.CalculatedScore, r.FinalScore, r.FinalClass, r.Decision, r.NextEvaluationDate is { } n ? DateOnly.FromDateTime(n) : null, r.Status, r.OpenActions))];

    public Task SaveAsync(int companyId, long id, IReadOnlyList<CriterionInput> criteria, IReadOnlyList<EvaluationActionInput> actions, decimal? manual, decimal? final,
        SupplierClass finalClass, EvaluationDecision? proposed, EvaluationDecision? decision, string? reason, byte[]? rowVersion, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_SupplierEvaluation_Save", new
        {
            CompanyId = companyId, Id = id,
            Criteria = JsonSerializer.Serialize(criteria.Select(c => new { c.CriterionId, c.Rating, c.Notes, ExpiresOn = Day(c.ExpiresOn) })),
            Actions = JsonSerializer.Serialize(actions.Select(a => new { a.Description, a.ResponsibleSide, a.Responsible, DueDate = Day(a.DueDate), a.Status })),
            ManualScore = manual, FinalScore = final, FinalClass = (byte)finalClass, ProposedDecision = (byte?)proposed, Decision = (byte?)decision, DecisionReason = reason,
            RowVersion = rowVersion, UserId = userId,
        }, ct));

    public Task SetStatusAsync(int companyId, long id, byte from, byte to, string? number, string? comment, DateOnly? next, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_SupplierEvaluation_SetStatus", new
        {
            CompanyId = companyId, Id = id, FromStatus = from, ToStatus = to, Number = number, Comment = comment, NextEvaluation = next is { } n ? At(n) : (DateTime?)null,
            UserId = userId,
        }, ct));

    public async Task<(int CampaignId, IReadOnlyList<int> Partners)> CreateCampaignAsync(int companyId, string name, DateOnly from, DateOnly to, int userId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("purch.usp_SupplierEvaluationCampaign_Create", new
        {
            CompanyId = companyId, Name = name, PeriodFrom = At(from), PeriodTo = At(to), UserId = userId,
        }, ct)).ConfigureAwait(false);
        var id = await grid.ReadSingleAsync<int>().ConfigureAwait(false);
        return (id, [.. await grid.ReadAsync<int>().ConfigureAwait(false)]);
    }

    public async Task<(byte AutoWeightPct, byte FrequencyMonths)> GetEvaluationSettingsAsync(int companyId, CancellationToken ct) =>
        await session.Connection.QuerySingleOrDefaultAsync<(byte, byte)?>(new CommandDefinition(
            "SELECT AutoWeightPct, EvaluationFrequencyMonths FROM purch.PurchaseSettings WHERE CompanyId = @CompanyId", new { CompanyId = companyId }, session.Transaction,
            cancellationToken: ct)).ConfigureAwait(false) ?? ((byte)80, (byte)12);

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, null, CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record HeaderRow(long Id, string? Number, int? CampaignId, int PartnerId, string PartnerName, int? BuyerUserId, DateTime PeriodFrom, DateTime PeriodTo,
        int Deliveries, decimal? OtdPct, decimal? InFullPct, decimal? OtifPct, decimal? QualityIssuePct, decimal? PriceDeviationPct, decimal? InvoiceMatchPct,
        decimal? RfqResponsePct, decimal? ActualLeadTimeDays, decimal SpendRon, decimal? CalculatedScore, byte CalculatedClass, decimal? ManualScore, decimal? FinalScore,
        byte FinalClass, byte? ProposedDecision, byte? Decision, string? DecisionReason, DateTime? NextEvaluationDate, byte Status, DateTime? SubmittedAt, int? ApprovedBy,
        DateTime? ApprovedAt, string? ReturnComment, byte[] RowVersion, bool SupplierBlocked, string? SupplierBlockReason);

    private sealed record CriterionRow(long Id, int CriterionId, string Code, string Name, bool IsRequired, bool HasExpiry, byte? Rating, string? Notes, DateTime? ExpiresOn);

    private sealed record ActionRow(long Id, string Description, byte ResponsibleSide, string? Responsible, DateTime DueDate, byte Status);

    private sealed record ListRow(long Id, string? Number, int PartnerId, string PartnerName, DateTime PeriodFrom, DateTime PeriodTo, decimal? CalculatedScore, decimal? FinalScore,
        byte FinalClass, byte? Decision, DateTime? NextEvaluationDate, byte Status, int OpenActions);
}
