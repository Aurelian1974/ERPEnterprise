using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using Erp.Core.Contracts;
using Erp.Finance.Application.Declarations;
using Erp.Finance.Infrastructure.Declarations;
using Erp.FixedAssets.Contracts;

namespace Erp.Finance.Tests.Declarations;

/// <summary>
/// D406 active (02.15 M7.6; M7-A7): fisierul anual valideaza cu schema ANAF in vigoare (Ro_SAFT_Schema_v249_2025.xsd, de pe static.anaf.ro, pagina D406),
/// are antetul „A”, fisele si tranzactiile cu codurile nomenclatorului, iar tranzactia trimite la nota documentului. Schema publicata are spatiul de nume
/// tinta „d406t”; fisierele D406 ale aplicatiei folosesc „d406” (Finante, RAMAS-DE-FACUT 4.3), asa ca testul valideaza structura sub spatiul de nume
/// al aplicatiei.
/// </summary>
public sealed class SaftAssetsFileGeneratorTests
{
    private const string SchemaNamespace = "mfp:anaf:dgti:d406t:declaratie:v1";

    private static readonly CompanySnapshotDto Company = new(1, "ED", "RO12345678", "Exemplu Distribuție SRL", true, false, "J12/1/2020", 200m,
        "Str. Fabricii 10", "Cluj-Napoca", 54975, "CJ", "RO", "400000", new DateOnly(2020, 1, 1));

    private static readonly SaftAssetsDto Data = new(
    [
        new SaftAssetDto(1, "MF 000101", "2133", "Autoutilitară Dacia Logan Van", new DateOnly(2025, 3, 10), new DateOnly(2025, 3, 15), "2.3.2.1.1.", 60,
            "liniara", 72_000m, 72_000m, 0m, 0m, 0m, 61_200m, 14_400m, 0m, 0m, 25_200m, 46_800m,
            new SaftAssetSupplierDto("Auto Distribuție SRL", "12345678", "Str. Fabricii 3", "Cluj-Napoca", "RO")),
        new SaftAssetDto(2, "MF 000102", "2131", "Linie de ambalare", new DateOnly(2026, 6, 2), new DateOnly(2026, 6, 20), "2.1.17.4.", 120, "liniara",
            0m, 150_000m, 150_000m, 0m, 0m, 0m, 7_500m, 0m, 12_000m, 7_500m, 130_500m),
    ],
    [
        new SaftAssetTransactionDto(10, "MF 000102", "10", "Achiziție", new DateOnly(2026, 6, 2), "FixedAssets.AssetIntake", 5, "MFI 000007", 150_000m, 150_000m, 0m),
        new SaftAssetTransactionDto(11, "MF 000101", "30", "Amortizare", new DateOnly(2026, 1, 31), "FixedAssets.DepreciationRun", 9, "AML 000001", 0m, -1_200m, 0m),
        new SaftAssetTransactionDto(12, "MF 000102", "100", "Ajustare de valoare negativă", new DateOnly(2026, 12, 31), "FixedAssets.AssetValueChange", 3, null, 0m,
            -12_000m, 0m),
    ]);

    [Fact]
    [Trait("Criteriu", "02.15-M7-A7")]
    public async Task The_annual_assets_file_validates_with_the_official_schema_and_links_the_entries()
    {
        var generator = new SaftAssetsFileGenerator(new EntriesStore(), [new FixedQuery()], new Directory(), new Settings("Maria Popescu"), TimeProvider.System);
        using var output = new MemoryStream();
        await generator.WriteAsync(output, 1, Company, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), TestContext.Current.CancellationToken);

