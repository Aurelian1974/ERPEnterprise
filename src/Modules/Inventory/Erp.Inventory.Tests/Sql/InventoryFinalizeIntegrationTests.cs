using System.Text;
using Erp.Core.Contracts;
using Erp.Inventory.Application;
using Erp.Inventory.Application.Counting;
using Erp.Inventory.Application.Items;
using Erp.Inventory.Application.Warehouses;
using Erp.Inventory.Contracts;
using Erp.Inventory.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Inventory.Tests.Sql;

/// <summary>
/// Finalizarea inventarului pe SQL Server real (02.05, S6 3.9): procesul-verbal semnat, miscarile COUNT_* pe moduri la data de referinta cu
/// costul S3, stocul final egal cu fapticul plus miscarile de dupa referinta, corectiile de lot ca document SL, inventarul de predare si S1.
/// </summary>
[Trait("Category", "Integration")]
public sealed class InventoryFinalizeIntegrationTests : InventoryTestBase, IClassFixture<InventoryDatabase>
{
    private static readonly DateOnly Today = BusinessDay.Today(TimeProvider.System);
    private static readonly string Pdf = Convert.ToBase64String(Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj\n<<>>\nendobj\ntrailer\n<<>>\n%%EOF\n"));
    private static long nextSource = 6_300_000;

    public InventoryFinalizeIntegrationTests(InventoryDatabase database) : base(database) =>
        Permissions.UnionWith([InventoryPermissions.CountView, InventoryPermissions.CountManage, InventoryPermissions.CountEnter,
            InventoryPermissions.CountViewBook, InventoryPermissions.CountSettle, InventoryPermissions.CountApprove, InventoryPermissions.CountFinalize]);

    private static long Next() => Interlocked.Increment(ref nextSource);

    private async Task<int> NewDepot() =>
        (await Send(new SaveWarehouse(null, Unique("IF-"), "Gestiune", Database.ClujDepotId, WarehouseKind.Depot, ValuationBasis.Cost, null, null, null, null, 1,
            null, WarehousePurpose.Regular, null))).Id;

    private Task<StockPostingResult> Post(bool external, params StockMovementRequest[] lines) =>
        InTransaction(sp => sp.GetRequiredService<IStockLedger>().PostAsync(new StockPostingRequest(Database.CompanyId, "test", "TEST", Next(), "T", Today, Today,
            null, external, lines), Ct));

    private static StockMovementRequest Move(string type, int warehouse, int variant, decimal qty, decimal? cost = null, string? lot = null) =>
        new(Next(), 1, type, null, warehouse, variant, qty, qty > 0 ? cost ?? 1m : null, null, lot, lot is null ? null : Today.AddDays(120), null, null, null,
            null);

    private Task<decimal> Stock(int warehouse, int variant, int? lot = null) =>
        Query<decimal>("SELECT ISNULL(SUM(QtyOnHand), 0) FROM inv.Stock WHERE WarehouseId = @W AND ItemVariantId = @V AND (@L IS NULL OR LotId = @L)",
            new { W = warehouse, V = variant, L = lot });

    private async Task<CountStarted> Start(int warehouse, CountFreezeMode freeze, InventoryCountType type = InventoryCountType.Periodic, int? handover = null,
        params int[] scope)
    {
        var draft = await Send(new SaveInventoryCount(null, warehouse, null, type, scope.Length == 0 ? (byte)1 : (byte)2, freeze, false,
            type == InventoryCountType.Periodic ? null : "D 7/2026", type == InventoryCountType.Periodic ? null : Today, handover, null,
            scope.Select(v => new InventoryScopeItem(null, v, null)).ToList(), null));
        draft = await Send(new SaveInventoryCommission(draft.Id, [new CommissionMemberInput(await NewEmployee("Gheorghe", "Ilie"), 1),
            new CommissionMemberInput(await NewEmployee("Simona", "Iordache"), 2)]));
        return await Send(new StartInventoryCount(draft.Id, null, draft.RowVersion));
    }

    /// <summary>Numararea in doua runde egale (fara renumarare ramasa) si inchiderea ei.</summary>
    private async Task<CountingClosed> CountAndClose(CountStarted count, params (int Variant, int? Lot, string Qty)[] lines)
    {
        foreach (var round in new byte[] { 1, 2 })
        {
            foreach (var (variant, lot, qty) in lines)
            {
                await Send(new RecordCountLine(count.Id, 1, Guid.NewGuid().ToString("N"), round, variant, lot, null, null, false, null, null, null, qty,
                    qty == "0", null));
            }
        }

        return await Send(new CloseCounting(count.Id, (await Send(new GetInventoryCount(count.Id))).RowVersion));
    }

    private async Task<byte[]> Settled(long id)
    {
        await Send(new CompleteSettlement(id, (await Send(new GetInventoryCount(id))).RowVersion));
        return (await Send(new AttachInventoryDocument(id, 2, "proces-verbal.pdf", "application/pdf", Pdf))).RowVersion;
    }

    [Fact]
    [Trait("Criteriu", "02.01-A10")]
    [Trait("Regula", "NET-14")]
    public async Task The_value_of_a_shortage_is_the_rounded_magnitude_with_the_sign_put_after_on_a_directional_rounding_mode()
    {
        // Minus de 0,5 bucati la costul 0,25 pe modul 3 (in jos): inv.usp_InventoryCount_CloseCounting rotunjeste marimea (0,12) si pune semnul
        // dupa, ca inv.usp_InventoryCount_Settlement si ca motorul de cost; rotunjirea valorii cu semn ar da -0,13 (R112).
        const string SetMode = """
            UPDATE p SET RoundingMode = @Mode FROM core.PrecisionPolicy AS p JOIN core.Company AS c ON c.DefaultPrecisionPolicyId = p.Id WHERE c.Id = @CompanyId
            """;
        var warehouse = await NewDepot();
        var (item, ids) = await NewItem(Unique("IF"), true, "U");
        await Send(new SaveItemStockSettings(item, null, ValuationMethod.Fifo, TrackingMode.None, null, null, null, false, null));
        var variant = ids[0];
        await Post(false, Move("LOAD", warehouse, variant, 1, 0.25m));
        var count = await Start(warehouse, CountFreezeMode.ScopeItems, scope: variant);
        await Execute(SetMode, new { Mode = 3, Database.CompanyId });
        try
        {
            await CountAndClose(count, (variant, null, "0.5"));
            var minus = (await Send(new GetInventoryDifferences(count.Id))).Single();
            Assert.Equal(("0.25", "-0.12"), (minus.UnitCost, minus.DiffValue));
            // MinusValue e suma lui DiffValue (CloseCounting); UnsettledValue il rotunjeste inv.usp_InventoryCount_Settlement, tot pe marime.
            var summary = (await Send(new GetInventorySettlement(count.Id))).Summary;
            Assert.Equal(("0.12", "0.12"), (summary.MinusValue, summary.UnsettledValue));
        }
        finally
        {
            // Celelalte teste ale clasei lucreaza pe politica implicita.
            await Execute(SetMode, new { Mode = 1, Database.CompanyId });
        }
    }

    [Fact]
    [Trait("Criteriu", "02.05-S6-A1")]
    [Trait("Criteriu", "02.05-S6-A9")]
    public async Task Finalizing_posts_the_differences_at_the_reference_date_with_the_s3_cost_and_the_stock_equals_the_count_plus_later_moves()
    {
        var warehouse = await NewDepot();
        var (item, ids) = await NewItem(Unique("IF"), true, "U");
        await Send(new SaveItemStockSettings(item, null, ValuationMethod.Fifo, TrackingMode.None, null, null, null, false, null));
        var variant = ids[0];
        await Post(false, Move("LOAD", warehouse, variant, 50, 2m), Move("LOAD", warehouse, variant, 50, 3m));
        var count = await Start(warehouse, CountFreezeMode.ScopeItems, scope: variant);
        await Post(true, Move("UNLOAD", warehouse, variant, -2));
        await CountAndClose(count, (variant, null, "95"));
        var minus = (await Send(new GetInventoryDifferences(count.Id))).Single();
        await Send(new SettleDifference(count.Id, minus.Id, "0", "0", "5", "Furt, dosar penal 123/P/2026", null, [], minus.RowVersion));
        await Send(new CompleteSettlement(count.Id, (await Send(new GetInventoryCount(count.Id))).RowVersion));

        Assert.Equal("INV_COUNT_ATTACHMENT_REQUIRED", (await Assert.ThrowsAsync<ErpException>(async () =>
            await Send(new FinalizeInventoryCount(count.Id, (await Send(new GetInventoryCount(count.Id))).RowVersion)))).Code);
        var withMinutes = await Send(new AttachInventoryDocument(count.Id, 2, "proces-verbal.pdf", "application/pdf", Pdf));
        Permissions.Remove(InventoryPermissions.CountFinalize);
        Assert.Equal(CoreErrorCodes.Forbidden, (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new FinalizeInventoryCount(count.Id, withMinutes.RowVersion)))).Code);
        Permissions.Add(InventoryPermissions.CountFinalize);

