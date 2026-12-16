using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Application.Depreciation;
using Erp.FixedAssets.Domain;

namespace Erp.FixedAssets.Tests;

/// <summary>Planul datat al unui regim (02.15 M3 3.1, 4.2, 4.3).</summary>
public sealed class DepreciationScheduleTests
{
    private const string Coefficients = "2-5:1.5;5-10:2.0;10-:2.5";

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private static DateOnly M(int year, int month) => new(year, month, 1);

    [Fact]
    [Trait("Criteriu", "02.15-M3-A1")]
    public void For_10000_random_combinations_the_months_add_up_exactly_to_the_depreciable_value()
    {
        var random = new Random(20261210);
        for (var i = 0; i < 10_000; i++)
        {
            var method = (DepreciationMethod)random.Next(1, 4);
            var life = random.Next(method == DepreciationMethod.Degressive ? 24 : 1, 601);
            var value = random.Next(1, 100_000_000) / 100m;
            var elapsed = random.Next(0, 3) == 0 ? random.Next(0, life) : 0;
            var input = new AssetBookPlanInput(
                new DepreciationPlanInput(method, value, life - elapsed, life, Coefficients, random.Next(1, 51), RoundingMode: (byte)random.Next(1, 3),
                    ElapsedMonths: elapsed),
                M(2026, random.Next(1, 13)), HalfMonth: random.Next(0, 4) == 0);

            var rows = DepreciationSchedule.Build(input, Round);

            Assert.Equal(value, rows.Sum(r => r.Amount));
            Assert.All(rows, r => Assert.True(r.Amount >= 0m && r.Amount == Round(r.Amount), $"{method} {value} {life}: {r.Amount}"));
            Assert.Equal(0m, rows[^1].ClosingNet);
        }
    }

