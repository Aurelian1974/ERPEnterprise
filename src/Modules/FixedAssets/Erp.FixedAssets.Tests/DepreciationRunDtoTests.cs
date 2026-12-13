using Erp.FixedAssets.Application.Depreciation;

namespace Erp.FixedAssets.Tests;

/// <summary>Fisa AML pentru ecranul m3-01: reluarea 475x separata de amortizare (plan 5.1, E17; 02.15 M7.8).</summary>
public sealed class DepreciationRunDtoTests
{
    private static DepreciationRunAggregate Row(string kind, decimal amount, int group = 3, string code = "MASINI", int? costCenter = null) =>
        new("BOOK", group, code, code, "2813", costCenter, costCenter is null ? null : $"CC{costCenter}", kind, amount, 1);

    [Fact]
    [Trait("Criteriu", "02.15-M7-A3")]
    public void The_grant_release_is_totalled_by_group_and_cost_center_and_stays_out_of_the_depreciation()
    {
        var header = new DepreciationRunHeader(null, new DateOnly(2026, 12, 1), null, 1, 1_000m, 1_000m, 0m, 0m, 1);
        var data = new DepreciationRunData(header,
            [Row("REGULAR", 1_000m), Row("GRANT_RELEASE", 120.50m), Row("GRANT_RELEASE", 30m, costCenter: 7), Row("GRANT_RELEASE", 9.5m, 4, "CLADIRI")], [], []);

        var dto = DepreciationRunRules.ToDto(data);

        Assert.Equal("160.00", dto.GrantRelease);
        Assert.Equal([("CLADIRI", (string?)null, "9.50"), ("MASINI", "CC7", "30.00"), ("MASINI", null, "120.50")],
            dto.GrantReleases.Select(g => (g.Code, g.CostCenterCode, g.Amount)));
        Assert.Equal("1000.00", Assert.Single(dto.Note).Amount);
    }
}
