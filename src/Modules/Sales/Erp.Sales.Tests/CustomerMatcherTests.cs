using Erp.Sales.Application.Catalog;
using Erp.Sales.Contracts;

namespace Erp.Sales.Tests;

/// <summary>Potrivirea liniilor primite de la client cu catalogul (02.03, V1 4.4), pasii 1–6, fara baza de date.</summary>
public sealed class CustomerMatcherTests
{
    private const int Buc = 1;
    private const int Bax = 2;

    // Catalogul Mega Retail: APA05 la bax (codul lor 100234), CEAI05 la bucata, cu denumire, si un rand doar cu denumire.
    private static readonly CustomerMatchData Data = new(
        [
            new CustomerCatalogRow(11, 501, "100234", "apa plata 0,5l bax 12", Bax),
            new CustomerCatalogRow(12, 502, "100 777", "ceai rece piersica 0,5l", Buc),
            new CustomerCatalogRow(13, 503, null, "apa minerala izvorul carpatilor 1,5l", Buc),
        ],
        [new UomCodeRow(Buc, "H87"), new UomCodeRow(Bax, "XBX")],
        [new CodeVariantRow("APA15", 504, null)],
        [new CodeVariantRow("5940000123457", 501, Buc), new CodeVariantRow("5940000999999", 505, null), new CodeVariantRow("5940000999999", 506, null)]);

    private static CustomerIncomingLine Line(string? ourCode = null, string? gtin = null, string? code = null, string? name = null, string? uom = null) =>
        new(ourCode, gtin, code, name, uom, 10m, null);

    [Fact]
    [Trait("Criteriu", "02.03-V1-A12")]
    public void Our_code_comes_first_then_the_gtin_with_its_unit()
    {
        Assert.Equal((504, CustomerMatchStep.OurCode), Pick(CustomerMatcher.Match(Line(ourCode: "apa15", code: "100234", uom: "XBX"), Data)));
        var gtin = CustomerMatcher.Match(Line(gtin: "5940000123457", uom: "XBX"), Data);
        Assert.Equal((501, CustomerMatchStep.Gtin, Buc), (gtin.ItemVariantId!.Value, gtin.Step!.Value, gtin.UomId!.Value));
        // Un cod de bare care duce la doua variante nu e sigur: trece la pasii urmatori.
        Assert.Equal(CustomerMatchConfidence.None, CustomerMatcher.Match(Line(gtin: "5940000999999"), Data).Confidence);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V1-A12")]
    public void Customer_code_matches_with_the_same_unit_or_alone_with_the_unit_to_confirm()
    {
        var sameUom = CustomerMatcher.Match(Line(code: "100234", uom: "XBX"), Data);
        Assert.Equal((501, CustomerMatchStep.CustomerCodeAndUom, Bax, 11), (sameUom.ItemVariantId!.Value, sameUom.Step!.Value, sameUom.UomId!.Value, sameUom.CustomerItemId!.Value));

        // Codul cu spatii si alt UM: un singur rand, deci sigur, dar UM-ul liniei difera de cel din catalog.
        var other = CustomerMatcher.Match(Line(code: "100777", uom: "XBX"), Data);
        Assert.Equal((502, CustomerMatchStep.CustomerCode, true), (other.ItemVariantId!.Value, other.Step!.Value, other.UomToConfirm));
        Assert.False(CustomerMatcher.Match(Line(code: "100777", uom: "H87"), Data).UomToConfirm);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V1-A12")]
    public void Names_match_exactly_after_normalization_and_partially_only_as_a_proposal()
    {
        var exact = CustomerMatcher.Match(Line(name: "  Apă minerală  Izvorul Carpaților 1,5L "), Data);
        Assert.Equal((503, CustomerMatchStep.CatalogName, CustomerMatchConfidence.Certain), (exact.ItemVariantId!.Value, exact.Step!.Value, exact.Confidence));

        var partial = CustomerMatcher.Match(Line(name: "Ceai rece piersica 0,5L promo"), Data);
        Assert.Equal((502, CustomerMatchStep.CatalogNamePartial, CustomerMatchConfidence.Probable), (partial.ItemVariantId!.Value, partial.Step!.Value, partial.Confidence));

        // Sub 12 caractere comune nu se propune nimic.
        Assert.Equal(CustomerMatchConfidence.None, CustomerMatcher.Match(Line(name: "apa plata"), Data).Confidence);
    }

    private static (int, CustomerMatchStep) Pick(CustomerMatchResult r) => (r.ItemVariantId!.Value, r.Step!.Value);
}
