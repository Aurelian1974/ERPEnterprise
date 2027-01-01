using System.Globalization;
using System.Text;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Settlement;
using Erp.Inventory.Application.Warehouses;
using Erp.Inventory.Contracts;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;
using Microsoft.Data.SqlClient;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Factura cu recepție (FF-REC; 02.04 A5 4.3, 4.8 pasul 3, R313): marfa fără NIR și fără comandă intră în stoc la validarea facturii, pe un NIR-FF creat și validat în aceeași
/// tranzacție, în gestiunea aleasă la înregistrarea din inbox.
/// </summary>
[Trait("Category", "Integration")]
[Trait("Criteriu", "02.04-A5-A10")]
public sealed class InvoiceWithReceiptIntegrationTests : InvoiceAccountingTestBase, IClassFixture<PurchasingDatabase>
{
    public InvoiceWithReceiptIntegrationTests(PurchasingDatabase database) : base(database)
    {
        Permissions.UnionWith([PurchasingPermissions.InboxView, PurchasingPermissions.InboxProcess, PurchasingPermissions.SupplierItemManage]);
        // NIR-ul are documentul furnizorului (factura), deci dreptul pentru recepția fără document nu e cerut.
        Permissions.Remove(PurchasingPermissions.ReceiptNoSupplierDoc);
    }

    private static async Task<ErpException> Refused(Func<Task> action) => await Assert.ThrowsAnyAsync<ErpException>(action);

    private static EInvoiceXmlLine Line(string name, decimal qty, decimal price) => new(null, name, qty, price, 21m);

    /// <summary>Elementul din inbox cu liniile date, fiecare potrivită cu articolul ei, în unitatea lui de bază.</summary>
    private Task<InboxItemDetail> Imported(DateOnly date, params (EInvoiceXmlLine Line, int Variant)[] lines) =>
        Imported(date, [.. lines.Select(l => (l.Line, l.Variant, (int?)null))], "RON");

    private async Task<InboxItemDetail> Imported(DateOnly date, IReadOnlyList<(EInvoiceXmlLine Line, int Variant, int? Uom)> lines, string currency, string typeCode = "380")
    {
        var supplier = await NewSupplier();
        var fiscal = Random.Shared.Next(10_000_000, 99_999_999).ToString(CultureInfo.InvariantCulture);
        await Execute("UPDATE core.Partner SET FiscalCode = @fiscal WHERE Id = @supplier", new { fiscal, supplier });
        var xml = EInvoiceXml.Invoice(Unique("FR "), fiscal, date, [.. lines.Select(l => l.Line)], typeCode: typeCode).Replace("RON", currency, StringComparison.Ordinal);
        var imported = await Send(new ImportEInvoices("factura.xml", Convert.ToBase64String(Encoding.UTF8.GetBytes(xml))));
        var item = await Send(new GetInboxItem(Assert.Single(imported.Created)));
        foreach (var (line, (_, variant, uom)) in item.Lines.Zip(lines))
        {
            item = await Send(new MatchInboxLines(item.Header.Id, [line.Id], variant, uom, false, null, null));
        }

        return item;
    }

    /// <summary>Încă o e-Factură cu numărul dat, venită din SPV de la un furnizor care există: 10 × 8 lei, potrivită cu articolul.</summary>
    private async Task<InboxItemDetail> ImportedFrom(int supplier, string number, int variant, string? order = null)
    {
        var xml = EInvoiceXml.Invoice(number, await Query<string>("SELECT FiscalCode FROM core.Partner WHERE Id = @supplier", new { supplier }), Today, [Line("Marfă", 10m, 8m)], order: order);
        // Numele fișierului e indexul din SPV: același număr de factură cu alt index e alt element.
        var imported = await Send(new ImportEInvoices($"{Random.Shared.NextInt64(4_000_000_000, 4_999_999_999)}.xml", Convert.ToBase64String(Encoding.UTF8.GetBytes(xml))));
        var item = await Send(new GetInboxItem(Assert.Single(imported.Created)));
        return item.Header.Status == InboxStatus.Registered ? item : await Send(new MatchInboxLines(item.Header.Id, [item.Lines[0].Id], variant, null, false, null, null));
    }

    /// <summary>Soldurile notelor facturii și ale NIR-ului ei, cu TVA-ul NIR-ului rămas nefacturat, fără conturile închise.</summary>
    private Task<List<(string Code, decimal Amount)>> Balances(SupplierInvoiceValidated validated) => BalancesOf(validated.ReceiptId, validated.Id);

    private async Task<List<(string Code, decimal Amount)>> BalancesOf(long? receipt, params long[] invoices)
    {
        await PostAccounting();
        return [.. await QueryList<(string Code, decimal Amount)>("""
            SELECT a.Code, SUM(l.DebitRon - l.CreditRon) AS Amount
            FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId JOIN fin.GlAccount AS a ON a.Id = l.AccountId
            WHERE (e.SourceDocumentType = @type AND e.SourceDocumentId IN @invoices)
               OR (e.SourceDocumentType IN ('Purchasing.GoodsReceipt', 'Inventory.Purchasing.GoodsReceipt', 'Purchasing.ReceiptVat') AND e.SourceDocumentId = @receipt)
            GROUP BY a.Code HAVING SUM(l.DebitRon - l.CreditRon) <> 0 ORDER BY a.Code;
            """, new { type = FacturaFurnizorValidata.DocumentType, invoices, receipt })];
    }

    /// <summary>Factura cu recepție, în ciornă, cu o linie de marfă: 10 × 8 lei, în gestiunea dată (null: una nouă).</summary>
    private async Task<(SupplierInvoiceDetail Invoice, int Warehouse, int Variant)> Draft(TrackingMode tracking = TrackingMode.None, DateOnly? date = null, int? warehouse = null)
    {
        var into = warehouse ?? await NewWarehouse();
        var (variant, _) = await NewStockItem(tracking);
        var item = await Imported(date ?? Today, (Line("Marfă din magazin", 10m, 8m), variant));
        return (await Registered(item, into), into, variant);
    }

    private async Task<SupplierInvoiceDetail> Registered(InboxItemDetail item, int? warehouse) =>
        await Send(new GetSupplierInvoice((await Send(new RegisterInboxItem(item.Header.Id, warehouse))).Id));

    private Task<(decimal Qty, decimal Cost)> Stock(int warehouse, int variant) =>
        Query<(decimal, decimal)>("SELECT ISNULL(SUM(QtyOnHand), 0), ISNULL(SUM(CostOnHand), 0) FROM inv.Stock WHERE WarehouseId = @warehouse AND ItemVariantId = @variant",
            new { warehouse, variant });

    private Task Setting(string column, int value) => Execute($"UPDATE purch.PurchaseSettings SET {column} = @value WHERE CompanyId = @CompanyId", new { value, Database.CompanyId });

