using Erp.Core.Contracts;

namespace Erp.Core.Tests;

/// <summary>Zecimalele text citite inapoi intr-un singur fel (NET-25): textul scris de server, forma stricta si valoarea pentru o coloana.</summary>
public sealed class TextDecimalTests
{
    private const decimal MoneyLimit = 100_000_000_000_000_000m;

    [Theory]
    [Trait("Regula", "NET-25")]
    [InlineData("12.50", "12.50")]
    [InlineData("-0.000001", "-0.000001")]
    [InlineData("0", "0")]
    [InlineData(" 7 ", "7")]
    [InlineData("1,234.5", "1234.5")]
    public void Parse_reads_the_invariant_text_written_by_the_server(string text, string expected) =>
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), TextDecimal.Parse(text));

    [Theory]
    [Trait("Regula", "NET-25")]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("12,50 lei")]
    public void Parse_throws_for_a_text_that_is_not_a_number(string text) => Assert.Throws<FormatException>(() => TextDecimal.Parse(text));

    [Theory]
    [Trait("Regula", "NET-25")]
    [InlineData("12.50", true, "12.50")]
    [InlineData(" 7 ", true, "7")]
    [InlineData("1,234.5", true, "1234.5")]
    [InlineData("-0.5", true, "-0.5")]
    [InlineData("abc", false, "0")]
    [InlineData("12,50 lei", false, "0")]
    [InlineData("", false, "0")]
    [InlineData(null, false, "0")]
    public void TryParseNumber_reads_what_Parse_reads_and_refuses_without_throwing(string? text, bool accepted, string expected)
    {
        Assert.Equal(accepted, TextDecimal.TryParseNumber(text, out var value));
        Assert.Equal(TextDecimal.Parse(expected), value);
    }

    [Theory]
    [Trait("Regula", "NET-25")]
    [InlineData("12.5", true)]
    [InlineData("-12.5", true)]
    [InlineData("+3", true)]
    [InlineData(" 12.5", false)]
    [InlineData("1,234.5", false)]
    [InlineData("12,5", false)]
    [InlineData("1e3", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void The_strict_form_accepts_only_a_sign_digits_and_a_decimal_point(string? text, bool accepted) =>
        Assert.Equal(accepted, TextDecimal.TryParse(text, out _));

    [Theory]
    [Trait("Regula", "NET-25")]
    [InlineData("10.25", 2, true)]
    [InlineData(" 10.25 ", 2, true)]
    [InlineData("-10.25", 2, true)]
    [InlineData("10.250", 2, true)]
    [InlineData("10.255", 2, false)]
    [InlineData("0.000001", 6, true)]
    [InlineData("0.0000001", 6, false)]
    [InlineData("   ", 2, false)]
    [InlineData("", 2, false)]
    [InlineData(null, 2, false)]
    [InlineData("1,000.00", 2, false)]
    public void A_column_value_is_trimmed_strict_and_limited_to_its_decimals(string? text, int decimals, bool accepted) =>
        Assert.Equal(accepted, TextDecimal.TryParse(text, decimals, MoneyLimit, out _));

    [Fact]
    [Trait("Regula", "NET-25")]
    public void A_column_value_stays_under_the_limit_of_the_column()
    {
        Assert.True(TextDecimal.TryParse("99999999999999999.99", 2, MoneyLimit, out var inside));
        Assert.Equal(99_999_999_999_999_999.99m, inside);
        Assert.False(TextDecimal.TryParse("100000000000000000", 2, MoneyLimit, out _));
        Assert.False(TextDecimal.TryParse("-100000000000000000", 2, MoneyLimit, out _));
    }

    [Fact]
    [Trait("Regula", "NET-25")]
    public void A_text_that_is_not_a_number_leaves_zero_and_a_refused_number_leaves_its_value()
    {
        Assert.False(TextDecimal.TryParse("abc", 2, MoneyLimit, out var notNumber));
        Assert.Equal(0m, notNumber);

        Assert.False(TextDecimal.TryParse("10.255", 2, MoneyLimit, out var tooManyDecimals));
        Assert.Equal(10.255m, tooManyDecimals);

        Assert.False(TextDecimal.TryParse("100000000000000000", 2, MoneyLimit, out var tooLarge));
        Assert.Equal(MoneyLimit, tooLarge);
    }
}
