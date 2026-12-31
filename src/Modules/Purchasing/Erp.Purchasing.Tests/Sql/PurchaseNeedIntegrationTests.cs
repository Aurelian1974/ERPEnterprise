using Erp.Core.Contracts;
using Erp.Inventory.Application.Items;
using Erp.Inventory.Contracts;
using Erp.Purchasing.Application.Needs;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Application.Requests;
using Erp.Purchasing.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Necesarul de aprovizionare pe SQL Server real, cu Stocurile (02.04 A2.2): stocul sub minim cu rotunjirea și prețul pe prag (A2-A6), ce e pe drum (A2-A7), MRP-ul
/// (A2-A8), validarea și comenzile generate (A2-A10), linia necodificată din referat (A2-A5).
/// </summary>
[Trait("Category", "Integration")]
public sealed class PurchaseNeedIntegrationTests(PurchasingDatabase database) : ReceiptTestBase(database), IClassFixture<PurchasingDatabase>
{
    private async Task<int> ItemId(int variant) => await Query<int>("SELECT ItemId FROM core.ItemVariant WHERE Id = @variant", new { variant });

    /// <summary>
    /// Pragurile sunt pe articol, deci valabile în toate gestiunile: cele lăsate de testele anterioare din clasă (aceeași bază)
    /// ar intra în calculul gestiunii noi, după ordinea de rulare. Celelalte articole ies din min/max înainte de pragurile noi.
    /// </summary>
    private async Task Thresholds(int variant, string? min, string? max, ReplenishmentMethod method)
    {
        await Execute("UPDATE inv.ItemStockSettings SET ReplenishmentMethod = 0 WHERE CompanyId = @CompanyId AND ItemId <> @id AND ReplenishmentMethod = 1;",
            new { Database.CompanyId, id = await ItemId(variant) });
        await Send(new SaveItemStockSettings(await ItemId(variant), null, ValuationMethod.Fifo, TrackingMode.None, min, max, method, false,
            await Query<byte[]?>("SELECT RowVersion FROM inv.ItemStockSettings WHERE ItemId = @id", new { id = await ItemId(variant) })));
    }

