using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Register;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Domain;

namespace Erp.FixedAssets.Application.Depreciation;

// Planul de amortizare al fiselor (02.15 M3 3.1, regula 4; pasul M3.2): calculat in C# (DepreciationSchedule, rotunjirea firmei) si scris ca versiune
// noua prin fa.usp_DepreciationSchedule_Replace, in tranzactia documentului care il schimba (PIF, preluarea initiala, stornarea, M4).

/// <summary>Datele unui regim pentru plan (fa.usp_DepreciationPlan_Inputs).</summary>
public sealed record DepreciationPlanBookData(long AssetBookId, long AssetId, string BookCode, byte AssetStatus, byte Method, string? DegressiveCoefficients,
    decimal? AcceleratedFirstYearPct, bool SwitchToLinear, byte RoundingMode, byte StartConvention, short UsefulLifeMonths, short PriorDepreciationMonths,
    DateOnly? DepreciationStart, decimal SalvageValue, bool IsSuspended, decimal? UnitsTotal, decimal GrossValue, decimal AccumulatedDepreciation,
    decimal Impairment, int DepreciatedMonths, decimal UnitsUsed, DateOnly? LastDepreciatedMonth, DateOnly? OpeningMonth,
    IReadOnlyList<UsageMonth>? Readings = null, DateOnly? EffectiveMonth = null, decimal PlannedBeforeEffect = 0m, int? PlannedMonthsBeforeEffect = null);

/// <summary>Citirea unei luni pentru unitati produse (fa.AssetUsageReading, M3 3.3).</summary>
public sealed record UsageMonth(DateOnly PeriodMonth, decimal Units);

/// <summary>Versiunea noua a planului pe un regim: lunile de la <paramref name="FromMonth"/> inainte se inlocuiesc cu <paramref name="Rows"/>.</summary>
public sealed record DepreciationPlanReplacement(long AssetBookId, DateOnly FromMonth, IReadOnlyList<ScheduleRow> Rows);

/// <summary>O luna a planului curent pe regim, cu amortizarea realizata in luna (din jurnal).</summary>
public sealed record DepreciationScheduleRecord(string BookCode, DateOnly PeriodMonth, short MonthNo, int PlanVersion, decimal OpeningNet, decimal Amount,
    decimal ClosingNet, byte MethodPhase, bool IsSuspended, decimal? Units, decimal? Realized);

/// <summary>O versiune a planului pe regim: lunile, suma, documentul care a produs-o.</summary>
public sealed record DepreciationPlanVersionRecord(string BookCode, int PlanVersion, DateOnly FromMonth, DateOnly ToMonth, int Months, decimal Amount,
    DateTime CreatedAt, string? SourceDocumentType, long? SourceDocumentId, bool HasCurrentRows);

/// <summary>Portul planului (fa.usp_DepreciationPlan_Inputs, fa.usp_DepreciationSchedule_Replace, _Get). Eroarea SQL 65257: regim sau luni invalide.</summary>
public interface IDepreciationPlanStore
{
    /// <summary>
    /// Datele regimurilor; cu <paramref name="effectiveMonth"/> (operatiile M4), si suma planului curent dintre prima luna neamortizata si luna efectului.
    /// </summary>
    Task<IReadOnlyList<DepreciationPlanBookData>> InputsAsync(int companyId, IReadOnlyCollection<long> assetIds, bool onlyMissing, CancellationToken ct,
        DateOnly? effectiveMonth = null);

    Task<int> ReplaceAsync(int companyId, int userId, IReadOnlyList<DepreciationPlanReplacement> plans, string? sourceDocumentType, long? sourceDocumentId,
        CancellationToken ct);

    Task<(IReadOnlyList<DepreciationScheduleRecord> Rows, IReadOnlyList<DepreciationPlanVersionRecord> Versions)> GetAsync(int companyId, long assetId,
        CancellationToken ct);
}

