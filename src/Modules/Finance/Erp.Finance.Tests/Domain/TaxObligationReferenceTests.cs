using Erp.Finance.Application.Declarations;

namespace Erp.Finance.Tests.Domain;

public sealed class TaxObligationReferenceTests
{
    [Theory]
    [Trait("Criteriu", "02.02-C4.2b")]
    [InlineData("TAX:42", new[] { 42 })]
    [InlineData("TVA iulie TAX:7, TAX:7 si TAX:9", new[] { 7, 9 })]
    [InlineData("OI:42", new int[0])]
    [InlineData(null, new int[0])]
    public void Payment_lines_point_to_obligations_by_their_reference(string? settlementRef, int[] expected) =>
        Assert.Equal(expected, TaxObligationService.References(settlementRef));

    [Fact]
    public void The_reference_round_trips() => Assert.Equal([15], TaxObligationService.References(TaxObligationService.Reference(15)));
}
