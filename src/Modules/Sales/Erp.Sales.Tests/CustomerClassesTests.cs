using Erp.Sales.Application.Analysis;

namespace Erp.Sales.Tests;

/// <summary>Clasele ABC si semnele de inactivitate si scadere ale clientilor (02.03, V7 3.8, 10).</summary>
public sealed class CustomerClassesTests
{
    [Fact]
    [Trait("Criteriu", "02.03-V7-10")]
    public void Classes_follow_the_cumulative_thresholds_and_returns_only_customers_go_last_as_C()
    {
        // 600 / 1.000 = 60 % (A), 250 -> 85 % (A: pragul de 80 % e trecut de el), 80 -> 93 % (B), 50 -> 98 % (B: trece pragul de 95 %), 20 -> 100 % (C), -30 doar retururi (C).
        var rows = CustomerClasses.Rank(
            [new(1, "Unu", 600m, 400m), new(2, "Doi", 250m, 200m), new(3, "Trei", 80m, 50m), new(4, "Patru", 50m, 40m), new(5, "Cinci", 20m, 10m),
             new(6, "Șase", -30m, -20m)], 80m, 95m, false);
        Assert.Equal(["A", "A", "B", "B", "C", "C"], rows.Select(r => r.Class));
        Assert.Equal([60m, 85m, 93m, 98m, 100m, 100m], rows.Select(r => r.CumulativePct));
        Assert.Equal(6, rows[^1].PartnerId);
        Assert.All(rows, r => Assert.Null(r.MarginRon));
        Assert.Equal(200m, CustomerClasses.Rank([new(1, "Unu", 600m, 400m)], 80m, 95m, true)[0].MarginRon);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V7-10")]
    public void A_customer_is_inactive_after_the_set_days_and_declining_from_the_set_drop()
    {
        var day = new DateOnly(2026, 12, 8);
        var quiet = CustomerClasses.Activity(new(1, "Liniștit", day.AddDays(-61), day.AddDays(-70), 0m, 500m), day, 60, 20m);
        Assert.Equal((61, true, true, -100m), (quiet.DaysInactive, quiet.IsInactive, quiet.IsDeclining, quiet.ChangePct));

        var active = CustomerClasses.Activity(new(2, "Activ", day.AddDays(-60), day.AddDays(-3), 850m, 1000m), day, 60, 20m);
        Assert.Equal((3, false, false, -15m), (active.DaysInactive, active.IsInactive, active.IsDeclining, active.ChangePct));

        var dropping = CustomerClasses.Activity(new(3, "În scădere", day.AddDays(-5), null, 800m, 1000m), day, 60, 20m);
        Assert.Equal((false, true), (dropping.IsInactive, dropping.IsDeclining));

        var fresh = CustomerClasses.Activity(new(4, "Nou", day.AddDays(-1), null, 100m, 0m), day, 60, 20m);
        Assert.Equal(((decimal?)null, false), (fresh.ChangePct, fresh.IsDeclining));
    }
}

/// <summary>Citirea randurilor din fisierul de tinte (02.03, V7 3.3).</summary>
public sealed class TargetSheetTests
{
    [Theory]
    [Trait("Criteriu", "02.03-V7-3.3")]
    [InlineData("150000", "150000")]
    [InlineData("150.000,50", "150000.50")]
    [InlineData("1 250,5", "1250.5")]
    [InlineData("1250.75", "1250.75")]
    public void Values_are_read_in_the_romanian_format_or_with_a_decimal_point(string text, string expected) =>
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), TargetSheet.Number(text));

    [Fact]
    [Trait("Criteriu", "02.03-V7-3.3")]
    public void Dimensions_and_measures_are_found_without_case_and_unknown_ones_are_zero()
    {
        Assert.Equal((byte)4, TargetSheet.Find(TargetSheet.Dimensions, " grupă de articole "));
        Assert.Equal((byte)2, TargetSheet.Find(TargetSheet.Measures, "MARJĂ"));
        Assert.Equal((byte)0, TargetSheet.Find(TargetSheet.Dimensions, "Regiune"));
        Assert.Null(TargetSheet.Number("abc"));
        Assert.Null(TargetSheet.Number(" "));
    }
}

public sealed class SalesReportCodesTests
{
    [Fact]
    [Trait("Criteriu", "02.03-V7-A10")]
    public void A_scheduled_run_covers_the_month_of_yesterday_and_the_customer_reports_the_last_twelve_months()
    {
        Assert.Equal((new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 8)), SalesReportCodes.Period(SalesReportCodes.Margin, new DateOnly(2026, 12, 8)));
        Assert.Equal((new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 1)), SalesReportCodes.Period(SalesReportCodes.ServiceLevel, new DateOnly(2026, 12, 1)));
        Assert.Equal((new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 8)), SalesReportCodes.Period(SalesReportCodes.CustomerAbc, new DateOnly(2026, 12, 8)));
    }

    [Theory]
    [Trait("Criteriu", "02.03-V7-A10")]
    [InlineData("{\"groupBy\":2}", 2)]
    [InlineData("{\"groupBy\":9}", 1)]
    [InlineData("{\"groupBy\":\"2\"}", 1)]
    [InlineData("[1]", 1)]
    [InlineData("nu e json", 1)]
    [InlineData(null, 1)]
    public void The_saved_grouping_of_the_margin_report_is_read_from_the_view_and_falls_back_to_agents(string? json, byte expected) =>
        Assert.Equal(expected, SalesReportCodes.GroupBy(json));
}
