using System.Globalization;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Contracts.Periods;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Application.Constructions;
using Erp.FixedAssets.Application.Register;
using Erp.FixedAssets.Contracts;
using FluentValidation;

namespace Erp.FixedAssets.Application.Depreciation;

// Fisa de amortizare lunara AML, ciorna (02.15 M3 3.2; pasul M3.4, ecranul m3-01): generarea set-based din planurile curente (completate intai pentru
// fisele fara plan), regenerarea ciornei, anularea si simularea fara scriere. Validarea (numarul, jurnalul, starea 4, AmortizareCalculata) si stornarea
// (jurnalul inversat, AmortizareStornata, ciorna noua) sunt din pasul M3.5.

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

/// <summary>Suma pe regim, grupa, centru de cost si fel (REGULAR, CATCH_UP, SURPLUS_TRANSFER, GRANT_RELEASE).</summary>
public sealed record DepreciationRunAggregate(string BookCode, int AssetGroupId, string AssetGroupCode, string AssetGroupName, string? DepreciationAccountCode,
    int? CostCenterId,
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
    IReadOnlyList<DepreciationCatchUpDto> CatchUps)
{
    /// <summary>Pe grupe (m3-01): contul de amortizare, liniile BOOK, sumele pe regim si diferenta fiscal − contabil.</summary>
    public IReadOnlyList<DepreciationRunGroupDto> Groups { get; init; } = [];

    /// <summary>Pe centre de cost: sumele pe regim.</summary>
    public IReadOnlyList<DepreciationRunCostCenterDto> CostCenters { get; init; } = [];

    /// <summary>Nota care va rezulta (BOOK): creditul pe contul de amortizare al grupei, debitul pe cheltuiala modelului livrat.</summary>
    public IReadOnlyList<DepreciationNoteLineDto> Note { get; init; } = [];

    /// <summary>Reluarea 4753 / 4754 = 7584 a lunii (liniile GRANT_RELEASE, M7.8; plan 5.1, E17): totalul, ca text.</summary>
    public string GrantRelease { get; init; } = "0.00";

    /// <summary>Reluarea pe grupa si centru de cost (tab-ul „Reluare 475x” din m3-01).</summary>
    public IReadOnlyList<DepreciationGrantReleaseDto> GrantReleases { get; init; } = [];
}

public sealed record DepreciationGrantReleaseDto(int AssetGroupId, string Code, string Name, int? CostCenterId, string? CostCenterCode, int Lines, string Amount);

public sealed record DepreciationRunGroupDto(int AssetGroupId, string Code, string Name, string? Account, int Lines, string Book, string Tax, string Ifrs,
    string Difference);

public sealed record DepreciationRunCostCenterDto(int? CostCenterId, string? Code, int Lines, string Book, string Tax, string Ifrs);

public sealed record DepreciationNoteLineDto(string? CreditAccount, string Amount);

public sealed record DepreciationRunAggregateDto(string BookCode, int AssetGroupId, string AssetGroupCode, string AssetGroupName, string? DepreciationAccountCode,
    int? CostCenterId,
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

    /// <summary>fa.usp_DepreciationRun_Validate: 65251 luna anterioara nevalidata, 65252 exceptii blocante, 65260 nu e ciorna.</summary>
    Task<ValidatedDepreciationRun> ValidateAsync(int companyId, int userId, long id, byte[] rowVersion, string number, CancellationToken ct);

    /// <summary>fa.usp_DepreciationRun_Reverse: 65253 luna urmatoare validata, 65261 documentul nu e validat.</summary>
    Task<byte[]> ReverseAsync(int companyId, int userId, long id, byte[] rowVersion, string reason, CancellationToken ct);

    /// <summary>Componentele contarii (BOOK), pe grupa si centru de cost sau pe fisa, dupa DepreciationPostingDetail.</summary>
    Task<IReadOnlyList<DepreciationAccountingLine>> AccountingAsync(int companyId, long id, CancellationToken ct);
}

/// <summary>Rezultatul validarii: RowVersion si fisele amortizate complet.</summary>
public sealed record ValidatedDepreciationRun(byte[] RowVersion, IReadOnlyList<CompletedAsset> Completed);

