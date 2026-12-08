using Erp.Finance.Application.Declarations;
using Erp.Integrations.Contracts;

namespace Erp.Finance.Tests.Domain;

/// <summary>Potrivirea facturilor SPV cu registrul de TVA (C4 3.4; 02.14 4.6, I5).</summary>
public sealed class SpvInvoiceMatchingTests
{
    [Fact]
    [Trait("Criteriu", "02.14-I5-A1")]
    public void Received_invoices_match_on_the_supplier_code_without_ro_and_the_number_without_separators()
    {
        var received = new[] { Spv("RO14399840", "fa 2026/12"), Spv("14399840", "FA-2026-13"), Spv("18547290", "FA 2026/12") };
        var registered = new[] { new RegisteredPurchaseKey("14399840", "FA2026.12"), new RegisteredPurchaseKey("RO 18547290", "X1") };

        var unregistered = SpvInvoiceMatching.ReceivedNotRegistered(received, registered);

        Assert.Equal(["FA-2026-13", "FA 2026/12"], unregistered.Select(i => i.InvoiceNumber));
    }

    [Fact]
    [Trait("Criteriu", "02.14-I5-A1")]
    public void Issued_invoices_without_a_sent_message_are_missing()
    {
        var sales = new[]
        {
            new RegisteredSalesInvoice(1, "FV 0001", new DateOnly(2026, 10, 1), "1", null, 100m, 21m),
            new RegisteredSalesInvoice(2, "FV 0002", new DateOnly(2026, 10, 2), "1", null, 100m, 21m),
        };

        var missing = SpvInvoiceMatching.IssuedNotInSpv(sales, [Spv("1", "fv0001")]);

        Assert.Equal(2, Assert.Single(missing).SourceDocumentId);
    }

    private static SpvInvoiceDto Spv(string partner, string number) =>
        new(1, 1, null, SpvDirection.Received, partner, null, number, new DateOnly(2026, 10, 1), "RON", 100m, 21m, 121m, false);
}
