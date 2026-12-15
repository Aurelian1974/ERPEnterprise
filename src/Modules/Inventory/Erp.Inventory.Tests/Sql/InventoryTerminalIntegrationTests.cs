using System.Diagnostics;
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
/// API-ul de numarare pentru terminale si WMS pe SQL Server real (02.05, S6 6, 10): loturile de linii pe Uid, codurile scanate (cod de bare,
/// GS1 cu lot si termen), idempotenta pe ClientLineId, volumul de 20.000 de linii, rapoartele si tipariturile.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class InventoryTerminalIntegrationTests : InventoryTestBase, IClassFixture<InventoryDatabase>
{
    private static readonly DateOnly Today = BusinessDay.Today(TimeProvider.System);
    private static readonly string Pdf = Convert.ToBase64String(Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj\n<<>>\nendobj\ntrailer\n<<>>\n%%EOF\n"));
    private static long nextSource = 6_400_000;

    public InventoryTerminalIntegrationTests(InventoryDatabase database) : base(database)
    {
        Permissions.UnionWith([InventoryPermissions.CountView, InventoryPermissions.CountManage, InventoryPermissions.CountEnter,
            InventoryPermissions.CountViewBook, InventoryPermissions.CountSettle, InventoryPermissions.CountFinalize]);
        Erp.Pdf.PdfSetup.Configure(null);
    }

    private static long Next() => Interlocked.Increment(ref nextSource);

    private async Task<int> NewDepot() =>
        (await Send(new SaveWarehouse(null, Unique("IT-"), "Gestiune", Database.ClujDepotId, WarehouseKind.Depot, ValuationBasis.Cost, null, null, null, null, 1,
            null, WarehousePurpose.Regular, null))).Id;

    private Task Barcode(int item, string code) =>
        Execute("INSERT INTO core.ItemBarcode (ItemId, Barcode, BarcodeType, VariantId, CreatedBy) SELECT @I, @B, 1, MIN(Id), 1 FROM core.ItemVariant WHERE ItemId = @I", new { I = item, B = code });

    private Task<StockPostingResult> Load(int warehouse, int variant, decimal qty, string? lot = null, DateOnly? expiry = null) =>
        InTransaction(sp => sp.GetRequiredService<IStockLedger>().PostAsync(new StockPostingRequest(Database.CompanyId, "test", "TEST", Next(), "T", Today, Today,
            null, false, [new StockMovementRequest(Next(), 1, "LOAD", null, warehouse, variant, qty, 2m, null, lot, expiry, null, null, null, null)]), Ct));

    private async Task<(CountStarted Count, Guid Uid)> Start(int warehouse)
    {
        var draft = await Send(new SaveInventoryCount(null, warehouse, null, InventoryCountType.Periodic, 1, CountFreezeMode.None, true, null, null, null, null, [],
            null));
        draft = await Send(new SaveInventoryCommission(draft.Id, [new CommissionMemberInput(await NewEmployee("Gheorghe", "Ilie"), 1),
            new CommissionMemberInput(await NewEmployee("Simona", "Iordache"), 2)]));
        var started = await Send(new StartInventoryCount(draft.Id, null, draft.RowVersion));
        return (started, (await Send(new GetInventoryCount(started.Id))).Uid);
    }

    [Fact]
    [Trait("Criteriu", "02.05-S6-A12")]
    [Trait("Category", "Performance")]
    public async Task Twenty_thousand_scans_are_recorded_through_the_api_in_under_a_minute_and_a_resent_batch_is_not_doubled()
    {
        var warehouse = await NewDepot();
        var (item, ids) = await NewItem(Unique("ITV"), true, "U");
        var code = "59" + Random.Shared.NextInt64(10_000_000_000, 99_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        await Barcode(item, code);
        await Load(warehouse, ids[0], 20_000);
        var (count, uid) = await Start(warehouse);

        var batches = Enumerable.Range(0, 20)
            .Select(b => Enumerable.Range(0, 1000).Select(i => new TerminalCountLine($"T1-{b:D2}-{i:D4}", Code: code)).ToList())
            .ToList();
        var watch = Stopwatch.StartNew();
        foreach (var batch in batches)
        {
            Assert.Equal(1000, (await Send(new RecordTerminalLines(uid, 1, batch))).Recorded);
        }

        watch.Stop();
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(60), $"20.000 de linii în {watch.Elapsed.TotalSeconds:N1} s");

        var resent = await Send(new RecordTerminalLines(uid, 1, batches[0]));
        Assert.Equal((0, 1000), (resent.Recorded, resent.Replayed));
        var line = Assert.Single((await Send(new GetTerminalList(uid, 1))).Lines);
        Assert.Equal(("20000", "20000"), (line.BookQty, line.Round1));
        Assert.Equal(20_000, await Query<int>("SELECT COUNT(*) FROM inv.InventoryCountLine WHERE InventoryCountId = @Id", new { count.Id }));

        Assert.Equal("INV_COUNT_CODE_UNKNOWN", (await Assert.ThrowsAsync<ErpException>(() =>
            Send(new RecordTerminalLines(uid, 1, [new TerminalCountLine("T1-X", Code: "NECUNOSCUT")])))).Code);
        Assert.Equal("INV_COUNT_NOT_FOUND", (await Assert.ThrowsAsync<ErpException>(() => Send(new GetTerminalList(Guid.NewGuid(), 1)))).Code);
    }

    [Fact]
    [Trait("Criteriu", "02.05-S6-6")]
    public async Task A_gs1_scan_finds_the_lot_and_the_finalized_count_shows_in_the_reports_and_prints()
    {
        var warehouse = await NewDepot();
        var (item, ids) = await NewItem(Unique("ITL"), true, "U");
        await Send(new SaveItemStockSettings(item, null, ValuationMethod.Fifo, TrackingMode.LotAndExpiry, null, null, null, false, null));
        await Barcode(item, "5941234000016");
        await Load(warehouse, ids[0], 2, "L2611-15", new DateOnly(2027, 2, 22));
        var (count, uid) = await Start(warehouse);
        // Firma de test nu are istoric; tipariturile iau datele firmei la data de referinta (ICompanyDirectory).
        await Execute("""
            IF NOT EXISTS (SELECT 1 FROM core.CompanyVersion WHERE CompanyId = @C)
                INSERT INTO core.CompanyVersion (CompanyId, ValidFrom, Name, VatPayer, VatOnCollection, TradeRegisterNo, Address, City, CountryCode, ModifiedAt,
                    ModifiedBy)
                VALUES (@C, '20200101', N'Firma de test SRL', 1, 0, N'J12/1/2020', N'Str. Test 1', N'Cluj-Napoca', 'RO', SYSUTCDATETIME(), 1);
            """, new { C = Database.CompanyId });

        var scans = await Send(new RecordTerminalLines(uid, 1, [new TerminalCountLine("S-1", Code: "(01)05941234000016(17)270222(10)L2611-15"),
            new TerminalCountLine("S-2", Code: "0105941234000016" + "17270222" + "10L2611-15")]));
        var lot = await Query<int>("SELECT Id FROM inv.Lot WHERE ItemVariantId = @V AND LotCode = N'L2611-15'", new { V = ids[0] });
        Assert.All(scans.Lines, l => Assert.Equal((ids[0], (int?)lot, "1"), (l.ItemVariantId, l.LotId, l.QtyBase)));
        await Send(new CloseTerminalList(uid, 1));

        var closed = await Send(new CloseCounting(count.Id, (await Send(new GetInventoryCount(count.Id))).RowVersion));
        Assert.Equal(0, closed.DifferenceLines);
        var list = await Send(new PrintInventoryList(count.Id, 1));
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(list.Content, 0, 4));
        await Send(new CompleteSettlement(count.Id, closed.RowVersion));
        var withMinutes = await Send(new AttachInventoryDocument(count.Id, 2, "pv.pdf", "application/pdf", Pdf));
        await Send(new FinalizeInventoryCount(count.Id, withMinutes.RowVersion));

        var minutes = await Send(new PrintInventoryMinutes(count.Id));
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(minutes.Content, 0, 4));
        var status = Assert.Single(await Send(new GetInventoryStatusReport(Today.Year)), r => r.WarehouseId == warehouse);
        Assert.Equal((count.Number, 1, 0), (status.LastNumber, status.CountsInYear, status.OpenCounts));
        var accuracy = Assert.Single(await Send(new GetStockAccuracy(Today.AddDays(-1), Today.AddDays(1), warehouse)));
        Assert.Equal((1, 1, 1, "100"), (accuracy.Counts, accuracy.KeyLines, accuracy.ExactLines, accuracy.AccuracyPct));

        // Luna raportului e a zilei Romaniei (NET-29): referinta din 31.01, 22:30 UTC, e 01.02 ora Romaniei, deci inventarul apare in februarie
        // si numai in perioada care cuprinde 01.02.
        await Execute("UPDATE inv.InventoryCount SET ReferenceAt = '2026-01-31T22:30:00' WHERE Id = @Id", new { count.Id });
        var february = Assert.Single(await Send(new GetStockAccuracy(new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 1), warehouse)));
        Assert.Equal((new DateOnly(2026, 2, 1), 1), (february.Month, february.Counts));
        Assert.Empty(await Send(new GetStockAccuracy(new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31), warehouse)));

        // La fel anul din situatia inventarelor: referinta din 31.12.2025, 22:30 UTC, e 01.01.2026 ora Romaniei.
        await Execute("UPDATE inv.InventoryCount SET ReferenceAt = '2025-12-31T22:30:00' WHERE Id = @Id", new { count.Id });
        var newYear = Assert.Single(await Send(new GetInventoryStatusReport(2026)), r => r.WarehouseId == warehouse);
        Assert.Equal((count.Number, 1), (newYear.LastNumber, newYear.CountsInYear));
        var oldYear = Assert.Single(await Send(new GetInventoryStatusReport(2025)), r => r.WarehouseId == warehouse);
        Assert.Equal((null, 0), (oldYear.LastNumber, oldYear.CountsInYear));
    }
}