public sealed record CompletedAsset(long AssetId, string InventoryNumber);

/// <summary>
/// O componenta a notei (regimul BOOK): Depreciation (6811 = 28xx), SurplusTransfer (105 = 1175, M4.4) sau GrantRelease (4753/4754 = 7584, M7.8, cu operatia
/// intrarii in OperationTypeCode).
/// </summary>
public sealed record DepreciationAccountingLine(string Component, int AssetGroupId, int? CostCenterId, long? AssetId, string? InventoryNumber, decimal Amount,
    string? AccountAnalytic, string? OperationTypeCode);

/// <summary>Stornarea: RowVersion-ul documentului stornat si Id-ul ciornei noi a lunii.</summary>
public sealed record ReversedDepreciationRun(byte[] RowVersion, long DraftId);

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

/// <summary>Valideaza ciorna: numarul AML, jurnalul pe toate regimurile, fisele terminate, nota (AmortizareCalculata).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.DepreciationValidate)]
[Audited("FixedAssets.DepreciationRun.Validate")]
public sealed record ValidateDepreciationRun(long Id, byte[] RowVersion) : ICommand<byte[]>;

/// <summary>Storneaza documentul validat al lunii (luna deschisa, fara luna urmatoare validata) si genereaza ciorna noua.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.DepreciationReverse)]
[Audited("FixedAssets.DepreciationRun.Reverse")]
public sealed record ReverseDepreciationRun(long Id, string Reason, byte[] RowVersion) : ICommand<ReversedDepreciationRun>;

/// <summary>
/// Jobul lunar (M1 3.11 DepreciationRunDay; pasul M3.6), pe firma curenta in contextul de sistem: din ziua setata a lunii, ciorna lunii anterioare, o
/// singura data (nimic daca luna are deja un document, oricare ar fi starea lui, daca ziua e 0 sau luna e inchisa). Intoarce Id-ul ciornei sau null.
/// </summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.DepreciationGenerate)]
[Audited("FixedAssets.DepreciationRun.Scheduled")]
public sealed record RunScheduledDepreciation(DateOnly Today) : ICommand<long?>;

internal sealed class ValidateDepreciationRunValidator : AbstractValidator<ValidateDepreciationRun>
{
    public ValidateDepreciationRunValidator()
    {
        RuleFor(x => x.Id).GreaterThan(0).WithName("id");
        RuleFor(x => x.RowVersion).NotEmpty().WithName("rowVersion");
    }
}

