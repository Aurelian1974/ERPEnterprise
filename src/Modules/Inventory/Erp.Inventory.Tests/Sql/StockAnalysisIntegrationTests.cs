using Erp.Core.Contracts;
using Erp.Inventory.Application;
using Erp.Inventory.Application.Items;
using Erp.Inventory.Application.Reports;
using Erp.Inventory.Application.Warehouses;
using Erp.Inventory.Contracts;
using Erp.Inventory.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Inventory.Tests.Sql;

/// <summary>
/// Vechimea stocului, propunerea de depreciere, stocul sub minim si rotatia pe SQL Server real (02.05, S7 3.1, 3.4, 3.5): straturile FIFO ramase pe
/// intervale, aproximarea CMP din intrarile cele mai noi, „fara miscare”, aprobarea o singura data cu evenimentul catre C2, cantitatea propusa pana
/// la maxim cu evenimentul catre Achizitii, rotatiile si zilele de stoc.
/// </summary>
[Trait("Category", "Integration")]
public sealed class StockAnalysisIntegrationTests : InventoryTestBase, IClassFixture<InventoryDatabase>
{
    private static readonly DateOnly Today = BusinessDay.Today(TimeProvider.System);
    private static long nextSource = 7_300_000;

    public StockAnalysisIntegrationTests(InventoryDatabase database) : base(database) =>
        Permissions.UnionWith([InventoryPermissions.ReportView, InventoryPermissions.ReportViewValue, InventoryPermissions.DepreciationApprove,
            InventoryPermissions.SettingsManage]);

    private static long Next() => Interlocked.Increment(ref nextSource);

    private async Task<int> NewDepot() =>
        (await Send(new SaveWarehouse(null, Unique("SA-"), "Gestiune", Database.ClujDepotId, WarehouseKind.Depot, ValuationBasis.Cost, null, null, null, null, 1,
            null, WarehousePurpose.Regular, null))).Id;

    private async Task<(int Item, int Variant)> Variant(ValuationMethod method)
    {
        var (item, variants) = await NewItem(Unique("SA"), true, "U");
        await Send(new SaveItemStockSettings(item, null, method, TrackingMode.None, null, null, null, false, null));
        return (item, variants[0]);
    }

    private Task<StockPostingResult> Move(DateOnly date, int warehouse, int variant, decimal qty, decimal? cost = null) =>
        InTransaction(sp => sp.GetRequiredService<IStockLedger>().PostAsync(new StockPostingRequest(Database.CompanyId, "test", "TEST", Next(), "T", date, date,
            null, true, [new StockMovementRequest(Next(), 1, qty > 0 ? "LOAD" : "UNLOAD", null, warehouse, variant, qty, qty > 0 ? cost ?? 1m : null, null, null,
                null, null, null, null, null)]), Ct));

    [Fact]
    public async Task Fifo_layers_fall_into_their_age_buckets_and_the_approved_proposal_goes_to_accounting_once()
    {
        var depot = await NewDepot();
        var (_, variant) = await Variant(ValuationMethod.Fifo);
        await Move(Today.AddDays(-400), depot, variant, 10, 1);
        await Move(Today.AddDays(-200), depot, variant, 10, 2);
        await Move(Today.AddDays(-10), depot, variant, 10, 3);
        await Move(Today.AddDays(-5), depot, variant, -15);

        var aging = await Send(new GetStockAging(depot));
        var row = Assert.Single(aging.Rows);
        Assert.Equal(("15", "40"), (row.Qty, row.Value));
        Assert.Equal([((short)0, "10", "30"), ((short)181, "5", "10")], row.Buckets.Select(b => (b.FromDays, b.Qty, b.Value!)));
        Assert.Equal(Today.AddDays(-200), row.OldestDate);
        Assert.False(row.IsNoMovement);
        Assert.Equal("2", row.ProposedDepreciation);

        var proposal = await Send(new CreateDepreciationProposal(depot));
        var line = Assert.Single(proposal.Lines);
        Assert.Equal(((short)181, "5", "10", "20", "2", "Vechime 181–365 zile"), (line.FromDays, line.Qty, line.Value, line.Percent, line.Amount, line.Reason));

        var approved = await Send(new ApproveDepreciationProposal(proposal.Id, proposal.RowVersion));
        Assert.Equal(2, approved.Status);
        Assert.Equal(1, await Query<int>("""
            SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%.PropunereDepreciere' AND Payload LIKE @P AND Payload LIKE N'%"sourceKind":2%'
            """, new { P = $"%\"sourceId\":{proposal.Id},%" }));
        var again = await Assert.ThrowsAsync<ErpException>(() => Send(new ApproveDepreciationProposal(proposal.Id, approved.RowVersion)));
        Assert.Equal("INV_DEPRECIATION_ALREADY_DECIDED", again.Code);
    }

