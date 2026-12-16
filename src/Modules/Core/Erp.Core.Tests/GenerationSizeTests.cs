using System.Globalization;
using Erp.Core.Application.Documents;
using Erp.Core.Contracts;

namespace Erp.Core.Tests;

/// <summary>R106: alegerile uriase ale unei generari sunt refuzate pe campul lor inainte de orice suma sau citire (NET-10).</summary>
public sealed class GenerationSizeTests
{
    [Theory]
    [Trait("Criteriu", "NET-10")]
    [InlineData("79228162514264337593543950335", null, null, "picks[1].qty")]
    [InlineData("-10000000000000", null, null, "picks[1].qty")]
    [InlineData("1", "10000000000000", null, "picks[1].amount")]
    [InlineData("1", null, "10000000000000", "picks[1].amountRon")]
    public async Task A_pick_too_large_is_refused_on_its_field(string qty, string? amount, string? amountRon, string field)
    {
        var validator = new GenerationValidator(null!, null!, null!, []);   // refuzul vine inaintea oricarei citiri
        var error = await Assert.ThrowsAsync<ErpValidationException>(() => validator.ValidateAsync(1, 1,
            [Pick("1", null, null), Pick(qty, amount, amountRon)], TestContext.Current.CancellationToken));
        Assert.Equal(field, Assert.Single(error.Errors).Key);
    }

    /// <summary>Maximul preluabil, cu toleranta, poate avea mai mult de sase zecimale; limita e numai de marime.</summary>
    [Theory]
    [InlineData("9999999999999.9999", true)]
    [InlineData("0.1234567890123", true)]
    [InlineData("10000000000000", false)]
    public void Only_the_size_is_limited(string value, bool fits) => Assert.Equal(fits, PreviewLimits.Fits(Parse(value)));

    private static GenerationPick Pick(string qty, string? amount, string? amountRon) =>
        new("Test.Order", 1, 1, Parse(qty), amount is null ? null : Parse(amount), amountRon is null ? null : Parse(amountRon));

    private static decimal Parse(string text) => decimal.Parse(text, CultureInfo.InvariantCulture);
}
