using Erp.Core.Contracts;
using Erp.Inventory.Application;
using Erp.Inventory.Application.Reports;
using Erp.Inventory.Application.Warehouses;
using Erp.Inventory.Contracts;
using Erp.Inventory.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Inventory.Tests.Sql;

/// <summary>
/// Soldurile lunare si rapoartele de stoc pe SQL Server real (02.05, S7 3.1, 3.2): rulajele lunilor bat cu registrul, stocul la o data din soldul
/// lunar + miscari e cel din tot registrul, o miscare retroactiva reface lunile ei, fisa de magazie si stocul pe interval se inchid pe stocul final,
/// iar valorile lipsesc fara Inv.Report.ViewValue.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class StockReportIntegrationTests : InventoryTestBase, IClassFixture<InventoryDatabase>
{
    private static readonly DateOnly Today = BusinessDay.Today(TimeProvider.System);
    private static long nextSource = 7_100_000;

    public StockReportIntegrationTests(InventoryDatabase database) : base(database) =>
        Permissions.UnionWith([InventoryPermissions.ReportView, InventoryPermissions.ReportViewValue]);

    private static long Next() => Interlocked.Increment(ref nextSource);

    private static DateOnly MonthsAgo(int months, int day) => new DateOnly(Today.Year, Today.Month, 1).AddMonths(-months).AddDays(day - 1);

    private static DateOnly EndOf(DateOnly date) => new DateOnly(date.Year, date.Month, 1).AddMonths(1).AddDays(-1);

    private async Task<int> NewDepot() =>
        (await Send(new SaveWarehouse(null, Unique("SR-"), "Gestiune", Database.ClujDepotId, WarehouseKind.Depot, ValuationBasis.Cost, null, null, null, null, 1,
            null, WarehousePurpose.Regular, null))).Id;

    /// <summary>O miscare ca fapt extern (fara limita de antedatare), la data ceruta.</summary>
    private Task<StockPostingResult> Move(DateOnly date, int warehouse, int variant, decimal qty, decimal? cost = null) =>
        InTransaction(sp => sp.GetRequiredService<IStockLedger>().PostAsync(new StockPostingRequest(Database.CompanyId, "test", "TEST", Next(), "T", date, date,
            null, true, [new StockMovementRequest(Next(), 1, qty > 0 ? "LOAD" : "UNLOAD", null, warehouse, variant, qty, qty > 0 ? cost ?? 1m : null, null, null,
                null, null, null, null, null)]), Ct));

    /// <summary>Stocul la sfarsitul zilei calculat direct din tot registrul (fara solduri lunare).</summary>
    private Task<(decimal Qty, decimal Value)> Ledger(int warehouse, int variant, DateOnly date) =>
        Query<(decimal, decimal)>("""
            SELECT ISNULL(SUM(QtyBase), 0), ISNULL(SUM(CostAmount), 0) FROM inv.StockMovement
            WHERE WarehouseId = @W AND ItemVariantId = @V AND MovementDate <= @D
            """, new { W = warehouse, V = variant, D = date.ToDateTime(TimeOnly.MinValue) });

    private async Task<(decimal Qty, decimal Value)> AtDate(int warehouse, int variant, DateOnly date)
    {
        var row = (await Send(new GetStockAtDate(date, warehouse, variant))).SingleOrDefault();
        return row is null ? (0m, 0m) : (decimal.Parse(row.Qty, System.Globalization.CultureInfo.InvariantCulture),
            decimal.Parse(row.Value!, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    [Trait("Criteriu", "02.05-S7-A1")]
    [Trait("Criteriu", "02.05-S7-A2")]
    [Trait("Criteriu", "02.05-S7-A3")]
    public async Task Monthly_balances_match_the_ledger_the_stock_at_any_date_equals_the_full_ledger_and_a_backdated_move_rebuilds_its_months()
    {
        var warehouse = await NewDepot();
        var (_, ids) = await NewItem(Unique("SR"), true, "U");
        var variant = ids[0];
        await Move(MonthsAgo(3, 5), warehouse, variant, 100, 2m);
        await Move(MonthsAgo(2, 10), warehouse, variant, -30);
        await Move(MonthsAgo(1, 15), warehouse, variant, 50, 3m);
        await Move(Today, warehouse, variant, -20);

        Permissions.Add(InventoryPermissions.SettingsManage);
        foreach (var month in new[] { 3, 2, 1 })
        {
            await Send(new BuildMonthlyBalances(EndOf(MonthsAgo(month, 1))));
        }

        // A1: rulajele fiecarei luni construite sunt suma miscarilor lunii; soldul final = initial + intrari − iesiri (si CHECK-ul tabelului).
        Assert.Equal(0, await Query<int>("""
            SELECT COUNT(*) FROM inv.StockMonthlyBalance AS b
            OUTER APPLY (SELECT SUM(CASE WHEN m.QtyBase > 0 THEN m.QtyBase ELSE 0 END) AS InQty, SUM(CASE WHEN m.QtyBase < 0 THEN -m.QtyBase ELSE 0 END) AS OutQty,
                                SUM(CASE WHEN m.QtyBase > 0 THEN m.CostAmount ELSE 0 END) AS InValue, SUM(CASE WHEN m.QtyBase < 0 THEN -m.CostAmount ELSE 0 END) AS OutValue
                         FROM inv.StockMovement AS m
                         WHERE m.WarehouseId = b.WarehouseId AND m.ItemVariantId = b.ItemVariantId AND ISNULL(m.LotId, 0) = b.LotKey
                           AND m.MovementDate BETWEEN DATEFROMPARTS(YEAR(b.PeriodEnd), MONTH(b.PeriodEnd), 1) AND b.PeriodEnd) AS m
            WHERE b.WarehouseId = @W AND (b.InQty <> ISNULL(m.InQty, 0) OR b.OutQty <> ISNULL(m.OutQty, 0) OR b.InValue <> ISNULL(m.InValue, 0)
                OR b.OutValue <> ISNULL(m.OutValue, 0))
            """, new { W = warehouse }));
        Assert.Equal(3, await Query<int>("SELECT COUNT(*) FROM inv.StockMonthlyBalance WHERE WarehouseId = @W", new { W = warehouse }));

        // A2: la orice data, soldul lunar + miscarile de dupa = tot registrul.
        var dates = new[] { MonthsAgo(3, 4), MonthsAgo(3, 5), EndOf(MonthsAgo(3, 1)), MonthsAgo(2, 20), MonthsAgo(1, 14), MonthsAgo(1, 15), Today };
        foreach (var date in dates)
        {
            Assert.Equal(await Ledger(warehouse, variant, date), await AtDate(warehouse, variant, date));
        }

        // A3: o miscare retroactiva in luna a doua reface luna ei si urmatoarele, nu si pe cea dinainte.
        await Move(MonthsAgo(2, 12), warehouse, variant, -5);
        Assert.Equal((false, true, true), (await Stale(EndOf(MonthsAgo(3, 1))), await Stale(EndOf(MonthsAgo(2, 1))), await Stale(EndOf(MonthsAgo(1, 1)))));
        foreach (var date in dates)
        {
            Assert.Equal(await Ledger(warehouse, variant, date), await AtDate(warehouse, variant, date));
        }

        var rebuilt = await Send(new BuildMonthlyBalances(null));
        Assert.Equal([EndOf(MonthsAgo(2, 1)), EndOf(MonthsAgo(1, 1))], rebuilt.Select(r => r.PeriodEnd));
        Assert.Equal(65m, await Query<decimal>("SELECT ClosingQty FROM inv.StockMonthlyBalance WHERE WarehouseId = @W AND PeriodEnd = @P",
            new { W = warehouse, P = EndOf(MonthsAgo(2, 1)).ToDateTime(TimeOnly.MinValue) }));
        foreach (var date in dates)
        {
            Assert.Equal(await Ledger(warehouse, variant, date), await AtDate(warehouse, variant, date));
        }
    }

    private Task<bool> Stale(DateOnly periodEnd) =>
        Query<bool>("SELECT IsStale FROM inv.StockMonthlyPeriod WHERE CompanyId = @C AND PeriodEnd = @P",
            new { C = Database.CompanyId, P = periodEnd.ToDateTime(TimeOnly.MinValue) });

    [Fact]
    [Trait("Criteriu", "02.05-S7-A11")]
    [Trait("Criteriu", "02.05-S7-A9")]
    public async Task The_stock_card_and_the_interval_close_on_the_final_stock_and_values_need_the_view_value_right()
    {
        var warehouse = await NewDepot();
        var (_, ids) = await NewItem(Unique("SC"), true, "U");
        var variant = ids[0];
        var from = MonthsAgo(1, 1);
        await Move(MonthsAgo(2, 3), warehouse, variant, 40, 2m);
        await Move(MonthsAgo(1, 2), warehouse, variant, 10, 2.5m);
        await Move(MonthsAgo(1, 9), warehouse, variant, -15);
        await Move(Today, warehouse, variant, -5);

        var card = await Send(new GetStockCard(warehouse, variant, from, Today));
        Assert.Equal(("40", "80"), (card.OpeningQty, card.OpeningValue));
        Assert.Equal(3, card.Rows.Count);
        Assert.Equal(["50", "35", "30"], card.Rows.Select(r => r.BalanceQty));
        var final = await AtDate(warehouse, variant, Today);
        Assert.Equal((Quantity.Format(final.Qty), Quantity.Format(final.Value)), (card.ClosingQty, card.ClosingValue));

        var interval = Assert.Single(await Send(new GetStockInterval(from, Today, warehouse)));
        Assert.Equal(("40", "10", "20", "30"), (interval.OpeningQty, interval.InQty, interval.OutQty, interval.ClosingQty));
        Assert.Equal(card.ClosingValue, interval.ClosingValue);
        var balance = Assert.Single(await Send(new GetStockInterval(from, Today, warehouse, Level: 1)));
        Assert.Equal((null, "30"), (balance.ItemVariantId, balance.ClosingQty));

        Permissions.Remove(InventoryPermissions.ReportViewValue);
        var quantities = await Send(new GetStockCard(warehouse, variant, from, Today));
        Assert.True(quantities.OpeningValue is null && quantities.ClosingValue is null && quantities.Rows.All(r => r.Value is null && r.UnitCost is null
            && r.BalanceValue is null));
        Assert.Equal("30", quantities.ClosingQty);
        Assert.Null(Assert.Single(await Send(new GetStockAtDate(Today, warehouse, variant))).Value);
        Assert.Null(Assert.Single(await Send(new GetStockInterval(from, Today, warehouse))).ClosingValue);

        Permissions.Remove(InventoryPermissions.ReportView);
        Assert.Equal(CoreErrorCodes.Forbidden, (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new GetStockAtDate(Today, warehouse)))).Code);
    }
}