/// <summary>
/// Calculul si scrierea planului (M3 3.1): pentru fiecare regim, versiunea noua incepe din luna urmatoare ultimei luni amortizate (sau din luna de
/// inceput, dupa lunile amortizate inainte de preluarea initiala) si imparte valoarea amortizabila ramasa (brut − amortizare − depreciere − valoarea
/// reziduala) pe lunile ramase din durata. Fisele care nu se amortizeaza (in curs de PIF, ieșite, amortizate complet), regimurile suspendate si
/// metoda fara amortizare raman fara plan de la acea luna. Pe unitati produse planul are cate o luna pe citire (M3.3).
/// </summary>
public sealed class DepreciationPlanService(IDepreciationPlanStore store, IPrecisionService precision, ICurrentContext context)
{
    /// <summary>Luna folosita pentru regimurile fara luna de inceput (fisa scoasa din functiune): golește tot planul curent.</summary>
    private static readonly DateOnly Beginning = new(1900, 1, 1);

    /// <summary>
    /// Recalculeaza planul regimurilor fiselor date, ca versiune noua legata de documentul sursa; cu <paramref name="unitsOnly"/>, numai regimurile pe
    /// unitati produse (dupa salvarea citirilor).
    /// </summary>
    /// <remarks>
    /// Cu <paramref name="effectiveMonth"/> (operatiile M4, decizia 3 a detalierii M4), versiunea noua incepe din luna efectului: lunile planului curent
    /// dinaintea ei raman, iar valoarea si lunile lor se scad din cele ramase.
    /// </remarks>
    public async Task<int> RebuildAsync(IReadOnlyCollection<long> assetIds, string? sourceDocumentType, long? sourceDocumentId, CancellationToken ct,
        bool unitsOnly = false, DateOnly? effectiveMonth = null)
    {
        ArgumentNullException.ThrowIfNull(assetIds);
        if (assetIds.Count == 0)
        {
            return 0;
        }

        var inputs = await store.InputsAsync(context.CompanyId, assetIds, onlyMissing: false, ct, effectiveMonth).ConfigureAwait(false);
        if (unitsOnly)
        {
            inputs = [.. inputs.Where(i => i.Method == (byte)DepreciationMethod.UnitsOfProduction)];
        }

        return await WriteAsync(inputs, sourceDocumentType, sourceDocumentId, ct).ConfigureAwait(false);
    }

    /// <summary>Scrie planul regimurilor in functiune fara plan curent (fisele puse in functiune inainte de M3). Intoarce regimurile completate.</summary>
    public async Task<int> CompleteMissingAsync(CancellationToken ct)
    {
        var inputs = await store.InputsAsync(context.CompanyId, [], onlyMissing: true, ct).ConfigureAwait(false);
        await WriteAsync(inputs, null, null, ct).ConfigureAwait(false);
        return inputs.Count;
    }

    private async Task<int> WriteAsync(IReadOnlyList<DepreciationPlanBookData> inputs, string? sourceDocumentType, long? sourceDocumentId, CancellationToken ct)
    {
        if (inputs.Count == 0)
        {
            return 0;
        }

        var info = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        decimal Round(decimal value) => precision.RoundAmount(value, info);
        var plans = inputs.Select(i => Plan(i, Round)).ToList();
        return plans.Count == 0
            ? 0
            : await store.ReplaceAsync(context.CompanyId, context.UserId, plans, sourceDocumentType, sourceDocumentId, ct).ConfigureAwait(false);
    }

