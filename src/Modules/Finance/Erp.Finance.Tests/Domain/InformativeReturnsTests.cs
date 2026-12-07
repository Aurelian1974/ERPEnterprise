using Erp.Finance.Domain.Declarations;

namespace Erp.Finance.Tests.Domain;

public sealed class InformativeReturnsTests
{
    private static readonly PartnerVatRow[] Rows =
    [
        new(1, "RO111", "RO", "Client A", "L-S21", 21m, 2, 1000m, 210m),
        new(1, "RO111", "RO", "Client A", "L-S11", 11m, 1, 100m, 11m),
        new(2, null, "RO", "Persoană", "L-S21", 21m, 1, 50m, 10.5m),
        new(3, "RO333", "RO", "Furnizor", "A-AE", 21m, 1, 400m, 84m),
        new(4, "DE123", "DE", "GmbH", "A-IC-S", 21m, 1, 2000m, 420m),
        new(4, "DE123", "DE", "GmbH", "A-IC-B", 21m, 2, 3000m, 630m),
        new(5, null, "FR", "SARL", "L-IC", 0m, 1, 700m, 0m),
        new(6, "RO666", "RO", "Export", "L-EXP", 0m, 1, 900m, 0m),
    ];

    [Fact]
    public void D394_groups_domestic_operations_by_section_partner_and_rate()
    {
        var d394 = InformativeReturns.ComputeD394(Rows);

        Assert.Equal(["C", "L", "L", "L"], d394.Lines.Select(l => l.Section));
        Assert.Equal(("Persoane fizice", (byte)2, (int?)null), (d394.Lines.Single(l => l.PartnerKind == 2).PartnerName, d394.Lines.Single(l => l.PartnerKind == 2).PartnerKind,
            d394.Lines.Single(l => l.PartnerKind == 2).PartnerId));
        Assert.Equal(1150m, d394.Summary.Lines.Single(l => l is { RowCode: "L", ColumnCode: "BASE" }).Value);
        Assert.Equal(2m, d394.Summary.Lines.Single(l => l is { RowCode: "L", ColumnCode: "PARTNERS" }).Value);
    }

    [Fact]
    [Trait("Criteriu", "02.02-C4-A4")]
    public void D390_reports_intra_community_services_purchases_with_code_p()
    {
        var d390 = InformativeReturns.ComputeD390(Rows);

        Assert.Equal(("P", 2000m), (d390.Lines.Single(l => l.Section == "P").Section, d390.Lines.Single(l => l.Section == "P").BaseRon));
        Assert.Equal(3000m, d390.Lines.Single(l => l.Section == "A").BaseRon);
        Assert.Equal("Partener UE fără cod de TVA", d390.Lines.Single(l => l.Section == "L").Issue);
        Assert.DoesNotContain(d390.Lines, l => l.PartnerId == 6);
    }

    [Fact]
    [Trait("Criteriu", "02.02-C4.4b")]
    public void D394_puts_natural_persons_receipts_and_special_regimes_on_their_own_lines()
    {
        PartnerVatRow[] rows =
        [
            new(10, null, "RO", "Ion Pop", "L-S21", 21m, 1, 100m, 21m, PartnerType: 4),
            new(11, null, "RO", "Ana Ionescu", "L-S21", 21m, 2, 200m, 42m, PartnerType: 4),
            new(null, null, "RO", null, "L-S21", 21m, 5, 500m, 105m, PartnerType: 4, IsReceipt: true),
            new(12, "RO12", "RO", "Turist SRL", "L-S21", 21m, 1, 300m, 63m, IsSpecialRegime: true),
        ];

        var lines = InformativeReturns.ComputeD394(rows).Lines;

        var persons = lines.Single(l => l.PartnerKind == 2);
        Assert.Equal(("L", 3, 300m, 63m), (persons.Section, persons.Documents, persons.BaseRon, persons.VatRon));
        var receipts = lines.Single(l => l.PartnerKind == 3);
        Assert.Equal((InformativeReturns.ReceiptSection, 5, 500m), (receipts.Section, receipts.Documents, receipts.BaseRon));
        Assert.Equal(InformativeReturns.SpecialRegimeSection, lines.Single(l => l.PartnerId == 12).Section);
    }

    [Fact]
    [Trait("Criteriu", "02.02-C4.4b")]
    public void D390_separates_the_corrections_of_previous_periods()
    {
        PartnerVatRow[] rows =
        [
            new(4, "DE123", "DE", "GmbH", "L-IC", 0m, 1, 1000m, 0m),
            new(4, "DE123", "DE", "GmbH", "L-IC", 0m, 1, -400m, 0m, CorrectionPeriod: "2026-05"),
        ];

        var lines = InformativeReturns.ComputeD390(rows).Lines;

        Assert.Equal([(null, 1000m), ("2026-05", -400m)], lines.Select(l => (l.CorrectionPeriod, l.BaseRon)));
    }

    [Fact]
    [Trait("Criteriu", "02.02-C4.4b")]
    public void Invoice_series_continue_the_previous_numbers_and_report_gaps_and_cancelled_invoices()
    {
        // FV: ultimul numar din lunile anterioare 10; in perioada 11, 12, 14 (13 lipseste), 12 anulata. FA: serie noua 1-3, completa.
        InvoiceNumber[] numbers =
        [
            new("FV-", 10, false, false), new("FV-", 11, true, false), new("FV-", 12, true, true), new("FV-", 14, true, false),
            new("FA", 1, true, false), new("FA", 2, true, false), new("FA", 3, true, false), new("VECHE", 7, false, false),
        ];

        var series = InvoiceSeriesCheck.Compute(numbers).ToDictionary(s => s.Series);

        Assert.Equal(["FA", "FV-"], series.Keys.Order(StringComparer.Ordinal));
        Assert.Equal((11L, 14L, 3, 1, "12", 1, "13"), (series["FV-"].FirstNumber, series["FV-"].LastNumber, series["FV-"].Issued, series["FV-"].Cancelled,
            series["FV-"].CancelledNumbers, series["FV-"].Missing, series["FV-"].MissingNumbers));
        Assert.Equal((1L, 3L, 0, (string?)null), (series["FA"].FirstNumber, series["FA"].LastNumber, series["FA"].Missing, series["FA"].MissingNumbers));
    }
}
