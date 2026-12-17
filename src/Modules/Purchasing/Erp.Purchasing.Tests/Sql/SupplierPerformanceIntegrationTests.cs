using Erp.Core.Contracts;
using Erp.Finance.Contracts.Periods;
using Erp.Inventory.Contracts;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Analysis;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;
using Erp.Purchasing.Infrastructure.Analysis;
using Erp.Purchasing.Infrastructure.Events;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Performanta furnizorilor pe SQL Server real (02.04 A7.2): inghetarea lunii si livrarea tarzie (A7-A4), vizibilitatea pe achizitor (A7-A8), propunerea de termen
/// de livrare (A7-A9).
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class SupplierPerformanceIntegrationTests : ReceiptTestBase, IClassFixture<PurchasingDatabase>
{
    private static readonly DateOnly Current = new(Today.Year, Today.Month, 1);

    // Utilizatorii testului nu au dreptul șefului de achiziții, ca vizibilitatea pe achizitor să se aplice.
    public SupplierPerformanceIntegrationTests(PurchasingDatabase database) : base(database) => Permissions.Remove(PurchasingPermissions.EvaluationApprove);

    private Task Month(int partner, DateOnly month, int deliveries = 6, decimal leadWeighted = 0m, decimal leadValue = 0m, bool frozen = false) => Execute("""
        INSERT INTO purch.SupplierPerformanceMonth (CompanyId, PartnerId, [Month], Deliveries, OnTimeDeliveries, InFullDeliveries, OtifDeliveries, ReceivedQtyBase, IssueQtyBase,
            DiscrepancyReports, RejectedLots, Recalls, InvoicedNetRon, PriceDeviationRon, InvoicesWithOrder, InvoicesMatched, RfqSent, RfqAnswered, ConfirmDaysSum, Confirmations,
            LeadTimeDaysWeighted, LeadTimeValueRon, Score, Class, IsFrozen, CalculatedAt)
        VALUES (@CompanyId, @partner, @month, @deliveries, @deliveries, @deliveries, @deliveries, 100, 0, 0, 0, 0, @leadValue, 0, 0, 0, 0, 0, 0, 0, @leadWeighted, @leadValue,
            NULL, 9, @frozen, SYSUTCDATETIME());
        """, new { Database.CompanyId, partner, month = month.ToDateTime(TimeOnly.MinValue), deliveries, leadWeighted, leadValue, frozen });

    [Fact]
    [Trait("Criteriu", "02.04-A7-A4")]
    public async Task A_closed_month_is_not_recalculated_and_a_late_receipt_for_it_counts_in_the_current_month()
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (variant, uom) = await NewStockItem();
        var order = await SentOrder(supplier, warehouse, OrderLine(variant, uom, 50m, 10m));
        var previous = Current.AddMonths(-1);
        await Execute("UPDATE purch.PurchaseOrderSchedule SET RequestedDate = @previous, ConfirmedDate = NULL WHERE LineId = @line",
            new { previous = previous.ToDateTime(TimeOnly.MinValue), line = order.Lines[0].Id });

        // Luna anterioară e calculată (livrarea scadentă, nelivrată), apoi închisă în Finanțe.
        await Send(new BuildSupplierPerformance());
        Assert.Equal((1, 0), await Query<(int, int)>("SELECT Deliveries, OnTimeDeliveries FROM purch.SupplierPerformanceMonth WHERE PartnerId = @supplier AND [Month] = @previous",
            new { supplier, previous = previous.ToDateTime(TimeOnly.MinValue) }));
        await InTransaction(sp => ActivatorUtilities.CreateInstance<FreezeSupplierPerformance>(sp).HandleAsync(
            new PerioadaContabilaInchisa(previous.Year, previous.Month, previous, previous.AddMonths(1).AddDays(-1)) { CompanyId = Database.CompanyId }, Ct));
        Assert.Equal("PURCH_PERFORMANCE_MONTH_FROZEN", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new BuildSupplierPerformance(previous)))).Code);

        // Recepția de azi pentru livrarea din luna închisă intră în luna curentă, ca livrare completă dar târzie.
        var receipt = await Send(new GenerateGoodsReceipt(await PalletTransaction(), [OrderPick(order.Header.Id, order.Lines[0].Id, 50m)], null, null));
        var draft = await Send(new GetGoodsReceipt(receipt.Single().Id));
        var h = draft.Header;
        await Send(new SaveGoodsReceipt(h.Id, null, h.PartnerId, h.DepotId, h.WarehouseId, h.ReceiptDate, null, SupplierDocKind.DeliveryNote, Unique("AV "), Today, null,
            [CountedLine(draft.Lines[0], 50m)], h.RowVersion));
        await Send(new ValidateGoodsReceipt(h.Id));
        await Send(new BuildSupplierPerformance());
        Assert.Equal((1, 0, 1, 0), await Query<(int, int, int, int)>("""
            SELECT Deliveries, OnTimeDeliveries, InFullDeliveries, OtifDeliveries FROM purch.SupplierPerformanceMonth WHERE PartnerId = @supplier AND [Month] = @Current
            """, new { supplier, Current = Current.ToDateTime(TimeOnly.MinValue) }));
        Assert.Equal((1, 0, true), await Query<(int, int, bool)>("""
            SELECT Deliveries, InFullDeliveries, IsFrozen FROM purch.SupplierPerformanceMonth WHERE PartnerId = @supplier AND [Month] = @previous
            """, new { supplier, previous = previous.ToDateTime(TimeOnly.MinValue) }));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A7-A8")]
    public async Task With_buyer_data_scope_a_buyer_sees_only_his_suppliers()
    {
        var (mine, other) = (await NewSupplier(), await NewSupplier());
        await Month(mine, Current);
        await Month(other, Current);
        await Execute("""
            INSERT INTO purch.BuyerAssignment (CompanyId, UserId, PartnerId, IsPrimary, CreatedBy) VALUES (@CompanyId, @BuyerId, @mine, 1, 1);
            UPDATE purch.PurchaseSettings SET BuyerDataScope = 1 WHERE CompanyId = @CompanyId;
            """, new { Database.CompanyId, Database.BuyerId, mine });
        try
        {
            var seen = (await Send(new ListSupplierPerformance(), Database.BuyerId)).Select(r => r.PartnerId).ToList();
            Assert.Contains(mine, seen);
            Assert.DoesNotContain(other, seen);
            Assert.Equal("PURCH_REPORT_SCOPE_DENIED", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new GetSupplierPerformance(other), Database.BuyerId))).Code);

            // Cine nu are furnizori atribuiți (contabil, auditor) vede tot.
            Assert.Contains(other, (await Send(new ListSupplierPerformance())).Select(r => r.PartnerId));
        }
        finally
        {
            await Execute("UPDATE purch.PurchaseSettings SET BuyerDataScope = 0 WHERE CompanyId = @CompanyId", new { Database.CompanyId });
        }
    }

    [Fact]
    [Trait("Criteriu", "02.04-A7-A9")]
    public async Task An_actual_lead_time_of_6_2_days_against_5_declared_is_proposed_and_accepting_changes_the_supplier_terms()
    {
        var (accepted, rejected) = (await NewSupplier(), await NewSupplier());
        await Execute("UPDATE purch.SupplierTerms SET LeadTimeDays = 5 WHERE CompanyId = @CompanyId AND PartnerId IN (@accepted, @rejected)",
            new { Database.CompanyId, accepted, rejected });
        await Month(accepted, Current.AddMonths(-2), leadWeighted: 62_000m, leadValue: 10_000m);
        await Month(rejected, Current.AddMonths(-3), leadWeighted: 31_000m, leadValue: 10_000m);

        Assert.True((await Send(new BuildSupplierPerformance())).Proposals >= 2);
        var proposals = await Send(new ListLeadTimeProposals());
        var first = Assert.Single(proposals, p => p.PartnerId == accepted);
        Assert.Equal(((short)5, 6.2m, (short)6), (first.DeclaredDays, first.ActualDays, first.ProposedDays));
        Assert.Equal(accepted, await Send(new DecideLeadTimeProposal(first.Id, true)));
        await Send(new DecideLeadTimeProposal(Assert.Single(proposals, p => p.PartnerId == rejected).Id, false));
        Assert.Equal(((short)6, (short)5), await Query<(short, short)>("""
            SELECT (SELECT LeadTimeDays FROM purch.SupplierTerms WHERE CompanyId = @CompanyId AND PartnerId = @accepted),
                   (SELECT LeadTimeDays FROM purch.SupplierTerms WHERE CompanyId = @CompanyId AND PartnerId = @rejected)
            """, new { Database.CompanyId, accepted, rejected }));
    }

    /// <summary>R96: recalcularea ruleaza zilnic; propunerea respinsa revine numai cu alt termen declarat sau alt termen propus decat la ultima respingere.</summary>
    [Fact]
    [Trait("Criteriu", "02.04-A7-A9")]
    public async Task A_rejected_lead_time_proposal_returns_only_with_another_declared_or_proposed_term()
    {
        var supplier = await NewSupplier();
        await Execute("UPDATE purch.SupplierTerms SET LeadTimeDays = 5 WHERE CompanyId = @CompanyId AND PartnerId = @supplier", new { Database.CompanyId, supplier });
        await Month(supplier, Current.AddMonths(-2), leadWeighted: 62_000m, leadValue: 10_000m);
        async Task<List<LeadTimeProposalDto>> RebuildAsync()
        {
            await Send(new BuildSupplierPerformance());
            return [.. (await Send(new ListLeadTimeProposals())).Where(p => p.PartnerId == supplier)];
        }

        async Task ActualAsync(decimal weighted) => await Execute(
            "UPDATE purch.SupplierPerformanceMonth SET LeadTimeDaysWeighted = @weighted WHERE CompanyId = @CompanyId AND PartnerId = @supplier AND LeadTimeValueRon > 0",
            new { Database.CompanyId, supplier, weighted });

        await Send(new DecideLeadTimeProposal(Assert.Single(await RebuildAsync()).Id, false));
        Assert.Empty(await RebuildAsync());

        // Termenul real variaza, dar cel propus ramane 6 zile: aceeasi intrebare, deja raspunsa.
        await ActualAsync(64_000m);
        Assert.Empty(await RebuildAsync());

        await ActualAsync(82_000m);
        var changed = Assert.Single(await RebuildAsync());
        Assert.Equal(((short)5, (short)8), (changed.DeclaredDays, changed.ProposedDays));
        await Send(new DecideLeadTimeProposal(changed.Id, false));
        Assert.Empty(await RebuildAsync());

        await Execute("UPDATE purch.SupplierTerms SET LeadTimeDays = 4 WHERE CompanyId = @CompanyId AND PartnerId = @supplier", new { Database.CompanyId, supplier });
        var declared = Assert.Single(await RebuildAsync());
        Assert.Equal(((short)4, (short)8), (declared.DeclaredDays, declared.ProposedDays));

        // Propunerea acceptata nu opreste una noua: termenul declarat inapoi la 4 zile e o abatere noua.
        await Send(new DecideLeadTimeProposal(declared.Id, true));
        Assert.Empty(await RebuildAsync());
        await Execute("UPDATE purch.SupplierTerms SET LeadTimeDays = 4 WHERE CompanyId = @CompanyId AND PartnerId = @supplier", new { Database.CompanyId, supplier });
        Assert.Single(await RebuildAsync());
    }

    [Fact]
    [Trait("Criteriu", "02.04-A7-A9")]
    public async Task A_lead_time_declared_on_the_supplier_item_gets_its_own_proposal_and_accepting_changes_the_catalogue()
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (variant, uom) = await NewStockItem();
        await Execute("""
            INSERT INTO purch.SupplierItem (CompanyId, PartnerId, ItemVariantId, SupplierCode, PurchaseUomId, LeadTimeDays, CreatedBy)
            VALUES (@CompanyId, @supplier, @variant, @code, @uom, 3, 1);
            """, new { Database.CompanyId, supplier, variant, code = Unique("SI"), uom });
        var order = await SentOrder(supplier, warehouse, OrderLine(variant, uom, 10m, 10m));
        var receipt = await Send(new GenerateGoodsReceipt(await PalletTransaction(), [OrderPick(order.Header.Id, order.Lines[0].Id, 10m)], null, null));
        var draft = await Send(new GetGoodsReceipt(receipt.Single().Id));
        var h = draft.Header;
        await Send(new SaveGoodsReceipt(h.Id, null, h.PartnerId, h.DepotId, h.WarehouseId, h.ReceiptDate, null, SupplierDocKind.DeliveryNote, Unique("AV "), Today, null,
            [CountedLine(draft.Lines[0], 10m)], h.RowVersion));
        await Send(new ValidateGoodsReceipt(h.Id));
        // Trimisă cu 10 zile înainte de recepție (la prânz, ca ziua României să fie aceeași): termenul real e 10 zile, față de 3 declarate pe articol.
        await Execute("UPDATE purch.PurchaseOrder SET SentAt = @sent WHERE Id = @order",
            new { sent = Today.AddDays(-10).ToDateTime(new TimeOnly(10, 0)), order = order.Header.Id });

        await Send(new BuildSupplierPerformance());
        var proposal = Assert.Single(await Send(new ListLeadTimeProposals()), p => p.PartnerId == supplier && p.ItemVariantId == variant);
        Assert.Equal(((short)3, 10m, (short)10), (proposal.DeclaredDays, proposal.ActualDays, proposal.ProposedDays));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%.PropunereTermenLivrare' AND Payload LIKE @p",
            new { p = $"%\"itemVariantId\":{variant}%" }));

        // O nouă construire nu dublează propunerea deschisă; acceptarea schimbă termenul din catalogul furnizorului, nu din condițiile lui.
        await Send(new BuildSupplierPerformance());
        Assert.Single(await Send(new ListLeadTimeProposals()), p => p.PartnerId == supplier && p.ItemVariantId == variant);

        // Respinsa, nu revine la recalculare cat termenul declarat si cel propus sunt aceleasi (R96); cu alt termen declarat, da.
        await Send(new DecideLeadTimeProposal(proposal.Id, false));
        await Send(new BuildSupplierPerformance());
        Assert.DoesNotContain(await Send(new ListLeadTimeProposals()), p => p.PartnerId == supplier && p.ItemVariantId == variant);
        await Execute("UPDATE purch.SupplierItem SET LeadTimeDays = 4 WHERE PartnerId = @supplier AND ItemVariantId = @variant", new { supplier, variant });
        await Send(new BuildSupplierPerformance());
        proposal = Assert.Single(await Send(new ListLeadTimeProposals()), p => p.PartnerId == supplier && p.ItemVariantId == variant);
        Assert.Equal(((short)4, (short)10), (proposal.DeclaredDays, proposal.ProposedDays));

        // Respinsa si ea; alt termen real (12 zile), cu acelasi termen declarat, da o propunere noua.
        await Send(new DecideLeadTimeProposal(proposal.Id, false));
        await Execute("UPDATE purch.PurchaseOrder SET SentAt = @sent WHERE Id = @order",
            new { sent = Today.AddDays(-12).ToDateTime(new TimeOnly(10, 0)), order = order.Header.Id });
        await Send(new BuildSupplierPerformance());
        proposal = Assert.Single(await Send(new ListLeadTimeProposals()), p => p.PartnerId == supplier && p.ItemVariantId == variant);
        Assert.Equal(((short)4, (short)12), (proposal.DeclaredDays, proposal.ProposedDays));

        var terms = await Query<short>("SELECT LeadTimeDays FROM purch.SupplierTerms WHERE CompanyId = @CompanyId AND PartnerId = @supplier", new { Database.CompanyId, supplier });
        await Send(new DecideLeadTimeProposal(proposal.Id, true));
        Assert.Equal(((short)12, terms), await Query<(short, short)>("""
            SELECT (SELECT LeadTimeDays FROM purch.SupplierItem WHERE PartnerId = @supplier AND ItemVariantId = @variant),
                   (SELECT LeadTimeDays FROM purch.SupplierTerms WHERE CompanyId = @CompanyId AND PartnerId = @supplier)
            """, new { Database.CompanyId, supplier, variant }));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A7-A4")]
    public async Task A_delivery_closed_without_receipt_at_our_request_leaves_the_indicators_and_one_closed_for_the_supplier_fault_counts_as_not_delivered()
    {
        var warehouse = await NewWarehouse();
        var (ours, theirs) = (await NewSupplier(), await NewSupplier());
        var (variant, uom) = await NewStockItem();
        var ourOrder = await SentOrder(ours, warehouse, OrderLine(variant, uom, 20m, 10m));
        var theirOrder = await SentOrder(theirs, warehouse, OrderLine(variant, uom, 20m, 10m));

        await Send(new ClosePurchaseOrderLine(ourOrder.Header.Id, null, "Nu mai avem nevoie", SupplierFault: false));
        await Send(new ClosePurchaseOrderLine(theirOrder.Header.Id, null, "Furnizorul nu are marfă"));
        Assert.Equal(((byte?)2, (byte?)1), await Query<(byte?, byte?)>("""
            SELECT (SELECT ClosedRestFault FROM purch.PurchaseOrderLine WHERE Id = @a), (SELECT ClosedRestFault FROM purch.PurchaseOrderLine WHERE Id = @b)
            """, new { a = ourOrder.Lines[0].Id, b = theirOrder.Lines[0].Id }));

        await Send(new BuildSupplierPerformance());
        const string month = "SELECT ISNULL(SUM(Deliveries), 0), ISNULL(SUM(OnTimeDeliveries), 0) FROM purch.SupplierPerformanceMonth WHERE CompanyId = @CompanyId AND PartnerId = @p AND [Month] = @m";
        var m = Current.ToDateTime(TimeOnly.MinValue);
        Assert.Equal((0, 0), await Query<(int, int)>(month, new { Database.CompanyId, p = ours, m }));
        Assert.Equal((1, 0), await Query<(int, int)>(month, new { Database.CompanyId, p = theirs, m }));

        // Redeschiderea șterge vina: livrarea revine în indicatori.
        await Send(new ReopenPurchaseOrderLine(ourOrder.Header.Id, ourOrder.Lines[0].Id));
        Assert.Null(await Query<byte?>("SELECT ClosedRestFault FROM purch.PurchaseOrderLine WHERE Id = @a", new { a = ourOrder.Lines[0].Id }));
    }

    [Fact]
    public async Task Sending_and_confirmation_moments_are_counted_in_the_romanian_month_and_the_lead_time_starts_on_the_romanian_day()
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (variant, uom) = await NewStockItem();
        var order = await SentOrder(supplier, warehouse, OrderLine(variant, uom, 10m, 10m));
        var receipt = await Send(new GenerateGoodsReceipt(await PalletTransaction(), [OrderPick(order.Header.Id, order.Lines[0].Id, 10m)], null, null));
        var draft = await Send(new GetGoodsReceipt(receipt.Single().Id));
        var h = draft.Header;
        await Send(new SaveGoodsReceipt(h.Id, null, h.PartnerId, h.DepotId, h.WarehouseId, h.ReceiptDate, null, SupplierDocKind.DeliveryNote, Unique("AV "), Today, null,
            [CountedLine(draft.Lines[0], 10m)], h.RowVersion));
        await Send(new ValidateGoodsReceipt(h.Id));

        // Trimisa la 00:30 ora Romaniei pe 1 octombrie 2025 (30.09, 21:30 UTC, ora de vara), confirmata la 00:30 pe 1 noiembrie (31.10, 22:30 UTC, ora de iarna),
        // receptionata pe 6 octombrie. In ziua UTC, confirmarea ar cadea in octombrie, iar termenul ar fi de 6 zile.
        await Execute("""
            UPDATE purch.PurchaseOrder SET SentAt = '2025-09-30T21:30:00', ConfirmedAt = '2025-10-31T22:30:00' WHERE Id = @order;
            UPDATE purch.GoodsReceipt SET ReceiptDate = '2025-10-06' WHERE Id = @receipt;
            """, new { order = order.Header.Id, receipt = h.Id });
        foreach (var month in new[] { "2025-10-01", "2025-11-01" })
        {
            await Execute("EXEC purch.usp_SupplierPerformance_Build @CompanyId, @month, @today", new { Database.CompanyId, month, today = Today.ToDateTime(TimeOnly.MinValue) });
        }

        Assert.Equal((0, 5m), await Query<(int, decimal)>("""
            SELECT Confirmations, LeadTimeDaysWeighted / NULLIF(LeadTimeValueRon, 0) FROM purch.SupplierPerformanceMonth
            WHERE CompanyId = @CompanyId AND PartnerId = @supplier AND [Month] = '2025-10-01'
            """, new { Database.CompanyId, supplier }));
        Assert.Equal(1, await Query<int>("SELECT Confirmations FROM purch.SupplierPerformanceMonth WHERE CompanyId = @CompanyId AND PartnerId = @supplier AND [Month] = '2025-11-01'",
            new { Database.CompanyId, supplier }));
    }
    [Fact]
    [Trait("Criteriu", "02.04-A7-5.2")]
    public async Task Rejected_quarantine_lots_and_supplier_recalls_count_once_in_the_quality_of_the_month()
    {
        var supplier = await NewSupplier();
        var other = await NewSupplier();
        // Amiaza zilei folosite de clasă (10:00 UTC e aceeași zi în România), ca ziua și luna așteptate să nu depindă de ora rulării.
        var now = Today.ToDateTime(new TimeOnly(10, 0), DateTimeKind.Utc);
        var id = Random.Shared.Next(1_000_000, int.MaxValue - 100);

        LotStareSchimbata Lot(int lotId, LotStatus from, LotStatus to, int? partner) =>
            new(lotId, 1, "LOT-" + lotId, from, to, "Neconform la recepție", null, partner) { CompanyId = Database.CompanyId, OccurredAtUtc = now };
        RetragereValidata Recall(int recallId, int? partner, byte? source) =>
            new(recallId, "RL " + recallId, [id], "L-FZ", partner, "Contaminare", 0) { CompanyId = Database.CompanyId, OccurredAtUtc = now, SourceKind = source };
        Task OnLot(LotStareSchimbata evt) => InTransaction(sp => ActivatorUtilities.CreateInstance<RecordRejectedLot>(sp).HandleAsync(evt, Ct));
        Task OnRecall(RetragereValidata evt) => InTransaction(sp => ActivatorUtilities.CreateInstance<RecordSupplierRecall>(sp).HandleAsync(evt, Ct));
        Task<(int, int)> Quality(int partner) => Query<(int, int)>(
            "SELECT ISNULL(SUM(RejectedLots), 0), ISNULL(SUM(Recalls), 0) FROM purch.SupplierPerformanceMonth WHERE CompanyId = @CompanyId AND PartnerId = @partner AND [Month] = @month",
            new { Database.CompanyId, partner, month = Current.ToDateTime(TimeOnly.MinValue) });

        // Lotul respins din carantină și retragerea cu sursa „furnizorul” se notează o singură dată, și la retrimiterea evenimentului.
        await OnLot(Lot(id, LotStatus.Quarantine, LotStatus.Blocked, supplier));
        await OnLot(Lot(id, LotStatus.Quarantine, LotStatus.Blocked, supplier));
        await OnRecall(Recall(id, supplier, RetragereValidata.SourceSupplier));
        await OnRecall(Recall(id, supplier, RetragereValidata.SourceSupplier));
        // Nu intră în nota furnizorului: eliberarea din carantină, blocarea unui lot disponibil, lotul fără furnizor, retragerea cerută de autoritate,
        // retragerea fără sursă (eveniment vechi) și cea fără furnizor.
        await OnLot(Lot(id + 1, LotStatus.Quarantine, LotStatus.Available, supplier));
        await OnLot(Lot(id + 2, LotStatus.Available, LotStatus.Blocked, supplier));
        await OnLot(Lot(id + 3, LotStatus.Quarantine, LotStatus.Blocked, null));
        await OnRecall(Recall(id + 1, other, 2));
        await OnRecall(Recall(id + 2, other, null));
        await OnRecall(Recall(id + 3, null, RetragereValidata.SourceSupplier));
        Assert.Equal(2, await Query<int>("SELECT COUNT(*) FROM purch.SupplierQualityEvent WHERE CompanyId = @CompanyId AND PartnerId = @supplier", new { Database.CompanyId, supplier }));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM purch.SupplierQualityEvent WHERE CompanyId = @CompanyId AND PartnerId = @other", new { Database.CompanyId, other }));
        Assert.Equal(Today, DateOnly.FromDateTime(await Query<DateTime>(
            "SELECT MAX(EventDate) FROM purch.SupplierQualityEvent WHERE CompanyId = @CompanyId AND PartnerId = @supplier", new { Database.CompanyId, supplier })));

        // Furnizorul care are numai evenimente de calitate în lună primește rând; celălalt, nu.
        await Send(new BuildSupplierPerformance());
        Assert.Equal((1, 1), await Quality(supplier));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM purch.SupplierPerformanceMonth WHERE CompanyId = @CompanyId AND PartnerId = @other AND [Month] = @month",
            new { Database.CompanyId, other, month = Current.ToDateTime(TimeOnly.MinValue) }));

        // Recalcularea lunii aduce și evenimentele venite între timp.
        await OnLot(Lot(id + 4, LotStatus.Quarantine, LotStatus.Blocked, supplier));
        await Send(new BuildSupplierPerformance());
        Assert.Equal((2, 1), await Quality(supplier));
    }
}
