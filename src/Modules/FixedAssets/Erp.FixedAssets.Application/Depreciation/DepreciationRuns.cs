using Erp.Core.Contracts;
using Erp.Finance.Contracts.Periods;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Application.Constructions;
using Erp.FixedAssets.Application.Register;
using Erp.FixedAssets.Contracts;
using FluentValidation;

namespace Erp.FixedAssets.Application.Depreciation;

// Fisa de amortizare lunara AML, ciorna (02.15 M3 3.2; pasul M3.4, ecranul m3-01): generarea set-based din planurile curente (completate intai pentru
// fisele fara plan), regenerarea ciornei, anularea si simularea fara scriere. Validarea, numarul si stornarea sunt in M3.5.

/// <summary>Starea fisei AML (fa.DepreciationRun.Status); 0 = simulare, nescrisa.</summary>
public enum DepreciationRunStatus : byte
{
    Simulation = 0,
    Draft = 1,
    Validated = 3,
    Reversed = 8,
    Cancelled = 9,
}

/// <summary>Cine a generat ciorna (fa.DepreciationRun.GeneratedBy).</summary>
public enum DepreciationRunOrigin : byte
{
    Job = 1,
    User = 2,
}

/// <summary>Antetul fisei, cu totalurile pe regim (din liniile ei).</summary>
public sealed record DepreciationRunHeader(long? Id, DateOnly PeriodMonth, string? Number, byte Status, decimal BookAmount, decimal TaxAmount,
    decimal IfrsAmount, decimal SurplusAmount, int AssetCount)
{
    public int? TransactionTypeId { get; init; }

    public byte? GeneratedBy { get; init; }

    public DateTime? GeneratedAt { get; init; }

    public DateTime? ValidatedAt { get; init; }

    public DateOnly? ReversalDate { get; init; }

    public string? ReversalReason { get; init; }

    public byte[]? RowVersion { get; init; }
}

/// <summary>Suma pe regim, grupa, centru de cost si fel (REGULAR, CATCH_UP, SURPLUS_TRANSFER).</summary>
public sealed record DepreciationRunAggregate(string BookCode, int AssetGroupId, string AssetGroupCode, string AssetGroupName, int? CostCenterId,
    string? CostCenterCode, string LineKind, decimal Amount, int Lines);

/// <summary>Exceptia unei fise (NO_COMMISSIONING, NO_READING, COST_CENTER_MISSING, SUSPENDED, FULLY_DEPRECIATED); blocanta impiedica validarea.</summary>
public sealed record DepreciationRunExceptionDto(long AssetId, string? InventoryNumber, string Name, string? BookCode, string Kind, bool IsBlocking, string? Detail);

/// <summary>O recuperare (CATCH_UP): luna planului ramasa neamortizata, cu motivul.</summary>
public sealed record DepreciationCatchUp(long AssetId, string? InventoryNumber, string Name, string BookCode, DateOnly PlanMonth, decimal Amount, string? Reason);

/// <summary>Fisa sau simularea citita din procedura (aceeasi forma pentru amandoua).</summary>
public sealed record DepreciationRunData(DepreciationRunHeader Header, IReadOnlyList<DepreciationRunAggregate> Aggregates,
    IReadOnlyList<DepreciationRunExceptionDto> Exceptions, IReadOnlyList<DepreciationCatchUp> CatchUps);

/// <summary>Fisa pentru ecran: sumele ca text (string invariant, UI-05).</summary>
public sealed record DepreciationRunDto(long? Id, DateOnly PeriodMonth, string? Number, byte Status, string BookAmount, string TaxAmount, string IfrsAmount,
    string SurplusAmount, int AssetCount, byte? GeneratedBy, DateTime? GeneratedAt, DateTime? ValidatedAt, DateOnly? ReversalDate, string? ReversalReason,
    byte[]? RowVersion, IReadOnlyList<DepreciationRunAggregateDto> Aggregates, IReadOnlyList<DepreciationRunExceptionDto> Exceptions,
    IReadOnlyList<DepreciationCatchUpDto> CatchUps);

public sealed record DepreciationRunAggregateDto(string BookCode, int AssetGroupId, string AssetGroupCode, string AssetGroupName, int? CostCenterId,
    string? CostCenterCode, string LineKind, string Amount, int Lines);

public sealed record DepreciationCatchUpDto(long AssetId, string? InventoryNumber, string Name, string BookCode, DateOnly PlanMonth, string Amount, string? Reason);

