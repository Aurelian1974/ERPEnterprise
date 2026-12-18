using Erp.Finance.Application.Settlement;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Domain.Settlement;

namespace Erp.Finance.Tests;

/// <summary>Adresa confirmarii de sold (F3) urmeaza regula unica a adreselor de email (R133): fara nume in fata, ca la trimitere.</summary>
public sealed class BalanceConfirmationEmailTests
{
    [Theory]
    [Trait("Criteriu", "NET-10")]
    [InlineData("Ion <ion@exemplu.ro>", false)]
    [InlineData("ion@exemplu.ro", true)]
    public void The_balance_confirmation_address_is_a_bare_address(string email, bool valid)
    {
        var result = new SavePartnerFinanceProfileValidator().Validate(new SavePartnerFinanceProfile(1, PartnerRole.Customer, default, "0.05", 0, false, false, false,
            null, email, null));

        Assert.Equal(valid, result.Errors.All(e => e.PropertyName != nameof(SavePartnerFinanceProfile.BalanceConfirmationEmail)));
    }
}
