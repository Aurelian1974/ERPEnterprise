using Erp.Core.Contracts;
using Erp.Inventory.Application;
using Erp.Inventory.Application.Counting;
using Erp.Inventory.Application.Warehouses;
using Erp.Inventory.Contracts;
using Erp.Inventory.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Inventory.Tests.Sql;

/// <summary>
/// Stabilirea cauzelor diferentelor de inventar pe SQL Server real (02.05, S6 3.5–3.7): perisabilitatea in limita normei si doar pe minusuri,
/// compensarea in grupa de confuzie cu diferenta de valoare imputata gestionarului, imputarile si aprobarea peste prag.
/// </summary>
[Trait("Category", "Integration")]
public sealed class InventorySettlementIntegrationTests : InventoryTestBase, IClassFixture<InventoryDatabase>
{
    private static readonly DateOnly Today = BusinessDay.Today(TimeProvider.System);
    private static long nextSource = 6_200_000;

    public InventorySettlementIntegrationTests(InventoryDatabase database) : base(database) =>
        Permissions.UnionWith([InventoryPermissions.CountView, InventoryPermissions.CountManage, InventoryPermissions.CountEnter,
            InventoryPermissions.CountViewBook, InventoryPermissions.CountSettle, InventoryPermissions.CountApprove, InventoryPermissions.CountNorms]);

    private static long Next() => Interlocked.Increment(ref nextSource);

    private async Task<int> NewDepot() =>
        (await Send(new SaveWarehouse(null, Unique("IS-"), "Gestiune", Database.ClujDepotId, WarehouseKind.Depot, ValuationBasis.Cost, null, null, null, null, 1,
            null, WarehousePurpose.Regular, null))).Id;

    private Task<StockPostingResult> Post(int warehouse, int variant, decimal qty, decimal? cost = null) =>
        InTransaction(sp => sp.GetRequiredService<IStockLedger>().PostAsync(new StockPostingRequest(Database.CompanyId, "test", "TEST", Next(), "T", Today, Today,
            null, false, [new StockMovementRequest(Next(), 1, qty > 0 ? "LOAD" : "UNLOAD", null, warehouse, variant, qty, qty > 0 ? cost : null, null, null, null,
                null, null, null, null)]), Ct));

    private async Task<(int Item, int Variant)> Stocked(int warehouse, string code, decimal qty, decimal cost)
    {
        var (item, ids) = await NewItem(Unique(code), true, "U");
        await Post(warehouse, ids[0], qty, cost);
        return (item, ids[0]);
    }

    /// <summary>Inventarul fara blocare, numarat cu cantitatile date si cu numararea inchisa.</summary>
    private async Task<CountingClosed> Counted(int warehouse, params (int Variant, string Qty)[] lines)
    {
        var draft = await Send(new SaveInventoryCount(null, warehouse, null, InventoryCountType.Periodic, 1, CountFreezeMode.None, false, null, null, null, null, [],
            null));
        draft = await Send(new SaveInventoryCommission(draft.Id, [new CommissionMemberInput(await NewEmployee("Gheorghe", "Ilie"), 1),
            new CommissionMemberInput(await NewEmployee("Simona", "Iordache"), 2)]));
        var started = await Send(new StartInventoryCount(draft.Id, null, draft.RowVersion));
        foreach (var round in new byte[] { 1, 2 })
        {
            foreach (var (variant, qty) in lines)
            {
                await Send(new RecordCountLine(started.Id, 1, Guid.NewGuid().ToString("N"), round, variant, null, null, null, false, null, null, null, qty,
                    qty == "0", null));
            }
        }

        return await Send(new CloseCounting(started.Id, started.RowVersion));
    }

    private async Task<InventoryDifferenceDto> Difference(long count, int variant) =>
        (await Send(new GetInventoryDifferences(count))).Single(d => d.ItemVariantId == variant);