        var document = Validated(output.ToArray());
        XNamespace ns = SaftFileGenerator.Namespace;
        Assert.Equal("A", document.Descendants(ns + "HeaderComment").Single().Value);
        Assert.Equal("Maria Popescu", document.Descendants(ns + "LastName").Single().Value);
        Assert.Equal("RO49AAAA1B31007593840000", document.Descendants(ns + "IBANNumber").Single().Value);
        Assert.Equal(["MF 000101", "MF 000102"], document.Descendants(ns + "Asset").Select(a => a.Element(ns + "AssetID")!.Value));
        Assert.Equal("46800.00", document.Descendants(ns + "Asset").First().Descendants(ns + "BookValueEnd").Single().Value);
        // Furnizorul fisei (AssetSupplier, optional): numai la fisa care il are, cu SupplierID „00” + codul fiscal (formatul DUKIntegrator) si adresa.
        var supplier = document.Descendants(ns + "AssetSupplier").Single();
        Assert.Equal(("Auto Distribuție SRL", "0012345678", "Cluj-Napoca"), (supplier.Element(ns + "SupplierName")!.Value, supplier.Element(ns + "SupplierID")!.Value,
            supplier.Descendants(ns + "City").Single().Value));
        var transactions = document.Descendants(ns + "AssetTransaction").ToList();
        Assert.Equal("3", document.Descendants(ns + "NumberOfAssetTransactions").Single().Value);
        Assert.Equal(["10", "30", "100"], transactions.Select(t => t.Element(ns + "AssetTransactionType")!.Value));
        Assert.Equal(["417", "AML 000001", "3"], transactions.Select(t => t.Element(ns + "TransactionID")!.Value));
        Assert.Equal("-1200.00", transactions[1].Descendants(ns + "BookValueOnTransaction").Single().Value);
        Assert.Equal("1.6667", SaftAssetsFileGenerator.MonthlyRate(60));
        // Sectiunile fara date ale declaratiei anuale raman goale (DUKIntegrator refuza numarul de inregistrari in ele).
        Assert.Empty(document.Descendants(ns + "GeneralLedgerEntries").Single().Elements());
        Assert.All(((string[])["SalesInvoices", "PurchaseInvoices", "Payments", "MovementOfGoods"]).Select(n => document.Descendants(ns + n).Single()),
            e => Assert.Empty(e.Elements()));
    }

    [Theory]
    [Trait("Criteriu", "02.15-M7-A7")]
    [InlineData("12345678", "RO", false, "0012345678")]
    [InlineData("RO 12345678", "RO", true, "0012345678")]
    [InlineData("12345678901", "RO", true, null)]
    [InlineData("P-001", "RO", true, null)]
    [InlineData("DE123456789", "DE", true, "01DE123456789")]
    [InlineData("12345", "US", false, "02US12345")]
    [InlineData("", "DE", true, null)]
    public void The_supplier_id_uses_the_duk_format(string id, string country, bool isEu, string? expected) =>
        Assert.Equal(expected, SaftAssetsFileGenerator.SupplierId(new SaftAssetSupplierDto("Furnizor", id, null, null, country, isEu)));

    [Fact]
    public async Task Without_the_fixed_assets_module_the_form_is_refused()
    {
        var generator = new SaftAssetsFileGenerator(new EntriesStore(), [], new Directory(), new Settings("Maria Popescu"), TimeProvider.System);
        using var output = new MemoryStream();
        var error = await Assert.ThrowsAsync<ErpException>(() => generator.WriteAsync(output, 1, Company, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31),
            TestContext.Current.CancellationToken));
        Assert.Equal("FIN_TAX_FORM_VERSION_MISSING", error.Code);
    }

    [Fact]
    public async Task Without_a_contact_person_the_file_is_not_written()
    {
        var generator = new SaftAssetsFileGenerator(new EntriesStore(), [new FixedQuery()], new Directory(), new Settings(null), TimeProvider.System);
        using var output = new MemoryStream();
        var error = await Assert.ThrowsAsync<ErpException>(() => generator.WriteAsync(output, 1, Company, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31),
            TestContext.Current.CancellationToken));
        Assert.Equal(SaftAssetsFileGenerator.ContactMissing, error.Code);
        Assert.Contains("Persoana de contact SAF-T", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_summary_counts_the_assets_and_the_hash_follows_the_register()
    {
        var lines = SaftAssetsComputation.Lines(Data, out var hash);
        Assert.Equal(2m, lines.Lines.Single(l => l.RowCode == "ASSETS").Value);
        Assert.Equal(177_300m, lines.Lines.Single(l => l.RowCode == "NET").Value);
        _ = SaftAssetsComputation.Lines(Data with { Transactions = Data.Transactions.Take(2).ToList() }, out var changed);
        Assert.NotEqual(hash, changed);
    }

    private static XDocument Validated(byte[] content)
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Declarations", "Schemas", "Ro_SAFT_Schema_v249_2025.xsd"))
            .Replace(SchemaNamespace, SaftFileGenerator.Namespace, StringComparison.Ordinal);
        var schemas = new XmlSchemaSet();
        using (var schemaReader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit }))
        {
            schemas.Add(null, schemaReader);
        }

        var errors = new List<string>();
        var settings = new XmlReaderSettings { ValidationType = ValidationType.Schema, Schemas = schemas, DtdProcessing = DtdProcessing.Prohibit };
        settings.ValidationEventHandler += (_, e) => errors.Add($"{e.Severity}: {e.Message} (rândul {e.Exception?.LineNumber})");
        using (var reader = XmlReader.Create(new MemoryStream(content), settings))
        {
            while (reader.Read())
            {
            }
        }

        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
        return XDocument.Load(new MemoryStream(content));
    }

    private sealed class FixedQuery : ISaftAssetsQuery
    {
        public Task<SaftAssetsDto> GetAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct) => Task.FromResult(Data);
    }

    private sealed class Directory : ICompanyDirectory
    {
        public Task<CompanySnapshotDto> GetAtAsync(int companyId, DateOnly date, CancellationToken ct) => Task.FromResult(Company);
    }

    private sealed class Settings(string? person) : IVatSettingsStore
    {
        public Task<string?> GetAsync(int companyId, string code, CancellationToken ct) =>
            Task.FromResult(code == SaftAssetsFileGenerator.ContactPersonSetting ? person : null);

        public Task SaveAsync(int companyId, string code, string? value, int userId, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class EntriesStore : ISaftStore
    {
        public Task<SaftCompanyContact> CompanyContactAsync(int companyId, CancellationToken ct) =>
            Task.FromResult(new SaftCompanyContact("0264 000 000", null, ["RO49AAAA1B31007593840000"]));

        public Task<IReadOnlyDictionary<(string DocumentType, long DocumentId), string>> SourceEntriesAsync(int companyId, string documentTypePrefix,
            CancellationToken ct) =>
            Task.FromResult<IReadOnlyDictionary<(string DocumentType, long DocumentId), string>>(new Dictionary<(string DocumentType, long DocumentId), string>
            {
                [("FixedAssets.AssetIntake", 5)] = "417",
            });

        public Task<SaftSummary> SummaryAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlyList<SaftIssueDto>> CheckAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct) => throw new NotSupportedException();

        public Task<SaftMasterData> MasterDataAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlyList<SaftLedgerLine>> LedgerPageAsync(int companyId, int journalId, DateOnly from, DateOnly to, long afterEntryId, int afterLine,
            int take, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlyList<SaftInvoiceRow>> InvoicePageAsync(int companyId, byte direction, DateOnly from, DateOnly to, long afterId, int take,
            CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlyList<SaftSegmentPart>> SegmentsAsync(int companyId, DateOnly from, DateOnly to, int segmentLines, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<SaftInvoiceItem>> InvoiceItemsAsync(int companyId, IReadOnlyCollection<(string DocumentType, long DocumentId)> documents,
            CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlyList<SaftPaymentLine>> PaymentPageAsync(int companyId, DateOnly from, DateOnly to, long afterEntryId, int afterLine, int take,
            CancellationToken ct) => throw new NotSupportedException();
    }
}