/// <summary>Randul din lista fiselor AML.</summary>
public sealed record DepreciationRunListItemDto(long Id, DateOnly PeriodMonth, string? Number, byte Status, string BookAmount, string TaxAmount,
    string IfrsAmount, string SurplusAmount, int AssetCount, int ExceptionCount, DateTime GeneratedAt, DateTime? ValidatedAt);

public sealed record DepreciationRunListRecord(long Id, DateOnly PeriodMonth, string? Number, byte Status, decimal BookAmount, decimal TaxAmount,
    decimal IfrsAmount, decimal SurplusAmount, int AssetCount, int ExceptionCount, DateTime GeneratedAt, DateTime? ValidatedAt);

/// <summary>Portul fiselor AML (fa.usp_DepreciationRun_*). Erorile SQL: 65255 luna validata, 65260 anularea altui document decat ciorna.</summary>
public interface IDepreciationRunStore
{
    Task<long> GenerateAsync(int companyId, int userId, DateOnly periodMonth, int transactionTypeId, DepreciationRunOrigin origin, CancellationToken ct);

    Task<DepreciationRunData> SimulateAsync(int companyId, int userId, DateOnly periodMonth, CancellationToken ct);

    Task<DepreciationRunData?> GetAsync(int companyId, long id, CancellationToken ct);

    Task<IReadOnlyList<DepreciationRunListRecord>> ListAsync(int companyId, int? year, CancellationToken ct);

    Task<byte[]> CancelAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct);
}

/// <summary>Fisele AML ale firmei, cele mai noi intai.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.DepreciationView)]
public sealed record GetDepreciationRuns(int? Year = null) : IQuery<IReadOnlyList<DepreciationRunListItemDto>>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.DepreciationView)]
public sealed record GetDepreciationRun(long Id) : IQuery<DepreciationRunDto>;

/// <summary>Ce ar calcula luna, fara sa scrie nimic (nici planurile lipsa).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.DepreciationView)]
public sealed record SimulateDepreciation(DateOnly PeriodMonth) : IQuery<DepreciationRunDto>;

/// <summary>Genereaza (sau regenereaza) ciorna lunii; intoarce Id-ul ei.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.DepreciationGenerate)]
[Audited("FixedAssets.DepreciationRun.Generate")]
public sealed record GenerateDepreciationRun(DateOnly PeriodMonth) : ICommand<long>;

/// <summary>Anuleaza ciorna; luna poate primi o ciorna noua.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.DepreciationGenerate)]
[Audited("FixedAssets.DepreciationRun.Cancel")]
public sealed record CancelDepreciationRun(long Id, byte[] RowVersion) : ICommand<byte[]>;

internal sealed class GetDepreciationRunsValidator : AbstractValidator<GetDepreciationRuns>
{
    public GetDepreciationRunsValidator() =>
        RuleFor(x => x.Year).InclusiveBetween(1990, 2999).When(x => x.Year is not null).WithName("year").WithMessage("Anul nu este valid.");
}

internal sealed class SimulateDepreciationValidator : AbstractValidator<SimulateDepreciation>
{
    public SimulateDepreciationValidator() => RuleFor(x => x.PeriodMonth).Must(DepreciationRunRules.IsMonth).WithName("periodMonth")
        .WithMessage(DepreciationRunRules.MonthMessage);
}

internal sealed class GenerateDepreciationRunValidator : AbstractValidator<GenerateDepreciationRun>
{
    public GenerateDepreciationRunValidator() => RuleFor(x => x.PeriodMonth).Must(DepreciationRunRules.IsMonth).WithName("periodMonth")
        .WithMessage(DepreciationRunRules.MonthMessage);
}

internal sealed class CancelDepreciationRunValidator : AbstractValidator<CancelDepreciationRun>
{
    public CancelDepreciationRunValidator()
    {
        RuleFor(x => x.Id).GreaterThan(0).WithName("id");
        RuleFor(x => x.RowVersion).NotEmpty().WithName("rowVersion");
    }
}

internal static class DepreciationRunRules
{
    public const string MonthMessage = "Luna se dă prin prima zi a lunii.";

    public static bool IsMonth(DateOnly month) => month.Day == 1 && month.Year is >= 1990 and <= 2999;

