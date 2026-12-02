using Erp.Core.Contracts;
using Erp.Inventory.Application.Warehouses;
using Erp.Inventory.Contracts;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Recepția într-o gestiune la preț cu amănuntul (02.04, A4 4.8, decizia 11; criteriul A4-A7): valoarea la amănunt, TVA-ul inclus și adaosul din lista gestiunii, varianta fără
/// preț refuzată de Stocuri (54008) și adaosul negativ validat doar cu confirmare.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class RetailReceiptIntegrationTests(PurchasingDatabase database) : ReceiptTestBase(database), IClassFixture<PurchasingDatabase>
{
    private static async Task<ErpException> Refused(Func<Task> action) => await Assert.ThrowsAnyAsync<ErpException>(action);

    private async Task<int> RetailWarehouse()
    {
        var location = await Query<int>("""
            INSERT INTO core.Location (CompanyId, Code, Name, LocationType, IsActive, CreatedBy) VALUES (@CompanyId, @Code, N'Magazin test', 3, 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Database.CompanyId, Code = Unique("M") });
        return (await Send(new SaveWarehouse(null, Unique("MAG-"), "Magazin", location, WarehouseKind.Store, ValuationBasis.RetailPrice, 7, null, null, null, 1, null,
            WarehousePurpose.Regular, null))).Id;
    }

    private Task SetPrice(int warehouse, int variant, decimal price) => Query<int>("""
        INSERT INTO inv.RetailPrice (CompanyId, WarehouseId, ItemVariantId, Price, ValidFrom, CreatedBy) VALUES (@CompanyId, @warehouse, @variant, @price, '20000101', 1);
        SELECT 0;
        """, new { Database.CompanyId, warehouse, variant, price });

    /// <summary>Un NIR manual cu avizul furnizorului, cota de TVA de 11%.</summary>
    private async Task<GoodsReceiptDetail> ManualReceipt(int supplier, int warehouse, params (int Variant, decimal Qty, decimal Price)[] lines)
    {
        var vat11 = await Query<int>("SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] = 11");
        var saved = await Send(new SaveGoodsReceipt(null, null, supplier, null, warehouse, Today, "RON", SupplierDocKind.DeliveryNote, Unique("IC "), Today, null,
            [.. lines.Select(l => new GoodsReceiptLineInput(null, l.Variant, null, l.Qty, null, l.Price, null, vat11, null, null, false, null, null, null))], null));
        return await Send(new GetGoodsReceipt(saved.Id));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A4-A7")]
    public async Task A_retail_receipt_shows_the_retail_value_the_included_vat_and_the_markup_and_needs_a_price_for_every_line()
    {
        var warehouse = await RetailWarehouse();
        var supplier = await NewSupplier();
        var (apa05, _) = await NewStockItem();
        var (apa15, _) = await NewStockItem();
        await SetPrice(warehouse, apa05, 2.49m);
        await SetPrice(warehouse, apa15, 3.99m);

        // NIR 4492 (A4 4.8): 240 buc APA05 la 1,16 și 120 buc APA15 la 1,98, prețuri de vânzare 2,49 și 3,99 lei cu TVA 11%.
        var receipt = await ManualReceipt(supplier, warehouse, (apa05, 240m, 1.16m), (apa15, 120m, 1.98m));
        var view = await Send(new GetReceiptRetailView(receipt.Header.Id));
        Assert.True(view.IsRetail);
        Assert.Equal((1076.40m, 106.67m, 453.73m, 87.93m), (view.RetailAmount, view.RetailVatAmount, view.Markup, view.MarkupPct!.Value));
        Assert.All(view.Lines, l => Assert.False(l.MissingPrice));

        // O variantă fără preț în lista gestiunii e marcată și refuzată la validare (Stocuri 54008).
        var (noPrice, _) = await NewStockItem();
        var missing = await ManualReceipt(supplier, warehouse, (noPrice, 5m, 1m));
        Assert.True(Assert.Single((await Send(new GetReceiptRetailView(missing.Header.Id))).Lines).MissingPrice);
        Assert.Equal("INV_RETAIL_PRICE_MISSING", (await Refused(() => Send(new ValidateGoodsReceipt(missing.Header.Id)))).Code);

        var validated = await Send(new ValidateGoodsReceipt(receipt.Header.Id));
        Assert.Equal(1076.40m, await Query<decimal>("SELECT SUM(RetailAmount) FROM inv.StockMovement WHERE Id IN @Ids", new { Ids = validated.StockMovementIds }));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A4-A7")]
    public async Task A_negative_markup_is_validated_only_with_explicit_confirmation()
    {
        var warehouse = await RetailWarehouse();
        var supplier = await NewSupplier();
        var (variant, _) = await NewStockItem();
        await SetPrice(warehouse, variant, 1.00m);   // 0,90 fără TVA, sub costul de 1,50

        var receipt = await ManualReceipt(supplier, warehouse, (variant, 10m, 1.50m));
        Assert.True(Assert.Single((await Send(new GetReceiptRetailView(receipt.Header.Id))).Lines).Markup < 0m);
        Assert.Equal(ReceiptRetailRules.NegativeMarkup, (await Refused(() => Send(new ValidateGoodsReceipt(receipt.Header.Id)))).Code);
        Assert.Equal(GoodsReceiptStatus.Validated, (await Send(new ValidateGoodsReceipt(receipt.Header.Id, ConfirmNegativeMarkup: true))).Status);

        // Într-o gestiune la cost vederea la amănunt e goală.
        var plain = await ManualReceipt(supplier, await NewWarehouse(), (variant, 1m, 1m));
        Assert.False((await Send(new GetReceiptRetailView(plain.Header.Id))).IsRetail);
    }
}