    [Fact]
    public async Task Weighted_average_stock_is_aged_from_the_newest_receipts_and_old_unsold_stock_has_no_movement()
    {
        var depot = await NewDepot();
        var (_, sold) = await Variant(ValuationMethod.WeightedAverage);
        var (_, idle) = await Variant(ValuationMethod.WeightedAverage);
        await Move(Today.AddDays(-400), depot, sold, 10, 1);
        await Move(Today.AddDays(-10), depot, sold, 10, 3);
        await Move(Today.AddDays(-5), depot, sold, -12);
        await Move(Today.AddDays(-300), depot, idle, 4, 5);

        var aging = await Send(new GetStockAging(depot));
        var s = aging.Rows.Single(r => r.ItemVariantId == sold);
        Assert.Equal([((short)0, "8")], s.Buckets.Select(b => (b.FromDays, b.Qty)));
        Assert.Equal(s.Value, s.Buckets.Single().Value);
        Assert.False(s.IsNoMovement);
        var i = aging.Rows.Single(r => r.ItemVariantId == idle);
        Assert.True(i.IsNoMovement);
        Assert.Equal([((short)181, "4", "20")], i.Buckets.Select(b => (b.FromDays, b.Qty, b.Value!)));
        Assert.Equal([idle], (await Send(new GetStockAging(depot, NoMovementOnly: true))).Rows.Select(r => r.ItemVariantId));
    }

    [Fact]
    public async Task Stock_below_minimum_proposes_the_quantity_up_to_maximum_and_sends_it_to_purchasing()
    {
        var depot = await NewDepot();
        var (item, variant) = await Variant(ValuationMethod.Fifo);
        await Send(new SaveItemWarehouseSettings(null, depot, item, null, "10", "50", null, null, false, false, true, null));
        await Move(Today.AddDays(-1), depot, variant, 4, 1);

        var row = Assert.Single(await Send(new GetStockBelowMin(depot)));
        Assert.Equal((variant, "4", "10", "50", "46", Today), (row.ItemVariantId, row.Available, row.MinQty, row.MaxQty, row.ProposedQty, row.NeededDate));

        Assert.Equal(1, await Send(new SendReplenishmentProposal([new ReplenishmentProposalInput(depot, variant, row.ProposedQty, row.NeededDate)])));
        Assert.Equal(1, await Query<int>("""
            SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%.PropunereAprovizionare' AND Payload LIKE @P
            """, new { P = $"%\"itemVariantId\":{variant},%" }));

        await Move(Today, depot, variant, 20, 1);
        Assert.Empty(await Send(new GetStockBelowMin(depot)));
    }

    [Fact]
    public async Task Rotation_is_consumption_over_average_stock_and_days_of_stock_follow_from_it()
    {
        var depot = await NewDepot();
        var (_, variant) = await Variant(ValuationMethod.Fifo);
        await Move(Today.AddDays(-20), depot, variant, 10, 10);
        await Move(Today.AddDays(-10), depot, variant, -5);

        var row = Assert.Single(await Send(new GetStockRotation(Today.AddDays(-30), Today, 1, depot)));
        Assert.Equal(("0", "50", "25", "50", "2", "15.5"), (row.OpeningValue, row.ClosingValue, row.AverageValue, row.ConsumedValue, row.Rotations,
            row.DaysOfStock));
        Assert.Equal("5", row.ConsumedQty);
        var byWarehouse = Assert.Single(await Send(new GetStockRotation(Today.AddDays(-30), Today, 3, depot)));
        Assert.Equal((depot, "2"), (byWarehouse.Id!.Value, byWarehouse.Rotations));
    }

