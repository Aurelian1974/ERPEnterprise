using System.Text.Json;
using Erp.Core.Contracts;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Application.Settings;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Confirmarea prestării pe NIR (02.04, A4 4.9): implicit serviciile le consumă factura; cu ReceiveServicesOnReceipt, liniile de servicii ale comenzii se confirmă pe un NIR
/// doar de servicii, fără mișcare de stoc, cu cheltuiala pe 408 (componenta Expense) și TVA-ul de cumpărare nefacturat.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ServiceConfirmationIntegrationTests(PurchasingDatabase database) : ReceiptTestBase(database), IClassFixture<PurchasingDatabase>
{
    private static async Task<ErpException> Refused(Func<Task> action) => await Assert.ThrowsAnyAsync<ErpException>(action);

    private async Task<(int VariantId, int UomId)> NewServiceItem()
    {
        var code = Unique("SV");
        var item = await Query<(int ItemId, int Base)>("""
            DECLARE @Base int, @Set int;
            SELECT TOP (1) @Set = l.UomSetId, @Base = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
            INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
            VALUES (@Code, N'Mentenanță ' + @Code, 6, @Set, @Base, (SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] > 0 ORDER BY Id), 0, 1);
            DECLARE @ItemId int = SCOPE_IDENTITY();
            INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@ItemId, @Base, 1);
            SELECT @ItemId AS ItemId, @Base AS [Base];
            """, new { Code = code });
        var variant = await Query<int>("INSERT INTO core.ItemVariant (ItemId, Code, Name, CreatedBy) VALUES (@ItemId, @Code, @Code, 1); SELECT CAST(SCOPE_IDENTITY() AS int);",
            new { item.ItemId, Code = code });
        return (variant, item.Base);
    }

    private async Task SetReceiveServices(bool on)
    {
        var s = await Send(new GetPurchaseSettings());
        await Send(new SavePurchaseSettings(s.AllowInvoiceWithReceipt, s.ReceiptTolerancePct, s.UnderDeliveryAutoClosePct, s.RequiresOrder, s.RequiresOrderAboveAmount,
            s.BlindReceipt, s.ReceiptDateRule, s.PriceVarianceTolerancePct, s.PriceVarianceToleranceAmount, s.QtyVarianceTolerancePct, s.EInvoiceAutoMatch,
            s.EInvoiceAutoLearn, s.EInvoiceAutoDraft, s.DefaultReceiptWarehouseId, s.OrderPdfTemplateId, s.RowVersion, s.OrderConfirmationRequired,
            s.OrderConfirmationReminderDays, s.OverdueReminderDays, s.OrderReapprovalTolerancePct, s.OrderSendMode, on));
    }

    [Fact]
    public async Task Service_lines_are_confirmed_on_a_receipt_only_when_the_setting_allows_it_and_post_an_expense_without_stock()
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (service, uom) = await NewServiceItem();
        var (goods, goodsUom) = await NewStockItem();
        var order = await SentOrder(supplier, warehouse, OrderLine(service, uom, 1m, 1500m), OrderLine(goods, goodsUom, 10m, 2m));
        var nirCf = await PalletTransaction();

        // Implicit serviciile le consumă factura (PURCH_RECEIPT_SERVICE_NOT_ALLOWED).
        await SetReceiveServices(false);
        Assert.Equal(PurchaseReceiptErrorCodes.ReceiptServiceNotAllowed,
            (await Refused(() => Send(new GenerateGoodsReceipt(nirCf, [OrderPick(order.Header.Id, order.Lines[0].Id, 1m)], null, null)))).Code);

        // Cu setarea, serviciul se confirmă pe un NIR separat de marfă.
        await SetReceiveServices(true);
        Assert.Equal(PurchaseReceiptErrorCodes.ReceiptMixedSources, (await Refused(() => Send(new GenerateGoodsReceipt(nirCf,
            [OrderPick(order.Header.Id, order.Lines[0].Id, 1m), OrderPick(order.Header.Id, order.Lines[1].Id, 10m)], null, null)))).Code);
        var generated = await Send(new GenerateGoodsReceipt(nirCf, [OrderPick(order.Header.Id, order.Lines[0].Id, 1m)], null, null));
        var draft = await Send(new GetGoodsReceipt(generated.Single().Id));
        Assert.False(Assert.Single(draft.Lines).IsStockable);
        var h = draft.Header;
        await Send(new SaveGoodsReceipt(h.Id, null, h.PartnerId, h.DepotId, h.WarehouseId, h.ReceiptDate, null, SupplierDocKind.None, null, null, null,
            [CountedLine(draft.Lines[0], 1m)], h.RowVersion));

        var validated = await Send(new ValidateGoodsReceipt(h.Id));
        Assert.Empty(validated.StockMovementIds);
        Assert.Equal(1500m, validated.NetAmountRon);
        var payload = await Query<string>("SELECT TOP (1) Payload FROM core.Outbox WHERE EventType LIKE N'%.ReceptieNIRValidata' AND Payload LIKE @P",
            new { P = $"%\"receiptId\":{h.Id},%" });
        using var json = JsonDocument.Parse(payload);
        var components = json.RootElement.GetProperty("accounting").GetProperty("components").EnumerateArray()
            .ToDictionary(c => c.GetProperty("component").GetString()!, c => c.GetProperty("amountRon").GetDecimal());
        Assert.Equal(1500m, components["Expense"]);
        Assert.True(components["Vat"] > 0m);
        Assert.False(components.ContainsKey("StockDirect"));
    }
}
