using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Register;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Domain;
using FluentValidation;

namespace Erp.FixedAssets.Application.Depreciation;

// Proiectia amortizarii (02.15 M3 3.7; pasul M3.8, ecranul m3-05): lunile planurilor curente si, optional, planul calculat al investitiilor in curs din
// data PIF estimata, pe profilul si durata grupei tinte, cu valoarea nedecontata. Doar citire; sumele pe ani si grupe se calculeaza aici (UI-05).

/// <summary>Suma planurilor curente pe luna, grupa si centru de cost (fa.usp_DepreciationForecast, primul set).</summary>
public sealed record ForecastPlanRow(DateOnly PeriodMonth, int AssetGroupId, string AssetGroupCode, string AssetGroupName, int? CostCenterId,
    string? CostCenterCode, decimal Amount);

/// <summary>O investitie in curs deschisa (cu sau fara data PIF estimata) si datele grupei tinte pe regim (al doilea set).</summary>
public sealed record ForecastConstruction(long ConstructionId, string Number, string Name, DateOnly? EstimatedCommissioningDate, decimal OpenAmount,
    int AssetGroupId, string AssetGroupCode, string AssetGroupName, short? DefaultLifeMonths, decimal? MinLifeYears, decimal? MaxLifeYears, byte Method,
    string? DegressiveCoefficients, decimal? AcceleratedFirstYearPct, bool SwitchToLinear, byte RoundingMode, byte StartConvention);

/// <summary>Portul proiectiei (fa.usp_DepreciationForecast, fa.usp_Construction_SetEstimatedCommissioning; 65120 investitia nu mai e deschisa).</summary>
public interface IDepreciationForecastStore
{
    Task<(IReadOnlyList<ForecastPlanRow> Plans, IReadOnlyList<ForecastConstruction> Constructions)> LoadAsync(int companyId, string bookCode,
        DateOnly fromMonth, DateOnly toMonth, CancellationToken ct);

    Task SetEstimatedCommissioningAsync(int companyId, int userId, long constructionId, DateOnly? date, CancellationToken ct);
}

/// <summary>O luna proiectata, cu sursa: planul fiselor sau investitia in curs.</summary>
public sealed record ForecastLine(DateOnly PeriodMonth, int AssetGroupId, string AssetGroupCode, string AssetGroupName, int? CostCenterId,
    string? CostCenterCode, bool FromConstruction, decimal Amount);

/// <summary>Planul calculat al unei investitii: prima luna, suma in orizont; fara data estimata sau fara durata (grupa si clasa fara durata propusa) nu se proiecteaza.</summary>
public sealed record ForecastConstructionResult(ForecastConstruction Construction, DateOnly? FirstMonth, decimal AmountInHorizon, bool MissingLife);

/// <summary>Calculul proiectiei, folosit de ecran si de celelalte module prin IDepreciationForecast.</summary>
public sealed class DepreciationForecastService(IDepreciationForecastStore store, IPrecisionService precision) : IDepreciationForecast
{
    public async Task<IReadOnlyList<DepreciationForecastRowDto>> ForecastAsync(DepreciationForecastRequestDto request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (lines, _) = await ComputeAsync(request.CompanyId, request.FromMonth, request.Months, request.BookCode, request.IncludeConstructionInProgress, ct)
            .ConfigureAwait(false);
        return [.. lines.GroupBy(l => (l.PeriodMonth, l.AssetGroupId, l.CostCenterId))
            .Select(g => new DepreciationForecastRowDto(g.Key.PeriodMonth, g.Key.AssetGroupId, g.Key.CostCenterId, g.Sum(l => l.Amount)))
            .OrderBy(r => r.PeriodMonth).ThenBy(r => r.AssetGroupId)];
    }

