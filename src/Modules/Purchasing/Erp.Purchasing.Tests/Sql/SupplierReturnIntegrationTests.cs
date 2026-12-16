using System.Text.Json;
using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Application.Returns;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Returul la furnizor pe SQL Server real, cu Stocurile (02.04, A4 4.11, pasul A4.3): ieșirea la costul NIR-ului (cost impus, S3 3.2), lotul din NIR (53318), cantitatea cel mult
/// cea recepționată (grupul RETURN), motivul obligatoriu (53320), returul manual cu dreptul lui, anularea ciornei și blocul contabil cu TVA-ul nefacturat.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class SupplierReturnIntegrationTests(PurchasingDatabase database) : ReceiptTestBase(database), IClassFixture<PurchasingDatabase>
{
    private static async Task<ErpException> Refused(Func<Task> action) => await Assert.ThrowsAnyAsync<ErpException>(action);

    /// <summary>Un NIR validat din comandă: cantitatea și prețul date, avizul furnizorului completat; întoarce NIR-ul validat.</summary>
    private async Task<GoodsReceiptDetail> ValidatedReceipt(int supplier, int warehouse, int variant, int uom, decimal qty, decimal price, string? lot = null, decimal factor = 1m)
    {
        var order = await SentOrder(supplier, warehouse, OrderLine(variant, uom, qty, price));
        var generated = await Send(new GenerateGoodsReceipt(await PalletTransaction(), [OrderPick(order.Header.Id, order.Lines[0].Id, qty * factor)], null, null));
        var draft = await Send(new GetGoodsReceipt(generated.Single().Id));
        var h = draft.Header;
        IReadOnlyList<ReceiptTrackingInput>? tracking = lot is null ? null : [new ReceiptTrackingInput(1, qty, lot, null, Today.AddDays(300), null, null)];
        await Send(new SaveGoodsReceipt(h.Id, null, h.PartnerId, h.DepotId, h.WarehouseId, h.ReceiptDate, null, SupplierDocKind.DeliveryNote, Unique("AV "), Today, null,
            [CountedLine(draft.Lines[0], qty, tracking: tracking)], h.RowVersion));
        await Send(new ValidateGoodsReceipt(h.Id));
        return await Send(new GetGoodsReceipt(h.Id));
    }

    private static GenerationPick ReceiptPick(GoodsReceiptDetail receipt, decimal qtyBase) =>
        new(PurchaseDocumentTypes.GoodsReceipt, receipt.Header.Id, receipt.Lines[0].Id, qtyBase, null, null);

    private Task<int> SecondUnit(int variant, decimal factor) => Query<int>("""
        DECLARE @ItemId int = (SELECT ItemId FROM core.ItemVariant WHERE Id = @variant);
        DECLARE @Uom int = (SELECT TOP (1) Id FROM core.UnitOfMeasure WHERE IsActive = 1 AND Id NOT IN (SELECT UomId FROM core.ItemUom WHERE ItemId = @ItemId) ORDER BY Id);
        INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@ItemId, @Uom, @factor);
        SELECT @Uom;
        """, new { variant, factor });

    /// <summary>Factor cu șase zecimale (mai multe decât politica de cantitate): returul integral încape, iar cantitatea și valoarea sunt cele din NIR.</summary>
    [Theory]
    [Trait("Criteriu", "02.04-A4-A9")]
    [InlineData("0.453592")]
    [InlineData("0.333333")]
    public async Task A_full_return_in_a_unit_with_a_six_decimal_factor_gives_back_exactly_what_was_received(string factorText)
    {
        var factor = decimal.Parse(factorText, System.Globalization.CultureInfo.InvariantCulture);
        var (variant, _) = await NewStockItem();
        // NIR manual: factorul vine din articol; cel din comandă e dedus din cantitatea de bază a comenzii, deja rotunjită la politica firmei.
        var received = await Send(new SaveGoodsReceipt(null, await TransactionId("NIR-MAN"), await NewSupplier(), null, await NewWarehouse(), Today, null, SupplierDocKind.DeliveryNote,
            Unique("AV "), Today, null,
            [new GoodsReceiptLineInput(null, variant, await SecondUnit(variant, factor), 1m, 0m, 100m, null, null, null, null, false, null, null, null)], null));
        await Send(new ValidateGoodsReceipt(received.Id));
        var receipt = await Send(new GetGoodsReceipt(received.Id));
        Assert.Equal(factor, receipt.Lines[0].AcceptedQtyBase);

        var saved = await Send(new GenerateSupplierReturn(await TransactionId("RT-NIR"), [ReceiptPick(receipt, 1m)], Today, null, "Retur integral", QtyInReceiptUom: true));
        var line = Assert.Single((await Send(new GetSupplierReturn(saved.Id))).Lines);
        Assert.Equal((factor, 1m, 100m), (line.QtyBase, line.Qty, line.NetAmountRon));

        // Ciorna salvată din nou cu aceeași cantitate rămâne la fel: modificarea transformă cantitatea ca generarea.
        var h = (await Send(new GetSupplierReturn(saved.Id))).Header;
        await Send(new SaveSupplierReturn(saved.Id, null, h.PartnerId, h.WarehouseId, h.ReturnDate, null, null, "Retur integral", true, null, null, null, null,
            [new SupplierReturnLineInput(line.SourceTrackingId, variant, null, line.Qty, null, null, null, null)], h.RowVersion));
        var again = Assert.Single((await Send(new GetSupplierReturn(saved.Id))).Lines);
        Assert.Equal((factor, 1m, 100m), (again.QtyBase, again.Qty, again.NetAmountRon));

        // Nimic nu mai e de returnat: depășirea e refuzată după transformare, fiindcă validarea comună a generării compară numai UM de bază.
        var rtNir = await TransactionId("RT-NIR");
        Assert.Equal(PurchaseReturnErrorCodes.ReturnTrackingMismatch, (await Refused(() => Send(
            new GenerateSupplierReturn(rtNir, [ReceiptPick(receipt, 0.01m)], Today, null, "Prea mult", QtyInReceiptUom: true)))).Code);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A4-A9")]
    public async Task A_quantity_typed_in_the_receipt_unit_is_converted_by_the_server()
    {
        var (variant, _) = await NewStockItem();
        var box = await SecondUnit(variant, 12m);
        var receipt = await ValidatedReceipt(await NewSupplier(), await NewWarehouse(), variant, box, 5m, 24m, factor: 12m);
        Assert.Equal(60m, receipt.Lines[0].AcceptedQtyBase);
        var rtNir = await TransactionId("RT-NIR");

        // 1,5 cutii = 18 bucati; fara marcaj, aceeasi cantitate inseamna UM de baza.
        var saved = await Send(new GenerateSupplierReturn(rtNir, [ReceiptPick(receipt, 1.5m)], Today, null, "Cutii deteriorate", QtyInReceiptUom: true));
        var line = Assert.Single((await Send(new GetSupplierReturn(saved.Id))).Lines);
        Assert.Equal((18m, 1.5m, 36m), (line.QtyBase, line.Qty, line.NetAmountRon));
        Assert.Equal(PurchaseReturnErrorCodes.ReturnTrackingMismatch, (await Refused(() => Send(
            new GenerateSupplierReturn(rtNir, [ReceiptPick(receipt, 4m)], Today, null, "Prea mult", QtyInReceiptUom: true)))).Code);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A4-A9")]
    public async Task A_return_from_a_receipt_leaves_at_the_receipt_cost_and_cannot_exceed_what_was_received()
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (variant, uom) = await NewStockItem();
        // Două recepții la costuri diferite: media gestiunii nu mai e costul primului NIR.
        var first = await ValidatedReceipt(supplier, warehouse, variant, uom, 240m, 1.21m);
        await ValidatedReceipt(supplier, warehouse, variant, uom, 240m, 2.00m);
        var rtNir = await TransactionId("RT-NIR");

        // Fără motiv: refuzat de validator.
        Assert.Equal(CoreErrorCodes.Validation, (await Refused(() => Send(new GenerateSupplierReturn(rtNir, [ReceiptPick(first, 100m)], Today, null, null)))).Code);

        var saved = await Send(new GenerateSupplierReturn(rtNir, [ReceiptPick(first, 100m)], Today, null, "Sigiliu deteriorat"));
        var draft = await Send(new GetSupplierReturn(saved.Id));
        var line = Assert.Single(draft.Lines);
        Assert.Equal((100m, 1.21m, 121m, first.Header.Id), (line.QtyBase, line.UnitPrice, line.NetAmountRon, line.SourceReceiptId!.Value));

        // Restul returnabil scade cu ciorna: încă 141 nu mai încap (240 − 100), ci cel mult 140.
        await Refused(() => Send(new GenerateSupplierReturn(rtNir, [ReceiptPick(first, 141m)], Today, null, "Prea mult")));

        var validated = await Send(new ValidateSupplierReturn(saved.Id));
        Assert.StartsWith("RT", validated.Number, StringComparison.Ordinal);
        var movementCost = await Query<decimal>("SELECT CostAmount FROM inv.StockMovement WHERE Id = @Id", new { Id = validated.StockMovementIds.Single() });
        Assert.Equal(-121m, movementCost);   // 100 × 1,21, nu media gestiunii
        Assert.Equal(121m, validated.CostAmountRon);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.DocumentLink WHERE DestDocumentType = 'Purchasing.SupplierReturn' AND DestDocumentId = @Id AND State = 2",
            new { saved.Id }));

        // Evenimentul poartă TVA-ul liniei NIR nefacturate (408 = 4428).
        var payload = await Query<string>("SELECT TOP (1) Payload FROM core.Outbox WHERE EventType LIKE N'%.ReturFurnizorValidat' AND Payload LIKE @P",
            new { P = $"%\"returnId\":{saved.Id},%" });
        using var json = JsonDocument.Parse(payload);
        var vat = json.RootElement.GetProperty("accounting").GetProperty("components").EnumerateArray().Single(c => c.GetProperty("component").GetString() == "Vat");
        Assert.Equal(line.VatAmountRon, vat.GetProperty("amountRon").GetDecimal());

        // NIR-ul cu retur nu se mai stornează (53311).
        Assert.Equal("PURCH_RECEIPT_REVERSAL_RETURNED", (await Refused(() => Send(new ReverseGoodsReceipt(first.Header.Id, null, Today, "Greșeală")))).Code);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A4-A9")]
    public async Task The_lot_must_come_from_the_receipt_and_a_cancelled_draft_frees_the_quantity()
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (variant, uom) = await NewStockItem(TrackingMode.LotAndExpiry);
        var lotA = Unique("L");
        var receipt = await ValidatedReceipt(supplier, warehouse, variant, uom, 50m, 3m, lotA);
        var other = await ValidatedReceipt(supplier, warehouse, variant, uom, 20m, 3m, Unique("L"));
        var rtNir = await TransactionId("RT-NIR");

        var saved = await Send(new GenerateSupplierReturn(rtNir, [ReceiptPick(receipt, 50m)], Today, null, "Lot neconform"));
        var draft = await Send(new GetSupplierReturn(saved.Id));
        Assert.Equal(lotA, Assert.Single(draft.Lines).LotCode);

        // Un rând de urmărire al altui NIR nu poate intra pe returul acesta (53318).
        var foreign = other.Tracking.Single().Id;
        Assert.Equal(PurchaseReturnErrorCodes.ReturnTrackingMismatch, (await Refused(() => Send(new SaveSupplierReturn(saved.Id, null, supplier, warehouse, Today, null, null,
            "Lot neconform", true, null, null, null, null, [new SupplierReturnLineInput(foreign, variant, null, 5m, null, null, null, null)], draft.Header.RowVersion)))).Code);

        // Lotul întreg e luat de ciornă; anulată, cantitatea redevine returnabilă.
        await Refused(() => Send(new GenerateSupplierReturn(rtNir, [ReceiptPick(receipt, 1m)], Today, null, "Încă unul")));
        Assert.True(await Send(new CancelSupplierReturn(saved.Id)));
        var again = await Send(new GenerateSupplierReturn(rtNir, [ReceiptPick(receipt, 10m)], Today, null, "Încă unul"));
        Assert.Equal(10m, Assert.Single((await Send(new GetSupplierReturn(again.Id))).Lines).QtyBase);
    }

    [Fact]
    public async Task A_manual_return_needs_its_right_and_a_price_and_validates_at_the_method_cost()
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (variant, uom) = await NewStockItem();
        await ValidatedReceipt(supplier, warehouse, variant, uom, 10m, 4m);
        var manual = new SaveSupplierReturn(null, null, supplier, warehouse, Today, "RON", null, "Retur comercial convenit", true, null, null, null, null,
            [new SupplierReturnLineInput(null, variant, uom, 2m, null, null, 4.5m, null)], null);

        Permissions.Remove(PurchasingPermissions.ReturnManual);
        Assert.Equal("PURCH_RETURN_MANUAL_NOT_ALLOWED", (await Refused(() => Send(manual))).Code);
        Permissions.Add(PurchasingPermissions.ReturnManual);
        Assert.Equal(CoreErrorCodes.Validation, (await Refused(() => Send(manual with { Lines = [new SupplierReturnLineInput(null, variant, uom, 2m, null, null, null, null)] }))).Code);

        var saved = await Send(manual);
        var detail = await Send(new GetSupplierReturn(saved.Id));
        Assert.Equal(("RT-MAN", 9m), (detail.Header.TransactionCode, detail.Header.NetAmountRon));
        var validated = await Send(new ValidateSupplierReturn(saved.Id));
        Assert.Equal(-8m, await Query<decimal>("SELECT CostAmount FROM inv.StockMovement WHERE Id = @Id", new { Id = validated.StockMovementIds.Single() }));
        Assert.Equal(8m, validated.CostAmountRon);   // costul stocului (4,00), nu prețul cerut furnizorului
        Assert.Empty(await Send(new ListSupplierReturns(SupplierReturnStatus.Draft, supplier)));
        Assert.Single(await Send(new ListSupplierReturns(SupplierReturnStatus.Validated, supplier)));
    }
}
