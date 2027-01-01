using System.Text.Json;
using Erp.Core.Contracts;
using Erp.Finance.Application.Periods;
using Erp.Inventory.Contracts;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Application.Returns;
using Erp.Purchasing.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Returul la furnizor pe SQL Server real, cu Stocurile (02.04, A4 4.11, pasul A4.3): ieșirea la costul NIR-ului (cost impus, S3 3.2), lotul din NIR (53318), cantitatea cel mult
/// cea recepționată (grupul RETURN), motivul obligatoriu (53320), returul manual cu dreptul lui, anularea ciornei și blocul contabil cu TVA-ul nefacturat.
/// </summary>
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

    /// <summary>R105: două loturi de 0,4 cu factorul 0,333331 dau 2 × 0,133332, iar linia 0,266665; diferența stă pe ultimul lot, deci stocul și returul integral se potrivesc.</summary>
    [Theory]
    [Trait("Criteriu", "02.04-A4-A9")]
    [InlineData("0.333331", "0.133332", "0.133333")]
    [InlineData("0.333334", "0.133334", "0.133333")]
    public async Task The_rounding_difference_of_the_lots_goes_to_the_last_one(string factorText, string firstText, string lastText)
    {
        static decimal Parse(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
        var (factor, first, last) = (Parse(factorText), Parse(firstText), Parse(lastText));
        var (variant, _) = await NewStockItem(TrackingMode.Lot);
        var (supplier, warehouse) = (await NewSupplier(), await NewWarehouse());
        var received = await Send(new SaveGoodsReceipt(null, await TransactionId("NIR-MAN"), supplier, null, warehouse, Today, null, SupplierDocKind.DeliveryNote, Unique("AV "), Today, null,
            [new GoodsReceiptLineInput(null, variant, await SecondUnit(variant, factor), 0.8m, 0m, 100m, null, null, null, null, false, null, null,
                [new ReceiptTrackingInput(1, 0.4m, "L1", null, null, null, null), new ReceiptTrackingInput(2, 0.4m, "L2", null, null, null, null)])], null));
        await Send(new ValidateGoodsReceipt(received.Id));
        var receipt = await Send(new GetGoodsReceipt(received.Id));
        Assert.Equal([first, last], receipt.Tracking.OrderBy(t => t.Seq).Select(t => t.QtyBase));
        Assert.Equal(first + last, receipt.Lines[0].AcceptedQtyBase);
        Assert.Equal(first + last, await Query<decimal>("SELECT SUM(QtyOnHand) FROM inv.Stock WHERE WarehouseId = @warehouse AND ItemVariantId = @variant", new { warehouse, variant }));

        var saved = await Send(new GenerateSupplierReturn(await TransactionId("RT-NIR"), [ReceiptPick(receipt, 0.8m)], Today, null, "Retur integral", QtyInReceiptUom: true));
        var draft = await Send(new GetSupplierReturn(saved.Id));
        Assert.Equal([(first, 0.4m), (last, 0.4m)], draft.Lines.OrderBy(l => l.LineNumber).Select(l => (l.QtyBase, l.Qty)));

        // Ciorna salvată din nou fără schimbări păstrează și diferența de pe ultimul lot.
        var h = draft.Header;
        await Send(new SaveSupplierReturn(saved.Id, null, h.PartnerId, h.WarehouseId, h.ReturnDate, null, null, "Retur integral", true, null, null, null, null,
            [.. draft.Lines.Select(l => new SupplierReturnLineInput(l.SourceTrackingId, variant, null, l.Qty, null, null, null, null))], h.RowVersion));
        draft = await Send(new GetSupplierReturn(saved.Id));
        Assert.Equal(first + last, draft.Lines.Sum(l => l.QtyBase));

        // Ultimul lot micșorat, apoi mărit la loc până la tot ce a intrat: nici refuz, nici 0,000001 rămas.
        foreach (var qty in new[] { 0.3m, 0.4m })
        {
            await Send(new SaveSupplierReturn(saved.Id, null, h.PartnerId, h.WarehouseId, h.ReturnDate, null, null, "Retur integral", true, null, null, null, null,
                [.. draft.Lines.Select(l => new SupplierReturnLineInput(l.SourceTrackingId, variant, null, l.LineNumber == 2 ? qty : l.Qty, null, null, null, null))],
                draft.Header.RowVersion));
            draft = await Send(new GetSupplierReturn(saved.Id));
        }

        Assert.Equal([first, last], draft.Lines.OrderBy(l => l.LineNumber).Select(l => l.QtyBase));
        await Send(new ValidateSupplierReturn(saved.Id));
        Assert.Equal(0m, await Query<decimal>("SELECT SUM(QtyOnHand) FROM inv.Stock WHERE WarehouseId = @warehouse AND ItemVariantId = @variant", new { warehouse, variant }));
    }

    /// <summary>Două retururi de câte 0,5 cu factorul 0,333333 se rotunjesc la 0,166667 fiecare; al doilea ia restul, nu e refuzat pentru 0,000001.</summary>
    [Fact]
    [Trait("Criteriu", "02.04-A4-A9")]
    public async Task A_second_partial_return_takes_exactly_the_rest_of_the_line()
    {
        var (variant, _) = await NewStockItem();
        var received = await Send(new SaveGoodsReceipt(null, await TransactionId("NIR-MAN"), await NewSupplier(), null, await NewWarehouse(), Today, null, SupplierDocKind.DeliveryNote,
            Unique("AV "), Today, null,
            [new GoodsReceiptLineInput(null, variant, await SecondUnit(variant, 0.333333m), 1m, 0m, 100m, null, null, null, null, false, null, null, null)], null));
        await Send(new ValidateGoodsReceipt(received.Id));
        var receipt = await Send(new GetGoodsReceipt(received.Id));
        var rtNir = await TransactionId("RT-NIR");
        var bases = new List<(decimal, decimal)>();
        for (var i = 0; i < 2; i++)
        {
            var part = await Send(new GenerateSupplierReturn(rtNir, [ReceiptPick(receipt, 0.5m)], Today, null, "Retur pe jumătate", QtyInReceiptUom: true));
            var line = Assert.Single((await Send(new GetSupplierReturn(part.Id))).Lines);
            bases.Add((line.QtyBase, line.NetAmountRon));
        }

        Assert.Equal([(0.166667m, 50m), (0.166666m, 50m)], bases);
    }

    /// <summary>Loturile care nu acoperă cantitatea acceptată rămân cum au fost scrise: lipsa nu se ascunde în ultimul lot, iar validarea o refuză.</summary>
    [Fact]
    [Trait("Criteriu", "02.04-A4-A9")]
    public async Task Lots_that_do_not_cover_the_accepted_quantity_are_not_topped_up()
    {
        var (variant, uom) = await NewStockItem(TrackingMode.Lot);
        var received = await Send(new SaveGoodsReceipt(null, await TransactionId("NIR-MAN"), await NewSupplier(), null, await NewWarehouse(), Today, null, SupplierDocKind.DeliveryNote,
            Unique("AV "), Today, null,
            [new GoodsReceiptLineInput(null, variant, uom, 10m, 0m, 5m, null, null, null, null, false, null, null,
                [new ReceiptTrackingInput(1, 4m, "L1", null, null, null, null), new ReceiptTrackingInput(2, 5m, "L2", null, null, null, null)])], null));
        Assert.Equal([4m, 5m], (await Send(new GetGoodsReceipt(received.Id))).Tracking.OrderBy(t => t.Seq).Select(t => t.QtyBase));
        Assert.Equal(PurchaseReceiptErrorCodes.ReceiptTrackingIncomplete, (await Refused(() => Send(new ValidateGoodsReceipt(received.Id)))).Code);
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

    /// <summary>
    /// Returul scoate exact valoarea cu care marfa a intrat, deci nici stocul, nici 408 nu rămân cu bani: 3 loturi din 10,00 lei intră și ies cu 3,33 + 3,34 + 3,33, iar 2.000
    /// de baxuri de 12 a 10,00 lei, returnate în trei rânduri, scot împreună 20.000,00 lei, nu 24.000 × 0,833333.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "R313")]
    public async Task The_returned_goods_leave_at_the_value_they_entered_with()
    {
        var (supplier, warehouse, rtNir) = (await NewSupplier(), await NewWarehouse(), await TransactionId("RT-NIR"));
        var (lots, _) = await NewStockItem(TrackingMode.Lot);
        var (boxes, _) = await NewStockItem();
        async Task<GoodsReceiptDetail> Received(GoodsReceiptLineInput line)
        {
            var saved = await Send(new SaveGoodsReceipt(null, await TransactionId("NIR-MAN"), supplier, null, warehouse, Today, null, SupplierDocKind.DeliveryNote, Unique("AV "),
                Today, null, [line], null));
            await Send(new ValidateGoodsReceipt(saved.Id));
            return await Send(new GetGoodsReceipt(saved.Id));
        }

        async Task<decimal> Returned(GoodsReceiptDetail receipt, decimal qty) => (await Send(new ValidateSupplierReturn(
            (await Send(new GenerateSupplierReturn(rtNir, [ReceiptPick(receipt, qty)], Today, null, "Neconform"))).Id))).CostAmountRon;
        Task<IReadOnlyList<(decimal Qty, decimal Cost)>> Movements(int variant) => QueryList<(decimal, decimal)>(
            "SELECT QtyBase, CostAmount FROM inv.StockMovement WHERE WarehouseId = @warehouse AND ItemVariantId = @variant ORDER BY Id", new { warehouse, variant });

        static ReceiptTrackingInput Lot(short seq) => new(seq, 1m, $"L{seq}", null, null, null, null);
        var three = await Received(new GoodsReceiptLineInput(null, lots, null, 3m, 0m, 3.333333m, null, null, null, null, false, null, null, [Lot(1), Lot(2), Lot(3)]));
        Assert.Equal(10m, await Returned(three, 3m));
        Assert.Equal([(1m, 3.33m), (1m, 3.34m), (1m, 3.33m), (-1m, -3.33m), (-1m, -3.34m), (-1m, -3.33m)], await Movements(lots));

        var many = await Received(new GoodsReceiptLineInput(null, boxes, await SecondUnit(boxes, 12m), 2000m, 0m, 10m, null, null, null, null, false, null, null, null));
        Assert.Equal((5_833.33m, 5_833.34m, 8_333.33m), (await Returned(many, 7_000m), await Returned(many, 7_000m), await Returned(many, 10_000m)));
        Assert.Equal((0m, 0m), ((await Movements(boxes)).Sum(m => m.Qty), (await Movements(boxes)).Sum(m => m.Cost)));
        // La returul în părți, un ban poate trece de la o parte la alta ca ajustare (straturile se rotunjesc altfel); împreună sunt zero, ca stocul.
        Assert.Equal((0m, 0m), await Query<(decimal, decimal)>("""
            SELECT ISNULL((SELECT SUM(a.Amount) FROM inv.CostAdjustment AS a JOIN inv.StockMovement AS m ON m.Id = a.MovementId WHERE m.WarehouseId = @warehouse), 0),
                   (SELECT SUM(CostOnHand) FROM inv.Stock WHERE WarehouseId = @warehouse);
            """, new { warehouse }));
    }

    /// <summary>Fără Stocuri licențiate, NIR-ul pune pe 408 valoarea liniei, iar returul scoate tot atât: rândul de urmărire își ține valoarea și fără mișcare.</summary>
    [Fact]
    [Trait("Criteriu", "R313")]
    public async Task Without_the_stock_module_the_returned_goods_leave_at_the_value_of_the_receipt()
    {
        var (variant, _) = await NewStockItem(TrackingMode.Lot);
        static ReceiptTrackingInput Lot(short seq) => new(seq, 1m, $"L{seq}", null, null, null, null);
        var saved = await Send(new SaveGoodsReceipt(null, await TransactionId("NIR-MAN"), await NewSupplier(), null, await NewWarehouse(), Today, null, SupplierDocKind.DeliveryNote,
            Unique("AV "), Today, null,
            [new GoodsReceiptLineInput(null, variant, null, 3m, 0m, 3.333333m, null, null, null, null, false, null, null, [Lot(1), Lot(2), Lot(3)])], null));
        await InTransaction(sp => ActivatorUtilities.CreateInstance<GoodsReceiptPosting>(sp, new NoStockLedger()).ValidateAsync(saved.Id, false, Ct));
        var receipt = await Send(new GetGoodsReceipt(saved.Id));
        Assert.All(receipt.Tracking, t => Assert.Null(t.StockMovementId));

        var draft = await Send(new GenerateSupplierReturn(await TransactionId("RT-NIR"), [ReceiptPick(receipt, 3m)], Today, null, "Neconform"));
        await InTransaction(sp => ActivatorUtilities.CreateInstance<ValidateSupplierReturnHandler>(sp, new NoStockLedger()).Handle(new ValidateSupplierReturn(draft.Id), Ct));
        var returned = await Send(new GetSupplierReturn(draft.Id));
        Assert.Equal(10m, returned.Header.CostAmountRon);
        Assert.Equal([3.33m, 3.34m, 3.33m], returned.Lines.OrderBy(l => l.LineNumber).Select(l => l.CostAmountRon!.Value));
    }

    /// <summary>
    /// Stornarea (A4 4.11; R216) pune marfa la loc la costul cu care a ieșit, pe loturile ei, deși media gestiunii s-a schimbat între timp; cantitatea redevine returnabilă, iar
    /// NIR-ul se poate storna.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A4-A9")]
    public async Task A_reversed_return_brings_the_goods_back_on_their_lots_at_the_cost_they_left_with()
    {
        var (warehouse, supplier) = (await NewWarehouse(), await NewSupplier());
        var (variant, uom) = await NewStockItem(TrackingMode.Lot);
        var (lotA, lotB) = (Unique("L"), Unique("L"));
        var received = await Send(new SaveGoodsReceipt(null, await TransactionId("NIR-MAN"), supplier, null, warehouse, Today, null, SupplierDocKind.DeliveryNote,
            Unique("AV "), Today, null,
            [new GoodsReceiptLineInput(null, variant, uom, 10m, 0m, 5m, null, null, null, null, false, null, null,
                [new ReceiptTrackingInput(1, 4m, lotA, null, null, null, null), new ReceiptTrackingInput(2, 6m, lotB, null, null, null, null)])], null));
        await Send(new ValidateGoodsReceipt(received.Id));
        var receipt = await Send(new GetGoodsReceipt(received.Id));
        var saved = await Send(new GenerateSupplierReturn(await TransactionId("RT-NIR"), [ReceiptPick(receipt, 7m)], Today, null, "Lot neconform"));
        await Send(new ValidateSupplierReturn(saved.Id));
        await ValidatedReceipt(supplier, warehouse, variant, uom, 10m, 9m, Unique("L"));

        var reversal = await Send(new ReverseSupplierReturn(saved.Id, null, " Lot găsit bun "));
        var document = await Send(new GetSupplierReturn(reversal.ReversalId));
        Assert.Equal(("Lot găsit bun", 35m, 35m), (document.Header.Reason, document.Header.NetAmountRon, document.Header.CostAmountRon));
        Assert.Equal([(lotA, 4m, 20m), (lotB, 3m, 15m)], document.Lines.Select(l => (l.LotCode!, l.QtyBase, l.CostAmountRon!.Value)));
        Assert.Equal(2, reversal.StockMovementIds.Count);
        Assert.Equal([(4m, 20m), (3m, 15m)], await QueryList<(decimal, decimal)>("SELECT QtyBase, CostAmount FROM inv.StockMovement WHERE Id IN @ids ORDER BY QtyBase DESC",
            new { ids = reversal.StockMovementIds }));
        Assert.Equal([(lotA, 4m), (lotB, 6m)], (await QueryList<(string Lot, decimal Qty)>("""
            SELECT l.LotCode, SUM(s.QtyOnHand) FROM inv.Stock AS s JOIN inv.Lot AS l ON l.Id = s.LotId
            WHERE s.WarehouseId = @warehouse AND l.LotCode IN (@lotA, @lotB) GROUP BY l.LotCode;
            """, new { warehouse, lotA, lotB })).OrderBy(l => l.Qty));

        // Cantitatea întreagă se poate returna din nou; fără retururi valabile, și NIR-ul se poate storna.
        var again = await Send(new GenerateSupplierReturn(await TransactionId("RT-NIR"), [ReceiptPick(receipt, 10m)], Today, null, "Tot lotul"));
        await Send(new CancelSupplierReturn(again.Id));
        await Send(new ReverseGoodsReceipt(received.Id, null, Today, "Greșeală"));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A4-A9")]
    public async Task A_return_is_reversed_only_in_its_company_in_an_allowed_warehouse_and_in_an_open_month()
    {
        var warehouse = await NewWarehouse();
        var (variant, uom) = await NewStockItem();
        var receipt = await ValidatedReceipt(await NewSupplier(), warehouse, variant, uom, 10m, 4m);
        var saved = await Send(new GenerateSupplierReturn(await TransactionId("RT-NIR"), [ReceiptPick(receipt, 4m)], Today, null, "Marfă neconformă"));
        await Send(new ValidateSupplierReturn(saved.Id));
        Task<SupplierReturnReversed> Reverse(DateOnly? date = null, int? company = null) => Send(new ReverseSupplierReturn(saved.Id, date, "Greșeală"), companyId: company);

        Assert.Equal("PURCH_NOT_FOUND", (await Refused(async () => await Reverse(company: await NewCompany()))).Code);
        Permissions.Remove(PurchasingPermissions.ReturnValidate);
        Assert.Equal(CoreErrorCodes.Forbidden, (await Refused(() => Reverse())).Code);
        Permissions.Add(PurchasingPermissions.ReturnValidate);
        var dimension = await Query<int>("SELECT DimensionValueId FROM inv.Warehouse WHERE Id = @warehouse", new { warehouse });
        DeniedDimensionValues.Add(dimension);
        Assert.Equal(PurchaseReceiptErrorCodes.ReceiptWarehouseInvalid, (await Refused(() => Reverse())).Code);
        DeniedDimensionValues.Remove(dimension);

        // O lună închisă, dintr-un an în care nu mai lucrează niciun test.
        await InTransaction(async sp => await sp.GetRequiredService<IAccountingPeriodStore>().CreateYearAsync(Database.CompanyId, 2019, new DateOnly(2019, 1, 1),
            new DateOnly(2019, 12, 31), 1, Database.AdminId, Ct));
        await Execute("""
            UPDATE fin.AccountingPeriod SET Status = 3 WHERE CompanyId = @company AND StartDate = '2019-03-01';
            UPDATE purch.SupplierReturn SET ReturnDate = '2019-03-10' WHERE Id = @id;
            """, new { company = Database.CompanyId, id = saved.Id });
        Assert.Equal(CoreErrorCodes.PeriodClosed, (await Refused(() => Reverse(new DateOnly(2019, 3, 15)))).Code);
        Assert.Equal((SupplierReturnStatus.Validated, null, 6m), ((await Send(new GetSupplierReturn(saved.Id))).Header.Status,
            (await Send(new GetSupplierReturn(saved.Id))).Header.ReversedById,
            await Query<decimal>("SELECT SUM(QtyOnHand) FROM inv.Stock WHERE WarehouseId = @warehouse", new { warehouse })));
        await Reverse();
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

        // R106: cantitatea și prețul sunt în limite, dar valoarea liniei sau a documentului nu încape în coloane: 400 pe câmp, nu eroarea de depășire a bazei.
        async Task<string> TooLarge(params (decimal Qty, decimal Price)[] lines) =>
            Assert.Single(Assert.IsType<ErpValidationException>(await Refused(() => Send(manual with
            {
                Lines = [.. lines.Select(l => new SupplierReturnLineInput(null, variant, uom, l.Qty, null, null, l.Price, null))],
            }))).Errors).Key;
        Assert.Equal("lines[0].qty", await TooLarge((9_999_999_999_999m, 9_999_999_999_999m)));
        Assert.Equal("lines[1].qty", await TooLarge((1m, 1m), (10_000_000m, 1_000_000m)));
        Assert.Equal("lines", await TooLarge((1m, 6_000_000_000_000m), (1m, 6_000_000_000_000m)));

        // Aceeași cantitate și aceeași valoare încap singure; nu încap cantitatea în UM de bază (factor 3), respectiv valoarea în lei (curs 5).
        var large = new SupplierReturnLineInput(null, variant, uom, 4_000_000_000_000m, null, null, 1m, null);
        await Execute("""
            INSERT INTO core.ExchangeRate (CurrencyCode, RateDate, Rate, Multiplier, Source, CreatedBy)
            SELECT 'EUR', d.RateDate, 5, 1, 'BNR', 1 FROM (VALUES (CONVERT(date, @today)), (DATEADD(day, -1, CONVERT(date, @today)))) d (RateDate)
            WHERE NOT EXISTS (SELECT 1 FROM core.ExchangeRate r WHERE r.CurrencyCode = 'EUR' AND r.RateDate = d.RateDate);
            """, new { today = Today.ToDateTime(TimeOnly.MinValue) });
        foreach (var refused in new[]
        {
            manual with { Lines = [large with { UomId = await SecondUnit(variant, 3m) }] },
            manual with { CurrencyCode = "EUR", Lines = [large] },
        })
        {
            var error = Assert.IsType<ErpValidationException>(await Refused(() => Send(refused)));
            Assert.Equal("lines[0].qty", Assert.Single(error.Errors).Key);
        }

        var saved = await Send(manual);
        var detail = await Send(new GetSupplierReturn(saved.Id));
        Assert.Equal(("RT-MAN", 9m), (detail.Header.TransactionCode, detail.Header.NetAmountRon));
        var validated = await Send(new ValidateSupplierReturn(saved.Id));
        Assert.Equal(-8m, await Query<decimal>("SELECT CostAmount FROM inv.StockMovement WHERE Id = @Id", new { Id = validated.StockMovementIds.Single() }));
        Assert.Equal(8m, validated.CostAmountRon);   // costul stocului (4,00), nu prețul cerut furnizorului
        Assert.Empty(await Send(new ListSupplierReturns(SupplierReturnStatus.Draft, supplier)));
        Assert.Single(await Send(new ListSupplierReturns(SupplierReturnStatus.Validated, supplier)));
    }

    /// <summary>Linia manuală fără lot scris, la un articol pe loturi, iese din mai multe loturi (FEFO): costul ei e suma mișcărilor, iar stornarea le întoarce pe toate.</summary>
    [Fact]
    [Trait("Criteriu", "02.04-A4-A9")]
    public async Task A_manual_return_without_a_lot_leaves_from_several_lots_and_its_reversal_brings_all_of_them_back()
    {
        var (warehouse, supplier) = (await NewWarehouse(), await NewSupplier());
        var (variant, uom) = await NewStockItem(TrackingMode.Lot);
        await ValidatedReceipt(supplier, warehouse, variant, uom, 4m, 5m, Unique("L"));
        await ValidatedReceipt(supplier, warehouse, variant, uom, 6m, 7m, Unique("L"));
        Task<IReadOnlyList<decimal>> Lots() => QueryList<decimal>(
            "SELECT QtyOnHand FROM inv.Stock WHERE WarehouseId = @warehouse AND ItemVariantId = @variant AND QtyOnHand <> 0 ORDER BY QtyOnHand", new { warehouse, variant });

        var saved = await Send(new SaveSupplierReturn(null, null, supplier, warehouse, Today, "RON", null, "Retur comercial convenit", false, null, null, null, null,
            [new SupplierReturnLineInput(null, variant, uom, 10m, null, null, 8m, null)], null));
        var validated = await Send(new ValidateSupplierReturn(saved.Id));
        var line = Assert.Single((await Send(new GetSupplierReturn(saved.Id))).Lines);
        Assert.Equal((2, 62m, 62m, 6.2m), (validated.StockMovementIds.Count, validated.CostAmountRon, line.CostAmountRon, line.UnitCostRon));
        Assert.Empty(await Lots());

        var reversal = await Send(new ReverseSupplierReturn(saved.Id, null, "Furnizorul a renunțat"));
        var document = await Send(new GetSupplierReturn(reversal.ReversalId));
        Assert.Equal((2, 62m, 62m), (reversal.StockMovementIds.Count, document.Header.CostAmountRon, Assert.Single(document.Lines).CostAmountRon));
        Assert.Equal([4m, 6m], await Lots());
    }

    /// <summary>
    /// NIR-ul unui articol urmărit numai pe lot, recepționat cu termen scris (Stocurile nu îl țin): rândul lui are lotul intrat, deci returul iese din el, nu din cel mai
    /// vechi. Pe NIR-ul validat înainte de R313 lotul lipsește: returul iese din mai multe loturi (FEFO), iar valoarea liniei se împarte pe ele, o singură dată.
    /// </summary>
    [Theory]
    [Trait("Criteriu", "R313")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_return_from_a_receipt_leaves_once_with_the_value_of_its_line_whatever_the_lots(bool lotKnown)
    {
        var (warehouse, supplier) = (await NewWarehouse(), await NewSupplier());
        var (variant, uom) = await NewStockItem(TrackingMode.Lot);
        await ValidatedReceipt(supplier, warehouse, variant, uom, 4m, 10m, Unique("A"));
        var code = Unique("B");
        var receipt = await ValidatedReceipt(supplier, warehouse, variant, uom, 10m, 10m, code);
        var row = Assert.Single(receipt.Tracking);
        Assert.Equal(code, await Query<string>("SELECT LotCode FROM inv.Lot WHERE Id = @LotId", new { row.LotId }));
        if (!lotKnown)
        {
            await Execute("UPDATE purch.GoodsReceiptLineTracking SET LotId = NULL WHERE Id = @Id", new { row.Id });
        }

        var saved = await Send(new GenerateSupplierReturn(await TransactionId("RT-NIR"), [ReceiptPick(receipt, 10m)], Today, null, "Marfă neconformă"));
        var validated = await Send(new ValidateSupplierReturn(saved.Id));
        var line = Assert.Single((await Send(new GetSupplierReturn(saved.Id))).Lines);
        Assert.Equal((100m, 100m), (validated.CostAmountRon, line.CostAmountRon));
        var moves = await QueryList<(decimal Qty, decimal Cost)>("SELECT QtyBase, CostAmount FROM inv.StockMovement WHERE Id IN @StockMovementIds ORDER BY Id", new { validated.StockMovementIds });
        Assert.Equal(lotKnown ? [(-10m, -100m)] : [(-4m, -40m), (-6m, -60m)], moves);
        Assert.Equal((4m, 40m), await Query<(decimal, decimal)>("SELECT SUM(QtyOnHand), SUM(CostOnHand) FROM inv.Stock WHERE WarehouseId = @warehouse AND ItemVariantId = @variant",
            new { warehouse, variant }));
    }

    /// <summary>R109: valori acceptate una cate una, al caror produs nu incape in coloane: 400 cu mesaj, nu eroarea bazei (NET-10).</summary>
    [Fact]
    [Trait("Criteriu", "NET-10")]
    public async Task A_result_too_large_for_the_columns_is_refused_as_invalid()
    {
        var (variant, uom) = await NewStockItem();
        var order = new SavePurchaseOrder(null, await NewSupplier(), Today, null, await NewWarehouse(), null, null, null, null, null, null, null, null, null, null, null, null,
            [OrderLine(variant, uom, 9_000_000_000_000m, 9_000_000_000_000m)], null);
        Assert.Equal(CoreErrorCodes.ValueTooLarge, (await Refused(() => Send(order, Database.BuyerId))).Code);
    }
}
