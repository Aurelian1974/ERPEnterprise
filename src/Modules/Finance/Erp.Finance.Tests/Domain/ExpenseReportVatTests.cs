using Erp.Finance.Application.Accounting;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Contracts.Treasury;

namespace Erp.Finance.Tests.Domain;

/// <summary>Registrul de TVA al deconturilor si statusul e-Factura (02.02, C4 3.1; C4.1b).</summary>
public sealed class ExpenseReportVatTests
{
    [Fact]
    [Trait("Criteriu", "02.02-C4.1b")]
    public void Limited_deduction_leaves_the_non_deductible_vat_in_the_expense_and_receipts_become_vat_lines()
    {
        var day = new DateOnly(2026, 8, 5);
        var request = PostingAdapters.ExpenseReport(new DecontCheltuieliValidat(7, 3, null, 1240m, 0m, 0m,
        [
            new DecontLinie("CARBURANT", 1190m, 190m, null) { SupplierFiscalCode = "RO123", DocumentNo = "BON-1", DocumentDate = day, VatDeductionPercent = 50m },
            new DecontLinie("CAZARE", 50m, 0m, null),
            new DecontLinie("CAZARE", 238m, 38m, 77),
        ]), day);

        var components = request.Payload.Components;
        Assert.Equal([1095m, 50m], components.Where(c => c.Component == "Net").Select(c => c.AmountRon));
        Assert.Equal(95m, components.Single(c => c.Component == "Vat").AmountRon);
        var line = Assert.Single(request.Payload.VatLines!);
        Assert.Equal(("RO123", "BON-1", day, 1000m, 190m, 50m), (line.PartnerFiscalCode, line.DocumentNumber, line.DocumentDate, line.BaseRon, line.VatRon,
            line.DeductionPercent));
    }

    [Theory]
    [InlineData(EInvoiceStatus.Accepted, (byte)1)]
    [InlineData(EInvoiceStatus.ReceivedFromSpv, (byte)1)]
    [InlineData(EInvoiceStatus.Sent, (byte)1)]
    [InlineData(EInvoiceStatus.Rejected, (byte)2)]
    [InlineData(EInvoiceStatus.NotReceivedFromSpv, (byte)2)]
    [InlineData(EInvoiceStatus.NotApplicable, null)]
    public void The_e_invoice_status_of_the_register_row_follows_the_invoice(EInvoiceStatus status, byte? expected) =>
        Assert.Equal(expected, PostingAdapters.EInvoice(status));
}
