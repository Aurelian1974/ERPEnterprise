using System.Xml.Linq;
using Erp.Sales.Application.Credits;
using Erp.Sales.Application.EInvoices;
using Erp.Sales.Application.Returns;
using Erp.Sales.Contracts;

namespace Erp.Sales.Tests;

/// <summary>Vanzari V6.1: repartizarea unei reduceri pe cote, restul de creditat al unei linii, politica de retur si nota de credit in UBL (V6-A10).</summary>
public sealed class CreditNoteTests
{
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    [Fact]
    [Trait("Criteriu", "02.03-V6-A7")]
    public void A_value_credit_is_split_by_the_bases_of_the_vat_rates_and_the_last_share_takes_the_rounding()
    {
        // 268.900,00 la 3 % = 8.067,00, pe bazele 211.300,00 (11 %) si 57.600,00 (21 %).
        Assert.Equal([6339.00m, 1728.00m], CreditCalculator.Split(8067.00m, [211300m, 57600m], TestPrecision.Default));
        Assert.Equal([33.33m, 33.33m, 33.34m], CreditCalculator.Split(100m, [1m, 1m, 1m], TestPrecision.Default));
        Assert.Equal(100m, CreditCalculator.Split(100m, [3m, 7m, 11m], TestPrecision.Default).Sum());
    }

    [Fact]
    [Trait("Criteriu", "02.03-V6-A5")]
    public void The_last_partial_reversal_of_a_line_takes_what_is_left_of_its_value()
    {
        // Linia de 3 bucati la 100,00: doua stornari de cate o bucata iau 33,33, ultima ia restul de 33,34.
        Assert.Equal(33.33m, CreditCalculator.ReversedNet(100m, 3m, 0m, 0m, 1m, TestPrecision.Default));
        Assert.Equal(33.34m, CreditCalculator.ReversedNet(100m, 3m, 2m, 66.66m, 1m, TestPrecision.Default));
        Assert.Equal(100m, CreditCalculator.ReversedNet(100m, 3m, 0m, 0m, 3m, TestPrecision.Default));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V6-A1")]
    public void The_return_policy_limits_the_days_since_delivery_and_the_accepted_reasons()
    {
        var policy = new ReturnPolicyDto(1, "STD", "Standard", 30, false, 14, 0m, 1, true, true, [1], [3, 4]);
        var delivered = new DateOnly(2026, 11, 1);
        Assert.True(ReturnPolicyRules.WithinDays(policy, delivered, delivered.AddDays(30)));
        Assert.False(ReturnPolicyRules.WithinDays(policy, delivered, delivered.AddDays(31)));
        Assert.True(ReturnPolicyRules.AcceptsReason(policy, 3));
        Assert.False(ReturnPolicyRules.AcceptsReason(policy, 5));
        Assert.True(ReturnPolicyRules.AcceptsReason(policy with { ReasonIds = [] }, 5));
    }

    private static EInvoiceSource Credit(short format, IReadOnlyList<EInvoicePrepaidRow>? originals = null) =>
        new(new EInvoiceHeaderRow(2, SalesInvoiceKind.Standard, "FV 10270", new DateOnly(2026, 12, 4), null, new DateOnly(2026, 12, 4), "RON", 1m, -7.31m, null, null,
                null, null, null, null, null, "30", "RO49AAAA1B31007593840000", SalesInvoiceStatus.Validated, SalesEInvoiceStatus.ToSend, 9, [1], IsReversal: true,
                CreditNoteFormat: format),
            new EInvoiceSellerRow("Exemplu Distributie SRL", "123456", true, "J40/1234/2015", "Str. Exemplu 1", "Sector 3", "030001", "B", "RO"),
            new EInvoiceBuyerRow("Market SRL", "RO654321", true, 1, "Str. Exemplu 3", "Cluj-Napoca", null, "CJ", "RO", "facturi@market.ro", null),
            [new EInvoiceLineRow(1, "Ceai verde 0,5 l", "CEAI05", null, "H87", -12m, 2.90m, -34.80m, "S", 21m)],
            [new EInvoiceVatRow("S", 21m, -34.80m, -7.31m, null, null)], originals ?? [new EInvoicePrepaidRow("FV 10247", new DateOnly(2026, 12, 1))]);

    [Fact]
    [Trait("Criteriu", "02.03-V6-A10")]
    public void A_credit_note_is_a_ubl_credit_note_381_with_positive_values_and_the_billing_reference()
    {
        var (document, errors) = EInvoiceDocuments.Build(1, Credit(381));
        Assert.Empty(errors);
        var root = XDocument.Parse(UblInvoiceWriter.Write(document)).Root!;
        Assert.Equal(("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"), (root.Name.LocalName, root.Name.NamespaceName));
        Assert.Equal("381", root.Element(Cbc + "CreditNoteTypeCode")!.Value);
        Assert.Null(root.Element(Cbc + "DueDate"));
        var reference = root.Element(Cac + "BillingReference")!.Element(Cac + "InvoiceDocumentReference")!;
        Assert.Equal(("FV 10247", "2026-12-01"), (reference.Element(Cbc + "ID")!.Value, reference.Element(Cbc + "IssueDate")!.Value));
        var line = root.Elements(Cac + "CreditNoteLine").Single();
        Assert.Equal(("12", "34.80"), (line.Element(Cbc + "CreditedQuantity")!.Value, line.Element(Cbc + "LineExtensionAmount")!.Value));
        Assert.Equal("7.31", root.Element(Cac + "TaxTotal")!.Element(Cbc + "TaxAmount")!.Value);
        Assert.Equal("42.11", root.Element(Cac + "LegalMonetaryTotal")!.Element(Cbc + "PayableAmount")!.Value);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V6-A10")]
    public void With_the_380_setting_the_credit_note_is_an_invoice_with_negative_values()
    {
        var (document, errors) = EInvoiceDocuments.Build(1, Credit(380));
        Assert.Empty(errors);
        var root = XDocument.Parse(UblInvoiceWriter.Write(document)).Root!;
        Assert.Equal(("Invoice", "380"), (root.Name.LocalName, root.Element(Cbc + "InvoiceTypeCode")!.Value));
        Assert.Equal("FV 10247", root.Element(Cac + "BillingReference")!.Element(Cac + "InvoiceDocumentReference")!.Element(Cbc + "ID")!.Value);
        var line = root.Elements(Cac + "InvoiceLine").Single();
        Assert.Equal(("-12", "-34.80"), (line.Element(Cbc + "InvoicedQuantity")!.Value, line.Element(Cbc + "LineExtensionAmount")!.Value));
        Assert.Equal("-42.11", root.Element(Cac + "LegalMonetaryTotal")!.Element(Cbc + "PayableAmount")!.Value);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V6-A10")]
    public void A_credit_note_without_the_original_invoice_or_a_period_is_not_sent()
    {
        var (_, errors) = EInvoiceDocuments.Build(1, Credit(381, []));
        Assert.NotEmpty(errors);
    }
}
