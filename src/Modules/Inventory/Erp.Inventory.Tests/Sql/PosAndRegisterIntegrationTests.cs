using Erp.Core.Contracts;
using Erp.Inventory.Application.Movements;
using Erp.Inventory.Application.Warehouses;
using Erp.Inventory.Contracts;
using Erp.Inventory.Domain;
using Erp.Inventory.Infrastructure.Events;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Inventory.Tests.Sql;

/// <summary>Bonurile POS sincronizate (02.05, S2 4.7) si registrul de miscari cu soldul dupa fiecare miscare (S2 10; macheta s2-05).</summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class PosAndRegisterIntegrationTests(InventoryDatabase database) : InventoryTestBase(database), IClassFixture<InventoryDatabase>
{
    private static readonly DateOnly Today = BusinessDay.Today(TimeProvider.System);

    private async Task<int> NewStore() =>
        (await Send(new SaveWarehouse(null, Unique("MAG-"), "Magazin", Database.ClujStoreId, WarehouseKind.Store, ValuationBasis.Cost, null, null, null, null, 1,
            null, WarehousePurpose.Regular, null))).Id;

    private Task Sync(BonuriPOSSincronizate evt) =>
        InTransaction(sp => new PostPosReceipts(sp.GetRequiredService<IStockLedger>(), sp.GetRequiredService<IPeriodLock>()).HandleAsync(evt, Ct));

    [Fact]
    [Trait("Criteriu", "02.05-S2-A9")]
    public async Task Synced_receipts_on_zero_stock_are_forced_negative_and_a_replay_does_not_double_them()
    {
        var store = await NewStore();
        var (_, variants) = await NewItem(Unique("POS"), true, "U");
        var evt = new BonuriPOSSincronizate(7, [
            new PosReceipt(900001, "BF-1", Today.AddDays(-20), store, null, [new PosReceiptLine(9000011, variants[0], 3)]),
            new PosReceipt(900002, "BF-2", Today.AddDays(-19), store, null, [new PosReceiptLine(9000021, variants[0], -1)]),
        ]) { CompanyId = Database.CompanyId };

        await Sync(evt);
        await Sync(evt);

        Assert.Equal(-2m, await Query<decimal>("SELECT QtyOnHand FROM inv.Stock WHERE WarehouseId = @W AND ItemVariantId = @V", new { W = store, V = variants[0] }));
        Assert.Equal(2, await Query<int>("SELECT COUNT(*) FROM inv.StockMovement WHERE SourceModule = 'pos' AND WarehouseId = @W", new { W = store }));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM inv.StockMovement WHERE SourceModule = 'pos' AND WarehouseId = @W AND IsForcedNegative = 1",
            new { W = store }));
    }

    [Fact]
    [Trait("Criteriu", "02.05-S2-10")]
    public async Task The_register_shows_the_movements_in_posting_order_with_the_balance_after_each_one()
    {
        var store = await NewStore();
        var (_, variants) = await NewItem(Unique("REG"), true, "U");
        foreach (var (date, qty, type) in new[] { (Today.AddDays(-3), 10m, "LOAD"), (Today.AddDays(-2), -4m, "UNLOAD"), (Today.AddDays(-1), 5m, "LOAD") })
        {
            await InTransaction(sp => sp.GetRequiredService<IStockLedger>().PostAsync(new StockPostingRequest(Database.CompanyId, "test", "TEST",
                Random.Shared.NextInt64(1, long.MaxValue / 2), "T", date, date, null, false,
                [new StockMovementRequest(Random.Shared.NextInt64(1, long.MaxValue / 2), 1, type, null, store, variants[0], qty, qty > 0 ? 2 : null, null, null, null,
                    null, null, null, null)]), Ct));
        }

        var page = await Send(new GetStockMovements(store, variants[0]));
        Assert.Equal(["10", "6", "11"], page.Select(m => m.BalanceQty));
        var next = await Send(new GetStockMovements(store, variants[0], AfterSeq: page[0].PostingSeq, Top: 1));
        Assert.Equal(page[1].Id, Assert.Single(next).Id);
        var option = Assert.Single(await Send(new SearchStockVariants(page[0].VariantCode, store)));
        Assert.Equal((variants[0], "11"), (option.Id, option.OnHand));
    }

    [Fact]
    [Trait("Criteriu", "SQL-25")]
    public async Task The_variant_search_matches_every_word_in_any_order_without_case_or_diacritics()
    {
        var code = Unique("ATA");
        var (_, variants) = await NewItem(code, true, "V05A", "V05B", "V025");
        await Execute("""
            UPDATE core.ItemVariant SET Name = CASE Id WHEN @A THEN N'Ață colorată PermaCore Verde 0.5 100' WHEN @B THEN N'Ață colorată PermaCore Verde 0.5 150'
                ELSE N'Ață colorată PermaCore Verde 0.25 100' END
            WHERE Id IN (@A, @B, @C);
            """, new { A = variants[0], B = variants[1], C = variants[2] });

        var found = await Send(new SearchStockVariants($"perma VERDE 0.5 {code.ToLowerInvariant()}"));
        Assert.Equal([variants[0], variants[1]], found.Select(v => v.Id).Order());
        Assert.Equal(3, (await Send(new SearchStockVariants($"ata colorata {code}"))).Count);
        Assert.Empty(await Send(new SearchStockVariants($"perma rosu {code}")));
    }
}
