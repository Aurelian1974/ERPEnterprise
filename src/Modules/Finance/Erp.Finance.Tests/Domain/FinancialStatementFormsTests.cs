using System.Xml.Linq;
using Erp.Core.Contracts;
using Erp.Finance.Application.Reporting;
using Erp.Finance.Domain.Reporting;
using Erp.Finance.Infrastructure.Reporting;

namespace Erp.Finance.Tests.Domain;

/// <summary>Formularele situatiilor financiare (C5.2b): rotunjirea la lei, corelatiile, elementele XML si fisierul variantei.</summary>
public sealed class FinancialStatementFormsTests
{
    private static readonly CompanySnapshotDto Company = new(1, "F1", "RO123", "Firma SRL", true, false, "J40/1/2020", 200m, "Str. Unu 1", "București", null, "B", "RO",
        null, new DateOnly(2020, 1, 1));

    [Fact]
    public void Lei_rounding_rounds_the_account_rows_and_recomputes_the_totals_from_them()
    {
        var formulas = ReportFormula.Validate(new Dictionary<string, string>
        {
            ["A"] = "SD(5121)", ["B"] = "SD(5311)", ["T"] = "[A] + [B]",
        }, ["5121", "5311"]);

        var lei = StatementMath.ToLei(formulas, new Dictionary<string, decimal> { ["A"] = 10.5m, ["B"] = 20.5m, ["T"] = 31m }, TestPrecision.Default);

        Assert.Equal((11m, 21m, 32m), (lei["A"], lei["B"], lei["T"]));
    }

    [Fact]
    public void Delivered_forms_count_accounts_missing_from_the_chart_as_zero_while_client_reports_refuse_them()
    {
        var formulas = new Dictionary<string, string> { ["A"] = "SD(5187)" };

        Assert.Throws<ReportFormulaException>(() => ReportFormula.Validate(formulas, ["5121"]));
        Assert.Single(ReportFormula.Validate(formulas, ["5121"], requireAccounts: false));
    }

    [Theory]
    [InlineData("[F10.97] = [F20.69]", true)]
    [InlineData("[F10.97] = [F20.69] + 1", false)]
    [InlineData("[F10.85] + [F10.91] >= 0", true)]
    [InlineData("[F10.85] <= 100", false)]
    [Trait("Criteriu", "02.02-C5-A5")]
    public void Correlations_compare_both_sides_over_the_form_rows(string expression, bool passed)
    {
        var values = new Dictionary<string, decimal> { ["F10.97"] = 2520, ["F20.69"] = 2520, ["F10.85"] = 10000, ["F10.91"] = -500 };

        Assert.Equal(passed, StatementMath.Check(expression, values, TestPrecision.Default)!.Passed);
    }

    [Fact]
    public void A_correlation_on_a_form_outside_the_category_set_is_skipped() =>
        Assert.Null(StatementMath.Check("[F10.07] = [F40.06.5]", new Dictionary<string, decimal> { ["F10.07"] = 1 }, TestPrecision.Default));

    [Theory]
    [InlineData("F10.35", 2, "F10_0352")]
    [InlineData("F10.301", 1, "F10_3011")]
    [InlineData("F20.103", 1, "F20_1031")]
    [InlineData("F10.C1", 1, null)]
    [InlineData("F40.01.5", 1, null)]
    public void Rows_map_to_the_ANAF_element_of_the_column(string rowCode, int column, string? element) =>
        Assert.Equal(element, StatementMath.ElementCode(rowCode, column));

    [Fact]
    [Trait("Criteriu", "02.02-C5-A6")]
    public void The_micro_entity_file_carries_the_balance_sheet_the_profit_and_loss_the_result_and_the_manual_F30_values()
    {
        StatementLineDto Line(string form, string row, string? current, string? prior = null) => new(form, row, row, false, current, prior);
        var statement = new FinancialStatementDto(1, 2026, 1, 1, true, "UU", 0, 2, true, DateTime.UtcNow, null, null, null, null, [],
            [
                Line("F10", "F10.29", "10000.00", "0.00"), Line("F10", "F10.43", "2520.00"), Line("F10", "F10.C1", "13000.00"),
                Line("F20", "F20.01", "5000.00"), Line("F20", "F20.08", "2520.00"), Line("F40", "F40.21.5", "0.00"),
            ], [], [new StatementManualValueDto("F30_0171", "3.00", "Pontaj")]);

        var root = XDocument.Load(new MemoryStream(FinancialStatementXmlGenerator.Write(Company, statement))).Root!;
        string? Attr(string element, string name) => (string?)root.Elements().Single(e => e.Name.LocalName == element).Attribute(name);

        Assert.Equal(("Bilant1005", "mfp:anaf:dgti:s1005:declaratie:v15", "UU", "10000"),
            (root.Name.LocalName, root.Name.NamespaceName, (string?)root.Attribute("tipBIL"), (string?)root.Attribute("totalPlata_A")));
        Assert.Equal(("0", "10000", "2520", "5000", "2520"), (Attr("F10", "F10_0291"), Attr("F10", "F10_0292"), Attr("F10", "F10_0432"), Attr("F20", "F20_0012"),
            Attr("F20", "F20_0082")));
        Assert.Equal(("1", "2520", "0", "3"), (Attr("F30", "F30_0011"), Attr("F30", "F30_0012"), Attr("F30", "F30_0031"), Attr("F30", "F30_0171")));
        Assert.DoesNotContain(root.Elements(), e => e.Name.LocalName == "F40");
        Assert.Null(Attr("F10", "F10_C11"));
    }

    [Theory]
    [InlineData(1, "UU", "F10S", "F20M")]
    [InlineData(2, "BS", "F10S", "F20")]
    [InlineData(4, "BL", "F10", "F20")]
    public void The_entity_category_selects_the_forms(byte category, string variant, string balanceSheet, string profitAndLoss)
    {
        Assert.Equal(variant, StatementForms.Variant(category));
        Assert.Equal([(balanceSheet, "F10"), (profitAndLoss, "F20"), ("F40", "F40")], StatementForms.Of(variant, 1));
        Assert.DoesNotContain(StatementForms.Of(variant, 2), f => f.Form == "F40");
    }
}
