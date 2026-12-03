using Erp.Core.Contracts;
using Erp.Inventory.Application.Items;
using Erp.Inventory.Contracts;
using Erp.Purchasing.Application.Needs;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Requests;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Necesarul de aprovizionare pe SQL Server real, cu Stocurile (02.04 A2.2): stocul sub minim cu rotunjirea și prețul pe prag (A2-A6), ce e pe drum (A2-A7), MRP-ul
/// (A2-A8), validarea și comenzile generate (A2-A10), linia necodificată din referat (A2-A5).
/// </summary>
[Collection(SqlServerCollection.Name)]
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
}
