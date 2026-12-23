using Erp.Finance.Application.Settlement;

namespace Erp.Finance.Tests;

/// <summary>Textul refuzului platii catre furnizorul blocat (F3 4.2, R205): regula pura, fara baza de date.</summary>
public sealed class SettlementErrorsTests
{
    [Theory]
    [Trait("Criteriu", "R205")]
    [InlineData(null, "Furnizorul este blocat la plată.")]
    [InlineData("  ", "Furnizorul este blocat la plată.")]
    [InlineData("Litigiu", "Furnizorul este blocat la plată: Litigiu.")]
    [InlineData("Litigiu. ", "Furnizorul este blocat la plată: Litigiu.")]
    [InlineData("Nu plătiți!", "Furnizorul este blocat la plată: Nu plătiți!")]
    [InlineData("De ce?", "Furnizorul este blocat la plată: De ce?")]
    public void The_refusal_for_a_blocked_supplier_ends_with_one_closing_mark(string? reason, string expected)
    {
        var error = SettlementErrors.PartnerBlocked(reason);
        Assert.Equal(("FIN_OPEN_ITEM_BLOCKED_FOR_PAYMENT", expected), (error.Code, error.Message));
    }
}