internal sealed class ReverseDepreciationRunValidator : AbstractValidator<ReverseDepreciationRun>
{
    public ReverseDepreciationRunValidator()
    {
        RuleFor(x => x.Id).GreaterThan(0).WithName("id");
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500).WithName("reason").WithMessage("Scrieți motivul stornării (cel mult 500 de caractere).");
        RuleFor(x => x.RowVersion).NotEmpty().WithName("rowVersion");
    }
}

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

    /// <summary>Data contabila a fisei: ultima zi a lunii.</summary>
    public static DateOnly AccountingDate(DateOnly periodMonth) => periodMonth.AddMonths(1).AddDays(-1);

    public static DepreciationRunDto ToDto(DepreciationRunData data)
    {
        var h = data.Header;
        return new DepreciationRunDto(h.Id, h.PeriodMonth, h.Number, h.Status, Money(h.BookAmount), Money(h.TaxAmount), Money(h.IfrsAmount), Money(h.SurplusAmount),
            h.AssetCount, h.GeneratedBy, h.GeneratedAt, h.ValidatedAt, h.ReversalDate, h.ReversalReason, h.RowVersion,
            [.. data.Aggregates.Select(a => new DepreciationRunAggregateDto(a.BookCode, a.AssetGroupId, a.AssetGroupCode, a.AssetGroupName, a.DepreciationAccountCode, a.CostCenterId,
                a.CostCenterCode, a.LineKind, Money(a.Amount), a.Lines))],
            data.Exceptions,
            [.. data.CatchUps.Select(c => new DepreciationCatchUpDto(c.AssetId, c.InventoryNumber, c.Name, c.BookCode, c.PlanMonth, Money(c.Amount), c.Reason))])
        {
            Groups = [.. data.Aggregates.GroupBy(a => (a.AssetGroupId, a.AssetGroupCode, a.AssetGroupName, a.DepreciationAccountCode))
                .OrderBy(g => g.Key.AssetGroupCode, StringComparer.Ordinal)
                .Select(g => new DepreciationRunGroupDto(g.Key.AssetGroupId, g.Key.AssetGroupCode, g.Key.AssetGroupName, g.Key.DepreciationAccountCode,
                    Lines(g, AssetBooks.Book), Money(Sum(g, AssetBooks.Book)), Money(Sum(g, AssetBooks.Tax)), Money(Sum(g, AssetBooks.Ifrs)),
                    Money(Sum(g, AssetBooks.Tax) - Sum(g, AssetBooks.Book))))],
            CostCenters = [.. data.Aggregates.GroupBy(a => (a.CostCenterId, a.CostCenterCode))
                .OrderBy(g => g.Key.CostCenterCode ?? "\uffff", StringComparer.Ordinal)
                .Select(g => new DepreciationRunCostCenterDto(g.Key.CostCenterId, g.Key.CostCenterCode, Lines(g, AssetBooks.Book), Money(Sum(g, AssetBooks.Book)),
                    Money(Sum(g, AssetBooks.Tax)), Money(Sum(g, AssetBooks.Ifrs))))],
            Note = [.. data.Aggregates.Where(a => a.BookCode == AssetBooks.Book && IsDepreciation(a))
                .GroupBy(a => a.DepreciationAccountCode).OrderBy(g => g.Key ?? "\uffff", StringComparer.Ordinal)
                .Select(g => new DepreciationNoteLineDto(g.Key, Money(g.Sum(a => a.Amount))))],
            GrantRelease = Money(data.Aggregates.Where(IsGrantRelease).Sum(a => a.Amount)),
            GrantReleases = [.. data.Aggregates.Where(IsGrantRelease)
                .GroupBy(a => (a.AssetGroupId, a.AssetGroupCode, a.AssetGroupName, a.CostCenterId, a.CostCenterCode))
                .OrderBy(g => g.Key.AssetGroupCode, StringComparer.Ordinal).ThenBy(g => g.Key.CostCenterCode ?? "\uffff", StringComparer.Ordinal)
                .Select(g => new DepreciationGrantReleaseDto(g.Key.AssetGroupId, g.Key.AssetGroupCode, g.Key.AssetGroupName, g.Key.CostCenterId, g.Key.CostCenterCode,
                    g.Sum(a => a.Lines), Money(g.Sum(a => a.Amount))))],
        };
    }

    /// <summary>Reluarea subventiilor si a plusurilor (GRANT_RELEASE, numai pe BOOK).</summary>
    private static bool IsGrantRelease(DepreciationRunAggregate a) => a.BookCode == AssetBooks.Book && a.LineKind == "GRANT_RELEASE";

    private static decimal Sum(IEnumerable<DepreciationRunAggregate> rows, string book) =>
        rows.Where(a => a.BookCode == book && IsDepreciation(a)).Sum(a => a.Amount);

    private static int Lines(IEnumerable<DepreciationRunAggregate> rows, string book) =>
        rows.Where(a => a.BookCode == book && IsDepreciation(a)).Sum(a => a.Lines);

    /// <summary>Liniile de amortizare (REGULAR, CATCH_UP), fara transferul surplusului si reluarea subventiilor (M7.8).</summary>
    private static bool IsDepreciation(DepreciationRunAggregate a) => a.LineKind is "REGULAR" or "CATCH_UP";

    public static string Money(decimal value) => RegisterMoney.Text(value, true)!;
}

