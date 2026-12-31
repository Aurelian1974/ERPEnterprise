using Erp.Core.Contracts;
using Erp.Purchasing.Application.Invoices;

namespace Erp.Purchasing.Tests;

/// <summary>TVA-ul liniei din e-Factura (A5 4.7, R303): cota după categorie, procent și data facturii, tipul de operațiune, motivul scutirii citit din XML.</summary>
[Trait("Criteriu", "02.04-A5-4.7")]
public sealed class EInvoiceVatTests
{
    private const int S21 = 1, S19 = 3, S11 = 2, Special21 = 9, E0 = 7, O0 = 11;

    private static readonly DateOnly Change = new(2025, 8, 1);

    private static readonly IReadOnlyList<EInvoiceVatRate> Rates =
    [
        new(S21, 21m, "S", Change, null), new(S11, 11m, "S", Change, null), new(S19, 19m, "S", new(2017, 1, 1), Change.AddDays(-1)),
        new(Special21, 21m, "S", Change, null), new(E0, 0m, "E", new(2017, 1, 1), null), new(O0, 0m, "O", new(2017, 1, 1), null),
    ];

    private static InvoicePartnerData Partner(string country = "RO", bool isEu = true, bool inactive = false) =>
        new(1, country, isEu, true, false, inactive, true, true, false, null, null, null);

    private static InvoiceLineVat Vat(string category, decimal percent, DateOnly date, InvoicePartnerData? partner = null, int own = S21, bool service = true) =>
        new EInvoiceLineVat(1, category, percent, date, Rates).For(partner ?? Partner(), own, 21m, service);

    [Fact]
    public void The_rate_is_the_one_of_the_xml_valid_on_the_invoice_date()
    {
        Assert.Equal(new InvoiceLineVat(S11, 11m, "A-S11"), Vat("S", 11m, new(2026, 12, 1)));
        Assert.Equal(new InvoiceLineVat(S19, 19m, "A-S19"), Vat("S", 19m, new(2025, 7, 31)));
        // 19% pe o factură emisă după 01.08.2025: cota veche, nu cea a articolului.
        Assert.Equal(new InvoiceLineVat(S19, 19m, "A-S19"), Vat("S", 19m, new(2026, 12, 1)));
        // La 0% hotărăște categoria.
        Assert.Equal(new InvoiceLineVat(E0, 0m, "A-S0"), Vat("E", 0m, new(2026, 12, 1)));
        Assert.Equal(new InvoiceLineVat(O0, 0m, "A-S0"), Vat("O", 0m, new(2026, 12, 1)));
    }

    [Fact]
    public void Of_two_rates_with_the_same_percent_the_one_of_the_source_or_of_the_item_is_kept_while_it_is_valid()
    {
        Assert.Equal(Special21, Vat("S", 21m, new(2026, 12, 1), own: Special21).VatRateId);
        Assert.Equal(S21, Vat("S", 21m, new(2026, 12, 1), own: S21).VatRateId);
        var renewed = new EInvoiceLineVat(1, "S", 19m, new(2026, 12, 1), [.. Rates, new(12, 19m, "S", new(2026, 1, 1), null)]);
        Assert.Equal(12, renewed.For(Partner(), S19, 19m, true).VatRateId);
        // Niciuna nu e valabilă la data facturii: cea veche, nu cea care intră în vigoare mai târziu.
        var future = new EInvoiceLineVat(1, "S", 19m, new(2026, 12, 1), [.. Rates, new(13, 19m, "S", new(2027, 1, 1), null)]);
        Assert.Equal(S19, future.For(Partner(), S21, 21m, true).VatRateId);
    }

    [Fact]
    public void A_rate_missing_from_the_nomenclature_is_refused_with_the_line_and_the_rate()
    {
        var error = Assert.Throws<ErpException>(() => new EInvoiceLineVat(3, "S", 7.5m, new(2026, 12, 1), Rates).For(Partner(), S21, 21m, true));
        Assert.Equal((InboxErrorCodes.VatRateUnknown, ErpErrorKind.Validation), (error.Code, error.Kind));
        Assert.Contains("Linia 3", error.Message, StringComparison.Ordinal);
        Assert.Contains("7,5% (categoria S)", error.Message, StringComparison.Ordinal);
        // Categoria contează și ea: 0% cu categoria K nu ia cota altei categorii.
        Assert.Equal(InboxErrorCodes.VatRateUnknown, Assert.Throws<ErpException>(() => Vat("K", 0m, new(2026, 12, 1))).Code);
    }

    [Fact]
    public void Reverse_charge_and_imports_take_the_rate_of_the_source_or_of_the_item()
    {
        Assert.Equal(new InvoiceLineVat(S21, 21m, "A-AE"), Vat("AE", 0m, new(2026, 12, 1)));
        // Taxarea inversă trece înaintea furnizorului inactiv; fără ea, furnizorul inactiv rămâne nedeductibil.
        Assert.Equal("A-AE", Vat("AE", 0m, new(2026, 12, 1), Partner(inactive: true)).OperationType);
        Assert.Equal(new InvoiceLineVat(S11, 11m, "A-NOD"), Vat("S", 11m, new(2026, 12, 1), Partner(inactive: true)));
        // Furnizorul din UE rămâne pe achiziția intracomunitară, oricare ar fi categoria din XML.
        Assert.Equal(new InvoiceLineVat(S21, 21m, "A-IC-S"), Vat("AE", 0m, new(2026, 12, 1), Partner("DE")));
        Assert.Equal(new InvoiceLineVat(S21, 21m, "A-IC-B"), Vat("K", 0m, new(2026, 12, 1), Partner("DE"), service: false));
        Assert.Equal(new InvoiceLineVat(S21, 21m, "A-IMP"), Vat("G", 0m, new(2026, 12, 1), Partner("CN", isEu: false), service: false));
    }

    [Fact]
    public void The_exemption_reason_of_the_category_is_read_on_its_lines()
    {
        var xml = EInvoiceXml.Invoice("CH 1", "14399840", new(2026, 12, 1), [new("CH", "Chirie", 1m, 100m, 0m, "E"), new("EN", "Energie", 1m, 50m, 21m)], "vatex-eu-135",
            " Scutit, art. 292 alin. (2) ");
        var invoice = UblInvoiceReader.Parse(xml);
        Assert.Equal([("E", 0m, "VATEX-EU-135", "Scutit, art. 292 alin. (2)"), ("S", 21m, null, null)],
            invoice.Lines.Select(l => (l.VatCategory, l.VatRatePct, l.VatExemptionReasonCode, l.VatExemptionReason)));

        // Motivul scris pe linie e al ei; fără niciun motiv în XML, linia rămâne fără.
        var onLine = xml.Replace("<cbc:ID>E</cbc:ID><cbc:Percent>0</cbc:Percent><cac:TaxScheme>",
            "<cbc:ID>E</cbc:ID><cbc:Percent>0</cbc:Percent><cbc:TaxExemptionReason>Al liniei</cbc:TaxExemptionReason><cac:TaxScheme>", StringComparison.Ordinal);
        Assert.Equal(("VATEX-EU-135", "Al liniei"), UblInvoiceReader.Parse(onLine).Lines.Select(l => (l.VatExemptionReasonCode!, l.VatExemptionReason!)).First());
        Assert.All(UblInvoiceReader.Parse(UblInvoiceReaderTests.Sample).Lines, l => Assert.Equal((null, null), (l.VatExemptionReasonCode, l.VatExemptionReason)));
    }
}