    /// <summary>Versiunea noua a unui regim; pe unitati produse, din citirile lunilor neamortizate (M3 3.3).</summary>
    public static DepreciationPlanReplacement Plan(DepreciationPlanBookData book, Func<decimal, decimal> round)
    {
        ArgumentNullException.ThrowIfNull(book);
        var method = (DepreciationMethod)book.Method;
        if (book.DepreciationStart is not { } start || book.AssetStatus is not (2 or 3))
        {
            return new DepreciationPlanReplacement(book.AssetBookId, book.LastDepreciatedMonth?.AddMonths(1) ?? Beginning, []);
        }

        var from = FirstPlanMonth(book, start);
        var remainingValue = book.GrossValue - book.AccumulatedDepreciation - book.Impairment - book.SalvageValue;
        var skipped = 0;
        if (book.EffectiveMonth is { } effect && effect > from && method != DepreciationMethod.UnitsOfProduction)
        {
            // Lunile dintre prima luna neamortizata si luna efectului pastreaza planul curent; versiunea noua continua dupa ele. Numai lunile cu rata
            // consuma durata: cele suspendate in conservare (fara rand in plan) o prelungesc (M4 3.3).
            skipped = book.PlannedMonthsBeforeEffect ?? (((effect.Year - from.Year) * 12) + effect.Month - from.Month);
            remainingValue -= book.PlannedBeforeEffect;
            from = effect;
        }

        if (method == DepreciationMethod.None || book.IsSuspended || remainingValue <= 0m)
        {
            return new DepreciationPlanReplacement(book.AssetBookId, from, []);
        }

        if (method == DepreciationMethod.UnitsOfProduction)
        {
            return new DepreciationPlanReplacement(book.AssetBookId, from, UnitRows(book, start, from, remainingValue, round));
        }

        var elapsed = book.PriorDepreciationMonths + book.DepreciatedMonths + skipped;
        // Valoare ramasa dupa consumarea duratei (corectie de valoare tarzie): se amortizeaza in prima luna a versiunii.
        var remainingMonths = Math.Max(1, book.UsefulLifeMonths - elapsed);
        var input = new AssetBookPlanInput(
            new DepreciationPlanInput(method, remainingValue, remainingMonths, book.UsefulLifeMonths, book.DegressiveCoefficients, book.AcceleratedFirstYearPct,
                book.SwitchToLinear, book.RoundingMode, Math.Min(elapsed, Math.Max(0, book.UsefulLifeMonths - 1))),
            from, book.SalvageValue, HalfMonth: book.StartConvention == 3 && string.Equals(book.BookCode, AssetBooks.Ifrs, StringComparison.Ordinal));
        return new DepreciationPlanReplacement(book.AssetBookId, from, DepreciationSchedule.Build(input, round));
    }

    /// <summary>
    /// Planul pe unitati produse: cate un rand pe luna cu citire, de la prima luna neamortizata; cota = valoarea ramasa × unitatile lunii / unitatile
    /// ramase din estimare (dupa cele deja amortizate), deci ultima citire care atinge estimarea inchide valoarea. Lunile fara citire nu au rand.
    /// </summary>
    private static List<ScheduleRow> UnitRows(DepreciationPlanBookData book, DateOnly start, DateOnly from, decimal remainingValue,
        Func<decimal, decimal> round)
    {
        var rows = new List<ScheduleRow>();
        var remainingUnits = (book.UnitsTotal ?? 0m) - book.UnitsUsed;
        var net = remainingValue;
        foreach (var reading in (book.Readings ?? []).Where(r => r.PeriodMonth >= from).OrderBy(r => r.PeriodMonth))
        {
            var amount = DepreciationSchedule.UnitsAmount(net, reading.Units, remainingUnits, round);
            var monthNo = ((reading.PeriodMonth.Year - start.Year) * 12) + reading.PeriodMonth.Month - start.Month + 1;
            rows.Add(new ScheduleRow(reading.PeriodMonth, monthNo, net + book.SalvageValue, amount, net - amount + book.SalvageValue, DepreciationPhase.None,
                false, reading.Units));
            net -= amount;
            remainingUnits -= reading.Units;
        }

        return rows;
    }

    /// <summary>
    /// Prima luna a versiunii noi: dupa ultima luna amortizata; fara amortizare in program, luna de inceput, iar la preluarea initiala cu amortizare
    /// anterioara cel mai devreme luna urmatoare preluarii (lunile de dinainte sunt in amortizarea preluata).
    /// </summary>
    public static DateOnly FirstPlanMonth(DepreciationPlanBookData book, DateOnly start)
    {
        ArgumentNullException.ThrowIfNull(book);
        if (book.LastDepreciatedMonth is { } last)
        {
            return last.AddMonths(1) > start ? last.AddMonths(1) : start;
        }

        var from = start.AddMonths(book.PriorDepreciationMonths);
        return book.OpeningMonth is { } opening && opening.AddMonths(1) > from ? opening.AddMonths(1) : from;
    }
}