    [Fact]
    [Trait("Criteriu", "02.15-M3-A2")]
    public void Commissioning_on_28_March_starts_in_April_and_an_exit_on_1_September_includes_September()
    {
        var first = DepreciationSchedule.FirstDepreciatedMonth(new DateOnly(2026, 3, 28), 1);
        Assert.Equal(M(2026, 4), first);
        Assert.Equal(M(2026, 3), DepreciationSchedule.FirstDepreciatedMonth(new DateOnly(2026, 3, 28), 2));

        var last = DepreciationSchedule.LastDepreciatedMonth(new DateOnly(2026, 9, 1), 1);
        Assert.Equal(M(2026, 9), last);
        Assert.Equal(M(2026, 8), DepreciationSchedule.LastDepreciatedMonth(new DateOnly(2026, 9, 1), 2));

        var rows = DepreciationSchedule.Build(
            new AssetBookPlanInput(new DepreciationPlanInput(DepreciationMethod.Linear, 12_000m, 60, 60), first, LastMonth: last), Round);
        Assert.Equal(M(2026, 4), rows[0].PeriodMonth);
        Assert.Equal(M(2026, 9), rows[^1].PeriodMonth);
        Assert.Equal(6 * 200m, rows.Sum(r => r.Amount));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M3-A5")]
    public void A_life_change_at_month_20_from_96_to_120_spreads_the_remaining_value_at_779_per_month()
    {
        // MF 000412 (M3 4.2): 98.400 liniar pe 96 de luni, 1.025/luna; dupa 20 de luni raman 77.900 pe 100 de luni.
        var rows = DepreciationSchedule.Build(
            new AssetBookPlanInput(new DepreciationPlanInput(DepreciationMethod.Linear, 98_400m - (20 * 1_025m), 100, 120, ElapsedMonths: 20), M(2027, 9)),
            Round);

        Assert.Equal(100, rows.Count);
        Assert.All(rows, r => Assert.Equal(779.00m, r.Amount));
        Assert.Equal(21, rows[0].MonthNo);
        Assert.Equal(77_900m, rows[0].OpeningNet);
    }

    [Fact]
    public void Suspended_months_have_no_depreciation_and_extend_the_plan()
    {
        var suspended = new HashSet<DateOnly> { M(2026, 3), M(2026, 4) };
        var rows = DepreciationSchedule.Build(
            new AssetBookPlanInput(new DepreciationPlanInput(DepreciationMethod.Linear, 1_200m, 12, 12), M(2026, 1), SuspendedMonths: suspended), Round);

        Assert.Equal(14, rows.Count);
        Assert.Equal(M(2027, 2), rows[^1].PeriodMonth);
        Assert.All(rows.Where(r => r.IsSuspended), r => Assert.Equal(0m, r.Amount));
        Assert.Equal(2, rows.Count(r => r.IsSuspended));
        Assert.Equal(1_000m, rows.Single(r => r.PeriodMonth == M(2026, 3)).OpeningNet);
        Assert.Equal(3, rows.Single(r => r.PeriodMonth == M(2026, 5)).MonthNo);
        Assert.Equal(1_200m, rows.Sum(r => r.Amount));
    }

    [Fact]
    public void Half_month_convention_halves_the_first_month_and_adds_the_other_half_after_the_life()
    {
        var rows = DepreciationSchedule.Build(
            new AssetBookPlanInput(new DepreciationPlanInput(DepreciationMethod.Linear, 1_200m, 12, 12), M(2026, 6), HalfMonth: true), Round);

        Assert.Equal(13, rows.Count);
        Assert.Equal(50m, rows[0].Amount);
        Assert.Equal(50m, rows[^1].Amount);
        Assert.Equal(M(2027, 6), rows[^1].PeriodMonth);
        Assert.Equal(1_200m, rows.Sum(r => r.Amount));
    }

    [Fact]
    public void Salvage_value_stays_in_the_net_value_at_the_end()
    {
        var rows = DepreciationSchedule.Build(
            new AssetBookPlanInput(new DepreciationPlanInput(DepreciationMethod.Linear, 1_000m, 10, 10), M(2026, 1), SalvageValue: 200m), Round);

        Assert.Equal(1_200m, rows[0].OpeningNet);
        Assert.Equal(200m, rows[^1].ClosingNet);
        Assert.Equal(100m, rows[0].Amount);
    }

    [Fact]
    public void Units_of_production_take_the_share_of_the_remaining_estimate_and_close_exactly()
    {
        Assert.Equal(1_030.00m, DepreciationSchedule.UnitsAmount(100_000m, 412m, 40_000m, Round));
        Assert.Equal(0m, DepreciationSchedule.UnitsAmount(100_000m, 0m, 40_000m, Round));
        Assert.Equal(333.33m, DepreciationSchedule.UnitsAmount(1_000m, 1m, 3m, Round));
        Assert.Equal(666.67m, DepreciationSchedule.UnitsAmount(666.67m, 2m, 2m, Round));
        Assert.Equal(500m, DepreciationSchedule.UnitsAmount(500m, 5m, 4m, Round));
    }

    [Fact]
    public void Units_of_production_and_no_depreciation_have_no_dated_rows()
    {
        Assert.Empty(DepreciationSchedule.Build(
            new AssetBookPlanInput(new DepreciationPlanInput(DepreciationMethod.UnitsOfProduction, 1_000m, 12, 12), M(2026, 1)), Round));
    }

    private static DepreciationPlanBookData Book(short life = 96, short prior = 0, decimal gross = 98_400m, decimal accumulated = 0m, int depreciatedMonths = 0,
        DateOnly? last = null, DateOnly? opening = null, byte status = 2, bool suspended = false, byte method = 1, decimal? unitsTotal = null,
        decimal unitsUsed = 0m, IReadOnlyList<UsageMonth>? readings = null) =>
        new(1, 1, "BOOK", status, method, null, null, true, 1, 1, life, prior, M(2025, 1), 0m, suspended, unitsTotal, gross, accumulated, 0m, depreciatedMonths,
            unitsUsed, last, opening, readings);

    [Fact]
    [Trait("Criteriu", "02.15-M3-A5")]
    public void The_new_version_starts_after_the_last_depreciated_month_and_spreads_the_remaining_value()
    {
        // 20 de luni amortizate (ianuarie 2025 – august 2026), durata noua 120: 77.900 pe 100 de luni din septembrie 2026.
        var plan = DepreciationPlanService.Plan(Book(life: 120, accumulated: 20_500m, depreciatedMonths: 20, last: M(2026, 8)), Round);

        Assert.Equal(M(2026, 9), plan.FromMonth);
        Assert.Equal(100, plan.Rows.Count);
        Assert.All(plan.Rows, r => Assert.Equal(779.00m, r.Amount));
        Assert.Equal(21, plan.Rows[0].MonthNo);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A2")]
    public void An_operation_rebuilds_the_plan_from_its_effective_month_and_keeps_the_months_before_it()
    {
        // Amortizat pana in august 2026 (20 de luni din 120), luna septembrie inca in planul curent (779,00); modernizarea cu efect din octombrie
        // ridica valoarea bruta la 112.400: raman 112.400 − 20.500 − 779 = 91.121 pe 120 − 21 = 99 de luni din octombrie.
        var book = Book(life: 120, gross: 112_400m, accumulated: 20_500m, depreciatedMonths: 20, last: M(2026, 8)) with
        {
            EffectiveMonth = M(2026, 10), PlannedBeforeEffect = 779m,
        };

        var plan = DepreciationPlanService.Plan(book, Round);

        Assert.Equal(M(2026, 10), plan.FromMonth);
        Assert.Equal(99, plan.Rows.Count);
        Assert.Equal(91_121m, plan.Rows.Sum(r => r.Amount));
        Assert.Equal(22, plan.Rows[0].MonthNo);

        // Fara luna efectului dupa prima luna neamortizata, planul porneste ca inainte.
        Assert.Equal(M(2026, 9), DepreciationPlanService.Plan(book with { EffectiveMonth = M(2026, 9) }, Round).FromMonth);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A6")]
    public void The_months_suspended_in_conservation_do_not_consume_the_life_so_the_return_extends_it()
    {
        // Amortizat pana in august 2026 (20 de luni din 120), suspendat din septembrie (fara rand in plan), repus din ianuarie 2027: 98.400 − 20.500
        // = 77.900 se impart pe toate cele 100 de luni ramase, de la ianuarie; durata se prelungeste cu cele 4 luni suspendate.
        var book = Book(life: 120, accumulated: 20_500m, depreciatedMonths: 20, last: M(2026, 8)) with
        {
            EffectiveMonth = M(2027, 1), PlannedBeforeEffect = 0m, PlannedMonthsBeforeEffect = 0,
        };

        var plan = DepreciationPlanService.Plan(book, Round);

        Assert.Equal(M(2027, 1), plan.FromMonth);
        Assert.Equal(100, plan.Rows.Count);
        Assert.Equal(M(2035, 4), plan.Rows[^1].PeriodMonth);

        // Regimul inca suspendat nu are rate.
        Assert.Empty(DepreciationPlanService.Plan(book with { IsSuspended = true }, Round).Rows);
    }

    [Fact]
    public void An_opening_asset_continues_after_its_prior_months_and_not_before_the_month_after_the_opening()
    {
        Assert.Equal(M(2026, 1), DepreciationPlanService.FirstPlanMonth(Book(prior: 12, accumulated: 12_300m), M(2025, 1)));
        Assert.Equal(M(2027, 1), DepreciationPlanService.FirstPlanMonth(Book(prior: 12, accumulated: 12_300m, opening: M(2026, 12)), M(2025, 1)));
        var plan = DepreciationPlanService.Plan(Book(prior: 12, accumulated: 12_300m, opening: M(2026, 12)), Round);
        Assert.Equal(84, plan.Rows.Count);
        Assert.Equal(86_100m, plan.Rows.Sum(r => r.Amount));
    }

    [Fact]
    public void Assets_out_of_service_suspended_or_fully_depreciated_have_an_empty_plan_and_units_are_left_to_the_readings()
    {
        Assert.Empty(DepreciationPlanService.Plan(Book(status: 1), Round).Rows);
        Assert.Empty(DepreciationPlanService.Plan(Book(suspended: true), Round).Rows);
        Assert.Empty(DepreciationPlanService.Plan(Book(accumulated: 98_400m, depreciatedMonths: 96, last: M(2032, 12)), Round).Rows);
        Assert.Empty(DepreciationPlanService.Plan(Book(method: 5), Round).Rows);
        Assert.Empty(DepreciationPlanService.Plan(Book(method: 4, unitsTotal: 24_000m), Round).Rows);
    }

    [Fact]
    public void Units_of_production_have_one_month_per_reading_after_the_last_depreciated_month()
    {
        // Linia de ambalare (M3 4.1): 24.000 de ore estimate, 9.214 deja amortizate; citirile din octombrie (amortizat) si noiembrie.
        var book = Book(method: 4, gross: 100_000m, accumulated: 38_391.67m, unitsTotal: 24_000m, unitsUsed: 9_214m, depreciatedMonths: 20, last: M(2026, 10),
            readings: [new UsageMonth(M(2026, 10), 388m), new UsageMonth(M(2026, 11), 412m), new UsageMonth(M(2026, 12), 400m)]);
        var plan = DepreciationPlanService.Plan(book, Round);

        Assert.Equal(M(2026, 11), plan.FromMonth);
        Assert.Equal([M(2026, 11), M(2026, 12)], plan.Rows.Select(r => r.PeriodMonth));
        Assert.Equal(Round(61_608.33m * 412m / 14_786m), plan.Rows[0].Amount);
        Assert.Equal(412m, plan.Rows[0].Units);
        Assert.Equal(23, plan.Rows[0].MonthNo);
        Assert.Equal(plan.Rows[0].ClosingNet, plan.Rows[1].OpeningNet);

        // Citirea care atinge estimarea inchide exact valoarea ramasa.
        var last = DepreciationPlanService.Plan(Book(method: 4, gross: 1_000m, unitsTotal: 10m, readings: [new UsageMonth(M(2025, 1), 3m),
            new UsageMonth(M(2025, 2), 7m)]), Round);
        Assert.Equal(1_000m, last.Rows.Sum(r => r.Amount));
        Assert.Equal(0m, last.Rows[^1].ClosingNet);
    }

    /// <summary>R109: valoarea previzualizarii vine din adresa, deci isi are limita in validator (NET-10).</summary>
    [Theory]
    [Trait("Criteriu", "NET-10")]
    [InlineData(9_999_999_999_999L, true)]
    [InlineData(10_000_000_000_000L, false)]
    public void The_preview_value_has_the_size_limit_of_the_columns(long value, bool accepted) =>
        Assert.Equal(accepted, new PreviewDepreciationPlanValidator().Validate(new PreviewDepreciationPlan(1, value, 12)).IsValid);
}
