using System.Text.Json;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.Disposals;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Domain;
using Erp.Inventory.Application;
using Erp.Inventory.Application.Documents;
using Erp.Inventory.Contracts;
using Erp.Inventory.Infrastructure.Events;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Materialele recuperate la casare (02.15 M5 3.3; pasul M5.2, M5-A4): validarea casarii creeaza si valideaza in Stocuri intrarea NIR-REC (documentul RC,
/// miscarea RECOVERY_IN la pretul de valorificare) cu nota „3xx = 7588”; stornarea casarii o storneaza, dar e refuzata cat timp materialele au iesit din
/// gestiune (INV_RECOVERY_ALREADY_ISSUED). Intrarea nu se storneaza direct din Stocuri. Procesul-verbal 14-2-3/aA se tipareste.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class DisposalRecoveryIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static DateOnly Today => BusinessDay.Today(TimeProvider.System);

    /// <summary>Stocurile, pentru validarea ciornei RC de catre gestionar (decizia D2).</summary>
    protected override System.Reflection.Assembly[] ModuleAssemblies => [InventoryApplication.Assembly];

    private void Allow()
    {
        License.Modules.Add("Inventory");
        Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate, FixedAssetsPermissions.AssetView,
            FixedAssetsPermissions.AssetViewValues, FixedAssetsPermissions.CommissioningManage, FixedAssetsPermissions.DisposalCreate,
            FixedAssetsPermissions.DisposalApprove, FixedAssetsPermissions.DisposalValidate, FixedAssetsPermissions.DisposalReverse]);
    }

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Admin() => Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });

    /// <summary>Un bun din grupa AUTO, cu centrul de cost CC-REC (contrapartida 7588 il preia), intrat si pus in functiune cu o luna inainte de azi.</summary>
    private async Task<long> Asset(string name, decimal value)
    {
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'AUTO'", new { Database.CompanyId });
        var start = Today.AddMonths(-1);
        var location = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CJ-REC')
                INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'CJ-REC', N'Atelier Cluj', 1, 1);
            SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CJ-REC';
            """, new { Database.CompanyId });
        var costCenter = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'CC-REC')
                INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, CreatedBy) VALUES (@CompanyId, 'COST_CENTER', N'CC-REC', N'Atelier recuperări', 1);
            SELECT Id FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'CC-REC';
            """, new { Database.CompanyId });
        var line = new AssetIntakeLineInput(name, group, null, value, 1, LocationId: location, ResponsibleEmployeeId: await Admin(), CostCenterId: costCenter);
        var saved = await Send(new SaveAssetIntake(null, await Transaction("MFI-APT"), start, null, null, "Aport", null, null, false, null, [line], null));
        var intake = await Send(new GetAssetIntake((await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion))).Id));
        var draft = await Send(new GenerateAssetCommissioning(await Transaction("PIF-MFI"),
            [.. intake.Lines.Select(l => new GenerationPick(FixedAssetDocumentTypes.AssetIntake, intake.Id, l.Id, 1m, null, null))],
            start, "Recepție", [new CommissioningMemberInput(await Admin(), true, "Președinte")], null));
        await Send(new ValidateAssetCommissioning(draft.Id, draft.RowVersion));
        return intake.Lines.Single().AssetId;
    }

    /// <summary>Gestiunea DEP-REC (depozit, fara locatie) si articolul stocabil FIER-VECHI (kg sau UM de baza a primului set).</summary>
    private Task<(int Warehouse, int Variant)> Stock() => Query<(int, int)>("""
        IF NOT EXISTS (SELECT 1 FROM inv.Warehouse WHERE CompanyId = @CompanyId AND Code = N'DEP-REC')
        BEGIN
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, CreatedBy) VALUES (@CompanyId, 'WAREHOUSE', N'DEP-REC', N'Depozit recuperări', 1);
            INSERT INTO inv.Warehouse (CompanyId, Code, Name, Kind, DimensionValueId, CreatedBy) VALUES (@CompanyId, N'DEP-REC', N'Depozit recuperări', 1, SCOPE_IDENTITY(), 1);
        END;
        IF NOT EXISTS (SELECT 1 FROM core.ItemVariant WHERE Code = N'FIER-VECHI')
        BEGIN
            DECLARE @Set int, @Uom int, @Vat int = (SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] = 21 ORDER BY Id);
            SELECT TOP (1) @Set = l.UomSetId, @Uom = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
            INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
            VALUES (N'FIER-VECHI', N'Fier vechi', 1, @Set, @Uom, @Vat, 1, 1);
            DECLARE @Item int = SCOPE_IDENTITY();
            INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@Item, @Uom, 1);
            INSERT INTO core.ItemVariant (ItemId, Code, Name, CreatedBy) VALUES (@Item, N'FIER-VECHI', N'Fier vechi', 1);
        END;
        SELECT (SELECT Id FROM inv.Warehouse WHERE CompanyId = @CompanyId AND Code = N'DEP-REC'), (SELECT Id FROM core.ItemVariant WHERE Code = N'FIER-VECHI');
        """, new { Database.CompanyId });

    private Task<decimal> OnHand(int warehouse, int variant) => Query<decimal>(
        "SELECT ISNULL(SUM(QtyOnHand), 0) FROM inv.Stock WHERE WarehouseId = @W AND ItemVariantId = @V", new { W = warehouse, V = variant });

    /// <summary>Conteaza evenimentele MiscareStocValidata ale documentului RC si intoarce nota lui (cont, debit, credit).</summary>
    private async Task<IReadOnlyList<(string Account, decimal Debit, decimal Credit)>> Entries(int stockDocumentId)
    {
        var payloads = await QueryList<string>("""
            SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%.MiscareStocValidata' AND Payload LIKE N'%"documentType":"RC"%' AND Payload LIKE @Id ORDER BY Id
            """, new { Id = $"%\"documentId\":{stockDocumentId},%" });
        Assert.NotEmpty(payloads);
        foreach (var payload in payloads)
        {
            await InTransaction(sp => ActivatorUtilities.CreateInstance<PostStockEvents>(sp)
                .HandleAsync(JsonSerializer.Deserialize<MiscareStocValidata>(payload, Json)!, Ct));
        }

        // Daca nota a ajuns in coada „De contat”, motivul apare in mesajul testului.
        var queued = await QueryList<string>("""
            SELECT CONCAT(Reason, N': ', Details) FROM fin.PostingQueue WHERE SourceDocumentId = @Id AND SourceDocumentType = 'Inventory.RC'
            """, new { Id = stockDocumentId });
        Assert.True(queued.Count == 0, string.Join(" | ", queued));

        return await QueryList<(string Account, decimal Debit, decimal Credit)>("""
            SELECT g.Code, SUM(l.DebitRon), SUM(l.CreditRon)
            FROM fin.JournalLine AS l
            JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
            JOIN fin.GlAccount AS g ON g.Id = l.AccountId
            WHERE e.SourceDocumentType = N'Inventory.RC' AND e.SourceDocumentId = @Id
            GROUP BY g.Code ORDER BY g.Code
            """, new { Id = stockDocumentId });
    }

    /// <summary>Casarea aprobata si validata la data data, cu fierul recuperat in gestiunea DEP-REC; intoarce documentul validat.</summary>
    private async Task<AssetDisposalDto> Scrap(long asset, DateOnly date, int warehouse, int variant, decimal qty)
    {
        var saved = await Send(new CreateAssetDisposal(await Transaction("IMF-CAS"), date, null, null, "Uzură fizică avansată", [new AssetDisposalLineInput(asset)],
            [new DisposalMemberInput(await Admin(), true, "Președinte")], warehouse, [new AssetDisposalRecoveryInput(variant, qty, 0.5m)]));
        var draft = await Send(new GetAssetDisposal(saved.Id));
        await Send(new ApproveAssetDisposal(draft.Id, true, draft.RowVersion));
        draft = await Send(new GetAssetDisposal(draft.Id));
        await Send(new ValidateAssetDisposal(draft.Id, draft.RowVersion));
        return await Send(new GetAssetDisposal(draft.Id));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M5-A4")]
    public async Task A_backdated_scrap_leaves_the_recovery_intake_pending_until_the_storekeeper_validates_it_at_the_scrap_date()
    {
        Allow();
        var (warehouse, variant) = await Stock();
        var before = await OnHand(warehouse, variant);
        // Decizia D2: casarea datata cu 10 zile in urma, peste limita de 5 zile, de un utilizator fara dreptul Inv.Movement.Backdate.
        var date = Today.AddDays(-10);
        var posted = await Scrap(await Asset("Stivuitor electric (casare antedatată)", 48_000m), date, warehouse, variant, 300m);
        Assert.Equal((byte)3, posted.Status);
        Assert.Null(posted.RecoveryStockNumber);
        var document = posted.RecoveryStockDocumentId!.Value;
        Assert.Equal(("RC", (byte)1), await Query<(string, byte)>("SELECT DocumentType, Status FROM inv.StockDocument WHERE Id = @Id", new { Id = document }));
        Assert.Equal(before, await OnHand(warehouse, variant));

        // Gestionarul, cu dreptul de antedatare, valideaza ciorna la data casarii: fierul intra in stoc, casarea primeste numarul NIR-REC.
        Permissions.UnionWith([InventoryPermissions.DocumentView, InventoryPermissions.LoadUnloadValidate, InventoryPermissions.MovementBackdate]);
        var stock = await Send(new GetStockDocument(document));
        await Send(new ValidateStockDocument(document, stock.RowVersion));
        Assert.Equal(before + 300m, await OnHand(warehouse, variant));
        var confirmed = await Send(new GetAssetDisposal(posted.Id));
        Assert.Equal(await Query<string>("SELECT Number FROM inv.StockDocument WHERE Id = @Id", new { Id = document }), confirmed.RecoveryStockNumber);
        Assert.Equal(date, (await Send(new GetStockDocument(document))).DocumentDate);

        // O alta casare antedatata, stornata cat ciorna asteapta: ciorna RC se anuleaza odata cu ea.
        Permissions.Remove(InventoryPermissions.MovementBackdate);
        var pending = await Scrap(await Asset("Compresor (casare stornată)", 9_000m), date, warehouse, variant, 50m);
        Assert.Null(pending.RecoveryStockNumber);
        await Send(new ReverseAssetDisposal(pending.Id, Today, "Casare greșită", pending.RowVersion));
        Assert.Equal((byte)4, await Query<byte>("SELECT Status FROM inv.StockDocument WHERE Id = @Id", new { Id = pending.RecoveryStockDocumentId!.Value }));
        Assert.Equal(before + 300m, await OnHand(warehouse, variant));

        // Prima casare se storneaza si ea (cu intrarea validata), ca stocul gestiunii comune a clasei sa revina la cel de la inceput.
        await Send(new ReverseAssetDisposal(confirmed.Id, Today, "Curățenie", confirmed.RowVersion));
        Assert.Equal(before, await OnHand(warehouse, variant));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M5-A4")]
    public async Task The_scrap_brings_the_recovered_scrap_metal_into_stock_and_its_reversal_waits_for_the_metal()
    {
        Allow();
        var forklift = await Asset("Stivuitor diesel (recuperări)", 64_300m);
        var (warehouse, variant) = await Stock();

        var saved = await Send(new CreateAssetDisposal(await Transaction("IMF-CAS"), Today, null, null, "Uzură fizică avansată",
            [new AssetDisposalLineInput(forklift, ConditionNote: "  Motor fisurat, șasiu corodat  ")], [new DisposalMemberInput(await Admin(), true, "Președinte")], warehouse,
            [new AssetDisposalRecoveryInput(variant, 1_700m, 0.5m)]));
        var draft = await Send(new GetAssetDisposal(saved.Id));
        var recovery = Assert.Single(draft.Recoveries);
        Assert.Equal(("1700", "0.5", "850.00"), (recovery.Qty, recovery.UnitPrice, recovery.Amount));
        Assert.Equal(warehouse, draft.RecoveryWarehouseId);
        Assert.Equal("Motor fisurat, șasiu corodat", Assert.Single(draft.Lines).ConditionNote); // starea bunului pe fișă (plan 5.1, M5.1)

        // Intrarea din recuperari se creeaza numai din casare: Stocurile nu o salveaza si nu o storneaza direct.
        Assert.Equal("FA_COMMITTEE_REQUIRED", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ValidateAssetDisposal(draft.Id, draft.RowVersion)))).Code);
        await Send(new ApproveAssetDisposal(draft.Id, true, draft.RowVersion));
        draft = await Send(new GetAssetDisposal(draft.Id));
        await Send(new ValidateAssetDisposal(draft.Id, draft.RowVersion));
        var posted = await Send(new GetAssetDisposal(draft.Id));
        Assert.NotNull(posted.RecoveryStockDocumentId);
        Assert.False(string.IsNullOrEmpty(posted.RecoveryStockNumber));
        var document = posted.RecoveryStockDocumentId!.Value;
        Assert.Equal(("RC", (byte)2), await Query<(string, byte)>("SELECT DocumentType, Status FROM inv.StockDocument WHERE Id = @Id", new { Id = document }));
        Assert.Equal(1_700m, await OnHand(warehouse, variant));
        Assert.Equal(850m, await Query<decimal>("""
            SELECT SUM(m.CostAmount) FROM inv.StockMovement AS m JOIN inv.MovementType AS t ON t.Id = m.MovementTypeId
            WHERE m.WarehouseId = @W AND m.ItemVariantId = @V AND t.Code = 'RECOVERY_IN'
            """, new { W = warehouse, V = variant }));

        var entries = await Entries(document);
        Assert.Contains(entries, e => e.Account == "7588" && e.Credit == 850m);
        Assert.Equal(850m, entries.Where(e => e.Account != "7588").Sum(e => e.Debit));

        // Procesul-verbal 14-2-3/aA cu materialele rezultate.
        var pdf = await Send(new PrintAssetDisposal(posted.Id));
        Assert.Equal("application/pdf", pdf.ContentType);
        Assert.True(pdf.Content.Length > 1_000);

        // O parte din fier iese din gestiune: stornarea casarii e refuzata si nu schimba nimic.
        var consumptionId = 9_000_000L + posted.Id;
        await InTransaction(sp => sp.GetRequiredService<IStockLedger>().PostAsync(new StockPostingRequest(Database.CompanyId, "test", "TEST", consumptionId,
            "T-REC", Today, Today, null, false, [new StockMovementRequest(1, 1, "CONSUMPTION", null, warehouse, variant, -200m, null, null, null, null, null,
                null, null, null)]), Ct));
        var refused = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ReverseAssetDisposal(posted.Id, Today, "Eroare", posted.RowVersion)));
        Assert.Equal("INV_RECOVERY_ALREADY_ISSUED", refused.Code);
        Assert.Equal((byte)3, (await Send(new GetAssetDisposal(posted.Id))).Status);

        // Fierul revine (stornarea consumului): casarea se storneaza, iar intrarea NIR-REC cu ea.
        await InTransaction(sp => sp.GetRequiredService<IStockLedger>().ReverseAsync(new StockReversalRequest(Database.CompanyId, "test", consumptionId, null,
            Today, "TEST-STORNO", consumptionId, "T-REC-S") { SourceDocumentType = "TEST" }, Ct));
        await Send(new ReverseAssetDisposal(posted.Id, Today, "Casare greșită", posted.RowVersion));
        Assert.Equal((byte)8, (await Send(new GetAssetDisposal(posted.Id))).Status);
        Assert.Equal((byte)3, await Query<byte>("SELECT Status FROM inv.StockDocument WHERE Id = @Id", new { Id = document }));
        Assert.Equal(0m, await OnHand(warehouse, variant));
        Assert.NotEqual((byte)8, await Query<byte>("SELECT Status FROM fa.Asset WHERE Id = @Id", new { Id = forklift }));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M5-A4")]
    public async Task Recovered_materials_belong_to_a_scrap_with_a_warehouse_and_stockable_items()
    {
        Allow();
        var asset = await Asset("Polizor (recuperări)", 1_200m);
        var (warehouse, variant) = await Stock();
        var members = new[] { new DisposalMemberInput(await Admin(), true, "Președinte") };

        var noWarehouse = await Assert.ThrowsAnyAsync<ErpException>(async () => await Send(new CreateAssetDisposal(await Transaction("IMF-CAS"), Today, null, null, null,
            [new AssetDisposalLineInput(asset)], members, null, [new AssetDisposalRecoveryInput(variant, 10m, 1m)])));
        Assert.Equal("FA_OPERATION_INVALID", noWarehouse.Code);
        var twice = await Assert.ThrowsAnyAsync<ErpException>(async () => await Send(new CreateAssetDisposal(await Transaction("IMF-CAS"), Today, null, null, null,
            [new AssetDisposalLineInput(asset)], members, warehouse, [new AssetDisposalRecoveryInput(variant, 10m, 1m), new AssetDisposalRecoveryInput(variant, 5m, 1m)])));
        Assert.Equal(ErpErrorKind.Validation, twice.Kind);

        // Fara materiale, gestiunea nu se pastreaza.
        var saved = await Send(new CreateAssetDisposal(await Transaction("IMF-CAS"), Today, null, null, null, [new AssetDisposalLineInput(asset)], members, warehouse));
        var draft = await Send(new GetAssetDisposal(saved.Id));
        Assert.Null(draft.RecoveryWarehouseId);
        Assert.Empty(draft.Recoveries);
        await Send(new CancelAssetDisposal(draft.Id, draft.RowVersion));
    }
}
