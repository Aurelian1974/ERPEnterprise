using Erp.Purchasing.Application.Catalog;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Tests;

/// <summary>Potrivirea in cascada a liniilor primite (02.04, A1 4.3), ca tabel de cazuri (A1-A7). Fara baza de date.</summary>
public sealed class SupplierMatcherTests
{
    private const int Buc = 1, Box = 2, Kg = 3;
    private const int Apa05 = 10, Apa15 = 11, Rent = 12, Sugar = 13;

    private static SupplierMatchData Data() => new(
        Catalog:
        [
            new CatalogRow(1, Apa05, "AP-05", SupplierMatcher.Normalize("Apă plată 0,5 L PET"), "5941234567890", Buc),
            new CatalogRow(2, Apa15, "AP-15", SupplierMatcher.Normalize("Apă plată 1,5 L PET"), "5941234567891", Buc),
            new CatalogRow(3, Apa05, "BX-1", SupplierMatcher.Normalize("Apă plată 0,5 L baxuri"), null, Buc),
            new CatalogRow(4, Apa15, "BX-1", null, null, Box),
            new CatalogRow(5, Sugar, "ZH-9", SupplierMatcher.Normalize("Zahăr cristal"), null, Kg),
        ],
        Rules: [new MatchRuleRow(1, SupplierMatcher.Normalize("Chirie * contract 12/2024*"), Rent, 10, 77, 5)],
        UomMaps: [new UomMapRow("H87", Apa15, Box), new UomMapRow("CRT", null, Box)],
        UomCodes: [new UomCodeRow(Buc, "H87"), new UomCodeRow(Box, "XBX"), new UomCodeRow(Kg, "KGM")],
        VariantCodes: [new CodeVariantRow("APA05-SKU", Apa05)],
        Barcodes: [new CodeVariantRow("5949999000011", Sugar), new CodeVariantRow("5949999000028", Apa05), new CodeVariantRow("5949999000028", Apa15)]);

    private static IncomingLine Line(string name = "", string? seller = null, string? buyer = null, string? gtin = null, string? uom = null) =>
        new(seller, buyer, gtin, name, uom, 1m, null, null);

    public static TheoryData<IncomingLine, int?, MatchStep?, MatchConfidence> Cases => new()
    {
        // 1. Codul cumparatorului = SKU-ul nostru, fara diferenta de majuscule.
        { Line("orice", buyer: "apa05-sku"), Apa05, MatchStep.BuyerCode, MatchConfidence.Certain },
        // 2. GTIN-ul din catalog castiga in fata unei denumiri identice cu alt articol.
        { Line("Apă plată 1,5 L PET", gtin: "5941234567890"), Apa05, MatchStep.Gtin, MatchConfidence.Certain },
        // 2. Cod de bare din Nucleu cu o singura varianta; cu doua variante nu se aplica.
        { Line("necunoscut", gtin: "5949999000011"), Sugar, MatchStep.Gtin, MatchConfidence.Certain },
        { Line("necunoscut", gtin: "5949999000028"), null, null, MatchConfidence.None },
        // 3. Codul vanzatorului (fara spatii si majuscule) + UM-ul rezolvat prin UN/ECE.
        { Line("x", seller: "ap - 05", uom: "H87"), Apa05, MatchStep.SupplierCodeAndUom, MatchConfidence.Certain },
        // 3. Maparea UM-ului furnizorului (pe varianta sau generala) are prioritate fata de Nucleu: CRT inseamna baxul, deci codul BX-1 duce la randul in baxuri.
        { Line("x", seller: "BX-1", uom: "CRT"), Apa15, MatchStep.SupplierCodeAndUom, MatchConfidence.Certain },
        // 3. Doua variante cu acelasi cod si UM-uri diferite, UM-ul liniei valabil pentru ambele: nu se alege la intamplare.
        { Line("x", seller: "BX-1", uom: "H87"), null, null, MatchConfidence.None },
        // 4. Un singur rand cu acest cod, in alt UM.
        { Line("x", seller: "ZH-9", uom: "H87"), Sugar, MatchStep.SupplierCode, MatchConfidence.Certain },
        // 4. Doua randuri cu acelasi cod, in alte UM-uri decat cel al liniei: nu se alege la intamplare.
        { Line("x", seller: "BX-1", uom: "KGM"), null, null, MatchConfidence.None },
        // 5. Regula pe denumire, fara diferenta de diacritice si de spatii.
        { Line("CHIRIE  spațiu iulie  Contract 12/2024 anexa 3"), Rent, MatchStep.NameRule, MatchConfidence.Certain },
        { Line("Chirie spatiu contract 13/2024"), null, null, MatchConfidence.None },
        // 6. Denumirea identica dupa normalizare.
        { Line("  ZAHAR   cristal "), Sugar, MatchStep.CatalogName, MatchConfidence.Certain },
        // 6b. Denumirea contine una din catalog: doar se propune.
        { Line("Zahăr cristal sac 25 kg"), Sugar, MatchStep.CatalogNamePartial, MatchConfidence.Probable },
        { Line("Apă plată 1,5 L PET ambalaj nou"), Apa15, MatchStep.CatalogNamePartial, MatchConfidence.Probable },
        // Nimic de potrivit.
        { Line("Serviciu de transport"), null, null, MatchConfidence.None },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    [Trait("Criteriu", "02.04-A1-A7")]
    public void Lines_are_matched_in_the_order_of_the_cascade(IncomingLine line, int? variant, MatchStep? step, MatchConfidence confidence)
    {
        var result = SupplierMatcher.Match(line, Data());

        Assert.Equal((variant, step, confidence), (result.ItemVariantId, result.Step, result.Confidence));
    }

    [Fact]
    public void A_name_rule_carries_the_suggested_cost_center_and_project_and_the_lowest_priority_number_wins()
    {
        var data = Data() with
        {
            Rules = [new MatchRuleRow(1, "chirie*", Sugar, 50, null, null), new MatchRuleRow(2, "chirie*contract*", Rent, 10, 77, 5)],
        };

        var result = SupplierMatcher.Match(Line("Chirie contract 12"), data);

        Assert.Equal((Rent, 77, 5), (result.ItemVariantId, result.SuggestedCostCenterId, result.SuggestedProjectId));
    }

    [Theory]
    [InlineData("chirie * contract 12/2024*", "chirie sediu contract 12/2024 anexa", true)]
    [InlineData("chirie * contract 12/2024*", "chirie contract 12/2024", false)]   // spatiile din jurul lui * se pastreaza: "chirie " + orice + " contract"
    [InlineData("*energie*", "factura energie electrica", true)]
    [InlineData("abc", "abcd", false)]
    [InlineData("a*b*c", "a1b2c", true)]
    [InlineData("a*b*c", "acb", false)]
    public void Patterns_use_only_the_star_as_wildcard(string pattern, string text, bool expected) =>
        Assert.Equal(expected, SupplierMatcher.WildcardMatch(pattern, text));

    [Fact]
    public void Regular_expression_characters_in_a_pattern_are_plain_text()
    {
        Assert.True(SupplierMatcher.WildcardMatch("a.c(1)", "a.c(1)"));
        Assert.False(SupplierMatcher.WildcardMatch("a.c", "abc"));
    }
}
