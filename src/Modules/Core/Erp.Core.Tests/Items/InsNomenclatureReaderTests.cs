using System.Text.RegularExpressions;
using Erp.Core.Application.Items;
using Erp.Core.Contracts;
using Erp.Core.Infrastructure.Items;
using Erp.Testing.Sql;

namespace Erp.Core.Tests.Items;

/// <summary>Cititorul fisierelor INS si compararea lor (02.04 A6 3.6 si 3.7), pe fisierele INS reale din documentatie.</summary>
public sealed class InsNomenclatureReaderTests
{
    private static readonly string Folder = Path.Combine(TestPaths.RepositoryRoot(), "Docs", "arhitectura", "02-module-principale", "04-achizitii");

    internal static InsNomenclatureFile Read(string file, short year, params string[] nomenclatures)
    {
        using var stream = File.OpenRead(Path.Combine(Folder, file));
        return new InsNomenclatureReader().Read(file, stream, year, nomenclatures);
    }

    internal static byte[] Bytes(string file) => File.ReadAllBytes(Path.Combine(Folder, file));

    [Fact]
    [Trait("Criteriu", "02.04-A6-A14")]
    public void Xls_and_xml_give_the_same_tree_and_the_small_nomenclatures()
    {
        var xls = Read("nomenclatoare.xls", 2026, TradeNomenclatureCodes.All.ToArray());
        var cn = xls.CnCodes!;
        Assert.Equal(15080, cn.Count);
        Assert.Equal(9797, cn.Count(r => r.Kind == 5));
        Assert.Equal(2370, cn.Count(r => r.Kind == 9));
        Assert.Equal(2711, cn.Count(r => r.SupplementaryUom is not null));
        Assert.Equal(12, xls.DeliveryTerms!.Count);
        Assert.Equal(28, xls.TransactionNatures!.Count);
        Assert.Equal(19, xls.TransactionNatures!.Count(n => n.ParentCode is not null));
        Assert.Equal(8, xls.TransportModes!.Count);
        Assert.Equal("Carriage and insurance paid to", xls.DeliveryTerms!.Single(t => t.Code == "CIP").NameEn, ignoreCase: true);
        Assert.Equal(14, xls.DeletedCodes!.Count);

        // Exemplul din 3.6: 39191012 → gruparea „Benzi…” → 391910 → 3919 → gruparea „II. Deșeuri…” → 39 → VII.
        var byKey = cn.ToDictionary(r => r.Key);
        var chain = new List<string>();
        for (var key = "39191012"; key is not null; key = byKey[key].ParentKey!)
        {
            chain.Add(byKey[key].Code ?? "@");
        }

        Assert.Equal(["39191012", "@", "391910", "3919", "@", "39", "VII"], chain);
        Assert.StartsWith("Benzi", byKey[byKey["39191012"].ParentKey!].NameRo, StringComparison.Ordinal);

        var xml = Read("CN_2026.xml", 2026, TradeNomenclatureCodes.Cn).CnCodes!;
        Assert.Equal(cn.Select(r => (r.Key, r.ParentKey)), xml.Select(r => (r.Key, r.ParentKey)));
        Assert.Empty(NomenclatureComparer.CompareCn(cn, xml));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A6-A14")]
    public void The_delivered_seed_is_the_reader_output()
    {
        var seed = File.ReadAllText(Path.Combine(TestPaths.RepositoryRoot(), "src", "Modules", "Core", "Erp.Core.Infrastructure", "Database", "Seed",
            "43_CnCode_2026.sql"));
        var keys = Regex.Matches(seed, @"^\('([^']+)',", RegexOptions.Multiline).Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(Read("nomenclatoare.xls", 2026, TradeNomenclatureCodes.Cn).CnCodes!.Select(r => r.Key), keys);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A6-A15")]
    public void Import_2026_over_2025_proposes_new_removed_and_changed_codes_only()
    {
        var y2025 = Read("nomenclatoare.xls", 2025, TradeNomenclatureCodes.Cn).CnCodes!;
        var y2026 = Read("nomenclatoare.xls", 2026, TradeNomenclatureCodes.Cn).CnCodes!;
        var proposals = NomenclatureComparer.CompareCn(y2025, y2026).Where(p => p.Kind == 5).ToList();

        Assert.Equal(27, proposals.Count(p => p.ChangeKind == 1));
        var removed = proposals.Where(p => p.ChangeKind == 2).ToList();
        Assert.Equal(14, removed.Count);
        Assert.All(removed, p => Assert.All(p.Replacements!.Split(','), r => Assert.StartsWith(p.Code![..6], r, StringComparison.Ordinal)));
        Assert.Equal("38011010,38011090", removed.Single(p => p.Code == "38011000").Replacements);
        Assert.Equal("85044084,85044087", removed.Single(p => p.Code == "85044085").Replacements);
        // 168 de descrieri modificate; in plus, 07020010 isi schimba doar parintele (pozitia 0702 devine subpozitia 070200).
        var changed = proposals.Where(p => p.ChangeKind == 3).ToList();
        Assert.Equal(168, changed.Count(p => NomenclatureComparer.NormalizeName(p.OldNameRo) != NomenclatureComparer.NormalizeName(p.NewNameRo)));
        Assert.Equal(("0702", "070200"), (changed.Single(p => p.Code == "07020010").OldParentKey, changed.Single(p => p.Code == "07020010").ParentKey));
        var tobacco = proposals.Single(p => p.Code == "24011035");
        Assert.Contains("light air cured", tobacco.NewNameRo, StringComparison.Ordinal);
        Assert.StartsWith("Tutunuri uscate natural", tobacco.NewNameRo, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A6-A11")]
    public void A_removed_code_with_a_single_new_code_in_its_subheading_gets_it_proposed()
    {
        InsCnRow Row(string code) => new(code, code, 5, code[..6], 1, 1, "Cod " + code, "Code " + code, null);
        var proposals = NomenclatureComparer.CompareCn([Row("12345610"), Row("12345690")], [Row("12345611"), Row("12345690")]);

        var removed = proposals.Single(p => p.ChangeKind == 2);
        Assert.Equal(("12345610", "12345611", "12345611"), (removed.Code, removed.Replacements, removed.ReplacementCode));
    }

    [Fact]
    public void Form_only_differences_are_ignored()
    {
        Assert.Equal(NomenclatureComparer.NormalizeName("Acid 3-α,12-α-dihidroxi-5-β-colan, sărurile"),
            NomenclatureComparer.NormalizeName("Acid 3-a,12-a-dihidroxi-5-ß-colan,  sarurile"));
        Assert.Equal(NomenclatureComparer.NormalizeUom("1.000 p/st"), NomenclatureComparer.NormalizeUom("1000 P/st"));
        Assert.NotEqual(NomenclatureComparer.NormalizeName("2,6 m²"), NomenclatureComparer.NormalizeName("2,6 m22"));
    }

    [Fact]
    public void A_file_for_another_year_or_without_ins_sheets_is_refused()
    {
        var year = Assert.Throws<ErpException>(() => Read("CN_2026.xml", 2027, TradeNomenclatureCodes.Cn));
        Assert.Equal(TradeNomenclatureCodes.FileInvalid, year.Code);
        var sheet = Assert.Throws<ErpException>(() => Read("nomenclatoare.xls", 2024, TradeNomenclatureCodes.Cn));
        Assert.Equal(TradeNomenclatureCodes.FileInvalid, sheet.Code);
        using var junk = new MemoryStream("nu e xml"u8.ToArray());
        Assert.Equal(TradeNomenclatureCodes.FileInvalid,
            Assert.Throws<ErpException>(() => new InsNomenclatureReader().Read("x.xml", junk, 2026, [TradeNomenclatureCodes.Cn])).Code);
    }

    [Fact]
    [Trait("Criteriu", "SEC-05")]
    public void A_file_with_a_dtd_or_a_workbook_that_expands_too_much_is_refused()
    {
        using var dtd = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("<!DOCTYPE a [<!ENTITY b 'x'>]>" +
            "<InsNomenclature xmlns=\"http://www.intrastat.ro/xml/NomenclaturesSchema\"><Id>CN</Id><Version>2026</Version></InsNomenclature>"));
        Assert.Contains("XML", Assert.Throws<ErpException>(() => new InsNomenclatureReader().Read("x.xml", dtd, 2026, [TradeNomenclatureCodes.Cn])).Message, StringComparison.Ordinal);

        using var bomb = new MemoryStream(TestArchives.Declaring("xl/workbook.xml", "<x/>"u8.ToArray(), 201 * 1024 * 1024));
        Assert.Contains("200 MB", Assert.Throws<ErpException>(() => new InsNomenclatureReader().Read("x.xlsx", bomb, 2026, [TradeNomenclatureCodes.Cn])).Message, StringComparison.Ordinal);
    }
}