    /// <summary>Furnizorul preferat al variantei, cu multiplul de comandă și lista de prețuri pe praguri (A1 3.5, 3.6).</summary>
    private async Task Catalog(int supplier, int variant, int uom, decimal multiple, params (decimal MinQty, decimal Price)[] breaks)
    {
        await Execute("""
            INSERT INTO purch.SupplierItem (CompanyId, PartnerId, ItemVariantId, SupplierCode, PurchaseUomId, OrderMultiple, IsPreferred, CreatedBy)
            VALUES (@CompanyId, @supplier, @variant, N'SC', @uom, @multiple, 1, 1);
            """, new { Database.CompanyId, supplier, variant, uom, multiple });
        var list = await Query<int>("""
            INSERT INTO purch.SupplierPriceList (CompanyId, PartnerId, Code, Name, CurrencyCode, ValidFrom, Status, CreatedBy)
            VALUES (@CompanyId, @supplier, @Code, N'Lista test', 'RON', DATEADD(day, -10, CAST(SYSDATETIME() AS date)), 2, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Database.CompanyId, supplier, Code = Unique("L") });
        foreach (var (minQty, price) in breaks)
        {
            await Execute("INSERT INTO purch.SupplierPriceListLine (PriceListId, ItemVariantId, UomId, MinQty, UnitPrice) VALUES (@list, @variant, @uom, @minQty, @price)",
                new { list, variant, uom, minQty, price });
        }
    }

    /// <summary>
    /// Fără furnizor preferat, necesarul propune furnizorul ultimei achiziții, nu pe cel cu un rând învățat numai pentru firmă. La aceeași dată, rândul scris de om, cu minimul și
    /// multiplul lui, trece înaintea celui învățat, iar dintre două rânduri scrise, cel al firmei înaintea celui general.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A2-A6")]
    public async Task A_learned_catalog_row_does_not_take_the_place_of_the_supplier_of_the_last_purchase()
    {
        var warehouse = await NewWarehouse();
        var (last, learned) = (await NewSupplier(), await NewSupplier());
        var (item, uom) = await NewStockItem();
        await Execute("""
            INSERT INTO purch.SupplierItem (CompanyId, PartnerId, ItemVariantId, SupplierCode, PurchaseUomId, OrderMultiple, LastPurchaseDate, Source, CreatedBy)
            VALUES (@CompanyId, @learned, @item, N'L-1', @uom, NULL, NULL, 3, 1), (@CompanyId, @last, @item, N'L-2', @uom, NULL, @Today, 3, 1),
                   (NULL, @last, @item, N'S-1', @uom, 12, @Today, 1, 1);
            """, new { Database.CompanyId, last, learned, item, uom, Today });

        async Task<(int, decimal?)> Proposed()
        {
            NeedInputs? inputs = null;
            await InTransaction(async services => inputs = await services.GetRequiredService<IPurchaseNeedStore>().GetInputsAsync(Database.CompanyId, [warehouse], null, Ct));
            var proposed = inputs!.Suppliers.Single(s => s.ItemVariantId == item);
            return (proposed.PartnerId, proposed.OrderMultiple);
        }

        Assert.Equal((last, 12m), await Proposed());
        await Execute("""
            INSERT INTO purch.SupplierItem (CompanyId, PartnerId, ItemVariantId, SupplierCode, PurchaseUomId, OrderMultiple, LastPurchaseDate, Source, CreatedBy)
            VALUES (@CompanyId, @last, @item, N'S-2', @uom, 10, @Today, 1, 1);
            """, new { Database.CompanyId, last, item, uom, Today });
        Assert.Equal((last, 10m), await Proposed());
    }

    [Fact]
    [Trait("Criteriu", "02.04-A2-A6")]
    [Trait("Criteriu", "02.04-A2-A7")]
    [Trait("Criteriu", "02.04-A2-A10")]
    [Trait("Criteriu", "02.04-A2-A5")]
    public async Task Stock_below_minimum_and_approved_requests_become_lines_validation_drops_postponed_ones_and_orders_cover_the_rest()
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (water, uom) = await NewStockItem();
        await Thresholds(water, "4000", "12000", ReplenishmentMethod.MinMax);
        await Catalog(supplier, water, uom, 12m, (0m, 1.20m), (9600m, 1.16m));

        // Un referat aprobat automat (fără reguli de referate): o linie codificată și una necodificată.
        await Send(new SavePurchaseApprovalRules(RequestDocumentTypes.Approval, []));
        var (vest, _) = await NewStockItem();
        var request = await Send(new SavePurchaseRequest(null, null, null, null, warehouse, Today.AddDays(5), 1, null, [
            new PurchaseRequestLineInput(vest, null, null, null, 15m, 12m, null, null, null, null, null, null),
            new PurchaseRequestLineInput(null, "Transpalet manual 2,5 t", 4, uom, 1m, 4800m, null, null, null, null, null, null)], null));
        Assert.Equal(PurchaseRequestStatus.Approved, (await Send(new SubmitPurchaseRequest(request.Id))).Status);

        var needId = await Send(new CalculatePurchaseNeed([warehouse]));
        var need = await Send(new GetPurchaseNeed(needId));
        var waterLine = need.Lines.Single(l => l.ItemVariantId == water);
        Assert.Equal((NeedOrigin.StockMinimum, 12000m, 1.16m, NeedAction.Order), (waterLine.Origin, waterLine.QtyBase, waterLine.UnitPrice, waterLine.Action));
        Assert.Equal((0m, 4000m, 12000m), (waterLine.ProjectedMinQty, waterLine.MinQty, waterLine.MaxQty));
        var uncoded = need.Lines.Single(l => l.Origin == NeedOrigin.Request && l.ItemVariantId is null);
        Assert.Equal(("Transpalet manual 2,5 t", NeedAction.RequestQuotation), (uncoded.Description, uncoded.Action));
        var vestLine = need.Lines.Single(l => l.ItemVariantId == vest);

        // Linia necodificată pusă pe „Comandă” blochează validarea (53107); amânată, se elimină și referatul ei redevine disponibil.
        await Send(new SavePurchaseNeedLine(uncoded.Id, null, 1m, supplier, 4800m, "RON", null, null, NeedAction.Order, null));
        Assert.Equal("PURCH_NEED_LINE_UNCODED", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ValidatePurchaseNeed(needId)))).Code);
        await Send(new SavePurchaseNeedLine(uncoded.Id, null, 1m, null, null, null, null, null, NeedAction.Postpone, null));
        await Send(new SavePurchaseNeedLine(vestLine.Id, null, 15m, null, null, null, null, null, NeedAction.Postpone, null));
        var number = await Send(new ValidatePurchaseNeed(needId));
        Assert.StartsWith("NC", number, StringComparison.Ordinal);
        Assert.Equal(0, await Query<int>("""
            SELECT COUNT(*) FROM core.DocumentLink WHERE SourceDocumentType = 'Purchasing.PurchaseRequest' AND SourceDocumentId = @Id AND State IN (1, 2)
            """, new { request.Id }));
        Assert.Single((await Send(new GetPurchaseNeed(needId))).Lines);

        // CF-NC: o comandă pe furnizor × monedă × gestiune, cu legătura ORDER; linia nu mai e deschisă.
        var generated = await Send(new GenerateOrdersFromNeed(needId));
        var order = await Send(new GetPurchaseOrder(Assert.Single(generated.OrderIds)));
        Assert.Equal((supplier, 12000m), (order.Header.PartnerId, order.Lines.Single().QtyBase));
        Assert.False((await Send(new GetPurchaseNeed(needId))).Lines.Single().IsOpen);

        // Regula 5: comanda în ciornă e deja pe drum, deci un calcul nou nu mai propune apă de comandat.
        var again = await Send(new GetPurchaseNeed(await Send(new CalculatePurchaseNeed([warehouse]))));
        Assert.DoesNotContain(again.Lines, l => l.ItemVariantId == water && l.Action == NeedAction.Order);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A2-A5")]
    public async Task An_uncoded_line_is_coded_after_validation_once_and_then_can_be_ordered()
    {
        var warehouse = await NewWarehouse();
        var (_, uom) = await NewStockItem();
        await Send(new SavePurchaseApprovalRules(RequestDocumentTypes.Approval, []));
        var request = await Send(new SavePurchaseRequest(null, null, null, null, warehouse, Today.AddDays(5), 1, null, [
            new PurchaseRequestLineInput(null, "Raft metalic 2 m", 1, uom, 2m, 900m, null, null, null, null, null, null)], null));
        await Send(new SubmitPurchaseRequest(request.Id));
        var needId = await Send(new CalculatePurchaseNeed([warehouse], IncludeMinimum: false, IncludeMrp: false));
        var uncoded = (await Send(new GetPurchaseNeed(needId))).Lines.Single(l => l.ItemVariantId is null);
        await Send(new ValidatePurchaseNeed(needId));

        // Varianta inactivă e refuzată; codificarea pe necesarul validat pune varianta și UM-ul de bază, o singură dată.
        var (rack, rackUom) = await NewStockItem();
        var (inactive, _) = await NewStockItem();
        await Execute("UPDATE core.ItemVariant SET IsActive = 0 WHERE Id = @inactive", new { inactive });
        Assert.Equal("PURCH_INVALID_REFERENCE", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new CodePurchaseNeedLine(uncoded.Id, inactive)))).Code);
        Assert.Equal(needId, await Send(new CodePurchaseNeedLine(uncoded.Id, rack)));
        var coded = (await Send(new GetPurchaseNeed(needId))).Lines.Single(l => l.Id == uncoded.Id);
        Assert.Equal((rack, rackUom, 1m), (coded.ItemVariantId, coded.PurchaseUomId, coded.UomFactor));
        Assert.Equal(PurchaseRequestErrorCodes.NotEditable, (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new CodePurchaseNeedLine(uncoded.Id, rack)))).Code);
    }

    [Fact]
    public async Task Closing_the_rest_of_a_request_line_keeps_it_out_of_the_need_and_closes_the_request_when_nothing_is_left()
    {
        var warehouse = await NewWarehouse();
        await Send(new SavePurchaseApprovalRules(RequestDocumentTypes.Approval, []));
        var (gloves, _) = await NewStockItem();
        var (helmet, _) = await NewStockItem();
        var request = await Send(new SavePurchaseRequest(null, null, null, null, warehouse, Today.AddDays(5), 1, null, [
            new PurchaseRequestLineInput(gloves, null, null, null, 50m, 6.8m, null, null, null, null, null, null),
            new PurchaseRequestLineInput(helmet, null, null, null, 10m, 45m, null, null, null, null, null, null)], null));
        var lines = (await Send(new GetPurchaseRequest(request.Id))).Lines;
        var glovesLine = lines.Single(l => l.ItemVariantId == gloves);
        var helmetLine = lines.Single(l => l.ItemVariantId == helmet);

        // Ciorna: doar referatul aprobat se închide pe linii.
        Assert.Equal(PurchaseRequestErrorCodes.NotEditable, (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new ClosePurchaseRequestLine(request.Id, helmetLine.Id, "Nu mai e nevoie")))).Code);
        await Send(new SubmitPurchaseRequest(request.Id));
        Assert.Equal(PurchaseRequestErrorCodes.FieldRequired, (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new ClosePurchaseRequestLine(request.Id, helmetLine.Id, " ")))).Code);

        // Mănușile intră în necesarul validat; restul căștilor se închide manual, deci referatul se închide.
        var needId = await Send(new CalculatePurchaseNeed([warehouse], IncludeMinimum: false, IncludeMrp: false));
        var need = await Send(new GetPurchaseNeed(needId));
        await Send(new SavePurchaseNeedLine(need.Lines.Single(l => l.ItemVariantId == helmet).Id, null, 10m, null, null, null, null, null, NeedAction.Postpone, null));
        await Send(new ValidatePurchaseNeed(needId));
        Assert.Equal(PurchaseRequestStatus.Approved, (await Send(new GetPurchaseRequest(request.Id))).Header.Status);
        Assert.Equal(PurchaseRequestErrorCodes.NotEditable, (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new ClosePurchaseRequestLine(request.Id, glovesLine.Id, "Preluată")))).Code);

        Assert.Equal(PurchaseRequestStatus.Closed, await Send(new ClosePurchaseRequestLine(request.Id, helmetLine.Id, "Căștile au venit din alt depozit")));
        Assert.Equal(PurchaseRequestStatus.Closed, (await Send(new GetPurchaseRequest(request.Id))).Header.Status);
        Assert.Equal(1, await Query<int>("""
            SELECT COUNT(*) FROM core.DocumentStatusLog WHERE DocumentType = 'Purchasing.PurchaseRequest' AND DocumentId = @Id AND FromStatus = 3 AND ToStatus = 4
            """, new { request.Id }));

        // Restul închis nu mai apare într-un calcul nou.
        var again = await Send(new GetPurchaseNeed(await Send(new CalculatePurchaseNeed([warehouse], IncludeMinimum: false, IncludeMrp: false))));
        Assert.DoesNotContain(again.Lines, l => l.ItemVariantId == helmet);
    }

    private Task<int> RequesterNotified(int userId, string key) =>
        Query<int>("SELECT COUNT(*) FROM core.Notification WHERE UserId = @userId AND DedupKey = @key", new { userId, key });

    [Fact]
    public async Task The_requester_is_notified_when_the_order_is_issued_and_when_the_receipt_is_validated_and_only_once()
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (cable, uom) = await NewStockItem();
        await Send(new SavePurchaseApprovalRules(RequestDocumentTypes.Approval, []));
        var request = await Send(new SavePurchaseRequest(null, null, null, null, warehouse, Today.AddDays(5), 1, null, [
            new PurchaseRequestLineInput(cable, null, null, null, 30m, 7m, null, null, null, null, null, null)], null));
        await Send(new SubmitPurchaseRequest(request.Id));
        var requester = await Query<int>("SELECT RequesterUserId FROM purch.PurchaseRequest WHERE Id = @Id", new { request.Id });

        var needId = await Send(new CalculatePurchaseNeed([warehouse], IncludeMinimum: false, IncludeMrp: false));
        var line = (await Send(new GetPurchaseNeed(needId))).Lines.Single(l => l.ItemVariantId == cable);
        await Send(new SavePurchaseNeedLine(line.Id, null, 30m, supplier, 7m, "RON", null, null, NeedAction.Order, null));
        await Send(new ValidatePurchaseNeed(needId));
        var orderId = Assert.Single((await Send(new GenerateOrdersFromNeed(needId))).OrderIds);
        await Send(new SubmitPurchaseOrder(orderId), Database.BuyerId);
        await Send(new DecidePurchaseApproval("PurchaseOrder", orderId, ApprovalDecision.Approved, null), Database.ChiefBuyerId);
        await Send(new SendPurchaseOrder(orderId), Database.BuyerId);
        var order = await Send(new GetPurchaseOrder(orderId));

        // Comanda emisă: solicitantul referatului de pe drum (referat -> necesar -> comandă) e anunțat o singură dată, și la reluarea evenimentului.
        var issued = new ComandaFurnizorEmisa(orderId, order.Header.Number ?? "CF", supplier, "RON", 210m, 210m, warehouse, []) { CompanyId = Database.CompanyId };
        for (var i = 0; i < 2; i++)
        {
            await InTransaction(sp => ActivatorUtilities.CreateInstance<Erp.Purchasing.Infrastructure.Events.NotifyRequestersOnOrderIssued>(sp).HandleAsync(issued, Ct));
        }

        Assert.Equal(1, await RequesterNotified(requester, $"request-ordered:{request.Id}:{orderId}"));

        // NIR-ul din comandă: drumul urcă și prin comandă până la referat.
        var receipt = Assert.Single(await Send(new GenerateGoodsReceipt(await TransactionId("NIR-CF"), [OrderPick(orderId, order.Lines[0].Id, 30m)], null, null)));
        var received = new ReceptieNIRValidata(receipt.Id, "NIR", supplier, warehouse, Today, "RON", 1m, [], []) { CompanyId = Database.CompanyId };
        await InTransaction(sp => ActivatorUtilities.CreateInstance<Erp.Purchasing.Infrastructure.Events.NotifyRequestersOnReceipt>(sp).HandleAsync(received, Ct));
        Assert.Equal(1, await RequesterNotified(requester, $"request-received:{request.Id}:{receipt.Id}"));
    }

    [Fact]
    [Trait("Criteriu", "02.01-A10")]
    [Trait("Regula", "NET-14")]
    public async Task The_list_of_needs_rounds_the_value_of_each_line_with_the_rounding_mode_of_the_company()
    {
        // purch.usp_PurchaseNeed_List rotunjeste valoarea fiecarei linii (QtyBase / UomFactor × UnitPrice) cu core.fn_RoundAmount si modul firmei (R112).
        // Doua linii de 1 buc × 0,125 lei (factor 1): fiecare e 0,125, jumatatea unui ban. Modul implicit: 0,13 + 0,13 = 0,26; modul 0 (la par):
        // 0,12 + 0,12 = 0,24 (suma nerotunjita ar fi 0,25).
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (first, _) = await NewStockItem();
        var (second, _) = await NewStockItem();
        await Send(new SavePurchaseApprovalRules(RequestDocumentTypes.Approval, []));
        var request = await Send(new SavePurchaseRequest(null, null, null, null, warehouse, Today.AddDays(5), 1, null, [
            new PurchaseRequestLineInput(first, null, null, null, 1m, 1m, null, null, null, null, null, null),
            new PurchaseRequestLineInput(second, null, null, null, 1m, 1m, null, null, null, null, null, null)], null));
        await Send(new SubmitPurchaseRequest(request.Id));
        var needId = await Send(new CalculatePurchaseNeed([warehouse], IncludeMinimum: false, IncludeMrp: false));
        foreach (var line in (await Send(new GetPurchaseNeed(needId))).Lines)
        {
            // Liniile altor teste ale clasei, pastrate in ciorna utilizatorului, raman fara pret (valoare 0).
            await Send(line.ItemVariantId == first || line.ItemVariantId == second
                ? new SavePurchaseNeedLine(line.Id, null, 1m, supplier, 0.125m, "RON", null, null, NeedAction.Order, null)
                : new SavePurchaseNeedLine(line.Id, null, line.QtyBase, null, null, null, null, null, NeedAction.Postpone, null));
        }

        // Presupunerea calculului, citita din baza: exact doua linii cu pret, fiecare de 1 × 0,125 la factorul 1.
        Assert.Equal([(1m, 1m, 0.125m), (1m, 1m, 0.125m)], await QueryList<(decimal QtyBase, decimal UomFactor, decimal UnitPrice)>(
            "SELECT QtyBase, UomFactor, UnitPrice FROM purch.PurchaseNeedLine WHERE NeedId = @needId AND UnitPrice IS NOT NULL", new { needId }));
        Assert.Equal(0.26m, (await Send(new ListPurchaseNeeds())).Single(n => n.Id == needId).EstimatedValue);

        await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.ToEven);
        try
        {
            Assert.Equal(0.24m, (await Send(new ListPurchaseNeeds())).Single(n => n.Id == needId).EstimatedValue);
        }
        finally
        {
            // Celelalte teste ale clasei lucreaza pe politica implicita.
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.AwayFromZero);
        }
    }

    [Fact]
    public async Task A_deactivated_variant_postpones_its_lines_in_draft_needs_and_is_flagged_on_the_need()
    {
        var warehouse = await NewWarehouse();
        var (bolt, _) = await NewStockItem();
        await Send(new SavePurchaseApprovalRules(RequestDocumentTypes.Approval, []));
        var request = await Send(new SavePurchaseRequest(null, null, null, null, warehouse, Today.AddDays(5), 1, null, [
            new PurchaseRequestLineInput(bolt, null, null, null, 100m, 0.4m, null, null, null, null, null, null)], null));
        await Send(new SubmitPurchaseRequest(request.Id));
        var needId = await Send(new CalculatePurchaseNeed([warehouse], IncludeMinimum: false, IncludeMrp: false));
        var line = (await Send(new GetPurchaseNeed(needId))).Lines.Single(l => l.ItemVariantId == bolt);
        Assert.NotEqual(NeedAction.Postpone, line.Action);
        Assert.False(line.VariantInactive);

        // Un ArticolModificat cu varianta încă activă nu schimbă nimic; după dezactivare linia trece pe „Amânată”, iar reluarea evenimentului e fără efect.
        var item = await ItemId(bolt);
        var evt = new ArticolModificat(item, "B", "Bolț", 1, "H87", "S", null, true) { CompanyId = Database.CompanyId };
        await InTransaction(sp => ActivatorUtilities.CreateInstance<Erp.Purchasing.Infrastructure.Events.PostponeNeedLinesOnItemChanged>(sp).HandleAsync(evt, Ct));
        Assert.Equal(line.Action, (await Send(new GetPurchaseNeed(needId))).Lines.Single(l => l.Id == line.Id).Action);

        await Execute("UPDATE core.ItemVariant SET IsActive = 0 WHERE Id = @bolt", new { bolt });
        for (var i = 0; i < 2; i++)
        {
            await InTransaction(sp => ActivatorUtilities.CreateInstance<Erp.Purchasing.Infrastructure.Events.PostponeNeedLinesOnItemChanged>(sp).HandleAsync(evt, Ct));
        }

        var postponed = (await Send(new GetPurchaseNeed(needId))).Lines.Single(l => l.Id == line.Id);
        Assert.Equal((NeedAction.Postpone, true), (postponed.Action, postponed.VariantInactive));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A2-A8")]
    public async Task A_variant_planned_by_mrp_gets_only_the_mrp_line_and_a_newer_run_replaces_the_older_one()
    {
        var warehouse = await NewWarehouse();
        var (part, _) = await NewStockItem();
        await Thresholds(part, "100", "500", ReplenishmentMethod.Mrp);
        var run = Guid.NewGuid();
        var at = DateTime.UtcNow;
        Assert.Equal(1, await Send(new RecordMrpRun(run, at, [new MrpDemandInput(part, warehouse, 250m, Today.AddDays(7), "PO-1")])));
        Assert.Equal(0, await Send(new RecordMrpRun(run, at, [new MrpDemandInput(part, warehouse, 999m, Today.AddDays(7), "PO-1")])));         // idempotentă
        Assert.Equal(0, await Send(new RecordMrpRun(Guid.NewGuid(), at.AddHours(-1), [new MrpDemandInput(part, warehouse, 1m, Today, "OLD")]))); // mai veche: ignorată

        var lines = (await Send(new GetPurchaseNeed(await Send(new CalculatePurchaseNeed([warehouse]))))).Lines.Where(l => l.ItemVariantId == part).ToList();
        Assert.Equal((NeedOrigin.Mrp, 250m), (Assert.Single(lines).Origin, lines[0].QtyBase));

        Assert.Equal(1, await Send(new RecordMrpRun(Guid.NewGuid(), at.AddHours(1), [new MrpDemandInput(part, warehouse, 300m, Today.AddDays(8), "PO-2")])));
        var replaced = (await Send(new GetPurchaseNeed(await Send(new CalculatePurchaseNeed([warehouse]))))).Lines.Single(l => l.ItemVariantId == part);
        Assert.Equal(300m, replaced.QtyBase);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A2-A9")]
    public async Task Two_simultaneous_calculations_do_not_take_the_same_request_or_the_same_stock_minimum_twice()
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (water, uom) = await NewStockItem();
        await Thresholds(water, "4000", "12000", ReplenishmentMethod.MinMax);
        await Catalog(supplier, water, uom, 12m, (0m, 1.20m));
        await Send(new SavePurchaseApprovalRules(RequestDocumentTypes.Approval, []));
        var (vest, _) = await NewStockItem();
        var request = await Send(new SavePurchaseRequest(null, null, null, null, warehouse, Today.AddDays(5), 1, null, [
            new PurchaseRequestLineInput(vest, null, null, null, 15m, 12m, null, null, null, null, null, null)], null));
        await Send(new SubmitPurchaseRequest(request.Id));

        // Doi achizitori calculeaza in acelasi timp; al doilea asteapta commit-ul primului si vede referatul consumat si linia de apa deschisa (regula 5).
        var ids = await Task.WhenAll(
            Task.Run(() => Send(new CalculatePurchaseNeed([warehouse]), Database.BuyerId), Ct),
            Task.Run(() => Send(new CalculatePurchaseNeed([warehouse]), Database.ChiefBuyerId), Ct));
        var lines = new List<PurchaseNeedLineDto>();
        foreach (var id in ids)
        {
            lines.AddRange((await Send(new GetPurchaseNeed(id))).Lines);
        }

        Assert.Equal(12000m, lines.Where(l => l.ItemVariantId == water && l.Action == NeedAction.Order).Sum(l => l.QtyBase));
        Assert.Equal(15m, lines.Where(l => l.ItemVariantId == vest).Sum(l => l.QtyBase));
        Assert.Equal(15m, await Query<decimal>("""
            SELECT ISNULL(SUM(Qty), 0) FROM core.DocumentLink
            WHERE SourceDocumentType = 'Purchasing.PurchaseRequest' AND SourceDocumentId = @Id AND State IN (1, 2)
            """, new { request.Id }));
    }

    [Fact]
    [Trait("Criteriu", "02.01-A10")]
    [Trait("Regula", "NET-14")]
    public async Task The_value_of_a_need_line_reaches_the_rounding_with_the_decimals_after_the_sixth()
    {
        // purch.usp_PurchaseNeed_List (R112, G98): valoarea liniei, cantitate × pret / factor. Expresia veche, QtyBase / UomFactor × UnitPrice
        // (decimal(38,19) × decimal(19,6)), avea tipul decimal(38,6): produsul era taiat la 6 zecimale. Cea noua inmulteste intai:
        // ISNULL(TRY_CAST(QtyBase AS decimal(17,6)) * TRY_CAST(UnitPrice AS decimal(16,6)) / UomFactor [decimal(19,6)], ...) = decimal(38,10).
        // O linie de 100,001 buc × 0,0001 lei (factor 1): 0,0100001 lei (taiat la 6 zecimale: 0,010000). Modul 1: 0,01; modul 4 (in sus, rest sub
        // jumatate de ban): 0,02. Necesarul se face pe modul implicit; lista nu schimba starea, deci se citeste acelasi necesar pe ambele moduri.
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (item, _) = await NewStockItem();
        await Send(new SavePurchaseApprovalRules(RequestDocumentTypes.Approval, []));
        var request = await Send(new SavePurchaseRequest(null, null, null, null, warehouse, Today.AddDays(5), 1, null, [
            new PurchaseRequestLineInput(item, null, null, null, 1m, 1m, null, null, null, null, null, null)], null));
        await Send(new SubmitPurchaseRequest(request.Id));
        var needId = await Send(new CalculatePurchaseNeed([warehouse], IncludeMinimum: false, IncludeMrp: false));
        foreach (var line in (await Send(new GetPurchaseNeed(needId))).Lines)
        {
            // Liniile altor teste ale clasei, pastrate in ciorna utilizatorului, raman fara pret (valoare 0).
            await Send(line.ItemVariantId == item
                ? new SavePurchaseNeedLine(line.Id, null, 100.001m, supplier, 0.0001m, "RON", null, null, NeedAction.Order, null)
                : new SavePurchaseNeedLine(line.Id, null, line.QtyBase, null, null, null, null, null, NeedAction.Postpone, null));
        }

        // Presupunerea calculului, citita din baza: o singura linie cu pret, de 100,001 × 0,0001 la factorul 1.
        Assert.Equal([(100.001m, 1m, 0.0001m)], await QueryList<(decimal QtyBase, decimal UomFactor, decimal UnitPrice)>(
            "SELECT QtyBase, UomFactor, UnitPrice FROM purch.PurchaseNeedLine WHERE NeedId = @needId AND UnitPrice IS NOT NULL", new { needId }));
        Assert.Equal(0.01m, (await Send(new ListPurchaseNeeds())).Single(n => n.Id == needId).EstimatedValue);

        await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.ToPositiveInfinity);
        try
        {
            Assert.Equal(0.02m, (await Send(new ListPurchaseNeeds())).Single(n => n.Id == needId).EstimatedValue);
        }
        finally
        {
            // Celelalte teste ale clasei lucreaza pe politica implicita.
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.AwayFromZero);
        }
    }
}
