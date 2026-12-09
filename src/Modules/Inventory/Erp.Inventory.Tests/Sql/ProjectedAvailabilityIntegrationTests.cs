using System.Diagnostics;
using Erp.Core.Contracts;
using Erp.Inventory.Application;
using Erp.Inventory.Application.Reservations;
using Erp.Inventory.Application.Warehouses;
using Erp.Inventory.Contracts;
using Erp.Inventory.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Inventory.Tests.Sql;

/// <summary>
/// Disponibilul proiectat si disponibilul publicat pe SQL Server real (02.05, S5 3.4, 5.1): cererile in asteptare si rezervarile provizorii pe
/// zile, fluxurile externe (comenzi la furnizor, comenzi de vanzare), zilele critice, performanta, DisponibilModificat doar la schimbare.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ProjectedAvailabilityIntegrationTests : InventoryTestBase, IClassFixture<InventoryDatabase>
{
    private static readonly DateOnly Today = BusinessDay.Today(TimeProvider.System);
    private static long nextSource = 5_500_000;
    private readonly FakeFlowSource flows = new();

    public ProjectedAvailabilityIntegrationTests(InventoryDatabase database) : base(database)
    {
        Permissions.UnionWith([InventoryPermissions.AvailabilityView, InventoryPermissions.ReservationView]);
        ExtraServices.Add(s => s.AddSingleton<IProjectedFlowSource>(flows));
    }

    private sealed class FakeFlowSource : IProjectedFlowSource
    {
        public List<(int Variant, ProjectedFlow Flow)> Flows { get; } = [];

        public Task<IReadOnlyList<ProjectedFlow>> GetFlowsAsync(int companyId, int warehouseId, int? depotId, int itemVariantId, DateOnly from, DateOnly to,
            CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<ProjectedFlow>>(Flows.Where(f => f.Variant == itemVariantId).Select(f => f.Flow).ToList());
    }

    private static long Next() => Interlocked.Increment(ref nextSource);

    private async Task<int> NewDepot() =>
        (await Send(new SaveWarehouse(null, Unique("PA-"), "Gestiune", Database.ClujDepotId, WarehouseKind.Depot, ValuationBasis.Cost, null, null, null, null, 1,
            null, WarehousePurpose.Regular, null))).Id;

    private async Task<int> Stocked(int warehouse, decimal qty)
    {
        var (_, ids) = await NewItem(Unique("PA"), true, "U");
        await InTransaction(sp => sp.GetRequiredService<IStockLedger>().PostAsync(new StockPostingRequest(Database.CompanyId, "test", "NIR", Next(), "NIR 1",
            Today, Today, null, false, [new StockMovementRequest(Next(), 1, "LOAD", null, warehouse, ids[0], qty, 1m, null, null, null, null, null, null, null)]), Ct));
        return ids[0];
    }

    private Task<ReservationResult> Reserve(int warehouse, int variant, decimal qty, int inDays, ReservationKind kind = ReservationKind.Firm) =>
        InTransaction(sp => sp.GetRequiredService<IStockLedger>().ReserveAsync(new ReservationRequest(Database.CompanyId, "SALES", "CV", Next(), Next(), null,
            warehouse, variant, null, null, qty, kind, null, Today.AddDays(inDays), null, null, true), Ct));

    [Fact]
    [Trait("Criteriu", "02.05-S5-A10")]
    [Trait("Criteriu", "02.05-S5-3.4")]
    public async Task Waiting_requests_tentative_reservations_and_external_flows_shape_the_projection_but_tentative_ones_leave_today_untouched()
    {
        var warehouse = await NewDepot();
        var variant = await Stocked(warehouse, 100);
        await Reserve(warehouse, variant, 100, 1);
        var waiting = await Reserve(warehouse, variant, 50, 5);
        var tentative = await Reserve(warehouse, variant, 30, 10, ReservationKind.Tentative);
        Assert.Equal((0m, 50m, 30m), (waiting.QtyReserved, waiting.QtyWaiting, tentative.QtyReserved));
        flows.Flows.Add((variant, new ProjectedFlow(Today.AddDays(7), 40, 0, ProjectedFlowKind.PurchaseOrder, "CF 120", false)));
        flows.Flows.Add((variant, new ProjectedFlow(Today.AddDays(3), 0, 10, ProjectedFlowKind.SalesOrder, "CV 4450", true)));

        var today = Assert.Single(await Send(new GetAvailability(variant)));
        Assert.Equal(("100", "0"), (today.Reserved, today.Available));

        var view = await Send(new GetProjectedAvailability(warehouse, variant, Days: 30));
        Assert.Equal(30, view.Days.Count);
        Assert.Equal("0", view.AvailableToday);
        string At(int day) => view.Days[day].Projected;
        Assert.Equal(("0", "-10", "-60", "-20", "-50", "-50"), (At(0), At(3), At(5), At(7), At(10), At(29)));
        Assert.Equal(Today.AddDays(3), view.FirstNegativeDay);
        Assert.Contains(view.Flows, f => f is { Kind: ProjectedFlowKind.SalesOrder, IsFlagged: true, Reference: "CV 4450" });
        Assert.Contains(view.Flows, f => f.Kind == ProjectedFlowKind.TentativeReservation && f.Outgoing == "30");

        var port = await WithService<IStockLedger, IReadOnlyList<ProjectedAvailabilityDto>>(s =>
            s.GetProjectedAvailabilityAsync(Database.CompanyId, null, warehouse, variant, Today, 30, Ct));
        Assert.Equal(-50m, port[^1].Projected);
    }

    [Fact]
    [Trait("Criteriu", "02.05-S5-A9")]
    [Trait("Category", "Performance")]
    public async Task The_30_day_projection_with_50_requests_and_10_inbounds_is_computed_in_under_300_ms()
    {
        var warehouse = await NewDepot();
        var variant = await Stocked(warehouse, 10);
        for (var i = 0; i < 50; i++)
        {
            await Reserve(warehouse, variant, 5, i % 30, i % 5 == 0 ? ReservationKind.Tentative : ReservationKind.Firm);
        }

        for (var i = 0; i < 10; i++)
        {
            flows.Flows.Add((variant, new ProjectedFlow(Today.AddDays(i * 3), 20, 0, ProjectedFlowKind.PurchaseOrder, $"CF {i}", false)));
        }

        await WithService<ProjectedAvailabilityService, ProjectedCalculation>(s => s.CalculateAsync(Database.CompanyId, warehouse, null, variant, Today, 30, Ct));
        var watch = Stopwatch.StartNew();
        var result = await WithService<ProjectedAvailabilityService, ProjectedCalculation>(s =>
            s.CalculateAsync(Database.CompanyId, warehouse, null, variant, Today, 30, Ct));
        watch.Stop();

        Assert.Equal(30, result.Days.Count);
        Assert.Equal(58, result.Flows.Count);
        Assert.True(watch.ElapsedMilliseconds < 300, $"Proiectatul a durat {watch.ElapsedMilliseconds} ms.");
    }

    [Fact]
    [Trait("Criteriu", "02.05-S5-5.1")]
    public async Task The_public_availability_is_published_only_when_it_changes()
    {
        var warehouse = await NewDepot();
        var variant = await Stocked(warehouse, 10);
        var row = await Send(new GetWarehouse(warehouse));
        var saved = await Send(new SetWarehousePublishesAvailability(warehouse, true, row.RowVersion));
        Task<int> Events() => Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%DisponibilModificat' AND Payload LIKE @V",
            new { V = $"%\"itemVariantId\":{variant},%" });

        Assert.True(await Send(new PublishAvailabilityChanges()) >= 1);
        Assert.Equal(1, await Events());
        await Send(new PublishAvailabilityChanges());
        Assert.Equal(1, await Events());

        await Reserve(warehouse, variant, 4, 1);
        await Send(new PublishAvailabilityChanges());
        Assert.Equal(2, await Events());
        Assert.Equal(6m, await Query<decimal>("SELECT Available FROM inv.PublishedAvailability WHERE WarehouseId = @W AND ItemVariantId = @V",
            new { W = warehouse, V = variant }));

        await Send(new SetWarehousePublishesAvailability(warehouse, false, saved.RowVersion));
        await Send(new PublishAvailabilityChanges());
        Assert.Equal(3, await Events());
        Assert.Equal(0m, await Query<decimal>("SELECT Available FROM inv.PublishedAvailability WHERE WarehouseId = @W AND ItemVariantId = @V",
            new { W = warehouse, V = variant }));
    }
}
