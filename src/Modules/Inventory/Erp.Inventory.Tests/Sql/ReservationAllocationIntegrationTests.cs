using Erp.Core.Contracts;
using Erp.Inventory.Application.Items;
using Erp.Inventory.Application.Lots;
using Erp.Inventory.Application.Reservations;
using Erp.Inventory.Application.Warehouses;
using Erp.Inventory.Contracts;
using Erp.Inventory.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Inventory.Tests.Sql;

/// <summary>
/// Cererile in asteptare, alocarea lor automata si expirarea rezervarilor pe SQL Server real (02.05, S5 3.2, 3.3, 3.6): intrarea si eliberarea
/// lotului care acopera cererile dupa prioritate, durata minima a clientului, jobul orar de expirare, lotul blocat si gestiunea blocata.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ReservationAllocationIntegrationTests(InventoryDatabase database) : InventoryTestBase(database), IClassFixture<InventoryDatabase>
{
    private static readonly DateOnly Today = BusinessDay.Today(TimeProvider.System);
    private static long nextSource = 3_500_000;

    private static long Next() => Interlocked.Increment(ref nextSource);

    private async Task<int> NewDepot() =>
        (await Send(new SaveWarehouse(null, Unique("RA-"), "Gestiune", Database.ClujDepotId, WarehouseKind.Depot, ValuationBasis.Cost, null, null, null, null, 1,
            null, WarehousePurpose.Regular, null))).Id;

    private async Task<(int Item, int Variant)> TrackedItem()
    {
        var (item, ids) = await NewItem(Unique("RA"), true, "U");
        await Send(new SaveItemStockSettings(item, null, ValuationMethod.Fifo, TrackingMode.LotAndExpiry, null, null, null, false, null));
        return (item, ids[0]);
    }

    private static StockMovementRequest Load(int warehouse, int variant, decimal qty, string? lot = null, DateOnly? expiry = null) =>
        new(Next(), 1, "LOAD", null, warehouse, variant, qty, 1m, null, lot, expiry, null, null, null, null);

    private Task<StockPostingResult> Post(params StockMovementRequest[] lines) =>
        InTransaction(sp => sp.GetRequiredService<IStockLedger>().PostAsync(new StockPostingRequest(Database.CompanyId, "test", "NIR", Next(), "NIR 1", Today,
            Today, null, false, lines), Ct));

    private Task<ReservationResult> Reserve(int warehouse, int variant, decimal qty, byte priority = 5, int? lot = null, int? partner = null, long? line = null) =>
        InTransaction(sp => sp.GetRequiredService<IStockLedger>().ReserveAsync(new ReservationRequest(Database.CompanyId, "SALES", "CV", 4433, line ?? Next(), null,
            warehouse, variant, lot, null, qty, ReservationKind.Firm, partner, Today.AddDays(2), priority, null, true), Ct));

    private Task<(byte Status, decimal Reserved, decimal Waiting)> State(long id) =>
        Query<(byte, decimal, decimal)>("SELECT Status, QtyReserved - QtyConsumed - QtyReleased, QtyWaiting FROM inv.Reservation WHERE Id = @Id", new { Id = id });

    private Task<int> Events(string type, long reservationId) =>
        Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE @T AND Payload LIKE @R",
            new { T = "%" + type, R = $"%\"reservationId\":{reservationId},%" });

    private Task<int> LotId(int variant, string code) => Query<int>("SELECT Id FROM inv.Lot WHERE ItemVariantId = @V AND LotCode = @C", new { V = variant, C = code });

    private Task<int> NewPartner() =>
        Query<int>("""
            DECLARE @Code nvarchar(20) = LEFT(REPLACE(CAST(NEWID() AS nvarchar(40)), N'-', N''), 12);
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
            VALUES (@Code, @Code, 1, @Code, 1, 1, 1, N'Str. Test 1', N'Ploiești', N'PH', 'RO', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """);

    [Fact]
    [Trait("Criteriu", "02.01-N5.5")]
    public async Task Merging_items_moves_the_shelf_life_rule_unless_the_partner_has_one_for_the_kept_item()
    {
        var (kept, _) = await TrackedItem();
        var (merged, _) = await TrackedItem();
        var moved = await NewPartner();
        var both = await NewPartner();
        await Execute("""
            INSERT INTO inv.PartnerShelfLifeRule (CompanyId, PartnerId, ItemId, MinRemainingDays, CreatedBy)
            VALUES (@C, @P1, @M, 20, 1), (@C, @P2, @K, 40, 1), (@C, @P2, @M, 10, 1);
            """, new { C = Database.CompanyId, P1 = moved, P2 = both, K = kept, M = merged });

        for (var i = 0; i < 2; i++)
        {
            await InTransaction(async sp =>
            {
                await ActivatorUtilities.CreateInstance<Erp.Inventory.Infrastructure.Events.MergeItemInventory>(sp)
                    .HandleAsync(new ArticolUnificat(kept, merged) { MergedBy = 1 }, Ct);
                return 0;
            });
        }

        Assert.Equal(kept, await Query<int>("SELECT ItemId FROM inv.PartnerShelfLifeRule WHERE PartnerId = @P", new { P = moved }));
        Assert.Equal(40, await Query<int>("SELECT MinRemainingDays FROM inv.PartnerShelfLifeRule WHERE PartnerId = @P AND ItemId = @K", new { P = both, K = kept }));
        Assert.Equal(10, await Query<int>("SELECT MinRemainingDays FROM inv.PartnerShelfLifeRule WHERE PartnerId = @P AND ItemId = @M", new { P = both, M = merged }));
    }

    [Fact]
    [Trait("Criteriu", "02.01-N5.4")]
    public async Task Merging_partners_moves_the_open_reservation_and_the_missing_rules_and_keeps_the_rules_of_the_kept_partner()
    {
        var kept = await NewPartner();
        var merged = await NewPartner();
        var warehouse = await NewDepot();
        var (_, variant) = await TrackedItem();
        var open = await Reserve(warehouse, variant, 10m, partner: merged);
        await Execute("""
            INSERT INTO inv.PartnerReservationRule (CompanyId, PartnerId, ExpiryDays, Priority, CreatedBy) VALUES (@C, @K, 5, 2, 1), (@C, @M, 9, 7, 1);
            INSERT INTO inv.PartnerShelfLifeRule (CompanyId, PartnerId, MinRemainingDays, CreatedBy) VALUES (@C, @M, 30, 1);
            """, new { C = Database.CompanyId, K = kept, M = merged });

        for (var i = 0; i < 2; i++)
        {
            await InTransaction(async sp =>
            {
                await ActivatorUtilities.CreateInstance<Erp.Inventory.Infrastructure.Events.MergePartnerInventory>(sp)
                    .HandleAsync(new PartenerUnificat(kept, merged) { CompanyId = Database.CompanyId, MergedBy = 1 }, Ct);
                return 0;
            });
        }

        Assert.Equal(kept, await Query<int>("SELECT PartnerId FROM inv.Reservation WHERE Id = @Id", new { Id = open.ReservationId }));
        Assert.Equal((short)5, await Query<short>("SELECT ExpiryDays FROM inv.PartnerReservationRule WHERE CompanyId = @C AND PartnerId = @K",
            new { C = Database.CompanyId, K = kept }));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM inv.PartnerReservationRule WHERE PartnerId = @M", new { M = merged }));
        Assert.Equal(30, await Query<int>("SELECT MinRemainingDays FROM inv.PartnerShelfLifeRule WHERE CompanyId = @C AND PartnerId = @K",
            new { C = Database.CompanyId, K = kept }));
    }

    /// <summary>R151 (SQL-16c): unificarea cauta prin filtrul pe firme, deci randurile celorlalte firme trec si ele.</summary>
    [Fact]
    [Trait("Criteriu", "02.01-N5.4")]
    [Trait("Criteriu", "R151")]
    public async Task Merging_partners_moves_the_drafts_and_the_rules_of_every_company()
    {
        var (kept, merged) = (await NewPartner(), await NewPartner());
        foreach (var company in new[] { Database.CompanyId, Database.OtherCompanyId })
        {
            await Execute("""
                INSERT INTO inv.LandedCost (CompanyId, DocumentDate, AccountingDate, SourceKind, PartnerId, Amount, AllocationBasis, CreatedBy)
                VALUES (@C, @Day, @Day, 1, @M, 10, 1, 1);
                INSERT INTO inv.Recall (CompanyId, DocumentDate, SourceKind, Reason, SupplierPartnerId, CreatedBy) VALUES (@C, @Day, 1, N'R151', @M, 1);
                INSERT INTO inv.PartnerReservationRule (CompanyId, PartnerId, ExpiryDays, Priority, CreatedBy) VALUES (@C, @M, 9, 7, 1);
                INSERT INTO inv.PartnerShelfLifeRule (CompanyId, PartnerId, MinRemainingDays, CreatedBy) VALUES (@C, @M, 30, 1);
                """, new { C = company, Day = Today, M = merged });
        }

        await InTransaction(async sp =>
        {
            await ActivatorUtilities.CreateInstance<Erp.Inventory.Infrastructure.Events.MergePartnerInventory>(sp)
                .HandleAsync(new PartenerUnificat(kept, merged) { CompanyId = Database.CompanyId, MergedBy = 1 }, Ct);
            return 0;
        });

        foreach (var company in new[] { Database.CompanyId, Database.OtherCompanyId })
        {
            Assert.Equal((1, 1, 1, 1), await Query<(int, int, int, int)>("""
                SELECT (SELECT COUNT(*) FROM inv.LandedCost WHERE CompanyId = @C AND PartnerId = @K), (SELECT COUNT(*) FROM inv.Recall WHERE CompanyId = @C AND SupplierPartnerId = @K),
                    (SELECT COUNT(*) FROM inv.PartnerReservationRule WHERE CompanyId = @C AND PartnerId = @K),
                    (SELECT COUNT(*) FROM inv.PartnerShelfLifeRule WHERE CompanyId = @C AND PartnerId = @K);
                """, new { C = company, K = kept }));
        }
    }

    /// <summary>R151 (SQL-16c): unificarea cauta prin filtrul pe firme, deci randurile celorlalte firme trec si ele.</summary>
    [Fact]
    [Trait("Criteriu", "02.01-N5.5")]
    [Trait("Criteriu", "R151")]
    public async Task The_item_merge_sees_the_stock_and_moves_the_shelf_life_rule_of_another_company()
    {
        var ((kept, _), (merged, variant)) = (await TrackedItem(), await TrackedItem());
        var partner = await NewPartner();
        var code = Unique("ALTA-");
        var warehouse = (await Send(new SaveWarehouse(null, code, "Gestiunea altei firme", Database.OtherCompanyLocationId, WarehouseKind.Depot, ValuationBasis.Cost, null, null, null, null, 1,
            null, WarehousePurpose.Regular, null), companyId: Database.OtherCompanyId)).Id;
        await Execute("""
            INSERT INTO inv.Stock (CompanyId, WarehouseId, ItemVariantId, QtyOnHand) VALUES (@C, @W, @V, 5);
            INSERT INTO inv.PartnerShelfLifeRule (CompanyId, PartnerId, ItemId, MinRemainingDays, CreatedBy) VALUES (@C, @P, @I, 20, 1);
            """, new { C = Database.OtherCompanyId, W = warehouse, V = variant, P = partner, I = merged });

        var refusal = await InTransaction(sp => ActivatorUtilities.CreateInstance<Erp.Inventory.Infrastructure.Items.ItemMergeCheck>(sp)
            .CheckAsync(MergeEntity.Item, kept, merged, Ct));
        Assert.Contains(code, refusal?.Message, StringComparison.Ordinal);

        await InTransaction(async sp =>
        {
            await ActivatorUtilities.CreateInstance<Erp.Inventory.Infrastructure.Events.MergeItemInventory>(sp).HandleAsync(new ArticolUnificat(kept, merged) { MergedBy = 1 }, Ct);
            return 0;
        });
        Assert.Equal(kept, await Query<int>("SELECT ItemId FROM inv.PartnerShelfLifeRule WHERE PartnerId = @P", new { P = partner }));
    }

    [Fact]
    [Trait("Criteriu", "02.05-S5-A4")]
    public async Task Releasing_the_quarantined_lot_covers_the_order_waiting_for_240_pieces()
    {
        var warehouse = await NewDepot();
        var (item, variant) = await TrackedItem();
        await Post(Load(warehouse, variant, 3840, "L2610-18", Today.AddDays(60)));
        await Execute("UPDATE inv.ItemStockSettings SET ReceiptQuarantine = 1 WHERE ItemId = @I", new { I = item });
        await Post(Load(warehouse, variant, 1920, "L2611-15", Today.AddDays(90)));
        await Reserve(warehouse, variant, 3000);
        await Reserve(warehouse, variant, 480);

        var order = await Reserve(warehouse, variant, 600);
        Assert.Equal((360m, 240m, ReservationStatus.Waiting), (order.QtyReserved, order.QtyWaiting, order.Status));

        var lot = await Send(new GetLot(await LotId(variant, "L2611-15")));
        await Send(new ChangeLotStatus(lot.LotId, LotStatus.Available, "Buletin de analiză conform", lot.RowVersion));

        Assert.Equal(((byte)ReservationStatus.Active, 600m, 0m), await State(order.ReservationId));
        Assert.Equal(1, await Events("RezervareAlocata", order.ReservationId));
        Assert.Equal(8, await Query<byte>("SELECT TOP (1) Action FROM inv.ReservationLog WHERE ReservationId = @Id ORDER BY Id DESC",
            new { Id = order.ReservationId }));
    }

    [Fact]
    [Trait("Criteriu", "02.05-S5-3.3")]
    public async Task An_inbound_movement_covers_the_waiting_requests_by_priority_unless_auto_allocation_is_off()
    {
        var warehouse = await NewDepot();
        var (_, ids) = await NewItem(Unique("RA"), true, "U");
        var low = await Reserve(warehouse, ids[0], 60, priority: 5);
        var high = await Reserve(warehouse, ids[0], 60, priority: 2);
        Assert.Equal((0m, 60m), (low.QtyReserved, high.QtyWaiting));

        await Post(Load(warehouse, ids[0], 100));

        Assert.Equal(((byte)ReservationStatus.Active, 60m, 0m), await State(high.ReservationId));
        Assert.Equal(((byte)ReservationStatus.Waiting, 40m, 20m), await State(low.ReservationId));

        var settings = await Send(new Erp.Inventory.Application.Settings.GetStockSettings());
        await Send(new Erp.Inventory.Application.Settings.SaveStockSettings(settings.DefaultValuationMethod, settings.DefaultNegativeStockPolicy,
            settings.RequireCountOnHandover, settings.BackdatingDays, settings.BackdatingWithRight, settings.TransferMode, settings.CostRecalcScope,
            settings.LandedCostAllocation, settings.ExpiryPickRule, settings.ExpiryWarningDays, settings.ReservationExpiryDays, settings.CountFreezeMode,
            settings.RowVersion, AutoAllocateWaiting: false, ReservationWarnDays: 2));
        try
        {
            Assert.False((await Send(new Erp.Inventory.Application.Settings.GetStockSettings())).AutoAllocateWaiting);
            await Post(Load(warehouse, ids[0], 20));
            Assert.Equal(((byte)ReservationStatus.Waiting, 40m, 20m), await State(low.ReservationId));
        }
        finally
        {
            await Execute("UPDATE inv.StockSettings SET AutoAllocateWaiting = 1 WHERE CompanyId = @C", new { C = Database.CompanyId });
        }
    }

    [Fact]
    [Trait("Criteriu", "02.05-S5-A5")]
    public async Task A_generic_reservation_for_a_customer_with_45_days_ignores_the_shorter_lots()
    {
        var warehouse = await NewDepot();
        var (item, variant) = await TrackedItem();
        await Post(Load(warehouse, variant, 480, "L2609-11", Today.AddDays(9)), Load(warehouse, variant, 100, "L2611-07", Today.AddDays(60)));
        await Send(new SavePartnerShelfLifeRule(Database.LogisticPartnerId, item, null, 45));

        var forCustomer = await Reserve(warehouse, variant, 300, partner: Database.LogisticPartnerId);
        Assert.Equal((100m, 200m), (forCustomer.QtyReserved, forCustomer.QtyWaiting));
        var withoutCustomer = await Reserve(warehouse, variant, 300);
        Assert.Equal((300m, 0m), (withoutCustomer.QtyReserved, withoutCustomer.QtyWaiting));

        var shortLotId = await LotId(variant, "L2609-11");
        var shortLot = await Assert.ThrowsAsync<ErpException>(() =>
            Reserve(warehouse, variant, 10, lot: shortLotId, partner: Database.LogisticPartnerId));
        Assert.Equal("INV_RESERVATION_LOT_UNAVAILABLE", shortLot.Code);

        // Marfa scurta care intra nu acopera cererea clientului; cea cu termen lung o acopera.
        await Post(Load(warehouse, variant, 500, "L2609-12", Today.AddDays(10)));
        Assert.Equal(((byte)ReservationStatus.Waiting, 100m, 200m), await State(forCustomer.ReservationId));
        await Post(Load(warehouse, variant, 500, "L2612-01", Today.AddDays(90)));
        Assert.Equal(((byte)ReservationStatus.Active, 300m, 0m), await State(forCustomer.ReservationId));
    }

    [Fact]
    [Trait("Criteriu", "02.05-S5-A6")]
    public async Task An_expired_reservation_is_released_by_the_hourly_job_to_the_highest_priority_waiting_request()
    {
        var warehouse = await NewDepot();
        var (_, ids) = await NewItem(Unique("RA"), true, "U");
        await Post(Load(warehouse, ids[0], 100));
        var old = await Reserve(warehouse, ids[0], 100);
        var normal = await Reserve(warehouse, ids[0], 60, priority: 5);
        var urgent = await Reserve(warehouse, ids[0], 60, priority: 2);
        var soon = await Reserve(warehouse, ids[0], 1, priority: 9);
        await Execute("UPDATE inv.Reservation SET ExpiresAt = DATEADD(HOUR, -1, SYSUTCDATETIME()) WHERE Id = @Id", new { Id = old.ReservationId });
        await Execute("UPDATE inv.Reservation SET ExpiresAt = DATEADD(HOUR, 30, SYSUTCDATETIME()) WHERE Id = @Id", new { Id = soon.ReservationId });

        Assert.True(await Send(new ScanReservationExpiry(DateTime.UtcNow)) >= 1);
        await Send(new ScanReservationExpiry(DateTime.UtcNow));

        Assert.Equal(((byte)ReservationStatus.Expired, 0m, 0m), await State(old.ReservationId));
        Assert.Equal(((byte)ReservationStatus.Active, 60m, 0m), await State(urgent.ReservationId));
        Assert.Equal(((byte)ReservationStatus.Waiting, 40m, 20m), await State(normal.ReservationId));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%RezervariAproapeDeExpirare' AND Payload LIKE @R",
            new { R = $"%\"reservationId\":{soon.ReservationId},%" }));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%RezervareModificata' AND Payload LIKE @R AND Payload LIKE N'%expirat%'",
            new { R = $"%\"reservationId\":{old.ReservationId},%" }));
    }

    [Fact]
    [Trait("Criteriu", "02.05-S5-3.6")]
    public async Task A_blocked_lot_uncovers_its_specific_reservation_and_a_blocked_warehouse_allocates_only_after_unblocking()
    {
        var warehouse = await NewDepot();
        var (_, variant) = await TrackedItem();
        await Post(Load(warehouse, variant, 50, "LB-1", Today.AddDays(60)), Load(warehouse, variant, 50, "LB-2", Today.AddDays(70)));
        var lotId = await LotId(variant, "LB-1");
        var specific = await Reserve(warehouse, variant, 30, lot: lotId);
        var lot = await Send(new GetLot(lotId));
        await Send(new ChangeLotStatus(lotId, LotStatus.Blocked, "Reclamație client", lot.RowVersion));
        Assert.Equal(((byte)ReservationStatus.Uncovered, 0m, 30m), await State(specific.ReservationId));
        Assert.Equal(1, await Events("RezervareNeacoperita", specific.ReservationId));

        var line = Next();
        await Reserve(warehouse, variant, 50, line: line);
        var waiting = await Reserve(warehouse, variant, 20);
        Assert.Equal(20m, waiting.QtyWaiting);
        var row = await Send(new GetWarehouse(warehouse));
        var blocked = await Send(new BlockWarehouse(warehouse, "Inventar", row.RowVersion));
        await InTransaction(sp => sp.GetRequiredService<IStockLedger>().ReleaseAsync(Database.CompanyId, "SALES", line, ReleaseReason.LineCancelled, Ct));
        Assert.Equal(((byte)ReservationStatus.Waiting, 0m, 20m), await State(waiting.ReservationId));

        await Send(new UnblockWarehouse(warehouse, blocked.RowVersion));
        Assert.Equal(((byte)ReservationStatus.Active, 20m, 0m), await State(waiting.ReservationId));
    }
}
