using Erp.Finance.Domain.Reporting;

namespace Erp.Finance.Tests.Domain;

public sealed class ReportFormulaTests
{
    private static readonly string[] Chart = ["121", "4423", "5121", "5121.01", "628", "701", "704", "707", "708"];

    [Fact]
    [Trait("Criteriu", "02.02-C5-A8")]
    public void Circular_references_and_missing_accounts_are_refused()
    {
        var circular = Assert.Throws<ReportFormulaException>(() => ReportFormula.Validate(
            new Dictionary<string, string> { ["A"] = "[B] + 1", ["B"] = "[C]", ["C"] = "[A] * 2" }, Chart));
        Assert.Contains("circulară", circular.Message, StringComparison.Ordinal);

        var missing = Assert.Throws<ReportFormulaException>(() => ReportFormula.Validate(new Dictionary<string, string> { ["A"] = "RC(709)" }, Chart));
        Assert.Contains("709", missing.Message, StringComparison.Ordinal);

        Assert.Throws<ReportFormulaException>(() => ReportFormula.Validate(new Dictionary<string, string> { ["A"] = "[Z]" }, Chart));
        Assert.Throws<ReportFormulaException>(() => ReportFormula.Parse("SD(5121"));
        Assert.Throws<ReportFormulaException>(() => ReportFormula.Parse("FOO(1)"));
    }

    [Fact]
    public void Rows_are_computed_from_account_measures_ranges_filters_and_other_rows()
    {
        var rows = ReportFormula.Validate(new Dictionary<string, string>
        {
            ["F20.01"] = "RC(701..708)",
            ["F20.05"] = "RD(628) + RD(628 | CC=LOG)",
            ["F20.10"] = "[F20.01] - [F20.05]",
            ["F20.11"] = "MAX(0, [F20.10]) * 16 / 100",
            ["F10.01"] = "SD(5121, 4423) - ABS(-SN(121))",
        }, Chart);

        decimal Measure(AccountNode a) => (a.Measure, a.Accounts[0].From, a.DimensionCode) switch
        {
            (AccountMeasure.TurnoverCredit, "701", _) => 1000m,
            (AccountMeasure.TurnoverDebit, "628", null) => 300m,
            (AccountMeasure.TurnoverDebit, "628", "LOG") => 100m,
            (AccountMeasure.ClosingDebit, "5121", _) => 500m,
            (AccountMeasure.ClosingNet, "121", _) => -200m,
            _ => 0m,
        };

        var values = ReportFormula.Evaluate(rows, Measure, TestPrecision.Default);

        Assert.Equal(600m, values["F20.10"]);
        Assert.Equal(96m, values["F20.11"]);
        Assert.Equal(300m, values["F10.01"]);
        Assert.True(new AccountRange("701", "708").Matches("704.02"));
        Assert.False(new AccountRange("701", "708").Matches("709"));
        Assert.True(new AccountRange("5121", "5121").Matches("5121.01"));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M7-A6")]
    public void Scrap_function_reads_the_fixed_asset_measure()
    {
        var node = Assert.IsType<AccountNode>(ReportFormula.Parse("DC(213, 223)"));
        Assert.Equal(AccountMeasure.FixedAssetScrap, node.Measure);
        Assert.Equal("DC", ReportFormula.MeasureCode(node.Measure));

        var rows = ReportFormula.Validate(new Dictionary<string, string> { ["F40.09.4"] = "DC(701) + DC(704)" }, Chart);
        var values = ReportFormula.Evaluate(rows, a => a.Measure == AccountMeasure.FixedAssetScrap ? 40m : 0m, TestPrecision.Default);
        Assert.Equal(80m, values["F40.09.4"]);
    }

    [Fact]
    [Trait("Regula", "NET-14")]
    [Trait("Criteriu", "02.01-A10")]
    public void A_negative_row_is_the_mirror_of_the_positive_one_on_a_directional_rounding_mode()
    {
        // 0,25 / 2 = 0,125: pe modul 3 (in jos) randul da 0,12, iar randul cu semnul schimbat -0,12, nu -0,13 (marimea rotunjita, semnul dupa, R112).
        var precision = TestPrecision.Default with { Rounding = MidpointRounding.ToNegativeInfinity };
        var rows = ReportFormula.Validate(new Dictionary<string, string> { ["A"] = "SD(5121) / 2", ["B"] = "0 - SD(5121) / 2" }, Chart);

        var values = ReportFormula.Evaluate(rows, _ => 0.25m, precision);

        Assert.Equal((0.12m, -0.12m), (values["A"], values["B"]));
    }
}
