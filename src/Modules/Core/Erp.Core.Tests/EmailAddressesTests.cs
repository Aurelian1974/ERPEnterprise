using Erp.Core.Application.Partners;
using Erp.Core.Contracts;

namespace Erp.Core.Tests;

/// <summary>Regula unica a adreselor de email (R133): fisa refuza la salvare ce trimiterea ar refuza, deci si adresa cu nume in fata.</summary>
public sealed class EmailAddressesTests
{
    [Theory]
    [Trait("Criteriu", "NET-10")]
    [InlineData("ion@exemplu.ro", true)]
    [InlineData(" ion@exemplu.ro ", true)]
    [InlineData("Ion <ion@exemplu.ro>", false)]
    [InlineData("\"Ion\" ion@exemplu.ro", false)]
    [InlineData("o'neil@exemplu.ro", true)]
    [InlineData("ion@sub.exemplu.ro", true)]
    // Aceleasi texte ca in forms.test.ts (isEmailAddress): ecranul le refuza pe camp, inainte de trimitere (R252).
    [InlineData("ion@exemplu.ro;", false)]
    [InlineData("ion@exemplu.ro,", false)]
    [InlineData("ion,ana@exemplu.ro", false)]
    [InlineData("ion;ana@exemplu.ro", false)]
    [InlineData("mailto:ion@exemplu.ro", false)]
    [InlineData(".ion@exemplu.ro", false)]
    [InlineData("ion..pop@exemplu.ro", false)]
    [InlineData("ion@exemplu..ro", false)]
    [InlineData("ion@.exemplu.ro", false)]
    [InlineData("(ion)@exemplu.ro", false)]
    [InlineData("ion[1]@exemplu.ro", false)]
    [InlineData("ion\"pop@exemplu.ro", false)]
    [InlineData("ion\\pop@exemplu.ro", false)]
    [InlineData("ion@exem:plu.ro", false)]
    [InlineData("ion", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_a_bare_address_is_an_email_address(string? value, bool valid) => Assert.Equal(valid, EmailAddresses.IsValid(value));

    [Theory]
    [Trait("Criteriu", "NET-10")]
    [InlineData("Ion <ion@exemplu.ro>", false)]
    [InlineData("ion@exemplu.ro", true)]
    public void A_partner_contact_is_saved_only_with_an_address_that_can_be_sent_to(string email, bool valid)
    {
        var result = new SavePartnerContactValidator().Validate(new SavePartnerContact(null, 1, "Ion Pop", null, null, email, null, true, null));

        Assert.Equal(valid, result.Errors.All(e => e.PropertyName != "Email"));
    }
}
