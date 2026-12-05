using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Sales.Application;
using Erp.Sales.Application.Approvals;
using Erp.Sales.Contracts;

namespace Erp.Sales.Infrastructure.Approvals;

/// <summary>Aprobarile pe valoare prin sales.usp_SalesApproval_* si regulile prin sales.usp_SalesApprovalRule_* (V3 3.8, V2 3.9).</summary>
public sealed class SalesApprovalStore(IDbSession session) : ISalesApprovalStore
{
    public async Task<ApprovalPlan> PlanAsync(int companyId, int userId, SalesDocumentType documentType, decimal netAmountRon, short extraDays, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleOrDefaultAsync<PlanRow>(Command("sales.usp_SalesApproval_Plan", new
        {
            CompanyId = companyId, UserId = userId, DocumentType = (byte)documentType, NetAmountRon = netAmountRon, ExtraDays = extraDays,
        }, ct)).ConfigureAwait(false) ?? throw new ErpException(ErpErrorKind.Conflict, "SALES_SETTINGS_INVALID", "Vânzările nu sunt inițializate pentru firmă.");
        return new ApprovalPlan(r.RequiredLevel, r.ApproverLevel, r.OrderValueApproval, r.ReapprovalTolerancePct, r.PriceApproverLevel);
    }

    public Task RequestAsync(int companyId, SalesDocumentType documentType, long id, ApprovalNeed need, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("sales.usp_SalesApproval_Request", new
        {
            CompanyId = companyId, DocumentType = (byte)documentType, Id = id, need.Level, need.ExtraDays, UserId = userId,
        }, ct));

    public async Task<ApprovalDecisionState> DecideAsync(int companyId, DecideSalesApproval decision, int userId, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<StateRow>(Command("sales.usp_SalesApproval_Decide", new
        {
            CompanyId = companyId, DocumentType = (byte)decision.DocumentType, decision.Id, decision.Approve, decision.Comment, decision.RowVersion, UserId = userId,
        }, ct)).ConfigureAwait(false);
        return new ApprovalDecisionState(r.Id, r.Number, r.Status, r.Revision, r.RowVersion);
    }

    public async Task<IReadOnlyList<ApprovalEntryDto>> HistoryAsync(int companyId, SalesDocumentType documentType, long id, CancellationToken ct) =>
        (await session.Connection.QueryAsync<HistoryRow>(Command("sales.usp_SalesApproval_History",
            new { CompanyId = companyId, DocumentType = (byte)documentType, Id = id }, ct)).ConfigureAwait(false))
        .Select(r => new ApprovalEntryDto(r.Id, r.Revision, r.RequiredLevel, (ApprovalAction)r.Action, r.NetAmountRon, r.ExtraDays, r.Comment, r.ActorId, r.ActorName,
            r.At)).ToList();

    public async Task<ApprovalAuthorLimit> AuthorLimitAsync(int companyId, int userId, SalesDocumentType documentType, CancellationToken ct) =>
        await session.Connection.QuerySingleAsync<ApprovalAuthorLimit>(Command("sales.usp_SalesApproval_AuthorLimit",
            new { CompanyId = companyId, UserId = userId, DocumentType = (byte)documentType }, ct)).ConfigureAwait(false);

    public async Task<IReadOnlyList<SalesApprovalRuleDto>> ListRulesAsync(int companyId, byte? kind, CancellationToken ct) =>
        (await session.Connection.QueryAsync<SalesApprovalRuleDto>(Command("sales.usp_SalesApprovalRule_List", new { CompanyId = companyId, Kind = kind }, ct))
            .ConfigureAwait(false)).ToList();

    public async Task<SalesSaved> SaveRuleAsync(int companyId, SaveSalesApprovalRule rule, int userId, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<SavedRow>(Command("sales.usp_SalesApprovalRule_Save", new
        {
            CompanyId = companyId, rule.Id, rule.Kind, rule.AppliesTo, rule.Level, rule.RoleId, rule.MaxNetAmountRon, rule.MaxExtraPaymentDays,
            rule.MaxManualDiscountPct, rule.MaxTotalDiscountPct, rule.MinMarginPct, rule.AllowBelowCost, rule.IsActive, rule.RowVersion, UserId = userId,
        }, ct)).ConfigureAwait(false);
        return new SalesSaved(r.Id, r.RowVersion);
    }

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record PlanRow(byte? RequiredLevel, bool OrderValueApproval, decimal ReapprovalTolerancePct, byte? ApproverLevel, byte? PriceApproverLevel);

    private sealed record StateRow(long Id, string? Number, byte Status, short Revision, byte[] RowVersion);

    private sealed record SavedRow(int Id, byte[] RowVersion);

    private sealed record HistoryRow(long Id, short Revision, byte RequiredLevel, byte Action, decimal NetAmountRon, short ExtraDays, string? Comment, int ActorId,
        string ActorName, DateTime At);
}
