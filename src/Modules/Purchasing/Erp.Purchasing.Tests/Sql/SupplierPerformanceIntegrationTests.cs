using Erp.Core.Contracts;
using Erp.Finance.Contracts.Periods;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Analysis;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;
using Erp.Purchasing.Infrastructure.Analysis;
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
}