    [Fact]
    [Trait("Criteriu", "02.05-S7-A10")]
    public async Task Stock_settings_save_the_report_and_count_settings_and_the_audit_keeps_the_old_and_new_values()
    {
        Permissions.Add(InventoryPermissions.WarehouseView);
        var before = await Send(new Application.Settings.GetStockSettings());
        Assert.NotNull(before.Extras);
        var changed = before.Extras! with { CountBlind = !before.Extras!.CountBlind, ReconciliationTime = "03:30", NoMovementDays = 90 };
        await Send(new Application.Settings.SaveStockSettings(before.DefaultValuationMethod, before.DefaultNegativeStockPolicy, before.RequireCountOnHandover,
            before.BackdatingDays, before.BackdatingWithRight, before.TransferMode, before.CostRecalcScope, before.LandedCostAllocation, before.ExpiryPickRule,
            before.ExpiryWarningDays, before.ReservationExpiryDays, before.CountFreezeMode, before.RowVersion, before.AutoAllocateWaiting,
            before.ReservationWarnDays, changed));

        var after = await Send(new Application.Settings.GetStockSettings());
        Assert.Equal(changed, after.Extras);
        var audit = await Query<string>("""
            SELECT TOP (1) Changes FROM core.AuditEntry WHERE Action = N'Inv.StockSettings.Save' AND CompanyId = @C ORDER BY Id DESC
            """, new { C = Database.CompanyId });
        Assert.Contains("\"noMovementDays\":180", audit, StringComparison.Ordinal);
        Assert.Contains("\"noMovementDays\":90", audit, StringComparison.Ordinal);

        // Fara Extras, setarile S4/S6/S7 raman neschimbate.
        await Send(new Application.Settings.SaveStockSettings(after.DefaultValuationMethod, after.DefaultNegativeStockPolicy, after.RequireCountOnHandover,
            after.BackdatingDays, after.BackdatingWithRight, after.TransferMode, after.CostRecalcScope, after.LandedCostAllocation, after.ExpiryPickRule,
            after.ExpiryWarningDays, after.ReservationExpiryDays, after.CountFreezeMode, after.RowVersion, after.AutoAllocateWaiting, after.ReservationWarnDays));
        var kept = await Send(new Application.Settings.GetStockSettings());
        Assert.Equal(changed, kept.Extras);
        await Send(new Application.Settings.SaveStockSettings(kept.DefaultValuationMethod, kept.DefaultNegativeStockPolicy, kept.RequireCountOnHandover,
            kept.BackdatingDays, kept.BackdatingWithRight, kept.TransferMode, kept.CostRecalcScope, kept.LandedCostAllocation, kept.ExpiryPickRule,
            kept.ExpiryWarningDays, kept.ReservationExpiryDays, kept.CountFreezeMode, kept.RowVersion, kept.AutoAllocateWaiting, kept.ReservationWarnDays,
            before.Extras));
    }

    [Fact]
    public async Task Aging_buckets_start_at_zero_and_each_one_ends_before_the_next()
    {
        try
        {
            var saved = await Send(new SaveAgingBuckets([new AgingBucketInput(0, 0), new AgingBucketInput(30, 10)]));
            Assert.Equal([((short)0, (short?)29, 0m), ((short)30, null, 10m)], saved.Select(b => (b.FromDays, b.ToDays, b.DepreciationPct)));
            await Assert.ThrowsAnyAsync<Exception>(() => Send(new SaveAgingBuckets([new AgingBucketInput(30, 10)])));
        }
        finally
        {
            await Send(new SaveAgingBuckets([new AgingBucketInput(0, 0), new AgingBucketInput(91, 0), new AgingBucketInput(181, 20), new AgingBucketInput(366, 50)]));
        }
    }