    /// <summary>Numerele următoare ale facturilor și NIR-urilor.</summary>
    private Task<string> NextNumbers() => Query<string>("""
        SELECT STRING_AGG(CONCAT(t.Code, ':', s.NextNumber), ' ') WITHIN GROUP (ORDER BY t.Code, s.[Year])
        FROM core.NumberSeries AS s JOIN core.DocumentType AS t ON t.Id = s.DocumentTypeId
        WHERE s.CompanyId = @CompanyId AND t.Code IN ('Purchasing.SupplierInvoice', 'Purchasing.GoodsReceipt');
        """, new { Database.CompanyId });

    private Task<int> ReceiptsIn(int warehouse) => Query<int>("SELECT COUNT(*) FROM purch.GoodsReceipt WHERE WarehouseId = @warehouse", new { warehouse });

    [Fact]
    public async Task Validating_the_invoice_receives_its_goods_at_the_invoice_price_and_closes_the_uninvoiced_receipts_account()
    {
        var (invoice, warehouse, variant) = await Draft();
        Assert.Equal(("FF-REC", warehouse, null), (invoice.Header.TransactionCode, invoice.Header.WarehouseId, invoice.Header.ReceiptId));

        var validated = await Send(new ValidateSupplierInvoice(invoice.Header.Id));
        var after = await Send(new GetSupplierInvoice(invoice.Header.Id));
        Assert.Equal(validated.ReceiptId, after.Header.ReceiptId);
        Assert.Equal(validated.RowVersion, after.Header.RowVersion);

        var nir = await Send(new GetGoodsReceipt(validated.ReceiptId!.Value));
        Assert.Equal((GoodsReceiptStatus.Validated, validated.ReceiptNumber, warehouse, Today), (nir.Header.Status, nir.Header.Number, nir.Header.WarehouseId, nir.Header.ReceiptDate));
        Assert.Equal((SupplierDocKind.Invoice, invoice.Header.SupplierDocNo, Today), (nir.Header.SupplierDocKind, nir.Header.SupplierDocNo, nir.Header.SupplierDocDate));
        Assert.Equal((variant, 10m, 8m), (Assert.Single(nir.Lines).ItemVariantId, nir.Lines[0].AcceptedQty, nir.Lines[0].UnitPrice));
        Assert.Equal((10m, 80m), await Stock(warehouse, variant));
        Assert.True(Assert.Single(after.Lines).IsReceivedAfter);

        Assert.Equal([("371", 80m), ("401", -96.80m), ("4426", 16.80m)], await Balances(validated));

        // A doua recepție din aceeași factură nu mai are ce lua.
        var second = await TransactionId("NIR-FF");
        Assert.Equal(DocumentLinkErrorCodes.LinkQtyExceeded, (await Refused(() => Send(new GenerateGoodsReceipt(second,
            [new GenerationPick(PurchaseDocumentTypes.SupplierInvoice, invoice.Header.Id, invoice.Lines[0].Id, 10m, null, null)], null, warehouse)))).Code);
    }

    /// <summary>
    /// NIR-ul ia cantitatea și valoarea facturii, fără altă rotunjire: 1,2344 tone sunt 1.234,4 kg (nu 1,234 tone), 400 de baxuri a 10,00 lei sunt 4.000,00 lei (nu
    /// 24.000 × 0,083333). Unitatea care nu dă chiar cantitatea de bază a facturii (8,3333 cutii de 12 = 100 de bucăți; 1,2344 kg = 1,234) cedează locul celei de bază.
    /// </summary>
    [Theory]
    [Trait("Criteriu", "R313")]
    [InlineData(1000, 1.2344, 2000, 1234.4, 2468.80, true)]
    [InlineData(1000, 1.2345, 2000, 1234.5, 2469.00, true)]
    [InlineData(12, 400, 10, 4800, 4000.00, true)]
    [InlineData(12, 2000, 1, 24000, 2000.00, true)]
    [InlineData(12, 8.3333, 12, 100, 100.00, false)]
    [InlineData(1, 1.2344, 10, 1.234, 12.34, false)]
    public async Task The_receipt_takes_the_quantity_and_the_value_of_the_invoice_whatever_the_unit(decimal factor, decimal qty, decimal price, decimal stock, decimal value, bool sameUnit)
    {
        var warehouse = await NewWarehouse();
        var (variant, uom) = await NewStockItem();
        var unit = factor == 1m ? uom : await UnitOf(variant, uom, factor);
        var validated = await Send(new ValidateSupplierInvoice((await Registered(await Imported(Today, [(Line("Marfă", qty, price), variant, unit)], "RON"), warehouse)).Header.Id));

        var line = Assert.Single((await Send(new GetGoodsReceipt(validated.ReceiptId!.Value))).Lines);
        Assert.Equal((stock, value, sameUnit ? (unit, qty) : (uom, stock)), (line.AcceptedQtyBase, line.NetAmountRon, (line.UomId, line.AcceptedQty)));
        Assert.Equal((stock, value), await Stock(warehouse, variant));
        Assert.Equal([("371", value)], (await Balances(validated)).Where(b => b.Code is "371" or "408"));
    }

    [Theory]
    [Trait("Criteriu", "R313")]
    [InlineData(1000, 1.2345, 1.0001, 1000.1, 234.4)]
    [InlineData(12, 8.3333, 5, 60, 40)]
    public async Task The_lots_given_in_the_unit_of_the_invoice_enter_the_stock_in_the_base_unit(decimal factor, decimal qty, decimal first, decimal firstBase, decimal secondBase)
    {
        var warehouse = await NewWarehouse();
        var (variant, uom) = await NewStockItem(TrackingMode.Lot);
        var invoice = await Registered(await Imported(Today, [(Line("Marfă", qty, 10m), variant, await UnitOf(variant, uom, factor))], "RON"), warehouse);
        await Send(new ValidateSupplierInvoice(invoice.Header.Id, new InvoiceReceiptInput(null, [new InvoiceReceiptLineInput(invoice.Lines[0].Id,
            [new ReceiptTrackingInput(null, first, "A", null, null, null, null), new ReceiptTrackingInput(null, qty - first, "B", null, null, null, null)])])));

        Assert.Equal([("A", firstBase), ("B", secondBase)], await QueryList<(string, decimal)>("""
            SELECT l.LotCode, s.QtyOnHand FROM inv.Stock AS s JOIN inv.Lot AS l ON l.Id = s.LotId WHERE s.WarehouseId = @warehouse AND s.ItemVariantId = @variant ORDER BY l.LotCode;
            """, new { warehouse, variant }));
        Assert.Equal(invoice.Lines[0].NetAmountRon, (await Stock(warehouse, variant)).Cost);
    }

