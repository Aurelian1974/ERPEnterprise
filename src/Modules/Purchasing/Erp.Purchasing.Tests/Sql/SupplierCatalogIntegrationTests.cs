using Erp.Core.Contracts;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Catalog;
using Erp.Purchasing.Application.Suppliers;
using Erp.Purchasing.Contracts;
using Erp.Testing.Sql;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Conditiile furnizorului, catalogul lui si potrivirea liniilor pe SQL Server real (02.04, A1.2): unicitatea codului (A1-A9), invatarea (A1-A8),
/// UM-ul din setul articolului, regulile pe denumire si maparea UM.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SupplierCatalogIntegrationTests(PurchasingDatabase database) : PurchasingTestBase(database), IClassFixture<PurchasingDatabase>
{
    private static async Task<ErpException> Refused(Func<Task> action) => await Assert.ThrowsAnyAsync<ErpException>(action);

    private static string Unique(string prefix) => prefix + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

    /// <summary>Un articol cu o varianta, cu setul de UM format din cea de baza si inca una (12 la baza).</summary>
    private async Task<(int VariantId, int BaseUom, int BoxUom)> NewVariant(string? code = null)
    {
        code ??= Unique("IT");
        var item = await Query<(int ItemId, int Base, int Box)>("""
            DECLARE @Base int, @Set int;
            SELECT TOP (1) @Set = l.UomSetId, @Base = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
            DECLARE @Box int = (SELECT TOP (1) Id FROM core.UnitOfMeasure WHERE Id <> @Base AND IsActive = 1 ORDER BY Id);
            INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
            VALUES (@Code, N'Articol ' + @Code, 1, @Set, @Base, (SELECT TOP (1) Id FROM core.VatRate ORDER BY Id), 1, 1);
            DECLARE @ItemId int = SCOPE_IDENTITY();
            INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@ItemId, @Base, 1), (@ItemId, @Box, 12);
            SELECT @ItemId AS ItemId, @Base AS [Base], @Box AS Box;
            """, new { Code = code });
        var variant = await Query<int>("""
            INSERT INTO core.ItemVariant (ItemId, Code, Name, CreatedBy) VALUES (@ItemId, @Code, @Code, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { item.ItemId, Code = code });
        return (variant, item.Base, item.Box);
    }

    private async Task<int> NewSupplier()
    {
        var code = Unique("F");
        return await Query<int>("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
            VALUES (@Code, @Code, 1, @Code, 0, 1, 1, N'Str. Test 1', N'Ploiești', N'PH', 'RO', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Code = code });
    }

    private static SaveSupplierItem Item(int partner, int variant, int uom, string? code = "AP-05", string? name = "Apă plată 0,5 L", bool preferred = false,
        bool allCompanies = false) =>
        new(null, partner, variant, allCompanies, code, name, null, uom, null, null, null, preferred, null, 1, true, null);

    [Fact]
    [Trait("Criteriu", "02.04-A1-A8")]
    public async Task A_unit_of_the_item_set_is_accepted_even_when_the_item_has_no_own_exceptions()
    {
        var supplier = await NewSupplier();
        // Articolul foloseste setul lui de UM si nu are randuri in core.ItemUom (care tine doar exceptiile de la set).
        var item = await Query<(int VariantId, int Unit)>("""
            DECLARE @Set int, @Base int;
            SELECT TOP (1) @Set = l.UomSetId, @Base = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
            DECLARE @Code nvarchar(40) = CONCAT(N'SET', REPLACE(CAST(NEWID() AS nvarchar(40)), N'-', N''));
            INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
            VALUES (LEFT(@Code, 20), N'Articol set', 1, @Set, @Base, (SELECT TOP (1) Id FROM core.VatRate ORDER BY Id), 1, 1);
            DECLARE @ItemId int = SCOPE_IDENTITY();
            INSERT INTO core.ItemVariant (ItemId, Code, Name, CreatedBy) VALUES (@ItemId, LEFT(@Code, 20), N'Varianta set', 1);
            SELECT CAST(SCOPE_IDENTITY() AS int) AS VariantId, @Base AS Unit;
            """);
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM core.ItemUom AS x JOIN core.ItemVariant AS v ON v.ItemId = x.ItemId WHERE v.Id = @v", new { v = item.VariantId }));

        var saved = await Send(Item(supplier, item.VariantId, item.Unit, "SET-1"));
        Assert.True(saved.Id > 0);
    }

    [Fact]
    [Trait("Criteriu", "02.01-N5.5")]
    public async Task Merging_items_moves_the_catalog_rows_in_units_with_the_same_factor_and_keeps_the_rows_of_suppliers_that_have_the_kept_item()
    {
        var (keptVariant, baseUom, boxUom) = await NewVariant();
        var (mergedVariant, _, _) = await NewVariant();
        var (keptItem, mergedItem) = (await Query<int>("SELECT ItemId FROM core.ItemVariant WHERE Id = @Id", new { Id = keptVariant }),
            await Query<int>("SELECT ItemId FROM core.ItemVariant WHERE Id = @Id", new { Id = mergedVariant }));
        // Cutia celui unit are alt factor (6 in loc de 12): randul in cutii nu se muta.
        await Query<int>("UPDATE core.ItemUom SET FactorToBase = 6 WHERE ItemId = @I AND UomId = @U; SELECT 1;", new { I = mergedItem, U = boxUom });
        var supplier = await NewSupplier();
        var other = await NewSupplier();
        var moved = await Send(Item(supplier, mergedVariant, baseUom, Unique("B")));
        var box = await Send(Item(supplier, mergedVariant, boxUom, Unique("C")));
        await Send(Item(other, keptVariant, baseUom, Unique("K")));
        var duplicate = await Send(Item(other, mergedVariant, baseUom, Unique("D")));

        for (var i = 0; i < 2; i++)
        {
            await InTransaction(services => ActivatorUtilities.CreateInstance<Erp.Purchasing.Infrastructure.Events.MergeItemPurchasing>(services)
                .HandleAsync(new ArticolUnificat(keptItem, mergedItem) { MergedBy = 1 }, Ct));
        }

        Assert.Equal(keptVariant, await Query<int>("SELECT ItemVariantId FROM purch.SupplierItem WHERE Id = @Id", new { moved.Id }));
        Assert.Equal(mergedVariant, await Query<int>("SELECT ItemVariantId FROM purch.SupplierItem WHERE Id = @Id", new { box.Id }));
        Assert.Equal(mergedVariant, await Query<int>("SELECT ItemVariantId FROM purch.SupplierItem WHERE Id = @Id", new { duplicate.Id }));
    }

    /// <summary>Articolul implicit al facturilor (R312) și cel de transport sunt numai nestocabile: trec pe articolul păstrat sau se golesc când el e de stoc.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Criteriu", "02.01-N5.5")]
    public async Task Merging_items_moves_the_default_expense_item_and_the_freight_item_or_clears_them_when_the_kept_item_is_stocked(bool keptIsStocked)
    {
        var ((kept, _, _), (merged, _, _)) = (await NewVariant(), await NewVariant());
        var items = await QueryList<int>("SELECT ItemId FROM core.ItemVariant WHERE Id IN (@kept, @merged) ORDER BY CASE Id WHEN @kept THEN 1 ELSE 2 END", new { kept, merged });
        var supplier = await NewSupplier();
        var freight = await Query<int?>("""
            IF NOT EXISTS (SELECT 1 FROM purch.PurchaseSettings WHERE CompanyId = @CompanyId) INSERT INTO purch.PurchaseSettings (CompanyId, CreatedBy) VALUES (@CompanyId, 1);
            SELECT FreightItemVariantId FROM purch.PurchaseSettings WHERE CompanyId = @CompanyId;
            """, new { Database.CompanyId });
        await Query<int>("""
            UPDATE core.Item SET IsStockable = CASE WHEN Id = @Kept THEN @keptIsStocked ELSE 0 END WHERE Id IN (@Kept, @Merged);
            INSERT INTO purch.SupplierTerms (CompanyId, PartnerId, CurrencyCode, PaymentTermDays, LeadTimeDays, OrderChannel, IsBlocked, IsCritical, AutoEmailSupplier,
                DefaultItemVariantId, CreatedBy)
            VALUES (@CompanyId, @supplier, 'RON', 30, 7, 1, 0, 0, 1, @merged, 1), (@OtherCompanyId, @supplier, 'RON', 30, 7, 1, 0, 0, 1, @merged, 1);
            UPDATE purch.PurchaseSettings SET FreightItemVariantId = @merged WHERE CompanyId = @CompanyId;
            SELECT 1;
            """, new { Kept = items[0], Merged = items[1], keptIsStocked, supplier, merged, Database.CompanyId, Database.OtherCompanyId });
        try
        {
            await InTransaction(services => ActivatorUtilities.CreateInstance<Erp.Purchasing.Infrastructure.Events.MergeItemPurchasing>(services)
                .HandleAsync(new ArticolUnificat(items[0], items[1]) { MergedBy = 1 }, Ct));
            int? expected = keptIsStocked ? null : kept;
            Assert.Equal([expected, expected], await QueryList<int?>("SELECT DefaultItemVariantId FROM purch.SupplierTerms WHERE PartnerId = @supplier", new { supplier }));
            Assert.Equal(expected, await Query<int?>("SELECT FreightItemVariantId FROM purch.PurchaseSettings WHERE CompanyId = @CompanyId", new { Database.CompanyId }));
        }
        finally
        {
            await Query<int>("UPDATE purch.PurchaseSettings SET FreightItemVariantId = @freight WHERE CompanyId = @CompanyId; SELECT 1;", new { freight, Database.CompanyId });
        }
    }

    [Fact]
    [Trait("Criteriu", "02.01-N5.4")]
    public async Task Merging_suppliers_moves_the_catalog_except_the_codes_the_kept_supplier_already_has()
    {
        var kept = await NewSupplier();
        var merged = await NewSupplier();
        var (first, baseUom, _) = await NewVariant();
        var (second, _, _) = await NewVariant();
        var keptRow = await Send(Item(kept, first, baseUom, "AP-05"));
        var conflict = await Send(Item(merged, second, baseUom, "ap-05"));
        var moved = await Send(Item(merged, second, baseUom, "AP-10"));

        for (var i = 0; i < 2; i++)
        {
            await InTransaction(services => ActivatorUtilities.CreateInstance<Erp.Purchasing.Infrastructure.Events.MergePartnerPurchasing>(services)
                .HandleAsync(new PartenerUnificat(kept, merged) { CompanyId = Database.CompanyId, MergedBy = 1 }, Ct));
        }

        Assert.Equal(kept, await Query<int>("SELECT PartnerId FROM purch.SupplierItem WHERE Id = @Id", new { moved.Id }));
        Assert.Equal(merged, await Query<int>("SELECT PartnerId FROM purch.SupplierItem WHERE Id = @Id", new { conflict.Id }));
        Assert.Equal(kept, await Query<int>("SELECT PartnerId FROM purch.SupplierItem WHERE Id = @Id", new { keptRow.Id }));
    }

    /// <summary>Regula celui unit cu un tipar deja activ la pastrat ramane pe cel unit; altfel pastratul ar avea acelasi tipar activ de doua ori (R312).</summary>
    [Fact]
    [Trait("Criteriu", "02.01-N5.4")]
    public async Task Merging_suppliers_leaves_behind_the_rules_whose_pattern_the_kept_supplier_already_has()
    {
        var (kept, merged) = (await NewSupplier(), await NewSupplier());
        var ((first, _, _), (second, _, _)) = (await NewVariant(), await NewVariant());
        async Task<int> Rule(int partner, string pattern, int variant, bool isActive = true) =>
            (await Send(new SaveMatchRule(null, partner, pattern, variant, 100, null, null, isActive, null))).Id;
        var keptRule = await Rule(kept, "Chirie*", first);
        var (conflict, inactive, moved) = (await Rule(merged, "CHIRIE*", second), await Rule(merged, "Chirie*", second, false), await Rule(merged, "Salubritate*", second));

        await InTransaction(services => ActivatorUtilities.CreateInstance<Erp.Purchasing.Infrastructure.Events.MergePartnerPurchasing>(services)
            .HandleAsync(new PartenerUnificat(kept, merged) { CompanyId = Database.CompanyId, MergedBy = 1 }, Ct));

        Assert.Equal([(keptRule, kept, true), (conflict, merged, true), (inactive, kept, false), (moved, kept, true)], await QueryList<(int, int, bool)>(
            "SELECT Id, PartnerId, IsActive FROM purch.SupplierItemMatchRule WHERE PartnerId IN (@kept, @merged) ORDER BY Id", new { kept, merged }));
    }

    /// <summary>
    /// Migrarea 313 lasa activa, dintre regulile vechi cu acelasi tipar, pe cea care se aplica: articolul ei activ, apoi prioritatea, apoi prima scrisa. Celelalte tipare si
    /// regulile inactive raman neatinse, iar indexul unic intra.
    /// </summary>
    [Fact]
    public async Task The_migration_keeps_active_the_duplicate_rule_that_applies_today()
    {
        var (supplier, other) = (await NewSupplier(), await NewSupplier());
        var ((closed, _, _), (open, _, _)) = (await NewVariant(), await NewVariant());
        await Query<int>("""
            UPDATE i SET IsActive = 0 FROM core.Item AS i JOIN core.ItemVariant AS v ON v.ItemId = i.Id WHERE v.Id = @closed;
            DROP INDEX UX_SupplierItemMatchRule_Pattern ON purch.SupplierItemMatchRule;
            INSERT INTO purch.SupplierItemMatchRule (CompanyId, PartnerId, Pattern, PatternSearch, ItemVariantId, Priority, IsActive, CreatedBy)
            VALUES (@C, @supplier, N'1', N'chirie*', @closed, 1, 1, 1), (@C, @supplier, N'2', N'chirie*', @open, 100, 1, 1), (@C, @supplier, N'3', N'chirie*', @open, 50, 1, 1),
                   (@C, @supplier, N'4', N'chirie*', @open, 50, 1, 1), (@C, @supplier, N'5', N'chirie*', @open, 10, 0, 1), (@C, @supplier, N'6', N'paza*', @closed, 100, 1, 1),
                   (@C, @other, N'7', N'chirie*', @open, 100, 1, 1);
            SELECT 1;
            """, new { C = Database.CompanyId, supplier, other, closed, open });

        var script = await File.ReadAllTextAsync(Path.Combine(TestPaths.RepositoryRoot(), "src", "Modules", "Purchasing", "Erp.Purchasing.Infrastructure", "Database", "Migrations",
            "2026.12.313_SupplierTerms_DefaultItem_EInvoiceInboxLine_CostCenter.sql"), Ct);
        var batches = script.Split("\nGO", StringSplitOptions.TrimEntries).Where(b => b.Contains("purch.SupplierItemMatchRule", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, batches.Count);
        foreach (var batch in batches)
        {
            await Query<int>(batch + "\nSELECT 1;");
        }

        Assert.Equal(["3", "6", "7"], await QueryList<string>("SELECT Pattern FROM purch.SupplierItemMatchRule WHERE PartnerId IN (@supplier, @other) AND IsActive = 1 ORDER BY Pattern",
            new { supplier, other }));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM sys.indexes WHERE name = N'UX_SupplierItemMatchRule_Pattern' AND is_unique = 1"));
    }

    /// <summary>R151 (SQL-16c): unificarea cauta prin filtrul pe firme, deci randurile celorlalte firme trec si ele.</summary>
    [Fact]
    [Trait("Criteriu", "02.01-N5.4")]
    [Trait("Criteriu", "R151")]
    public async Task Merging_suppliers_and_items_moves_the_open_rows_of_every_company()
    {
        var (kept, merged) = (await NewSupplier(), await NewSupplier());
        var ((keptVariant, _, _), (mergedVariant, _, _)) = (await NewVariant(), await NewVariant());
        foreach (var company in new[] { Database.CompanyId, Database.OtherCompanyId })
        {
            await Query<int>("""
                INSERT INTO purch.CostSplitTemplate (CompanyId, Code, Name, PartnerId, CreatedBy) VALUES (@C, @Code, @Code, @M, 1);
                INSERT INTO purch.ImportShipment (CompanyId, Number, PartnerId, Status, CreatedBy) VALUES (@C, @Code, @M, 1, 1), (@C, @Code + N'F', @M, 6, 1);
                INSERT INTO purch.SupplierItemMatchRule (CompanyId, PartnerId, Pattern, PatternSearch, ItemVariantId, CreatedBy) VALUES (@C, @M, N'apa*', N'apa*', @V, 1);
                SELECT 1;
                """, new { C = company, Code = Unique("R"), M = merged, V = mergedVariant });
        }

        await InTransaction(services => ActivatorUtilities.CreateInstance<Erp.Purchasing.Infrastructure.Events.MergePartnerPurchasing>(services)
            .HandleAsync(new PartenerUnificat(kept, merged) { CompanyId = Database.CompanyId, MergedBy = 1 }, Ct));
        var (keptItem, mergedItem) = (await Query<int>("SELECT ItemId FROM core.ItemVariant WHERE Id = @Id", new { Id = keptVariant }),
            await Query<int>("SELECT ItemId FROM core.ItemVariant WHERE Id = @Id", new { Id = mergedVariant }));
        await InTransaction(services => ActivatorUtilities.CreateInstance<Erp.Purchasing.Infrastructure.Events.MergeItemPurchasing>(services)
            .HandleAsync(new ArticolUnificat(keptItem, mergedItem) { MergedBy = 1 }, Ct));

        foreach (var company in new[] { Database.CompanyId, Database.OtherCompanyId })
        {
            Assert.Equal(kept, await Query<int>("SELECT PartnerId FROM purch.CostSplitTemplate WHERE CompanyId = @C AND PartnerId IN (@K, @M)", new { C = company, K = kept, M = merged }));
            Assert.Equal([(kept, (byte)1), (merged, (byte)6)], await QueryList<(int, byte)>(
                "SELECT PartnerId, Status FROM purch.ImportShipment WHERE CompanyId = @C AND PartnerId IN (@K, @M) ORDER BY Status", new { C = company, K = kept, M = merged }));
            Assert.Equal((kept, keptVariant), await Query<(int, int)>("SELECT PartnerId, ItemVariantId FROM purch.SupplierItemMatchRule WHERE CompanyId = @C AND PartnerId IN (@K, @M)",
                new { C = company, K = kept, M = merged }));
        }
    }

    [Fact]
    [Trait("Criteriu", "02.01-N5.4")]
    [Trait("Criteriu", "R204")]
    public async Task Merging_suppliers_moves_the_company_block_of_the_merged_one_onto_the_unblocked_kept_one()
    {
        // R204: unde amandoi au conditii, pastratul neblocat devine blocat cu motivul celui unit; pastratul deja blocat isi pastreaza motivul.
        var (kept, merged, second) = (await NewSupplier(), await NewSupplier(), await NewSupplier());
        Task<(bool Blocked, string? Reason)> Block(int partner) =>
            Query<(bool, string?)>("SELECT IsBlocked, BlockReason FROM purch.SupplierTerms WHERE CompanyId = @C AND PartnerId = @P", new { C = Database.CompanyId, P = partner });
        Task Merge(int removed) => InTransaction(services => ActivatorUtilities.CreateInstance<Erp.Purchasing.Infrastructure.Events.MergePartnerPurchasing>(services)
            .HandleAsync(new PartenerUnificat(kept, removed) { CompanyId = Database.CompanyId, MergedBy = 1 }, Ct));
        foreach (var partner in new[] { kept, merged, second })
        {
            await Query<int>("""
                INSERT INTO purch.SupplierTerms (CompanyId, PartnerId, CurrencyCode, LeadTimeDays, OrderEmail, ConfirmationRequired, CreatedBy)
                VALUES (@C, @P, 'RON', 0, NULL, 0, 1);
                SELECT 1;
                """, new { C = Database.CompanyId, P = partner });
        }

        await Query<int>("UPDATE purch.SupplierTerms SET IsBlocked = 1, BlockReason = N'Calitate slabă' WHERE PartnerId = @P; SELECT 1;", new { P = merged });
        await Query<int>("UPDATE purch.SupplierTerms SET IsBlocked = 1, BlockReason = N'Alt motiv' WHERE PartnerId = @P; SELECT 1;", new { P = second });
        Assert.Equal((false, (string?)null), await Block(kept));

        await Merge(merged);
        await Merge(merged);
        Assert.Equal((true, "Calitate slabă"), await Block(kept));
        Assert.Equal((true, "Calitate slabă"), await Block(merged));

        await Merge(second);
        Assert.Equal((true, "Calitate slabă"), await Block(kept));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A1-A9")]
    public async Task The_same_active_supplier_code_in_the_same_uom_is_refused_until_the_first_row_is_deactivated()
    {
        var supplier = await NewSupplier();
        var (first, baseUom, boxUom) = await NewVariant();
        var (second, _, _) = await NewVariant();

        var firstRow = await Send(Item(supplier, first, baseUom, "AP 05"));
        // Codul se compara fara spatii si fara diferenta de majuscule; alta variant cu acelasi cod in acelasi UM e refuzata (53001).
        var duplicate = Item(supplier, second, baseUom, "ap05");
        Assert.Equal("PURCH_SUPPLIER_ITEM_DUPLICATE", (await Refused(() => Send(duplicate))).Code);
        // In alt UM, codul e acceptat.
        var other = await Send(Item(supplier, second, boxUom, "ap05"));
        Assert.True(other.Id > firstRow.Id);

        await Send(new SetSupplierItemActive(firstRow.Id, false));
        var accepted = await Send(Item(supplier, second, baseUom, "AP05"));
        Assert.True(accepted.Id > other.Id);
        // Reactivarea primului rand ar crea din nou dubla.
        Assert.Equal("PURCH_SUPPLIER_ITEM_DUPLICATE", (await Refused(() => Send(new SetSupplierItemActive(firstRow.Id, true)))).Code);
    }

    /// <summary>
    /// Rândul învățat numai pentru o firmă stă lângă cel general cu același cod și UM, la salvare și la reactivare, din oricare parte. Rândul firmei scris de om nu, iar două rânduri cu
    /// aceeași valabilitate nici atât.
    /// </summary>
    [Theory]
    [Trait("Criteriu", "02.04-A1-A9")]
    [InlineData(3, true)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    public async Task A_row_learned_for_one_company_stands_beside_the_general_one(byte source, bool isAccepted)
    {
        var supplier = await NewSupplier();
        var (general, uom, _) = await NewVariant();
        var (own, _, _) = await NewVariant();
        async Task Check(Func<Task> action)
        {
            if (isAccepted)
            {
                await action();
                return;
            }

            Assert.Equal("PURCH_SUPPLIER_ITEM_DUPLICATE", (await Refused(action)).Code);
        }

        var (forAll, forCompany) = (Item(supplier, general, uom, "AP-07", allCompanies: true), Item(supplier, own, uom, "ap -07") with { Source = source });
        async Task SetOwn(bool active, int? id = null) =>
            await Query<int>("UPDATE purch.SupplierItem SET IsActive = @active WHERE PartnerId = @supplier AND CompanyId IS NOT NULL AND (@id IS NULL OR Id = @id); SELECT 1;",
                new { supplier, active, id });
        // Rândul general lângă cel al firmei: scris, apoi pornit la loc.
        var ownRow = (await Send(forCompany)).Id;
        await Check(() => Send(forAll));
        await SetOwn(false);
        var generalRow = isAccepted ? await Query<int>("SELECT Id FROM purch.SupplierItem WHERE PartnerId = @supplier AND CompanyId IS NULL", new { supplier }) : (await Send(forAll)).Id;
        await Send(new SetSupplierItemActive(generalRow, false));
        await SetOwn(true);
        await Check(() => Send(new SetSupplierItemActive(generalRow, true)));
        // Rândul firmei lângă cel general, la fel.
        await SetOwn(false);
        await Send(new SetSupplierItemActive(generalRow, true));
        await Check(() => Send(new SetSupplierItemActive(ownRow, true)));
        await SetOwn(false);
        await Check(() => Send(forCompany with { ItemVariantId = general }));

        // Aceeași valabilitate: refuzat și la rândul învățat.
        await SetOwn(false);
        await Send(new SetSupplierItemActive(generalRow, false));
        await SetOwn(true, ownRow);
        Assert.Equal("PURCH_SUPPLIER_ITEM_DUPLICATE", (await Refused(() => Send(forCompany with { ItemVariantId = general }))).Code);
    }

    [Fact]
    public async Task A_catalog_row_checks_the_supplier_role_the_variant_the_uom_set_and_one_preferred_supplier_per_variant()
    {
        var supplier = await NewSupplier();
        var (variant, baseUom, _) = await NewVariant();
        var (foreignVariant, _, _) = await NewVariant();
        var foreignUom = await Query<int>("""
            SELECT TOP (1) u.Id FROM core.UnitOfMeasure AS u
            WHERE u.IsActive = 1 AND NOT EXISTS (SELECT 1 FROM core.v_ItemUom AS i JOIN core.ItemVariant AS v ON v.ItemId = i.ItemId WHERE v.Id = @variant AND i.UomId = u.Id)
            """, new { variant });

        Assert.Equal("PURCH_PARTNER_NOT_SUPPLIER", (await Refused(() => Send(Item(Database.CustomerId, variant, baseUom)))).Code);
        Assert.Equal("PURCH_UOM_NOT_IN_ITEM_SET", (await Refused(() => Send(Item(supplier, variant, foreignUom)))).Code);
        Assert.Equal("PURCH_INVALID_REFERENCE", (await Refused(() => Send(Item(supplier, int.MaxValue, baseUom)))).Code);
        Assert.Equal(CoreErrorCodes.Validation, (await Refused(() => Send(Item(supplier, variant, baseUom, code: null, name: null)))).Code);

        await Send(Item(supplier, variant, baseUom, "A1", preferred: true));
        var anotherSupplier = await NewSupplier();
        Assert.Equal("PURCH_PREFERRED_SUPPLIER_DUPLICATE", (await Refused(() => Send(Item(anotherSupplier, variant, baseUom, "B1", preferred: true)))).Code);
        await Send(Item(anotherSupplier, variant, baseUom, "B1"));
        // Pe alta firma, un rand valabil doar in prima nu se vede; unul pentru toate firmele se vede.
        await Send(Item(anotherSupplier, foreignVariant, baseUom, "C1", allCompanies: true));
        Assert.Empty(await Send(new GetSupplierItems(PartnerId: anotherSupplier, ItemVariantId: variant), companyId: Database.OtherCompanyId));
        Assert.Single(await Send(new GetSupplierItems(PartnerId: anotherSupplier, ItemVariantId: foreignVariant), companyId: Database.OtherCompanyId));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A1-A8")]
    public async Task A_confirmed_match_is_learned_and_the_same_line_is_then_matched_for_sure_by_code_or_by_name()
    {
        var supplier = await NewSupplier();
        var (variant, baseUom, _) = await NewVariant();
        var withCode = new IncomingLine("ZH-77", null, null, "Zahăr cristal 1 kg", "H87", 10m, 4.5m, null);
        var nameOnly = new IncomingLine(null, null, null, "Chiria  lunii  IULIE", null, 1m, 1000m, null);

        await InTransaction(async services =>
        {
            var catalog = services.GetRequiredService<ISupplierCatalog>();
            var before = await catalog.MatchAsync(Database.CompanyId, supplier, [withCode, nameOnly], Ct);
            Assert.All(before, r => Assert.Equal(MatchConfidence.None, r.Confidence));

            await catalog.RememberAsync(Database.CompanyId, supplier, [withCode], new MatchMemory(variant, baseUom), Ct);
            await catalog.RememberAsync(Database.CompanyId, supplier, [withCode, nameOnly], new MatchMemory(variant, baseUom), Ct);   // idempotent

            var after = await catalog.MatchAsync(Database.CompanyId, supplier, [withCode, nameOnly], Ct);
            Assert.Equal((variant, MatchStep.SupplierCodeAndUom, MatchConfidence.Certain), (after[0].ItemVariantId, after[0].Step, after[0].Confidence));
            Assert.Equal((variant, MatchStep.CatalogName, MatchConfidence.Certain), (after[1].ItemVariantId, after[1].Step, after[1].Confidence));
        });

        var rows = await QueryList<(string? SupplierCode, byte Source, int? CompanyId)>(
            "SELECT SupplierCode, Source, CompanyId FROM purch.SupplierItem WHERE PartnerId = @supplier ORDER BY Id", new { supplier });
        Assert.Equal([("ZH-77", (byte)3, (int?)null), (null, (byte)3, null)], rows);

        // Acelasi cod, in acelasi UM, scris de om la alta varianta: invatarea e refuzata, omul trebuie sa dezactiveze intai randul lui.
        var (other, otherBase, _) = await NewVariant();
        await Query<int>("UPDATE purch.SupplierItem SET Source = 1 WHERE PartnerId = @supplier; SELECT 1;", new { supplier });
        var conflict = await Assert.ThrowsAsync<SqlException>(() => InTransaction(services =>
            services.GetRequiredService<ISupplierCatalog>().RememberAsync(Database.CompanyId, supplier, [withCode], new MatchMemory(other, otherBase), Ct)));
        Assert.Equal(53001, conflict.Number);

        // Fara tranzactia apelantului, invatarea e refuzata: randul s-ar salva fara evenimentul din outbox (SP-03).
        var outside = await Assert.ThrowsAsync<SqlException>(() => Query<int>("""
            DECLARE @Lines purch.SupplierItemLearnList;
            INSERT INTO @Lines (LineNumber, SellerCode, SupplierUomCode) VALUES (1, N'ZH-78', N'H87');
            EXEC purch.usp_SupplierItem_Learn @CompanyId = @company, @PartnerId = @supplier, @ItemVariantId = @variant, @UomId = @uom, @Lines = @Lines, @ActorId = 1;
            SELECT 0;
            """, new { company = Database.CompanyId, supplier, variant, uom = baseUom }));
        Assert.Equal(53016, outside.Number);

        // O linie fara cod si fara denumire opreste toata invatarea, cu liniile bune cu tot.
        var before = await Query<int>("SELECT COUNT(*) FROM purch.SupplierItem WHERE PartnerId = @supplier;", new { supplier });
        var unnamed = await Assert.ThrowsAsync<SqlException>(() => InTransaction(services =>
            services.GetRequiredService<ISupplierCatalog>().RememberAsync(Database.CompanyId, supplier,
                [new IncomingLine("ZH-79", null, null, "Zahăr brun", "H87", 1m, 5m, null), new IncomingLine(" ", null, null, "  ", "H87", 1m, 5m, null)], new MatchMemory(variant, baseUom), Ct)));
        Assert.Equal(53016, unnamed.Number);
        Assert.Equal(before, await Query<int>("SELECT COUNT(*) FROM purch.SupplierItem WHERE PartnerId = @supplier;", new { supplier }));
    }

    [Fact]
    public async Task Matching_uses_the_buyer_code_the_barcode_the_supplier_uom_map_and_the_name_rules()
    {
        var supplier = await NewSupplier();
        var (variant, baseUom, boxUom) = await NewVariant();
        var (rentVariant, _, _) = await NewVariant();
        var barcode = Unique("59").PadRight(13, '0');
        await Query<int>("""
            INSERT INTO core.ItemBarcode (ItemId, Barcode, BarcodeType, VariantId, CreatedBy) SELECT ItemId, @barcode, 1, Id, 1 FROM core.ItemVariant WHERE Id = @variant;
            SELECT 1;
            """, new { barcode, variant });
        var variantCode = await Query<string>("SELECT Code FROM core.ItemVariant WHERE Id = @variant", new { variant });

        await Send(new SaveUomMap(null, supplier, "CRT", null, boxUom, null));
        Assert.Equal("PURCH_INVALID_DATA", (await Refused(() => Send(new SaveUomMap(null, supplier, "crt", null, boxUom, null)))).Code);
        await Send(Item(supplier, variant, boxUom, "CT-1", "Cutie"));
        await Send(new SaveMatchRule(null, supplier, "Chirie * contract 12/2024*", rentVariant, 10, null, null, true, null));
        Assert.Equal(CoreErrorCodes.Validation, (await Refused(() => Send(new SaveMatchRule(null, supplier, "  ***  ", rentVariant, 10, null, null, true, null)))).Code);
        // Procedura refuza si singura un tipar fara text fix (53007), chiar fara validatorul aplicatiei.
        var ruleError = await Assert.ThrowsAsync<SqlException>(() => Query<int>("""
            EXEC purch.usp_SupplierItemMatchRule_Save @CompanyId = @company, @PartnerId = @supplier, @Pattern = N'**', @PatternSearch = N'**', @ItemVariantId = @rentVariant,
                @Priority = 1, @IsActive = 1, @ActorId = 1;
            """, new { company = Database.CompanyId, supplier, rentVariant }));
        Assert.Equal(53007, ruleError.Number);

        var results = await Send(new MatchSupplierLines(supplier,
        [
            new IncomingLine(null, variantCode.ToLowerInvariant(), null, "x", null, 1m, null, null),
            new IncomingLine(null, null, barcode, "x", null, 1m, null, null),
            new IncomingLine("CT-1", null, null, "x", "CRT", 1m, null, null),
            new IncomingLine(null, null, null, "CHIRIE depozit contract 12/2024 anexa", null, 1m, null, null),
        ]));

        Assert.Equal([(variant, MatchStep.BuyerCode), (variant, MatchStep.Gtin), (variant, MatchStep.SupplierCodeAndUom), (rentVariant, MatchStep.NameRule)],
            results.Select(r => (r.ItemVariantId!.Value, r.Step!.Value)));
        Assert.Equal(boxUom, results[2].UomId);
        Assert.Equal("CRT", Assert.Single(await Send(new GetUomMaps(supplier))).SupplierUomCode);
        Assert.NotEqual(baseUom, results[2].UomId);
    }

    [Fact]
    public async Task Supplier_terms_default_without_writing_then_save_with_the_block_right_and_optimistic_concurrency()
    {
        var supplier = await NewSupplier();
        var defaults = await Send(new GetSupplierTerms(supplier));
        Assert.Equal(("RON", (short)30, (short)7, false), (defaults.CurrencyCode, defaults.PaymentTermDays, defaults.LeadTimeDays, defaults.IsBlocked));
        Assert.Null(defaults.RowVersion);
        Assert.Null(defaults.RequiresOrder);
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM purch.SupplierTerms WHERE PartnerId = @supplier", new { supplier }));

        static SaveSupplierTerms Save(int partner, byte[]? version, Func<SaveSupplierTerms, SaveSupplierTerms>? change = null)
        {
            var terms = new SaveSupplierTerms(partner, "RON", 45, null, 10, 500m, null, null, null, null, null, null, null, null, null, 1, "comenzi@test.ro",
                RequiresOrderPolicy.Block, 2m, null, false, null, true, 4, null, version);
            return change is null ? terms : change(terms);
        }

        var first = await Send(Save(supplier, null));
        var saved = await Send(new GetSupplierTerms(supplier));
        Assert.Equal((45, 10, RequiresOrderPolicy.Block, true, (byte?)4), ((int)saved.PaymentTermDays, (int)saved.LeadTimeDays, saved.RequiresOrder, saved.IsCritical, saved.Rating));
        Assert.Equal(first.RowVersion, saved.RowVersion);

        // A doua salvare "ca nou" si o versiune veche sunt refuzate.
        Assert.Equal("PURCH_CONCURRENCY_CONFLICT", (await Refused(() => Send(Save(supplier, null)))).Code);
        var updated = await Send(Save(supplier, first.RowVersion, t => t with { PaymentTermDays = 60 }));
        Assert.Equal("PURCH_CONCURRENCY_CONFLICT", (await Refused(() => Send(Save(supplier, first.RowVersion)))).Code);

        // Furnizorul fara rol, moneda inexistenta si blocarea fara motiv.
        Assert.Equal("PURCH_PARTNER_NOT_SUPPLIER", (await Refused(() => Send(Save(Database.CustomerId, null)))).Code);
        var freshSupplier = await NewSupplier();
        Assert.Equal("PURCH_INVALID_REFERENCE", (await Refused(() => Send(Save(freshSupplier, null, t => t with { CurrencyCode = "ZZZ" })))).Code);
        Assert.Equal(CoreErrorCodes.Validation, (await Refused(() => Send(Save(supplier, updated.RowVersion, t => t with { IsBlocked = true })))).Code);

        // Blocarea cere dreptul Purch.Supplier.Block; modificarea restului ramane permisa fara el.
        Permissions.Remove(PurchasingPermissions.SupplierBlock);
        Assert.Equal("CORE_FORBIDDEN", (await Refused(() => Send(Save(supplier, updated.RowVersion, t => t with { IsBlocked = true, BlockReason = "Calitate slabă" })))).Code);
        var edited = await Send(Save(supplier, updated.RowVersion, t => t with { Notes = "Livrează marțea" }));
        Permissions.Add(PurchasingPermissions.SupplierBlock);
        await Send(Save(supplier, edited.RowVersion, t => t with { IsBlocked = true, BlockReason = "Calitate slabă" }));

        Assert.Contains(supplier, (await Send(new GetSupplierTermsList(OnlyBlocked: true))).Select(t => t.PartnerId));
        await InTransaction(async services =>
        {
            var terms = await services.GetRequiredService<ISupplierCatalog>().GetTermsAsync(Database.CompanyId, supplier, Ct);
            Assert.Equal((true, (short)45), (terms.IsBlocked, terms.PaymentTermDays));
            // Alta firma nu vede conditiile: primeste valorile implicite.
            var other = await services.GetRequiredService<ISupplierCatalog>().GetTermsAsync(Database.OtherCompanyId, supplier, Ct);
            Assert.Equal((false, (short)30), (other.IsBlocked, other.PaymentTermDays));
        });

        // Procedura refuza si singura un rating in afara intervalului sau o blocare fara motiv (CHECK).
        var error = await Assert.ThrowsAsync<SqlException>(() => Query<int>("UPDATE purch.SupplierTerms SET Rating = 9 WHERE PartnerId = @supplier; SELECT 1", new { supplier }));
        Assert.Contains("CK_SupplierTerms_Rating", error.Message);
    }

    [Fact]
    public async Task Catalog_and_block_changes_are_published_and_a_partner_that_stops_being_a_supplier_loses_its_active_rows()
    {
        var supplier = await NewSupplier();
        var (variant, baseUom, _) = await NewVariant();
        var row = await Send(Item(supplier, variant, baseUom, "EV-1"));
        await Send(new SetSupplierItemActive(row.Id, false));
        await Send(new SetSupplierItemActive(row.Id, true));

        var catalogEvents = await QueryList<string>(
            "SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%CatalogFurnizorModificat' AND Payload LIKE @like ORDER BY Id", new { like = $"%\"partnerId\":{supplier},%" });
        Assert.Equal(3, catalogEvents.Count);
        Assert.Contains("\"isActive\":false", catalogEvents[1]);

        var terms = await Send(new GetSupplierTerms(supplier));
        var first = await Send(new SaveSupplierTerms(supplier, "RON", 30, null, 7, null, null, null, null, null, null, null, null, null, null, 1, null, null, null,
            null, false, null, false, null, null, null));
        await Send(new SaveSupplierTerms(supplier, "RON", 30, null, 7, null, null, null, null, null, null, null, null, null, null, 1, null, null, null, null,
            true, "Litigiu", false, null, null, first.RowVersion));
        var blocked = await QueryList<string>(
            "SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%FurnizorBlocat' AND Payload LIKE @like", new { like = $"%\"partnerId\":{supplier},%" });
        Assert.Single(blocked);   // doar schimbarea de stare publica; prima salvare, fara blocare, nu
        Assert.Contains("Litigiu", blocked[0]);
        Assert.Null(terms.RowVersion);

        // Consumatorul PartenerModificat: furnizorul activ ramane neatins; dupa pierderea rolului, randurile active se dezactiveaza (idempotent).
        await InTransaction(async services =>
            Assert.Equal(0, await services.GetRequiredService<ISupplierCatalogStore>().DeactivateForPartnerAsync(supplier, 1, Ct)));
        await Query<int>("UPDATE core.Partner SET IsCustomer = 1, IsSupplier = 0 WHERE Id = @supplier; SELECT 1", new { supplier });
        await InTransaction(async services =>
            Assert.Equal(1, await services.GetRequiredService<ISupplierCatalogStore>().DeactivateForPartnerAsync(supplier, 1, Ct)));
        await InTransaction(async services =>
            Assert.Equal(0, await services.GetRequiredService<ISupplierCatalogStore>().DeactivateForPartnerAsync(supplier, 1, Ct)));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM purch.SupplierItem WHERE PartnerId = @supplier AND IsActive = 1", new { supplier }));
    }

    [Fact]
    public async Task Catalog_commands_need_their_permissions()
    {
        var supplier = await NewSupplier();
        var (variant, baseUom, _) = await NewVariant();

        Permissions.Remove(PurchasingPermissions.SupplierItemManage);
        Assert.Equal("CORE_FORBIDDEN", (await Refused(() => Send(Item(supplier, variant, baseUom)))).Code);
        Assert.Equal("CORE_FORBIDDEN", (await Refused(() => Send(new SaveUomMap(null, supplier, "CRT", null, baseUom, null)))).Code);
        Permissions.Remove(PurchasingPermissions.SupplierTermsView);
        Assert.Equal("CORE_FORBIDDEN", (await Refused(() => Send(new GetSupplierItems(PartnerId: supplier)))).Code);
        Permissions.Add(PurchasingPermissions.SupplierItemManage);
        Permissions.Add(PurchasingPermissions.SupplierTermsView);
    }
}
