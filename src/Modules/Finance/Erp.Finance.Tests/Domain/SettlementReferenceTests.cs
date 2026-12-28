using Erp.Finance.Application.Bank;
using Erp.Finance.Application.Settlement;

namespace Erp.Finance.Tests.Domain;

/// <summary>Facturile indicate pe linia unui ordin de plata: ce stinge validarea e exact ce vede refuzul ordinelor in ciorna (R245).</summary>
public sealed class SettlementReferenceTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("FA-77")]
    [InlineData("OI:12")]
    [InlineData("OI:12,OI:13")]
    [InlineData(" OI:12, OI:13 ")]
    public void A_free_text_or_the_written_form_is_accepted(string? reference) => Assert.True(IsAccepted(reference));

    [Theory]
    [InlineData("Factura OI:12")]
    [InlineData("OI:12 OI:13")]
    [InlineData("OI:12;OI:13")]
    [InlineData("OI:12,FA-77")]
    [InlineData("OI:12,OI:12")]
    [InlineData("OI: 12")]
    [InlineData("OI:1 2")]
    [InlineData("OI:012")]
    [InlineData("OI:")]
    [InlineData("OI:1234567890123456789")]
    public void An_invoice_written_otherwise_is_refused(string reference) => Assert.False(IsAccepted(reference));

    private static bool IsAccepted(string? reference) =>
        new PaymentOrderLineInputValidator().Validate(new PaymentOrderLineInput(1, "10", reference, null, null)).IsValid;
}
