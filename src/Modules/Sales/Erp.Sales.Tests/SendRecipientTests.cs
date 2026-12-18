using Erp.Sales.Application.Orders;

namespace Erp.Sales.Tests;

/// <summary>Destinatarul confirmarii de comanda urmeaza regula unica a adreselor de email (R133): fara nume in fata, ca la trimitere.</summary>
public sealed class SendRecipientTests
{
    [Theory]
    [Trait("Criteriu", "NET-10")]
    [InlineData("Ion <ion@exemplu.ro>", false)]
    [InlineData("ion@exemplu.ro", true)]
    public void The_order_confirmation_goes_only_to_a_bare_address(string recipient, bool valid) =>
        Assert.Equal(valid, new SendOrderConfirmationValidator().Validate(new SendOrderConfirmation(1, null, recipient)).IsValid);
}