    [Fact]
    [Trait("Criteriu", "02.05-S6-A6")]
    public async Task Shrinkage_is_applied_only_on_minuses_up_to_the_norm_and_the_rest_needs_a_cause()
    {
        var warehouse = await NewDepot();
        var (sugarItem, sugar) = await Stocked(warehouse, "ZAH", 10_000, 4m);
        await Post(warehouse, sugar, -9_600);
        var (_, surplus) = await Stocked(warehouse, "PLS", 10, 2m);
        await Send(new SaveShrinkageNorm(null, null, sugarItem, null, "0.10", 1, "HG 831/1997", Today.AddDays(-30), null, null));
        var keeper = await NewEmployee("Andreea", "Pop");
        var count = await Counted(warehouse, (sugar, "388.5"), (surplus, "12"));

        var proposed = await Send(new ProposeSettlement(count.Id));
        Assert.Equal((1, 1), (proposed.ShrinkageLines, proposed.UnsettledLines));
        var settlement = await Send(new GetInventorySettlement(count.Id));
        var norm = Assert.Single(settlement.Shrinkage);
        Assert.Equal(("9600", "9.6", "11.5", "9.6"), (norm.BaseQty, norm.AdmittedQty, norm.MinusQty, norm.ShrinkageQty));
        var minus = await Difference(count.Id, sugar);
        Assert.Equal(("9.6", "1.9"), (minus.ShrinkageQty, minus.UnsettledQty));

        Assert.Equal("INV_COUNT_DIFF_UNSETTLED", (await Assert.ThrowsAsync<ErpException>(() =>
            Send(new CompleteSettlement(count.Id, settlement.Summary.RowVersion)))).Code);
        Assert.Equal("INV_COUNT_SHRINKAGE_EXCEEDED", (await Assert.ThrowsAsync<ErpException>(() =>
            Send(new SettleDifference(count.Id, minus.Id, "10", "1.5", "0", null, null, [new ImputationInput(keeper, null, "100")], minus.RowVersion)))).Code);
        var plus = await Difference(count.Id, surplus);
        Assert.Equal("INV_COUNT_SHRINKAGE_EXCEEDED", (await Assert.ThrowsAsync<ErpException>(() =>
            Send(new SettleDifference(count.Id, plus.Id, "1", "0", "0", null, null, [], plus.RowVersion)))).Code);
        Assert.Equal("INV_COUNT_IMPUTATION_PERSON_REQUIRED", (await Assert.ThrowsAsync<ErpException>(() =>
            Send(new SettleDifference(count.Id, minus.Id, "9.6", "1.9", "0", null, null, [], minus.RowVersion)))).Code);

        await Send(new SettleDifference(count.Id, minus.Id, "9.6", "1.9", "0", null, "4.5", [new ImputationInput(keeper, null, "100")], minus.RowVersion));
        var imputation = Assert.Single((await Send(new GetInventorySettlement(count.Id))).Imputations);
        Assert.Equal((keeper, "8.55", "100"), (imputation.EmployeeId, imputation.Amount, imputation.SharePct));

        await Execute("UPDATE inv.StockSettings SET CountApprovalThreshold = 10 WHERE CompanyId = @C", new { C = Database.CompanyId });
        try
        {
            var settled = await Send(new CompleteSettlement(count.Id, (await Send(new GetInventoryCount(count.Id))).RowVersion));
            Assert.Equal((InventoryCountStatus.Settled, true, false), (settled.Status, settled.NeedsApproval, settled.IsApproved));
            var current = await Difference(count.Id, sugar);
            Assert.Equal("INV_COUNT_STATUS_INVALID", (await Assert.ThrowsAsync<ErpException>(() =>
                Send(new SettleDifference(count.Id, minus.Id, "9.6", "1.9", "0", null, null, [new ImputationInput(keeper, null, "100")],
                    current.RowVersion)))).Code);

            Permissions.Remove(InventoryPermissions.CountApprove);
            Assert.Equal(CoreErrorCodes.Forbidden, (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ApproveInventoryCount(count.Id, settled.RowVersion))))
                .Code);
            Permissions.Add(InventoryPermissions.CountApprove);
            var approved = await Send(new ApproveInventoryCount(count.Id, settled.RowVersion));
            Assert.True(approved.IsApproved);

