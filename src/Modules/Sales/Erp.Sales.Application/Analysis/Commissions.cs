using Erp.Core.Contracts;
using Erp.Sales.Contracts;

namespace Erp.Sales.Application.Analysis;

// Vanzari V7.1 (02.03, V7 3.4, 4.2): schemele de comision, calculul extrasului lunar pe incasari, aprobarea si exportul.

public sealed record CommissionTierDto(decimal FromAchievementPct, decimal RatePct);

public sealed record CommissionExcludedGroupDto(int ItemGroupId, string? ItemGroupName = null);

public sealed record CommissionSchemeDto(int Id, string Code, string Name, byte Basis, decimal? RatePct, decimal? TargetBonusPct, byte? TargetBonusBasis,
    short LateCollectionDays, DateOnly ValidFrom, DateOnly? ValidTo, bool IsActive, byte[] RowVersion, int AgentCount, bool IsLocked,
    IReadOnlyList<CommissionTierDto> Tiers, IReadOnlyList<CommissionExcludedGroupDto> ExcludedGroups);

/// <summary>Agentul cu schema lui in luna: tinta de vanzare neta (daca are) si realizatul lunii.</summary>
public sealed record CommissionAgent(int AgentId, string AgentName, int? AgentUserId, int SchemeId, string SchemeCode, byte Basis, decimal? RatePct,
    decimal? TargetBonusPct, byte? TargetBonusBasis, decimal? TargetValue, decimal MonthNetRon, decimal MonthMarginRon);

/// <summary>O factura a agentului: valoarea neta, marja si partea din valoarea neta incasata in luna (la baza „facturat”, toata valoarea).</summary>
public sealed record CommissionInvoice(int AgentId, long InvoiceId, string? InvoiceNumber, DateOnly DocDate, string PartnerName, decimal NetAmountRon,
    decimal MarginAmountRon, decimal CollectedRon);

public sealed record CommissionSource(IReadOnlyList<CommissionAgent> Agents, IReadOnlyList<CommissionInvoice> Invoices,
    IReadOnlyDictionary<int, IReadOnlyList<CommissionTierDto>> Tiers);

public sealed record CommissionLine(long InvoiceId, decimal NetAmountRon, decimal MarginAmountRon, decimal CollectedRon, decimal BaseAmountRon, decimal CommissionRon);

public sealed record CommissionResult(decimal RatePct, decimal? AchievementPct, decimal BaseAmountRon, decimal CommissionRon, decimal BonusRon,
    IReadOnlyList<CommissionLine> Lines);

/// <summary>
/// Calculul extrasului (V7 regula 5): baza unei facturi e marja ei inmultita cu partea incasata (incasat / valoarea neta) la baza 1, partea incasata din
/// valoarea neta la baza 2 si valoarea neta facturata la baza 3; notele de credit vin cu minus. Procentul e al schemei sau al pragului atins de realizarea
/// tintei; bonusul se acorda de la 100 % din tinta, din vanzarea neta sau din marja lunii. Sumele extrasului se rotunjesc la 2 zecimale.
/// </summary>
public static class CommissionCalculator
{
    public const byte BasisCollectedMargin = 1;
    public const byte BasisCollectedNet = 2;
    public const byte BasisInvoicedNet = 3;

    public static decimal InvoiceBase(byte basis, decimal netRon, decimal marginRon, decimal collectedRon) => basis switch
    {
        // NET-14, exceptie: baza si comisionul pe factura sunt rezultate intermediare cu 4 zecimale; extrasul le rotunjeste prin IPrecisionService
        BasisCollectedMargin => netRon == 0m ? 0m : decimal.Round(marginRon * collectedRon / netRon, 4, MidpointRounding.AwayFromZero),
        BasisCollectedNet => collectedRon,
        _ => netRon,
    };

    public static decimal? Achievement(decimal? target, decimal realized) =>
        target is { } t && t > 0m ? Indicator.Round(realized / t * 100m, 4) : null;

    public static decimal Rate(decimal? ratePct, IReadOnlyList<CommissionTierDto> tiers, decimal? achievementPct)
    {
        var reached = tiers.Where(t => t.FromAchievementPct <= (achievementPct ?? 0m)).OrderByDescending(t => t.FromAchievementPct).FirstOrDefault();
        return reached?.RatePct ?? ratePct ?? 0m;
    }

