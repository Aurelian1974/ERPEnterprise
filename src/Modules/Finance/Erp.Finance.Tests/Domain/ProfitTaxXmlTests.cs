using System.Xml.Linq;
using Erp.Core.Contracts;
using Erp.Finance.Infrastructure.Declarations;

namespace Erp.Finance.Tests.Domain;

/// <summary>Fisierele XML D100 si D101 din randurile fisei impozitului pe profit (C4.6b).</summary>
public sealed class ProfitTaxXmlTests
{
    private static readonly CompanySnapshotDto Company = new(1, "F1", "RO123", "Firma SRL", true, false, "J40/1/2020", 200m, "Str. Unu 1", "București", null, "B", "RO",
        null, new DateOnly(2020, 1, 1));

    private static readonly D101Declarant Declarant = new("Popescu", "Maria", "Administrator", "4690");

    [Fact]
    [Trait("Criteriu", "02.02-C4-A8")]
    public void D100_declares_the_owed_deducted_and_payable_tax_with_the_control_sum()
    {
        var root = XDocument.Load(new MemoryStream(D100XmlGenerator.Write(Company, new DateOnly(2026, 6, 30), 103, new DateOnly(2026, 7, 27), 10_848.4m, 1_568m,
            null))).Root!;
        var obligation = root.Elements().Single();

        Assert.Equal(("declaratie100", "6", "2026", "21696"),
            (root.Name.LocalName, (string?)root.Attribute("luna"), (string?)root.Attribute("an"), (string?)root.Attribute("totalPlata_A")));
        Assert.Equal(("103", "27.7.2026", "10848", "9280", "1568", null),
            ((string?)obligation.Attribute("cod_oblig"), (string?)obligation.Attribute("scadenta"), (string?)obligation.Attribute("suma_dat"),
                (string?)obligation.Attribute("suma_ded"), (string?)obligation.Attribute("suma_plata"), (string?)obligation.Attribute("cota")));
    }

    [Fact]
    public void D100_for_a_micro_enterprise_carries_the_rate()
    {
        var obligation = XDocument.Load(new MemoryStream(D100XmlGenerator.Write(Company, new DateOnly(2026, 3, 31), 121, null, 3_000m, 3_000m, 1m))).Root!
            .Elements().Single();

        Assert.Equal(("121", "1"), ((string?)obligation.Attribute("cod_oblig"), (string?)obligation.Attribute("cota")));
    }

    [Fact]
    public void D101_maps_the_annual_sheet_to_the_form_rows()
    {
        var sheet = new Dictionary<string, decimal>
        {
            ["REVENUES"] = 1_000_000m, ["EXPENSES"] = 700_000m, ["NON_DEDUCTIBLE"] = 8_000m, ["SOCIAL_OVER"] = 5_000m, ["LOSS_AVAILABLE"] = 50_000m,
            ["LOSS"] = 50_000m, ["TAX"] = 42_080m, ["SPONSORSHIP"] = 7_500m, ["PRIOR"] = 30_000m,
        };

        var root = XDocument.Load(new MemoryStream(D101XmlGenerator.Write(Company, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), 103, sheet,
            Declarant))).Root!;
        string? A(string name) => (string?)root.Attribute(name);

        Assert.Equal(("declaratie101", "103", "01.01.2026", "31.12.2026"), (root.Name.LocalName, A("cod_obligatie"), A("Data_I"), A("Data_S")));
        Assert.Equal(("300000", "13000", "13000", "313000", "263000"), (A("P7"), A("P33"), A("P34"), A("P35"), A("P40")));
        Assert.Equal(("42080", "7500", "34580", "4580", "0"), (A("P41"), A("P43"), A("P48"), A("P52"), A("P53")));
    }

    [Fact]
    public void D101_puts_the_book_depreciation_with_non_deductible_expenses_and_the_tax_depreciation_with_deductions()
    {
        var sheet = new Dictionary<string, decimal>(StringComparer.Ordinal)
        {
            ["REVENUES"] = 100_000m, ["EXPENSES"] = 60_000m, ["DEPRECIATION_BOOK"] = 2_500m, ["DEPRECIATION_TAX"] = 1_500m,
        };

        var rows = D101XmlGenerator.Rows(sheet).ToDictionary(r => r.Name, r => r.Value);

        Assert.Equal((1_500L, 1_500L, 2_500L, 2_500L, 41_000L), (rows["P11"], rows["P16"], rows["P28"], rows["P34"], rows["P35"]));
        Assert.Equal((0L, 40_000L), (rows["P8"], rows["P10"]));
    }

    [Fact]
    [Trait("Criteriu", "02.02-C4-A8")]
    public void D101_header_carries_the_fields_required_by_dukintegrator()
    {
        // Structura ANAF 2024+ (corectata la 26.01.2026), validata cu DUKIntegrator la 13.12.2026: scadenta ZZLLAA = 25 a lunii a sasea dupa
        // sfarsitul exercitiului, numarul de evidenta cu suma de control, CIF-ul numeric, declarantul si CAEN.
        var root = XDocument.Load(new MemoryStream(D101XmlGenerator.Write(Company, new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31), 103,
            new Dictionary<string, decimal> { ["REVENUES"] = 1_000m }, Declarant))).Root!;
        string? A(string name) => (string?)root.Attribute(name);

        Assert.Equal(("250626", "11103011225250626000038", "123", "4690"), (A("scadenta"), A("nr_evid"), A("cif"), A("caen")));
        Assert.Equal(("Popescu", "Maria", "Administrator"), (A("nume_declar"), A("prenume_declar"), A("functie_declar")));
        Assert.All((string[])["d_rec", "d_reg", "d_anulare", "d_succ", "d_alte", "d_reglem"], a => Assert.Equal("0", A(a)));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A4")]
    public void D101_puts_the_taxable_revaluation_reserve_on_row_8_and_carries_it_into_rows_10_22_and_35()
    {
        // 02.15 M4.4: P8 = rezerva devenita impozabila, P10 = P7 + P8 - P9, P22 = P10 - P16 - P21, P35 = P22 + P34.
        var sheet = new Dictionary<string, decimal>(StringComparer.Ordinal)
        {
            ["REVENUES"] = 100_000m, ["EXPENSES"] = 60_000m, ["DEPRECIATION_BOOK"] = 2_500m, ["DEPRECIATION_TAX"] = 1_500m, ["REVALUATION_RESERVE_TAXABLE"] = 800m,
        };

        var rows = D101XmlGenerator.Rows(sheet).ToDictionary(r => r.Name, r => r.Value);

        Assert.Equal((40_000L, 800L, 40_800L, 39_300L, 41_800L), (rows["P7"], rows["P8"], rows["P10"], rows["P22"], rows["P35"]));
    }
}
