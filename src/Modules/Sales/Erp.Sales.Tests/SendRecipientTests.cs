using Erp.Sales.Application.Invoices;
using Erp.Sales.Application.Orders;
using Erp.Sales.Application.Proformas;
using Erp.Sales.Application.Quotes;
using FluentValidation;

namespace Erp.Sales.Tests;

/// <summary>Destinatarul scris la trimiterea unui document urmeaza regula unica a adreselor de email (R133, R167): fara nume in fata; lipsa lui e admisa.</summary>
public sealed class SendRecipientTests
{
    [Theory]
    [Trait("Criteriu", "NET-10")]
    [InlineData("Ion <ion@exemplu.ro>", false)]
    [InlineData("ion@exemplu.ro", true)]
    [InlineData(" ", true)]
    [InlineData(null, true)]
    public void A_document_is_sent_only_to_a_bare_address(string? recipient, bool valid)
    {
        Check(new SendOrderConfirmationValidator(), new SendOrderConfirmation(1, null, recipient));
        Check(new SendQuoteValidator(), new SendQuote(1, null, recipient, [1]));
        Check(new SendProformaValidator(), new SendProforma(1, null, recipient));
        Check(new SendInvoiceEmailValidator(), new SendInvoiceEmail(1, null, recipient));

        void Check<T>(AbstractValidator<T> validator, T command)
        {
            var result = validator.Validate(command);
            Assert.Equal(valid, result.IsValid);
            Assert.All(result.Errors, e => Assert.Equal("Recipient", e.PropertyName));
        }
    }
}