    public static CommissionResult Calculate(CommissionAgent agent, IReadOnlyList<CommissionInvoice> invoices, IReadOnlyList<CommissionTierDto> tiers,
        Func<decimal, decimal> round)
    {
        var achievement = Achievement(agent.TargetValue, agent.MonthNetRon);
        var rate = Rate(agent.RatePct, tiers, achievement);
        var lines = invoices.Select(i =>
        {
            var b = InvoiceBase(agent.Basis, i.NetAmountRon, i.MarginAmountRon, i.CollectedRon);
            // NET-14, exceptie: baza si comisionul pe factura sunt rezultate intermediare cu 4 zecimale; extrasul le rotunjeste prin IPrecisionService
            return new CommissionLine(i.InvoiceId, i.NetAmountRon, i.MarginAmountRon, i.CollectedRon, b, decimal.Round(b * rate / 100m, 4, MidpointRounding.AwayFromZero));
        }).Where(l => l.BaseAmountRon != 0m).ToList();
        var baseAmount = lines.Sum(l => l.BaseAmountRon);
        var bonus = agent.TargetBonusPct is { } pct && achievement >= 100m
            ? round((agent.TargetBonusBasis == 2 ? agent.MonthMarginRon : agent.MonthNetRon) * pct / 100m)
            : 0m;
        return new CommissionResult(rate, achievement, baseAmount, round(baseAmount * rate / 100m), bonus, lines);
    }
}

public sealed record CommissionStatementItem(long Id, string Number, int AgentId, string AgentName, int? EmployeeId, int? AgentPartnerId, byte AgentKind, int Year,
    int Month, int SchemeId, string SchemeCode, string SchemeName, byte Basis, decimal RatePct, decimal? AchievementPct, decimal BaseAmountRon, decimal CommissionRon,
    decimal BonusRon, decimal AdjustmentRon, decimal TotalRon, byte Status, DateTime CalculatedAt, DateTime? ApprovedAt, string? ApprovedByName, DateTime? ExportedAt,
    byte[] RowVersion);

public sealed record CommissionStatementLineDto(long Id, long InvoiceId, string? InvoiceNumber, DateOnly DocDate, string PartnerName, decimal NetAmountRon,
    decimal MarginAmountRon, decimal CollectedRon, decimal BaseAmountRon, decimal CommissionRon);

public sealed record CommissionStatementDetail(CommissionStatementItem Statement, IReadOnlyList<CommissionStatementLineDto> Lines);

public interface ICommissionStore
{
    Task<IReadOnlyList<CommissionSchemeDto>> ListSchemesAsync(int companyId, CancellationToken ct);

    Task<SalesSaved> SaveSchemeAsync(int companyId, SaveCommissionScheme scheme, int userId, CancellationToken ct);

    Task SetAgentSchemeAsync(int companyId, int agentId, int? schemeId, int userId, CancellationToken ct);

    Task<CommissionSource> GetSourceAsync(int companyId, int year, int month, int? agentId, CancellationToken ct);

    Task<SalesDocumentSaved> WriteStatementAsync(int companyId, int agentId, int year, int month, int schemeId, CommissionResult result, DateOnly today, int userId,
        CancellationToken ct);

    Task<IReadOnlyList<CommissionStatementItem>> ListStatementsAsync(int companyId, int year, int? month, int? agentUserId, CancellationToken ct);

    Task<CommissionStatementDetail?> GetStatementAsync(int companyId, long id, int? agentUserId, CancellationToken ct);

    Task<SalesDocumentSaved> SetStatementStatusAsync(int companyId, long id, byte status, byte[] rowVersion, int userId, CancellationToken ct);

    Task<byte> GetCalcDayAsync(int companyId, CancellationToken ct);
}

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.CommissionView)]
public sealed record GetCommissionSchemes : IQuery<IReadOnlyList<CommissionSchemeDto>>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.CommissionManage)]
[Audited("Sales.CommissionScheme.Save")]
public sealed record SaveCommissionScheme(int? Id, string Code, string Name, byte Basis, decimal? RatePct, decimal? TargetBonusPct, byte? TargetBonusBasis,
    short LateCollectionDays, DateOnly ValidFrom, DateOnly? ValidTo, bool IsActive, IReadOnlyList<CommissionTierDto>? Tiers, IReadOnlyList<int>? ExcludedGroupIds,
    byte[]? RowVersion) : ICommand<SalesSaved>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.CommissionManage)]
[Audited("Sales.Agent.CommissionScheme")]
public sealed record SetAgentCommissionScheme(int AgentId, int? SchemeId) : ICommand<int>;

