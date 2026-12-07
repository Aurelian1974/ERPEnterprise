using Erp.Core.Contracts;
using FluentValidation;

namespace Erp.Finance.Application.Accounts;

/// <summary>O luna a unei firme in planul alternativ: liniile de nota si inghetarea (C1 4.4 pasul 1).</summary>
public sealed record AltMonthDto(int CompanyId, int Year, int Month, int LineCount, bool IsFrozen);

/// <summary>Starea unei cereri de recalculare (C1 4.4 pasul 2): 1 in asteptare, 2 in lucru, 3 terminata, 4 esuata.</summary>
public enum AltMappingRequestStatus : byte
{
    Pending = 1,
    Running = 2,
    Done = 3,
    Failed = 4,
}

/// <summary>Luna unei firme sarita la recalculare fiindca e inghetata (C1-A8).</summary>
public sealed record AltSkippedMonthDto(int CompanyId, int Year, int Month);

/// <summary>
/// Cererea de recalculare a maparii (C1 4.4 pasii 2 si 4): intervalul, starea jobului de fundal, lunile facute si sarite, liniile recalculate,
/// mesajul de eroare cand jobul a esuat si lunile inghetate sarite.
/// </summary>
public sealed record AltMappingRequestDto(int Id, int ChartId, int CompanyId, DateOnly From, DateOnly To, AltMappingRequestStatus Status, int MonthsTotal,
    int MonthsDone, int MonthsSkipped, int LineCount, string? ErrorMessage, DateTime? StartedAt, DateTime? FinishedAt, DateTime CreatedAt,
    IReadOnlyList<AltSkippedMonthDto> SkippedFrozen);

/// <summary>Un pas al jobului (o luna a unei firme): Finished cand cererea nu mai are luni; Skipped cand luna era inghetata.</summary>
public sealed record AltMappingStepDto(bool Finished, int? CompanyId, int? Year, int? Month, bool Skipped, int LineCount, int UnmappedCount);

/// <summary>Un cont romanesc cu linii nemapate intr-un plan alternativ (C1 4.5).</summary>
public sealed record UnmappedAccountDto(int AccountId, string Code, string Name, string Debit, string Credit, int LineCount);

/// <summary>
/// Rezultatele maparii prin fin.usp_AltMapping_Months, _Unmapped, fin.usp_AltChartPeriod_SetFrozen si coada recalcularii prin
/// fin.usp_AltMappingRequest_Create, _RunNext, _Fail, _List (NET-06).
/// </summary>
public interface IAltMappingResultStore
{
    Task<IReadOnlyList<AltMonthDto>> MonthsAsync(int chartId, DateOnly from, DateOnly to, CancellationToken ct);

    Task<AltMappingRequestDto> CreateRequestAsync(int chartId, int companyId, DateOnly from, DateOnly to, int userId, CancellationToken ct);

    Task<AltMappingStepDto> RunNextAsync(int requestId, int userId, CancellationToken ct);

    Task FailRequestAsync(int requestId, string message, int userId, CancellationToken ct);

    /// <summary>Cererile unui plan (cele mai noi intai), o cerere anume sau, cu openOnly, cererile deschise pentru job (cele mai vechi intai).</summary>
    Task<IReadOnlyList<AltMappingRequestDto>> RequestsAsync(int? chartId, int? requestId, bool openOnly, int top, CancellationToken ct);

    Task SetFrozenAsync(int chartId, int companyId, int year, int month, bool frozen, int userId, CancellationToken ct);

    Task<IReadOnlyList<UnmappedAccountDto>> UnmappedAsync(int chartId, int companyId, DateOnly from, DateOnly to, CancellationToken ct);
}

/// <summary>Previzualizarea recalcularii (C1 4.4 pasul 1): lunile cu note ale firmelor planului in interval, cu liniile si inghetarea.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.MappingManage)]
public sealed record PreviewAltRecalculation(int ChartId, DateOnly From, DateOnly To) : IQuery<IReadOnlyList<AltMonthDto>>;

/// <summary>
/// Cere recalcularea maparii unui plan alternativ pe interval (C1 4.4 pasul 2): lunile cu note ale firmelor planului intra in coada, iar jobul de
/// fundal din Erp.Worker le recalculeaza cu regulile de azi, cate o luna a unei firme pe tranzactie, cu un rand in fin.AltMappingRun; lunile
/// inghetate se sar si se listeaza (C1-A8). O singura cerere deschisa pe plan (51816). Planul romanesc nu se atinge.
/// </summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.MappingManage)]
[Audited("Fin.Mapping.Recalculate")]
public sealed record RecalculateAltMapping(int ChartId, DateOnly From, DateOnly To) : ICommand<AltMappingRequestDto>;

/// <summary>Cererile de recalculare ale unui plan, cele mai noi intai (C1 4.4 pasul 4), cu progresul jobului.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.MappingManage)]
public sealed record GetAltMappingRequests(int ChartId) : IQuery<IReadOnlyList<AltMappingRequestDto>>;