    public async Task<(IReadOnlyList<ForecastLine> Lines, IReadOnlyList<ForecastConstructionResult> Constructions)> ComputeAsync(int companyId,
        DateOnly fromMonth, int months, string bookCode, bool includeConstructions, CancellationToken ct)
    {
        var from = new DateOnly(fromMonth.Year, fromMonth.Month, 1);
        var to = from.AddMonths(months - 1);
        var (plans, constructions) = await store.LoadAsync(companyId, bookCode, from, to, ct).ConfigureAwait(false);
        var lines = plans.Select(p => new ForecastLine(p.PeriodMonth, p.AssetGroupId, p.AssetGroupCode, p.AssetGroupName, p.CostCenterId, p.CostCenterCode,
            false, p.Amount)).ToList();
        var results = new List<ForecastConstructionResult>();
        if (!includeConstructions || constructions.Count == 0)
        {
            return (lines, results);
        }

        var info = await precision.ResolveAsync(companyId, null, null, ct).ConfigureAwait(false);
        decimal Round(decimal value) => precision.RoundAmount(value, info);
        foreach (var c in constructions)
        {
            if (c.EstimatedCommissioningDate is not { } estimated)
            {
                results.Add(new ForecastConstructionResult(c, null, 0m, MissingLife: false));
                continue;
            }

            var life = c.DefaultLifeMonths ?? FiscalRules.ProposedLifeMonths(string.Equals(bookCode, AssetBooks.Tax, StringComparison.Ordinal), c.MinLifeYears,
                c.MaxLifeYears);
            if (life is not { } months2 || months2 <= 0)
            {
                results.Add(new ForecastConstructionResult(c, null, 0m, MissingLife: true));
                continue;
            }

            var start = DepreciationSchedule.FirstDepreciatedMonth(estimated, c.StartConvention);
            var book = new DepreciationPlanBookData(0, 0, bookCode, 2, c.Method, c.DegressiveCoefficients, c.AcceleratedFirstYearPct, c.SwitchToLinear,
                c.RoundingMode, c.StartConvention, (short)months2, 0, start, 0m, false, null, c.OpenAmount, 0m, 0m, 0, 0m, null, null);
            var rows = DepreciationPlanService.Plan(book, Round).Rows.Where(r => r.PeriodMonth >= from && r.PeriodMonth <= to && r.Amount > 0m).ToList();
            lines.AddRange(rows.Select(r => new ForecastLine(r.PeriodMonth, c.AssetGroupId, c.AssetGroupCode, c.AssetGroupName, null, null, true, r.Amount)));
            results.Add(new ForecastConstructionResult(c, start, rows.Sum(r => r.Amount), MissingLife: false));
        }

        return (lines, results);
    }
}

/// <summary>Proiectia pentru ecranul m3-05: 1–5 ani de la luna data, pe regim, cu sau fara investitiile in curs.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ForecastView)]
public sealed record GetDepreciationForecast(DateOnly FromMonth, int Years, string BookCode, bool IncludeConstructions) : IQuery<DepreciationForecastDto>;

/// <summary>Planul fiselor existente pe grupa si an al proiectiei (1..N; text invariant); investitiile au randul lor in totaluri.</summary>
public sealed record ForecastGroupYearDto(int AssetGroupId, string Code, string Name, int Year, string Amount);

/// <summary>Pe luna (pentru export si grafic): planul fiselor, investitiile, totalul.</summary>
public sealed record ForecastMonthDto(DateOnly PeriodMonth, string Plan, string Construction, string Total);

/// <summary>Pe an al proiectiei (cele 12 luni de la Start; de la ianuarie = anul calendaristic), toate grupele.</summary>
public sealed record ForecastYearDto(int Year, DateOnly Start, DateOnly End, string Plan, string Construction, string Total);

/// <summary>O investitie in curs deschisa: data estimata, valoarea nedecontata, grupa tinta, prima luna si suma proiectata.</summary>
public sealed record ForecastConstructionDto(long ConstructionId, string Number, string Name, DateOnly? EstimatedCommissioningDate, string OpenAmount,
    string AssetGroupCode, DateOnly? FirstMonth, string AmountInHorizon, bool MissingLife);

public sealed record DepreciationForecastDto(DateOnly FromMonth, DateOnly ToMonth, string BookCode, IReadOnlyList<ForecastGroupYearDto> Groups,
    IReadOnlyList<ForecastYearDto> Years, IReadOnlyList<ForecastMonthDto> Months, IReadOnlyList<ForecastConstructionDto> Constructions);

/// <summary>Data PIF estimata a unei investitii in curs (numai pentru proiectie); null o scoate din proiectie.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ConstructionManage)]
[Audited("FixedAssets.Construction.EstimatedCommissioning")]
public sealed record SetConstructionEstimatedCommissioning(long Id, DateOnly? EstimatedCommissioningDate) : ICommand<long>;

