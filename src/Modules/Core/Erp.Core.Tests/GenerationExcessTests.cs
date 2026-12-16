using Erp.Core.Application.Documents;

namespace Erp.Core.Tests;

/// <summary>Procentul de toleranta folosit, aratat la pasul 3 al asistentului (Nucleu 3.6.4; UI-05, R10).</summary>
public sealed class GenerationExcessTests
{
    [Fact]
    [Trait("Criteriu", "UI-05")]
    public async Task The_excess_is_a_percent_of_the_whole_line_with_two_decimals()
    {
        var result = await new PreviewGenerationExcessHandler().Handle(
            new PreviewGenerationExcess([new(3840m, 12m), new(8m, 0.01m), new(3m, 0m)]), TestContext.Current.CancellationToken);
        Assert.Equal(new[] { 0.31m, 0.13m, 0m }, result.Select(p => p.Percent));
    }

    [Theory]
    [InlineData("3840", "12", true)]
    [InlineData("0.000001", "9999999999999", true)]
    [InlineData("0", "12", false)]
    [InlineData("3840", "-1", false)]
    [InlineData("3840", "10000000000000", false)]
    public void Values_outside_the_column_range_are_refused(string total, string excess, bool accepted)
    {
        static decimal Parse(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
        var result = new PreviewGenerationExcessValidator().Validate(new PreviewGenerationExcess([new(Parse(total), Parse(excess))]));
        Assert.Equal(accepted, result.IsValid);
    }

    [Fact]
    public void A_null_line_is_refused_not_thrown() => Assert.False(new PreviewGenerationExcessValidator().Validate(new PreviewGenerationExcess([null!])).IsValid);
}