/// <summary>Un pas al jobului de recalculare (C1 4.4 pasul 2): urmatoarea luna a cererii, in tranzactia proprie. Trimisa de Erp.Worker.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.MappingManage)]
public sealed record RunAltMappingStep(int RequestId) : ICommand<AltMappingStepDto>;

/// <summary>Marcheaza esuata o cerere de recalculare, cu mesajul erorii (esec vizibil al jobului; lunile deja facute raman).</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.MappingManage)]
public sealed record FailAltMappingRequest(int RequestId, string Message) : ICommand<bool>;

internal sealed class RecalculateAltMappingValidator : AbstractValidator<RecalculateAltMapping>
{
    public RecalculateAltMappingValidator() => RuleFor(x => x.To).GreaterThanOrEqualTo(x => x.From).Must((x, to) => to.DayNumber - x.From.DayNumber <= 3700)
        .WithMessage("Intervalul are cel mult 10 ani.");
}

/// <summary>Nemapatele unui plan alternativ pentru firma curenta (C1 4.5).</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.AccountView)]
public sealed record GetUnmappedAccounts(int ChartId, DateOnly From, DateOnly To) : IQuery<IReadOnlyList<UnmappedAccountDto>>;

/// <summary>Ingheata (Fin.Mapping.Freeze) sau dezgheata (Fin.Mapping.Unfreeze, cu audit) o luna a firmei curente intr-un plan alternativ (C1 3.6).</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.MappingFreeze)]
[Audited("Fin.Mapping.Freeze")]
public sealed record SetAltPeriodFrozen(int ChartId, int Year, int Month, bool Frozen) : ICommand<bool>;

internal sealed class SetAltPeriodFrozenValidator : AbstractValidator<SetAltPeriodFrozen>
{
    public SetAltPeriodFrozenValidator()
    {
        RuleFor(x => x.Month).InclusiveBetween(1, 12);
        RuleFor(x => x.Year).InclusiveBetween(2000, 2100);
    }
}

internal sealed class AltMappingResultHandlers(IAltMappingResultStore store, ICurrentContext context, IAuditScope audit) :
    IQueryHandler<PreviewAltRecalculation, IReadOnlyList<AltMonthDto>>, ICommandHandler<RecalculateAltMapping, AltMappingRequestDto>,
    IQueryHandler<GetAltMappingRequests, IReadOnlyList<AltMappingRequestDto>>, ICommandHandler<RunAltMappingStep, AltMappingStepDto>,
    ICommandHandler<FailAltMappingRequest, bool>, IQueryHandler<GetUnmappedAccounts, IReadOnlyList<UnmappedAccountDto>>, ICommandHandler<SetAltPeriodFrozen, bool>
{
    public Task<IReadOnlyList<AltMonthDto>> Handle(PreviewAltRecalculation request, CancellationToken cancellationToken) =>
        store.MonthsAsync(request.ChartId, request.From, request.To, cancellationToken);

    public async Task<AltMappingRequestDto> Handle(RecalculateAltMapping request, CancellationToken cancellationToken)
    {
        var created = await store.CreateRequestAsync(request.ChartId, context.CompanyId, request.From, request.To, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Fin.ChartOfAccounts", request.ChartId, new { RequestId = created.Id, request.From, request.To, created.MonthsTotal });
        return created;
    }

    public Task<IReadOnlyList<AltMappingRequestDto>> Handle(GetAltMappingRequests request, CancellationToken cancellationToken) =>
        store.RequestsAsync(request.ChartId, null, false, 20, cancellationToken);

    public Task<AltMappingStepDto> Handle(RunAltMappingStep request, CancellationToken cancellationToken) =>
        store.RunNextAsync(request.RequestId, context.UserId, cancellationToken);

    public async Task<bool> Handle(FailAltMappingRequest request, CancellationToken cancellationToken)
    {
        await store.FailRequestAsync(request.RequestId, request.Message, context.UserId, cancellationToken).ConfigureAwait(false);
        return true;
    }

    public Task<IReadOnlyList<UnmappedAccountDto>> Handle(GetUnmappedAccounts request, CancellationToken cancellationToken) =>
        store.UnmappedAsync(request.ChartId, context.CompanyId, request.From, request.To, cancellationToken);

    public async Task<bool> Handle(SetAltPeriodFrozen request, CancellationToken cancellationToken)
    {
        if (!request.Frozen && !context.HasPermission(FinancePermissions.MappingUnfreeze))
        {
            throw new ErpException(ErpErrorKind.Forbidden, "FIN_MAPPING_UNFREEZE_FORBIDDEN", "Dezghețarea unei luni cere dreptul Fin.Mapping.Unfreeze.");
        }

        await store.SetFrozenAsync(request.ChartId, context.CompanyId, request.Year, request.Month, request.Frozen, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Fin.ChartOfAccounts", request.ChartId, new { request.Year, request.Month, request.Frozen });
        return true;
    }
}