            var reopened = await Send(new ReopenSettlement(count.Id, approved.RowVersion));
            Assert.Equal((InventoryCountStatus.CountingClosed, false), (reopened.Status, reopened.IsApproved));
        }
        finally
        {
            await Execute("UPDATE inv.StockSettings SET CountApprovalThreshold = 5000 WHERE CompanyId = @C", new { C = Database.CompanyId });
        }
    }

    [Fact]
    [Trait("Criteriu", "02.05-S6-A7")]
    public async Task A_compensation_within_a_confusable_group_imputes_the_value_difference_to_the_keeper_and_is_refused_outside_it()
    {
        var warehouse = await NewDepot();
        var (_, still) = await Stocked(warehouse, "APA05", 100, 1.20m);
        var (_, sparkling) = await Stocked(warehouse, "APA05G", 100, 1.175m);
        var (_, other) = await Stocked(warehouse, "BERE", 100, 3m);
        var keeper = await NewEmployee("Andreea", "Pop");
        await Execute("INSERT INTO inv.WarehouseKeeper (WarehouseId, EmployeeId, Role, ValidFrom, CreatedBy) VALUES (@W, @E, 1, @D, 1)",
            new { W = warehouse, E = keeper, D = Today.AddDays(-10).ToDateTime(TimeOnly.MinValue) });
        await Send(new SaveConfusableGroup(null, Unique("APA"), "Apă 0,5 L PET", "D 12/2026", Today.AddDays(-60), Today.AddDays(-60), null, [still, sparkling],
            null));
        var count = await Counted(warehouse, (still, "76"), (sparkling, "118"), (other, "105"));

        var proposed = await Send(new ProposeSettlement(count.Id));
        Assert.Equal((1, 0, 1), (proposed.Compensations, proposed.LotCorrections, proposed.UnsettledLines));
        var settlement = await Send(new GetInventorySettlement(count.Id));
        var pair = Assert.Single(settlement.Pairs);
        Assert.Equal(((byte)1, "18", "0.45", true), (pair.Kind, pair.Qty, pair.ValueDiff, pair.IsProposed));
        var imputation = Assert.Single(settlement.Imputations);
        Assert.Equal((keeper, (int?)pair.Id, "0.45"), (imputation.EmployeeId, imputation.InventoryCompensationId, imputation.Amount));
        Assert.Equal("6", (await Difference(count.Id, still)).UnsettledQty);

        var minus = await Difference(count.Id, still);
        var beer = await Difference(count.Id, other);
        Assert.Equal("INV_COUNT_COMPENSATION_INVALID", (await Assert.ThrowsAsync<ErpException>(() =>
            Send(new SaveSettlementPair(count.Id, 1, minus.Id, beer.Id, "5")))).Code);
        var sparklingPlus = await Difference(count.Id, sparkling);
        Assert.Equal("INV_COUNT_COMPENSATION_INVALID", (await Assert.ThrowsAsync<ErpException>(() =>
            Send(new SaveSettlementPair(count.Id, 1, minus.Id, sparklingPlus.Id, "1")))).Code);

        await Send(new DeleteSettlementPair(count.Id, pair.Id));
        Assert.Equal(("0", "24"), ((await Difference(count.Id, still)).CompensatedQty, (await Difference(count.Id, still)).UnsettledQty));
        Assert.Empty((await Send(new GetInventorySettlement(count.Id))).Imputations);
        await Send(new SaveSettlementPair(count.Id, 1, minus.Id, sparklingPlus.Id, "10"));
        Assert.Equal(("10", "14"), ((await Difference(count.Id, still)).CompensatedQty, (await Difference(count.Id, still)).UnsettledQty));
        // Perechea salvata de comisie: 10 x 0,025, imputata gestionarului.
        var saved = await Send(new GetInventorySettlement(count.Id));
        Assert.Equal(("0.25", "0.25"), (Assert.Single(saved.Pairs).ValueDiff, Assert.Single(saved.Imputations).Amount));
    }

    [Fact]
    [Trait("Criteriu", "02.05-S6-A7")]
    public async Task A_value_difference_that_rounds_to_zero_is_not_imputed_and_one_above_zero_needs_a_person()
    {
        // Gestiune fara gestionar titular. 5 x (1,204 - 1,20) = 0,02 lei: de imputat, deci cere angajatul (54664). 1 x 0,004 se rotunjeste la zero:
        // perechea se salveaza fara imputare (inv.usp_InventoryCompensation_Save hotaraste dupa valoarea rotunjita, ca propunerea automata).
        var warehouse = await NewDepot();
        var (_, still) = await Stocked(warehouse, "APA05", 100, 1.204m);
        var (_, sparkling) = await Stocked(warehouse, "APA05G", 100, 1.20m);
        await Send(new SaveConfusableGroup(null, Unique("APA"), "Apă 0,5 L PET", "D 12/2026", Today.AddDays(-60), Today.AddDays(-60), null, [still, sparkling],
            null));
        var count = await Counted(warehouse, (still, "94"), (sparkling, "106"));
        var minus = await Difference(count.Id, still);
        var plus = await Difference(count.Id, sparkling);

        Assert.Equal("INV_COUNT_IMPUTATION_PERSON_REQUIRED", (await Assert.ThrowsAsync<ErpException>(() =>
            Send(new SaveSettlementPair(count.Id, 1, minus.Id, plus.Id, "5")))).Code);
        Assert.Empty((await Send(new GetInventorySettlement(count.Id))).Pairs);

        await Send(new SaveSettlementPair(count.Id, 1, minus.Id, plus.Id, "1"));
        var settlement = await Send(new GetInventorySettlement(count.Id));
        var pair = Assert.Single(settlement.Pairs);
        Assert.Equal(("1", "1.204", "1.2", "0"), (pair.Qty, pair.MinusUnitCost, pair.PlusUnitCost, pair.ValueDiff));
        Assert.Empty(settlement.Imputations);
    }

    [Fact]
    [Trait("Criteriu", "02.01-A10")]
    [Trait("Regula", "NET-14")]
    public async Task The_value_difference_of_a_compensation_follows_the_rounding_mode_of_the_company()
    {
        // 5 bucati x (1,20 - 1,175) = 0,125 lei: 0,13 pe modul implicit (jumatatea departe de zero), 0,12 pe modul 0 (jumatatea la par). Valoarea o
        // scriu inv.usp_InventoryCount_ProposeSettlement si inv.usp_InventoryCompensation_Save, cu core.fn_RoundAmount (R112).
        const string SetMode = """
            UPDATE p SET RoundingMode = @Mode FROM core.PrecisionPolicy AS p JOIN core.Company AS c ON c.DefaultPrecisionPolicyId = p.Id WHERE c.Id = @CompanyId
            """;
        var warehouse = await NewDepot();
        var (_, still) = await Stocked(warehouse, "APA05", 100, 1.20m);
        var (_, sparkling) = await Stocked(warehouse, "APA05G", 100, 1.175m);
        var keeper = await NewEmployee("Andreea", "Pop");
        await Execute("INSERT INTO inv.WarehouseKeeper (WarehouseId, EmployeeId, Role, ValidFrom, CreatedBy) VALUES (@W, @E, 1, @D, 1)",
            new { W = warehouse, E = keeper, D = Today.AddDays(-10).ToDateTime(TimeOnly.MinValue) });
        await Send(new SaveConfusableGroup(null, Unique("APA"), "Apă 0,5 L PET", "D 12/2026", Today.AddDays(-60), Today.AddDays(-60), null, [still, sparkling],
            null));
        var count = await Counted(warehouse, (still, "95"), (sparkling, "105"));

        async Task<(string ValueDiff, string Amount, int PairId)> Settled()
        {
            var settlement = await Send(new GetInventorySettlement(count.Id));
            var pair = Assert.Single(settlement.Pairs);
            Assert.Equal(((byte)1, "5"), (pair.Kind, pair.Qty));
            return (pair.ValueDiff, Assert.Single(settlement.Imputations).Amount, pair.Id);
        }

        await Send(new ProposeSettlement(count.Id));
        var standard = await Settled();
        Assert.Equal(("0.13", "0.13"), (standard.ValueDiff, standard.Amount));
        // Aceeasi pereche, salvata de comisie pe modul implicit.
        await Send(new DeleteSettlementPair(count.Id, standard.PairId));
        await Send(new SaveSettlementPair(count.Id, 1, (await Difference(count.Id, still)).Id, (await Difference(count.Id, sparkling)).Id, "5"));
        var byCommission = await Settled();
        Assert.Equal(("0.13", "0.13"), (byCommission.ValueDiff, byCommission.Amount));

        await Execute(SetMode, new { Mode = 0, Database.CompanyId });
        try
        {
            // Perechea scrisa ramane cu valoarea ei; propunerea refacuta o calculeaza cu modul de acum.
            Assert.Equal("0.13", (await Settled()).ValueDiff);
            await Send(new ProposeSettlement(count.Id));
            var proposed = await Settled();
            Assert.Equal(("0.12", "0.12"), (proposed.ValueDiff, proposed.Amount));

            await Send(new DeleteSettlementPair(count.Id, proposed.PairId));
            await Send(new SaveSettlementPair(count.Id, 1, (await Difference(count.Id, still)).Id, (await Difference(count.Id, sparkling)).Id, "5"));
            var saved = await Settled();
            Assert.Equal(("0.12", "0.12"), (saved.ValueDiff, saved.Amount));
        }
        finally
        {
            await Execute(SetMode, new { Mode = 1, Database.CompanyId });
        }
    }
}
