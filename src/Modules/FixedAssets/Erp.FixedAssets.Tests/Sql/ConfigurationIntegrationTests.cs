using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Configuration;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>Configurarea M1 prin pipeline (02.15 M1 3.5–3.11, 4.2–4.5): grupele, profilurile, pragul, setarile, nomenclatoarele.</summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ConfigurationIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAnyAsync<ErpException>(action)).Code;

    private async Task<AssetGroupEditDto> ItGroup()
    {
        var id = (await Send(new GetAssetGroups())).Single(g => g.Code == "IT").Id;
        return await Send(new GetAssetGroup(id));
    }

    private async Task<int> ProfileId(string code) => (await Send(new GetDepreciationProfiles())).Single(p => p.Code == code).Id!.Value;

    private static AssetGroupEditDto WithBook(AssetGroupEditDto g, string book, Func<AssetGroupBookDto, AssetGroupBookDto> change) =>
        g with { Books = [.. g.Books.Select(b => b.BookCode == book ? change(b) : b)] };

    [Fact]
    [Trait("Criteriu", "02.15-M1-A6")]
    public async Task Tax_life_outside_the_class_is_refused_and_book_life_outside_needs_the_right()
    {
        var it = await ItGroup();
        Assert.Equal(["BOOK", "TAX"], it.Books.Select(b => b.BookCode));

        // 2.2.9 are 2–4 ani: 24 de luni pe TAX se accepta, 60 nu (65001).
        var saved = await Send(new SaveAssetGroup(WithBook(it, "TAX", b => b with { DefaultLifeMonths = 24 })));
        it = await Send(new GetAssetGroup(saved.Id));
        Assert.Equal((short)24, it.Books.Single(b => b.BookCode == "TAX").DefaultLifeMonths);
        Assert.Equal("FA_TAX_LIFE_OUT_OF_RANGE", await Error(() => Send(new SaveAssetGroup(WithBook(it, "TAX", b => b with { DefaultLifeMonths = 60 })))));

        // Pe BOOK, 60 de luni cere dreptul de durata in afara intervalului (65012); cu dreptul se accepta.
        var book60 = WithBook(it, "BOOK", b => b with { DefaultLifeMonths = 60 });
        Permissions.Remove(FixedAssetsPermissions.UsefulLifeOutOfRange);
        try
        {
            Assert.Equal("FA_USEFUL_LIFE_REASON_REQUIRED", await Error(() => Send(new SaveAssetGroup(book60))));
        }
        finally
        {
            Permissions.Add(FixedAssetsPermissions.UsefulLifeOutOfRange);
        }

        await Send(new SaveAssetGroup(book60));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M1-A5")]
    public async Task Intangible_tax_methods_follow_the_patent_or_software_kind_of_the_group()
    {
        // Codul fiscal art. 28 alin. (9): fara fel doar liniar; programele liniar sau degresiv pe 36 de luni; brevetele si degresiv sau accelerat.
        var softId = (await Send(new GetAssetGroups())).Single(g => g.Code == "SOFT").Id;
        var original = await Send(new GetAssetGroup(softId));
        var degressive = await ProfileId("DEGR-RO");
        var accelerated = await ProfileId("ACC-RO");
        AssetGroupEditDto Tax(AssetGroupEditDto g, int profile, short life, byte kind) =>
            WithBook(g, "TAX", b => b with { DepreciationProfileId = profile, DefaultLifeMonths = life, AllowedProfileIds = [] }) with { IntangibleKind = kind };

        Assert.Equal((byte)0, original.IntangibleKind);
        Assert.Equal("FA_TAX_METHOD_NOT_ALLOWED", await Error(() => Send(new SaveAssetGroup(Tax(original, degressive, 36, 0)))));
        var saved = await Send(new SaveAssetGroup(Tax(original, degressive, 36, 2)));
        var soft = await Send(new GetAssetGroup(saved.Id));
        Assert.Equal(((byte)2, degressive), (soft.IntangibleKind, soft.Books.Single(b => b.BookCode == "TAX").DepreciationProfileId));
        Assert.Equal("FA_TAX_METHOD_NOT_ALLOWED", await Error(() => Send(new SaveAssetGroup(Tax(soft, accelerated, 36, 2)))));
        Assert.Equal("FA_TAX_LIFE_OUT_OF_RANGE", await Error(() => Send(new SaveAssetGroup(Tax(soft, degressive, 48, 2)))));
        saved = await Send(new SaveAssetGroup(Tax(soft, accelerated, 60, 1)));

        soft = await Send(new GetAssetGroup(saved.Id));
        await Send(new SaveAssetGroup(original with { RowVersion = soft.RowVersion }));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M1-A5")]
    public async Task Tax_profiles_follow_the_fiscal_category_of_the_class()
    {
        var clad = await Send(new GetAssetGroup((await Send(new GetAssetGroups())).Single(g => g.Code == "CLAD").Id));
        var degressive = await ProfileId("DEGR-RO");
        Assert.Equal("FA_TAX_METHOD_NOT_ALLOWED",
            await Error(() => Send(new SaveAssetGroup(WithBook(clad, "TAX", b => b with { DepreciationProfileId = degressive, DefaultLifeMonths = null })))));

        // Acceleratul pe 2.2.9 (grupa IT livrata) e acceptat; profilul pe unitati produse nu se foloseste pe TAX.
        var it = await ItGroup();
        Assert.Equal(await ProfileId("ACC-RO"), it.Books.Single(b => b.BookCode == "TAX").DepreciationProfileId);
        await Send(new SaveAssetGroup(it));
        var units = await ProfileId("UNIT");
        var itAgain = await ItGroup();
        Assert.Equal("FA_PROFILE_BOOK_NOT_ALLOWED",
            await Error(() => Send(new SaveAssetGroup(WithBook(itAgain, "TAX", b => b with { DepreciationProfileId = units })))));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M1-A9")]
    public async Task A_group_account_must_be_a_postable_account_of_the_company()
    {
        var it = await ItGroup();
        Assert.Equal("FA_GROUP_ACCOUNT_INVALID", await Error(() => Send(new SaveAssetGroup(it with { AssetAccountCode = "213" }))));
        Assert.Equal("FA_GROUP_ACCOUNT_INVALID", await Error(() => Send(new SaveAssetGroup(it with { DepreciationAccountCode = "9999" }))));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M1-A3")]
    public async Task An_abrogated_or_undated_class_cannot_be_chosen_for_a_group()
    {
        var it = await ItGroup();
        var branch = await Query<int>("SELECT Id FROM fa.AssetClassification WHERE Code = '2.2'");
        Assert.Equal("FA_CLASSIFICATION_NOT_SELECTABLE", await Error(() => Send(new SaveAssetGroup(it with { DefaultClassificationId = branch }))));

        var abrogated = await Query<int>("SELECT Id FROM fa.AssetClassification WHERE Code = '2.2.10'");
        await Execute("UPDATE fa.AssetClassification SET ValidTo = '2020-12-31' WHERE Id = @abrogated", new { abrogated });
        try
        {
            Assert.Equal("FA_CLASSIFICATION_NOT_SELECTABLE", await Error(() => Send(new SaveAssetGroup(it with { DefaultClassificationId = abrogated }))));
            // Grupa care o folosea deja (MASUR) ramane cu ea.
            Assert.Equal("2.2.10", (await Send(new GetAssetGroups())).Single(g => g.Code == "MASUR").ClassificationCode);
        }
        finally
        {
            await Execute("UPDATE fa.AssetClassification SET ValidTo = NULL WHERE Id = @abrogated", new { abrogated });
        }

        var catalog = await Send(new GetAssetClassifications());
        Assert.Equal(598, catalog.Count);
        Assert.Equal(505, catalog.Count(c => c.IsSelectable));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M1-A13")]
    public async Task Group_codes_are_unique_in_the_company_regardless_of_case()
    {
        var it = await ItGroup();
        var copy = it with { Id = null, RowVersion = null, Code = "it", Name = "Altă grupă IT" };
        Assert.Equal("FA_CODE_DUPLICATE", await Error(() => Send(new SaveAssetGroup(copy))));

        // Cu alt cod grupa se creeaza, cu regimurile copiate, si anunta Finantele si Achizitiile.
        var saved = await Send(new SaveAssetGroup(copy with { Code = "LAPTOP" }));
        var laptop = await Send(new GetAssetGroup(saved.Id));
        Assert.Equal(["BOOK", "TAX"], laptop.Books.Select(b => b.BookCode));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%GrupaMijloaceFixeModificata%' AND Payload LIKE N'%LAPTOP%'"));

        // Versiunea veche e refuzata.
        await Send(new SaveAssetGroup(laptop with { Name = "Laptopuri" }));
        Assert.Equal(CoreErrorCodes.ConcurrencyConflict, await Error(() => Send(new SaveAssetGroup(laptop with { Name = "Laptopuri vechi" }))));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M1-A12")]
    public async Task A_shipped_profile_is_read_only_but_its_copy_can_be_changed()
    {
        var shipped = (await Send(new GetDepreciationProfiles())).Single(p => p.Code == "DEGR-RO");
        Assert.True(shipped.IsSystem);
        Assert.Equal("FA_SYSTEM_PROFILE_READONLY", await Error(() => Send(new SaveDepreciationProfile(shipped with { Name = "Degresiv modificat" }))));

        var copy = await Send(new SaveDepreciationProfile(shipped with { Id = null, RowVersion = null, Code = "DEGR-COPIE", Name = "Degresiv propriu" }));
        await Send(new SaveDepreciationProfile(shipped with { Id = copy.Id, RowVersion = copy.RowVersion, Code = "DEGR-COPIE", Name = "Degresiv 2" }));
        Assert.Equal("Degresiv 2", (await Send(new GetDepreciationProfiles())).Single(p => p.Id == copy.Id).Name);
        Assert.Equal("FA_CODE_DUPLICATE",
            await Error(() => Send(new SaveDepreciationProfile(shipped with { Id = null, RowVersion = null, Code = "degr-copie" }))));

        // Previzualizarea profilului livrat pe stivuitorul din 3.6.
        var preview = await Send(new PreviewDepreciationPlan(shipped.Id!.Value, 98_400m, 96));
        Assert.Equal([24_600.00m, 18_450.00m, 13_837.50m, 10_378.13m, 7_783.59m, 7_783.59m, 7_783.59m, 7_783.60m], preview.YearTotals);
        Assert.Equal(49, preview.SwitchMonth);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M1-A8")]
    public async Task A_threshold_in_a_closed_month_is_refused()
    {
        await Execute("""
            INSERT INTO fin.FiscalYear (CompanyId, [Year], StartDate, EndDate, CreatedBy) VALUES (@CompanyId, 2021, '2021-01-01', '2021-12-31', 1);
            INSERT INTO fin.AccountingPeriod (CompanyId, FiscalYearId, PeriodNo, StartDate, EndDate, Status, CreatedBy)
            VALUES (@CompanyId, SCOPE_IDENTITY(), 3, '2021-03-01', '2021-03-31', 3, 1);
            """, new { Database.CompanyId });
        Assert.Equal("FA_THRESHOLD_DATE_CONFLICT", await Error(() => Send(new AddAssetThreshold(new DateOnly(2021, 3, 15), 2_500m, "Legea 227/2015"))));

        // O data fara perioada inchisa se accepta; aceeasi data a doua oara nu.
        await Send(new AddAssetThreshold(new DateOnly(2022, 1, 1), 2_500m, "Legea 227/2015, art. 7"));
        Assert.Equal("FA_THRESHOLD_DATE_CONFLICT", await Error(() => Send(new AddAssetThreshold(new DateOnly(2022, 1, 1), 3_000m, "Alt act"))));
        var thresholds = await Send(new GetAssetThresholds());
        Assert.Equal([5_000m, 2_500m], thresholds.Select(t => t.Amount));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%PragMijloaceFixeModificat%'"));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M1-A2")]
    public async Task Company_created_without_the_event_gets_the_delivered_groups_at_the_first_reading()
    {
        // Firma creata direct (ca datele demonstrative ale bazelor de dezvoltare si E2E), fara FirmaModificata si fara seed dupa ea.
        var company = await Query<int>("""
            INSERT INTO core.Company (Code, Name, FiscalCode, VatPayer, VatOnCollection, TradeRegisterNo, Address, City, CountyCode, CountryCode,
                DefaultPrecisionPolicyId, IncludeInConsolidation, IsActive, CreatedBy)
            SELECT N'EXNOU', N'Exemplu Nou SRL', N'18020019', 1, 0, N'J40/1235/2015', N'Str. Exemplu 2', N'București', N'B', 'RO', Id, 1, 1, 1
            FROM core.PrecisionPolicy WHERE Code = N'STANDARD';
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """);
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fa.AssetGroup WHERE CompanyId = @company", new { company }));

        var groups = await Send(new GetAssetGroups(), companyId: company);

        Assert.Equal(11, groups.Count);
        Assert.Contains(groups, g => g.Code == "IT");
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM fa.FixedAssetSettings WHERE CompanyId = @company", new { company }));
        // A doua citire nu mai activeaza nimic.
        Assert.Equal(11, (await Send(new GetAssetGroups(), companyId: company)).Count);
    }

    [Fact]
    public async Task Settings_are_saved_with_the_version_and_ifrs_keeps_its_activation_date()
    {
        var settings = await Send(new GetFixedAssetSettings());
        Assert.Equal((byte)1, settings.BelowThresholdPolicy);
        Assert.False(settings.IfrsBookEnabled);

        await Send(new SaveFixedAssetSettings(settings with { IfrsBookEnabled = true, DepreciationRunDay = 3 }));
        var saved = await Send(new GetFixedAssetSettings());
        Assert.True(saved.IfrsBookEnabled);
        Assert.NotNull(saved.IfrsEnabledAt);
        Assert.Equal((byte)3, saved.DepreciationRunDay);
        Assert.Equal(CoreErrorCodes.ConcurrencyConflict, await Error(() => Send(new SaveFixedAssetSettings(settings))));
        Assert.Equal(CoreErrorCodes.Validation, await Error(() => Send(new SaveFixedAssetSettings(saved with { RequireApprovalKinds = "ORICE" }))));
        await Send(new SaveFixedAssetSettings(saved with { IfrsBookEnabled = false, DepreciationRunDay = 1 }));

        // Textul politicii contabile din procesul-verbal de reevaluare (plan 5.1, E12): null = neschimbat, gol = sters.
        const string Policy = "Pentru bunurile cu valoarea netă zero se aplică metoda eliminării amortizării, cu costul de înlocuire din raport.";
        var current = await Send(new GetFixedAssetSettings());
        await Send(new SaveFixedAssetSettings(current with { RevaluationPolicyText = Policy }));
        current = await Send(new GetFixedAssetSettings());
        Assert.Equal(Policy, current.RevaluationPolicyText);
        await Send(new SaveFixedAssetSettings(current with { RevaluationPolicyText = null }));
        current = await Send(new GetFixedAssetSettings());
        Assert.Equal(Policy, current.RevaluationPolicyText);
        await Send(new SaveFixedAssetSettings(current with { RevaluationPolicyText = "  " }));
        Assert.Null((await Send(new GetFixedAssetSettings())).RevaluationPolicyText);
        Assert.Equal(CoreErrorCodes.Validation, await Error(() => Send(new SaveFixedAssetSettings(current with { RevaluationPolicyText = new string('x', 2001) }))));
    }

    [Fact]
    public async Task Nomenclatures_keep_the_shipped_codes()
    {
        var all = await Send(new GetFixedAssetNomenclatures());
        Assert.Contains(all.Items, i => i.Kind == NomenclatureKinds.Reason);
        Assert.Contains(all.Items, i => i.Kind == NomenclatureKinds.Mode);
        Assert.Contains(all.Items, i => i.Kind == NomenclatureKinds.Condition);
        Assert.NotEmpty(all.LabelFormats);
        Assert.Equal(2, all.InventoryNumberSeries.Count);

        var shipped = all.Items.First(i => i.Kind == NomenclatureKinds.Condition && i.IsSystem);
        await Send(new SaveFixedAssetNomenclature(shipped with { Code = "ALTCOD", Name = "Stare redenumită" }));
        var after = (await Send(new GetFixedAssetNomenclatures())).Items.Single(i => i.Kind == NomenclatureKinds.Condition && i.Id == shipped.Id);
        Assert.Equal((shipped.Code, "Stare redenumită"), (after.Code, after.Name));

        var own = await Send(new SaveFixedAssetNomenclature(new NomenclatureItemDto(null, NomenclatureKinds.Reason, "UZURA2", "Uzură accelerată", 4, null,
            true, false, true, null)));
        Assert.True(own.Id > 0);
        Assert.Equal("FA_CODE_DUPLICATE", await Error(() => Send(new SaveFixedAssetNomenclature(new NomenclatureItemDto(null, NomenclatureKinds.Reason,
            "uzura2", "Dublură", 4, null, false, false, true, null)))));
    }
}