internal sealed class GetDepreciationForecastValidator : AbstractValidator<GetDepreciationForecast>
{
    public GetDepreciationForecastValidator()
    {
        RuleFor(x => x.FromMonth).Must(m => m.Day == 1 && m.Year is >= 1990 and <= 2999).WithName("fromMonth").WithMessage("Luna se dă prin prima zi a lunii.");
        RuleFor(x => x.Years).InclusiveBetween(1, 5).WithName("years").WithMessage("Proiecția acoperă între 1 și 5 ani.");
        RuleFor(x => x.BookCode).Must(b => b is AssetBooks.Book or AssetBooks.Tax or AssetBooks.Ifrs).WithName("bookCode").WithMessage("Alegeți regimul.");
    }
}

internal sealed class SetConstructionEstimatedCommissioningValidator : AbstractValidator<SetConstructionEstimatedCommissioning>
{
    public SetConstructionEstimatedCommissioningValidator() => RuleFor(x => x.Id).GreaterThan(0).WithName("id");
}

internal sealed class DepreciationForecastHandlers(DepreciationForecastService forecast, IDepreciationForecastStore store, ICurrentContext context,
    IAuditScope audit)
    : IQueryHandler<GetDepreciationForecast, DepreciationForecastDto>, ICommandHandler<SetConstructionEstimatedCommissioning, long>
{
    public async Task<DepreciationForecastDto> Handle(GetDepreciationForecast request, CancellationToken cancellationToken)
    {
        var months = request.Years * 12;
        var (lines, constructions) = await forecast.ComputeAsync(context.CompanyId, request.FromMonth, months, request.BookCode, request.IncludeConstructions,
            cancellationToken).ConfigureAwait(false);
        static string Money(decimal value) => RegisterMoney.Text(value, true)!;
        static decimal Part(IEnumerable<ForecastLine> rows, bool construction) => rows.Where(l => l.FromConstruction == construction).Sum(l => l.Amount);
        // Anul proiectiei = cele 12 luni de la luna de inceput (anul 1, 2...), nu anul calendaristic.
        int Year(DateOnly month) => (((month.Year - request.FromMonth.Year) * 12) + month.Month - request.FromMonth.Month) / 12 + 1;

        var groups = lines.Where(l => !l.FromConstruction).GroupBy(l => (l.AssetGroupId, l.AssetGroupCode, l.AssetGroupName, Year: Year(l.PeriodMonth)))
            .OrderBy(g => g.Key.AssetGroupCode, StringComparer.Ordinal).ThenBy(g => g.Key.Year)
            .Select(g => new ForecastGroupYearDto(g.Key.AssetGroupId, g.Key.AssetGroupCode, g.Key.AssetGroupName, g.Key.Year, Money(g.Sum(l => l.Amount))));
        var years = Enumerable.Range(1, request.Years).Select(y =>
        {
            var rows = lines.Where(l => Year(l.PeriodMonth) == y).ToList();
            var start = request.FromMonth.AddMonths((y - 1) * 12);
            return new ForecastYearDto(y, start, start.AddMonths(11), Money(Part(rows, false)), Money(Part(rows, true)), Money(rows.Sum(l => l.Amount)));
        });
        var monthRows = Enumerable.Range(0, months).Select(i => request.FromMonth.AddMonths(i)).Select(m =>
        {
            var rows = lines.Where(l => l.PeriodMonth == m).ToList();
            return new ForecastMonthDto(m, Money(Part(rows, false)), Money(Part(rows, true)), Money(rows.Sum(l => l.Amount)));
        });
        return new DepreciationForecastDto(request.FromMonth, request.FromMonth.AddMonths(months - 1), request.BookCode, [.. groups], [.. years], [.. monthRows],
            [.. constructions.Select(c => new ForecastConstructionDto(c.Construction.ConstructionId, c.Construction.Number, c.Construction.Name,
                c.Construction.EstimatedCommissioningDate, Money(c.Construction.OpenAmount), c.Construction.AssetGroupCode, c.FirstMonth,
                Money(c.AmountInHorizon), c.MissingLife))]);
    }

    public async Task<long> Handle(SetConstructionEstimatedCommissioning request, CancellationToken cancellationToken)
    {
        await store.SetEstimatedCommissioningAsync(context.CompanyId, context.UserId, request.Id, request.EstimatedCommissioningDate, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("FixedAssets.Construction", request.Id, new { request.EstimatedCommissioningDate });
        return request.Id;
    }
}
