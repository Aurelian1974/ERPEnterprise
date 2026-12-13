using System.Text;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Operations;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Infrastructure.Operations;

namespace Erp.FixedAssets.Tests;

/// <summary>
/// Formularele M4 (02.15 M4 3.1, 3.3, 3.4; pasul M4.10): bonul 14-2-3A, procesul-verbal de conservare si cel de descompunere se genereaza ca PDF din
/// documente cu linii, cu si fara valori.
/// </summary>
public sealed class OperationFormPrinterTests
{
    private static readonly CompanySnapshotDto Company = new(1, "DEMO", "RO123", "Demo SRL", true, false, "J12/1/2020", 200m, "Str. Fabricii 1", "Cluj-Napoca",
        null, "CJ", "RO", null, new DateOnly(2020, 1, 1));

    private static readonly OperationFormPrinter Printer = new();

    static OperationFormPrinterTests() => Erp.Pdf.PdfSetup.Configure(null);

    private static void AssertPdf(byte[] pdf) => Assert.StartsWith("%PDF", Encoding.ASCII.GetString(pdf, 0, 4), StringComparison.Ordinal);

    [Fact]
    [Trait("Criteriu", "02.15-M4-A1")]
    public void The_transfer_slip_14_2_3A_prints_with_and_without_values()
    {
        var line = new AssetTransferLineDto(1, 1, 290, "MF 000290", "Sistem rafturi paletizare", 2, 3, "Depozit Cluj", 4, "Ana Pop", null, null, null, 5,
            "Depozit Timișoara", 6, "Ion Ionescu", null, null, null, null, null, null, null);
        var transfer = new AssetTransferDto(7, 1, "BMF-INT", "BMF 000003", new DateOnly(2026, 11, 30), null, null, "Reorganizare depozite", 4, "Ana Pop", 6,
            "Ion Ionescu", false, 3, null, null, null, null, DateTime.UtcNow, 1, [line], [1]);

        AssertPdf(Printer.Transfer(transfer, new Dictionary<long, decimal> { [290] = 84_000m }, Company));
        AssertPdf(Printer.Transfer(transfer, null, Company));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A6")]
    public void The_conservation_record_prints_for_the_start_and_the_end()
    {
        var line = new AssetConservationLineData(1, 1, 46, "MF 000046", "Rafturi Arad", 2, 46_200m, 2, new DateOnly(2026, 12, 1), 3, true);
        var start = new AssetConservationData(5, 1, "CNS-PUN", "START", "CNS 000001", new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 1), 1, "Depozit închis",
            new DateOnly(2027, 4, 1), null, null, 3, "Fără activitate", null, null, null, DateTime.UtcNow, 1, false, true, [line], [1]);

        AssertPdf(Printer.Conservation(start, showValues: true, Company));
        AssertPdf(Printer.Conservation(start with { ConservationKind = "END", SourceNumber = "CNS 000001" }, showValues: false, Company));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A8")]
    public void The_split_record_prints_the_source_and_the_resulting_assets()
    {
        var restructure = new AssetRestructureData(3, 1, "CDM-DSC", "SPLIT", "CDM 000003", new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 1), 3, null, null,
            null, null, DateTime.UtcNow, 1,
            [new AssetRestructureSourceData(1, 1, 290, "MF 000290", "Sistem rafturi paletizare", 2, "ECHIP", 50_400m, 12_600m)],
            [
                new AssetRestructureTargetData(1, 1, true, 290, "MF 000290", "Sistem rafturi paletizare", 60m, null, null, null, null, null, null),
                new AssetRestructureTargetData(2, 2, false, 451, "MF 000451", "Rafturi Timișoara", 40m, null, 5, "PL Timișoara", null, null, null),
            ],
            [
                new AssetValueDelta(290, "MF 000290", "BOOK", "SPLIT_OUT", -33_600m, -8_400m, 0m, 0m),
                new AssetValueDelta(451, "MF 000451", "BOOK", "SPLIT_IN", 33_600m, 8_400m, 0m, 0m),
            ], [1]);

        AssertPdf(Printer.Restructure(restructure, showValues: true, Company));
        AssertPdf(Printer.Restructure(restructure with { RestructureKind = "MERGE", Status = 1, Number = null }, showValues: false, Company));
    }
}
