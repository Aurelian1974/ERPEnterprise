using Erp.Sales.Application.BillingPlans;

namespace Erp.Sales.Tests;

/// <summary>Vanzari V5.7 fara baza: prorata liniilor, procentele indexarii dupa curs si IPC, valoarea lunara si prognoza facturilor unui plan.</summary>
public sealed class BillingPlanV57Tests
{
    private static readonly DateOnly Dec1 = new(2026, 12, 1);
    private static readonly DateOnly Dec31 = new(2026, 12, 31);

    [Fact]
    public void A_line_valid_for_part_of_the_period_is_billed_for_its_days_out_of_the_full_period()
    {
        // Luna intreaga: fara prorata, pretul neschimbat.
        Assert.Equal((Dec1, Dec31, 1m), BillingProrata.Overlap(Dec1, Dec31, 1, null, null));
        Assert.Equal(310m, BillingProrata.Price(310m, 1m));

        // Linia incheiata pe 15.12: 15 zile din 31.
        var ended = BillingProrata.Overlap(Dec1, Dec31, 1, null, new DateOnly(2026, 12, 15))!.Value;
        Assert.Equal((Dec1, new DateOnly(2026, 12, 15), 15m / 31m), ended);
        Assert.Equal(150m, BillingProrata.Price(310m, ended.Fraction));

        // Linia inceputa pe 17.12: tot 15 zile.
        var started = BillingProrata.Overlap(Dec1, Dec31, 1, new DateOnly(2026, 12, 17), null)!.Value;
        Assert.Equal((new DateOnly(2026, 12, 17), Dec31, 15m / 31m), started);

        // Linia din afara perioadei nu se factureaza.
        Assert.Null(BillingProrata.Overlap(Dec1, Dec31, 1, new DateOnly(2027, 1, 1), null));
        Assert.Null(BillingProrata.Overlap(Dec1, Dec31, 1, null, new DateOnly(2026, 11, 30)));
    }

    [Fact]
    public void A_period_cut_by_the_plan_end_is_prorated_against_the_full_period()
    {
        // Trimestrul 01.12.2026 – 28.02.2027 are 90 de zile; planul se incheie pe 15.01.2027: 46 de zile.
        var end = BillingCalendar.PeriodEnd(Dec1, 3, new DateOnly(2027, 1, 15));
        var part = BillingProrata.Overlap(Dec1, end, 3, null, null)!.Value;
        Assert.Equal((Dec1, new DateOnly(2027, 1, 15), 46m / 90m), part);
        Assert.Equal(460m, BillingProrata.Price(900m, part.Fraction));
    }

    [Fact]
    public void The_rate_indexation_is_the_change_of_the_rate_and_the_cpi_year_is_the_one_before_the_anniversary()
    {
        Assert.Equal(5m, BillingIndexation.RatePct(5.0000m, 5.2500m));
        Assert.Equal(2.2709m, BillingIndexation.RatePct(4.9760m, 5.0890m));
        Assert.Equal(-2m, BillingIndexation.RatePct(5.0000m, 4.9000m));
        Assert.Equal(0m, BillingIndexation.RatePct(0m, 5m));
        Assert.Equal((short)2026, BillingIndexation.CpiYear(new DateOnly(2027, 3, 1)));
        Assert.Equal("EUR 4.976000 → 5.089000", BillingIndexation.RateReference("EUR", 4.9760m, 5.0890m));
    }

    [Fact]
    public void The_forecast_lists_the_future_invoices_with_the_fixed_indexation_applied_at_the_anniversary()
    {
        // Planul PR 0007 din V5 4.1: 6 dozatoare × 25,00 lei, TVA 21 %, lunar, ziua 1, in avans; indexare fixa 5 % la 01.03.2027 (25,00 → 26,25).
        var plan = new BillingForecastPlan(7, "PR 0007", 42, "RON", BillingFrequency.Monthly, 1, 1, 1, null, new DateOnly(2027, 1, 1), 1, 5m,
            new DateOnly(2027, 3, 1), 14, [new BillingForecastLine(6m, 25m, 21m, null, null)]);

        var rows = BillingForecast.Project(plan, new DateOnly(2027, 1, 1), new DateOnly(2027, 3, 31), TestPrecision.Default);

        Assert.Equal(3, rows.Count);
        Assert.Equal((new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31), 150m, 181.50m, new DateOnly(2027, 1, 15)),
            (rows[0].PeriodFrom, rows[0].PeriodTo, rows[0].NetAmount, rows[0].AmountWithVat, rows[0].ExpectedReceiptDate));
        Assert.Equal((150m, 181.50m), (rows[1].NetAmount, rows[1].AmountWithVat));
        Assert.Equal((new DateOnly(2027, 3, 1), 157.50m, 190.58m), (rows[2].BillingDate, rows[2].NetAmount, rows[2].AmountWithVat));

