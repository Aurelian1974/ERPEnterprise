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
}