/// <summary>Calculeaza (sau recalculeaza, cat nu sunt aprobate) extrasele unei luni incheiate; AgentId restrange la un agent. Intoarce cate s-au scris.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.CommissionManage)]
[Audited("Sales.Commission.Calculate")]
public sealed record CalculateCommissionStatements(int Year, int Month, int? AgentId = null) : ICommand<int>;

/// <summary>Jobul lunar: din ziua CommissionCalcDay calculeaza extrasele lunii trecute care lipsesc. Intoarce cate s-au scris.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.CommissionManage)]
public sealed record CalculateDueCommissionStatements(DateOnly Today) : ICommand<int>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.CommissionView)]
public sealed record GetCommissionStatements(int Year, int? Month = null) : IQuery<IReadOnlyList<CommissionStatementItem>>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.CommissionView)]
public sealed record GetCommissionStatement(long Id) : IQuery<CommissionStatementDetail>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.CommissionApprove)]
[Audited("Sales.Commission.Approve")]
public sealed record ApproveCommissionStatement(long Id, byte[] RowVersion) : ICommand<SalesDocumentSaved>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.CommissionApprove)]
[Audited("Sales.Commission.Export")]
public sealed record ExportCommissionStatement(long Id, byte[] RowVersion) : ICommand<SalesDocumentSaved>;

/// <summary>Cine vede toate extrasele: cei cu drept de administrare sau de aprobare; ceilalti doar extrasul agentului legat de utilizatorul lor.</summary>
internal static class CommissionVisibility
{
    public static int? AgentUser(ICurrentContext context) =>
        context.HasPermission(SalesPermissions.CommissionManage) || context.HasPermission(SalesPermissions.CommissionApprove) ? null : context.UserId;
}

internal sealed class GetCommissionSchemesHandler(ICommissionStore store, ICurrentContext context) : IQueryHandler<GetCommissionSchemes, IReadOnlyList<CommissionSchemeDto>>
{
    public Task<IReadOnlyList<CommissionSchemeDto>> Handle(GetCommissionSchemes request, CancellationToken cancellationToken) =>
        store.ListSchemesAsync(context.CompanyId, cancellationToken);
}

