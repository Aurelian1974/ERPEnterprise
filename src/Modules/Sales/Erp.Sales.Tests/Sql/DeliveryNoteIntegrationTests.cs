using Erp.Core.Contracts;
using Erp.Sales.Application;
using Erp.Sales.Application.DeliveryNotes;
using Erp.Sales.Application.Orders;
using Erp.Sales.Application.Pricing;
using Erp.Sales.Application.Quotes;
using Erp.Sales.Application.Settings;
using Erp.Sales.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Sales.Tests.Sql;

/// <summary>
/// Avizul pe baza reala (02.03, V4.1): din comanda (AV-CV) cu restul DELIVER, validarea cu iesirea din stoc pe loturi si consumul rezervarii, comanda
/// inchisa la livrarea integrala, stornarea avizului nefacturat (AV-STO) cu intrarea la costul iesirii, oprirea comenzilor cu credit sau avans si avizul
/// fara comanda (AV-MAN).
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class DeliveryNoteIntegrationTests(SalesDatabase database) : SalesTestBase(database), IClassFixture<SalesDatabase>
{
    private static readonly DateOnly Today = SalesDays.Today(TimeProvider.System);

    private static string Unique(string prefix) => prefix + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAsync<ErpException>(action)).Code;

    protected override void Configure(IServiceCollection services) => services.AddSingleton<IStockLedger, FakeStockLedger>();

    private async Task Ensure()
    {
        await InTransaction(services => services.GetRequiredService<ISalesSettingsStore>().EnsureAsync(Database.CompanyId, 1, Ct));
        await Query<int>("UPDATE sales.SalesSettings SET ReservationHorizonDays = 14, ReserveOnConfirm = 1, PromiseMode = 1 WHERE CompanyId = @C; SELECT 1;",
            new { C = Database.CompanyId });
    }

    private Task<int> Transaction(string code) =>
        Query<int>("SELECT TOP (1) Id FROM core.TransactionType WHERE Module = 'sales' AND Code = @Code AND (CompanyId = @C OR CompanyId IS NULL) ORDER BY CompanyId DESC",
            new { Code = code, C = Database.CompanyId });

    private Task<int> Reason(byte kind) => Query<int>("SELECT TOP (1) Id FROM sales.ReasonCode WHERE Kind = @Kind AND IsActive = 1 ORDER BY Id", new { Kind = kind });

    private async Task<(int ListId, int Variant)> Catalog(decimal price)
    {
        var code = Unique("D");
        var itemId = await Query<int>("""
            DECLARE @Base int, @Set int;
            SELECT TOP (1) @Set = l.UomSetId, @Base = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
            INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
            VALUES (@Code, N'Articol ' + @Code, 1, @Set, @Base, (SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] > 0 ORDER BY Id), 1, 1);
            DECLARE @ItemId int = SCOPE_IDENTITY();
            INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@ItemId, @Base, 1);
            SELECT @ItemId;
            """, new { Code = code });
        var list = await Send(new SavePriceList(null, Unique("AV"), "Lista avizelor", PriceListKind.Sales, "RON", false, null, 0m, null, null, false, Today,
            null, null, false, true, null));
        var variant = await Query<int>("INSERT INTO core.ItemVariant (ItemId, Code, Name, CreatedBy) VALUES (@ItemId, @Code, @Name, 1); SELECT CAST(SCOPE_IDENTITY() AS int);",
            new { ItemId = itemId, Code = code, Name = $"Apă plată {code}" });
        await Send(new SavePriceListLine(null, list.Id, variant, null, 0m, price, null, Today, null, false, null, null));
        return (list.Id, variant);
    }

    private async Task<SalesOrderDetail> ConfirmedOrder(int partnerId, int listId, int warehouseId, int variant, decimal qty, decimal? advancePct = null)
    {
        var saved = await Send(new SaveSalesOrder(Id: null, TransactionTypeId: null, DocDate: Today, PartnerId: partnerId, DeliveryPointId: null, SalesAgentId: null,
            SalesChannelId: null, CustomerOrderRef: Unique("PO-"), CustomerOrderDate: Today, CurrencyCode: "RON", PriceListId: listId, PaymentTermDays: null,
            PaymentMethodId: null, ShippingMethodId: null, Incoterm: null, IncotermPlace: null, WarehouseId: warehouseId, RequestedDate: null,
            AllowPartialDelivery: null, ReservationPriority: 3, AdvancePct: advancePct, NoteToCustomer: null, NoteToWarehouse: null, InternalNote: null,
            Lines: [new SalesOrderLineInput(null, QuoteLineKind.Item, variant, null, qty, null, null, 0m, null, null, null, null)], RowVersion: null));
        await Send(new ConfirmSalesOrder(saved.Id, saved.RowVersion));

        // Baza e comuna cu testele creditului: oprirea de credit ramasa din limitele lor nu e subiectul acestor teste.
        await Query<int>("UPDATE sales.SalesOrder SET CreditHold = 0, CreditHoldReason = NULL WHERE Id = @Id; SELECT 1;", new { saved.Id });
        return await Send(new GetSalesOrder(saved.Id));
    }

    private static GenerationPick Pick(SalesOrderDetail order, decimal qty) =>
        new(SalesDocumentTypes.Order, order.Header.Id, order.Lines[0].Id, qty, null, null);

    private async Task<DeliveryNoteState> Deliver(SalesOrderDetail order, decimal qty)
    {
        var saved = await Send(new GenerateDeliveryNote(await Transaction("AV-CV"), [Pick(order, qty)]));
        return await Send(new ValidateDeliveryNote(saved.Id, saved.RowVersion));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V1-A3")]
    [Trait("Criteriu", "02.03-V4-A4")]
    public async Task A_delivery_note_from_the_order_issues_the_lots_consumes_the_reservation_and_keeps_the_rest_of_the_order_open()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Market Livrare SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(10m);
        FakeStockLedger.Lots[c.Variant] = [new LotAllocationDto(9101, "CKU1", "L2609-22", Today.AddDays(200), 2000m, 200, true),
            new LotAllocationDto(9102, "CKU2", "L2610-30", Today.AddDays(240), 1000m, 240, false)];
        FakeStockLedger.Costs[c.Variant] = 6.25m;
        var order = await ConfirmedOrder(partner, c.ListId, warehouse, c.Variant, 3000m);
        var line = order.Lines[0];
        Assert.Equal(3000m, FakeStockLedger.Open(line.Id));

        // Ciorna din comanda: 2.520 din 3.000, cu pretul si TVA-ul copiate proportional.
        var draft = await Send(new GenerateDeliveryNote(await Transaction("AV-CV"), [Pick(order, 2520m)]));
        var note = await Send(new GetDeliveryNote(draft.Id));
        Assert.Equal((SalesDeliveryNoteStatus.Draft, (string?)null, 25200m), (note.Header.Status, note.Header.Number, note.Header.NetAmount));
        Assert.Equal(Math.Round(line.VatAmount * 0.84m, 2), note.Header.VatAmount);
        Assert.Equal(2520m, (await Send(new GetSalesOrder(order.Header.Id))).Lines[0].DraftDeliveryQtyBase);

        // Validarea: numarul AV, doua loturi FEFO (2.000 + 520), cate o miscare ISSUE_SALE cu consumul rezervarii liniei comenzii, costul pe aviz.
        var validated = await Send(new ValidateDeliveryNote(draft.Id, draft.RowVersion));
        Assert.StartsWith("AV", validated.Number);
        note = await Send(new GetDeliveryNote(draft.Id));
        Assert.Equal(SalesDeliveryNoteStatus.Validated, note.Header.Status);
        Assert.Equal([(9101, 2000m), (9102, 520m)], note.Lots.Select(t => (t.LotId ?? 0, t.QtyBase)));
        var posting = FakeStockLedger.Postings[draft.Id];
        Assert.All(posting.Lines, l => Assert.Equal(("ISSUE_SALE", (long?)line.Id), (l.MovementTypeCode, l.ConsumesReservationOfSourceLineId)));
        Assert.Equal(-2520m, posting.Lines.Sum(l => l.QtyBase));
        Assert.Equal(15750m, note.Header.CostAmountRon);

        // Comanda: livrat 2.520, rest 480, rezervarea ramasa 480; evenimentul cu blocul 418.
        var after = await Send(new GetSalesOrder(order.Header.Id));
        Assert.Equal((2520m, 480m, 0m), (after.Lines[0].DeliveredQtyBase, after.Lines[0].OpenQtyBase, after.Lines[0].DraftDeliveryQtyBase));
        Assert.Equal(SalesOrderStatus.Confirmed, after.Header.Status);
        Assert.Equal(480m, FakeStockLedger.Open(line.Id));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%LivrareEfectuata%' AND Payload LIKE '%' + @N + '%'",
            new { N = validated.Number }));

        // Peste rest (600 > 480) refuza Nucleul (50045); avizul validat nu se mai modifica (52359).
        Assert.Equal(DocumentLinkErrorCodes.LinkQtyExceeded,
            await Error(async () => await Send(new GenerateDeliveryNote(await Transaction("AV-CV"), [Pick(order, 600m)]))));
        Assert.Equal("SALES_DN_VALIDATED_LOCKED", await Error(() => Send(new DeleteDeliveryNote(draft.Id, validated.RowVersion))));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V1-A7")]
    [Trait("Criteriu", "02.03-V4-A8")]
    public async Task Reversing_an_uninvoiced_delivery_note_returns_the_goods_at_the_issue_cost_and_gives_the_order_its_rest_back()
    {
        await Ensure();
        var partner = await Database.CreatePartner("HoReCa Storno SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(4m);
        FakeStockLedger.Costs[c.Variant] = 1.21m;
        var order = await ConfirmedOrder(partner, c.ListId, warehouse, c.Variant, 300m);
        var line = order.Lines[0];

        // Livrarea integrala inchide comanda si elibereaza rezervarea.
        var delivered = await Deliver(order, 300m);
        Assert.Equal(SalesOrderStatus.Closed, (await Send(new GetSalesOrder(order.Header.Id))).Header.Status);
        Assert.Equal(0m, FakeStockLedger.Open(line.Id));
        var note = await Send(new GetDeliveryNote(delivered.Id));
        var noteLine = note.Lines[0];

        // Refuzul a 24 buc: AV-STO intra la costul iesirii (1,21) pe acelasi lot, comanda redevine confirmata cu 24 de livrat si rezervate.
        var reasonId = await Reason(8);
        var reversal = await Send(new ReverseDeliveryNote(await Transaction("AV-STO"),
            [new GenerationPick(SalesDocumentTypes.DeliveryNote, note.Header.Id, noteLine.Id, 24m, null, null)], reasonId, "Refuz la livrare"));
        var reversed = await Send(new GetDeliveryNote(reversal.Id));
        Assert.Equal((true, note.Header.Id, SalesDeliveryNoteStatus.Validated), (reversed.Header.IsReversal, reversed.Header.ReversalOfId, reversed.Header.Status));
        Assert.Equal(96m, reversed.Header.NetAmount);
        var back = Assert.Single(FakeStockLedger.Postings[reversal.Id].Lines);
        Assert.Equal(("RETURN_FROM_CUSTOMER", 24m, (decimal?)1.21m), (back.MovementTypeCode, back.QtyBase, back.InboundUnitCost));
        Assert.Equal(29.04m, reversed.Header.CostAmountRon);
        var reopened = await Send(new GetSalesOrder(order.Header.Id));
        Assert.Equal((SalesOrderStatus.Confirmed, 276m, 24m, 24m), (reopened.Header.Status, reopened.Lines[0].DeliveredQtyBase, reopened.Lines[0].ReversedQtyBase,
            reopened.Lines[0].OpenQtyBase));
        Assert.Equal(24m, FakeStockLedger.Open(line.Id));
        Assert.Equal(SalesDeliveryNoteStatus.Validated, (await Send(new GetDeliveryNote(note.Header.Id))).Header.Status);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%AvizStornat%' AND Payload LIKE '%' + @N + '%'",
            new { N = reversal.Number }));

        // Partea facturata nu se storneaza (52016): 250 facturate din 276 ramase lasa doar 26.
        await Query<int>("""
            INSERT INTO core.DocumentLink (CompanyId, SourceModule, SourceDocumentType, SourceDocumentId, SourceLineId, DestModule, DestDocumentType, DestDocumentId,
                DestLineId, TransactionTypeId, ConsumptionGroup, Qty, State, CreatedBy)
            VALUES (@C, 'sales', 'Sales.DeliveryNote', @Note, @Line, 'sales', 'Sales.Invoice', 999999, 999999, @Tt, 'INVOICE', 250, 2, 1);
            SELECT 1;
            """, new { C = Database.CompanyId, Note = note.Header.Id, Line = noteLine.Id, Tt = await Transaction("AV-STO") });
        Assert.Equal("SALES_DELIVERY_ALREADY_INVOICED", await Error(async () => await Send(new ReverseDeliveryNote(await Transaction("AV-STO"),
            [new GenerationPick(SalesDocumentTypes.DeliveryNote, note.Header.Id, noteLine.Id, 30m, null, null)], reasonId))));

        // Restul nefacturat (26) se storneaza; avizul ramane validat (partea facturata nu se storneaza niciodata).
        await Send(new ReverseDeliveryNote(await Transaction("AV-STO"),
            [new GenerationPick(SalesDocumentTypes.DeliveryNote, note.Header.Id, noteLine.Id, 26m, null, null)], reasonId));
        var final = await Send(new GetSalesOrder(order.Header.Id));
        Assert.Equal((250m, 50m), (final.Lines[0].DeliveredQtyBase, final.Lines[0].OpenQtyBase));
    }

    [Fact]
    public async Task A_fully_reversed_delivery_note_becomes_reversed_and_its_order_gets_the_whole_reservation_back()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Storno Integral SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(2m);
        var order = await ConfirmedOrder(partner, c.ListId, warehouse, c.Variant, 100m);
        var delivered = await Deliver(order, 100m);
        var note = await Send(new GetDeliveryNote(delivered.Id));
        await Send(new ReverseDeliveryNote(await Transaction("AV-STO"),
            [new GenerationPick(SalesDocumentTypes.DeliveryNote, note.Header.Id, note.Lines[0].Id, 100m, null, null)], await Reason(7)));
        Assert.Equal(SalesDeliveryNoteStatus.Reversed, (await Send(new GetDeliveryNote(note.Header.Id))).Header.Status);
        var reopened = await Send(new GetSalesOrder(order.Header.Id));
        Assert.Equal((SalesOrderStatus.Confirmed, 0m, 100m), (reopened.Header.Status, reopened.Lines[0].DeliveredQtyBase, reopened.Lines[0].OpenQtyBase));
        Assert.Equal(100m, FakeStockLedger.Open(order.Lines[0].Id));

        // Livrarea din nou dupa stornare: restul DELIVER e iar 100.
        var again = await Deliver(order, 100m);
        Assert.StartsWith("AV", again.Number);
        Assert.Equal(SalesOrderStatus.Closed, (await Send(new GetSalesOrder(order.Header.Id))).Header.Status);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V4-A5")]
    public async Task An_order_on_credit_or_advance_hold_is_not_delivered()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Oprit Livrare SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(5m);
        var advance = await ConfirmedOrder(partner, c.ListId, warehouse, c.Variant, 10m, advancePct: 30m);
        Assert.True(advance.Header.AdvanceHold);
        Assert.Equal("SALES_ORDER_ADVANCE_HOLD", await Error(async () => await Send(new GenerateDeliveryNote(await Transaction("AV-CV"), [Pick(advance, 5m)]))));

        // Ciorna facuta inainte de oprire nu se mai valideaza.
        var order = await ConfirmedOrder(partner, c.ListId, warehouse, c.Variant, 10m);
        var draft = await Send(new GenerateDeliveryNote(await Transaction("AV-CV"), [Pick(order, 5m)]));
        await Query<int>("UPDATE sales.SalesOrder SET CreditHold = 1, CreditHoldReason = 1 WHERE Id = @Id; SELECT 1;", new { order.Header.Id });
        Assert.Equal("SALES_CREDIT_LIMIT_EXCEEDED", await Error(() => Send(new ValidateDeliveryNote(draft.Id, draft.RowVersion))));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V4-A3")]
    public async Task A_delivery_note_takes_the_orders_of_a_single_customer()
    {
        await Ensure();
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(5m);
        var first = await ConfirmedOrder(await Database.CreatePartner("Client Unu SRL"), c.ListId, warehouse, c.Variant, 10m);
        var second = await ConfirmedOrder(await Database.CreatePartner("Client Doi SRL"), c.ListId, warehouse, c.Variant, 10m);
        Assert.Equal("SALES_DN_MIXED_CUSTOMERS", await Error(async () =>
            await Send(new GenerateDeliveryNote(await Transaction("AV-CV"), [Pick(first, 5m), Pick(second, 5m)]))));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V1-A4")]
    public async Task Concurrent_delivery_notes_do_not_deliver_more_than_the_order()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Concurenta Livrare SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(5m);
        var order = await ConfirmedOrder(partner, c.ListId, warehouse, c.Variant, 3000m);
        var tt = await Transaction("AV-CV");
        var attempts = await Task.WhenAll(Enumerable.Range(0, 2).Select(async _ =>
        {
            try
            {
                await Send(new GenerateDeliveryNote(tt, [Pick(order, 2000m)]));
                return true;
            }
            catch (Exception ex) when (ex is ErpException or Microsoft.Data.SqlClient.SqlException)
            {
                TestContext.Current.TestOutputHelper?.WriteLine(ex.Message);
                return false;
            }
        }));
        Assert.Equal(1, attempts.Count(a => a));
        Assert.Equal(2000m, (await Send(new GetSalesOrder(order.Header.Id))).Lines[0].DraftDeliveryQtyBase);
    }

    [Fact]
    public async Task A_manual_delivery_note_prices_from_the_list_and_requires_the_transport_data_of_its_shipping_method()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Aviz Manual SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(7m);
        await Query<int>("UPDATE sales.PriceList SET IsDefault = 0 WHERE CompanyId = @C AND Id <> @L; UPDATE sales.PriceList SET IsDefault = 1 WHERE Id = @L; SELECT 1;",
            new { C = Database.CompanyId, L = c.ListId });
        var shipping = await Query<int>("SELECT Id FROM sales.ShippingMethod WHERE Code = N'PROPRIU'");
        var saved = await Send(new SaveDeliveryNote(null, null, Today, partner, null, warehouse, "RON", null, shipping, null, null, null, null, null, null, null,
            null, null, true, null, [new SalesDeliveryNoteLineInput(null, c.Variant, null, 12m, null, null, null, null)], null));
        var note = await Send(new GetDeliveryNote(saved.Id));
        Assert.Equal(("AV-MAN", 84m), (note.Header.TransactionCode, note.Header.NetAmount));

        // Transportul propriu cere vehiculul si soferul (52355); cu ele, validarea iese din stoc fara consum de rezervare.
        Assert.Equal("SALES_DN_TRANSPORT_DATA", await Error(() => Send(new ValidateDeliveryNote(saved.Id, saved.RowVersion))));
        var withVehicle = await Send(new SaveDeliveryNote(saved.Id, null, Today, partner, null, warehouse, "RON", null, shipping, null, "cj 07 exd", null,
            "Ion Șofer", null, null, null, null, null, true, null, [new SalesDeliveryNoteLineInput(null, c.Variant, null, 12m, null, null, null, null)],
            saved.RowVersion));
        var validated = await Send(new ValidateDeliveryNote(saved.Id, withVehicle.RowVersion));
        Assert.Equal("CJ 07 EXD", (await Send(new GetDeliveryNote(saved.Id))).Header.VehicleNo);
        var posted = Assert.Single(FakeStockLedger.Postings[validated.Id].Lines);
        Assert.Equal((-12m, (long?)null), (posted.QtyBase, posted.ConsumesReservationOfSourceLineId));
    }

    /// <summary>R109: valori acceptate una cate una, al caror produs nu incape in coloane: 400 cu mesaj, nu eroarea bazei (NET-10).</summary>
    [Fact]
    [Trait("Criteriu", "NET-10")]
    public async Task A_result_too_large_for_the_columns_is_refused_as_invalid()
    {
        await Ensure();
        var (list, variant) = await Catalog(9_000_000_000_000m);
        var error = await Assert.ThrowsAnyAsync<ErpException>(async () => await ConfirmedOrder(await Database.CreatePartner("Client Mare SRL"), list, FakeWarehouseLookup.Add(Database.CompanyId), variant, 9_000_000_000_000m));
        Assert.Equal(CoreErrorCodes.ValueTooLarge, error.Code);
    }
}