/// <summary>Planul unei fise pe regimuri (tab-ul „Plan de amortizare”, m3-02); sumele ca text, null fara dreptul de valori.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.DepreciationView)]
public sealed record GetAssetDepreciationPlan(long AssetId) : IQuery<AssetDepreciationPlanDto>;

public sealed record DepreciationScheduleRowDto(string BookCode, DateOnly PeriodMonth, short MonthNo, int PlanVersion, string? OpeningNet, string? Amount,
    string? ClosingNet, byte MethodPhase, bool IsSuspended, string? Units, string? Realized);

public sealed record DepreciationPlanVersionDto(string BookCode, int PlanVersion, DateOnly FromMonth, DateOnly ToMonth, int Months, string? Amount,
    DateTime CreatedAt, string? SourceDocumentType, long? SourceDocumentId, bool IsCurrent);

/// <summary>Totalul unui an de functionare pe regim (vederea anuala din m3-02), calculat pe server.</summary>
public sealed record DepreciationPlanYearDto(string BookCode, int OperatingYear, DateOnly FromMonth, DateOnly ToMonth, string? Amount);

public sealed record AssetDepreciationPlanDto(long AssetId, IReadOnlyList<DepreciationScheduleRowDto> Rows, IReadOnlyList<DepreciationPlanYearDto> Years,
    IReadOnlyList<DepreciationPlanVersionDto> Versions, bool ValuesVisible);

/// <summary>Completeaza planurile fiselor puse in functiune fara plan (bazele dinainte de M3); intoarce regimurile completate.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.DepreciationGenerate)]
[Audited("FixedAssets.Depreciation.CompletePlans")]
public sealed record CompleteDepreciationPlans : ICommand<int>;

internal sealed class DepreciationPlanHandlers(IDepreciationPlanStore store, DepreciationPlanService plans, ICurrentContext context, IAuditScope audit)
    : IQueryHandler<GetAssetDepreciationPlan, AssetDepreciationPlanDto>, ICommandHandler<CompleteDepreciationPlans, int>
{
    public async Task<AssetDepreciationPlanDto> Handle(GetAssetDepreciationPlan request, CancellationToken cancellationToken)
    {
        var (rows, versions) = await store.GetAsync(context.CompanyId, request.AssetId, cancellationToken).ConfigureAwait(false);
        var visible = context.HasPermission(FixedAssetsPermissions.AssetViewValues);
        string? M(decimal? value) => RegisterMoney.Text(value, visible);
        return new AssetDepreciationPlanDto(request.AssetId,
            [.. rows.Select(r => new DepreciationScheduleRowDto(r.BookCode, r.PeriodMonth, r.MonthNo, r.PlanVersion, M(r.OpeningNet), M(r.Amount),
                M(r.ClosingNet), r.MethodPhase, r.IsSuspended, r.Units?.ToString(System.Globalization.CultureInfo.InvariantCulture), M(r.Realized)))],
            [.. rows.GroupBy(r => (r.BookCode, Year: ((r.MonthNo - 1) / 12) + 1)).Select(g => new DepreciationPlanYearDto(g.Key.BookCode, g.Key.Year,
                g.Min(r => r.PeriodMonth), g.Max(r => r.PeriodMonth), M(g.Sum(r => r.Amount))))],
            [.. versions.Select(v => new DepreciationPlanVersionDto(v.BookCode, v.PlanVersion, v.FromMonth, v.ToMonth, v.Months, M(v.Amount), v.CreatedAt,
                v.SourceDocumentType, v.SourceDocumentId, v.HasCurrentRows))],
            visible);
    }

    public async Task<int> Handle(CompleteDepreciationPlans request, CancellationToken cancellationToken)
    {
        var count = await plans.CompleteMissingAsync(cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.Depreciation", null, new { CompletedBooks = count });
        return count;
    }
}