internal sealed class SaveCommissionSchemeHandler(ICommissionStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<SaveCommissionScheme, SalesSaved>
{
    public async Task<SalesSaved> Handle(SaveCommissionScheme request, CancellationToken cancellationToken)
    {
        var saved = await store.SaveSchemeAsync(context.CompanyId, request, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.CommissionScheme", saved.Id, new { request.Code, request.Basis, request.RatePct, request.IsActive });
        return saved;
    }
}

internal sealed class SetAgentCommissionSchemeHandler(ICommissionStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<SetAgentCommissionScheme, int>
{
    public async Task<int> Handle(SetAgentCommissionScheme request, CancellationToken cancellationToken)
    {
        await store.SetAgentSchemeAsync(context.CompanyId, request.AgentId, request.SchemeId, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Agent", request.AgentId, new { request.SchemeId });
        return request.AgentId;
    }
}

/// <summary>Calculul extraselor unei luni: citeste sursa o data, calculeaza in aplicatie si scrie cate un extras pe agent.</summary>
public sealed class CommissionRunner(ICommissionStore store, IPrecisionService precision, ICurrentContext context, TimeProvider time)
{
    public async Task<int> RunAsync(int year, int month, int? agentId, bool skipExisting, CancellationToken ct)
    {
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        if (today <= new DateOnly(year, month, DateTime.DaysInMonth(year, month)))
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_COMMISSION_PERIOD_OPEN", "Luna nu s-a încheiat; extrasul de comision se calculează după sfârșitul ei.");
        }

        var source = await store.GetSourceAsync(companyId, year, month, agentId, ct).ConfigureAwait(false);
        var existing = skipExisting
            ? (await store.ListStatementsAsync(companyId, year, month, null, ct).ConfigureAwait(false)).Select(s => s.AgentId).ToHashSet()
            : [];
        var info = await precision.ResolveAsync(companyId, null, null, ct).ConfigureAwait(false);
        var written = 0;
        foreach (var agent in source.Agents.Where(a => !existing.Contains(a.AgentId)))
        {
            var result = CommissionCalculator.Calculate(agent, [.. source.Invoices.Where(i => i.AgentId == agent.AgentId)],
                source.Tiers.GetValueOrDefault(agent.SchemeId, []), v => precision.RoundAmount(v, info));
            await store.WriteStatementAsync(companyId, agent.AgentId, year, month, agent.SchemeId, result, today, context.UserId, ct).ConfigureAwait(false);
            written++;
        }

        return written;
    }
}

internal sealed class CalculateCommissionStatementsHandler(CommissionRunner runner, IAuditScope audit) : ICommandHandler<CalculateCommissionStatements, int>
{
    public async Task<int> Handle(CalculateCommissionStatements request, CancellationToken cancellationToken)
    {
        var written = await runner.RunAsync(request.Year, request.Month, request.AgentId, skipExisting: false, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.CommissionStatement", null, new { request.Year, request.Month, request.AgentId, Written = written });
        return written;
    }
}

internal sealed class CalculateDueCommissionStatementsHandler(CommissionRunner runner, ICommissionStore store, ICurrentContext context)
    : ICommandHandler<CalculateDueCommissionStatements, int>
{
    public async Task<int> Handle(CalculateDueCommissionStatements request, CancellationToken cancellationToken)
    {
        var day = await store.GetCalcDayAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        if (request.Today.Day < day)
        {
            return 0;
        }

        var previous = request.Today.AddMonths(-1);
        return await runner.RunAsync(previous.Year, previous.Month, null, skipExisting: true, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class GetCommissionStatementsHandler(ICommissionStore store, ICurrentContext context)
    : IQueryHandler<GetCommissionStatements, IReadOnlyList<CommissionStatementItem>>
{
    public Task<IReadOnlyList<CommissionStatementItem>> Handle(GetCommissionStatements request, CancellationToken cancellationToken) =>
        store.ListStatementsAsync(context.CompanyId, request.Year, request.Month, CommissionVisibility.AgentUser(context), cancellationToken);
}

internal sealed class GetCommissionStatementHandler(ICommissionStore store, ICurrentContext context) : IQueryHandler<GetCommissionStatement, CommissionStatementDetail>
{
    public async Task<CommissionStatementDetail> Handle(GetCommissionStatement request, CancellationToken cancellationToken) =>
        await store.GetStatementAsync(context.CompanyId, request.Id, CommissionVisibility.AgentUser(context), cancellationToken).ConfigureAwait(false)
        ?? throw new ErpException(ErpErrorKind.NotFound, "SALES_COMMISSION_STATEMENT_NOT_FOUND", "Extrasul de comision nu există.");
}

internal sealed class ApproveCommissionStatementHandler(ICommissionStore store, ICurrentContext context, IOutbox outbox, IAuditScope audit)
    : ICommandHandler<ApproveCommissionStatement, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(ApproveCommissionStatement request, CancellationToken cancellationToken)
    {
        var saved = await store.SetStatementStatusAsync(context.CompanyId, request.Id, 2, request.RowVersion, context.UserId, cancellationToken).ConfigureAwait(false);
        var s = (await store.GetStatementAsync(context.CompanyId, request.Id, null, cancellationToken).ConfigureAwait(false))!.Statement;
        await outbox.EnqueueAsync(new ExtrasComisionAprobat(s.Id, s.AgentId, s.EmployeeId, s.AgentPartnerId, s.Year, s.Month, s.TotalRon)
            { CompanyId = context.CompanyId, CorrelationId = context.CorrelationId }, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Sales.CommissionStatement", saved.Id, new { Approved = true, s.TotalRon });
        return saved;
    }
}

internal sealed class ExportCommissionStatementHandler(ICommissionStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<ExportCommissionStatement, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(ExportCommissionStatement request, CancellationToken cancellationToken)
    {
        var saved = await store.SetStatementStatusAsync(context.CompanyId, request.Id, 3, request.RowVersion, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.CommissionStatement", saved.Id, new { Exported = true });
        return saved;
    }
}

/// <summary>Extrasele aprobate ale unei luni, pentru salarizare si F5 (V7 6).</summary>
public sealed class CommissionQueries(ICommissionStore store) : ICommissionQueries
{
    public async Task<IReadOnlyList<CommissionStatementDto>> GetApprovedAsync(int companyId, int year, int month, CancellationToken ct) =>
        [.. (await store.ListStatementsAsync(companyId, year, month, null, ct).ConfigureAwait(false)).Where(s => s.Status is 2 or 3)
            .Select(s => new CommissionStatementDto(s.Id, s.Number, s.AgentId, s.AgentName, s.EmployeeId, s.AgentPartnerId, s.Year, s.Month, s.BaseAmountRon,
                s.CommissionRon, s.BonusRon, s.AdjustmentRon, s.TotalRon))];
}
