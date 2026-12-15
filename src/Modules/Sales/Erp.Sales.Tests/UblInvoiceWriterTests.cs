using System.Xml.Linq;
using Erp.Sales.Application.EInvoices;
using Erp.Sales.Contracts;

namespace Erp.Sales.Tests;

/// <summary>Vanzari V5.3: documentul e-Factura si XML-ul UBL CIUS-RO (V5-A8 partea locala, V5-A11 moneda TVA in lei).</summary>
public sealed class UblInvoiceWriterTests
{
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    private static EInvoiceSource Source(string currency = "RON", string? buyerCounty = "CJ", byte partnerType = 1, string sellerCity = "Sector 3",
        IReadOnlyList<EInvoiceLineRow>? lines = null, IReadOnlyList<EInvoiceVatRow>? vat = null) =>
        new(new EInvoiceHeaderRow(1, SalesInvoiceKind.Standard, "FV 10247", new DateOnly(2026, 12, 1), new DateOnly(2026, 11, 27), new DateOnly(2026, 12, 31),
                currency, currency == "RON" ? 1m : 5.0912m, currency == "RON" ? 229.5m : 1168.43m, "REF-77", "PO-1", null, null, null, "Mulțumim!", null, "30",
                "RO49AAAA1B31007593840000", SalesInvoiceStatus.Validated, SalesEInvoiceStatus.ToSend, 9, [1]),
            new EInvoiceSellerRow("Exemplu Distributie SRL", "123456", true, "J40/1234/2015", "Str. Exemplu 1", sellerCity, "030001", "B", "RO"),
            new EInvoiceBuyerRow("Market SRL", "RO654321", true, partnerType, "Str. Exemplu 3", "Cluj-Napoca", null, buyerCounty, "RO", "facturi@market.ro", null),
            lines ?? [new EInvoiceLineRow(1, "Apă minerală 0,5 l", "APA05", "C-9", "H87", 100m, 10m, 900m, "S", 21m),
                new EInvoiceLineRow(2, "Transport", null, null, "C62", 1m, 200m, 200m, "S", 21m)],
            vat ?? [new EInvoiceVatRow("S", 21m, 1100m, 231m, null, null)], []);

    [Fact]
    [Trait("Regula", "NET-30")]
    public void A_text_longer_than_the_RO_CIUS_limit_is_refused_not_cut()
    {
        var name = new string('a', 101);
        var (document, errors) = EInvoiceDocuments.Build(1, Source(lines: [new EInvoiceLineRow(1, name, "M1", null, "H87", 1m, 1100m, 1100m, "S", 21m)]));
        var error = Assert.Single(errors);
        Assert.Contains("Linia 1", error, StringComparison.Ordinal);
        Assert.Contains("100", error, StringComparison.Ordinal);
        Assert.Equal(name, document.Lines[0].Name);
    }

    private static XElement Root(EInvoiceSource source)
    {
        var (document, errors) = EInvoiceDocuments.Build(1, source);
        Assert.Empty(errors);
        return XDocument.Parse(UblInvoiceWriter.Write(document)).Root!;
    }