    /// <summary>Marfa primită la altă dată decât cea a facturii intră la cursul facturii; la cursul zilei de recepție, diferența de curs ar rămâne pe 408.</summary>
    [Fact]
    [Trait("Criteriu", "R313")]
    public async Task A_foreign_currency_invoice_receives_its_goods_at_its_own_exchange_rate()
    {
        var issued = Today.AddDays(-3);
        // Cursul unei zile e cel publicat în ziua dinainte.
        await TestExchangeRate.SetAsync(Database.ConnectionString, "EUR", issued.AddDays(-1), 5.0000m);
        await TestExchangeRate.SetAsync(Database.ConnectionString, "EUR", Today.AddDays(-1), 5.1000m);
        var warehouse = await NewWarehouse();
        var (variant, _) = await NewStockItem();
        var invoice = await Registered(await Imported(issued, [(Line("Marfă", 10m, 8m), variant, null)], "EUR"), warehouse);
        var validated = await Send(new ValidateSupplierInvoice(invoice.Header.Id));

        var nir = (await Send(new GetGoodsReceipt(validated.ReceiptId!.Value))).Header;
        Assert.Equal((Today, "EUR", 5m, issued, 80m, 400m), (nir.ReceiptDate, nir.CurrencyCode, nir.ExchangeRate, nir.ExchangeRateDate, nir.NetAmount, nir.NetAmountRon));
        Assert.Equal((10m, 400m), await Stock(warehouse, variant));
        Assert.Equal([("371", 400m)], (await Balances(validated)).Where(b => b.Code is "371" or "408"));
    }

    /// <summary>Stornarea facturii nu scoate marfa din stoc: NIR-ul ei rămâne validat și se facturează din nou prin FF-NIR (R218).</summary>
    [Fact]
    public async Task Reversing_the_invoice_keeps_the_goods_in_stock_and_frees_their_receipt_for_another_invoice()
    {
        Permissions.Add(PurchasingPermissions.InvoiceReverse);
        var (invoice, warehouse, variant) = await Draft();
        var validated = await Send(new ValidateSupplierInvoice(invoice.Header.Id));
        var reversal = await Send(new ReverseSupplierInvoice(invoice.Header.Id, "Factură greșită"));

        var nir = await Send(new GetGoodsReceipt(validated.ReceiptId!.Value));
        Assert.Equal(GoodsReceiptStatus.Validated, nir.Header.Status);
        Assert.Equal((10m, 80m), await Stock(warehouse, variant));
        Assert.Equal(1, await ReceiptsIn(warehouse));

        var again = await Send(new GenerateSupplierInvoice(await TransactionId("FF-NIR"),
            [new GenerationPick(PurchaseDocumentTypes.GoodsReceipt, nir.Header.Id, nir.Lines[0].Id, 10m, null, null)],
            new InvoiceHeaderInput(Unique("F "), Today, null, null, 4, null, null, null, null, null, null)));
        await Send(new ValidateSupplierInvoice(again.Id));
        await PostAccounting();
        var balances = await Balances(invoice.Header.Id, reversal.Id, again.Id);
        Assert.Equal(-96.80m, balances["401"]);
        Assert.Equal((10m, 80m), await Stock(warehouse, variant));
    }