    [Fact]
    [Trait("Criteriu", "02.01-A10")]
    [Trait("Regula", "NET-14")]
    public async Task The_value_of_a_weighted_average_piece_follows_the_rounding_mode_of_the_company()
    {
        // inv.usp_StockAging_Report, valoarea unei bucati la CMP (R112): core.fn_RoundAmount(OnHandValue * Qty / OnHand).
        // Date: 2 bucati la 0,05 acum 400 de zile (0,10) si 2 bucati la 0,075 acum 10 zile (0,15), fara iesiri: stoc 4, valoare 0,25. Fiecare intrare
        // e o bucata de 2: 0,25 x 2 / 4 = 0,125, jumatate exacta de ban cu cifra dinainte para (2): 0,13 pe modul implicit, 0,12 pe modul 0.
        // Ce nu acopera bucatile merge la cea mai noua: implicit 0,25 - 0,26 = -0,01 (intervalul 0: 0,12; intervalul 366: 0,13), pe modul 0
        // 0,25 - 0,24 = +0,01 (intervalul 0: 0,13; intervalul 366: 0,12). Totalul cheii ramane 0,25.
        // Tipuri: OnHandValue decimal(19,2) x Qty decimal(38,6) (CASE peste suma cumulata) = decimal(38,6); impartit la OnHand decimal(19,6) =
        // decimal(38,6); 0,25 x 2 = 0,500000 si 0,500000 / 4 = 0,125000 sunt exacte, deci 0,125 ajunge intreg in @Value decimal(28,10).
        // Raportul nu schimba starea: aceleasi date, citite pe ambele moduri.
        var depot = await NewDepot();
        var (_, variant) = await Variant(ValuationMethod.WeightedAverage);
        await Move(Today.AddDays(-400), depot, variant, 2, 0.05m);
        await Move(Today.AddDays(-10), depot, variant, 2, 0.075m);
        // Presupunerile calculului, din baza: stocul si valoarea cheii.
        Assert.Equal((4m, 0.25m), await Query<(decimal, decimal)>(
            "SELECT SUM(QtyOnHand), SUM(CostOnHand) FROM inv.Stock WHERE WarehouseId = @W AND ItemVariantId = @V", new { W = depot, V = variant }));

        async Task<List<(short FromDays, string Qty, string Value)>> Buckets()
        {
            var row = Assert.Single((await Send(new GetStockAging(depot))).Rows);
            Assert.Equal(("4", "0.25"), (row.Qty, row.Value));
            return [.. row.Buckets.OrderBy(b => b.FromDays).Select(b => (b.FromDays, b.Qty, b.Value!))];
        }

        Assert.Equal([((short)0, "2", "0.12"), ((short)366, "2", "0.13")], await Buckets());

        await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.ToEven);
        try
        {
            Assert.Equal([((short)0, "2", "0.13"), ((short)366, "2", "0.12")], await Buckets());
        }
        finally
        {
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.AwayFromZero);
        }
    }

    [Fact]
    [Trait("Criteriu", "02.01-A10")]
    [Trait("Regula", "NET-14")]
    public async Task The_value_of_a_weighted_average_piece_reaches_the_rounding_with_the_decimals_after_the_sixth()
    {
        // inv.usp_StockAging_Report, valoarea unei bucati la CMP (R112, G98). Expresia veche, OnHandValue decimal(19,2) x Qty decimal(38,6) / OnHand
        // decimal(19,6), avea tipul decimal(38,6): catul era taiat la 6 zecimale. Cea noua, ISNULL(TRY_CAST(OnHandValue AS decimal(13,2)) *
        // TRY_CAST(Qty AS decimal(16,6)) / OnHand, ...), e decimal(38,10) si ajunge intreaga in @Value decimal(28,10).
        // Date: 100,001 bucati la 0,0001 acum 400 de zile (0,0100001 -> 0,01) si 199,999 bucati la 0,0001 acum 10 zile (0,0199999 -> 0,02), fara
        // iesiri: stoc 300, valoare 0,03. Bucata veche: 0,03 x 100,001 / 300 = 0,0100001 (taiat la 6 zecimale: 0,010000); bucata noua:
        // 0,03 x 199,999 / 300 = 0,0199999. Modul 1: 0,01 si 0,02, fara rest. Modul 4 (in sus, rest sub jumatate de ban la bucata veche): 0,02 si
        // 0,02, iar ce depaseste valoarea cheii (0,03 - 0,04 = -0,01) merge la cea mai noua: intervalul 366 are 0,02, intervalul 0 are 0,01.
        // Cu catul taiat, modul 4 ar da 0,01 si 0,02, ca modul implicit. Raportul nu schimba starea: aceleasi date, citite pe ambele moduri.
        var depot = await NewDepot();
        var (_, variant) = await Variant(ValuationMethod.WeightedAverage);
        await Move(Today.AddDays(-400), depot, variant, 100.001m, 0.0001m);
        await Move(Today.AddDays(-10), depot, variant, 199.999m, 0.0001m);
        // Presupunerile calculului, din baza: stocul si valoarea cheii.
        Assert.Equal((300m, 0.03m), await Query<(decimal, decimal)>(
            "SELECT SUM(QtyOnHand), SUM(CostOnHand) FROM inv.Stock WHERE WarehouseId = @W AND ItemVariantId = @V", new { W = depot, V = variant }));

        async Task<List<(short FromDays, string Qty, string Value)>> Buckets()
        {
            var row = Assert.Single((await Send(new GetStockAging(depot))).Rows);
            Assert.Equal(("300", "0.03"), (row.Qty, row.Value));
            return [.. row.Buckets.OrderBy(b => b.FromDays).Select(b => (b.FromDays, b.Qty, b.Value!))];
        }

        Assert.Equal([((short)0, "199.999", "0.02"), ((short)366, "100.001", "0.01")], await Buckets());

        await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.ToPositiveInfinity);
        try
        {
            Assert.Equal([((short)0, "199.999", "0.01"), ((short)366, "100.001", "0.02")], await Buckets());
        }
        finally
        {
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.AwayFromZero);
        }
    }
}
