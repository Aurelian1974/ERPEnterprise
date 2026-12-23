using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Behaviors;
using Erp.FixedAssets.Application.Setup;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Infrastructure.Setup;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>Datele livrate si activarea modulului pe o firma (02.15 M1 3, 4.1): tranzactiile, catalogul, grupele, seriile, pragul, setarile.</summary>
[Trait("Category", "Integration")]
public sealed class FixedAssetsSetupIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private sealed record TransactionRow(int Id, string Code, string Name, string Behavior, string DocumentType, byte Mode, string? ConsumptionGroup,
        bool LimitsConsumption, decimal OverTolerancePct, bool AllowManualLines, bool AllowCostCenter, bool IsSystem, bool IsActive, int? CompanyId);

    private sealed record SourceRow(int TransactionTypeId, string SourceDocumentType, bool IsPrimary, byte Level, byte Measure, string? AllowedStatuses);

    private sealed record GroupRow(string Code, byte Nature, string AssetAccountCode, string? DepreciationAccountCode, string? ClassCode, string? BookProfile,
        string? TaxProfile, short? TaxLifeMonths);

    private sealed record ClassRow(string Code, string? ParentCode, byte Level, decimal? MinLifeYears, decimal? MaxLifeYears, byte FiscalCategory,
        bool IsSelectable);

    [Fact]
    [Trait("Criteriu", "02.15-M1-A1")]
    public async Task Every_shipped_transaction_is_a_system_transaction_that_matches_its_behavior()
    {
        var rows = await QueryList<TransactionRow>("""
            SELECT Id, Code, Name, Behavior, DocumentType, Mode, ConsumptionGroup, LimitsConsumption, OverTolerancePct, AllowManualLines, AllowCostCenter,
                IsSystem, IsActive, CompanyId
            FROM core.TransactionType WHERE Module = 'fa';
            """);
        var sources = await QueryList<SourceRow>("""
            SELECT s.TransactionTypeId, s.SourceDocumentType, s.IsPrimary, s.[Level], s.Measure, s.AllowedStatuses
            FROM core.TransactionTypeSource AS s JOIN core.TransactionType AS t ON t.Id = s.TransactionTypeId WHERE t.Module = 'fa';
            """);

        Assert.Equal(FixedAssetBehaviors.Shipped.Select(t => t.Code).Order(StringComparer.Ordinal), rows.Select(r => r.Code).Order(StringComparer.Ordinal));
        foreach (var shipped in FixedAssetBehaviors.Shipped)
        {
            var behavior = FixedAssetBehaviors.All.Single(b => b.Behavior == shipped.Behavior);
            var row = rows.Single(r => r.Code == shipped.Code);
            Assert.Equal((shipped.Name, behavior.Behavior, behavior.DocumentType, (byte)behavior.Mode, behavior.ConsumptionGroup, true,
                    shipped.AllowManualLines, shipped.AllowCostCenter),
                (row.Name, row.Behavior, row.DocumentType, row.Mode, row.ConsumptionGroup, row.LimitsConsumption, row.AllowManualLines, row.AllowCostCenter));
            Assert.True(row.IsSystem && row.IsActive && row.CompanyId is null && row.OverTolerancePct == 0m, shipped.Code);

            var seeded = sources.Where(s => s.TransactionTypeId == row.Id).Select(s => (s.SourceDocumentType, s.IsPrimary, s.Level, s.Measure,
                s.AllowedStatuses)).ToList();
            var declared = behavior.Sources.Select(s => (s.SourceDocumentType, s.IsPrimary, (byte)s.Level, (byte)s.Measure,
                (string?)("[" + string.Join(",", s.DefaultStatuses) + "]"))).ToList();
            Assert.Equal(declared, seeded);
        }
    }

    [Fact]
    [Trait("Criteriu", "02.15-M1-A1")]
    public async Task The_core_catalog_sees_the_45_behaviors_and_lists_the_shipped_intakes()
    {
        await InTransaction(async services =>
        {
            Assert.Equal(45, services.GetRequiredService<ITransactionBehaviorCatalog>().All.Count(b => b.Module == "fa"));
            var intakes = await services.GetRequiredService<ITransactionTypeService>().ListForUserAsync(Database.CompanyId,
                FixedAssetDocumentTypes.AssetIntake, Ct);
            Assert.Equal(["MFI-FF", "MFI-NIR", "MFI-INC", "MFI-PRD", "MFI-APT", "MFI-DON", "MFI-LSG", "MFI-PLS", "MFI-GRP", "MFI-INI", "MFI-ADJ"],
                intakes.Select(t => t.Code));
        });
    }

    [Fact]
    [Trait("Criteriu", "02.15-M1-A2")]
    public async Task A_company_receives_the_shipped_groups_series_threshold_and_settings_once()
    {
        var groups = await QueryList<GroupRow>("""
            SELECT g.Code, g.Nature, g.AssetAccountCode, g.DepreciationAccountCode, c.Code AS ClassCode, pb.Code AS BookProfile, pt.Code AS TaxProfile,
                bt.DefaultLifeMonths AS TaxLifeMonths
            FROM fa.AssetGroup AS g
            LEFT JOIN fa.AssetClassification AS c ON c.Id = g.DefaultClassificationId
            LEFT JOIN fa.AssetGroupBook AS bb ON bb.AssetGroupId = g.Id AND bb.BookCode = 'BOOK'
            LEFT JOIN fa.DepreciationProfile AS pb ON pb.Id = bb.DepreciationProfileId
            LEFT JOIN fa.AssetGroupBook AS bt ON bt.AssetGroupId = g.Id AND bt.BookCode = 'TAX'
            LEFT JOIN fa.DepreciationProfile AS pt ON pt.Id = bt.DepreciationProfileId
            WHERE g.CompanyId = @CompanyId ORDER BY g.Id;
            """, new { Database.CompanyId });

        Assert.Equal(["AUTO", "CLAD", "CONC", "ECHIP", "INC", "IT", "MASUR", "MOB", "OB", "SOFT", "TEREN"], groups.Select(g => g.Code).Order(StringComparer.Ordinal));
        Assert.Equal(new GroupRow("IT", 1, "214", "2814", "2.2.9", "LIN", "ACC-RO", null), groups.Single(g => g.Code == "IT"));
        Assert.Equal(new GroupRow("CLAD", 1, "212", "2812", "1.6.4", "LIN", "LIN", null), groups.Single(g => g.Code == "CLAD"));
        Assert.Equal(new GroupRow("ECHIP", 1, "2131", "2813", "2.1.28", "LIN", "DEGR-RO", null), groups.Single(g => g.Code == "ECHIP"));
        Assert.Equal(new GroupRow("SOFT", 2, "208", "2808", null, "LIN", "LIN", 36), groups.Single(g => g.Code == "SOFT"));
        Assert.Equal(new GroupRow("TEREN", 3, "2111", null, null, "NONE", "NONE", null), groups.Single(g => g.Code == "TEREN"));
        Assert.Equal(new GroupRow("INC", 4, "231.INV", null, null, null, null, null), groups.Single(g => g.Code == "INC"));

        var threshold = await Query<(DateTime ValidFrom, decimal Amount)>(
            "SELECT ValidFrom, Amount FROM fa.AssetThreshold WHERE CompanyId = @CompanyId", new { Database.CompanyId });
        Assert.Equal((RomaniaTime.Today(TimeProvider.System).ToDateTime(TimeOnly.MinValue), 5000m), threshold);
        Assert.Equal("MF", await Query<string>(
            "SELECT Prefix FROM fa.InventoryNumberSeries WHERE CompanyId = @CompanyId AND Kind = 1 AND IsDefault = 1", new { Database.CompanyId }));
        var settings = await Query<(byte IntakeMode, bool ConservationTax, bool ConservationBook, string Approval)>("""
            SELECT IntakeFromInvoiceMode, ConservationSuspendsTax, ConservationSuspendsBook, RequireApprovalKinds FROM fa.FixedAssetSettings
            WHERE CompanyId = @CompanyId
            """, new { Database.CompanyId });
        Assert.Equal(((byte)1, true, false, "DISPOSAL,REVALUATION,IMPAIRMENT,RESTRUCTURE"), settings);
        // 14 serii din M1 3.1 si seria PLP a predarii la plecare (M6.6), pe anul curent: fixture-ul le are si pe anii dinainte (R187).
        Assert.Equal(15, await Query<int>("""
            SELECT COUNT(*) FROM core.NumberSeries AS n JOIN core.DocumentType AS t ON t.Id = n.DocumentTypeId
            WHERE n.CompanyId = @CompanyId AND t.ModuleCode = N'FixedAssets' AND n.IsFiscal = 0
              AND n.[Year] = YEAR(CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'GTB Standard Time' AS date))
            """, new { Database.CompanyId }));

        // A doua activare (seed-ul rulat din nou, apoi FirmaModificata) nu dubleaza si nu schimba nimic din ce a ajustat contabilul.
        await Execute("UPDATE fa.AssetGroup SET Name = N'IT și birotică' WHERE CompanyId = @CompanyId AND Code = 'IT'", new { Database.CompanyId });
        var before = await Counts(Database.CompanyId);
        await Execute("""
            DECLARE @CompanyId int = 0;
            WHILE 1 = 1
            BEGIN
                SET @CompanyId = (SELECT MIN(Id) FROM core.Company WHERE IsActive = 1 AND Id > @CompanyId);
                IF @CompanyId IS NULL BREAK;
                EXEC fa.usp_FixedAssetCompany_Ensure @CompanyId = @CompanyId, @UserId = 1;
            END;
            """);
        await InTransaction(services => ActivatorUtilities.CreateInstance<InitializeCompanyFixedAssets>(services)
            .HandleAsync(new FirmaModificata("18547290", "Exemplu Distribuție SRL", true, false) { CompanyId = Database.CompanyId }, Ct));
        Assert.Equal(before, await Counts(Database.CompanyId));
        Assert.Equal("IT și birotică", await Query<string>("SELECT Name FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = 'IT'",
            new { Database.CompanyId }));

        // Grupele sunt ale fiecarei firme.
        Assert.Equal(11, await Query<int>("SELECT COUNT(*) FROM fa.AssetGroup WHERE CompanyId = @CompanyId", new { CompanyId = Database.OtherCompanyId }));
    }

    private async Task<(int Groups, int Books, int Thresholds, int Series, int Settings, int DocumentSeries)> Counts(int companyId) =>
        await Query<(int, int, int, int, int, int)>("""
            SELECT (SELECT COUNT(*) FROM fa.AssetGroup WHERE CompanyId = @CompanyId),
                (SELECT COUNT(*) FROM fa.AssetGroupBook AS b JOIN fa.AssetGroup AS g ON g.Id = b.AssetGroupId WHERE g.CompanyId = @CompanyId),
                (SELECT COUNT(*) FROM fa.AssetThreshold WHERE CompanyId = @CompanyId),
                (SELECT COUNT(*) FROM fa.InventoryNumberSeries WHERE CompanyId = @CompanyId),
                (SELECT COUNT(*) FROM fa.FixedAssetSettings WHERE CompanyId = @CompanyId),
                (SELECT COUNT(*) FROM core.NumberSeries AS n JOIN core.DocumentType AS t ON t.Id = n.DocumentTypeId
                    WHERE n.CompanyId = @CompanyId AND t.ModuleCode = N'FixedAssets');
            """, new { CompanyId = companyId });

    [Fact]
    [Trait("Criteriu", "02.15-M1-A3")]
    public async Task The_catalog_seed_is_a_complete_tree_with_valid_life_ranges()
    {
        var rows = await QueryList<ClassRow>("""
            SELECT c.Code, p.Code AS ParentCode, c.[Level], c.MinLifeYears, c.MaxLifeYears, c.FiscalCategory, c.IsSelectable
            FROM fa.AssetClassification AS c LEFT JOIN fa.AssetClassification AS p ON p.Id = c.ParentId WHERE c.IsSeed = 1;
            """);

        Assert.Equal(598, rows.Count);
        Assert.Equal(505, rows.Count(r => r.IsSelectable));
        Assert.All(rows.Where(r => r.Level > 1), r => Assert.NotNull(r.ParentCode));
        Assert.All(rows.Where(r => r.IsSelectable), r => Assert.True(r.MinLifeYears <= r.MaxLifeYears, r.Code));
        Assert.Equal(["1", "2", "3"], rows.Where(r => r.Level == 1).Select(r => r.Code).Order(StringComparer.Ordinal));

        Assert.Equal(new ClassRow("2.2.9", "2.2", 3, 2m, 4m, 2, true), rows.Single(r => r.Code == "2.2.9"));
        Assert.Equal(new ClassRow("2.3.6.8.1", "2.3.6.8", 5, 4m, 8m, 3, true), rows.Single(r => r.Code == "2.3.6.8.1"));
        // Un nod cu durata si cu exceptii sub el se poate alege (decizia de pornire 4); variantele a) / b) sunt coduri copil.
        Assert.Equal(new ClassRow("1.1.1", "1.1", 3, 40m, 60m, 1, true), rows.Single(r => r.Code == "1.1.1"));
        Assert.Equal(new ClassRow("2.1.6.1.1.b", "2.1.6.1.1", 6, 6m, 10m, 2, true), rows.Single(r => r.Code == "2.1.6.1.1.b"));
        Assert.False(rows.Single(r => r.Code == "2.1.6.1.1").IsSelectable);

        // Seed-ul rulat din nou nu dubleaza si nu suprascrie denumirile schimbate.
        await Execute("UPDATE fa.AssetClassification SET Name = N'Calculatoare și periferice' WHERE Code = '2.2.9'");
        await Execute("""
            DECLARE @Rows fa.AssetClassificationSeedList;
            INSERT INTO @Rows (Code, [Level], Name, MinLifeYears, MaxLifeYears, FiscalCategory) VALUES ('2.2.9', 3, N'Calculatoare electronice', 2, 4, 2);
            EXEC fa.usp_AssetClassification_SeedMerge @Rows = @Rows, @ValidFrom = '2005-01-01', @Source = N'test';
            """);
        Assert.Equal(598, await Query<int>("SELECT COUNT(*) FROM fa.AssetClassification WHERE IsSeed = 1"));
        Assert.Equal("Calculatoare și periferice", await Query<string>("SELECT Name FROM fa.AssetClassification WHERE Code = '2.2.9'"));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M1-A13")]
    public async Task Codes_are_matched_through_their_upper_case_keys_on_the_case_sensitive_database()
    {
        Assert.Equal("IT", await Query<string>("SELECT Code FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND CodeKey = UPPER(@Code)",
            new { Database.CompanyId, Code = "it" }));
        Assert.Equal("DEGR-RO", await Query<string>("SELECT Code FROM fa.DepreciationProfile WHERE CodeKey = UPPER(@Code)", new { Code = "degr-ro" }));
        Assert.Equal("2.1.6.1.1.a", await Query<string>("SELECT Code FROM fa.AssetClassification WHERE CodeKey = UPPER(@Code)", new { Code = "2.1.6.1.1.A" }));
    }

    [Fact]
    public async Task Permissions_and_roles_follow_the_specification()
    {
        var permissions = await QueryList<string>("SELECT Code FROM core.Permission WHERE ModuleCode = N'FixedAssets' ORDER BY Code");
        Assert.Equal(["FixedAssets.Asset.EditDescriptive", "FixedAssets.Asset.View", "FixedAssets.Asset.ViewValues", "FixedAssets.Book.Ifrs",
            "FixedAssets.Classification.Manage", "FixedAssets.Commissioning.Manage", "FixedAssets.Configuration.Manage",
            "FixedAssets.Configuration.View", "FixedAssets.Conservation.Manage", "FixedAssets.Construction.Manage", "FixedAssets.Count.Create", "FixedAssets.Count.ForceUnfinished",
            "FixedAssets.Count.Resolve", "FixedAssets.Count.Scan", "FixedAssets.Count.Start", "FixedAssets.Count.Validate", "FixedAssets.Count.View",
            "FixedAssets.Depreciation.Generate",
            "FixedAssets.Depreciation.Reverse", "FixedAssets.Depreciation.Validate", "FixedAssets.Depreciation.View", "FixedAssets.Disposal.Approve",
            "FixedAssets.Disposal.Create", "FixedAssets.Disposal.Reverse", "FixedAssets.Disposal.Validate", "FixedAssets.Forecast.View",
            "FixedAssets.Handover.Manage", "FixedAssets.Intake.Create", "FixedAssets.Intake.Reverse", "FixedAssets.Intake.Validate",
            "FixedAssets.InUse.ConfirmReceipt", "FixedAssets.InUse.Issue", "FixedAssets.InUse.Return", "FixedAssets.InUse.Transfer", "FixedAssets.InUse.View",
            "FixedAssets.InUse.WriteOff", "FixedAssets.Label.Print",
            "FixedAssets.Nomenclature.Manage", "FixedAssets.Opening.Import", "FixedAssets.Operation.Reverse", "FixedAssets.Reports.Statutory",
            "FixedAssets.Reports.View", "FixedAssets.Restructure.Create", "FixedAssets.Restructure.Validate", "FixedAssets.Revaluation.Import", "FixedAssets.ThirdParty.Manage", "FixedAssets.Transfer.ConfirmReceipt", "FixedAssets.Transfer.Create",
            "FixedAssets.Transfer.Validate", "FixedAssets.UsageReading.Enter", "FixedAssets.UsefulLife.OutOfRange", "FixedAssets.ValueChange.Create",
            "FixedAssets.ValueChange.Validate"],
            permissions);
        var roles = await QueryList<string>("""
            SELECT Code FROM core.Role WHERE Code IN (N'CONTABIL_MF', N'ADMIN_PATRIMONIU', N'SEF_ADMINISTRATIV', N'RESP_LOC', N'ANGAJAT') AND IsSystem = 1 ORDER BY Code
            """);
        Assert.Equal(["ADMIN_PATRIMONIU", "ANGAJAT", "CONTABIL_MF", "RESP_LOC", "SEF_ADMINISTRATIV"], roles);
        // Toate permisiunile modulului, mai putin aprobarea iesirilor (Seful administrativ, M5 8) si scanarea inventarului (comisia, M7 8).
        Assert.Equal(51, await Query<int>("""
            SELECT COUNT(*) FROM core.RolePermission AS rp JOIN core.Role AS r ON r.Id = rp.RoleId JOIN core.Permission AS p ON p.Id = rp.PermissionId
            WHERE r.Code = N'CONTABIL_MF' AND p.ModuleCode = N'FixedAssets'
            """));
        // Administratorul de patrimoniu vede fisele fara valori, tipareste etichetele (M2 8), introduce citirile utilajelor (M3 8), muta bunurile,
        // confirma primirea, conserva si face ciorna restructurarii (M4 8) si a iesirii (M5 8); tine evidenta obiectelor de inventar (M6 8).
        Assert.Equal(["FixedAssets.Asset.EditDescriptive", "FixedAssets.Asset.View", "FixedAssets.Commissioning.Manage", "FixedAssets.Conservation.Manage",
            "FixedAssets.Count.Create", "FixedAssets.Count.Resolve", "FixedAssets.Count.Scan", "FixedAssets.Count.Start", "FixedAssets.Count.View",
            "FixedAssets.Disposal.Create", "FixedAssets.Handover.Manage", "FixedAssets.InUse.Issue", "FixedAssets.InUse.Return", "FixedAssets.InUse.Transfer",
            "FixedAssets.InUse.View", "FixedAssets.InUse.WriteOff", "FixedAssets.Label.Print", "FixedAssets.Nomenclature.Manage",
            "FixedAssets.Reports.View", "FixedAssets.Restructure.Create", "FixedAssets.ThirdParty.Manage", "FixedAssets.Transfer.ConfirmReceipt", "FixedAssets.Transfer.Create", "FixedAssets.Transfer.Validate", "FixedAssets.UsageReading.Enter"],
            await QueryList<string>("""
            SELECT p.Code FROM core.RolePermission AS rp JOIN core.Role AS r ON r.Id = rp.RoleId JOIN core.Permission AS p ON p.Id = rp.PermissionId
            WHERE r.Code = N'ADMIN_PATRIMONIU' AND p.ModuleCode = N'FixedAssets' ORDER BY p.Code
            """));
        // Rolurile celorlalte module (plan 5.1, M1 8): contabilul sef si directorul economic vad tot si valideaza modificarile de valoare, directorul
        // aproba si iesirile; membrul comisiei vede fisele si inventarele, pe langa scanare.
        string[] chief = ["FixedAssets.Asset.View", "FixedAssets.Asset.ViewValues", "FixedAssets.Configuration.View", "FixedAssets.Count.View",
            "FixedAssets.Depreciation.View", "FixedAssets.Forecast.View", "FixedAssets.InUse.View", "FixedAssets.Reports.Statutory", "FixedAssets.Reports.View",
            "FixedAssets.ValueChange.Validate"];
        Assert.Subset(new HashSet<string>(await Granted("CONTABIL_SEF")), new HashSet<string>(chief));
        Assert.Subset(new HashSet<string>(await Granted("DIRECTOR_ECONOMIC")), new HashSet<string>([.. chief, "FixedAssets.Disposal.Approve"]));
        Assert.Equal(["FixedAssets.Asset.View", "FixedAssets.Count.Scan", "FixedAssets.Count.View"], await Granted("MEMBRU_COMISIE"));
        // Rolul Angajat (plan 5.3, punctul 7): numai confirmarea primirii proprii.
        Assert.Equal(["FixedAssets.InUse.ConfirmReceipt"], await Granted("ANGAJAT"));
        // Cele 14 din M1 3.1, costul investitiei (precizare M2.5) si repartizarea pe analitice (M4.1c), ultimele doua fara serie, si predarea la
        // plecare (M6.6).
        Assert.Equal(18, await Query<int>("SELECT COUNT(*) FROM core.DocumentType WHERE ModuleCode = N'FixedAssets'"));
    }

    private Task<IReadOnlyList<string>> Granted(string role) => QueryList<string>("""
        SELECT p.Code FROM core.RolePermission AS rp JOIN core.Role AS r ON r.Id = rp.RoleId JOIN core.Permission AS p ON p.Id = rp.PermissionId
        WHERE r.Code = @Role AND r.IsSystem = 1 AND p.ModuleCode = N'FixedAssets' ORDER BY p.Code
        """, new { Role = role });
}
