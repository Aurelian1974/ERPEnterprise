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
            new CatalogRow(1, Apa05, "AP-05", SupplierMatcher.Normalize("Apă plată 0,5 L PET"), "5941234567890", Buc, 1),
            new CatalogRow(2, Apa15, "AP-15", SupplierMatcher.Normalize("Apă plată 1,5 L PET"), "5941234567891", Buc, 1),
            new CatalogRow(3, Apa05, "BX-1", SupplierMatcher.Normalize("Apă plată 0,5 L baxuri"), null, Buc, 2),
            new CatalogRow(4, Apa15, "BX-1", null, null, Box, 2),
            new CatalogRow(5, Sugar, "ZH-9", SupplierMatcher.Normalize("Zahăr cristal"), null, Kg, 3),
        ],
        Rules: [new MatchRuleRow(1, SupplierMatcher.Normalize("Chirie * contract 12/2024*"), Rent, 10, 77, 5)],
        UomMaps: [new UomMapRow("H87", Apa15, Box), new UomMapRow("CRT", null, Box), new UomMapRow("PK", Apa15, Box)],
        UomCodes: [new UomCodeRow(Buc, "H87"), new UomCodeRow(Box, "XBX"), new UomCodeRow(Kg, "KGM")],
        VariantCodes: [new CodeVariantRow("APA05-SKU", Apa05)],
        Barcodes: [new CodeVariantRow("5949999000011", Sugar), new CodeVariantRow("5949999000028", Apa05), new CodeVariantRow("5949999000028", Apa15)],
        OtherNames:
        [
            new OtherSupplierNameRow(SupplierMatcher.Normalize("Cafea boabe 1 kg"), Sugar, Kg),
            new OtherSupplierNameRow(SupplierMatcher.Normalize("Zahăr cristal"), Apa05, Buc),
            new OtherSupplierNameRow(SupplierMatcher.Normalize("Hârtie A4"), Apa05, Buc), new OtherSupplierNameRow(SupplierMatcher.Normalize("Hârtie A4"), Sugar, Kg),
        ],
        DefaultItemVariantId: null,
        CatalogUnits: []);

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
        // 3. Maparea scrisa numai pe varianta ajunge, chiar daca unitatea liniei nu are alt inteles.
        { Line("x", seller: "BX-1", uom: "PK"), Apa15, MatchStep.SupplierCodeAndUom, MatchConfidence.Certain },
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
        // 8. Denumirea identica la alt furnizor, la un singur articol: se propune; la doua articole diferite, nimic; catalogul propriu are intaietate.
        { Line("CAFEA boabe  1 kg"), Sugar, MatchStep.OtherSupplierName, MatchConfidence.Probable },
        { Line("Hartie A4"), null, null, MatchConfidence.None },
        { Line("Zahăr cristal"), Sugar, MatchStep.CatalogName, MatchConfidence.Certain },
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

    /// <summary>Regula firmei trece inaintea randului invatat (3), valabil in toate firmele, dupa cod si dupa GTIN; cel scris de om (1) sau importat (2) ramane inaintea ei.</summary>
    [Theory]
    [InlineData(3, "AP-05", null, Rent, MatchStep.NameRule)]
    [InlineData(3, null, "5941234567890", Rent, MatchStep.NameRule)]
    [InlineData(1, "AP-05", null, Apa05, MatchStep.SupplierCodeAndUom)]
    [InlineData(2, null, "5941234567890", Apa05, MatchStep.Gtin)]
    public void A_name_rule_wins_over_a_learned_row_but_not_over_a_written_one(byte source, string? code, string? gtin, int expected, MatchStep step)
    {
        var data = Data() with
        {
            Catalog = [new CatalogRow(1, Apa05, "AP-05", SupplierMatcher.Normalize("Apă plată"), "5941234567890", Buc, source)],
            Rules = [new MatchRuleRow(1, "apa*", Rent, 100, 77, null)],
        };

        var result = SupplierMatcher.Match(new IncomingLine(code, null, gtin, "Apă plată", "H87", 1m, 1m, null), data);

        Assert.Equal((expected, step), (result.ItemVariantId, result.Step));
        // Fara regula, randul invatat castiga ca pana acum.
        Assert.Equal(Apa05, SupplierMatcher.Match(new IncomingLine(code, null, gtin, "Apă plată", "H87", 1m, 1m, null), data with { Rules = [] }).ItemVariantId);
    }

    /// <summary>
    /// Linia isi gaseste intai randul invatat chiar din ea (codul, fara cod denumirea, si unitatea furnizorului), oricate altele s-au invatat pe acelasi cod, pe aceeasi
    /// denumire sau pe acelasi cod de bare; unitatea nu trebuie sa aiba inteles in Nucleu, iar linia fara unitate e si ea o linie aparte.
    /// </summary>
    [Theory]
    [InlineData("C-1", "H87", Apa05, Buc, MatchStep.SupplierCodeAndUom)]
    [InlineData("c - 1", "XBX", Apa15, Box, MatchStep.SupplierCodeAndUom)]
    [InlineData("C-1", " pal ", Rent, Kg, MatchStep.SupplierCodeAndUom)]
    [InlineData("C-1", "PF", Rent, Kg, MatchStep.SupplierCodeAndUom)]
    [InlineData("C-1", null, Apa15, Box, MatchStep.SupplierCodeAndUom)]
    [InlineData(null, "H87", Sugar, Kg, MatchStep.CatalogName)]
    [InlineData("C-1", "ZZ", null, null, null)]
    [InlineData("C-2", "H87", null, null, null)]
    public void A_line_finds_the_row_learned_from_itself(string? code, string? unit, int? variant, int? uom, MatchStep? step)
    {
        const string Name = "cartus";
        var data = Data() with
        {
            Catalog =
            [
                new CatalogRow(1, Apa05, "C-1", Name, null, Buc, 3), new CatalogRow(2, Apa15, "C-1", Name, null, Box, 3),
                new CatalogRow(3, Rent, "C-1", Name, null, Kg, 3), new CatalogRow(4, Sugar, null, Name, null, Kg, 3),
            ],
            CatalogUnits =
            [
                new CatalogUnitRow(1, "H87"), new CatalogUnitRow(2, "XBX"), new CatalogUnitRow(2, ""), new CatalogUnitRow(3, "PAL"), new CatalogUnitRow(3, "PF"),
                new CatalogUnitRow(4, "H87"),
            ],
        };

        var result = SupplierMatcher.Match(Line("Cartuș", seller: code, uom: unit), data);

        Assert.Equal((variant, uom, step), (result.ItemVariantId, result.UomId, result.Step));
    }

    /// <summary>Codul de bare: randul liniei castiga in fata celui invatat din alt cod si isi aduce UM-ul lui, chiar daca unitatea liniei are alt inteles.</summary>
    [Fact]
    public void The_barcode_of_a_line_leads_to_the_row_learned_from_itself()
    {
        const string Gtin = "5940000000017";
        var data = Data() with
        {
            Catalog = [new CatalogRow(1, Sugar, "C-2", null, Gtin, Kg, 3), new CatalogRow(2, Apa05, "C-1", null, Gtin, Box, 3)],
            CatalogUnits = [new CatalogUnitRow(1, "H87"), new CatalogUnitRow(2, "H87")],
        };

        var result = SupplierMatcher.Match(Line("x", seller: "C-1", gtin: Gtin, uom: "H87"), data);

        Assert.Equal((Apa05, Box, MatchStep.Gtin), (result.ItemVariantId!.Value, result.UomId!.Value, result.Step!.Value));
    }

    /// <summary>
    /// Furnizorul trimite acelasi cod de bare la bucata si la cutie: cel invatat de pe cutie nu ia linia la bucata, pe care o are un rand scris de om sau importat.
    /// </summary>
    [Theory]
    [InlineData("C-1", 1, MatchStep.SupplierCodeAndUom)]
    [InlineData("C-1", 2, MatchStep.SupplierCodeAndUom)]
    [InlineData(null, 1, MatchStep.CatalogName)]
    public void A_barcode_learned_from_another_unit_does_not_take_the_line_of_a_written_row(string? code, byte source, MatchStep step)
    {
        const string Gtin = "5940000000017";
        var data = Data() with
        {
            Catalog = [new CatalogRow(1, Apa05, code, "toner", null, Buc, source), new CatalogRow(2, Sugar, code, "toner", Gtin, Box, 3)],
            CatalogUnits = [new CatalogUnitRow(2, "XBX")],
        };

        var piece = SupplierMatcher.Match(Line("Toner", seller: code, gtin: Gtin, uom: "H87"), data);
        var box = SupplierMatcher.Match(Line("Toner", seller: code, gtin: Gtin, uom: "XBX"), data);

        Assert.Equal((Apa05, Buc, step), (piece.ItemVariantId!.Value, piece.UomId!.Value, piece.Step!.Value));
        Assert.Equal((Sugar, Box, MatchStep.Gtin), (box.ItemVariantId!.Value, box.UomId!.Value, box.Step!.Value));
    }

    /// <summary>
    /// Doua randuri scrise cu denumirea liniei fara cod, unul cu cod si altul fara, duc la articole diferite: hotaraste randul pe care s-a tinut minte linia, si cand are cod de bare.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("5940000000017")]
    public void A_remembered_line_stays_on_its_row_when_the_written_ones_lead_to_two_items(string? gtin)
    {
        var data = Data() with
        {
            Catalog =
            [
                new CatalogRow(1, Apa05, null, "abonament", null, Buc, 1), new CatalogRow(2, Rent, "C-9", "abonament", null, Buc, 1),
                new CatalogRow(3, Sugar, null, "abonament", gtin, Box, 3),
            ],
            CatalogUnits = [new CatalogUnitRow(3, "H87")],
        };

        var result = SupplierMatcher.Match(Line("Abonament", gtin: gtin, uom: "H87"), data);

        Assert.Equal((Sugar, Box, MatchStep.CatalogName, MatchConfidence.Certain), (result.ItemVariantId!.Value, result.UomId!.Value, result.Step!.Value, result.Confidence));
    }

    /// <summary>
    /// Randul scris de om (1) sau importat (2) langa cel invatat din linie, pe alt articol: in unitatea liniei castiga cel scris, oricare ar fi denumirea lunii; in alta unitate, cel
    /// invatat. Codul de bare al randului scris castiga in orice unitate.
    /// </summary>
    [Theory]
    [InlineData(1, "C-1", null, Buc, Apa05, MatchStep.SupplierCodeAndUom)]
    [InlineData(2, "C-1", null, Buc, Apa05, MatchStep.SupplierCodeAndUom)]
    [InlineData(1, "C-1", null, Kg, Sugar, MatchStep.SupplierCodeAndUom)]
    [InlineData(1, null, null, Buc, Apa05, MatchStep.CatalogName)]
    [InlineData(1, null, null, Kg, Sugar, MatchStep.CatalogName)]
    [InlineData(1, "C-1", "5940000000017", Buc, Apa05, MatchStep.Gtin)]
    [InlineData(2, null, "5940000000017", Kg, Apa05, MatchStep.Gtin)]
    public void A_written_row_in_the_unit_of_the_line_wins_over_the_learned_one(byte source, string? code, string? gtin, int writtenUom, int expected, MatchStep step)
    {
        // La linia cu cod, randul scris nu are denumire: ea nu poate intoarce rezultatul pe randul invatat.
        var data = Data() with
        {
            Catalog = [new CatalogRow(1, Sugar, code, "abonament", gtin, Box, 3), new CatalogRow(2, Apa05, code, code is null ? "abonament" : null, gtin, writtenUom, source)],
            CatalogUnits = [new CatalogUnitRow(1, "H87")],
        };

        var result = SupplierMatcher.Match(Line("Abonament", seller: code, gtin: gtin, uom: "H87"), data);

        Assert.Equal((expected, step, MatchConfidence.Certain), (result.ItemVariantId, result.Step, result.Confidence));
        // Randul liniei ramane al ei si langa randul scris pe acelasi articol: UM-ul celui scris castiga numai in unitatea lui.
        var sameItem = data with { Catalog = [data.Catalog[0] with { ItemVariantId = Apa05 }, data.Catalog[1]] };
        Assert.Equal(writtenUom == Buc ? Buc : Box, SupplierMatcher.Match(Line("Abonament", seller: code, gtin: gtin, uom: "H87"), sameItem).UomId);
    }

    /// <summary>
    /// Doua randuri scrise de om pe acelasi cod (fara cod: aceeasi denumire), in UM-uri diferite: hotaraste cel in unitatea liniei, si cand unitatea s-a tinut minte pe celalalt,
    /// oricare ar fi denumirea lunii. Altfel linia ar veni sigur numai in luna in care s-a tinut minte.
    /// </summary>
    [Theory]
    [InlineData("C-1", Apa05, "Abonament ianuarie", MatchStep.SupplierCodeAndUom)]
    [InlineData("C-1", Sugar, "Abonament ianuarie", MatchStep.SupplierCodeAndUom)]
    [InlineData("C-1", Sugar, "Abonament februarie", MatchStep.SupplierCodeAndUom)]
    [InlineData(null, Sugar, "Abonament ianuarie", MatchStep.CatalogName)]
    public void Among_written_rows_the_one_in_the_unit_of_the_line_decides(string? code, int other, string name, MatchStep step)
    {
        var remembered = SupplierMatcher.Normalize("Abonament ianuarie");
        var data = Data() with
        {
            Catalog = [new CatalogRow(1, Apa05, code, code is null ? remembered : null, null, Buc, 1), new CatalogRow(2, other, code, remembered, null, Box, 1)],
            CatalogUnits = [new CatalogUnitRow(2, "H87")],
        };

        var result = SupplierMatcher.Match(Line(name, seller: code, uom: "H87"), data);

        Assert.Equal((Apa05, Buc, step), (result.ItemVariantId!.Value, result.UomId!.Value, result.Step!.Value));
    }

    /// <summary>Aceeasi unitate tinuta minte pe un rand general si pe unul numai al firmei: in firma castiga al ei, dupa cod, dupa denumire si dupa codul de bare.</summary>
    [Theory]
    [InlineData("C-1", null, MatchStep.SupplierCodeAndUom)]
    [InlineData(null, null, MatchStep.CatalogName)]
    [InlineData("C-1", "5940000000017", MatchStep.Gtin)]
    public void The_row_of_the_company_wins_over_the_general_one(string? code, string? gtin, MatchStep step)
    {
        var data = Data() with
        {
            Catalog = [new CatalogRow(1, Sugar, code, "abonament", gtin, Box, 3), new CatalogRow(2, Apa05, code, "abonament", gtin, Kg, 3, CompanyId: 1)],
            CatalogUnits = [new CatalogUnitRow(1, "ANN"), new CatalogUnitRow(2, "ANN")],
        };

        var result = SupplierMatcher.Match(Line("Abonament", seller: code, gtin: gtin, uom: "ann"), data);

        Assert.Equal((Apa05, Kg, step), (result.ItemVariantId!.Value, result.UomId!.Value, result.Step!.Value));
    }

    /// <summary>Unitatea tinuta minte pe un rand scris de om il face randul liniei, chiar daca unitatea nu are inteles la noi si codul are si alt rand.</summary>
    [Fact]
    public void A_unit_remembered_on_a_written_row_leads_the_line_to_it()
    {
        var data = Data() with
        {
            Catalog = [new CatalogRow(1, Apa05, "C-1", null, null, Buc, 1), new CatalogRow(2, Sugar, "C-1", null, null, Kg, 1)],
            CatalogUnits = [new CatalogUnitRow(2, "ANN")],
        };

        Assert.Equal((Sugar, Kg), Found("ANN"));
        Assert.Equal((Apa05, Buc), Found("H87"));
        Assert.Equal((null, null), Found("MON"));

        (int?, int?) Found(string unit)
        {
            var result = SupplierMatcher.Match(Line("x", seller: "C-1", uom: unit), data);
            return (result.ItemVariantId, result.UomId);
        }
    }

    /// <summary>Aceeasi denumire invatata in doua UM-uri: linia ia randul din unitatea ei; in alta unitate articolul se propune numai.</summary>
    [Theory]
    [InlineData("SAC", Buc, MatchConfidence.Certain)]
    [InlineData("KGM", Kg, MatchConfidence.Certain)]
    [InlineData("ZZ", null, MatchConfidence.Probable)]
    public void The_same_name_in_two_units_is_certain_only_in_the_unit_of_the_line(string unit, int? uom, MatchConfidence confidence)
    {
        var name = SupplierMatcher.Normalize("Zahăr cristal");
        var data = Data() with
        {
            Catalog = [new CatalogRow(1, Sugar, "Z-1", name, null, Kg, 1), new CatalogRow(2, Sugar, null, name, null, Buc, 3)], CatalogUnits = [new CatalogUnitRow(2, "SAC")],
        };

        var result = SupplierMatcher.Match(Line("Zahăr cristal", uom: unit), data);

        Assert.Equal((Sugar, confidence), (result.ItemVariantId!.Value, result.Confidence));
        Assert.True(uom is null || uom == result.UomId);
    }

    /// <summary>La prioritati egale castiga tiparul cu mai mult text fix, oricare a fost scris intai; o prioritate mai mica trece inaintea lui.</summary>
    [Theory]
    [InlineData(100, 100, Sugar)]
    [InlineData(100, 50, Rent)]
    public void At_the_same_priority_the_more_precise_pattern_wins(int precise, int general, int expected)
    {
        var data = Data() with
        {
            Rules = [new MatchRuleRow(1, "chirie*", Rent, general, null, null), new MatchRuleRow(2, "chirie parcare*", Sugar, precise, null, null)],
        };

        Assert.Equal(expected, SupplierMatcher.Match(Line("Chirie parcare mai"), data).ItemVariantId);
    }

    /// <summary>Articolul implicit al furnizorului e ultimul pas si numai pentru linia necunoscuta: nu inlocuieste o propunere si nici o linie care duce la mai multe articole.</summary>
    [Fact]
    public void The_default_item_of_the_supplier_takes_only_the_unknown_lines()
    {
        var data = Data() with { DefaultItemVariantId = Rent };

        var unknown = SupplierMatcher.Match(Line("Serviciu de transport", uom: "XBX"), data);
        Assert.Equal((Rent, Box, MatchStep.SupplierDefaultItem, MatchConfidence.Certain), (unknown.ItemVariantId!.Value, unknown.UomId!.Value, unknown.Step!.Value, unknown.Confidence));
        // Furnizorii care nu cad de acord asupra articolului nu fac linia cunoscuta.
        Assert.Equal(Rent, SupplierMatcher.Match(Line("Hârtie A4"), data).ItemVariantId);

        Assert.Equal(MatchStep.OtherSupplierName, SupplierMatcher.Match(Line("Cafea boabe 1 kg"), data).Step);
        Assert.Equal(MatchStep.CatalogNamePartial, SupplierMatcher.Match(Line("Zahăr cristal sac 25 kg"), data).Step);
        Assert.Equal(MatchStep.SupplierCodeAndUom, SupplierMatcher.Match(Line("x", seller: "AP-05", uom: "H87"), data).Step);
        Assert.Null(SupplierMatcher.Match(Line("x", seller: "BX-1", uom: "H87"), data).ItemVariantId);
        Assert.Null(SupplierMatcher.Match(Line("x", gtin: "5949999000028"), data).ItemVariantId);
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