    /// <summary>
    /// După stornarea internă marfa e deja în stoc, pe NIR-ul rămas: elementul din inbox îl primește ca sursă, deci gestiunea nu se mai alege, iar factura înregistrată din nou
    /// îl facturează. La fel când NIR-ul s-a făcut separat, din factură.
    /// </summary>
    [Theory]
    [Trait("Criteriu", "R313")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task After_a_reversal_the_invoice_registered_again_takes_the_remaining_receipt_instead_of_the_goods_once_more(bool withReceipt)
    {
        Permissions.Add(PurchasingPermissions.InvoiceReverse);
        var warehouse = await NewWarehouse();
        var (variant, _) = await NewStockItem();
        var item = await Imported(Today, (Line("Marfă", 10m, 8m), variant));
        var first = await Registered(item, withReceipt ? warehouse : null);
        var receipt = (await Send(new ValidateSupplierInvoice(first.Header.Id))).ReceiptId;
        if (receipt is null)
        {
            receipt = (await Send(new GenerateGoodsReceipt(await TransactionId("NIR-FF"),
                [new GenerationPick(PurchaseDocumentTypes.SupplierInvoice, first.Header.Id, first.Lines[0].Id, 10m, null, null)], null, warehouse))).Single().Id;
            await Send(new ValidateGoodsReceipt(receipt.Value));
        }

        var reversal = await Send(new ReverseSupplierInvoice(first.Header.Id, "Factură greșită"));

        var reopened = await Send(new GetInboxItem(item.Header.Id));
        Assert.Equal((InboxStatus.Ready, false, receipt), (reopened.Header.Status, reopened.CanReceive, Assert.Single(reopened.Lines).SourceDocumentId));
        Assert.Equal("PURCH_INVALID_DATA", (await Refused(() => Registered(item, warehouse))).Code);

        var again = await Registered(item, null);
        Assert.Equal(("FF-EF", receipt), (again.Header.TransactionCode, Assert.Single(again.Lines).SourceDocumentId));
        await Send(new ValidateSupplierInvoice(again.Header.Id));
        Assert.Equal((10m, 80m, 1), ((await Stock(warehouse, variant)).Qty, (await Stock(warehouse, variant)).Cost, await ReceiptsIn(warehouse)));
        Assert.Equal([("371", 80m), ("401", -96.80m), ("4426", 16.80m)], await BalancesOf(receipt, first.Header.Id, reversal.Id, again.Header.Id));
    }

    /// <summary>Aceeași factură venită de două ori din SPV, cu alt index: amândouă elementele legate de ea se redeschid la stornare, cu sursa și cu urma lor în jurnalul stărilor.</summary>
    [Fact]
    [Trait("Criteriu", "R313")]
    public async Task Every_inbox_item_of_a_reversed_invoice_is_reopened_with_its_source_and_logged()
    {
        Permissions.Add(PurchasingPermissions.InvoiceReverse);
        var warehouse = await NewWarehouse();
        var (variant, _) = await NewStockItem();
        var first = await Imported(Today, (Line("Marfă", 10m, 8m), variant));
        var second = await ImportedFrom(first.Header.PartnerId!.Value, first.Header.InvoiceNo, variant);

        var invoice = await Registered(first, warehouse);
        var linked = await Send(new RefreshInboxItem(second.Header.Id));
        Assert.Equal((InboxStatus.Registered, invoice.Header.Id), (linked.Header.Status, linked.Header.InvoiceId));
        var receipt = (await Send(new ValidateSupplierInvoice(invoice.Header.Id))).ReceiptId;
        await Send(new ReverseSupplierInvoice(invoice.Header.Id, "Factură greșită"));

        foreach (var id in new[] { first.Header.Id, second.Header.Id })
        {
            var item = await Send(new GetInboxItem(id));
            Assert.Equal((InboxStatus.Ready, null, receipt), (item.Header.Status, item.Header.InvoiceId, Assert.Single(item.Lines).SourceDocumentId));
            Assert.Equal(1, await Query<int>("""
                SELECT COUNT(*) FROM core.DocumentStatusLog
                WHERE CompanyId = @CompanyId AND DocumentType = 'Purchasing.EInvoiceInboxItem' AND DocumentId = @id AND FromStatus = 4 AND ToStatus = 3;
                """, new { Database.CompanyId, id }));
        }
    }

    /// <summary>
    /// Marfa intrată între timp pe alt NIR nu mai intră o dată din factură: la înregistrare se caută din nou sursa liniilor, iar NIR-ul cu numărul facturii oprește și
    /// validarea ciornei. Avizul cu același număr și factura de anul trecut sunt alte documente.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "R313")]
    public async Task Goods_received_meanwhile_on_another_receipt_do_not_enter_the_stock_again_with_the_invoice()
    {
        var warehouse = await NewWarehouse();
        var (variant, uom) = await NewStockItem();
        async Task<long> Receive(InboxItemDetail item, SupplierDocKind kind, string number, DateOnly date) =>
            (await Send(new SaveGoodsReceipt(null, await TransactionId("NIR-MAN"), item.Header.PartnerId!.Value, null, warehouse, Today, null, kind, number, date, null,
                [new GoodsReceiptLineInput(null, variant, uom, 10m, 0m, 8m, null, null, null, null, false, null, null, null)], null))).Id;
        Task<InboxItemDetail> Import() => Imported(Today, (Line("Marfă", 10m, 8m), variant));

        var noted = await Import();
        await Send(new ValidateGoodsReceipt(await Receive(noted, SupplierDocKind.DeliveryNote, Unique("AV "), Today)));
        Assert.True((await Send(new GetInboxItem(noted.Header.Id))).CanReceive);
        Assert.Equal("PURCH_INVALID_DATA", (await Refused(() => Registered(noted, warehouse))).Code);

        var item = await Import();
        var draft = await Registered(item, warehouse);
        var receipt = await Receive(item, SupplierDocKind.Invoice, item.Header.InvoiceNo.Replace(' ', '-').ToLowerInvariant(), Today);
        async Task Refuses(Func<Task> action, string where)
        {
            var error = await Refused(action);
            Assert.Equal((ErpErrorKind.Conflict, InvoiceErrorCodes.WithReceiptReceived), (error.Kind, error.Code));
            Assert.Contains(where, error.Message, StringComparison.Ordinal);
        }

        await Refuses(() => Send(new ValidateSupplierInvoice(draft.Header.Id)), "un NIR în ciornă");
        var number = (await Send(new ValidateGoodsReceipt(receipt))).Number;
        await Refuses(() => Send(new ValidateSupplierInvoice(draft.Header.Id)), $"NIR-ul {number}");
        Assert.Equal((20m, 160m), await Stock(warehouse, variant));

        // Ciorna anulată se întoarce în inbox cu NIR-ul ei.
        await Send(new CancelSupplierInvoice(draft.Header.Id));
        Assert.Equal(receipt, Assert.Single((await Registered(item, null)).Lines).SourceDocumentId);

        var other = await Import();
        var allowed = await Registered(other, warehouse);
        await Receive(other, SupplierDocKind.DeliveryNote, other.Header.InvoiceNo, Today);
        await Receive(other, SupplierDocKind.Invoice, other.Header.InvoiceNo, Today.AddYears(-1));
        Assert.NotNull((await Send(new ValidateSupplierInvoice(allowed.Header.Id))).ReceiptId);
    }

    /// <summary>
    /// Anul documentului unui NIR fără dată nu se știe: recepția făcută în anul următor facturii oprește și ea a doua intrare a mărfii. La fel NIR-ul „fără document” care are
    /// totuși scris numărul facturii.
    /// </summary>
    [Theory]
    [InlineData(SupplierDocKind.Invoice)]
    [InlineData(SupplierDocKind.None)]
    [Trait("Criteriu", "R313")]
    public async Task A_receipt_with_the_invoice_number_and_no_document_date_stops_the_invoice_of_the_year_before(SupplierDocKind kind)
    {
        Permissions.Add(PurchasingPermissions.ReceiptNoSupplierDoc);
        var warehouse = await NewWarehouse();
        var (variant, uom) = await NewStockItem();
        // Factura e din decembrie, iar marfa s-a recepționat în anul următor.
        var item = await Imported(new DateOnly(Today.Year - 1, 12, 30), (Line("Marfă", 10m, 8m), variant));
        var draft = await Registered(item, warehouse);
        await Send(new ValidateGoodsReceipt((await Send(new SaveGoodsReceipt(null, await TransactionId("NIR-MAN"), item.Header.PartnerId!.Value, null, warehouse, Today, null,
            kind, item.Header.InvoiceNo, null, null, [new GoodsReceiptLineInput(null, variant, uom, 10m, 0m, 8m, null, null, null, null, false, null, null, null)],
            null))).Id));

        Assert.Equal(InvoiceErrorCodes.WithReceiptReceived, (await Refused(() => Send(new ValidateSupplierInvoice(draft.Header.Id)))).Code);
        Assert.Equal((10m, 80m), await Stock(warehouse, variant));
    }

    /// <summary>
    /// Comanda nu numără recepția făcută din factură (R289), deci factura cu recepție nu preia marfă din comandă: altfel marfa venită pe NIR-ul comenzii ar intra încă o dată.
    /// Drumul numit de refuz: ciorna anulată, apoi factura din NIR.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "R313")]
    public async Task The_goods_of_an_order_are_not_received_with_the_invoice()
    {
        var (warehouse, supplier) = (await NewWarehouse(), await NewSupplier());
        var (variant, uom) = await NewStockItem();
        var order = await SentOrder(supplier, warehouse, OrderLine(variant, uom, 10m, 8m));
        var pick = OrderPick(order.Header.Id, order.Lines[0].Id, 10m);
        var draft = (await Send(new GenerateSupplierInvoice(await TransactionId("FF-REC"), [pick], HeaderOn(Unique("F "), Today, null) with { WarehouseId = warehouse }))).Id;
        var receipt = await ReceiptFrom(order, 10m);

        var error = await Refused(() => Send(new ValidateSupplierInvoice(draft)));
        Assert.Equal((ErpErrorKind.Conflict, InvoiceErrorCodes.WithReceiptFromOrder), (error.Kind, error.Code));
        Assert.Contains(order.Header.Number!, error.Message, StringComparison.Ordinal);

        await Send(new CancelSupplierInvoice(draft));
        var invoice = (await Send(new GenerateSupplierInvoice(await TransactionId("FF-NIR"),
            [new GenerationPick(PurchaseDocumentTypes.GoodsReceipt, receipt.Header.Id, receipt.Lines[0].Id, 10m, null, null)], HeaderOn(Unique("F "), Today, null)))).Id;
        await Send(new ValidateSupplierInvoice(invoice));
        Assert.Equal([("371", 80m), ("401", -96.80m), ("4426", 16.80m)], await BalancesOf(receipt.Header.Id, invoice));
        Assert.Equal(((10m, 80m), 1), (await Stock(warehouse, variant), await ReceiptsIn(warehouse)));
    }

    /// <summary>
    /// NIR-ul și factura validate rămân pe furnizorul unit cu altul: e-Factura furnizorului păstrat îi facturează NIR-ul, ciorna mutată nu mai recepționează marfa lui, iar
    /// factura deja înregistrată la el e recunoscută.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "R313")]
    public async Task Goods_received_from_a_supplier_merged_since_then_do_not_enter_the_stock_again()
    {
        var warehouse = await NewWarehouse();
        var (variant, uom) = await NewStockItem();
        async Task<long> Received(int supplier, SupplierDocKind kind, string number)
        {
            var id = (await Send(new SaveGoodsReceipt(null, await TransactionId("NIR-MAN"), supplier, null, warehouse, Today, null, kind, number, Today, null,
                [new GoodsReceiptLineInput(null, variant, uom, 10m, 0m, 8m, null, null, null, null, false, null, null, null)], null))).Id;
            await Send(new ValidateGoodsReceipt(id));
            return id;
        }

        var registered = await Imported(Today, (Line("Marfă", 10m, 8m), variant));
        var merged = registered.Header.PartnerId!.Value;
        var invoice = await Registered(registered, warehouse);
        await Send(new ValidateSupplierInvoice(invoice.Header.Id));
        var drafted = await ImportedFrom(merged, Unique("FR "), variant);
        var draft = await Registered(drafted, warehouse);
        await Received(merged, SupplierDocKind.Invoice, drafted.Header.InvoiceNo);
        var noted = await Received(merged, SupplierDocKind.DeliveryNote, Unique("AV "));
        var left = await ImportedFrom(merged, Unique("FR "), variant);
        Assert.Equal(noted, Assert.Single(left.Lines).SourceDocumentId);

        var kept = (await Imported(Today, (Line("Marfă", 10m, 8m), variant))).Header.PartnerId!.Value;
        await Merge(kept, merged);

        Assert.Equal(kept, (await Send(new GetSupplierInvoice(draft.Header.Id))).Header.PartnerId);
        Assert.Equal(InvoiceErrorCodes.WithReceiptReceived, (await Refused(() => Send(new ValidateSupplierInvoice(draft.Header.Id)))).Code);

        // Elementul neînregistrat rămâne pe furnizorul unit (R326): refuzul numește furnizorul inactiv, nu sursele.
        Assert.Equal(InvoiceErrorCodes.SupplierInvalid, (await Refused(() => Registered(left, null))).Code);

        var again = await ImportedFrom(kept, registered.Header.InvoiceNo, variant);
        Assert.Equal((InboxStatus.Registered, invoice.Header.Id), (again.Header.Status, again.Header.InvoiceId));

        var item = await ImportedFrom(kept, Unique("FR "), variant);
        Assert.Equal((false, noted), (item.CanReceive, Assert.Single(item.Lines).SourceDocumentId));
        Assert.Equal("PURCH_INVALID_DATA", (await Refused(() => Registered(item, warehouse))).Code);
        var billed = await Registered(item, null);
        Assert.Equal((kept, noted), (billed.Header.PartnerId, Assert.Single(billed.Lines).SourceDocumentId));
        await Send(new ValidateSupplierInvoice(billed.Header.Id));
        Assert.Equal((30m, 240m), await Stock(warehouse, variant));
        Assert.Equal([("371", 80m), ("401", -96.80m), ("4426", 16.80m)], await BalancesOf(noted, billed.Header.Id));
    }

    /// <summary>Comanda închisă rămâne și ea pe furnizorul unit: e-Factura celui păstrat, care o citează, o are ca sursă, deci marfa ei nu se recepționează din factură.</summary>
    [Fact]
    [Trait("Criteriu", "R313")]
    public async Task A_closed_order_of_a_supplier_merged_since_then_is_the_source_of_the_invoice_that_names_it()
    {
        var (warehouse, merged) = (await NewWarehouse(), await NewSupplier());
        var (variant, uom) = await NewStockItem();
        var order = await SentOrder(merged, warehouse, OrderLine(variant, uom, 10m, 8m));
        await Send(new ClosePurchaseOrderLine(order.Header.Id, null, "Restul nu mai vine"));
        var kept = (await Imported(Today, (Line("Marfă", 10m, 8m), variant))).Header.PartnerId!.Value;
        await Merge(kept, merged);
        Assert.Equal((PurchaseOrderStatus.Closed, merged), await Query<(PurchaseOrderStatus, int)>("SELECT [Status], PartnerId FROM purch.PurchaseOrder WHERE Id = @Id",
            new { order.Header.Id }));

        var item = await ImportedFrom(kept, Unique("FR "), variant, order.Header.Number);
        Assert.Equal((false, PurchaseDocumentTypes.PurchaseOrder, order.Header.Id), (item.CanReceive, Assert.Single(item.Lines).SourceLineType, item.Lines[0].SourceDocumentId));
        Assert.Equal("PURCH_INVALID_DATA", (await Refused(() => Registered(item, warehouse))).Code);
        var invoice = await Registered(item, null);
        Assert.Equal((kept, order.Header.Id), (invoice.Header.PartnerId, Assert.Single(invoice.Lines).SourceDocumentId));
    }

    /// <summary>Comanda închisă rămâne și pe articolul unit: e-Factura pe cel păstrat, care o citează, o are ca sursă, numai cu aceeași unitate de bază (SP-24).</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Criteriu", "R315")]
    public async Task A_closed_order_of_an_article_merged_since_then_is_the_source_of_the_invoice_that_names_it(bool otherBaseUnit)
    {
        var (warehouse, supplier) = (await NewWarehouse(), await NewSupplier());
        var ((merged, uom), (kept, _)) = (await NewStockItem(), await NewStockItem());
        var order = await SentOrder(supplier, warehouse, OrderLine(merged, uom, 10m, 8m));
        await Send(new ClosePurchaseOrderLine(order.Header.Id, null, "Restul nu mai vine"));
        if (otherBaseUnit)
        {
            await Execute("UPDATE i SET BaseUomId = (SELECT MIN(Id) FROM core.UnitOfMeasure WHERE Id <> @uom) FROM core.Item AS i JOIN core.ItemVariant AS v ON v.ItemId = i.Id WHERE v.Id = @merged",
                new { uom, merged });
        }

        await MergeItems(kept, merged);
        Assert.Equal(merged, await Query<int>("SELECT ItemVariantId FROM purch.PurchaseOrderLine WHERE Id = @Id", new { order.Lines[0].Id }));

        var item = await ImportedFrom(supplier, Unique("FR "), kept, order.Header.Number);
        var line = Assert.Single(item.Lines);
        Assert.Equal((kept, otherBaseUnit), (line.ItemVariantId!.Value, item.CanReceive));
        if (otherBaseUnit)
        {
            Assert.Null(line.SourceLineId);
            return;
        }

        Assert.Equal((PurchaseDocumentTypes.PurchaseOrder, order.Lines[0].Id), (line.SourceLineType, line.SourceLineId!.Value));
        var invoiced = Assert.Single((await Registered(item, null)).Lines);
        Assert.Equal((order.Lines[0].Id, 10m, 80m), (invoiced.SourceLineId!.Value, invoiced.QtyBase, invoiced.NetAmount));
    }

    [Fact]
    public async Task An_article_with_lots_needs_them_and_a_refused_receipt_leaves_the_invoice_a_draft_with_no_number_used()
    {
        var (invoice, warehouse, variant) = await Draft(TrackingMode.Lot);
        var (id, line) = (invoice.Header.Id, invoice.Lines[0].Id);
        ValidateSupplierInvoice With(params InvoiceReceiptLineInput[] lines) => new(id, new InvoiceReceiptInput(null, lines));
        static ReceiptTrackingInput Lot(string code, decimal qty) => new(null, qty, code, null, null, null, null);

        var numbers = await NextNumbers();
        // Fără niciun lot refuză stocul, după ce NIR-ul și-a luat numărul; cu lotul dat numai pe o parte din cantitate refuză regulile NIR-ului.
        Assert.Equal("INV_LOT_REQUIRED", (await Refused(() => Send(new ValidateSupplierInvoice(id)))).Code);
        Assert.Equal(PurchaseReceiptErrorCodes.ReceiptTrackingIncomplete, (await Refused(() => Send(With(new InvoiceReceiptLineInput(line, [Lot("L1", 6m)]))))).Code);
        Assert.Equal("PURCH_INVALID_REFERENCE", (await Refused(() => Send(With(new InvoiceReceiptLineInput(line + 1_000_000, [Lot("L1", 10m)]))))).Code);
        var negative = await Assert.ThrowsAsync<ErpValidationException>(() => Send(With(new InvoiceReceiptLineInput(line, [Lot("L1", 0m)]))));
        Assert.Contains(negative.Errors.Keys, k => k.EndsWith("qty", StringComparison.OrdinalIgnoreCase));

        var draft = await Send(new GetSupplierInvoice(id));
        Assert.Equal((SupplierInvoiceStatus.Draft, null, null), (draft.Header.Status, draft.Header.Number, draft.Header.ReceiptId));
        Assert.Equal((numbers, 0, (0m, 0m)), (await NextNumbers(), await ReceiptsIn(warehouse), await Stock(warehouse, variant)));

        await Send(With(new InvoiceReceiptLineInput(line, [Lot("L1", 6m), Lot("L2", 4m)])));
        Assert.Equal([("L1", 6m), ("L2", 4m)], await QueryList<(string, decimal)>("""
            SELECT l.LotCode, s.QtyOnHand FROM inv.Stock AS s JOIN inv.Lot AS l ON l.Id = s.LotId WHERE s.WarehouseId = @warehouse AND s.ItemVariantId = @variant ORDER BY l.LotCode;
            """, new { warehouse, variant }));
    }

    [Fact]
    public async Task Only_the_goods_of_a_mixed_invoice_are_received_and_even_with_blind_counting_at_the_invoiced_quantity()
    {
        var warehouse = await NewWarehouse();
        var (goods, _) = await NewStockItem();
        var (service, _) = await ServiceItem();
        var item = await Imported(Today, (Line("Pixuri", 10m, 2m), goods), (Line("Livrare", 1m, 15m), service));
        Assert.True(item.CanReceive);
        Assert.Equal([true, false], item.Lines.Select(l => l.IsStockable));

        await Setting("BlindReceipt", 1);
        try
        {
            var validated = await Send(new ValidateSupplierInvoice((await Registered(item, warehouse)).Header.Id));
            Assert.Equal((goods, 10m), (Assert.Single((await Send(new GetGoodsReceipt(validated.ReceiptId!.Value))).Lines).ItemVariantId, (await Stock(warehouse, goods)).Qty));
        }
        finally
        {
            await Setting("BlindReceipt", 0);
        }
    }

    [Fact]
    public async Task The_receipt_date_is_the_given_day_or_today_or_the_invoice_date_after_the_company_setting()
    {
        var issued = Today.AddDays(-3);
        async Task<DateOnly> Date(DateOnly? given)
        {
            var validated = await Send(new ValidateSupplierInvoice((await Draft(date: issued)).Invoice.Header.Id, new InvoiceReceiptInput(given, null)));
            return (await Send(new GetGoodsReceipt(validated.ReceiptId!.Value))).Header.ReceiptDate;
        }

        Assert.Equal((Today, Today.AddDays(-1)), (await Date(null), await Date(Today.AddDays(-1))));
        await Setting("ReceiptDateRule", 2);
        try
        {
            Assert.Equal((issued, Today.AddDays(-1)), (await Date(null), await Date(Today.AddDays(-1))));

            // Aceeași regulă pentru NIR-ul făcut separat din factură, care are și el documentul furnizorului.
            var (variant, _) = await NewStockItem();
            var invoice = await Registered(await Imported(issued, (Line("Marfă", 5m, 4m), variant)), null);
            await Send(new ValidateSupplierInvoice(invoice.Header.Id));
            var separate = await Send(new GenerateGoodsReceipt(await TransactionId("NIR-FF"),
                [new GenerationPick(PurchaseDocumentTypes.SupplierInvoice, invoice.Header.Id, invoice.Lines[0].Id, 5m, null, null)], null, await NewWarehouse()));
            var nir = (await Send(new GetGoodsReceipt(Assert.Single(separate).Id))).Header;
            Assert.Equal((issued, SupplierDocKind.Invoice, invoice.Header.SupplierDocNo), (nir.ReceiptDate, nir.SupplierDocKind, nir.SupplierDocNo));
            Assert.Equal(GoodsReceiptStatus.Validated, (await Send(new ValidateGoodsReceipt(nir.Id))).Status);
        }
        finally
        {
            await Setting("ReceiptDateRule", 1);
        }
    }

    [Fact]
    public async Task The_inbox_registers_with_a_warehouse_only_goods_that_no_receipt_or_order_brings()
    {
        var warehouse = await NewWarehouse();
        var (goods, uom) = await NewStockItem();
        var (service, _) = await ServiceItem();

        // Fără gestiune, ca până acum: FF-EF, fără NIR la validare.
        var plain = await Registered(await Imported(Today, (Line("Marfă", 2m, 5m), goods)), null);
        Assert.Equal(("FF-EF", null), (plain.Header.TransactionCode, plain.Header.WarehouseId));
        Assert.Null((await Send(new ValidateSupplierInvoice(plain.Header.Id))).ReceiptId);

        var services = await Imported(Today, (Line("Chirie", 1m, 100m), service));
        Assert.False(services.CanReceive);
        // Nota de credit nu se înregistrează din inbox, deci nici gestiunea nu se alege, nici când cantitățile ei au minus în XML (citite cu plus).
        var credit = await Imported(Today, [(Line("Marfă", -1m, 5m), goods, null)], "RON", typeCode: "381");
        Assert.Equal((1m, false), (credit.Lines.Single().Qty, credit.CanReceive));
        Assert.Equal(InvoiceErrorCodes.WithReceiptNoGoods, (await Refused(() => Send(new RegisterInboxItem(services.Header.Id, warehouse)))).Code);

        // Linia legată de un NIR: marfa a intrat deja.
        var item = await Imported(Today, (Line("Marfă", 10m, 10m), goods));
        await ReceiptFrom(await SentOrder(item.Header.PartnerId!.Value, warehouse, OrderLine(goods, uom, 10m, 10m)), 10m);
        var sourced = await Send(new RefreshInboxItem(item.Header.Id));
        Assert.Equal((PurchaseDocumentTypes.GoodsReceipt, false), (Assert.Single(sourced.Lines).SourceLineType, sourced.CanReceive));
        Assert.Equal("PURCH_INVALID_DATA", (await Refused(() => Send(new RegisterInboxItem(item.Header.Id, warehouse)))).Code);

        var open = await Imported(Today, (Line("Marfă", 1m, 10m), goods));
        var foreignWarehouse = await Refused(() => Send(new RegisterInboxItem(open.Header.Id, int.MaxValue)));
        Assert.Equal("PURCH_INVALID_REFERENCE", foreignWarehouse.Code);
        await Setting("AllowInvoiceWithReceipt", 0);
        try
        {
            Assert.False((await Send(new GetInboxItem(open.Header.Id))).CanReceive);
            Assert.Equal(InvoiceErrorCodes.WithReceiptNotAllowed, (await Refused(() => Send(new RegisterInboxItem(open.Header.Id, warehouse)))).Code);
        }
        finally
        {
            await Setting("AllowInvoiceWithReceipt", 1);
        }

        Assert.Equal((InboxStatus.Ready, null), ((await Send(new GetInboxItem(services.Header.Id))).Header.Status, (await Send(new GetInboxItem(open.Header.Id))).Header.InvoiceId));
    }

    [Fact]
    public async Task Validation_checks_the_setting_the_right_and_the_warehouse_again()
    {
        var (invoice, warehouse, _) = await Draft();
        var id = invoice.Header.Id;
        async Task Is(string code, Func<Task>? undo = null)
        {
            var error = await Refused(() => Send(new ValidateSupplierInvoice(id)));
            Assert.Equal(code, error.Code);
            if (undo is not null)
            {
                await undo();
            }
        }

        await Setting("AllowInvoiceWithReceipt", 0);
        await Is(InvoiceErrorCodes.WithReceiptNotAllowed, () => Setting("AllowInvoiceWithReceipt", 1));
        Permissions.Remove(PurchasingPermissions.ReceiptValidate);
        await Is("PURCH_INVOICE_RECEIPT_FORBIDDEN");
        Permissions.Add(PurchasingPermissions.ReceiptValidate);
        var dimension = await Query<int>("SELECT DimensionValueId FROM inv.Warehouse WHERE Id = @warehouse", new { warehouse });
        DeniedDimensionValues.Add(dimension);
        await Is(PurchaseReceiptErrorCodes.ReceiptWarehouseInvalid);
        DeniedDimensionValues.Remove(dimension);
        await Execute("UPDATE inv.Warehouse SET IsBlocked = 1, BlockReason = N'Inventar', BlockedAt = SYSUTCDATETIME() WHERE Id = @warehouse", new { warehouse });
        await Is(PurchaseReceiptErrorCodes.ReceiptWarehouseInvalid, () => Execute("UPDATE inv.Warehouse SET IsBlocked = 0, BlockReason = NULL, BlockedAt = NULL WHERE Id = @warehouse", new { warehouse }));
        await Execute("UPDATE purch.SupplierInvoice SET WarehouseId = NULL WHERE Id = @id", new { id });
        await Is(PurchaseReceiptErrorCodes.ReceiptWarehouseInvalid, () => Execute("UPDATE purch.SupplierInvoice SET WarehouseId = @warehouse WHERE Id = @id", new { id, warehouse }));
        await Execute("UPDATE purch.SupplierInvoiceLine SET VatOperationType = 'A-IMP' WHERE InvoiceId = @id", new { id });
        await Is(InvoiceErrorCodes.WithReceiptImport, () => Execute("UPDATE purch.SupplierInvoiceLine SET VatOperationType = 'A-S21' WHERE InvoiceId = @id", new { id }));

        Assert.NotNull((await Send(new ValidateSupplierInvoice(id))).ReceiptId);
    }

    /// <summary>
    /// Lotul cu termenul rămas sub prag ar ieși din NIR (decizia implicită e refuzul), iar factura ar trece cu mai puțină marfă decât are; comisia cere proces-verbal. Amândouă
    /// se hotărăsc pe un NIR separat, deci factura e refuzată și nu se scrie nimic, și la firma fără comisie.
    /// </summary>
    [Fact]
    public async Task A_lot_with_a_short_shelf_life_and_a_receipt_committee_need_a_separate_receipt()
    {
        var (invoice, warehouse, variant) = await Draft(TrackingMode.LotAndExpiry);
        var waiting = await Imported(Today, (Line("Marfă peste prag", 10m, 8m), variant));
        var id = invoice.Header.Id;
        var request = new ValidateSupplierInvoice(id, new InvoiceReceiptInput(null, [new InvoiceReceiptLineInput(invoice.Lines[0].Id,
            [new ReceiptTrackingInput(null, 4m, "VECHI", Today.AddDays(-300), Today.AddDays(30), null, null),
             new ReceiptTrackingInput(null, 6m, "BUN", Today.AddDays(-10), Today.AddDays(300), null, null)])]));
        async Task Is(string code, Func<Task> action)
        {
            var error = await Refused(action);
            Assert.Equal((ErpErrorKind.Conflict, code), (error.Kind, error.Code));
            Assert.Contains("NIR separat", error.Message, StringComparison.Ordinal);
            Assert.Equal((0, (0m, 0m)), (await ReceiptsIn(warehouse), await Stock(warehouse, variant)));
        }

        await Setting("ReceiptMinShelfLifePct", 66);
        try
        {
            foreach (var mode in new[] { 0, 1 })
            {
                await Setting("ReceiptCommitteeMode", mode);
                await Is(PurchaseReceiptErrorCodes.ReceiptShelfLifeShort, () => Send(request));
            }

            await Setting("ReceiptMinShelfLifePct", 0);
            await Setting("ReceiptCommitteeMode", 2);
            await Setting("ReceiptCommitteeAboveRon", 79);
            await Is(PurchaseReceiptErrorCodes.ReceiptCommitteeRequired, () => Send(request));
            await Is(PurchaseReceiptErrorCodes.ReceiptCommitteeRequired, () => Registered(waiting, warehouse));
            await Setting("ReceiptCommitteeAboveRon", 80);

            // Drumul numit de refuz: ciorna anulată se întoarce în inbox, de unde se înregistrează fără gestiune.
            await Send(new CancelSupplierInvoice((await Registered(waiting, warehouse)).Header.Id));
            var separate = (await Registered(waiting, null)).Header;
            Assert.Equal(("FF-EF", null), (separate.TransactionCode, separate.WarehouseId));
            Assert.NotNull((await Send(request)).ReceiptId);
        }
        finally
        {
            await Execute("UPDATE purch.PurchaseSettings SET ReceiptMinShelfLifePct = 0, ReceiptCommitteeMode = 1, ReceiptCommitteeAboveRon = NULL WHERE CompanyId = @CompanyId",
                new { Database.CompanyId });
        }

        Assert.Equal((10m, 80m), await Stock(warehouse, variant));
    }

    [Fact]
    public async Task The_draft_keeps_its_warehouse_and_other_transactions_take_neither_a_warehouse_nor_a_receipt()
    {
        var (invoice, warehouse, _) = await Draft();
        var other = await NewWarehouse();
        static SaveSupplierInvoice Again(SupplierInvoiceDetail d, int? into) => new(d.Header.Id, null, d.Header.PartnerId, null,
            new InvoiceHeaderInput(d.Header.SupplierDocNo, d.Header.DocumentDate, null, null, 4, null, null, null, null, null, null, WarehouseId: into),
            [.. d.Lines.Select(l => new SupplierInvoiceLineInput(l.Id, l.ItemVariantId, l.UomId, l.Qty, l.UnitPrice, null, null, null, null, null, null, null))], null, d.Header.RowVersion);
        async Task<SupplierInvoiceDetail> Saved(SupplierInvoiceDetail d, int? into) => await Send(new GetSupplierInvoice((await Send(Again(d, into))).Id));

        var kept = await Saved(invoice, null);
        Assert.Equal(warehouse, kept.Header.WarehouseId);
        Assert.Equal(other, (await Saved(kept, other)).Header.WarehouseId);

        var (variant, _) = await NewStockItem();
        var plain = await Registered(await Imported(Today, (Line("Marfă", 1m, 5m), variant)), null);
        Assert.Equal("PURCH_INVALID_DATA", (await Refused(() => Send(Again(plain, warehouse)))).Code);
        foreach (var given in new InvoiceReceiptInput[] { new(Today, null), new(null, [new InvoiceReceiptLineInput(plain.Lines[0].Id, [])]), new(null, null, ConfirmNegativeMarkup: true) })
        {
            Assert.Equal("PURCH_INVALID_DATA", (await Refused(() => Send(new ValidateSupplierInvoice(plain.Header.Id, given)))).Code);
        }

        // Corpul gol al cererii ({}) nu cere nicio recepție.
        Assert.Null((await Send(new ValidateSupplierInvoice(plain.Header.Id, new InvoiceReceiptInput(null, null)))).ReceiptId);
    }

    [Fact]
    public async Task A_negative_markup_in_a_retail_warehouse_needs_the_same_confirmation_as_on_the_receipt()
    {
        var location = await Query<int>("""
            INSERT INTO core.Location (CompanyId, Code, Name, LocationType, IsActive, CreatedBy) VALUES (@CompanyId, @Code, N'Magazin test', 3, 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Database.CompanyId, Code = Unique("M") });
        var shop = (await Send(new SaveWarehouse(null, Unique("MAG-"), "Magazin", location, WarehouseKind.Store, ValuationBasis.RetailPrice, 7, null, null, null, 1, null,
            WarehousePurpose.Regular, null))).Id;
        var (invoice, _, variant) = await Draft(warehouse: shop);
        await Execute("INSERT INTO inv.RetailPrice (CompanyId, WarehouseId, ItemVariantId, Price, ValidFrom, CreatedBy) VALUES (@CompanyId, @shop, @variant, 5, '20000101', 1)",
            new { Database.CompanyId, shop, variant });

        Assert.Equal(ReceiptRetailRules.NegativeMarkup, (await Refused(() => Send(new ValidateSupplierInvoice(invoice.Header.Id)))).Code);
        Assert.NotNull((await Send(new ValidateSupplierInvoice(invoice.Header.Id, new InvoiceReceiptInput(null, null, ConfirmNegativeMarkup: true)))).ReceiptId);
    }

    [Fact]
    public async Task The_receipt_is_written_once_and_only_on_a_validated_invoice_with_receipt()
    {
        var (invoice, _, _) = await Draft();
        var (id, supplier) = (invoice.Header.Id, invoice.Header.PartnerId);
        var model = (await Send(new ValidateSupplierInvoice((await Draft()).Invoice.Header.Id))).ReceiptId!.Value;
        Task Write(long receipt) =>
            Execute("EXEC purch.usp_SupplierInvoice_SetReceipt @CompanyId = @CompanyId, @Id = @id, @ReceiptId = @receipt, @UserId = 1", new { Database.CompanyId, id, receipt });
        async Task Refuses(long receipt) => Assert.Equal(53017, (await Assert.ThrowsAsync<SqlException>(() => Write(receipt))).Number);
        Task<long> Receipt(int company, int partner, byte status) => Query<long>("""
            INSERT INTO purch.GoodsReceipt (CompanyId, Number, TransactionTypeId, PartnerId, WarehouseId, ReceiptDate, AccountingDate, CurrencyCode, ExchangeRate, SupplierDocKind, [Status], CreatedBy)
            SELECT @company, @number, TransactionTypeId, @partner, WarehouseId, ReceiptDate, AccountingDate, CurrencyCode, ExchangeRate, SupplierDocKind, @status, 1
            FROM purch.GoodsReceipt WHERE Id = @model;
            SELECT CAST(SCOPE_IDENTITY() AS bigint);
            """, new { company, partner, status, model, number = Unique("T-") });
        var good = await Receipt(Database.CompanyId, supplier, 3);

        // Factura încă în ciornă; apoi validată, dar pe o tranzacție fără recepție.
        await Refuses(good);
        await Execute("UPDATE purch.SupplierInvoice SET [Status] = 3, Number = @number, TransactionTypeId = @plain WHERE Id = @id",
            new { id, number = Unique("T-"), plain = await TransactionId("FF-EF") });
        await Refuses(good);
        await Execute("UPDATE purch.SupplierInvoice SET TransactionTypeId = @own WHERE Id = @id", new { id, own = invoice.Header.TransactionTypeId });
        // NIR-ul altui furnizor, al altei firme, în ciornă.
        await Refuses(model);
        await Refuses(await Receipt(await NewCompany(), supplier, 3));
        await Refuses(await Receipt(Database.CompanyId, supplier, 1));

        await Write(good);
        Assert.Equal(good, (await Send(new GetSupplierInvoice(id))).Header.ReceiptId);
        // O dată scris, nu se mai schimbă.
        await Refuses(good);
    }
}
