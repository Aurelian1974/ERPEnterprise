using System.Globalization;
using Erp.Inventory.Application.Counting;

namespace Erp.Inventory.Tests;

/// <summary>Forma cererilor de raport de inventar (NET-10): anul si perioada de capat sunt refuzate inaintea procedurii, care calculeaza margini.</summary>
public sealed class CountReportValidatorTests
{
    [Theory]
    [Trait("Criteriu", "NET-10")]
    [InlineData(-1, false)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(1999, false)]
    [InlineData(2000, true)]
    [InlineData(2026, true)]
    [InlineData(2100, true)]
    [InlineData(2101, false)]
    [InlineData(9999, false)]
    [InlineData(10000, false)]
    public void The_status_report_takes_a_year_between_2000_and_2100(int year, bool valid)
    {
        var result = new GetInventoryStatusReportValidator().Validate(new GetInventoryStatusReport(year));

        Assert.Equal(valid, result.IsValid);
        if (!valid)
        {
            Assert.Equal(nameof(GetInventoryStatusReport.Year), Assert.Single(result.Errors).PropertyName);
        }
    }

    [Theory]
    [Trait("Criteriu", "NET-10")]
    [InlineData("2026-02-01", "2026-02-28", null)]
    [InlineData("2000-01-01", "2100-12-31", null)]
    [InlineData("0001-01-01", "2026-02-28", nameof(GetStockAccuracy.From))]
    [InlineData("1999-12-31", "2026-02-28", nameof(GetStockAccuracy.From))]
    [InlineData("2026-02-01", "2101-01-01", nameof(GetStockAccuracy.To))]
    [InlineData("2026-02-01", "9999-12-31", nameof(GetStockAccuracy.To))]
    [InlineData("2026-02-02", "2026-02-01", nameof(GetStockAccuracy.To))]
    public void The_accuracy_report_takes_an_ordered_period_between_2000_and_2100(string from, string to, string? refused)
    {
        var query = new GetStockAccuracy(DateOnly.ParseExact(from, "yyyy-MM-dd", CultureInfo.InvariantCulture), DateOnly.ParseExact(to, "yyyy-MM-dd", CultureInfo.InvariantCulture));

        var result = new GetStockAccuracyValidator().Validate(query);

        Assert.Equal(refused is null, result.IsValid);
        if (refused is not null)
        {
            Assert.Equal(refused, Assert.Single(result.Errors).PropertyName);
        }
    }
}