    public static DepreciationRunDto ToDto(DepreciationRunData data)
    {
        var h = data.Header;
        return new DepreciationRunDto(h.Id, h.PeriodMonth, h.Number, h.Status, Money(h.BookAmount), Money(h.TaxAmount), Money(h.IfrsAmount), Money(h.SurplusAmount),
            h.AssetCount, h.GeneratedBy, h.GeneratedAt, h.ValidatedAt, h.ReversalDate, h.ReversalReason, h.RowVersion,
            [.. data.Aggregates.Select(a => new DepreciationRunAggregateDto(a.BookCode, a.AssetGroupId, a.AssetGroupCode, a.AssetGroupName, a.CostCenterId,
                a.CostCenterCode, a.LineKind, Money(a.Amount), a.Lines))],
            data.Exceptions,
            [.. data.CatchUps.Select(c => new DepreciationCatchUpDto(c.AssetId, c.InventoryNumber, c.Name, c.BookCode, c.PlanMonth, Money(c.Amount), c.Reason))]);
    }

    public static string Money(decimal value) => RegisterMoney.Text(value, true)!;
}

internal sealed class DepreciationRunHandlers(IDepreciationRunStore store, DepreciationPlanService plans, ITransactionTypeService transactions,
    IAccountingPeriodGuard periods, ICurrentContext context, IAuditScope audit)
    : IQueryHandler<GetDepreciationRuns, IReadOnlyList<DepreciationRunListItemDto>>, IQueryHandler<GetDepreciationRun, DepreciationRunDto>,
      IQueryHandler<SimulateDepreciation, DepreciationRunDto>, ICommandHandler<GenerateDepreciationRun, long>, ICommandHandler<CancelDepreciationRun, byte[]>
{
    public async Task<IReadOnlyList<DepreciationRunListItemDto>> Handle(GetDepreciationRuns request, CancellationToken cancellationToken)
    {
        var rows = await store.ListAsync(context.CompanyId, request.Year, cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(r => new DepreciationRunListItemDto(r.Id, r.PeriodMonth, r.Number, r.Status, DepreciationRunRules.Money(r.BookAmount),
            DepreciationRunRules.Money(r.TaxAmount), DepreciationRunRules.Money(r.IfrsAmount), DepreciationRunRules.Money(r.SurplusAmount), r.AssetCount,
            r.ExceptionCount, r.GeneratedAt, r.ValidatedAt))];
    }

    public async Task<DepreciationRunDto> Handle(GetDepreciationRun request, CancellationToken cancellationToken) =>
        DepreciationRunRules.ToDto(await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false)
            ?? throw ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Fișa de amortizare nu există în firma curentă."));

    public async Task<DepreciationRunDto> Handle(SimulateDepreciation request, CancellationToken cancellationToken) =>
        DepreciationRunRules.ToDto(await store.SimulateAsync(context.CompanyId, context.UserId, request.PeriodMonth, cancellationToken).ConfigureAwait(false));

    public async Task<long> Handle(GenerateDepreciationRun request, CancellationToken cancellationToken)
    {
        var accountingDate = request.PeriodMonth.AddMonths(1).AddDays(-1);
        if (!await periods.CanWriteAsync(context.CompanyId, accountingDate, PeriodWriteKind.SourceDocument, cancellationToken).ConfigureAwait(false))
        {
            throw ErpException.Conflict(DepreciationErrorCodes.RunPeriodClosed, $"Luna {request.PeriodMonth:MM.yyyy} este închisă; amortizarea ei nu se mai generează.");
        }

        var transaction = await ConstructionWorkflow.TransactionAsync(transactions, context.CompanyId, FixedAssetDocumentTypes.DepreciationRun,
            "Depreciation.Monthly", null, cancellationToken).ConfigureAwait(false);
        var completed = await plans.CompleteMissingAsync(cancellationToken).ConfigureAwait(false);
        var id = await store.GenerateAsync(context.CompanyId, context.UserId, request.PeriodMonth, transaction.Id, DepreciationRunOrigin.User, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("FixedAssets.DepreciationRun", id, new { request.PeriodMonth, CompletedPlans = completed });
        return id;
    }

    public async Task<byte[]> Handle(CancelDepreciationRun request, CancellationToken cancellationToken)
    {
        var version = await store.CancelAsync(context.CompanyId, context.UserId, request.Id, request.RowVersion, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.DepreciationRun", request.Id, null);
        return version;
    }
}

/// <summary>Codurile stabile ale erorilor M3 aruncate din aplicatie (aceleasi ca in harta erorilor SQL).</summary>
public static class DepreciationErrorCodes
{
    public const string RunPeriodClosed = "FA_RUN_PERIOD_CLOSED";
    public const string RunNotDraft = "FA_RUN_NOT_DRAFT";
}