        var finalized = await Send(new FinalizeInventoryCount(count.Id, withMinutes.RowVersion));

        Assert.NotNull(finalized.DifferenceNumber);
        Assert.Equal((Today, (string?)null, (string?)null), (finalized.AccountingDate, finalized.LotChangeNumber, finalized.Warning));
        Assert.Equal(93m, await Stock(warehouse, variant));
        var movement = await Query<(DateTime Date, string Reason, decimal Qty, decimal Cost)>("""
            SELECT m.MovementDate, r.Code, m.QtyBase, m.CostAmount FROM inv.StockMovement AS m JOIN inv.MovementReason AS r ON r.Id = m.ReasonId
            WHERE m.SourceDocumentType = 'DI' AND m.SourceDocumentId = @Id
            """, new { count.Id });
        Assert.Equal((Today, "COUNT_NON_CHARGEABLE", -5m, 10m), (DateOnly.FromDateTime(movement.Date), movement.Reason, movement.Qty, Math.Abs(movement.Cost)));
        var difference = (await Send(new GetInventoryDifferences(count.Id))).Single();
        Assert.Equal(("2", "-10"), (difference.UnitCost, difference.DiffValue));
        var summary = (await Send(new GetInventorySettlement(count.Id))).Summary;
        Assert.Equal((InventoryCountStatus.Finalized, "10", "10"), (summary.Status, summary.MinusValue, summary.NonChargeableValue));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%.InventarFinalizat' AND Payload LIKE @P",
            new { P = $"%\"inventoryCountId\":{count.Id},%\"minusValue\":10%" }));
        Assert.Equal("INV_COUNT_STATUS_INVALID", (await Assert.ThrowsAsync<ErpException>(() =>
            Send(new FinalizeInventoryCount(count.Id, finalized.RowVersion)))).Code);
    }

    [Fact]
    [Trait("Criteriu", "02.05-S6-A8")]
    public async Task A_minus_and_a_plus_on_two_lots_of_the_same_item_become_a_lot_change_not_count_movements()
    {
        var warehouse = await NewDepot();
        var (item, ids) = await NewItem(Unique("IFL"), true, "U");
        await Send(new SaveItemStockSettings(item, null, ValuationMethod.Fifo, TrackingMode.LotAndExpiry, null, null, null, false, null));
        var variant = ids[0];
        await Post(false, Move("LOAD", warehouse, variant, 10, 2m, "L2611-04"), Move("LOAD", warehouse, variant, 10, 2m, "L2611-07"));
        var first = await Query<int>("SELECT Id FROM inv.Lot WHERE ItemVariantId = @V AND LotCode = N'L2611-04'", new { V = variant });
        var second = await Query<int>("SELECT Id FROM inv.Lot WHERE ItemVariantId = @V AND LotCode = N'L2611-07'", new { V = variant });
        var count = await Start(warehouse, CountFreezeMode.Warehouse);
        await CountAndClose(count, (variant, first, "8"), (variant, second, "12"));

        Assert.Equal(1, (await Send(new ProposeSettlement(count.Id))).LotCorrections);
        var finalized = await Send(new FinalizeInventoryCount(count.Id, await Settled(count.Id)));

        Assert.Equal(((string?)null, true), (finalized.DifferenceNumber, finalized.LotChangeNumber is not null));
        Assert.Equal((8m, 12m), (await Stock(warehouse, variant, first), await Stock(warehouse, variant, second)));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM inv.StockMovement WHERE SourceDocumentType = 'DI' AND SourceDocumentId = @Id", new { count.Id }));
        Assert.Equal((byte)2, await Query<byte>("SELECT s.Status FROM inv.LotChange AS s WHERE s.InventoryCountId = @Id", new { count.Id }));
    }

    [Fact]
    [Trait("Criteriu", "02.05-S6-A11")]
    public async Task A_handover_count_finalized_in_the_blocked_warehouse_imputes_the_leaving_keeper_and_lets_the_handover_complete()
    {
        var warehouse = await NewDepot();
        var (_, ids) = await NewItem(Unique("IFP"), true, "U");
        var variant = ids[0];
        await Post(false, Move("LOAD", warehouse, variant, 20, 5m));
        var leaving = await NewEmployee("Cristian", "Mureșan");
        var coming = await NewEmployee("Florin", "Vasile");
        await Send(new SaveWarehouseKeeper(null, warehouse, leaving, 1, Today.AddMonths(-6), null, null, null));
        var handover = await Send(new StartHandover(warehouse, Today, coming, "Predare la plecare"));

        var count = await Start(warehouse, CountFreezeMode.Warehouse, InventoryCountType.Handover, handover.Id);
        await CountAndClose(count, (variant, null, "18"));
        await Send(new ProposeSettlement(count.Id));
        var imputation = Assert.Single((await Send(new GetInventorySettlement(count.Id))).Imputations);
        Assert.Equal((leaving, "10"), (imputation.EmployeeId, imputation.Amount));
        var keepers = await Send(new GetWarehouseKeepers(warehouse));
        Assert.Equal("INV_HANDOVER_COUNT_REQUIRED", (await Assert.ThrowsAsync<ErpException>(() =>
            Send(new CompleteHandover(handover.Id, keepers.Handovers.Single().RowVersion)))).Code);

        await Send(new FinalizeInventoryCount(count.Id, await Settled(count.Id)));

        Assert.Equal(18m, await Stock(warehouse, variant));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%.ImputareInventar' AND Payload LIKE @P",
            new { P = $"%\"inventoryCountId\":{count.Id},%\"employeeId\":{leaving},%" }));
        await Send(new CompleteHandover(handover.Id, (await Send(new GetWarehouseKeepers(warehouse))).Handovers.Single().RowVersion));
        Assert.False((await Send(new GetWarehouse(warehouse))).IsBlocked);
    }
}
