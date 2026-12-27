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

    [Fact]
    [Trait("Criteriu", "R222")]
    public async Task A_counted_lot_with_another_expiry_is_named_exactly_even_with_a_percent_sign()
    {
        var warehouse = await NewDepot();
        var (item, ids) = await NewItem(Unique("IFM"), true, "U");
        await Send(new SaveItemStockSettings(item, null, ValuationMethod.Fifo, TrackingMode.LotAndExpiry, null, null, null, false, null));
        await Post(false, Move("LOAD", warehouse, ids[0], 10, lot: "L 5%, A"));
        var count = await Start(warehouse, CountFreezeMode.Warehouse);

        var (known, other) = (Today.AddDays(120), Today.AddDays(121));
        var refused = await Assert.ThrowsAsync<ErpException>(() => Send(new RecordCountLine(count.Id, 1, Guid.NewGuid().ToString("N"), 1, ids[0], null, "L 5%, A",
            other, false, null, null, null, "10", false, null)));
        Assert.Equal(("INV_COUNT_LOT_EXPIRY_CONFIRM",
            $"Lotul L 5%, A are în evidență termenul {known:dd'.'MM'.'yyyy}; confirmați termenul {other:dd'.'MM'.'yyyy} ca lot nou."), (refused.Code, refused.Message));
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
        var warehouse = await NewDepot();
        var (item, ids) = await NewItem(Unique("IF"), true, "U");
        await Send(new SaveItemStockSettings(item, null, ValuationMethod.Fifo, TrackingMode.None, null, null, null, false, null));
        var variant = ids[0];
        await Post(false, Move("LOAD", warehouse, variant, 1, 0.25m));
        var count = await Start(warehouse, CountFreezeMode.ScopeItems, scope: variant);
        await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.ToNegativeInfinity);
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
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.AwayFromZero);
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

        // Legatura se scrie o data si numai in firma: inventarul altei firme (54018), documentul deja legat si documentul altei firme (54001).
        var document = await Query<int>("SELECT Id FROM inv.LotChange WHERE InventoryCountId = @Id", new { count.Id });
        Task Link(int companyId, long countId) => InTransaction(sp => sp.GetRequiredService<IInventoryFinalizeStore>()
            .LinkLotChangeAsync(companyId, document, countId, 1, Ct));
        async Task<string> Refused(int companyId, long countId) => (await Assert.ThrowsAsync<ErpException>(() => Link(companyId, countId))).Code;
        Assert.Equal("INV_INVALID_REFERENCE", await Refused(Database.OtherCompanyId, count.Id));
        Assert.Equal("INV_WAREHOUSE_NOT_FOUND", await Refused(Database.CompanyId, count.Id));

        // Documentul nelegat al firmei, cerut din cealalta firma cu inventarul ei, ramane nelegat; din firma lui se leaga.
        var theirWarehouse = (await Send(new SaveWarehouse(null, Unique("IF-"), "Gestiune", Database.OtherCompanyLocationId, WarehouseKind.Depot, ValuationBasis.Cost,
            null, null, null, null, 1, null, WarehousePurpose.Regular, null), companyId: Database.OtherCompanyId)).Id;
        var theirCount = (await Send(new SaveInventoryCount(null, theirWarehouse, null, InventoryCountType.Periodic, 1, CountFreezeMode.None, false, null, null, null,
            null, [], null), companyId: Database.OtherCompanyId)).Id;
        await Execute("UPDATE inv.LotChange SET InventoryCountId = NULL WHERE Id = @document", new { document });
        Assert.Equal("INV_WAREHOUSE_NOT_FOUND", await Refused(Database.OtherCompanyId, theirCount));
        Assert.Null(await Query<long?>("SELECT InventoryCountId FROM inv.LotChange WHERE Id = @document", new { document }));
        await Link(Database.CompanyId, count.Id);
        Assert.Equal(count.Id, await Query<long?>("SELECT InventoryCountId FROM inv.LotChange WHERE Id = @document", new { document }));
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

    [Fact]
    [Trait("Criteriu", "02.05-S6-A1")]
    [Trait("Criteriu", "02.05-S6-A8")]
    [Trait("Regula", "NET-14")]
    public async Task The_value_of_a_minus_with_a_lot_correction_follows_the_rounding_mode_of_the_company_at_finalization()
    {
        // inv.usp_InventoryCount_FinalizeEnd, valoarea minusului (R112): costul real al iesirii plus partea corectata pe lot la costul unitar real,
        // core.fn_RoundAmount(CAST(x.Amount AS decimal(19,2)) + CAST(d.LotCorrectionQty AS decimal(19,6)) * CAST(ROUND(x.Amount / x.Qty, 6) AS decimal(18,6))).
        // Date: doua loturi a cate 10 bucati la 0,015 (valoare 0,15 fiecare, exacta); lotul LA numarat 7 (minus 3), lotul LB numarat 11 (plus 1).
        // Propunerea face corectia de lot de 1 bucata; restul de 2 bucati e lipsa neimputabila, deci miscarea COUNT_MINUS are 2 bucati si costul
        // 2 x 0,015 = 0,03 (fara rotunjire in aplicatie, oricare ar fi modul). Valoarea: 0,03 + 1 x ROUND(0,03 / 2, 6) = 0,03 + 0,015 = 0,045,
        // jumatate exacta de ban cu cifra dinainte para (4): 0,05 pe modul implicit, 0,04 pe modul 0 (la par).
        // Tipuri: costul miscarilor adus la decimal(19,2); corectia de lot = decimal(19,6) x decimal(18,6) = decimal(38,12); suma decimal(38,11),
        // deci 0,045 ajunge intreg in @Value decimal(28,10). Defectul gasit de acest test (G94): fara conversii, suma dintre x.Amount (SUM,
        // decimal(38,2)) si produs (decimal(38,6)) era decimal(38,2) si ajungea la functie deja rotunjita (0,05), oricare ar fi fost modul firmei.
        // Doua inventare identice, pe doua gestiuni: finalizarea schimba starea. Pregatirea (pana la procesul-verbal) e pe modul implicit.
        async Task<(long Count, byte[] RowVersion, long Minus)> Prepared()
        {
            var warehouse = await NewDepot();
            var (item, ids) = await NewItem(Unique("IFR"), true, "U");
            await Send(new SaveItemStockSettings(item, null, ValuationMethod.Fifo, TrackingMode.LotAndExpiry, null, null, null, false, null));
            var variant = ids[0];
            await Post(false, Move("LOAD", warehouse, variant, 10, 0.015m, "LA"), Move("LOAD", warehouse, variant, 10, 0.015m, "LB"));
            var first = await Query<int>("SELECT Id FROM inv.Lot WHERE ItemVariantId = @V AND LotCode = N'LA'", new { V = variant });
            var second = await Query<int>("SELECT Id FROM inv.Lot WHERE ItemVariantId = @V AND LotCode = N'LB'", new { V = variant });
            var count = await Start(warehouse, CountFreezeMode.Warehouse);
            await CountAndClose(count, (variant, first, "7"), (variant, second, "11"));
            Assert.Equal(1, (await Send(new ProposeSettlement(count.Id))).LotCorrections);
            // Presupunerile calculului, din baza: minusul de 3 la costul 0,015 (0,045 = 0,05 la inchiderea numararii, pe modul implicit), 1 corectat pe lot.
            var minus = (await Send(new GetInventoryDifferences(count.Id))).Single(d => d.LotId == first);
            Assert.Equal(("-3", "0.015", "-0.05", "1", "2"), (minus.DiffQty, minus.UnitCost, minus.DiffValue, minus.LotCorrectionQty, minus.UnsettledQty));
            await Send(new SettleDifference(count.Id, minus.Id, "0", "0", "2", "Furt, dosar penal 123/P/2026", null, [], minus.RowVersion));
            return (count.Id, await Settled(count.Id), minus.Id);
        }

        async Task<(decimal Qty, decimal Amount, string UnitCost, string DiffValue)> Finalized((long Count, byte[] RowVersion, long Minus) prepared)
        {
            await Send(new FinalizeInventoryCount(prepared.Count, prepared.RowVersion));
            // Miscarile documentului DI: numai lipsa neimputabila (corectiile de lot merg pe documentul SL).
            var moved = await Query<(decimal Qty, decimal Amount)>("""
                SELECT SUM(ABS(m.QtyBase)), SUM(ABS(m.CostAmount)) FROM inv.StockMovement AS m WHERE m.SourceDocumentType = 'DI' AND m.SourceDocumentId = @Id
                """, new { Id = prepared.Count });
            var minus = (await Send(new GetInventoryDifferences(prepared.Count))).Single(d => d.Id == prepared.Minus);
            return (moved.Qty, moved.Amount, minus.UnitCost, minus.DiffValue);
        }

        var standard = await Prepared();
        var other = await Prepared();
        Assert.Equal((2m, 0.03m, "0.015", "-0.05"), await Finalized(standard));

        await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.ToEven);
        try
        {
            // Costul miscarii (2 x 0,015 = 0,03) si costul unitar real raman aceleasi: diferenta vine numai din rotunjirea procedurii.
            Assert.Equal((2m, 0.03m, "0.015", "-0.04"), await Finalized(other));
        }
        finally
        {
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.AwayFromZero);
        }
    }

    [Fact]
    [Trait("Criteriu", "02.05-S6-A1")]
    [Trait("Criteriu", "02.05-S6-A8")]
    [Trait("Regula", "NET-14")]
    public async Task The_lot_correction_part_of_a_minus_reaches_the_rounding_with_all_its_decimals()
    {
        // inv.usp_InventoryCount_FinalizeEnd, valoarea minusului (R112): produsul corectiei de lot (cantitate x cost unitar real) are 12 zecimale si
        // nu e scurtat la 6 inaintea core.fn_RoundAmount.
        // Date: doua loturi a cate 30 de bucati la 0,003333 (valoare 0,09999 = 0,10 fiecare); lotul LA numarat 22,499849 (minus 7,500151), lotul LB
        // numarat 31,500151 (plus 1,500151). Propunerea face corectia de lot de 1,500151; restul de 6 bucati e lipsa neimputabila, deci miscarea
        // COUNT_MINUS are 6 bucati si costul 0,02 (din stratul ramas: 0,09 x 6 / 28,499849 = 0,0189; la cost unitar: 6 x 0,003333 = 0,019998; in
        // ambele feluri 0,02, departe de jumatatea unui ban, deci la fel pe orice mod). Costul unitar real: ROUND(0,02 / 6, 6) = 0,003333.
        // Valoarea: 0,02 + 1,500151 x 0,003333 = 0,02 + 0,005000003283 = 0,025000003283, peste jumatatea de ban: 0,03 pe modul implicit si tot
        // 0,03 pe modul 0. Cu produsul scurtat la 6 zecimale (0,005000) suma ar fi 0,025000 exact si modul 0 ar da 0,02 (jumatatea la par).
        // Tipuri: decimal(19,2) + decimal(19,6) x decimal(18,6) (= decimal(38,12)) = decimal(38,11); @Value decimal(28,10) primeste 0,0250000033.
        // Doua inventare identice, pe doua gestiuni (finalizarea schimba starea); pregatirea e pe modul implicit.
        async Task<(long Count, byte[] RowVersion, long Minus)> Prepared()
        {
            var warehouse = await NewDepot();
            var (item, ids) = await NewItem(Unique("IFP"), true, "U");
            await Send(new SaveItemStockSettings(item, null, ValuationMethod.Fifo, TrackingMode.LotAndExpiry, null, null, null, false, null));
            var variant = ids[0];
            await Post(false, Move("LOAD", warehouse, variant, 30, 0.003333m, "LA"), Move("LOAD", warehouse, variant, 30, 0.003333m, "LB"));
            var first = await Query<int>("SELECT Id FROM inv.Lot WHERE ItemVariantId = @V AND LotCode = N'LA'", new { V = variant });
            var second = await Query<int>("SELECT Id FROM inv.Lot WHERE ItemVariantId = @V AND LotCode = N'LB'", new { V = variant });
            var count = await Start(warehouse, CountFreezeMode.Warehouse);
            await CountAndClose(count, (variant, first, "22.499849"), (variant, second, "31.500151"));
            Assert.Equal(1, (await Send(new ProposeSettlement(count.Id))).LotCorrections);
            // Presupunerile calculului, din baza: minusul, partea corectata pe lot si restul de stabilit.
            var minus = (await Send(new GetInventoryDifferences(count.Id))).Single(d => d.LotId == first);
            Assert.Equal(("-7.500151", "1.500151", "6"), (minus.DiffQty, minus.LotCorrectionQty, minus.UnsettledQty));
            await Send(new SettleDifference(count.Id, minus.Id, "0", "0", "6", "Furt, dosar penal 124/P/2026", null, [], minus.RowVersion));
            return (count.Id, await Settled(count.Id), minus.Id);
        }

        async Task<(decimal Qty, decimal Amount, string LotCorrectionQty, string UnitCost, string DiffValue)> Finalized(
            (long Count, byte[] RowVersion, long Minus) prepared)
        {
            await Send(new FinalizeInventoryCount(prepared.Count, prepared.RowVersion));
            var moved = await Query<(decimal Qty, decimal Amount)>("""
                SELECT SUM(ABS(m.QtyBase)), SUM(ABS(m.CostAmount)) FROM inv.StockMovement AS m WHERE m.SourceDocumentType = 'DI' AND m.SourceDocumentId = @Id
                """, new { Id = prepared.Count });
            var minus = (await Send(new GetInventoryDifferences(prepared.Count))).Single(d => d.Id == prepared.Minus);
            return (moved.Qty, moved.Amount, minus.LotCorrectionQty, minus.UnitCost, minus.DiffValue);
        }

        var standard = await Prepared();
        var other = await Prepared();
        Assert.Equal((6m, 0.02m, "1.500151", "0.003333", "-0.03"), await Finalized(standard));

        await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.ToEven);
        try
        {
            // Aceleasi presupuneri pe modul 0 (costul miscarii, cantitatea corectata, costul unitar real); produsul scurtat ar da -0,02.
            Assert.Equal((6m, 0.02m, "1.500151", "0.003333", "-0.03"), await Finalized(other));
        }
        finally
        {
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.AwayFromZero);
        }
    }

    [Fact]
    [Trait("Criteriu", "02.05-S6-A1")]
    [Trait("Regula", "NET-14")]
    public async Task The_value_of_a_depreciation_proposal_follows_the_rounding_mode_of_the_company_at_finalization()
    {
        // inv.usp_InventoryCount_FinalizeEnd, valoarea liniei propuse la depreciere (R112), trimisa la C2 prin PropunereDepreciere:
        // core.fn_RoundAmount(CAST(d.CountedQty AS decimal(19,6)) * CAST(d.UnitCost AS decimal(18,6))).
        // Date: 2 bucati la 0,05 (valoare 0,10, exacta), numarate 2,5: plus de 0,5, costul unitar al liniei ramane 0,05 (la un plus finalizarea nu il
        // schimba). Valoarea numarata: 2,5 x 0,05 = 0,125, jumatate exacta de ban cu cifra dinainte para (2): 0,13 pe modul implicit, 0,12 pe modul 0.
        // Tipuri: decimal(19,6) x decimal(18,6) = decimal(38,12); 0,125 intra intreg in @Value decimal(28,10).
        // Miscarea COUNT_PLUS a finalizarii (0,5 x 0,05, rotunjita de aplicatie) nu intra in aceasta valoare: ea vine din cantitatea numarata si
        // costul unitar scrise la inchiderea numararii, pe modul implicit. Doua inventare identice, pe doua gestiuni: finalizarea schimba starea.
        async Task<(long Count, byte[] RowVersion)> Prepared()
        {
            var warehouse = await NewDepot();
            var (item, ids) = await NewItem(Unique("IFD"), true, "U");
            await Send(new SaveItemStockSettings(item, null, ValuationMethod.Fifo, TrackingMode.None, null, null, null, false, null));
            var variant = ids[0];
            await Post(false, Move("LOAD", warehouse, variant, 2, 0.05m));
            var count = await Start(warehouse, CountFreezeMode.ScopeItems, scope: variant);
            await CountAndClose(count, (variant, null, "2.5"));
            // Presupunerile calculului, din baza: cantitatea numarata si costul unitar al liniei.
            var plus = (await Send(new GetInventoryDifferences(count.Id))).Single();
            Assert.Equal(("2.5", "0.05"), (plus.CountedQty, plus.UnitCost));
            await Send(new SetDepreciationProposal(count.Id, plus.Id, true, "10", "Ambalaj deteriorat"));
            return (count.Id, await Settled(count.Id));
        }

        async Task<(decimal Qty, decimal Value, string UnitCost)> Finalized((long Count, byte[] RowVersion) prepared)
        {
            await Send(new FinalizeInventoryCount(prepared.Count, prepared.RowVersion));
            var line = await Query<(decimal Qty, decimal Value)>("""
                SELECT CAST(JSON_VALUE(Payload, '$.lines[0].qty') AS decimal(19,6)), CAST(JSON_VALUE(Payload, '$.lines[0].value') AS decimal(19,6))
                FROM core.Outbox WHERE EventType LIKE N'%.PropunereDepreciere' AND Payload LIKE @P AND Payload LIKE N'%"sourceKind":1,%'
                """, new { P = $"%\"sourceId\":{prepared.Count},%" });
            return (line.Qty, line.Value, (await Send(new GetInventoryDifferences(prepared.Count))).Single().UnitCost);
        }

        var standard = await Prepared();
        var other = await Prepared();
        Assert.Equal((2.5m, 0.13m, "0.05"), await Finalized(standard));

        await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.ToEven);
        try
        {
            Assert.Equal((2.5m, 0.12m, "0.05"), await Finalized(other));
        }
        finally
        {
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.AwayFromZero);
        }
    }
}