    [Fact]
    [Trait("Criteriu", "02.03-V5-A8")]
    public void The_invoice_is_written_as_ubl_cius_ro_with_totals_discount_and_the_bucharest_sector()
    {
        var root = Root(Source());
        Assert.Equal(UblInvoiceWriter.CustomizationId, root.Element(Cbc + "CustomizationID")!.Value);
        Assert.Equal(("FV 10247", "2026-12-01", "380", "2026-11-27"), (root.Element(Cbc + "ID")!.Value, root.Element(Cbc + "IssueDate")!.Value,
            root.Element(Cbc + "InvoiceTypeCode")!.Value, root.Element(Cbc + "TaxPointDate")!.Value));
        Assert.Null(root.Element(Cbc + "TaxCurrencyCode"));
        var seller = root.Element(Cac + "AccountingSupplierParty")!.Element(Cac + "Party")!;
        Assert.Equal(("SECTOR3", "RO-B"), (seller.Descendants(Cbc + "CityName").Single().Value, seller.Descendants(Cbc + "CountrySubentity").Single().Value));
        Assert.Equal("RO123456", seller.Element(Cac + "PartyTaxScheme")!.Element(Cbc + "CompanyID")!.Value);
        var buyer = root.Element(Cac + "AccountingCustomerParty")!.Element(Cac + "Party")!;
        Assert.Equal(("RO654321", "654321", "RO-CJ"), (buyer.Element(Cac + "PartyTaxScheme")!.Element(Cbc + "CompanyID")!.Value,
            buyer.Element(Cac + "PartyLegalEntity")!.Element(Cbc + "CompanyID")!.Value, buyer.Descendants(Cbc + "CountrySubentity").Single().Value));

        // Discountul liniei: pretul 10, valoarea bruta 1.000, reducerea 100, linia 900; totalurile din linii si rezumatul TVA.
        var line = root.Elements(Cac + "InvoiceLine").First();
        Assert.Equal(("100", "900.00", "100.00", "10"), (line.Element(Cbc + "InvoicedQuantity")!.Value, line.Element(Cbc + "LineExtensionAmount")!.Value,
            line.Element(Cac + "AllowanceCharge")!.Element(Cbc + "Amount")!.Value, line.Element(Cac + "Price")!.Element(Cbc + "PriceAmount")!.Value));
        Assert.Equal("H87", line.Element(Cbc + "InvoicedQuantity")!.Attribute("unitCode")!.Value);
        var totals = root.Element(Cac + "LegalMonetaryTotal")!;
        Assert.Equal(("1100.00", "1331.00", "1331.00"), (totals.Element(Cbc + "LineExtensionAmount")!.Value, totals.Element(Cbc + "TaxInclusiveAmount")!.Value,
            totals.Element(Cbc + "PayableAmount")!.Value));
        Assert.Equal("231.00", root.Element(Cac + "TaxTotal")!.Element(Cbc + "TaxAmount")!.Value);
        Assert.Equal("RO49AAAA1B31007593840000", root.Descendants(Cac + "PayeeFinancialAccount").Single().Element(Cbc + "ID")!.Value);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V5-A11")]
    public void A_eur_invoice_declares_the_vat_in_lei_as_tax_currency()
    {
        var root = Root(Source("EUR"));
        Assert.Equal(("EUR", "RON"), (root.Element(Cbc + "DocumentCurrencyCode")!.Value, root.Element(Cbc + "TaxCurrencyCode")!.Value));
        var totals = root.Elements(Cac + "TaxTotal").Select(t => t.Element(Cbc + "TaxAmount")!).ToList();
        Assert.Equal([("EUR", "231.00"), ("RON", "1168.43")], totals.Select(t => (t.Attribute("currencyID")!.Value, t.Value)));
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-4.7")]
    public void A_national_reason_without_a_vatex_code_goes_as_text_on_the_penalty_invoice()
    {
        var root = Root(Source(lines: [new EInvoiceLineRow(1, "Penalități", null, null, "C62", 1m, 12.6m, 12.6m, "E", 0m)],
            vat: [new EInvoiceVatRow("E", 0m, 12.6m, 0m, "RO-286-4-B", "Sumă care nu se cuprinde în baza de impozitare a TVA, art. 286 alin. (4) lit. b) Cod fiscal")]));
        var category = root.Element(Cac + "TaxTotal")!.Descendants(Cac + "TaxCategory").Single();
        Assert.Null(category.Element(Cbc + "TaxExemptionReasonCode"));
        Assert.StartsWith("Sumă care nu se cuprinde", category.Element(Cbc + "TaxExemptionReason")!.Value, StringComparison.Ordinal);
    }

    [Fact]
    public void Exempt_lines_carry_the_reason_and_an_individual_buyer_gets_thirteen_zeros()
    {
        var root = Root(Source(partnerType: 4, lines: [new EInvoiceLineRow(1, "Marfă", "M1", null, "H87", 10m, 50m, 500m, "K", 0m)],
            vat: [new EInvoiceVatRow("K", 0m, 500m, 0m, "VATEX-EU-IC", "Scutit cu drept de deducere, art. 294")]));
        var category = root.Element(Cac + "TaxTotal")!.Descendants(Cac + "TaxCategory").Single();
        Assert.Equal(("K", "0", "VATEX-EU-IC"), (category.Element(Cbc + "ID")!.Value, category.Element(Cbc + "Percent")!.Value,
            category.Element(Cbc + "TaxExemptionReasonCode")!.Value));
        var buyer = root.Element(Cac + "AccountingCustomerParty")!.Element(Cac + "Party")!;
        Assert.Null(buyer.Element(Cac + "PartyTaxScheme"));
        Assert.Equal(EInvoiceDocuments.AnonymousPersonId, buyer.Element(Cac + "PartyLegalEntity")!.Element(Cbc + "CompanyID")!.Value);
    }

    [Fact]
    public void Missing_county_and_a_bucharest_address_without_sector_are_reported_locally()
    {
        var (_, errors) = EInvoiceDocuments.Build(1, Source(buyerCounty: null, sellerCity: "București"));
        Assert.Equal(2, errors.Count);
        Assert.Contains(errors, e => e.Contains("județului", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("SECTOR1", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V5-A8")]
    public void The_cn_and_cpv_codes_are_written_as_item_classifications_after_the_seller_identification()
    {
        var root = Root(Source(lines: [new EInvoiceLineRow(1, "Apă minerală", "APA05", null, "H87", 10m, 10m, 100m, "S", 21m, "22011011", "15981000-8")],
            vat: [new EInvoiceVatRow("S", 21m, 100m, 21m, null, null)]));
        var item = root.Element(Cac + "InvoiceLine")!.Element(Cac + "Item")!;
        var classes = item.Elements(Cac + "CommodityClassification").Select(c => c.Element(Cbc + "ItemClassificationCode")!).ToList();
        Assert.Equal(["TSP", "STI"], classes.Select(c => (string)c.Attribute("listID")!));
        Assert.Equal(["22011011", "15981000-8"], classes.Select(c => c.Value));
        var order = item.Elements().Select(e => e.Name.LocalName).ToList();
        Assert.True(order.IndexOf("SellersItemIdentification") < order.IndexOf("CommodityClassification"));
        Assert.True(order.IndexOf("CommodityClassification") < order.IndexOf("ClassifiedTaxCategory"));
    }

    [Fact]
    public void A_unit_outside_the_en16931_code_list_is_reported_locally()
    {
        var (_, errors) = EInvoiceDocuments.Build(1, Source(lines: [new EInvoiceLineRow(1, "Marfă", "M1", null, "XYZ", 1m, 100m, 100m, "S", 21m, UneceKnown: false)],
            vat: [new EInvoiceVatRow("S", 21m, 100m, 21m, null, null)]));
        Assert.Contains(errors, e => e.Contains("XYZ", StringComparison.Ordinal));
    }

    private static EInvoiceSource Discounted(DiscountPresentation presentation)
    {
        var source = Source(lines:
            [new EInvoiceLineRow(1, "Apă minerală 0,5 l", "APA05", null, "H87", 100m, 1.70m, 170m, "S", 21m, ListPrice: 1.85m),
             new EInvoiceLineRow(2, "Ceai verde", "CEAI", null, "H87", 10m, 9m, 90m, "S", 9m, ListPrice: 10m)],
            vat: [new EInvoiceVatRow("S", 21m, 170m, 35.70m, null, null), new EInvoiceVatRow("S", 9m, 90m, 8.10m, null, null)]);
        return source with { Header = source.Header with { VatAmountRon = 43.80m, DiscountPresentation = presentation } };
    }

    [Fact]
    [Trait("Criteriu", "02.03-V2-A13")]
    public void Presentation_on_line_writes_the_gross_price_the_price_discount_and_the_net_price()
    {
        var root = Root(Discounted(DiscountPresentation.ShownOnLine));
        var price = root.Elements(Cac + "InvoiceLine").First().Element(Cac + "Price")!;
        var discount = price.Element(Cac + "AllowanceCharge")!;
        Assert.Equal(("1.7", "false", "0.15", "1.85"), (price.Element(Cbc + "PriceAmount")!.Value, discount.Element(Cbc + "ChargeIndicator")!.Value,
            discount.Element(Cbc + "Amount")!.Value, discount.Element(Cbc + "BaseAmount")!.Value));
        Assert.Empty(root.Elements(Cac + "AllowanceCharge"));
        Assert.Equal("260.00", root.Element(Cac + "LegalMonetaryTotal")!.Element(Cbc + "TaxExclusiveAmount")!.Value);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V2-A13")]
    public void Presentation_as_separate_line_writes_one_document_allowance_per_vat_rate()
    {
        var root = Root(Discounted(DiscountPresentation.SeparateLine));
        var allowances = root.Elements(Cac + "AllowanceCharge").Select(a => (a.Element(Cbc + "Amount")!.Value,
            a.Element(Cac + "TaxCategory")!.Element(Cbc + "Percent")!.Value, a.Element(Cbc + "AllowanceChargeReasonCode")!.Value)).ToList();
        Assert.Equal([("15.00", "21", "95"), ("10.00", "9", "95")], allowances);
        var first = root.Elements(Cac + "InvoiceLine").First();
        Assert.Equal(("185.00", "1.85"), (first.Element(Cbc + "LineExtensionAmount")!.Value, first.Element(Cac + "Price")!.Element(Cbc + "PriceAmount")!.Value));
        Assert.Null(first.Element(Cac + "Price")!.Element(Cac + "AllowanceCharge"));
        var totals = root.Element(Cac + "LegalMonetaryTotal")!;
        Assert.Equal(("285.00", "25.00", "260.00", "303.80"), (totals.Element(Cbc + "LineExtensionAmount")!.Value, totals.Element(Cbc + "AllowanceTotalAmount")!.Value,
            totals.Element(Cbc + "TaxExclusiveAmount")!.Value, totals.Element(Cbc + "PayableAmount")!.Value));
    }
}
