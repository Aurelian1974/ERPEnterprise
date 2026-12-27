using Erp.Core.Contracts;
using Erp.Core.Application.Documents;
using Erp.Inventory.Contracts;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Recepția oarbă, diferențele, comisia, procesul-verbal și urmărirea pe SQL Server real, cu Stocurile și Finanțele (02.04, A4.2): criteriile A4-A3, A4-A4 și A4-A5.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ReceiptCountingIntegrationTests(PurchasingDatabase database) : ReceiptTestBase(database), IClassFixture<PurchasingDatabase>
{
    private static async Task<ErpException> Refused(Func<Task> action) => await Assert.ThrowsAnyAsync<ErpException>(action);

    private async Task<GoodsReceiptDetail> Receipt(long id) => await Send(new GetGoodsReceipt(id));

    /// <summary>NIR-CF-ORB: copia lui NIR-CF cu recepția oarbă setată explicit pe tranzacție (A4 3.6).</summary>
    private async Task<int> BlindTransaction()
    {
        var existing = await QueryList<int>("SELECT Id FROM core.TransactionType WHERE Code = N'NIR-CF-ORB' AND CompanyId = @CompanyId", new { Database.CompanyId });
        if (existing.Count > 0)
        {
            return existing[0];
        }

        var source = await TransactionId("NIR-CF");
        return (await Send(new SaveTransactionType(null, source, Database.CompanyId, "Purchasing.GoodsReceipt", "GoodsReceipt.FromOrder", "NIR-CF-ORB", "NIR din comandă, recepție oarbă",
            0m, false, false, [], "{\"blindReceipt\":true}", null, true, 35, [], [], null))).Id;
    }

    private async Task<(PurchaseOrderDetail Order, int Warehouse)> Order(params (int Variant, int Uom, decimal Qty, decimal Price)[] lines)
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        return (await SentOrder(supplier, warehouse, [.. lines.Select(l => OrderLine(l.Variant, l.Uom, l.Qty, l.Price))]), warehouse);
    }

    private Task<IReadOnlyList<GoodsReceiptSaved>> Generate(int transaction, PurchaseOrderDetail order) =>
        Send(new GenerateGoodsReceipt(transaction, [.. order.Lines.Select(l => OrderPick(order.Header.Id, l.Id, l.Qty))], null, null));

    private async Task<GoodsReceiptSaved> Save(GoodsReceiptDetail receipt, params GoodsReceiptLineInput[] lines)
    {
        var h = (await Receipt(receipt.Header.Id)).Header;
        return await Send(new SaveGoodsReceipt(h.Id, null, h.PartnerId, h.DepotId, h.WarehouseId, h.ReceiptDate, null, SupplierDocKind.DeliveryNote, h.SupplierDocNo ?? "IC 5530", h.SupplierDocDate ?? Today,
            null, lines, h.RowVersion));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A4-A3")]
    public async Task A_blind_receipt_hides_the_document_quantity_and_prices_until_the_count_is_finished_and_allows_one_recount()
    {
        var (variant, uom) = await NewStockItem();
        var (order, _) = await Order((variant, uom, 100m, 2m));
        var created = (await Generate(await BlindTransaction(), order)).Single();

        // În numărare, gestionarul fără dreptul de prețuri nu vede cantitatea de pe document, restul comenzii și valorile.
        Permissions.Remove(PurchasingPermissions.PriceListView);
        var counting = await Receipt(created.Id);
        Assert.Equal(GoodsReceiptStatus.Counting, counting.Header.Status);
        Assert.True(counting.Header.IsBlind);
        Assert.Null(counting.Lines[0].DocQty);
        Assert.Null(counting.Lines[0].ExpectedQty);
        Assert.Equal(0m, counting.Lines[0].UnitPrice);
        Assert.Equal(0m, counting.Header.NetAmountRon);
        Assert.Empty(counting.Discrepancies ?? []);
        Assert.Equal(100m, await Query<decimal>("SELECT DocQty FROM purch.GoodsReceiptLine WHERE ReceiptId = @Id", new { Id = created.Id }));
        Assert.Equal("PURCH_RECEIPT_COUNT_NOT_FINISHED", (await Refused(() => Send(new ValidateGoodsReceipt(created.Id)))).Code);
        Permissions.Add(PurchasingPermissions.PriceListView);

        // Numără 96 din cele 100: tot în numărare; la „Termină numărarea” apar cantitatea de pe document și lipsa de 4, reclamată.
        await Save(counting, CountedLine(counting.Lines[0], 96m));
        Assert.Equal(GoodsReceiptStatus.Counting, (await Receipt(created.Id)).Header.Status);
        await Send(new FinishReceiptCount(created.Id));
        var finished = await Receipt(created.Id);
        Assert.Equal(GoodsReceiptStatus.Draft, finished.Header.Status);
        Assert.Equal(100m, finished.Lines[0].DocQty);
        var shortage = Assert.Single(finished.Discrepancies!);
        Assert.Equal((DiscrepancyKind.Shortage, 4m, DiscrepancyDecision.Claimed), (shortage.Kind, shortage.Qty, shortage.Decision));

        // O singură renumărare: linia se golește și își ascunde din nou cantitatea așteptată, prima numărare rămâne în istoric.
        await Send(new RequestReceiptRecount(created.Id, [finished.Lines[0].Id]));
        var recounting = await Receipt(created.Id);
        Assert.Equal(GoodsReceiptStatus.Counting, recounting.Header.Status);
        Assert.Null(recounting.Lines[0].DocQty);
        Assert.Equal(96m, await Query<decimal>("SELECT PreviousCountedQty FROM purch.GoodsReceiptLine WHERE ReceiptId = @Id", new { Id = created.Id }));
        await Save(recounting, CountedLine(recounting.Lines[0], 96m));
        await Send(new FinishReceiptCount(created.Id));
        var second = await Receipt(created.Id);
        Assert.Equal("PURCH_RECEIPT_NOT_EDITABLE", (await Refused(() => Send(new RequestReceiptRecount(created.Id, [second.Lines[0].Id])))).Code);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A4-A4")]
    public async Task Refused_and_claimed_quantities_stay_out_of_stock_and_the_order_and_need_a_report_with_two_committee_members_and_the_chairperson()
    {
        var (folie, uom) = await NewStockItem();
        var (banda, _) = await NewStockItem();
        var (order, warehouse) = await Order((folie, uom, 200m, 38.5m), (banda, uom, 960m, 4.1m));
        var created = (await Generate(await TransactionId("NIR-CF"), order)).Single();
        var draft = await Receipt(created.Id);

        // 200 role cu 4 deteriorate (refuzate) și 948 buc din 960 (lipsa de 12, reclamată).
        await Save(draft, CountedLine(draft.Lines[0], 200m), CountedLine(draft.Lines[1], 948m));
        await Send(new DecideReceiptDiscrepancy(created.Id, [new DiscrepancyDecisionInput(draft.Lines[0].Id, DiscrepancyKind.Damaged, 4m, DiscrepancyDecision.Refused, null, "Miez strivit")]));
        var decided = await Receipt(created.Id);
        Assert.Equal((196m, 4m), (decided.Lines[0].AcceptedQty, decided.Lines[0].RefusedQty));
        Assert.Equal((948m, 0m), (decided.Lines[1].AcceptedQty, decided.Lines[1].RefusedQty));
        Assert.Contains(decided.Discrepancies!, d => d is { Kind: DiscrepancyKind.Shortage, Qty: 12m, Decision: DiscrepancyDecision.Claimed });

        // Fără PV nu se validează; PV-ul cu un singur membru al comisiei e prea puțin.
        Assert.Equal("PURCH_RECEIPT_COMMITTEE_REQUIRED", (await Refused(() => Send(new ValidateGoodsReceipt(created.Id)))).Code);
        Permissions.Add(PurchasingPermissions.ReceiptCommitteeManage);
        await Send(new SaveReceiptCommittee(warehouse, [new ReceiptCommitteeMemberDto(Database.ChiefBuyerId, CommitteeRole.Chairperson), new ReceiptCommitteeMemberDto(Database.BuyerId, CommitteeRole.Member),
            new ReceiptCommitteeMemberDto(Database.AdminId, CommitteeRole.Member)]));
        var driver = new ReceiptReportMemberDto(null, "Vasile Rus", "CI XX 123456", "Șofer transportator", CommitteeRole.External, true);
        await Send(new SaveReceiptReport(created.Id, Today, "Role cu miezul strivit; lipsă BANDA48", [new ReceiptReportMemberDto(Database.BuyerId, null, null, null, CommitteeRole.Member, true), driver]));
        Assert.Equal("PURCH_RECEIPT_COMMITTEE_REQUIRED", (await Refused(() => Send(new ValidateGoodsReceipt(created.Id)))).Code);

        // Fără președinte nu ajunge nici cu doi membri; cu președintele și un membru, plus delegatul extern, trece.
        await Send(new SaveReceiptReport(created.Id, Today, null, [new ReceiptReportMemberDto(Database.BuyerId, null, null, null, CommitteeRole.Member, true),
            new ReceiptReportMemberDto(Database.AdminId, null, null, null, CommitteeRole.Member, true), driver]));
        Assert.Equal("PURCH_RECEIPT_COMMITTEE_REQUIRED", (await Refused(() => Send(new ValidateGoodsReceipt(created.Id)))).Code);
        await Send(new SaveReceiptReport(created.Id, Today, "Role cu miezul strivit; lipsă BANDA48", [new ReceiptReportMemberDto(Database.ChiefBuyerId, null, null, null, CommitteeRole.Chairperson, true),
            new ReceiptReportMemberDto(Database.BuyerId, null, null, null, CommitteeRole.Member, true), driver]));
        var validated = await Send(new ValidateGoodsReceipt(created.Id));

        Assert.Equal(11432.80m, validated.NetAmountRon);
        Assert.Equal(2, validated.StockMovementIds.Count);
        var report = (await Send(new GetReceiptReport(created.Id)))!;
        Assert.StartsWith("PVR", report.Number, StringComparison.Ordinal);
        var after = await Send(new GetPurchaseOrder(order.Header.Id));
        Assert.Equal((196m, 948m), (after.Lines[0].ReceivedQty, after.Lines[1].ReceivedQty));
        Assert.NotEqual(PurchaseOrderStatus.Closed, after.Header.Status);

        await Send(new SendReceiptReport(created.Id));
        Assert.NotNull((await Send(new GetReceiptReport(created.Id)))!.SentToSupplierAt);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A4-A5")]
    public async Task Tracking_rules_follow_the_item_mode_and_a_lot_with_half_its_shelf_life_gets_a_short_shelf_life_discrepancy()
    {
        var (variant, uom) = await NewStockItem(TrackingMode.LotAndExpiry);
        var (order, _) = await Order((variant, uom, 10m, 5m));
        var created = (await Generate(await TransactionId("NIR-CF"), order)).Single();
        var draft = await Receipt(created.Id);
        var lotA = Unique("L"); var lotB = Unique("L");

        // Lot fără termen la un articol cu termen de valabilitate: refuzat; suma rândurilor diferită de cantitatea acceptată: refuzat.
        await Save(draft, CountedLine(draft.Lines[0], 10m, tracking: [new ReceiptTrackingInput(1, 10m, lotA, null, null, null, null)]));
        Assert.Equal("PURCH_RECEIPT_TRACKING_INCOMPLETE", (await Refused(() => Send(new ValidateGoodsReceipt(created.Id)))).Code);
        await Save(draft, CountedLine(draft.Lines[0], 10m, tracking: [new ReceiptTrackingInput(1, 6m, lotA, null, Today.AddDays(300), null, null)]));
        Assert.Equal("PURCH_RECEIPT_TRACKING_INCOMPLETE", (await Refused(() => Send(new ValidateGoodsReceipt(created.Id)))).Code);

        // Cu pragul de 66%: lotul A (jumătate din termen) primește diferența „termen prea scurt”, refuzată implicit și scoasă din urmărire; lotul B rămâne.
        var seen = await Send(new GetReceiptSettings());
        await Send(new SaveReceiptSettings(false, true, 1, null, 66m, seen.RowVersion));
        // Versiunea e comuna cu setarile generale: a doua salvare cu versiunea veche e refuzata, ca sa nu suprascrie BlindReceipt pe nevazute.
        Assert.Equal("PURCH_CONCURRENCY_CONFLICT", (await Refused(() => Send(new SaveReceiptSettings(true, true, 1, null, 66m, seen.RowVersion)))).Code);
        var written = await Save(draft, CountedLine(draft.Lines[0], 10m, tracking: [new ReceiptTrackingInput(1, 6m, lotA, Today.AddDays(-180), Today.AddDays(180), null, null),
            new ReceiptTrackingInput(2, 4m, lotB, Today.AddDays(-10), Today.AddDays(350), null, null)]));
        var refreshed = await Receipt(created.Id);
        // Versiunea intoarsa e cea de dupa rescrierea cantitatii refuzate, deci salvarea urmatoare o poate folosi (R243).
        Assert.Equal(refreshed.Header.RowVersion, written.RowVersion);
        var shelf = Assert.Single(refreshed.Discrepancies!, d => d.Kind == DiscrepancyKind.ShortShelfLife);
        Assert.Equal((6m, DiscrepancyDecision.Refused), (shelf.Qty, shelf.Decision));
        Assert.Equal((4m, 6m), (refreshed.Lines[0].AcceptedQty, refreshed.Lines[0].RefusedQty));
        Assert.Equal(lotB, Assert.Single(refreshed.Tracking).LotCode);

        // Acceptarea lotului cu termen scurt cere dreptul special (53312), apoi un motiv; cu ele NIR-ul se validează (fără refuzuri nu cere comisie).
        await Send(new DecideReceiptDiscrepancy(created.Id, [new DiscrepancyDecisionInput(draft.Lines[0].Id, DiscrepancyKind.ShortShelfLife, null, DiscrepancyDecision.Accepted, null, "Clientul a aprobat")]));
        Assert.Equal("PURCH_RECEIPT_SHELF_LIFE_SHORT", (await Refused(() => Send(new ValidateGoodsReceipt(created.Id)))).Code);
        Permissions.Add(PurchasingPermissions.ReceiptAcceptShortShelfLife);
        var accepted = await Send(new ValidateGoodsReceipt(created.Id));
        Assert.Equal(GoodsReceiptStatus.Validated, accepted.Status);
    }

    [Fact]
    public async Task Simultaneous_saves_of_the_same_committee_do_not_collide_on_the_member_key()
    {
        // Upsert-ul pe (firma, gestiune, utilizator) blocheaza membrii gestiunii; fara blocare, sub RCSI, doua salvari inserau acelasi membru (2627).
        Permissions.Add(PurchasingPermissions.ReceiptCommitteeManage);
        var warehouse = await NewWarehouse();
        var members = new[] { new ReceiptCommitteeMemberDto(Database.ChiefBuyerId, CommitteeRole.Chairperson), new ReceiptCommitteeMemberDto(Database.BuyerId, CommitteeRole.Member) };

        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Send(new SaveReceiptCommittee(warehouse, members))));

        Assert.Equal(2, await Query<int>(
            "SELECT COUNT(*) FROM purch.ReceiptCommitteeMember WHERE CompanyId = @company AND WarehouseId = @warehouse AND IsActive = 1",
            new { company = Database.CompanyId, warehouse }));
    }
}
