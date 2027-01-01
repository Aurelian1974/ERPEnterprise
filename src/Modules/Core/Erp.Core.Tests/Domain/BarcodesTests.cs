using Erp.Core.Domain;

namespace Erp.Core.Tests.Domain;

/// <summary>Tipul codului de bare dupa forma si validitatea lui (R314); aceleasi cazuri in `barcodes.test.ts`.</summary>
public sealed class BarcodesTests
{
    [Theory]
    [InlineData("5941234500018", 1, true)]
    [InlineData("96385074", 2, true)]
    [InlineData("15941234500015", 3, true)]
    [InlineData("5941234500019", 1, false)]    // cifra de control gresita
    [InlineData("96385075", 2, false)]
    [InlineData("15941234500016", 3, false)]
    [InlineData("123456789012", 4, true)]      // 12 cifre = cod intern
    [InlineData("INT-01", 4, true)]
    [InlineData("7", 4, true)]
    [InlineData("INTERN-1", 4, true)]          // 8 si 13 caractere, dar nu numai cifre
    [InlineData("INTERN-123456", 4, true)]
    [InlineData("", 4, false)]
    [InlineData("cu spațiu", 4, false)]
    public void The_type_follows_the_shape_and_gs1_codes_need_their_check_digit(string code, byte type, bool valid)
    {
        Assert.Equal(type, Barcodes.TypeOf(code));
        Assert.Equal(valid, Barcodes.IsValid(type, code));
    }

    [Theory]
    [InlineData(50, true)]
    [InlineData(51, false)]
    public void An_internal_code_has_at_most_fifty_characters(int length, bool valid) =>
        Assert.Equal(valid, Barcodes.IsValid(Barcodes.TypeOf(new string('x', length)), new string('x', length)));
}