        // Intervalul taie facturile dinainte; sfarsitul planului opreste prognoza si proratizeaza ultima perioada (15 zile din 28 in februarie).
        Assert.Equal(new DateOnly(2027, 2, 1), Assert.Single(BillingForecast.Project(plan, new DateOnly(2027, 2, 1), new DateOnly(2027, 2, 28), TestPrecision.Default)).BillingDate);
        var ending = BillingForecast.Project(plan with { EndDate = new DateOnly(2027, 2, 15), Indexation = 0 }, new DateOnly(2027, 1, 1), new DateOnly(2027, 12, 31),
            TestPrecision.Default);
        Assert.Equal(2, ending.Count);
        Assert.Equal((new DateOnly(2027, 2, 15), 80.36m), (ending[1].PeriodTo, ending[1].NetAmount));
    }

    [Fact]
    public void The_monthly_amount_is_the_period_amount_divided_by_its_months()
    {
        var header = new BillingPlanHeaderDto(1, "PR 0001", 42, "Client", null, "RON", BillingFrequency.Quarterly, 1, 1, 1, Dec1, null, Dec1, Dec1, null, 0, null, null,
            false, null, null, null, null, null, null, BillingPlanStatus.Active, DateTime.UnixEpoch, []);
        var plan = new BillingPlanDetail(header,
        [
            new BillingPlanLineDto(1, 1, null, null, null, "Mentenanță", 1, "BUC", 3m, 100m, 1, null, null, null, null),
            new BillingPlanLineDto(2, 2, null, null, null, "Linie încheiată", 1, "BUC", 1m, 999m, 1, null, new DateOnly(2026, 11, 30), null, null),
        ], [], []) { Amounts = TestPrecision.Default };

        Assert.Equal(100m, BillingIndexation.MonthlyAmount(plan));
    }

    [Fact]
    [Trait("Regula", "NET-14")]
    [Trait("Criteriu", "02.01-A10")]
    public void The_plan_amounts_follow_the_rounding_mode_of_the_company()
    {
        // 0,5 × 0,25 = 0,125: jumatatea merge dupa modul firmei.
        BillingPlanAmountLine[] half = [new(0.5m, 0.25m)];
        Assert.Equal(0.13m, BillingIndexation.PeriodAmount(Dec1, half, TestPrecision.Default));
        Assert.Equal(0.12m, BillingIndexation.PeriodAmount(Dec1, half, TestPrecision.ToEven));

        var plan = new BillingForecastPlan(7, "PR 0007", 42, "RON", BillingFrequency.Monthly, 1, 1, 1, null, new DateOnly(2027, 1, 1), 0, null, null, 14,
            [new BillingForecastLine(0.5m, 0.25m, 0m, null, null)]);
        Assert.Equal(0.13m, Assert.Single(BillingForecast.Project(plan, new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31), TestPrecision.Default)).NetAmount);
        Assert.Equal(0.12m, Assert.Single(BillingForecast.Project(plan, new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31), TestPrecision.ToEven)).NetAmount);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V5-3.6")]
    public void The_indexation_history_keeps_the_period_amount_before_and_after_for_the_lines_in_force()
    {
        var header = new BillingPlanHeaderDto(1, "PR 0001", 42, "Client", null, "RON", BillingFrequency.Monthly, 1, 1, 1, Dec1, null, Dec1, Dec1, null, 0, null, null,
            false, null, null, null, null, null, null, BillingPlanStatus.Active, DateTime.UnixEpoch, []);
        var plan = new BillingPlanDetail(header,
        [
            new BillingPlanLineDto(1, 1, null, null, null, "Mentenanță", 1, "BUC", 3m, 33.3333m, 1, null, null, null, null),
            new BillingPlanLineDto(2, 2, null, null, null, "Linie viitoare", 1, "BUC", 1m, 500m, 1, new DateOnly(2027, 6, 1), null, null, null),
        ], [], []) { Amounts = TestPrecision.Default };

        // 3 × 33,3333 = 100,00; cu 10 %: pretul 36,6666 (4 zecimale), 3 × 36,6666 = 110,00. Linia valabila din iunie nu intra in valoarea de la aniversare.
        Assert.Equal(new BillingIndexedAmounts(100.00m, 110.00m), BillingIndexation.IndexedAmounts(plan, new DateOnly(2027, 1, 1), 10m));
    }
}
