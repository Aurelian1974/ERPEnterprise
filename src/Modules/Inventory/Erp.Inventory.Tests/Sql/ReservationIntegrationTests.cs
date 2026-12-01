using Erp.Core.Contracts;
using Erp.Inventory.Application.Items;
using Erp.Inventory.Application.Warehouses;
using Erp.Inventory.Contracts;
using Erp.Inventory.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Inventory.Tests.Sql;

/// <summary>
/// Rezervarile si disponibilul pe SQL Server real (02.05, S5 2, 3.1, 3.2, 3.6): disponibilul = in stoc − nedisponibil − rezervat, rezervarea
/// concurenta pe ultimele bucati, iesirea care ar lua marfa rezervata, faptul POS care face rezervarea Neacoperita, livrarea care consuma
/// rezervarea cu loturile FEFO, rezervarile provizorii.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ReservationIntegrationTests(InventoryDatabase database) : InventoryTestBase(database), IClassFixture<InventoryDatabase>
{
    private static readonly DateOnly Today = BusinessDay.Today(TimeProvider.System);
    private static long nextSource = 2_500_000;

    private static long Next() => Interlocked.Increment(ref nextSource);

    private async Task<int> NewDepot(WarehouseKind kind = WarehouseKind.Depot) =>
        (await Send(new SaveWarehouse(null, Unique("RZ-"), "Gestiune", kind == WarehouseKind.Store ? Database.ClujStoreId : Database.ClujDepotId, kind,
            ValuationBasis.Cost, null, null, null, null, 1, null, WarehousePurpose.Regular, null))).Id;

    private async Task<int> Stocked(int warehouse, decimal qty)
    {
        var (_, ids) = await NewItem(Unique("RZ"), true, "U");
        await Post("test", false, Move("LOAD", warehouse, ids[0], qty, cost: 2m));
        return ids[0];
    }

    private static StockMovementRequest Move(string type, int warehouse, int variant, decimal qty, decimal? cost = null, int? lot = null, string? newLot = null,
        DateOnly? expiry = null, long? consumes = null) =>
        new(Next(), 1, type, null, warehouse, variant, qty, cost, lot, newLot, expiry, null, null, null, null) { ConsumesReservationOfSourceLineId = consumes };

    private Task<StockPostingResult> Post(string module, bool external, params StockMovementRequest[] lines) =>
        InTransaction(sp => sp.GetRequiredService<IStockLedger>().PostAsync(new StockPostingRequest(Database.CompanyId, module, "TEST", Next(), "T", Today, Today,
            Database.LogisticPartnerId, external, lines), Ct));

    private Task<ReservationResult> Reserve(int warehouse, int variant, decimal qty, long? line = null, ReservationKind kind = ReservationKind.Firm,
        bool allowWaiting = true, int? lot = null, byte? priority = null) =>
        InTransaction(sp => sp.GetRequiredService<IStockLedger>().ReserveAsync(new ReservationRequest(Database.CompanyId, "SALES", "CV", 4433, line ?? Next(), null,
            warehouse, variant, lot, null, qty, kind, Database.LogisticPartnerId, Today.AddDays(2), priority, null, allowWaiting), Ct));

    private async Task<StockAvailabilityDto> Availability(int warehouse, int variant) =>
        Assert.Single(await WithService<IStockLedger, IReadOnlyList<StockAvailabilityDto>>(s => s.GetAvailabilityAsync(Database.CompanyId, null, warehouse, [variant],
            Today, Ct)));

    [Fact]
    [Trait("Criteriu", "02.05-S5-A1")]
    [Trait("Criteriu", "02.05-S5-A10")]
    public async Task Available_is_on_hand_minus_unavailable_minus_firm_reservations_and_tentative_ones_do_not_count()
    {
        var warehouse = await NewDepot();
        var (item, ids) = await NewItem(Unique("RZL"), true, "U");
        await Send(new SaveItemStockSettings(item, null, ValuationMethod.Fifo, TrackingMode.LotAndExpiry, null, null, null, false, null));
        await Post("test", false, Move("LOAD", warehouse, ids[0], 3840, 1m, newLot: "L2610-18", expiry: Today.AddDays(60)));
        await Execute("UPDATE inv.ItemStockSettings SET ReceiptQuarantine = 1 WHERE ItemId = @I", new { I = item });
        await Post("test", false, Move("LOAD", warehouse, ids[0], 1920, 1m, newLot: "L2611-15", expiry: Today.AddDays(90)));
        Assert.Equal((byte)LotStatus.Quarantine, await Query<byte>("SELECT Status FROM inv.Lot WHERE ItemVariantId = @V AND LotCode = N'L2611-15'", new { V = ids[0] }));

        var first = await Reserve(warehouse, ids[0], 3000);
        await Reserve(warehouse, ids[0], 480);
        var tentative = await Reserve(warehouse, ids[0], 200, kind: ReservationKind.Tentative);
        var partial = await Reserve(warehouse, ids[0], 600);

        Assert.Equal((3000m, 0m, ReservationStatus.Active), (first.QtyReserved, first.QtyWaiting, first.Status));
        Assert.Equal((200m, ReservationStatus.Active), (tentative.QtyReserved, tentative.Status));
        Assert.Equal((360m, 240m, ReservationStatus.Waiting), (partial.QtyReserved, partial.QtyWaiting, partial.Status));
        var a = await Availability(warehouse, ids[0]);
        Assert.Equal((5760m, 1920m, 3840m, 0m, 240m), (a.OnHand, a.Unavailable, a.Reserved, a.Available, a.Waiting));

        var refused = await Assert.ThrowsAsync<ErpException>(() => Reserve(warehouse, ids[0], 1, allowWaiting: false));
        Assert.Equal("INV_RESERVATION_EXCEEDS_AVAILABLE", refused.Code);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%RezervareModificata' AND Payload LIKE @R",
            new { R = $"%\"reservationId\":{partial.ReservationId},%" }));
    }

    [Fact]
    [Trait("Criteriu", "02.05-S5-A2")]
    public async Task Two_concurrent_reservations_on_the_last_100_pieces_never_promise_them_twice()
    {
        var warehouse = await NewDepot();
        var variant = await Stocked(warehouse, 100);

        var results = await Task.WhenAll(Reserve(warehouse, variant, 100), Reserve(warehouse, variant, 100));

        Assert.Equal([0m, 100m], results.Select(r => r.QtyReserved).Order());
        Assert.Equal([0m, 100m], results.Select(r => r.QtyWaiting).Order());
        Assert.Equal(0m, (await Availability(warehouse, variant)).Available);
        Assert.Equal(100m, await Query<decimal>("SELECT GenericReservedQty FROM inv.ReservationBalance WHERE WarehouseId = @W AND ItemVariantId = @V",
            new { W = warehouse, V = variant }));
    }

    [Fact]
    [Trait("Criteriu", "02.05-S5-A3")]
    public async Task An_issue_cannot_take_stock_reserved_for_another_line_but_a_pos_fact_is_accepted_and_uncovers_it()
    {
        var store = await NewDepot(WarehouseKind.Store);
        var variant = await Stocked(store, 10);
        var low = await Reserve(store, variant, 6, priority: 9);
        var high = await Reserve(store, variant, 3, priority: 1);

        var refused = await Assert.ThrowsAsync<ErpException>(() => Post("test", false, Move("UNLOAD", store, variant, -2)));
        Assert.Equal("INV_ISSUE_TAKES_RESERVED_STOCK", refused.Code);
        await Post("test", false, Move("UNLOAD", store, variant, -1));
        Assert.Equal(9m, await Query<decimal>("SELECT SUM(QtyOnHand) FROM inv.Stock WHERE WarehouseId = @W AND ItemVariantId = @V", new { W = store, V = variant }));

        await Post("pos", true, Move("POS_SALE", store, variant, -4));

        var uncovered = await Query<(byte Status, decimal Reserved, decimal Waiting)>(
            "SELECT Status, QtyReserved, QtyWaiting FROM inv.Reservation WHERE Id = @Id", new { Id = low.ReservationId });
        Assert.Equal(((byte)ReservationStatus.Uncovered, 2m, 4m), uncovered);
        Assert.Equal((byte)ReservationStatus.Active, await Query<byte>("SELECT Status FROM inv.Reservation WHERE Id = @Id", new { Id = high.ReservationId }));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%RezervareNeacoperita' AND Payload LIKE @R",
            new { R = $"%\"reservationId\":{low.ReservationId},%" }));
        var a = await Availability(store, variant);
        Assert.Equal((5m, 5m, 0m, 4m), (a.OnHand, a.Reserved, a.Available, a.Waiting));
    }

    [Fact]
    [Trait("Criteriu", "02.05-S5-A8")]
    public async Task A_delivery_consumes_exactly_its_line_reservation_and_fefo_skips_lots_reserved_specifically_for_others()
    {
        var warehouse = await NewDepot();
        var (item, ids) = await NewItem(Unique("RZF"), true, "U");
        await Send(new SaveItemStockSettings(item, null, ValuationMethod.Fifo, TrackingMode.LotAndExpiry, null, null, null, false, null));
        await Post("test", false, Move("LOAD", warehouse, ids[0], 2400, 1m, newLot: "L2610-18", expiry: Today.AddDays(40)),
            Move("LOAD", warehouse, ids[0], 960, 1m, newLot: "L2611-07", expiry: Today.AddDays(49)),
            Move("LOAD", warehouse, ids[0], 500, 1m, newLot: "L2612-01", expiry: Today.AddDays(30)));
        var earliest = await Query<int>("SELECT Id FROM inv.Lot WHERE ItemVariantId = @V AND LotCode = N'L2612-01'", new { V = ids[0] });
        var specific = await Reserve(warehouse, ids[0], 500, lot: earliest);
        var orderLine = Next();
        var generic = await Reserve(warehouse, ids[0], 3000, orderLine);
        Assert.Equal((500m, 3000m), (specific.QtyReserved, generic.QtyReserved));

        var proposal = await WithService<IStockLedger, IReadOnlyList<LotAllocationDto>>(s => s.ProposeLotsAsync(new LotProposalRequest(Database.CompanyId, warehouse,
            null, ids[0], 3000, null, Today, orderLine), Ct));
        Assert.Equal([("L2610-18", 2400m), ("L2611-07", 600m)], proposal.Select(p => (p.LotCode, p.QtyBase)));

        var delivery = await Post("SALES", false, Move("ISSUE_SALE", warehouse, ids[0], -3000, consumes: orderLine));

        Assert.Equal([2400m, 600m], delivery.Movements.Select(m => -m.QtyBase));
        Assert.Equal(["L2610-18", "L2611-07"], (await Query<string>("""
            SELECT STRING_AGG(l.LotCode, N',') WITHIN GROUP (ORDER BY m.Id) FROM inv.StockMovement AS m JOIN inv.Lot AS l ON l.Id = m.LotId
            WHERE m.SourceModule = 'SALES' AND m.WarehouseId = @W
            """, new { W = warehouse })).Split(','));
        Assert.Equal(((byte)ReservationStatus.Delivered, 3000m), await Query<(byte, decimal)>(
            "SELECT Status, QtyConsumed FROM inv.Reservation WHERE Id = @Id", new { Id = generic.ReservationId }));
        Assert.Equal((byte)ReservationStatus.Active, await Query<byte>("SELECT Status FROM inv.Reservation WHERE Id = @Id", new { Id = specific.ReservationId }));
        var a = await Availability(warehouse, ids[0]);
        Assert.Equal((860m, 500m, 360m), (a.OnHand, a.Reserved, a.Available));
    }

    [Fact]
    [Trait("Criteriu", "02.05-S5-3.2")]
    public async Task Releasing_a_line_frees_its_stock_is_idempotent_and_transit_or_unknown_lines_are_refused()
    {
        var warehouse = await NewDepot();
        var variant = await Stocked(warehouse, 50);
        var line = Next();
        await Reserve(warehouse, variant, 40, line);
        var reduced = await Reserve(warehouse, variant, 30, line);
        Assert.Equal((30m, 0m), (reduced.QtyReserved, reduced.QtyWaiting));

        await InTransaction(sp => sp.GetRequiredService<IStockLedger>().ReleaseAsync(Database.CompanyId, "SALES", line, ReleaseReason.LineCancelled, Ct));
        await InTransaction(sp => sp.GetRequiredService<IStockLedger>().ReleaseAsync(Database.CompanyId, "SALES", line, ReleaseReason.LineCancelled, Ct));
        Assert.Equal(50m, (await Availability(warehouse, variant)).Available);
        Assert.Equal((byte)ReservationStatus.Cancelled, await Query<byte>("SELECT Status FROM inv.Reservation WHERE SourceLineId = @L", new { L = line }));

        var unknown = await Assert.ThrowsAsync<ErpException>(() => InTransaction(sp => sp.GetRequiredService<IStockLedger>().ReleaseAsync(Database.CompanyId,
            "SALES", Next(), ReleaseReason.Manual, Ct)));
        Assert.Equal("INV_RESERVATION_NOT_FOUND", unknown.Code);
        var transit = await Query<int>("SELECT Id FROM inv.Warehouse WHERE CompanyId = @C AND Kind = 3", new { C = Database.CompanyId });
        var invalid = await Assert.ThrowsAsync<ErpException>(() => Reserve(transit, variant, 1));
        Assert.Equal("INV_RESERVATION_WAREHOUSE_INVALID", invalid.Code);

        var empty = await NewDepot();
        await Reserve(empty, variant, 5);
        var row = await Send(new GetWarehouse(empty));
        var active = await Assert.ThrowsAsync<ErpException>(() => Send(new DeactivateWarehouse(empty, row.RowVersion)));
        Assert.Equal("INV_WAREHOUSE_NOT_EMPTY", active.Code);
    }
}
