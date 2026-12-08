using Erp.Purchasing.Application.Analysis;

namespace Erp.Purchasing.Tests;

/// <summary>Clasele ABC ale cheltuielii (A7 3.7): A până la 80% cumulat, B până la 95%, C restul.</summary>
public sealed class AbcRulesTests
{
    [Fact]
    public void Suppliers_are_classified_by_the_cumulative_share_where_they_start()
    {
        var rows = new SpendData[] { new(1, "A1", 700m, 0m, 1), new(2, "A2", 150m, 0m, 1), new(3, "B1", 100m, 0m, 1), new(4, "C1", 50m, 0m, 1) };
        var result = AbcRules.Classify(rows);
        Assert.Equal(new[] { "A", "A", "B", "C" }, result.Select(r => r.Class));
        Assert.Equal(new[] { 70m, 85m, 95m, 100m }, result.Select(r => r.CumulativePct));
    }

    [Fact]
    public void The_comparison_with_last_year_keeps_rows_from_both_periods_and_has_no_percentage_without_previous_spend()
    {
        Assert.Equal((new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 8)), SpendComparisonRules.PreviousYear(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 8)));
        var current = new SpendData[] { new(1, "Ambalaje", 1200m, 0m, 1), new(2, "Folii", 300m, 0m, 1) };
        var previous = new SpendData[] { new(1, "Ambalaje", 1000m, 0m, 1), new(3, "Cutii", 500m, 0m, 1) };
        var rows = SpendComparisonRules.Compare(current, previous);
        Assert.Equal(new[] { 1, 2, 3 }, rows.Select(r => r.Key));
        Assert.Equal((1200m, 1000m, 200m, (decimal?)20m), (rows[0].CurrentRon, rows[0].PreviousRon, rows[0].DeltaRon, rows[0].DeltaPct));
        Assert.Null(rows[1].DeltaPct);
        Assert.Equal(("Cutii", 0m, -500m, (decimal?)-100m), (rows[2].Label, rows[2].CurrentRon, rows[2].DeltaRon, rows[2].DeltaPct));
    }
}
