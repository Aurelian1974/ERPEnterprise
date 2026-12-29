using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.Purchasing.Application.Import;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Tests;

/// <summary>Rândurile de TVA și sumele de contat ale declarației vamale (R211; 02.04 A6 4.2, 02.02 C4 3.1).</summary>
[Trait("Criteriu", "02.04-A6-A16")]
public sealed class CustomsRulesTests
{
    private static readonly CustomsVatRate[] Rates = [new("S21", 21m, "S"), new("R11", 11m, "S"), new("E0", 0m, "E")];

    [Fact]
    public void The_deferral_certificate_has_one_type_for_all_rates()
    {
        var payload = CustomsRules.Accounting(Declaration(ImportVatPaymentMode.DeferralCertificate, Line(1, 1100m, 21m, 231m, 100m), Line(2, 1000m, 11m, 110m)), "DVI-1", 1m, Rates);

        Assert.Equal([new SupplierInvoiceVatLine("A-IMP-AM", "S21", 21m, 1100m, 231m, 231m), new("A-IMP-AM", "R11", 11m, 1000m, 110m, 110m)], payload.InvoiceVatLines!);
        Assert.Equal([("CustomsDuty", 100m), ("CustomsVatDeferred", 231m), ("CustomsVatDeferred", 110m)], payload.Components.Select(c => (c.Component, c.AmountRon)));
    }

    [Fact]
    public void Vat_paid_at_customs_goes_on_the_type_of_its_rate_and_the_line_without_vat_is_exempt_whatever_its_rate()
    {
        var payload = CustomsRules.Accounting(Declaration(ImportVatPaymentMode.PaidAtCustoms, Line(1, 1000m, 21m, 210m), Line(2, 1000m, 11m, 110m), Line(3, 500m, 21m, 0m)),
            "DVI-1", 1m, Rates);

        Assert.Equal([new SupplierInvoiceVatLine("A-IMP-S21", "S21", 21m, 1000m, 210m, 210m), new("A-IMP-S11", "R11", 11m, 1000m, 110m, 110m),
            new("A-IMP-E", "E0", 0m, 500m, 0m, 0m)], payload.InvoiceVatLines!);
        Assert.Equal([("CustomsVat", 210m), ("CustomsVat", 110m)], payload.Components.Select(c => (c.Component, c.AmountRon)));
    }

    [Fact]
    public void The_reversal_has_the_same_rows_and_amounts_with_the_opposite_sign()
    {
        var payload = CustomsRules.Accounting(Declaration(ImportVatPaymentMode.PaidAtCustoms, Line(1, 1100m, 21m, 231m, 100m)), "DVI-1", -1m, Rates);

        Assert.Equal([new SupplierInvoiceVatLine("A-IMP-S21", "S21", 21m, -1100m, -231m, -231m)], payload.InvoiceVatLines!);
        Assert.Equal([("CustomsDuty", -100m), ("CustomsVat", -231m)], payload.Components.Select(c => (c.Component, c.AmountRon)));
    }

    [Fact]
    public void A_declaration_validated_with_a_rate_that_did_not_exist_is_reversed_without_vat_rows()
    {
        // Validată înainte de verificarea cotei: nota ei se inversează oricum din nota originală, deci stornarea nu se oprește.
        var payload = CustomsRules.Accounting(Declaration(ImportVatPaymentMode.PaidAtCustoms, Line(1, 1000m, 21m, 210m), Line(2, 1000m, 20m, 200m)), "DVI-1", -1m, Rates);

        Assert.Null(payload.InvoiceVatLines);
        Assert.Equal([-210m, -200m], payload.Components.Select(c => c.AmountRon));
    }

    [Theory]
    [InlineData(21, 210, false)] // exact
    [InlineData(21, 211, false)] // 1 leu diferență e rotunjirea vămii
    [InlineData(21, 200, true)] // cota corectată de la 20%, TVA-ul nu
    [InlineData(11, 210, true)]
    [InlineData(21, 0, false)] // scutită
    public void The_vat_of_the_line_is_compared_with_its_rate(int rate, int vat, bool warned) =>
        Assert.Equal(warned, CustomsRules.VatWarnings([(1, "39191080", 1000m, rate, vat)], "x").Any());

    private static CustomsDeclarationLineDto Line(short itemNo, decimal vatBase, decimal rate, decimal vat, decimal duty = 0m) =>
        new(itemNo, itemNo, "39191080", "CN", "100", null, null, 1m, null, 250m, vatBase - duty, null, null, null, null, 0m, duty, 0m, 0m, 0m, 0m, vatBase, rate, vat);

    private static CustomsDeclarationDetail Declaration(ImportVatPaymentMode mode, params CustomsDeclarationLineDto[] lines) =>
        new(new CustomsDeclarationHeaderDto(7, "DVI-1", 1, 5, "Ningbo Test Co.", "26ROCT1900I0000001", new DateOnly(2026, 6, 10), null, null, "CN", "CN", "100", null, null, "USD",
            4m, "4000", mode, lines.Sum(l => l.CustomsValueRon), lines.Sum(l => l.DutyRon), 0m, 0m, lines.Sum(l => l.VatBaseRon), lines.Sum(l => l.VatRon),
            CustomsDeclarationStatus.Draft, null, null, []), lines, []);
}
