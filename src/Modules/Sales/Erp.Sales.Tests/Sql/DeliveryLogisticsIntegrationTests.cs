using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Sales.Application;
using Erp.Sales.Application.Consignment;
using Erp.Sales.Application.DeliveryNotes;
using Erp.Sales.Application.DeliveryOrders;
using Erp.Sales.Application.DeliveryPlans;
using Erp.Sales.Application.Orders;
using Erp.Sales.Application.Pricing;
using Erp.Sales.Application.Quotes;
using Erp.Sales.Application.Settings;
using Erp.Sales.Contracts;
using Erp.Sales.Infrastructure.DeliveryOrders;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Sales.Tests.Sql;

/// <summary>
/// Livrarea pe baza reala (02.03, V4.2): dispozitia de livrare (DL-CV) cu rezervarea pe loturi, diferentele cu motiv si avizul AV-DL, gestiunile cu sau
/// fara dispozitie, consignatia (AV-CSG si raportul de consum), plecarea si confirmarea cu refuzul, avizele nefacturate si vehiculele.
/// </summary>
[Trait("Category", "Integration")]
public sealed class DeliveryLogisticsIntegrationTests(SalesDatabase database) : SalesTestBase(database), IClassFixture<SalesDatabase>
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
        var code = Unique("L");
        var itemId = await Query<int>("""
            DECLARE @Base int, @Set int;
            SELECT TOP (1) @Set = l.UomSetId, @Base = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
            INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
            VALUES (@Code, N'Articol ' + @Code, 1, @Set, @Base, (SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] > 0 ORDER BY Id), 1, 1);
            DECLARE @ItemId int = SCOPE_IDENTITY();
            INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@ItemId, @Base, 1);
            SELECT @ItemId;
            """, new { Code = code });
        var list = await Send(new SavePriceList(null, Unique("DL"), "Lista dispozitiilor", PriceListKind.Sales, "RON", false, null, 0m, null, null, false, Today,
            null, null, false, true, null));
        var variant = await Query<int>("INSERT INTO core.ItemVariant (ItemId, Code, Name, CreatedBy) VALUES (@ItemId, @Code, @Name, 1); SELECT CAST(SCOPE_IDENTITY() AS int);",
            new { ItemId = itemId, Code = code, Name = $"Ceai verde {code}" });
        await Send(new SavePriceListLine(null, list.Id, variant, null, 0m, price, null, Today, null, false, null, null));
        return (list.Id, variant);
    }

    private async Task<SalesOrderDetail> ConfirmedOrder(int partnerId, int listId, int warehouseId, int variant, decimal qty)
    {
        var saved = await Send(new SaveSalesOrder(Id: null, TransactionTypeId: null, DocDate: Today, PartnerId: partnerId, DeliveryPointId: null, SalesAgentId: null,
            SalesChannelId: null, CustomerOrderRef: Unique("PO-"), CustomerOrderDate: Today, CurrencyCode: "RON", PriceListId: listId, PaymentTermDays: null,
            PaymentMethodId: null, ShippingMethodId: null, Incoterm: null, IncotermPlace: null, WarehouseId: warehouseId, RequestedDate: null,
            AllowPartialDelivery: null, ReservationPriority: 3, AdvancePct: null, NoteToCustomer: null, NoteToWarehouse: null, InternalNote: null,
            Lines: [new SalesOrderLineInput(null, QuoteLineKind.Item, variant, null, qty, null, null, 0m, null, null, null, null)], RowVersion: null));
        await Send(new ConfirmSalesOrder(saved.Id, saved.RowVersion));
        await Query<int>("UPDATE sales.SalesOrder SET CreditHold = 0, CreditHoldReason = NULL WHERE Id = @Id; SELECT 1;", new { saved.Id });
        return await Send(new GetSalesOrder(saved.Id));
    }

    private static GenerationPick Pick(SalesOrderDetail order, decimal qty) => new(SalesDocumentTypes.Order, order.Header.Id, order.Lines[0].Id, qty, null, null);

    private static decimal Held(long pickId) => FakeStockLedger.Reservations.TryGetValue(("sales", -pickId), out var r) ? r.QtyBase : 0m;

    [Fact]
    [Trait("Criteriu", "02.03-V4-A1")]
    [Trait("Criteriu", "02.03-V4-A2")]
    public async Task A_released_delivery_order_reserves_the_lots_a_short_pick_needs_a_reason_and_its_note_leaves_the_difference_on_the_order()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Market Dispozitie SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(10m);
        FakeStockLedger.Lots[c.Variant] = [new LotAllocationDto(9301, "CKU31", "L2611-07", Today.AddDays(150), 200m, 150, true),
            new LotAllocationDto(9302, "CKU32", "L2610-30", Today.AddDays(200), 200m, 200, false)];
        var order = await ConfirmedOrder(partner, c.ListId, warehouse, c.Variant, 300m);
        var line = order.Lines[0];

        // Ciorna din comanda: linia cere 300.
        var draft = await Send(new GenerateDeliveryOrder(await Transaction("DL-CV"), [Pick(order, 300m)], Today));
        var detail = await Send(new GetDeliveryOrder(draft.Id));
        Assert.Equal((DeliveryOrderStatus.Draft, 300m), (detail.Header.Status, detail.Lines.Single().QtyRequested));

        // Lansarea: propunerea FEFO 200 + 100, rezervarile specifice pe alegeri, rezervarea generica a liniei comenzii scade la zero.
        var released = await Send(new ReleaseDeliveryOrder(draft.Id, draft.RowVersion));
        detail = await Send(new GetDeliveryOrder(draft.Id));
        Assert.Equal(DeliveryOrderStatus.Released, detail.Header.Status);
        Assert.Equal([(9301, 200m), (9302, 100m)], detail.Picks.Select(p => (p.LotId ?? 0, p.QtyProposed)));
        Assert.Equal([200m, 100m], detail.Picks.Select(p => Held(p.Id)));
        Assert.Equal(0m, FakeStockLedger.Open(line.Id));

        // Cantitatea in pregatire nu mai poate pleca pe un aviz direct din comanda.
        Assert.Equal("SALES_DELIVERY_OVER_OPEN", await Error(async () => await Send(new GenerateDeliveryNote(await Transaction("AV-CV"), [Pick(order, 1m)]))));

        // Retragerea in ciorna: alegerile si rezervarile lor dispar, linia comenzii isi ia rezervarea generica inapoi.
        var picks = detail.Picks.Select(p => p.Id).ToList();
        var withdrawn = await Send(new WithdrawDeliveryOrder(draft.Id, released.RowVersion));
        detail = await Send(new GetDeliveryOrder(draft.Id));
        Assert.Equal((DeliveryOrderStatus.Draft, 0), (detail.Header.Status, detail.Picks.Count));
        Assert.All(picks, p => Assert.Equal(0m, Held(p)));
        Assert.Equal(300m, FakeStockLedger.Open(line.Id));

        // Pregatirea scurta: 200 + 76 din 300; fara motiv, incheierea e refuzata (52353).
        released = await Send(new ReleaseDeliveryOrder(draft.Id, withdrawn.RowVersion));
        var lineId = (await Send(new GetDeliveryOrder(draft.Id))).Lines.Single().Id;
        var picked = await Send(new RecordDeliveryOrderPick(draft.Id, [new DeliveryPickLineInput(lineId,
            [new DeliveryPickInput(9301, null, "L2611-07", Today.AddDays(150), 200m, null), new DeliveryPickInput(9302, null, "L2610-30", Today.AddDays(200), 76m, null)],
            null)], released.RowVersion));
        Assert.Equal("SALES_PICK_DIFFERENCE_REASON", await Error(() => Send(new CompleteDeliveryOrderPicking(draft.Id, picked.RowVersion))));
        picked = await Send(new RecordDeliveryOrderPick(draft.Id, [new DeliveryPickLineInput(lineId,
            [new DeliveryPickInput(9301, null, "L2611-07", Today.AddDays(150), 200m, null), new DeliveryPickInput(9302, null, "L2610-30", Today.AddDays(200), 76m, null)],
            await Reason(8))], picked.RowVersion));
        await Send(new CompleteDeliveryOrderPicking(draft.Id, picked.RowVersion));
        detail = await Send(new GetDeliveryOrder(draft.Id));
        Assert.Equal((DeliveryOrderStatus.Picked, 276m), (detail.Header.Status, detail.Lines.Single().QtyPicked));
        // Diferenta la pregatire intra in jurnalul de exceptii (V7 3.7), pe linia dispozitiei, cu motivul din nomenclator.
        var logged = await Query<(long, string, string)>("""
            SELECT DocLineId, Reason, Details FROM sales.ExceptionLog WHERE ExceptionCode = 'PICK_DIFFERENCE' AND DocType = 'Sales.DeliveryOrder' AND DocId = @Id
            """, new { draft.Id });
        Assert.Equal(lineId, logged.Item1);
        Assert.StartsWith(await Query<string>("SELECT Code FROM sales.ReasonCode WHERE Id = @Id", new { Id = await Reason(8) }) + " – ", logged.Item2);
        Assert.Contains("\"QtyPicked\":276", logged.Item3, StringComparison.Ordinal);
        Assert.Equal(24m, (await Send(new GetSalesOrder(order.Header.Id))).Lines[0].OpenQtyBase - 276m);

        // Avizul AV-DL din dispozitie: loturile pregatite, ciorna blocata la editare (52351), iesirea consuma rezervarea fiecarei alegeri.
        var noteId = Assert.Single(await Send(new GenerateDeliveryNotesFromOrder(draft.Id)));
        var note = await Send(new GetDeliveryNote(noteId));
        Assert.Equal((draft.Id, 276m), (note.Header.DeliveryOrderId ?? 0, note.Lines.Sum(l => l.QtyBase)));
        Assert.Equal("SALES_DO_LOCKED", await Error(() => Send(new SaveDeliveryNote(noteId, null, Today, partner, null, warehouse, "RON", null, null, null, null, null,
            null, null, null, null, null, null, true, null,
            [new SalesDeliveryNoteLineInput(line.Id, c.Variant, null, 200m, null, null, null, null)], note.Header.RowVersion))));
        await Send(new ValidateDeliveryNote(noteId, note.Header.RowVersion));
        var pickIds = detail.Picks.Where(p => p.QtyPicked > 0).Select(p => (long?)-p.Id).Order().ToList();
        Assert.Equal(pickIds, FakeStockLedger.Postings[noteId].Lines.Select(l => l.ConsumesReservationOfSourceLineId).Order());
        Assert.Equal(-276m, FakeStockLedger.Postings[noteId].Lines.Sum(l => l.QtyBase));

        // Dispozitia se inchide; comanda pastreaza diferenta de 24 de livrat.
        Assert.Equal(DeliveryOrderStatus.Closed, (await Send(new GetDeliveryOrder(draft.Id))).Header.Status);
        var after = await Send(new GetSalesOrder(order.Header.Id));
        Assert.Equal((276m, 24m), (after.Lines[0].DeliveredQtyBase, after.Lines[0].OpenQtyBase));
    }

    /// <summary>Rezervarea unei alegeri ramasa fara marfa (V4 5.2, RezervareNeacoperita): dispozitia deschisa e marcata „de refacut”, o data si numai in firma ei.</summary>
    [Fact]
    public async Task A_pick_left_without_stock_marks_its_open_delivery_order_for_rework()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Market Refacere SRL");
        var c = await Catalog(10m);
        FakeStockLedger.Lots[c.Variant] = [new LotAllocationDto(9321, "CKU42", "L2611-09", Today.AddDays(150), 200m, 150, true)];
        var order = await ConfirmedOrder(partner, c.ListId, FakeWarehouseLookup.Add(Database.CompanyId), c.Variant, 5m);
        var draft = await Send(new GenerateDeliveryOrder(await Transaction("DL-CV"), [Pick(order, 5m)], Today));
        await Send(new ReleaseDeliveryOrder(draft.Id, draft.RowVersion));
        var pick = (await Send(new GetDeliveryOrder(draft.Id))).Picks.Single();
        async Task<bool> Marked() => (await Send(new GetDeliveryOrder(draft.Id))).Header.NeedsRework;
        Task Uncovered(int companyId, string documentType, long sourceLineId) => InTransaction(services =>
            ActivatorUtilities.CreateInstance<ReworkDeliveryOrderOnReservation>(services).HandleAsync(
                new RezervareNeacoperita(1, SalesDocumentTypes.Module, documentType, draft.Id, sourceLineId, order.Header.WarehouseId, c.Variant, 9321, 5m, "TEST")
                {
                    CompanyId = companyId,
                }, Ct));

        // Alta firma, alt document sau rezervarea unei linii (nu a unei alegeri) nu o ating.
        await Uncovered(Database.CompanyId + 9_000, SalesDocumentTypes.DeliveryOrder, -pick.Id);
        await Uncovered(Database.CompanyId, SalesDocumentTypes.Order, -pick.Id);
        await Uncovered(Database.CompanyId, SalesDocumentTypes.DeliveryOrder, pick.Id);
        Assert.False(await Marked());

        await Query<int>("UPDATE sales.DeliveryOrder SET ModifiedBy = NULL WHERE Id = @Id; SELECT 1;", new { draft.Id });
        await Uncovered(Database.CompanyId, SalesDocumentTypes.DeliveryOrder, -pick.Id);
        Assert.True(await Marked());
        // Modificarea poarta utilizatorul contextului; in Worker, cel de sistem.
        Assert.Equal(Database.AdminId, await Query<int?>("SELECT ModifiedBy FROM sales.DeliveryOrder WHERE Id = @Id", new { draft.Id }));
        // Livrarea repetata a evenimentului nu mai schimba dispozitia.
        var version = (await Send(new GetDeliveryOrder(draft.Id))).Header.RowVersion;
        await Uncovered(Database.CompanyId, SalesDocumentTypes.DeliveryOrder, -pick.Id);
        Assert.Equal(version, (await Send(new GetDeliveryOrder(draft.Id))).Header.RowVersion);
    }

    /// <summary>Pregatirea rescrie alegerile: salvarea pornita de la date mai vechi e refuzata si nu sterge cantitatile altui utilizator (R236-5).</summary>
    [Fact]
    [Trait("Criteriu", "02.03-V4-A14")]
    public async Task Picked_quantities_saved_meanwhile_by_another_user_are_not_overwritten()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Market Pregatire SRL");
        var c = await Catalog(10m);
        FakeStockLedger.Lots[c.Variant] = [new LotAllocationDto(9311, "CKU41", "L2611-08", Today.AddDays(150), 200m, 150, true)];
        var order = await ConfirmedOrder(partner, c.ListId, FakeWarehouseLookup.Add(Database.CompanyId), c.Variant, 5m);
        var draft = await Send(new GenerateDeliveryOrder(await Transaction("DL-CV"), [Pick(order, 5m)], Today));
        var released = await Send(new ReleaseDeliveryOrder(draft.Id, draft.RowVersion));
        var lineId = (await Send(new GetDeliveryOrder(draft.Id))).Lines.Single().Id;
        RecordDeliveryOrderPick Record(decimal qty, byte[] version) => new(draft.Id, [new DeliveryPickLineInput(lineId,
            [new DeliveryPickInput(9311, null, "L2611-08", Today.AddDays(150), qty, null)], null)], version);

        var colleague = await Send(Record(2m, released.RowVersion));
        Assert.Equal("SALES_CONCURRENCY_CONFLICT", await Error(() => Send(Record(3m, released.RowVersion))));

        // Aceeasi verificare in proceduri, sub blocare: comanda care a citit inaintea colegului si ajunge la scriere sau la incheiere dupa el.
        var late = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => InTransaction(services => services
            .GetRequiredService<IDeliveryOrderStore>().WritePicksAsync(Database.CompanyId, draft.Id, [new DeliveryPickLineWrite(lineId, null)], [],
                released.RowVersion, 1, Ct)));
        Assert.Equal(52017, late.Number);
        late = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => InTransaction(services => services
            .GetRequiredService<IDeliveryOrderStore>().SetStatusAsync(Database.CompanyId, draft.Id, [DeliveryOrderStatus.Picking], DeliveryOrderStatus.Picked,
                released.RowVersion, 1, Ct)));
        Assert.Equal(52017, late.Number);
        Assert.Equal(2m, (await Send(new GetDeliveryOrder(draft.Id))).Picks.Single().QtyPicked);

        // Cu versiunea intoarsa de salvarea lui, cantitatea se schimba.
        await Send(Record(3m, colleague.RowVersion));
        Assert.Equal(3m, (await Send(new GetDeliveryOrder(draft.Id))).Picks.Single().QtyPicked);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V4-A3")]
    public async Task A_delivery_order_stays_in_one_warehouse_and_the_warehouse_decides_whether_delivery_orders_are_used()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Retail Gestiuni SRL");
        var c = await Catalog(5m);
        var first = await ConfirmedOrder(partner, c.ListId, FakeWarehouseLookup.Add(Database.CompanyId), c.Variant, 10m);
        var second = await ConfirmedOrder(partner, c.ListId, FakeWarehouseLookup.Add(Database.CompanyId), c.Variant, 10m);
        var dl = await Transaction("DL-CV");

        Assert.Equal("SALES_DO_WAREHOUSE_MIXED", await Error(() => Send(new GenerateDeliveryOrder(dl, [Pick(first, 5m), Pick(second, 5m)], Today))));

        // Gestiunea fara dispozitii (modul 0) refuza dispozitia; cea doar cu dispozitii (modul 2) refuza avizul direct din comanda.
        var none = await ConfirmedOrder(partner, c.ListId, FakeWarehouseLookup.Add(Database.CompanyId, WarehouseKind.Depot, deliveryOrderMode: 0), c.Variant, 10m);
        Assert.Equal("SALES_DO_NOT_ALLOWED", await Error(() => Send(new GenerateDeliveryOrder(dl, [Pick(none, 5m)], Today))));
        var only = await ConfirmedOrder(partner, c.ListId, FakeWarehouseLookup.Add(Database.CompanyId, WarehouseKind.Depot, deliveryOrderMode: 2), c.Variant, 10m);
        var direct = await Send(new GenerateDeliveryNote(await Transaction("AV-CV"), [Pick(only, 5m)]));
        Assert.Equal("SALES_DO_REQUIRED", await Error(() => Send(new ValidateDeliveryNote(direct.Id, direct.RowVersion))));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V4-A9")]
    public async Task A_consignment_note_moves_the_goods_at_cost_without_revenue_and_a_report_cannot_exceed_the_stock_at_the_customer()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Consignatie Market SRL");
        var other = await Database.CreatePartner("Alt Client SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var atCustomer = FakeWarehouseLookup.Add(Database.CompanyId, WarehouseKind.AtThirdParty, partner);
        var c = await Catalog(7m);
        FakeStockLedger.Costs[c.Variant] = 1.5m;
        var csg = await Transaction("AV-CSG");

        SaveDeliveryNote Note(int customer) => new(null, csg, Today, customer, null, warehouse, "RON", null, null, null, null, null, null, null, null, null, null,
            null, false, null, [new SalesDeliveryNoteLineInput(null, c.Variant, null, 600m, null, null, null, null)], null, atCustomer);

        // Gestiunea de consignatie trebuie sa fie a clientului (52361).
        Assert.Equal("SALES_CONSIGNMENT_WAREHOUSE_INVALID", await Error(() => Send(Note(other))));

        var draft = await Send(Note(partner));
        var note = await Send(new GetDeliveryNote(draft.Id));
        Assert.Equal((true, 0m, false), (note.Header.IsConsignment, note.Header.NetAmount, note.Header.PrintValues));
        await Send(new ValidateDeliveryNote(draft.Id, note.Header.RowVersion));

        // Transferul in gestiunea de la client: iesirea si intrarea pe acelasi lot, la cost; evenimentul fara contare de venit.
        var posting = FakeStockLedger.Postings[draft.Id];
        Assert.Equal([("TRANSFER_IN", 600m), ("TRANSFER_OUT", -600m)], posting.Lines.Select(l => (l.MovementTypeCode, l.QtyBase)).Order());
        Assert.Equal(900m, (await Send(new GetDeliveryNote(draft.Id))).Header.CostAmountRon);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%LivrareEfectuata%' AND Payload LIKE '%\"isConsignment\":true%' AND Payload LIKE '%' + @N + '%'",
            new { N = (await Send(new GetDeliveryNote(draft.Id))).Header.Number }));

        // Raportul de consum: 420 din 600; un al doilea de 200 depaseste restul de 180 (52362).
        FakeStockLedger.OnHand[(atCustomer, c.Variant)] = 600m;
        SaveConsignmentReport Report(decimal qty) => new(null, Today, partner, atCustomer, Today.AddDays(-30), Today, 1, null,
            [new ConsignmentReportLineInput(c.Variant, qty)], null);
        var report = await Send(Report(420m));
        await Send(new ValidateConsignmentReport(report.Id, report.RowVersion));
        Assert.Equal(180m, (await Send(new GetConsignmentStock(atCustomer, Today))).Single(s => s.ItemVariantId == c.Variant).AvailableQtyBase);
        var over = await Send(Report(200m));
        Assert.Equal("SALES_CONSIGNMENT_OVER_STOCK", await Error(() => Send(new ValidateConsignmentReport(over.Id, over.RowVersion))));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V4-A8")]
    [Trait("Criteriu", "02.03-V4-A12")]
    public async Task A_dispatched_note_confirmed_with_a_refusal_gets_a_draft_reversal_and_stays_in_the_uninvoiced_list()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Confirmare Livrare SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(10m);
        var order = await ConfirmedOrder(partner, c.ListId, warehouse, c.Variant, 100m);
        var draft = await Send(new GenerateDeliveryNote(await Transaction("AV-CV"), [Pick(order, 100m)]));
        var validated = await Send(new ValidateDeliveryNote(draft.Id, draft.RowVersion));

        var uninvoiced = Assert.Single(await Send(new GetUninvoicedDeliveryNotes(partner)));
        Assert.Equal((draft.Id, 1000m, 0), (uninvoiced.DeliveryNoteId, uninvoiced.NetAmountRon, uninvoiced.AgeDays));

        // Plecarea, apoi confirmarea cu 24 refuzate: diferenta cere motiv (52353), refuzul devine stornare in ciorna.
        var dispatched = await Send(new DispatchDeliveryNote(draft.Id));
        Assert.Equal(SalesDeliveryNoteStatus.Dispatched, dispatched.Status);
        var noteLine = (await Send(new GetDeliveryNote(draft.Id))).Lines.Single().Id;
        Assert.Equal("SALES_PICK_DIFFERENCE_REASON", await Error(() => Send(new ConfirmDeliveryNote(draft.Id, DateTime.UtcNow, "Ion Popescu", null,
            [new DeliveryReceiptInput(noteLine, 76m, null)], dispatched.RowVersion))));
        // Avizul semnat scanat al altei firme e refuzat (SP-25, R115); al firmei se leaga.
        Task<int> Attachment(int company) => Query<int>("""
            INSERT INTO core.Attachment (CompanyId, EntityType, EntityId, FileName, ContentType, Size, Sha256, StorageKind, Content, CreatedBy)
            VALUES (@company, 'Sales.DeliveryNote', @Id, N'aviz.pdf', 'application/pdf', 3, HASHBYTES('SHA2_256', 0x010203), 1, 0x010203, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { company, draft.Id });
        var foreignPod = await Attachment(Database.OtherCompanyId);
        Assert.Equal("SALES_INVALID_REFERENCE", await Error(() => Send(new ConfirmDeliveryNote(draft.Id, DateTime.UtcNow, "Ion Popescu", foreignPod, null,
            dispatched.RowVersion))));
        var confirmed = await Send(new ConfirmDeliveryNote(draft.Id, DateTime.UtcNow, "Ion Popescu", await Attachment(Database.CompanyId),
            [new DeliveryReceiptInput(noteLine, 76m, await Reason(8))], dispatched.RowVersion));
        Assert.Equal((SalesDeliveryNoteStatus.Delivered, validated.Number), (confirmed.Status, confirmed.Number));
        Assert.Equal((1, 24m), await Query<(int, decimal)>("""
            SELECT COUNT(DISTINCT d.Id), SUM(l.QtyBase) FROM sales.SalesDeliveryNote AS d JOIN sales.SalesDeliveryNoteLine AS l ON l.DeliveryNoteId = d.Id
            WHERE d.ReversalOfId = @Id AND d.IsReversal = 1 AND d.[Status] = 1
            """, new { draft.Id }));
        Assert.Single(await Send(new GetUninvoicedDeliveryNotes(partner)));

        // Stornarea avizului livrat (dupa plecare) intra in jurnalul de exceptii (V7 3.7), pe stornare, cu valoarea si motivul ei.
        var reversal = await Send(new ReverseDeliveryNote(await Transaction("AV-STO"),
            [new GenerationPick(SalesDocumentTypes.DeliveryNote, draft.Id, noteLine, 6m, null, null)], await Reason(8), "Ambalaj deteriorat"));
        Assert.Equal((60m, "Ambalaj deteriorat"), await Query<(decimal, string)>("""
            SELECT AmountRon, Reason FROM sales.ExceptionLog WHERE ExceptionCode = 'DELIVERY_REVERSED_AFTER_DISPATCH' AND DocType = 'Sales.DeliveryNote'
              AND DocId = @Id AND PartnerId = @P
            """, new { reversal.Id, P = partner }));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM sales.ExceptionLog WHERE ExceptionCode = 'DELIVERY_REVERSED_AFTER_DISPATCH' AND PartnerId = @P AND DocId <> @Id",
            new { reversal.Id, P = partner }));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V4-A13")]
    public async Task A_plate_number_is_found_whatever_its_spelling_and_cannot_be_added_twice()
    {
        await Ensure();
        var plate = "CJ " + Random.Shared.Next(10, 99) + " " + Unique("")[..3];
        await Send(new SaveVehicle(null, plate, "Camion frigorific", 3500m, 18m, null, true, true, null));

        var found = Assert.Single(await Send(new GetVehicles(plate.ToLowerInvariant())));
        Assert.Equal(plate, found.PlateNo);
        Assert.Equal("SALES_CODE_DUPLICATE", await Error(() => Send(new SaveVehicle(null, plate.ToLowerInvariant().Replace(' ', '-'), null, null, null, null, false,
            true, null))));
    }

    [Fact]
    public async Task A_delivery_plan_refuses_the_warehouse_of_another_company()
    {
        await Ensure();
        SaveDeliveryPlan Plan(int warehouse) => new(null, Today, warehouse, null, null, "Ion Popescu", null, null, null, [], null, null);

        // SP-25 (R115).
        Assert.Equal("SALES_INVALID_REFERENCE", await Error(() => Send(Plan(FakeWarehouseLookup.Add(Database.OtherCompanyId)))));
        await Send(Plan(FakeWarehouseLookup.Add(Database.CompanyId)));
    }
}
