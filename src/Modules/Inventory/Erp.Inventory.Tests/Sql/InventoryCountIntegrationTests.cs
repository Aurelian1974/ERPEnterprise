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
/// Numararea de inventar pe SQL Server real (02.05, S6 3.1–3.4): comisia, suprapunerea perimetrelor, blocarea gestiunii sau inghetarea articolelor,
/// numararea oarba, renumararea peste toleranta, seriile duplicate sau din alta gestiune si retrimiterea idempotenta a liniilor.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class InventoryCountIntegrationTests : InventoryTestBase, IClassFixture<InventoryDatabase>
{
    private static readonly DateOnly Today = BusinessDay.Today(TimeProvider.System);
    private static long nextSource = 6_100_000;

    public InventoryCountIntegrationTests(InventoryDatabase database) : base(database) =>
        Permissions.UnionWith([InventoryPermissions.CountView, InventoryPermissions.CountManage, InventoryPermissions.CountEnter,
            InventoryPermissions.CountViewBook]);

    private static long Next() => Interlocked.Increment(ref nextSource);

    private async Task<int> NewDepot() =>
        (await Send(new SaveWarehouse(null, Unique("IC-"), "Gestiune", Database.ClujDepotId, WarehouseKind.Depot, ValuationBasis.Cost, null, null, null, null, 1,
            null, WarehousePurpose.Regular, null))).Id;

    private static StockMovementRequest Line(string type, int warehouse, int variant, decimal qty, string? serial = null) =>
        new(Next(), 1, type, null, warehouse, variant, qty, qty > 0 ? 1m : null, null, null, null, null, null, null, null) { NewSerialNo = serial };

    private Task<StockPostingResult> Post(bool external, params StockMovementRequest[] lines) =>
        InTransaction(sp => sp.GetRequiredService<IStockLedger>().PostAsync(new StockPostingRequest(Database.CompanyId, "test", "TEST", Next(), "T", Today, Today,
            null, external, lines), Ct));

    private async Task<int> Stocked(int warehouse, decimal qty)
    {
        var (_, ids) = await NewItem(Unique("IC"), true, "U");
        await Post(false, Line("LOAD", warehouse, ids[0], qty));
        return ids[0];
    }

    /// <summary>Ciorna cu comisia completa (presedinte si membru), gata de pornire.</summary>
    private async Task<InventoryCountSaved> Draft(int warehouse, CountFreezeMode freeze, bool blind = true, InventoryCountType type = InventoryCountType.Periodic,
        params int[] scopeVariants)
    {
        var draft = await Send(new SaveInventoryCount(null, warehouse, null, type, scopeVariants.Length == 0 ? (byte)1 : (byte)2, freeze, blind, null, null, null,
            null, scopeVariants.Select(v => new InventoryScopeItem(null, v, null)).ToList(), null));
        return await Send(new SaveInventoryCommission(draft.Id, [new CommissionMemberInput(await NewEmployee("Ana", "Pop"), 1),
            new CommissionMemberInput(await NewEmployee("Ion", "Rus"), 2)]));
    }

    private async Task<CountStarted> Started(int warehouse, CountFreezeMode freeze, bool blind = true, params int[] scopeVariants)
    {
        var draft = await Draft(warehouse, freeze, blind, InventoryCountType.Periodic, scopeVariants);
        return await Send(new StartInventoryCount(draft.Id, "Declar că toate documentele sunt predate.", draft.RowVersion));
    }

    private Task<CountLineRecorded> Count(long id, int variant, string qty, byte round = 1, string? serial = null, bool zero = false, string? client = null) =>
        Send(new RecordCountLine(id, 1, client ?? Guid.NewGuid().ToString("N"), round, variant, null, null, null, false, null, serial, null, qty, zero, null));

    private async Task<byte[]> Version(long id) => (await Send(new GetInventoryCount(id))).RowVersion;

    [Fact]
    [Trait("Criteriu", "02.05-S6-A2")]
    public async Task A_count_needs_a_commission_and_a_decision_and_cannot_overlap_an_open_count_of_the_same_warehouse()
    {
        var warehouse = await NewDepot();
        var variant = await Stocked(warehouse, 10);

        var bare = await Send(new SaveInventoryCount(null, warehouse, null, InventoryCountType.Periodic, 1, CountFreezeMode.None, true, null, null, null, null, [],
            null));
        Assert.Equal("INV_COUNT_COMMISSION_INVALID", (await Assert.ThrowsAsync<ErpException>(() =>
            Send(new StartInventoryCount(bare.Id, null, bare.RowVersion)))).Code);
        var annual = await Draft(warehouse, CountFreezeMode.None, true, InventoryCountType.Annual);
        Assert.Equal("INV_COUNT_ATTACHMENT_REQUIRED", (await Assert.ThrowsAsync<ErpException>(() =>
            Send(new StartInventoryCount(annual.Id, null, annual.RowVersion)))).Code);

        var first = await Started(warehouse, CountFreezeMode.None);
        Assert.Equal((1, 1), (first.SnapshotKeys, first.Lists));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%InventarPornit' AND Payload LIKE @P",
            new { P = $"%\"inventoryCountId\":{first.Id},%" }));

        var second = await Draft(warehouse, CountFreezeMode.ScopeItems, true, InventoryCountType.Periodic, variant);
        Assert.Equal("INV_COUNT_SCOPE_OVERLAP", (await Assert.ThrowsAsync<ErpException>(() =>
            Send(new StartInventoryCount(second.Id, null, second.RowVersion)))).Code);
        await Send(new CancelInventoryCount(first.Id, "test", await Version(first.Id)));
        var restarted = await Send(new StartInventoryCount(second.Id, null, second.RowVersion));
        Assert.Equal([variant], restarted.ScopeItemVariantIds);
    }

    [Fact]
    [Trait("Criteriu", "02.05-S6-A3")]
    public async Task Mode_one_blocks_the_warehouse_and_mode_two_freezes_only_the_scope_items_but_not_external_facts()
    {
        var warehouse = await NewDepot();
        var frozen = await Stocked(warehouse, 10);
        var free = await Stocked(warehouse, 10);

        var whole = await Started(warehouse, CountFreezeMode.Warehouse);
        Assert.True(await Query<bool>("SELECT IsBlocked FROM inv.Warehouse WHERE Id = @Id", new { Id = warehouse }));
        Assert.Equal("INV_WAREHOUSE_BLOCKED", (await Assert.ThrowsAsync<ErpException>(() => Post(false, Line("UNLOAD", warehouse, free, -1)))).Code);
        await Send(new CancelInventoryCount(whole.Id, "Pornit din greșeală", await Version(whole.Id)));
        Assert.False(await Query<bool>("SELECT IsBlocked FROM inv.Warehouse WHERE Id = @Id", new { Id = warehouse }));

        await Started(warehouse, CountFreezeMode.ScopeItems, true, frozen);
        Assert.Equal("INV_COUNT_ITEM_FROZEN", (await Assert.ThrowsAsync<ErpException>(() => Post(false, Line("UNLOAD", warehouse, frozen, -1)))).Code);
        await Post(false, Line("UNLOAD", warehouse, free, -1));
        await Post(true, Line("UNLOAD", warehouse, frozen, -1));
        Assert.True(await WithService<IInventoryCountQuery, bool>(q => q.IsKeyFrozenAsync(warehouse, frozen, Ct)));
        Assert.False(await WithService<IInventoryCountQuery, bool>(q => q.IsKeyFrozenAsync(warehouse, free, Ct)));
    }

    [Fact]
    [Trait("Criteriu", "02.05-S6-A4")]
    [Trait("Criteriu", "02.05-S6-A5")]
    public async Task A_blind_count_hides_the_book_and_a_difference_over_tolerance_needs_a_recount_before_closing()
    {
        var warehouse = await NewDepot();
        var paint = await Stocked(warehouse, 960);
        var brush = await Stocked(warehouse, 10);
        var count = await Started(warehouse, CountFreezeMode.None);

        await Count(count.Id, paint, "936");
        Assert.Equal("INV_COUNT_LINES_INCOMPLETE", (await Assert.ThrowsAsync<ErpException>(() =>
            Send(new CloseCounting(count.Id, count.RowVersion)))).Code);
        await Count(count.Id, brush, "10");

        Permissions.Remove(InventoryPermissions.CountViewBook);
        var blind = (await Send(new GetInventoryListLines(count.Id, 1))).Single(l => l.ItemVariantId == paint);
        Assert.Equal((null, null, (byte?)2, null), (blind.BookQty, blind.Round1, blind.RecountRound, blind.FinalQty));
        Permissions.Add(InventoryPermissions.CountViewBook);
        var open = (await Send(new GetInventoryListLines(count.Id, 1))).Single(l => l.ItemVariantId == paint);
        Assert.Equal(("960", "936", (byte?)2), (open.BookQty, open.Round1, open.RecountRound));

        Assert.Equal("INV_COUNT_RECOUNT_PENDING", (await Assert.ThrowsAsync<ErpException>(() =>
            Send(new CloseCounting(count.Id, count.RowVersion)))).Code);
        await Count(count.Id, paint, "936", round: 2);
        var closed = await Send(new CloseCounting(count.Id, count.RowVersion));

        Assert.Equal((1, "0", "24"), (closed.DifferenceLines, closed.PlusValue, closed.MinusValue));
        var difference = Assert.Single(await Send(new GetInventoryDifferences(count.Id)));
        Assert.Equal((paint, "960", "936", "-24"), (difference.ItemVariantId, difference.BookQty, difference.CountedQty, difference.DiffQty));
        Assert.False(await Query<bool>("SELECT IsBlocked FROM inv.Warehouse WHERE Id = @Id", new { Id = warehouse }));
    }

    [Fact]
    [Trait("Criteriu", "02.05-S6-A10")]
    public async Task A_serial_is_counted_once_a_serial_of_another_warehouse_is_flagged_and_a_resent_line_is_not_doubled()
    {
        var warehouse = await NewDepot();
        var other = await NewDepot();
        var (item, ids) = await NewItem(Unique("ICS"), true, "U");
        await Send(new SaveItemStockSettings(item, null, ValuationMethod.Fifo, TrackingMode.Serial, null, null, null, false, null));
        var variant = ids[0];
        var sn1 = Unique("SN");
        var sn2 = Unique("SN");
        var foreign = Unique("SN");
        await Post(false, Line("LOAD", warehouse, variant, 1, sn1), Line("LOAD", warehouse, variant, 1, sn2), Line("LOAD", other, variant, 1, foreign));
        var count = await Started(warehouse, CountFreezeMode.None);
        Assert.Equal(2, count.SnapshotKeys);

        var first = await Count(count.Id, variant, "1", serial: sn1, client: "T1-0001");
        var resent = await Count(count.Id, variant, "1", serial: sn1, client: "T1-0001");
        Assert.Equal((first.Id, false, true), (resent.Id, first.Replayed, resent.Replayed));
        Assert.Equal("INV_COUNT_SERIAL_DUPLICATE", (await Assert.ThrowsAsync<ErpException>(() => Count(count.Id, variant, "1", serial: sn1))).Code);
        Assert.Equal("INV_SERIAL_NOT_IN_STOCK", (await Assert.ThrowsAsync<ErpException>(() => Count(count.Id, variant, "1", serial: Unique("XX")))).Code);
        Assert.True((await Count(count.Id, variant, "1", serial: foreign)).IsForeignSerial);
        await Count(count.Id, variant, "0", serial: sn2, zero: true);

        var closed = await Send(new CloseCounting(count.Id, count.RowVersion));
        Assert.Equal("0", closed.PlusValue);
        var differences = await Send(new GetInventoryDifferences(count.Id));
        Assert.Contains(differences, d => d.SerialNo == foreign && d.IsForeignSerial && d.DiffValue == "0");
        Assert.Contains(differences, d => d.SerialNo == sn2 && d.DiffQty == "-1");
    }

    [Fact]
    [Trait("Criteriu", "02.05-S6-A10")]
    public async Task A_serial_of_another_company_is_refused_by_number_and_by_id_like_an_unknown_one()
    {
        var other = Database.OtherCompanyId;
        var (item, ids) = await NewItem(Unique("ICS"), true, "U");
        var variant = ids[0];
        var settings = new SaveItemStockSettings(item, null, ValuationMethod.Fifo, TrackingMode.Serial, null, null, null, false, null);
        await Send(settings);
        await Send(settings, companyId: other);
        var warehouse = await NewDepot();
        var theirs = (await Send(new SaveWarehouse(null, Unique("IC-"), "Gestiune", Database.OtherCompanyLocationId, WarehouseKind.Depot, ValuationBasis.Cost, null,
            null, null, null, 1, null, WarehousePurpose.Regular, null), companyId: other)).Id;
        var (ours, foreign) = (Unique("SN"), Unique("SN"));
        await Post(false, Line("LOAD", warehouse, variant, 1, ours));
        await InTransaction(sp => sp.GetRequiredService<IStockLedger>().PostAsync(new StockPostingRequest(other, "test", "TEST", Next(), "T", Today, Today, null,
            false, [Line("LOAD", theirs, variant, 1, foreign)]), Ct), other);
        var foreignId = await Query<int>("SELECT Id FROM inv.Serial WHERE ItemVariantId = @variant AND SerialNo = @foreign AND CompanyId = @other",
            new { variant, foreign, other });
        var count = await Started(warehouse, CountFreezeMode.None);

        Assert.Equal("INV_SERIAL_NOT_IN_STOCK", (await Assert.ThrowsAsync<ErpException>(() => Count(count.Id, variant, "1", serial: foreign))).Code);
        Assert.Equal("INV_SERIAL_NOT_IN_STOCK", (await Assert.ThrowsAsync<ErpException>(() => Send(new RecordCountLine(count.Id, 1, Guid.NewGuid().ToString("N"), 1,
            variant, null, null, null, false, foreignId, null, null, "1", false, null)))).Code);
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM inv.InventoryCountLine WHERE InventoryCountId = @Id", new { count.Id }));
        Assert.False((await Count(count.Id, variant, "1", serial: ours)).IsForeignSerial);
    }
}
