using Erp.Core.Contracts;
using Erp.Inventory.Application;
using Erp.Inventory.Application.Reservations;
using Erp.Inventory.Application.Warehouses;
using Erp.Inventory.Contracts;
using Erp.Inventory.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Inventory.Tests.Sql;

/// <summary>
/// Comenzile interne ale rezervarilor pe SQL Server real (02.05, S5 3.2, 3.3, 3.5, 6, 8): rezervarea manuala, prelungirea, prioritatea,
/// anularea, alocarea manuala, preluarea cu drept si motiv, listele, fisa cu jurnalul si disponibilul pe gestiuni, in limita gestiunilor permise.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ReservationCommandIntegrationTests : InventoryTestBase, IClassFixture<InventoryDatabase>
{
    private static readonly DateOnly Today = BusinessDay.Today(TimeProvider.System);
    private static long nextSource = 4_500_000;

    public ReservationCommandIntegrationTests(InventoryDatabase database) : base(database) =>
        Permissions.UnionWith([InventoryPermissions.AvailabilityView, InventoryPermissions.ReservationView, InventoryPermissions.ReservationManual,
            InventoryPermissions.ReservationExtend, InventoryPermissions.ReservationPriority, InventoryPermissions.ReservationOverride,
            InventoryPermissions.ReservationAllocateManual]);

    private static long Next() => Interlocked.Increment(ref nextSource);

    private async Task<int> NewDepot() =>
        (await Send(new SaveWarehouse(null, Unique("RC-"), "Gestiune", Database.ClujDepotId, WarehouseKind.Depot, ValuationBasis.Cost, null, null, null, null, 1,
            null, WarehousePurpose.Regular, null))).Id;

    private async Task<int> Stocked(int warehouse, decimal qty)
    {
        var (_, ids) = await NewItem(Unique("RC"), true, "U");
        if (qty > 0)
        {
            await InTransaction(sp => sp.GetRequiredService<IStockLedger>().PostAsync(new StockPostingRequest(Database.CompanyId, "test", "NIR", Next(), "NIR 1",
                Today, Today, null, false, [new StockMovementRequest(Next(), 1, "LOAD", null, warehouse, ids[0], qty, 1m, null, null, null, null, null, null, null)]),
                Ct));
        }

        return ids[0];
    }

    private Task<ReservationResult> Order(int warehouse, int variant, decimal qty, long document) =>
        InTransaction(sp => sp.GetRequiredService<IStockLedger>().ReserveAsync(new ReservationRequest(Database.CompanyId, "SALES", "CV", document, Next(), null,
            warehouse, variant, null, null, qty, ReservationKind.Firm, Database.LogisticPartnerId, Today.AddDays(2), null, null, true), Ct));

    private Task<ReservationDetailDto> Manual(int warehouse, int variant, string qty, string reason = "Târg Expo Cluj") =>
        Send(new CreateManualReservation(warehouse, null, variant, null, null, qty, ReservationKind.Firm, null, Today.AddDays(5), null, null, reason));

    [Fact]
    [Trait("Criteriu", "02.05-S5-A7")]
    public async Task A_take_over_needs_the_right_and_a_reason_and_puts_the_source_order_on_waiting_with_a_notification()
    {
        var warehouse = await NewDepot();
        var variant = await Stocked(warehouse, 3000);
        var mega = await Order(warehouse, variant, 3000, 4421);
        var hotel = await Order(warehouse, variant, 480, 4436);
        Assert.Equal((0m, 480m), (hotel.QtyReserved, hotel.QtyWaiting));

        Permissions.Remove(InventoryPermissions.ReservationOverride);
        var forbidden = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new TakeOverReservation(mega.ReservationId, hotel.ReservationId, "480",
            "livrare urgentă")));
        Assert.Equal(CoreErrorCodes.Forbidden, forbidden.Code);
        Permissions.Add(InventoryPermissions.ReservationOverride);
        await Assert.ThrowsAnyAsync<Exception>(() => Send(new TakeOverReservation(mega.ReservationId, hotel.ReservationId, "480", " ")));
        var tooMuch = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new TakeOverReservation(mega.ReservationId, hotel.ReservationId, "500",
            "livrare urgentă")));
        Assert.Equal("INV_RESERVATION_STATUS_INVALID", tooMuch.Code);

        var target = await Send(new TakeOverReservation(mega.ReservationId, hotel.ReservationId, "480",
            "livrare urgentă, Mega Retail se acoperă din recepția de 02.12"));

        Assert.Equal((ReservationStatus.Active, "480", "0"), (target.Reservation.Status, target.Reservation.QtyReserved, target.Reservation.QtyWaiting));
        var source = await Send(new GetReservation(mega.ReservationId));
        Assert.Equal((ReservationStatus.Waiting, "2520", "480"), (source.Reservation.Status, source.Reservation.QtyReserved, source.Reservation.QtyWaiting));
        var log = Assert.Single(source.Log, l => l.Action == 9);
        Assert.Equal(hotel.ReservationId, log.RelatedReservationId);
        Assert.Equal(1, await Query<int>("""
            SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%RezervarePreluata' AND Payload LIKE @S AND Payload LIKE N'%Administrator%'
            """, new { S = $"%\"sourceReservationId\":{mega.ReservationId},%" }));
        Assert.Equal(3000m, await Query<decimal>("SELECT GenericReservedQty FROM inv.ReservationBalance WHERE WarehouseId = @W AND ItemVariantId = @V",
            new { W = warehouse, V = variant }));
    }

    [Fact]
    [Trait("Criteriu", "02.05-S5-3.2")]
    public async Task Manual_reservations_are_extended_reprioritized_and_cancelled_with_the_freed_stock_going_to_the_waiting_request()
    {
        var warehouse = await NewDepot();
        var variant = await Stocked(warehouse, 100);
        var manual = await Manual(warehouse, variant, "100");
        Assert.Equal(("MANUAL", "100", "Târg Expo Cluj"), (manual.Reservation.SourceModule, manual.Reservation.QtyReserved, manual.Reservation.Reason));
        var waiting = await Order(warehouse, variant, 30, 4500);

        var past = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ExtendReservation(manual.Reservation.Id, DateTime.UtcNow.AddHours(-1),
            manual.Reservation.RowVersion)));
        Assert.Equal("INV_RESERVATION_STATUS_INVALID", past.Code);
        var extended = await Send(new ExtendReservation(manual.Reservation.Id, DateTime.UtcNow.AddDays(30), manual.Reservation.RowVersion));
        Assert.True(extended.Reservation.ExpiresAt > DateTime.UtcNow.AddDays(29));
        var stale = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ChangeReservationPriority(manual.Reservation.Id, 2, manual.Reservation.RowVersion)));
        Assert.Equal("INV_CONCURRENCY_CONFLICT", stale.Code);
        var prioritized = await Send(new ChangeReservationPriority(manual.Reservation.Id, 2, extended.Reservation.RowVersion));
        Assert.Equal(2, prioritized.Reservation.Priority);

        var cancelled = await Send(new CancelReservation(manual.Reservation.Id, "Târgul s-a amânat", prioritized.Reservation.RowVersion));
        Assert.Equal(ReservationStatus.Cancelled, cancelled.Reservation.Status);
        Assert.Equal([1, 10, 11, 6], cancelled.Log.Select(l => (int)l.Action));
        var covered = await Send(new GetReservation(waiting.ReservationId));
        Assert.Equal((ReservationStatus.Active, "30"), (covered.Reservation.Status, covered.Reservation.QtyReserved));
        var again = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ExtendReservation(manual.Reservation.Id, DateTime.UtcNow.AddDays(2),
            cancelled.Reservation.RowVersion)));
        Assert.Equal("INV_RESERVATION_STATUS_INVALID", again.Code);

        Permissions.Remove(InventoryPermissions.ReservationManual);
        var noRight = await Assert.ThrowsAnyAsync<ErpException>(() => Manual(warehouse, variant, "1"));
        Assert.Equal(CoreErrorCodes.Forbidden, noRight.Code);
    }

    [Fact]
    [Trait("Criteriu", "02.05-S5-3.3")]
    public async Task With_auto_allocation_off_a_waiting_request_is_allocated_manually_and_the_lists_follow_the_warehouse_scope()
    {
        var warehouse = await NewDepot();
        var variant = await Stocked(warehouse, 0);
        var low = await Order(warehouse, variant, 20, 4600);
        var high = await InTransaction(sp => sp.GetRequiredService<IStockLedger>().ReserveAsync(new ReservationRequest(Database.CompanyId, "SALES", "CV", 4601,
            Next(), null, warehouse, variant, null, null, 20, ReservationKind.Firm, null, Today.AddDays(1), 1, null, true), Ct));
        await Execute("UPDATE inv.StockSettings SET AutoAllocateWaiting = 0 WHERE CompanyId = @C", new { C = Database.CompanyId });
        try
        {
            await InTransaction(sp => sp.GetRequiredService<IStockLedger>().PostAsync(new StockPostingRequest(Database.CompanyId, "test", "NIR", Next(), "NIR 2",
                Today, Today, null, false, [new StockMovementRequest(Next(), 1, "LOAD", null, warehouse, variant, 25, 1m, null, null, null, null, null, null, null)]),
                Ct));
            var queue = await Send(new GetReservations(WarehouseId: warehouse, WaitingOnly: true));
            Assert.Equal([high.ReservationId, low.ReservationId], queue.Select(r => r.Id));

            var allocated = await Send(new AllocateWaitingReservation(low.ReservationId));
            Assert.Equal((ReservationStatus.Active, "20"), (allocated.Reservation.Status, allocated.Reservation.QtyReserved));
        }
        finally
        {
            await Execute("UPDATE inv.StockSettings SET AutoAllocateWaiting = 1 WHERE CompanyId = @C", new { C = Database.CompanyId });
        }

        var row = Assert.Single(await Send(new GetAvailability(variant)));
        Assert.Equal((warehouse, "25", "20", "5", "20"), (row.WarehouseId, row.OnHand, row.Reserved, row.Available, row.Waiting));

        WarehouseScope = [];
        Assert.Empty(await Send(new GetReservations(WarehouseId: warehouse)));
        Assert.Empty(await Send(new GetAvailability(variant)));
        var hidden = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new GetReservation(low.ReservationId)));
        Assert.Equal("INV_RESERVATION_NOT_FOUND", hidden.Code);
    }
}
