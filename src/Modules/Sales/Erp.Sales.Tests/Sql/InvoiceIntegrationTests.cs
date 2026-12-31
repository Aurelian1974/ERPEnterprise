using Erp.Core.Contracts;
using Erp.Sales.Application;
using Erp.Sales.Application.Catalog;
using Erp.Sales.Application.DeliveryNotes;
using Erp.Sales.Application.Invoices;
using Erp.Sales.Application.Orders;
using Erp.Sales.Application.Pricing;
using Erp.Sales.Application.Proformas;
using Erp.Sales.Application.Quotes;
using Erp.Sales.Application.Settings;
using Erp.Sales.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Sales.Tests.Sql;

/// <summary>Raspunsul VIES simulat al testelor (V5-A9): valid, invalid sau fara raspuns.</summary>
public sealed class FakeVies : IViesClient
{
    public static bool? Valid
    {
        get => PerTestClass.Get<State>(typeof(FakeVies)).Valid;
        set => PerTestClass.Get<State>(typeof(FakeVies)).Valid = value;
    }

    private sealed class State
    {
        public bool? Valid { get; set; } = true;
    }

    public Task<ViesResult> CheckAsync(string countryCode, string vatNumber, CancellationToken ct) =>
        Task.FromResult(new ViesResult(Valid, RomaniaTime.Today(TimeProvider.System), "Kunde GmbH", null, Valid is null ? null : "WAPIAAAA", null));
}

/// <summary>
/// Factura pe baza reala (02.03, V5.1): din aviz (FV-AV) partial si integral cu legaturile INVOICE pe aviz si pe comanda, avizul inchis la facturarea
/// integrala, FacturaEmisa cu blocul de contare, numerotarea in ordinea datelor, factura fara sursa (FV-MAN), factura cu livrare (FV-LIV) cu avizul intern si
/// tranzactia ei, categoriile de TVA cu VIES, plafonul de numerar si cautarea dupa numar fara majuscule.
/// </summary>
[Trait("Category", "Integration")]
public sealed class InvoiceIntegrationTests(SalesDatabase database) : SalesTestBase(database), IClassFixture<SalesDatabase>
{
    private static readonly DateOnly Today = SalesDays.Today(TimeProvider.System);