internal sealed class DepreciationRunHandlers(IDepreciationRunStore store, DepreciationPlanService plans, ITransactionTypeService transactions,
    IAccountingPeriodGuard periods, INumberSeriesService numbers, IOutbox outbox, IFixedAssetConfigurationStore configuration, ICurrentContext context,
    IAuditScope audit)
    : IQueryHandler<GetDepreciationRuns, IReadOnlyList<DepreciationRunListItemDto>>, IQueryHandler<GetDepreciationRun, DepreciationRunDto>,
      IQueryHandler<SimulateDepreciation, DepreciationRunDto>, ICommandHandler<GenerateDepreciationRun, long>, ICommandHandler<CancelDepreciationRun, byte[]>,
      ICommandHandler<ValidateDepreciationRun, byte[]>, ICommandHandler<ReverseDepreciationRun, ReversedDepreciationRun>,
      ICommandHandler<RunScheduledDepreciation, long?>
{
    public async Task<long?> Handle(RunScheduledDepreciation request, CancellationToken cancellationToken)
    {
        var settings = await configuration.GetSettingsAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        if (settings is null || settings.DepreciationRunDay == 0 || request.Today.Day < settings.DepreciationRunDay)
        {
            return null;
        }

        var month = new DateOnly(request.Today.Year, request.Today.Month, 1).AddMonths(-1);
        var existing = await store.ListAsync(context.CompanyId, month.Year, cancellationToken).ConfigureAwait(false);
        if (existing.Any(r => r.PeriodMonth == month) || !await IsOpenAsync(month, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var (id, completed) = await GenerateAsync(month, DepreciationRunOrigin.Job, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.DepreciationRun", id, new { PeriodMonth = month, Scheduled = true, CompletedPlans = completed });
        return id;
    }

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
        if (!await IsOpenAsync(request.PeriodMonth, cancellationToken).ConfigureAwait(false))
        {
            throw ErpException.Conflict(DepreciationErrorCodes.RunPeriodClosed, $"Luna {request.PeriodMonth:MM.yyyy} este închisă; amortizarea ei nu se mai generează.");
        }

        var (id, completed) = await GenerateAsync(request.PeriodMonth, DepreciationRunOrigin.User, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.DepreciationRun", id, new { request.PeriodMonth, CompletedPlans = completed });
        return id;
    }

    public async Task<byte[]> Handle(ValidateDepreciationRun request, CancellationToken cancellationToken)
    {
        var run = (await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false))?.Header
            ?? throw ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Fișa de amortizare nu există în firma curentă.");
        if (!await IsOpenAsync(run.PeriodMonth, cancellationToken).ConfigureAwait(false))
        {
            throw ErpException.Conflict(DepreciationErrorCodes.RunPeriodClosed, $"Luna {run.PeriodMonth:MM.yyyy} este închisă; amortizarea ei nu se mai validează.");
        }

        var date = DepreciationRunRules.AccountingDate(run.PeriodMonth);
        var number = await numbers.NextAsync(context.CompanyId, FixedAssetDocumentTypes.DepreciationRun, date, cancellationToken).ConfigureAwait(false);
        var posted = await store.ValidateAsync(context.CompanyId, context.UserId, request.Id, request.RowVersion, number.Formatted, cancellationToken)
            .ConfigureAwait(false);
        var accounting = await AccountingAsync(request.Id, number.Formatted, date, reversal: false, cancellationToken).ConfigureAwait(false);
        await outbox.EnqueueAsync(new AmortizareCalculata(request.Id, number.Formatted, run.PeriodMonth, date, run.BookAmount, run.TaxAmount, run.IfrsAmount,
            run.SurplusAmount)
        {
            CompanyId = context.CompanyId, CorrelationId = context.CorrelationId, Accounting = accounting,
        }, cancellationToken).ConfigureAwait(false);
        foreach (var asset in posted.Completed)
        {
            await outbox.EnqueueAsync(new MijlocFixAmortizatComplet(asset.AssetId, asset.InventoryNumber, run.PeriodMonth, request.Id)
            {
                CompanyId = context.CompanyId, CorrelationId = context.CorrelationId,
            }, cancellationToken).ConfigureAwait(false);
        }

        audit.Describe("FixedAssets.DepreciationRun", request.Id, new { Number = number.Formatted, run.PeriodMonth, Completed = posted.Completed.Count });
        return posted.RowVersion;
    }

    public async Task<ReversedDepreciationRun> Handle(ReverseDepreciationRun request, CancellationToken cancellationToken)
    {
        var run = (await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false))?.Header
            ?? throw ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Fișa de amortizare nu există în firma curentă.");
        if (!await IsOpenAsync(run.PeriodMonth, cancellationToken).ConfigureAwait(false))
        {
            throw ErpException.Conflict(DepreciationErrorCodes.RunReverseBlocked,
                $"Luna {run.PeriodMonth:MM.yyyy} este închisă; corecția merge ca recuperare în prima lună deschisă.");
        }

        var reason = request.Reason.Trim();
        var version = await store.ReverseAsync(context.CompanyId, context.UserId, request.Id, request.RowVersion, reason, cancellationToken)
            .ConfigureAwait(false);
        var date = DepreciationRunRules.AccountingDate(run.PeriodMonth);
        var number = run.Number ?? string.Empty;
        var accounting = await AccountingAsync(request.Id, number, date, reversal: true, cancellationToken).ConfigureAwait(false);
        await outbox.EnqueueAsync(new AmortizareStornata(request.Id, number, run.PeriodMonth, date, -run.BookAmount, -run.TaxAmount, -run.IfrsAmount,
            -run.SurplusAmount, reason)
        {
            CompanyId = context.CompanyId, CorrelationId = context.CorrelationId, Accounting = accounting,
        }, cancellationToken).ConfigureAwait(false);

        // Ciorna noua a lunii (M3 3.4), in aceeasi tranzactie.
        var (draft, _) = await GenerateAsync(run.PeriodMonth, DepreciationRunOrigin.User, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.DepreciationRun", request.Id, new { Reversed = true, Number = number, Reason = reason, DraftId = draft });
        return new ReversedDepreciationRun(version, draft);
    }

    private Task<bool> IsOpenAsync(DateOnly periodMonth, CancellationToken ct) =>
        periods.CanWriteAsync(context.CompanyId, DepreciationRunRules.AccountingDate(periodMonth), PeriodWriteKind.SourceDocument, ct);

    private async Task<(long Id, int CompletedPlans)> GenerateAsync(DateOnly periodMonth, DepreciationRunOrigin origin, CancellationToken ct)
    {
        var transaction = await ConstructionWorkflow.TransactionAsync(transactions, context.CompanyId, FixedAssetDocumentTypes.DepreciationRun,
            "Depreciation.Monthly", null, ct).ConfigureAwait(false);
        var completed = await plans.CompleteMissingAsync(ct).ConfigureAwait(false);
        var id = await store.GenerateAsync(context.CompanyId, context.UserId, periodMonth, transaction.Id, origin, ct).ConfigureAwait(false);
        return (id, completed);
    }

    /// <summary>Blocul de contare (numai BOOK): componentele Depreciation si SurplusTransfer pe grupa si centru de cost sau pe fisa; la stornare cu semn opus.</summary>
    private async Task<AccountingPayload> AccountingAsync(long id, string number, DateOnly date, bool reversal, CancellationToken ct)
    {
        var lines = await store.AccountingAsync(context.CompanyId, id, ct).ConfigureAwait(false);
        var sign = reversal ? -1m : 1m;
        var components = lines.Select((l, i) => new AccountingComponent(l.Component, sign * l.Amount, sign * l.Amount)
        {
            AssetGroupId = l.AssetGroupId, CostCenterId = l.CostCenterId, AssetId = l.AssetId, InventoryNumber = l.InventoryNumber,
            SourceLineRef = (i + 1).ToString(CultureInfo.InvariantCulture), AccountAnalytic = l.AccountAnalytic ?? string.Empty,
            OperationTypeCode = l.OperationTypeCode,
        }).ToList();
        return new AccountingPayload(FixedAssetDocumentTypes.DepreciationRun, number, date, date, "RON", 1m, [], components)
        {
            SourceModule = FixedAssetsModule.Code, DocumentId = id, IsReversal = reversal, ReversedDocumentId = reversal ? id : null,
        };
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
    public const string RunReverseBlocked = "FA_RUN_REVERSE_BLOCKED";
}
