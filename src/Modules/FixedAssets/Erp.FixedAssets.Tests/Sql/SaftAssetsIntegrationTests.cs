using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using Erp.Core.Contracts;
using Erp.Finance.Application.Declarations;
using Erp.Finance.Infrastructure.Declarations;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.Disposals;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// D406 active (02.15 M7 6; pasul M7.6; M7-A7): sectiunea de active din registru (fa.usp_Saft_Assets) cu valorile perioadei si tranzactiile cu codurile
/// nomenclatorului ANAF (achizitie 10, amortizare 30, casare 50), iar fisierul anual generat de Finante valideaza cu schema ANAF v2.4.9.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class SaftAssetsIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly DateOnly From = new(2026, 1, 1);

    private static readonly DateOnly To = new(2026, 12, 31);

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Admin() => Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });

    private async Task<long> Asset(string name, decimal value)
    {
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'AUTO'", new { Database.CompanyId });
        var location = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CJ-SAFT')
                INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'CJ-SAFT', N'Depozit SAF-T', 1, 1);
            SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CJ-SAFT';
            """, new { Database.CompanyId });
        var line = new AssetIntakeLineInput(name, group, null, value, 1, LocationId: location, ResponsibleEmployeeId: await Admin());
        var saved = await Send(new SaveAssetIntake(null, await Transaction("MFI-APT"), new DateOnly(2026, 11, 10), null, null, "Aport", null, null, false, null,
            [line], null));
        var intake = await Send(new GetAssetIntake((await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion))).Id));
        var draft = await Send(new GenerateAssetCommissioning(await Transaction("PIF-MFI"),
            [.. intake.Lines.Select(l => new GenerationPick(FixedAssetDocumentTypes.AssetIntake, intake.Id, l.Id, 1m, null, null))],
            new DateOnly(2026, 11, 20), "Recepție", [new CommissioningMemberInput(await Admin(), true, "Președinte")], null));
        await Send(new ValidateAssetCommissioning(draft.Id, draft.RowVersion));
        var assetId = intake.Lines.Single().AssetId;
        await Execute("""
            INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, DepreciationDelta, MonthsDelta, DocumentType, DocumentId, CreatedBy)
            VALUES (@Id, 'BOOK', '20261101', 'DEPRECIATION', 1000, 1, 'FixedAssets.DepreciationRun', 1, 1)
            """, new { Id = assetId });
        return assetId;
    }

    private async Task Scrap(long assetId)
    {
        var saved = await Send(new CreateAssetDisposal(await Transaction("IMF-CAS"), new DateOnly(2026, 12, 15), null, null, "Casare SAF-T",
            [new AssetDisposalLineInput(assetId)], [new DisposalMemberInput(await Admin(), true, "Președinte")]));
        var document = await Send(new GetAssetDisposal(saved.Id));
        await Send(new ApproveAssetDisposal(document.Id, true, document.RowVersion));
        document = await Send(new GetAssetDisposal(document.Id));
        await Send(new ValidateAssetDisposal(document.Id, document.RowVersion));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M7-A7")]
    public async Task The_assets_section_reads_the_register_and_the_annual_file_validates_with_the_anaf_schema()
    {
        Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate, FixedAssetsPermissions.AssetView,
            FixedAssetsPermissions.AssetViewValues, FixedAssetsPermissions.CommissioningManage, FixedAssetsPermissions.DisposalCreate,
            FixedAssetsPermissions.DisposalValidate, FixedAssetsPermissions.DisposalApprove]);
        var van = await Asset("Autoutilitară (D406 active)", 60_000m);
        await Scrap(van);
        // Plan 5.4 (13.12.2026): modernizarea pe 130 (varianta defensivă), gruparea fișelor pe 40, numărată la transferuri. Mișcări cu efect net zero
        // pe o fișă proprie, ca registrul celorlalte teste să rămână neatins.
        var press = await Asset("Presă (D406 coduri)", 10_000m);
        var pressNumber = await Query<string>("SELECT InventoryNumber FROM fa.Asset WHERE Id = @Id", new { Id = press });
        await Execute("""
            INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, GrossDelta, DocumentType, DocumentId, CreatedBy)
            VALUES (@Id, 'BOOK', '20261101', 'IMPROVEMENT', 500, 'FixedAssets.AssetValueChange', -1, 1),
                   (@Id, 'BOOK', '20261101', 'MERGE_OUT', -500, 'FixedAssets.AssetRestructure', -1, 1);
            """, new { Id = press });
        var number = await Query<string>("SELECT InventoryNumber FROM fa.Asset WHERE Id = @Id", new { Id = van });
        var fiscal = Random.Shared.Next(1000000, 9999999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        await Execute("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
            VALUES (@Code, N'Auto Distribuție SRL', 1, @Fiscal, 0, 1, 1, N'Str. Fabricii 3', N'Cluj-Napoca', N'CJ', 'RO', 1, 1);
            UPDATE fa.Asset SET SupplierPartnerId = CAST(SCOPE_IDENTITY() AS int) WHERE Id = @Id;
            """, new { Code = "P" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), Fiscal = fiscal, Id = van });

        await using var provider = Services(null, null);
        await using var scope = provider.CreateAsyncScope();
        var data = await scope.ServiceProvider.GetRequiredService<ISaftAssetsQuery>().GetAsync(Database.CompanyId, From, To, Ct);

        var asset = data.Assets.Single(a => a.InventoryNumber == number);
        Assert.Equal((0m, 60_000m, 60_000m, 0m), (asset.GrossBegin, asset.Additions, asset.Disposals, asset.GrossEnd));
        Assert.Equal(0m, asset.BookValueEnd);
        Assert.Equal("liniara", asset.DepreciationMethod);
        Assert.Equal(new SaftAssetSupplierDto("Auto Distribuție SRL", fiscal, "Str. Fabricii 3", "Cluj-Napoca", "RO", IsEu: true), asset.Supplier);
        Assert.Equal(new HashSet<string> { "10", "30", "130", "40" }, data.Transactions.Where(t => t.InventoryNumber == pressNumber).Select(t => t.TypeCode).ToHashSet());
        var pressed = data.Assets.Single(a => a.InventoryNumber == pressNumber);
        Assert.Equal((10_500m, -500m, 10_000m), (pressed.Additions, pressed.Transfers, pressed.GrossEnd));
        var types = data.Transactions.Where(t => t.InventoryNumber == number).Select(t => t.TypeCode).ToHashSet();
        Assert.Superset(new HashSet<string> { "10", "30", "50" }, types);
        var scrap = data.Transactions.Single(t => t.InventoryNumber == number && t.TypeCode == "50");
        Assert.True(scrap.BookValue < 0m);
        Assert.Equal(FixedAssetDocumentTypes.AssetDisposal, scrap.DocumentType);
        // Valoarea neta: bruta - amortizare - depreciere, la inceput si la sfarsit.
        Assert.All(data.Assets, a => Assert.True(a.BookValueEnd <= a.GrossEnd));

        // Antetul cere persoana de contact, telefonul si un cont bancar al firmei.
        await Execute("""
            EXEC fin.usp_CompanySetting_Save @CompanyId, 'Fin.Saft.ContactPerson', N'Maria Popescu', 1;
            UPDATE core.Company SET Phone = N'0264 000 000' WHERE Id = @CompanyId AND Phone IS NULL;
            IF NOT EXISTS (SELECT 1 FROM core.CompanyBankAccount WHERE CompanyId = @CompanyId AND IsActive = 1)
                INSERT INTO core.CompanyBankAccount (CompanyId, Iban, BankName, Currency, IsDefault, CreatedBy)
                VALUES (@CompanyId, 'RO49AAAA1B31007593840000', N'Banca de test', 'RON', 1, 1);
            """, new { Database.CompanyId });
        var generator = scope.ServiceProvider.GetServices<IStreamingTaxFileGenerator>().OfType<SaftAssetsFileGenerator>().Single();
        var company = await scope.ServiceProvider.GetRequiredService<ICompanyDirectory>().GetAtAsync(Database.CompanyId, To, Ct);
        using var output = new MemoryStream();
        await generator.WriteAsync(output, Database.CompanyId, company, From, To, Ct);

        var document = Validated(output.ToArray());
        XNamespace ns = SaftFileGenerator.Namespace;
        Assert.Equal("A", document.Descendants(ns + "HeaderComment").Single().Value);
        Assert.Contains(document.Descendants(ns + "Asset"), a => a.Element(ns + "AssetID")!.Value == number
            && a.Element(ns + "AssetSupplier")?.Element(ns + "SupplierID")?.Value == "00" + fiscal);
        Assert.Empty(document.Descendants(ns + "GeneralLedgerEntries").Single().Elements());
        Assert.Equal(data.Transactions.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
            document.Descendants(ns + "NumberOfAssetTransactions").Single().Value);
    }

    private static XDocument Validated(byte[] content)
    {
        // Schema publicata are spatiul de nume tinta „d406t”; fisierele aplicatiei folosesc „d406” (Finante, RAMAS-DE-FACUT 4.3).
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Schemas", "Ro_SAFT_Schema_v249_2025.xsd"))
            .Replace("mfp:anaf:dgti:d406t:declaratie:v1", SaftFileGenerator.Namespace, StringComparison.Ordinal);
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
}