    private static string Unique(string prefix) => prefix + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAsync<ErpException>(action)).Code;

    protected override void Configure(IServiceCollection services)
    {
        services.AddSingleton<IStockLedger, FakeStockLedger>();
        services.AddSingleton<IViesClient, FakeVies>();
    }

    private async Task Ensure()
    {
        FakeVies.Valid = true;
        await InTransaction(services => services.GetRequiredService<ISalesSettingsStore>().EnsureAsync(Database.CompanyId, 1, Ct));
        await Query<int>("UPDATE sales.SalesSettings SET ReservationHorizonDays = 14, ReserveOnConfirm = 1, PromiseMode = 1 WHERE CompanyId = @C; SELECT 1;",
            new { C = Database.CompanyId });
    }

    private Task<int> Transaction(string code) =>
        Query<int>("SELECT TOP (1) Id FROM core.TransactionType WHERE Module = 'sales' AND Code = @Code AND (CompanyId = @C OR CompanyId IS NULL) ORDER BY CompanyId DESC",
            new { Code = code, C = Database.CompanyId });

    private async Task<(int ListId, int Variant)> Catalog(decimal price, bool stockable = true)
    {
        var code = Unique("F");
        var itemId = await Query<int>("""
            DECLARE @Base int, @Set int;
            SELECT TOP (1) @Set = l.UomSetId, @Base = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
            INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
            VALUES (@Code, N'Articol ' + @Code, 1, @Set, @Base, (SELECT TOP (1) Id FROM core.VatRate WHERE Code = N'S21' ORDER BY ValidFrom DESC), @Stockable, 1);
            DECLARE @ItemId int = SCOPE_IDENTITY();
            INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@ItemId, @Base, 1);
            SELECT @ItemId;
            """, new { Code = code, Stockable = stockable });
        var list = await Send(new SavePriceList(null, Unique("FV"), "Lista facturilor", PriceListKind.Sales, "RON", false, null, 0m, null, null, false, Today,
            null, null, false, true, null));
        var variant = await Query<int>("INSERT INTO core.ItemVariant (ItemId, Code, Name, CreatedBy) VALUES (@ItemId, @Code, @Name, 1); SELECT CAST(SCOPE_IDENTITY() AS int);",
            new { ItemId = itemId, Code = code, Name = $"Apă minerală {code}" });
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

    private async Task<SalesDeliveryNoteDetail> Delivered(SalesOrderDetail order, decimal qty)
    {
        var saved = await Send(new GenerateDeliveryNote(await Transaction("AV-CV"),
            [new GenerationPick(SalesDocumentTypes.Order, order.Header.Id, order.Lines[0].Id, qty, null, null)]));
        await Send(new ValidateDeliveryNote(saved.Id, saved.RowVersion));
        return await Send(new GetDeliveryNote(saved.Id));
    }

    private static GenerationPick NotePick(SalesDeliveryNoteDetail note, decimal qty) =>
        new(SalesDocumentTypes.DeliveryNote, note.Header.Id, note.Lines[0].Id, qty, null, null);

    private async Task<SalesDocumentSaved> InvoiceFrom(SalesDeliveryNoteDetail note, decimal qty, DateOnly? date = null) =>
        await Send(new GenerateInvoice(await Transaction("FV-AV"), [NotePick(note, qty)], date));

    private Task<decimal> InvoicedOnOrder(long orderLineId, byte state) =>
        Query<decimal>("SELECT ISNULL(SUM(Qty), 0) FROM core.DocumentLink WHERE SourceDocumentType = N'Sales.Order' AND SourceLineId = @L AND ConsumptionGroup = 'INVOICE' AND State = @S",
            new { L = orderLineId, S = state });

    private Task MergePartners(int kept, int merged) =>
        InTransaction(services => ActivatorUtilities.CreateInstance<Erp.Sales.Infrastructure.Events.MergePartnerSales>(services)
            .HandleAsync(new Erp.Core.Contracts.PartenerUnificat(kept, merged) { CompanyId = Database.CompanyId, MergedBy = 1 }, Ct));

    [Fact]
    [Trait("Criteriu", "02.01-N5.5")]
    public async Task Merging_items_moves_the_draft_order_line_and_the_price_list_line_and_leaves_the_confirmed_order()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Client Articole Unite SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var kept = await Catalog(10m);
        var merged = await Catalog(12m);
        FakeStockLedger.Costs[merged.Variant] = 6m;
        var confirmed = await ConfirmedOrder(partner, merged.ListId, warehouse, merged.Variant, 5m);
        var draft = await Send(new SaveSalesOrder(Id: null, TransactionTypeId: null, DocDate: Today, PartnerId: partner, DeliveryPointId: null, SalesAgentId: null,
            SalesChannelId: null, CustomerOrderRef: Unique("PO-"), CustomerOrderDate: Today, CurrencyCode: "RON", PriceListId: merged.ListId, PaymentTermDays: null,
            PaymentMethodId: null, ShippingMethodId: null, Incoterm: null, IncotermPlace: null, WarehouseId: warehouse, RequestedDate: null,
            AllowPartialDelivery: null, ReservationPriority: 3, AdvancePct: null, NoteToCustomer: null, NoteToWarehouse: null, InternalNote: null,
            Lines: [new SalesOrderLineInput(null, QuoteLineKind.Item, merged.Variant, null, 2m, null, null, 0m, null, null, null, null)], RowVersion: null));
        var (keptItem, mergedItem) = (await Query<int>("SELECT ItemId FROM core.ItemVariant WHERE Id = @Id", new { Id = kept.Variant }),
            await Query<int>("SELECT ItemId FROM core.ItemVariant WHERE Id = @Id", new { Id = merged.Variant }));

        for (var i = 0; i < 2; i++)
        {
            await InTransaction(services => ActivatorUtilities.CreateInstance<Erp.Sales.Infrastructure.Events.MergeItemSales>(services)
                .HandleAsync(new Erp.Core.Contracts.ArticolUnificat(keptItem, mergedItem) { MergedBy = 1 }, Ct));
        }

        Assert.Equal(kept.Variant, await Query<int>("SELECT ItemVariantId FROM sales.SalesOrderLine WHERE SalesOrderId = @Id", new { draft.Id }));
        Assert.Equal(merged.Variant, await Query<int>("SELECT ItemVariantId FROM sales.SalesOrderLine WHERE SalesOrderId = @Id", new { confirmed.Header.Id }));
        Assert.Equal(kept.Variant, await Query<int>("SELECT ItemVariantId FROM sales.PriceListLine WHERE PriceListId = @L", new { L = merged.ListId }));
    }

    [Fact]
    [Trait("Criteriu", "02.01-N5.4")]
    public async Task Merging_partners_moves_the_open_order_and_the_draft_invoice_and_leaves_the_validated_note()
    {
        await Ensure();
        var merged = await Database.CreatePartner("Dublura Unita SRL");
        var kept = await Database.CreatePartner("Client Pastrat SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(10m);
        FakeStockLedger.Costs[c.Variant] = 6m;
        var order = await ConfirmedOrder(merged, c.ListId, warehouse, c.Variant, 300m);
        var note = await Delivered(order, 120m);
        var invoice = await InvoiceFrom(note, 50m);

        await MergePartners(kept, merged);
        await MergePartners(kept, merged);

        Assert.Equal(kept, await Query<int>("SELECT PartnerId FROM sales.SalesOrder WHERE Id = @Id", new { order.Header.Id }));
        Assert.Equal(merged, await Query<int>("SELECT PartnerId FROM sales.SalesDeliveryNote WHERE Id = @Id", new { note.Header.Id }));
        Assert.Equal(kept, await Query<int>("SELECT PartnerId FROM sales.SalesInvoice WHERE Id = @Id", new { invoice.Id }));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V2-A12")]
    public async Task The_note_and_the_invoice_keep_the_price_and_the_discount_of_the_order_after_the_rule_and_the_list_change()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Hotel Pret Convenit SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(10m);
        FakeStockLedger.Costs[c.Variant] = 6m;
        var rule = await Send(new SaveDiscountRule(null, Unique("PC-"), "Promotie pret convenit", DiscountKind.Automatic, DiscountLevel.Line, DiscountCalc.Percent, 12m,
            false, null, null, null, true, null, 100, null, 31, null, null, null, null, null, null, null, Today, null, null,
            [new DiscountTargetDto(9, c.Variant, false)], null, null, null));
        await Send(new SetDiscountRuleStatus(rule.Id, DiscountRuleStatus.Active, rule.RowVersion));

        // Comanda: 10,00 cu 12 % = 8,80 pe 300 buc.
        var order = await ConfirmedOrder(partner, c.ListId, warehouse, c.Variant, 300m);
        Assert.Equal((8.80m, 2640.00m), (order.Lines[0].UnitPrice, order.Header.NetAmount));

        // Intre timp promotia se suspenda si lista se scumpeste de maine: livrarea si factura raman la pretul comenzii.
        var active = await Send(new GetDiscountRule(rule.Id));
        await Send(new SetDiscountRuleStatus(rule.Id, DiscountRuleStatus.Suspended, active.RowVersion));
        await Send(new SavePriceListLine(null, c.ListId, c.Variant, null, 0m, 12m, null, Today.AddDays(1), null, false, null, null));

        var note = await Delivered(order, 120m);
        Assert.Equal((8.80m, 1056.00m), (note.Lines[0].UnitPrice, note.Lines[0].NetAmount));
        var invoice = await Send(new GetInvoice((await InvoiceFrom(note, 50m)).Id));
        Assert.Equal((8.80m, 440.00m), (invoice.Lines[0].UnitPrice, invoice.Lines[0].NetAmount));
        Assert.Equal((note.Lines[0].ListPrice, note.Lines[0].DiscountPct), (invoice.Lines[0].ListPrice, invoice.Lines[0].DiscountPct));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V1-A5")]
    [Trait("Criteriu", "02.03-V5-A1")]
    [Trait("Criteriu", "02.03-V5-A12")]
    public async Task An_invoice_from_a_delivery_note_consumes_invoice_on_the_note_and_on_the_order_and_closes_the_fully_invoiced_note()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Market Facturare SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(10m);
        FakeStockLedger.Costs[c.Variant] = 6m;
        var order = await ConfirmedOrder(partner, c.ListId, warehouse, c.Variant, 3000m);
        var note = await Delivered(order, 2520m);
        Assert.Equal(0m, await InvoicedOnOrder(order.Lines[0].Id, 2));

        // Factura partiala: 2.000 din 2.520, valorile copiate proportional (20.000 + 4.200), costul avizului, legaturile in ciorna.
        var draft = await InvoiceFrom(note, 2000m);
        var invoice = await Send(new GetInvoice(draft.Id));
        Assert.Equal((SalesInvoiceStatus.Draft, 20000m, 4200m, 24200m), (invoice.Header.Status, invoice.Header.NetAmount, invoice.Header.VatAmount,
            invoice.Header.TotalAmount));
        Assert.Equal(("S", 12000m), (invoice.Lines[0].VatCategoryCode, invoice.Lines[0].CostAmountRon ?? 0m));
        Assert.Equal(note.Header.DocDate, invoice.Header.TaxPointDate);
        Assert.Equal(2000m, await InvoicedOnOrder(order.Lines[0].Id, 1));

        // Peste rest (600 > 520 ramase dupa ciorna) e refuzat; validarea da numarul FV si activeaza INVOICE pe aviz si pe comanda.
        Assert.Equal(DocumentLinkErrorCodes.LinkQtyExceeded, await Error(() => InvoiceFrom(note, 600m)));
        var state = await Send(new ValidateInvoice(draft.Id, draft.RowVersion));
        Assert.StartsWith("FV", state.Number);
        Assert.Equal(2000m, await InvoicedOnOrder(order.Lines[0].Id, 2));
        Assert.Equal(SalesDeliveryNoteStatus.Validated, (await Send(new GetDeliveryNote(note.Header.Id))).Header.Status);
        invoice = await Send(new GetInvoice(draft.Id));
        Assert.Equal((SalesEInvoiceStatus.ToSend, true), (invoice.Header.EInvoiceStatus, invoice.Header.EInvoiceDeadline > invoice.Header.DocDate));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%FacturaEmisa%' AND Payload LIKE '%' + @N + '%' AND Payload LIKE '%DeliveredNet%'",
            new { N = state.Number }));

        // Restul de 520 inchide avizul; pe comanda raman 480 de facturat (nelivrate).
        var rest = await InvoiceFrom(note, 520m);
        await Send(new ValidateInvoice(rest.Id, rest.RowVersion));
        Assert.Equal(SalesDeliveryNoteStatus.Closed, (await Send(new GetDeliveryNote(note.Header.Id))).Header.Status);
        Assert.Equal(2520m, await InvoicedOnOrder(order.Lines[0].Id, 2));
        Assert.Equal(DocumentLinkErrorCodes.SourceStatusInvalid, await Error(() => InvoiceFrom(note, 1m)));

        // Cautarea dupa numar nu tine cont de majuscule (SQL-24).
        var found = await Send(new GetInvoices(Search: state.Number!.ToLowerInvariant()));
        Assert.Contains(found, r => r.Id == draft.Id);
        Assert.Equal("SALES_INV_LOCKED", await Error(() => Send(new DeleteInvoice(draft.Id, state.RowVersion))));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V5-A2")]
    public async Task Delivery_notes_from_different_months_are_not_invoiced_together()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Luni Diferite SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(3m);
        var order = await ConfirmedOrder(partner, c.ListId, warehouse, c.Variant, 100m);
        var first = await Delivered(order, 40m);
        var second = await Delivered(order, 60m);
        await Query<int>("UPDATE sales.SalesDeliveryNote SET DocDate = DATEADD(MONTH, -1, DocDate) WHERE Id = @Id; SELECT 1;", new { first.Header.Id });
        Assert.Equal("SALES_INV_MIXED_MONTHS", await Error(async () => await Send(new GenerateInvoice(await Transaction("FV-AV"),
            [NotePick(first, 40m), NotePick(second, 60m)]))));
    }

    /// <summary>Blocarea clientului la vanzare: in conditiile firmei (sales.CustomerTerms) sau pe fisa partenerului (core.PartnerBlock, comuna firmelor).</summary>
    private Task<int> BlockCustomer(int partner, bool onPartnerCard) => onPartnerCard
        ? Query<int>("""
            DELETE FROM core.PartnerBlock WHERE PartnerId = @P;
            INSERT INTO core.PartnerBlock (PartnerId, BlockedFor, Reason, BlockedAt, ModifiedAt, ModifiedBy)
            VALUES (@P, 1, N'Insolvență', SYSUTCDATETIME(), SYSUTCDATETIME(), 1); SELECT 1;
            """, new { P = partner })
        : Query<int>("""
            UPDATE sales.CustomerTerms SET IsBlocked = 1, BlockReason = N'Litigiu' WHERE CompanyId = @C AND PartnerId = @P;
            IF @@ROWCOUNT = 0
                INSERT INTO sales.CustomerTerms (CompanyId, PartnerId, CustomerGroupId, CurrencyCode, IsBlocked, BlockReason, CreatedBy)
                SELECT @C, @P, (SELECT TOP (1) Id FROM sales.CustomerGroup ORDER BY Id), 'RON', 1, N'Litigiu', 1;
            SELECT 1;
            """, new { C = Database.CompanyId, P = partner });

    private Task<bool> SourcesValidated(long invoiceId, int? companyId = null) =>
        Query<bool>("EXEC sales.usp_Invoice_SourcesValidated @CompanyId = @C, @InvoiceId = @I", new { C = companyId ?? Database.CompanyId, I = invoiceId });

    /// <summary>
    /// R148 (hotarat 23.12.2026), criteriile 1, 2 si 4: cu clientul blocat (in firma sau pe fisa partenerului), factura cu toate liniile dintr-un aviz
    /// validat se valideaza; factura fara sursa si cea cu o linie fara sursa langa linia de aviz raman refuzate; avizul stornat intre timp nu da exceptia.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Criteriu", "R148")]
    public async Task A_blocked_customer_is_invoiced_only_from_a_validated_delivery_note(bool onPartnerCard)
    {
        await Ensure();
        var partner = await Database.CreatePartner("Client Blocat Trasabil SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(10m);
        FakeStockLedger.Costs[c.Variant] = 6m;
        var order = await ConfirmedOrder(partner, c.ListId, warehouse, c.Variant, 300m);
        var note = await Delivered(order, 120m);

        // Ciornele de dinainte de blocare: doua facturi din aviz, una amestecata (linie de aviz + linie fara sursa) si una fara sursa.
        var fromNote = await InvoiceFrom(note, 50m);
        var afterReversal = await InvoiceFrom(note, 30m);
        var mixed = await InvoiceFrom(note, 20m);
        await Query<int>("""
            INSERT INTO sales.SalesInvoiceLine (InvoiceId, [LineNo], SourceKind, ServiceText, UomId, Qty, QtyBase, UnitPrice, VatRateId, VatPercent, VatCategoryCode,
                NetAmount, VatAmount, NetAmountRon, VatAmountRon)
            SELECT InvoiceId, [LineNo] + 1, 5, N'Transport fără sursă', UomId, 1, 1, 10, VatRateId, VatPercent, VatCategoryCode, 10, 2.10, 10, 2.10
            FROM sales.SalesInvoiceLine WHERE InvoiceId = @I; SELECT 1;
            """, new { I = mixed.Id });
        var uom = await Query<int>("SELECT TOP (1) Id FROM core.UnitOfMeasure ORDER BY Id");
        var vat = await Query<int>("SELECT TOP (1) Id FROM core.VatRate WHERE Code = N'S21' ORDER BY ValidFrom DESC");
        var manual = await Send(new SaveInvoice(null, null, Today, partner, "RON", null, null, null, null, null, null, null, null, null,
            [new SalesInvoiceLineInput(null, null, "Servicii de consultanță", uom, 1m, 1000m, null, vat, null, null)], null, null));

        Assert.True(await SourcesValidated(fromNote.Id));
        Assert.False(await SourcesValidated(mixed.Id));
        Assert.False(await SourcesValidated(manual.Id));
        // Factura altei firme si factura inexistenta nu au surse validate (SP-25).
        Assert.False(await SourcesValidated(fromNote.Id, Database.OtherCompanyId));
        Assert.False(await SourcesValidated(long.MaxValue));

        await BlockCustomer(partner, onPartnerCard);

        // Criteriul 2: fara sursa si amestecata, refuzate ca pana acum.
        Assert.Equal("SALES_CUSTOMER_BLOCKED", await Error(() => Send(new ValidateInvoice(manual.Id, manual.RowVersion))));
        Assert.Equal("SALES_CUSTOMER_BLOCKED", await Error(() => Send(new ValidateInvoice(mixed.Id, mixed.RowVersion))));

        // Criteriul 4: avizul care nu mai e validat in momentul validarii (stornat, starea 8) nu da exceptia.
        await Query<int>("UPDATE sales.SalesDeliveryNote SET [Status] = 8 WHERE Id = @Id; SELECT 1;", new { note.Header.Id });
        Assert.False(await SourcesValidated(afterReversal.Id));
        Assert.Equal("SALES_CUSTOMER_BLOCKED", await Error(() => Send(new ValidateInvoice(afterReversal.Id, afterReversal.RowVersion))));
        await Query<int>("UPDATE sales.SalesDeliveryNote SET [Status] = @S WHERE Id = @Id; SELECT 1;", new { note.Header.Id, S = (byte)note.Header.Status });

        // Criteriul 1: toate liniile dintr-un aviz validat.
        var state = await Send(new ValidateInvoice(fromNote.Id, fromNote.RowVersion));
        Assert.Equal(SalesInvoiceStatus.Validated, state.Status);
        Assert.NotNull(state.Number);
        Assert.Equal(SalesInvoiceStatus.Validated, (await Send(new ValidateInvoice(afterReversal.Id, afterReversal.RowVersion))).Status);
    }

    /// <summary>
    /// R246 (Nucleu 3.3.1, regula 16): clientul are in catalog UM-ul de comanda BAX de 12. Grila de variante trimite UM-ul de baza, iar el ramane pe linie;
    /// linia fara UM ia UM-ul de comanda. Aceeasi regula la aviz, la factura cu livrare (si pe avizul ei intern) si la proforma.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.01-3.3.1")]
    public async Task The_base_unit_of_the_variant_grid_wins_over_the_order_unit_of_the_customer_catalog()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Client cu bax SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var variant = (await Catalog(7m)).Variant;
        var (unit, box) = await Query<(int, int)>("""
            DECLARE @Item int = (SELECT ItemId FROM core.ItemVariant WHERE Id = @V);
            DECLARE @Box int = (SELECT TOP (1) u.Id FROM core.UnitOfMeasure AS u JOIN core.Item AS i ON i.Id = @Item
                                WHERE u.IsActive = 1 AND NOT EXISTS (SELECT 1 FROM core.UomSetLine AS l WHERE l.UomSetId = i.UomSetId AND l.UomId = u.Id) ORDER BY u.Id);
            INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@Item, @Box, 12);
            SELECT BaseUomId, @Box FROM core.Item WHERE Id = @Item;
            """, new { V = variant });
        await Send(new SaveCustomerItem(null, true, partner, variant, Unique("C"), null, box, null, true, null, null, true, null));
        (int?, decimal, decimal)[] expected = [(unit, 24m, 24m), (box, 2m, 24m)];

        var note = await Send(new SaveDeliveryNote(null, null, Today, partner, null, warehouse, "RON", null, null, null, null, null, null, null, null, null,
            null, null, true, null, [new SalesDeliveryNoteLineInput(null, variant, unit, 24m, 5m, null, null, null),
                new SalesDeliveryNoteLineInput(null, variant, null, 2m, 60m, null, null, null)], null));
        async Task<(int?, decimal, decimal)[]> NoteLines(long id) =>
            [.. (await Send(new GetDeliveryNote(id))).Lines.Select(l => ((int?)l.UomId, l.Qty, l.QtyBase))];
        Assert.Equal(expected, await NoteLines(note.Id));

        var saved = await Send(new SaveInvoice(null, await Transaction("FV-LIV"), Today, partner, "RON", null, null, null, null, null, null, null, warehouse, null,
            [new SalesInvoiceLineInput(null, variant, null, unit, 24m, 5m, null, null, null, null),
                new SalesInvoiceLineInput(null, variant, null, null, 2m, 60m, null, null, null, null)], null, null));
        var invoice = await Send(new GetInvoice(saved.Id));
        Assert.Equal(expected, invoice.Lines.Select(l => ((int?)l.UomId, l.Qty, l.QtyBase)));
        Assert.Equal(expected, await NoteLines(invoice.Header.InternalDeliveryNoteId!.Value));

        var proforma = await Send(new SaveProforma(null, null, Today, ProformaKind.Full, partner, null, null, null, null, "RON", null, null, null,
            [new ProformaLineInput(variant, unit, 24m, 5m, null), new ProformaLineInput(variant, null, 2m, 60m, null)], null));
        Assert.Equal([(unit, 24m), (box, 2m)], (await Send(new GetProforma(proforma.Id))).Lines.Select(l => (l.UomId!.Value, l.Qty!.Value)));
    }

    /// <summary>R246: proforma scrisa de mana refuza, ca avizul si factura, un UM din afara setului articolului; linia citita isi spune si articolul.</summary>
    [Fact]
    [Trait("Criteriu", "R246")]
    public async Task A_written_proforma_refuses_a_unit_outside_the_set_of_the_item_and_reads_back_the_item_of_the_line()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Client cu UM strain SRL");
        var variant = (await Catalog(7m)).Variant;
        var (item, unit, foreign) = await Query<(int, int, int)>("""
            SELECT i.Id, i.BaseUomId, (SELECT TOP (1) u.Id FROM core.UnitOfMeasure AS u
                                       WHERE u.IsActive = 1 AND u.Id <> i.BaseUomId AND NOT EXISTS (SELECT 1 FROM core.UomSetLine AS l WHERE l.UomSetId = i.UomSetId AND l.UomId = u.Id)
                                             AND NOT EXISTS (SELECT 1 FROM core.ItemUom AS e WHERE e.ItemId = i.Id AND e.UomId = u.Id) ORDER BY u.Id)
            FROM core.ItemVariant AS v JOIN core.Item AS i ON i.Id = v.ItemId WHERE v.Id = @V;
            """, new { V = variant });
        SaveProforma Proforma(int uomId) => new(null, null, Today, ProformaKind.Full, partner, null, null, null, null, "RON", null, null, null,
            [new ProformaLineInput(variant, uomId, 24m, 5m, null)], null);

        Assert.Equal("SALES_LINE_QTY_INVALID", await Error(() => Send(Proforma(foreign))));
        var saved = await Send(Proforma(unit));
        var line = Assert.Single((await Send(new GetProforma(saved.Id))).Lines);
        Assert.Equal((item, unit), (line.ItemId, line.UomId));
    }

    /// <summary>
    /// R148, criteriile 2 si 4: factura cu livrare a unui client blocat ramane refuzata (livrarea ei e noua). Pe procedura de citire: linia de comanda nu
    /// conteaza, oricare ar fi starea comenzii (comanda nu e document de livrare; R203, 23.12.2026); linia de raport de consum conteaza cat raportul e
    /// validat, regularizarea cat avansul e validat sau incasat, iar sursa altei firme nu conteaza (SP-25).
    /// </summary>
    [Fact]
    [Trait("Criteriu", "R148")]
    [Trait("Criteriu", "R203")]
    public async Task A_blocked_customer_gets_no_invoice_with_delivery_and_an_order_line_is_never_a_validated_source()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Client Blocat Livrare SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(9m);
        await Query<int>("UPDATE sales.PriceList SET IsDefault = 0 WHERE CompanyId = @C AND Id <> @L; UPDATE sales.PriceList SET IsDefault = 1 WHERE Id = @L; SELECT 1;",
            new { C = Database.CompanyId, L = c.ListId });
        FakeStockLedger.Costs[c.Variant] = 5m;
        var withDelivery = await Send(new SaveInvoice(null, await Transaction("FV-LIV"), Today, partner, "RON", null, null, null, null, null, null, null, warehouse,
            null, [new SalesInvoiceLineInput(null, c.Variant, null, null, 10m, null, null, null, null, null)], null, null));
        // Avizul intern e in ciorna: nu e document anterior validat.
        Assert.False(await SourcesValidated(withDelivery.Id));

        var order = await ConfirmedOrder(partner, c.ListId, warehouse, c.Variant, 40m);
        var note = await Delivered(order, 40m);
        var fromNote = await InvoiceFrom(note, 40m);
        // O factura validata inaintea blocarii, folosita mai jos ca factura de avans regularizata.
        var uom = await Query<int>("SELECT TOP (1) Id FROM core.UnitOfMeasure ORDER BY Id");
        var vat = await Query<int>("SELECT TOP (1) Id FROM core.VatRate WHERE Code = N'S21' ORDER BY ValidFrom DESC");
        var advance = await Send(new SaveInvoice(null, null, Today, partner, "RON", null, null, null, null, null, null, null, null, null,
            [new SalesInvoiceLineInput(null, null, "Avans servicii", uom, 1m, 100m, null, vat, null, null)], null, null));
        await Send(new ValidateInvoice(advance.Id, advance.RowVersion));

        await BlockCustomer(partner, onPartnerCard: false);
        Assert.Equal("SALES_CUSTOMER_BLOCKED", await Error(() => Send(new ValidateInvoice(withDelivery.Id, withDelivery.RowVersion))));
        // Chiar cu avizul intern trecut fortat in Validat, factura cu livrare ramane refuzata.
        var internalNote = (await Send(new GetInvoice(withDelivery.Id))).Header.InternalDeliveryNoteId!.Value;
        await Query<int>("UPDATE sales.SalesDeliveryNote SET [Status] = 3, Number = N'INTERN-R148' WHERE Id = @Id; SELECT 1;", new { Id = internalNote });
        Assert.False(await SourcesValidated(withDelivery.Id));
        Assert.Equal("SALES_CUSTOMER_BLOCKED", await Error(() => Send(new ValidateInvoice(withDelivery.Id, withDelivery.RowVersion))));
        await Query<int>("UPDATE sales.SalesDeliveryNote SET [Status] = 1, Number = NULL WHERE Id = @Id; SELECT 1;", new { Id = internalNote });

        // Linia de comanda (sursa 2) nu e sursa validata, oricare ar fi starea comenzii: comanda nu e document de livrare (hotarat la R203, 23.12.2026).
        Assert.True(await SourcesValidated(fromNote.Id));
        await Query<int>("UPDATE sales.SalesInvoiceLine SET SourceKind = 2, SalesOrderLineId = @L WHERE InvoiceId = @I; SELECT 1;",
            new { I = fromNote.Id, L = order.Lines[0].Id });
        await Query<int>("UPDATE sales.SalesOrder SET [Status] = 3 WHERE Id = @Id; SELECT 1;", new { order.Header.Id });
        Assert.False(await SourcesValidated(fromNote.Id));
        await Query<int>("UPDATE sales.SalesOrder SET [Status] = 4 WHERE Id = @Id; SELECT 1;", new { order.Header.Id });
        Assert.False(await SourcesValidated(fromNote.Id));

        // Linia de raport de consum (sursa 4): raportul validat (3) e document validat; facturat (4) sau al altei firme, nu.
        var reportLine = await Query<long>("""
            INSERT INTO sales.ConsignmentReport (CompanyId, Number, DocDate, PartnerId, ConsignmentWarehouseId, PeriodFrom, PeriodTo, [Status], CreatedBy)
            VALUES (@C, @N, CAST(SYSDATETIME() AS date), @P, @W, CAST(SYSDATETIME() AS date), CAST(SYSDATETIME() AS date), 3, 1);
            INSERT INTO sales.ConsignmentReportLine (ReportId, [LineNo], ItemVariantId, QtyBase) VALUES (SCOPE_IDENTITY(), 1, @V, 40);
            SELECT CAST(SCOPE_IDENTITY() AS bigint);
            """, new { C = Database.CompanyId, N = Unique("RC-"), P = partner, W = warehouse, V = c.Variant });
        Task<int> Report(byte status, int companyId) => Query<int>("""
            UPDATE r SET [Status] = @S, CompanyId = @C FROM sales.ConsignmentReport AS r JOIN sales.ConsignmentReportLine AS l ON l.ReportId = r.Id WHERE l.Id = @L;
            SELECT 1;
            """, new { S = status, C = companyId, L = reportLine });
        await Query<int>("UPDATE sales.SalesInvoiceLine SET SourceKind = 4, ConsignmentReportLineId = @L WHERE InvoiceId = @I; SELECT 1;",
            new { I = fromNote.Id, L = reportLine });
        Assert.True(await SourcesValidated(fromNote.Id));
        await Report(4, Database.CompanyId);
        Assert.False(await SourcesValidated(fromNote.Id));
        await Report(3, Database.OtherCompanyId);
        Assert.False(await SourcesValidated(fromNote.Id));
        await Report(3, Database.CompanyId);
        Assert.True(await SourcesValidated(fromNote.Id));

        // Regularizarea avansului (sursa 6): factura de avans (InvoiceKind = 2) validata (3) sau incasata (4) e document validat; stornata (8), alt fel
        // de factura sau a altei firme, nu.
        Task<int> Advance(byte kind, byte status, int companyId) =>
            Query<int>("UPDATE sales.SalesInvoice SET InvoiceKind = @K, [Status] = @S, CompanyId = @C WHERE Id = @Id; SELECT 1;",
                new { K = kind, S = status, C = companyId, advance.Id });
        await Advance(2, 3, Database.CompanyId);
        await Query<int>("UPDATE sales.SalesInvoiceLine SET SourceKind = 6, AdvanceInvoiceId = @A WHERE InvoiceId = @I; SELECT 1;",
            new { I = fromNote.Id, A = advance.Id });
        Assert.True(await SourcesValidated(fromNote.Id));
        await Advance(2, 4, Database.CompanyId);
        Assert.True(await SourcesValidated(fromNote.Id));
        await Advance(2, 8, Database.CompanyId);
        Assert.False(await SourcesValidated(fromNote.Id));
        await Advance(1, 3, Database.CompanyId);
        Assert.False(await SourcesValidated(fromNote.Id));
        await Advance(2, 3, Database.OtherCompanyId);
        Assert.False(await SourcesValidated(fromNote.Id));
        await Advance(1, 3, Database.CompanyId);

        // Linia de aviz (sursa 1): avizul validat al altei firme nu e sursa validata (SP-25).
        await Query<int>("UPDATE sales.SalesInvoiceLine SET SourceKind = 1 WHERE InvoiceId = @I; SELECT 1;", new { I = fromNote.Id });
        Assert.True(await SourcesValidated(fromNote.Id));
        await Query<int>("UPDATE sales.SalesDeliveryNote SET CompanyId = @O WHERE Id = @Id; SELECT 1;", new { note.Header.Id, O = Database.OtherCompanyId });
        Assert.False(await SourcesValidated(fromNote.Id));
        await Query<int>("UPDATE sales.SalesDeliveryNote SET CompanyId = @C WHERE Id = @Id; SELECT 1;", new { note.Header.Id, C = Database.CompanyId });
    }

    [Fact]
    [Trait("Criteriu", "02.03-V5-A4")]
    public async Task Invoice_numbers_follow_the_dates_of_the_series()
    {
        Assert.SkipWhen(Today.DayOfYear == 1, "Ziua anterioara e in seria anului trecut.");
        await Ensure();
        var partner = await Database.CreatePartner("Numerotare SRL");
        var service = await Query<int>("SELECT TOP (1) Id FROM core.UnitOfMeasure ORDER BY Id");
        var vat = await Query<int>("SELECT TOP (1) Id FROM core.VatRate WHERE Code = N'S21' ORDER BY ValidFrom DESC");
        SaveInvoice Manual(DateOnly date) => new(null, null, date, partner, "RON", null, null, null, null, null, null, null, null, null,
            [new SalesInvoiceLineInput(null, null, "Servicii de consultanță", service, 1m, 1000m, null, vat, null, null)], null, null);
        var today = await Send(Manual(Today));
        var number = (await Send(new ValidateInvoice(today.Id, today.RowVersion))).Number!;
        var yesterday = await Send(Manual(Today.AddDays(-1)));
        Assert.Equal("SALES_INV_DATE_BEFORE_LAST", await Error(() => Send(new ValidateInvoice(yesterday.Id, yesterday.RowVersion))));

        // Refuzul nu consuma numarul: urmatoarea factura are numarul imediat urmator.
        var next = await Send(Manual(Today));
        var nextNumber = (await Send(new ValidateInvoice(next.Id, next.RowVersion))).Number!;
        Assert.Equal(long.Parse(number[^6..]) + 1, long.Parse(nextNumber[^6..]));
        var manual = await Send(new GetInvoice(next.Id));
        Assert.Equal(("FV-MAN", 1000m, 210m), (manual.Header.TransactionCode, manual.Header.NetAmount, manual.Header.VatAmount));
    }

    [Fact]
    public async Task An_invoice_without_source_refuses_stock_items()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Fara Sursa SRL");
        var c = await Catalog(5m);
        Assert.Equal("SALES_INV_NONSTOCK_ONLY", await Error(() => Send(new SaveInvoice(null, null, Today, partner, "RON", null, null, null, null, null, null,
            null, null, null, [new SalesInvoiceLineInput(null, c.Variant, null, null, 2m, null, null, null, null, null)], null, null))));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V1-A6")]
    [Trait("Criteriu", "02.03-V5-A6")]
    public async Task An_invoice_with_delivery_issues_the_stock_with_the_invoice_number_in_one_transaction()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Cash and Carry SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(9m);
        await Query<int>("UPDATE sales.PriceList SET IsDefault = 0 WHERE CompanyId = @C AND Id <> @L; UPDATE sales.PriceList SET IsDefault = 1 WHERE Id = @L; SELECT 1;",
            new { C = Database.CompanyId, L = c.ListId });
        FakeStockLedger.Costs[c.Variant] = 5m;
        var tt = await Transaction("FV-LIV");
        SaveInvoice WithDelivery(decimal qty, int? paymentMethod = null) => new(null, tt, Today, partner, "RON", null, paymentMethod, null, null, null, null,
            null, warehouse, null, [new SalesInvoiceLineInput(null, c.Variant, null, null, qty, null, null, null, null, null)], null, null);

        // Ciorna: avizul intern in ciorna, legat de factura, fara numar.
        var draft = await Send(WithDelivery(10m));
        var invoice = await Send(new GetInvoice(draft.Id));
        Assert.Equal((SalesInvoiceKind.WithDelivery, 90m, 18.90m), (invoice.Header.InvoiceKind, invoice.Header.NetAmount, invoice.Header.VatAmount));
        var noteId = invoice.Header.InternalDeliveryNoteId!.Value;
        var note = await Send(new GetDeliveryNote(noteId));
        Assert.Equal((true, SalesDeliveryNoteStatus.Draft), (note.Header.IsInvoiceDelivery, note.Header.Status));
        Assert.Equal("SALES_DN_INVOICE_DELIVERY", await Error(() => Send(new ValidateDeliveryNote(noteId, note.Header.RowVersion))));

        // Esecul la iesirea din stoc nu lasa nici factura validata, nici avizul, nici numarul consumat (V1-A6).
        FakeStockLedger.Failing[c.Variant] = true;
        Assert.Equal("INV_STOCK_INSUFFICIENT", await Error(() => Send(new ValidateInvoice(draft.Id, draft.RowVersion))));
        Assert.Equal((SalesInvoiceStatus.Draft, (string?)null), ((await Send(new GetInvoice(draft.Id))).Header.Status, (await Send(new GetInvoice(draft.Id))).Header.Number));
        Assert.Equal(SalesDeliveryNoteStatus.Draft, (await Send(new GetDeliveryNote(noteId))).Header.Status);
        FakeStockLedger.Failing.Clear();

        // Validarea: avizul intern iese din stoc cu numarul facturii si se inchide; costul trece pe factura.
        var state = await Send(new ValidateInvoice(draft.Id, draft.RowVersion));
        note = await Send(new GetDeliveryNote(noteId));
        Assert.Equal((state.Number, SalesDeliveryNoteStatus.Closed), (note.Header.Number, note.Header.Status));
        Assert.Equal(-10m, FakeStockLedger.Postings[noteId].Lines.Sum(l => l.QtyBase));
        Assert.Equal(50m, (await Send(new GetInvoice(draft.Id))).Header.CostAmountRon);

        // Plata numerar peste 5.000 lei pe zi la acelasi client e refuzata (Legea 70/2015).
        var cash = await Query<int>("SELECT TOP (1) Id FROM core.PaymentMethod WHERE Kind = 1 ORDER BY Id");
        var big = await Send(WithDelivery(500m, cash));
        Assert.Equal("SALES_CASH_LIMIT", await Error(() => Send(new ValidateInvoice(big.Id, big.RowVersion))));

        // Stergerea ciornei sterge si avizul ei intern.
        var bigNote = (await Send(new GetInvoice(big.Id))).Header.InternalDeliveryNoteId!.Value;
        await Send(new DeleteInvoice(big.Id, big.RowVersion));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM sales.SalesDeliveryNote WHERE Id = @Id", new { Id = bigNote }));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V5-A9")]
    public async Task Goods_to_an_eu_customer_with_a_valid_vies_code_are_exempt_with_the_legal_mention()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Kunde GmbH");
        await Query<int>("UPDATE core.Partner SET CountryCode = 'DE', FiscalCode = N'DE123456789', VatPayer = 1 WHERE Id = @Id; SELECT 1;", new { Id = partner });
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(10m);
        var order = await ConfirmedOrder(partner, c.ListId, warehouse, c.Variant, 50m);
        var note = await Delivered(order, 50m);

        // Bunurile catre un client UE cu cod de TVA: categoria K, cota 0, motivul implicit si mentiunea; fara TVA.
        var draft = await InvoiceFrom(note, 50m);
        var invoice = await Send(new GetInvoice(draft.Id));
        Assert.Equal(("K", 0m, 0m, "VATEX-EU-IC"), (invoice.Lines[0].VatCategoryCode, invoice.Lines[0].VatPercent, invoice.Header.VatAmount,
            invoice.Lines[0].VatExemptionReasonCode));
        Assert.Contains("art. 294", invoice.Header.LegalMentions);

        // VIES invalid sau fara raspuns blocheaza validarea (52507); valid, factura se valideaza.
        FakeVies.Valid = false;
        Assert.Equal("SALES_INV_VIES_INVALID", await Error(() => Send(new ValidateInvoice(draft.Id, draft.RowVersion))));
        FakeVies.Valid = null;
        Assert.Equal("SALES_INV_VIES_INVALID", await Error(() => Send(new ValidateInvoice(draft.Id, draft.RowVersion))));
        FakeVies.Valid = true;
        Assert.StartsWith("FV", (await Send(new ValidateInvoice(draft.Id, draft.RowVersion))).Number);
    }
}
