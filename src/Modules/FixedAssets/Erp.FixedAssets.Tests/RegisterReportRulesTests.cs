using Erp.FixedAssets.Application.Reports;

namespace Erp.FixedAssets.Tests;

/// <summary>Randurile fisei tipizate (02.15 M7 3.5; pasul M7.4): amortizarea lunara adunata pe an, valoarea ramasa dupa fiecare operatie.</summary>
public sealed class RegisterReportRulesTests
{
    private static AssetSheetMovement Move(int id, DateOnly month, string type, decimal gross = 0m, decimal depreciation = 0m, string? number = null) =>
        new(month, type, "FixedAssets.X", id, number, month, gross, depreciation, 0m, id);

    [Fact]
    [Trait("Criteriu", "02.15-M7-A5")]
    public void Monthly_depreciation_is_summed_per_year_and_the_remaining_value_follows_each_operation()
    {
        var lines = RegisterReportRules.SheetLines([
            Move(1, new DateOnly(2026, 3, 1), "INTAKE", gross: 98_400m, number: "MFI 000118"),
            Move(2, new DateOnly(2026, 4, 1), "DEPRECIATION", depreciation: 1_025m, number: "AML 000004"),
            Move(3, new DateOnly(2026, 5, 1), "DEPRECIATION", depreciation: 1_025m, number: "AML 000005"),
            Move(4, new DateOnly(2026, 6, 1), "IMPROVEMENT", gross: 4_600m, number: "MVM 000021"),
            Move(5, new DateOnly(2026, 12, 1), "DEPRECIATION", depreciation: 1_075m, number: "AML 000012"),
            Move(6, new DateOnly(2027, 1, 1), "DEPRECIATION", depreciation: 1_075m, number: "AML 000013"),
        ]);

        Assert.Equal(["Intrare", "Amortizare 2026 (2 luni)", "Modernizare", "Amortizare 2026 (1 lună)", "Amortizare 2027 (1 lună)"],
            lines.Select(l => l.Operation));
        Assert.Equal("AML 000004…AML 000005", lines[1].Document);
        Assert.Equal(2_050m, lines[1].Depreciation);
        Assert.Equal([98_400m, 96_350m, 100_950m, 99_875m, 98_800m], lines.Select(l => l.Remaining));
    }
}
