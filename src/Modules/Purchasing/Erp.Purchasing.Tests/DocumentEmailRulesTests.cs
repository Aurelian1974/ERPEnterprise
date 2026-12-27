using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Quotations;
using Erp.Purchasing.Application.Suppliers;
using FluentValidation;

namespace Erp.Purchasing.Tests;

/// <summary>Adresa la care pleaca un document de achizitii urmeaza regula unica a adreselor de email (R133, R167): fara nume in fata; lipsa ei e admisa.</summary>
public sealed class DocumentEmailRulesTests
{
    private const string Invalid = "Adresa de email nu este validă.";

    [Theory]
    [Trait("Criteriu", "NET-10")]
    [InlineData("Ion <ion@exemplu.ro>", Invalid)]
    [InlineData("<ion@exemplu.ro>", Invalid)]
    [InlineData("ion@exemplu.ro", null)]
    [InlineData(" ", null)]
    [InlineData(null, null)]
    public void A_document_keeps_only_a_bare_address(string? email, string? message)
    {
        Check(new SavePurchaseOrderValidator(), new SavePurchaseOrder(null, 1, default, null, null, null, null, null, null, null, null, null, email, null, null, null, null, [], null),
            "SupplierEmail");
        Check(new RevisePurchaseOrderValidator(), new RevisePurchaseOrder(1, "motiv", null, null, null, null, null, null, email, null, null, [], [1]), "SupplierEmail");
        Check(new SaveRfqValidator(), new SaveRfq(null, null, null, null, null, null, null, null, [], [new RfqSupplierInput(1, null, null), new RfqSupplierInput(2, email, null)], null),
            "Suppliers[1].ContactEmail");
        Check(new InviteRfqSupplierValidator(), new InviteRfqSupplier(1, 2, email, null), "ContactEmail");
        Check(new SaveSupplierTermsValidator(), new SaveSupplierTerms(1, "RON", 30, null, 5, null, null, null, null, null, null, null, null, null, null, 1, email, null, null, null, false,
            null, false, null, null, null), "OrderEmail");

        void Check<T>(AbstractValidator<T> validator, T command, string field) =>
            Assert.Equal(message, validator.Validate(command).Errors.SingleOrDefault(e => e.PropertyName == field)?.ErrorMessage);
    }

    [Fact]
    public void An_address_longer_than_its_column_is_refused() =>
        Assert.Equal("Adresa de email are cel mult 200 de caractere.",
            Assert.Single(new InviteRfqSupplierValidator().Validate(new InviteRfqSupplier(1, 2, new string('a', 60) + "@" + string.Join('.', Enumerable.Repeat(new string('b', 60), 3)) + ".ro", null))
                .Errors).ErrorMessage);
}
