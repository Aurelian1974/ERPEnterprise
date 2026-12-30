using System.Globalization;
using System.IO.Compression;
using System.Text;
using Erp.Core.Contracts;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Catalog;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;
using Erp.Purchasing.Infrastructure.Events;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>Inbox-ul e-Factura pe SQL Server real (02.04, A5.4): importul idempotent, furnizorul după CUI, potrivirea din catalog, sursa NIR, înregistrarea FF-EF (A5-A1).</summary>
[Trait("Category", "Integration")]
public sealed class EInvoiceInboxIntegrationTests : ReceiptTestBase, IClassFixture<PurchasingDatabase>
{
    public EInvoiceInboxIntegrationTests(PurchasingDatabase database) : base(database) =>
        Permissions.UnionWith([PurchasingPermissions.InboxView, PurchasingPermissions.InboxProcess, PurchasingPermissions.SupplierItemManage]);

    private static async Task<ErpException> Refused(Func<Task> action) => await Assert.ThrowsAnyAsync<ErpException>(action);

    private static string Money(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>O factură UBL CIUS-RO cu liniile date (codul furnizorului, cantitatea, prețul net), TVA-ul pe procentul dat.</summary>
    private static string Xml(string number, string fiscalCode, decimal vatPct, params (string Code, string Name, decimal Qty, decimal Price)[] lines)
    {
        var net = lines.Sum(l => decimal.Round(l.Qty * l.Price, 2, MidpointRounding.AwayFromZero));
        var vat = decimal.Round(net * vatPct / 100m, 2, MidpointRounding.AwayFromZero);
        var body = new StringBuilder();
        for (var i = 0; i < lines.Length; i++)
        {
            var l = lines[i];
            body.Append(CultureInfo.InvariantCulture, $"""
                <cac:InvoiceLine><cbc:ID>{i + 1}</cbc:ID><cbc:InvoicedQuantity unitCode="H87">{l.Qty.ToString(CultureInfo.InvariantCulture)}</cbc:InvoicedQuantity>
                <cbc:LineExtensionAmount currencyID="RON">{Money(decimal.Round(l.Qty * l.Price, 2, MidpointRounding.AwayFromZero))}</cbc:LineExtensionAmount>
                <cac:Item><cbc:Name>{l.Name}</cbc:Name><cac:SellersItemIdentification><cbc:ID>{l.Code}</cbc:ID></cac:SellersItemIdentification>
                <cac:ClassifiedTaxCategory><cbc:ID>S</cbc:ID><cbc:Percent>{vatPct.ToString(CultureInfo.InvariantCulture)}</cbc:Percent><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:ClassifiedTaxCategory></cac:Item>
                <cac:Price><cbc:PriceAmount currencyID="RON">{l.Price.ToString(CultureInfo.InvariantCulture)}</cbc:PriceAmount></cac:Price></cac:InvoiceLine>
                """);
        }

        var today = Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"
                     xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2">
              <cbc:ID>{number}</cbc:ID><cbc:IssueDate>{today}</cbc:IssueDate><cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode><cbc:DocumentCurrencyCode>RON</cbc:DocumentCurrencyCode>
              <cac:AccountingSupplierParty><cac:Party><cac:PartyTaxScheme><cbc:CompanyID>RO{fiscalCode}</cbc:CompanyID></cac:PartyTaxScheme>
                <cac:PartyLegalEntity><cbc:RegistrationName>Izvorul Carpaților SA</cbc:RegistrationName></cac:PartyLegalEntity></cac:Party></cac:AccountingSupplierParty>
              <cac:TaxTotal><cbc:TaxAmount currencyID="RON">{Money(vat)}</cbc:TaxAmount></cac:TaxTotal>
              <cac:LegalMonetaryTotal><cbc:TaxExclusiveAmount currencyID="RON">{Money(net)}</cbc:TaxExclusiveAmount>
                <cbc:TaxInclusiveAmount currencyID="RON">{Money(net + vat)}</cbc:TaxInclusiveAmount><cbc:PayableAmount currencyID="RON">{Money(net + vat)}</cbc:PayableAmount>
              </cac:LegalMonetaryTotal>
              {body}
            </Invoice>
            """;
    }

    private static ImportEInvoices Upload(string xml, string name = "factura.xml") => new(name, Convert.ToBase64String(Encoding.UTF8.GetBytes(xml)));

    private async Task<GoodsReceiptDetail> ReceiptFrom(PurchaseOrderDetail order, int line, decimal qty)
    {
        var generated = await Send(new GenerateGoodsReceipt(await PalletTransaction(), [OrderPick(order.Header.Id, order.Lines[line].Id, qty)], null, null));
        var draft = await Send(new GetGoodsReceipt(generated.Single().Id));
        var h = draft.Header;
        await Send(new SaveGoodsReceipt(h.Id, null, h.PartnerId, h.DepotId, h.WarehouseId, h.ReceiptDate, null, SupplierDocKind.DeliveryNote, Unique("AV "), Today, null,
            [CountedLine(draft.Lines[0], qty)], h.RowVersion));
        await Send(new ValidateGoodsReceipt(h.Id));
        return await Send(new GetGoodsReceipt(h.Id));
    }

    private async Task<string> FiscalCode(int supplier)
    {
        var code = Random.Shared.Next(10_000_000, 99_999_999).ToString(CultureInfo.InvariantCulture);
        await Execute("UPDATE core.Partner SET FiscalCode = @code WHERE Id = @supplier", new { code, supplier });
        return code;
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-A1")]
    public async Task An_spv_invoice_is_imported_once_matched_from_the_catalog_and_registered_from_its_receipts()
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var fiscal = await FiscalCode(supplier);
        var (apa05, uom05) = await NewStockItem();
        var (apa15, uom15) = await NewStockItem();
        var code05 = Unique("IC-0500-");
        var code15 = Unique("IC-1500-");
        await Send(new SaveSupplierItem(null, supplier, apa05, false, code05, "Apă plată 0,5 l PET", null, uom05, null, null, null, true, null, 1, true, null));
        await Send(new SaveSupplierItem(null, supplier, apa15, false, code15, "Apă plată 1,5 l", null, uom15, null, null, null, true, null, 1, true, null));
        var order = await SentOrder(supplier, warehouse, OrderLine(apa05, uom05, 1200m, 1.21m), OrderLine(apa15, uom15, 864m, 2.45m));
        var first = await ReceiptFrom(order, 0, 1200m);
        var second = await ReceiptFrom(order, 1, 864m);
        var vatPct = await Query<decimal>("SELECT vr.[Percent] FROM core.VatRate AS vr WHERE vr.Id = @Id", new { Id = first.Lines[0].VatRateId });

        var xml = Xml(Unique("IC "), fiscal, vatPct, (code05, "Apă plată 0,5 l PET", 1200m, 1.21m), (code15, "Apă plată 1,5 l", 864m, 2.45m));
        var imported = await Send(Upload(xml));
        var id = Assert.Single(imported.Created);
        // Același fișier a doua oară, chiar sub alt nume, nu creează alt element (53402).
        Assert.Equal(InboxErrorCodes.Duplicate, (await Refused(() => Send(Upload(xml, "alt-nume.xml")))).Code);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM purch.EInvoiceInboxItem WHERE CompanyId = @CompanyId AND InvoiceNo = @no",
            new { Database.CompanyId, no = (await Send(new GetInboxItem(id))).Header.InvoiceNo }));

        var item = await Send(new GetInboxItem(id));
        Assert.Equal((InboxStatus.Ready, supplier), (item.Header.Status, item.Header.PartnerId!.Value));
        Assert.All(item.Lines, l => Assert.Equal((byte)MatchConfidence.Certain, l.Confidence));
        Assert.Equal([first.Header.Id, second.Header.Id], item.Lines.Select(l => l.SourceDocumentId!.Value));
        Assert.Equal([apa05, apa15], item.Lines.Select(l => l.ItemVariantId!.Value));

        // Înregistrarea: FF-EF din cele două NIR-uri, cu indexul SPV; factura se validează fără diferențe.
        var saved = await Send(new RegisterInboxItem(id));
        var invoice = await Send(new GetSupplierInvoice(saved.Id));
        Assert.Equal(("FF-EF", (byte)4, item.Header.SpvIndexNo), (invoice.Header.TransactionCode, invoice.Header.EInvoiceStatus, invoice.Header.EInvoiceIndexNo));
        Assert.All(invoice.Lines, l => Assert.Equal(PurchaseDocumentTypes.GoodsReceipt, l.SourceDocumentType));
        Assert.Equal(item.NetAmount, invoice.Header.NetAmountRon);
        var registered = await Send(new GetInboxItem(id));
        Assert.Equal((InboxStatus.Registered, saved.Id), (registered.Header.Status, registered.Header.InvoiceId!.Value));
        var validated = await Send(new ValidateSupplierInvoice(saved.Id));
        Assert.Null(validated.PaymentBlockReason);
        Assert.Equal((byte)InvoiceMatchStatus.Matched, (await Send(new GetSupplierInvoice(saved.Id))).Header.MatchStatus);
    }

    /// <summary>
    /// Factura din e-Factura salvată din nou neschimbată rămâne pe valoarea furnizorului, deci totalul de control ține și factura se validează (R219). Exemplele: 8,333333 cutii
    /// de 12 × 120.000 lei = 999.999,96, la o firmă cu 3 zecimale (100 de bucăți) și cu 6 (99,999996); 30.000 de bucăți la 0,33333333 lei = 10.000,00, cu prețul ținut
    /// cu 6 zecimale, și la firma care rotunjește spre zero.
    /// </summary>
    [Theory]
    [InlineData(3, 12, "8.333333", "120000", "100", "999999.96")]
    [InlineData(6, 12, "8.333333", "120000", "99.999996", "999999.96")]
    [InlineData(3, 1, "30000", "0.33333333", "30000", "10000.00")]
    [InlineData(3, 1, "30000", "0.33333333", "30000", "10000.00", MidpointRounding.ToZero)]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public Task An_einvoice_saved_again_unchanged_keeps_the_value_of_the_supplier(int decimals, int factor, string qtyText, string priceText, string baseText, string netText,
        MidpointRounding? rounding = null) => WithQuantityDecimals(decimals, async () =>
    {
        static decimal D(string value) => decimal.Parse(value, CultureInfo.InvariantCulture);
        var supplier = await NewSupplier();
        var fiscal = await FiscalCode(supplier);
        var (variant, piece) = await NewStockItem();
        var uom = factor == 1 ? piece : await UnitOf(variant, piece, factor);
        var code = Unique("IC-NM-");
        await Send(new SaveSupplierItem(null, supplier, variant, false, code, "Marfă la cutie", null, uom, null, null, null, true, null, 1, true, null));
        var received = decimal.Ceiling(D(qtyText));
        var order = await SentOrder(supplier, await NewWarehouse(), OrderLine(variant, uom, received, PrecisionRounding.Stored(D(priceText))));
        var draft = await Send(new GetGoodsReceipt((await Send(new GenerateGoodsReceipt(await PalletTransaction(),
            [OrderPick(order.Header.Id, order.Lines[0].Id, received * factor)], null, null))).Single().Id));
        await SaveCounted(draft, received);
        await Send(new ValidateGoodsReceipt(draft.Header.Id));
        var vatPct = await Query<decimal>("SELECT [Percent] FROM core.VatRate WHERE Id = @Id", new { Id = draft.Lines[0].VatRateId });

        var imported = await Send(Upload(Xml(Unique("IC "), fiscal, vatPct, (code, "Marfă la cutie", D(qtyText), D(priceText)))));
        var id = (await Send(new RegisterInboxItem(Assert.Single(imported.Created)))).Id;
        async Task<(decimal Qty, decimal QtyBase, decimal Net, string? Source)> Saved()
        {
            var l = (await Send(new GetSupplierInvoice(id))).Lines.Single();
            return (l.Qty, l.QtyBase, l.NetAmount, l.SourceDocumentType);
        }

        var expected = (D(qtyText), D(baseText), D(netText), PurchaseDocumentTypes.GoodsReceipt);
        Assert.Equal(expected, await Saved());

        var invoice = await Send(new GetSupplierInvoice(id));
        var h = invoice.Header;
        Assert.NotNull(h.SupplierTotalAmount);
        var line = invoice.Lines.Single();
        await Send(new SaveSupplierInvoice(id, null, h.PartnerId, null,
            new InvoiceHeaderInput(h.SupplierDocNo, h.DocumentDate, h.ReceivedDate, h.AccountingDate, h.EInvoiceStatus, h.EInvoiceIndexNo, h.SupplierTotalAmount, null,
                h.CostCenterId, h.ProjectId, h.Notes),
            [new SupplierInvoiceLineInput(line.Id, line.ItemVariantId, line.UomId, line.Qty, line.UnitPrice, null, null, null, null, null, null, null)], null, h.RowVersion));
        Assert.Equal(expected, await Saved());
        await Send(new ValidateSupplierInvoice(id));
        Assert.Equal(h.SupplierTotalAmount, (await Send(new GetSupplierInvoice(id))).Header.TotalAmount);
    }, rounding);

    /// <summary>NIR-ul facturat întreg nu se mai propune; linia eliberată de nota „se refacturează” (A5 4.11, R210) se propune din nou, cu cantitatea ei.</summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_receipt_released_by_a_reinvoicing_credit_note_is_proposed_again()
    {
        var supplier = await NewSupplier();
        var fiscal = await FiscalCode(supplier);
        var (variant, uom) = await NewStockItem();
        var code = Unique("IC-RF-");
        await Send(new SaveSupplierItem(null, supplier, variant, false, code, "Apă plată 2 l", null, uom, null, null, null, true, null, 1, true, null));
        var receipt = await ReceiptFrom(await SentOrder(supplier, await NewWarehouse(), OrderLine(variant, uom, 10m, 10m)), 0, 10m);
        var vatPct = await Query<decimal>("SELECT [Percent] FROM core.VatRate WHERE Id = @Id", new { Id = receipt.Lines[0].VatRateId });
        InvoiceHeaderInput Header() => new(Unique("RF "), Today, null, null, 4, null, null, null, null, null, null);
        async Task<InboxLineDto> Received()
        {
            var imported = await Send(Upload(Xml(Unique("IC "), fiscal, vatPct, (code, "Apă plată 2 l", 4m, 10m))));
            return (await Send(new GetInboxItem(Assert.Single(imported.Created)))).Lines.Single();
        }

        var generated = await Send(new GenerateSupplierInvoice(await TransactionId("FF-NIR"),
            [.. new[] { 6m, 4m }.Select(q => new GenerationPick(PurchaseDocumentTypes.GoodsReceipt, receipt.Header.Id, receipt.Lines[0].Id, q, null, null))], Header()));
        await Send(new ValidateSupplierInvoice(generated.Id));
        var before = await Received();
        Assert.Equal((variant, null), (before.ItemVariantId!.Value, before.SourceDocumentId));

        var credited = (await Send(new GetSupplierInvoice(generated.Id))).Lines.Single(l => l.Qty == 4m);
        var note = await Send(new GenerateSupplierCreditNote(await TransactionId("FS-FF"),
            [new GenerationPick(PurchaseDocumentTypes.SupplierInvoice, generated.Id, credited.Id, 4m, null, null)], Header() with { CreditReason = CreditNoteReason.ToBeReinvoiced }));
        Assert.Null((await Received()).SourceDocumentId);
        await Send(new ValidateSupplierInvoice(note.Id));

        var after = await Received();
        Assert.Equal((PurchaseDocumentTypes.GoodsReceipt, receipt.Header.Id, receipt.Lines[0].Id), (after.SourceLineType, after.SourceDocumentId!.Value, after.SourceLineId!.Value));
    }

    /// <summary>
    /// NIR-ul făcut din factură (R218) nu se propune la altă e-Factura cât factura lui e valabilă, ci lasă loc NIR-ului nefacturat; după stornarea internă a facturii se
    /// propune din nou.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_receipt_made_from_an_invoice_is_proposed_only_after_the_invoice_releases_it()
    {
        Permissions.UnionWith([PurchasingPermissions.InvoiceReverse, PurchasingPermissions.ReceiptReverse]);
        var supplier = await NewSupplier();
        var fiscal = await FiscalCode(supplier);
        var warehouse = await NewWarehouse();
        var (variant, uom) = await NewStockItem();
        var code = Unique("IC-FI-");
        await Send(new SaveSupplierItem(null, supplier, variant, false, code, "Apă plată 5 l", null, uom, null, null, null, true, null, 1, true, null));
        var open = await ReceiptFrom(await SentOrder(supplier, warehouse, OrderLine(variant, uom, 10m, 10m)), 0, 10m);
        var vatPct = await Query<decimal>("SELECT [Percent] FROM core.VatRate WHERE Id = @Id", new { Id = open.Lines[0].VatRateId });

        var order = await SentOrder(supplier, warehouse, OrderLine(variant, uom, 10m, 10m));
        var invoice = await Send(new GenerateSupplierInvoice(await TransactionId("FF-CF"), [OrderPick(order.Header.Id, order.Lines[0].Id, 10m)],
            new InvoiceHeaderInput(Unique("FI "), Today, null, null, 4, null, null, null, null, null, null)));
        await Send(new ValidateSupplierInvoice(invoice.Id));
        var invoiceLine = (await Send(new GetSupplierInvoice(invoice.Id))).Lines.Single().Id;
        var generated = (await Send(new GenerateGoodsReceipt(await TransactionId("NIR-FF"),
            [new GenerationPick(PurchaseDocumentTypes.SupplierInvoice, invoice.Id, invoiceLine, 10m, null, null)], null, warehouse))).Single().Id;
        var h = (await Send(new GetGoodsReceipt(generated))).Header;
        await Send(new SaveGoodsReceipt(h.Id, null, h.PartnerId, h.DepotId, h.WarehouseId, h.ReceiptDate, null, SupplierDocKind.DeliveryNote, Unique("AV "), Today, null,
            [CountedLine((await Send(new GetGoodsReceipt(generated))).Lines[0], 10m)], h.RowVersion));
        await Send(new ValidateGoodsReceipt(generated));

        async Task<long?> Proposed()
        {
            var imported = await Send(Upload(Xml(Unique("IC "), fiscal, vatPct, (code, "Apă plată 5 l", 10m, 10m))));
            return (await Send(new GetInboxItem(Assert.Single(imported.Created)))).Lines.Single().SourceDocumentId;
        }

        // Cel mai nou NIR e cel făcut din factură, dar e facturat: se propune celălalt; după stornarea lui, niciunul (nici NIR-ul de stornare).
        Assert.Equal(open.Header.Id, await Proposed());
        await Send(new ReverseGoodsReceipt(open.Header.Id, null, null, "Recepție greșită"));
        Assert.Null(await Proposed());

        await Send(new ReverseSupplierInvoice(invoice.Id, "Factură greșită"));
        Assert.Equal(generated, await Proposed());
    }

    [Fact]
    [Trait("Criteriu", "02.14-I3-A2")]
    public async Task An_invoice_downloaded_from_spv_enters_the_inbox_like_a_manual_upload_and_only_once()
    {
        var supplier = await NewSupplier();
        var fiscal = await FiscalCode(supplier);
        var anafId = Random.Shared.NextInt64(3_000_000_000, 3_999_999_999);
        var zip = Zip(($"{anafId - 1000}.xml", Xml(Unique("SPV "), fiscal, 21m, ("S-1", "Servicii", 1m, 100m))), ($"semnatura_{anafId - 1000}.xml", "<Signature/>"));
        var attachment = 0;
        await InTransaction(async sp =>
        {
            using var content = new MemoryStream(zip);
            attachment = await sp.GetRequiredService<IAttachmentStore>().SaveAsync("Intg.AnafMessage", anafId, $"{anafId}.zip", "application/zip", content, Ct);
        });
        var evt = new Erp.Integrations.Contracts.FacturaDescarcataSPV(anafId, anafId - 1000, fiscal, attachment, DateTime.UtcNow) { CompanyId = Database.CompanyId };

        // Predarea si o redelivrare a evenimentului: un singur element, cu indexul SPV = id-ul mesajului, potrivit ca la incarcarea manuala.
        await InTransaction(sp => ActivatorUtilities.CreateInstance<ImportSpvInvoice>(sp).HandleAsync(evt, Ct));
        await InTransaction(sp => ActivatorUtilities.CreateInstance<ImportSpvInvoice>(sp).HandleAsync(evt, Ct));
        var items = (await Send(new ListInboxItems())).Where(i => i.SpvIndexNo == anafId.ToString(CultureInfo.InvariantCulture)).ToList();
        var item = Assert.Single(items);
        Assert.Equal((InboxStatus.PartiallyMatched, supplier), (item.Status, item.PartnerId!.Value));

        // Aceeasi arhiva incarcata manual din SPV (numele ei e id-ul mesajului) e dublura.
        Assert.Equal(InboxErrorCodes.Duplicate, (await Refused(() => Send(new ImportEInvoices($"{anafId}.zip", Convert.ToBase64String(zip))))).Code);
    }

    private static byte[] Zip(params (string Name, string Content)[] files)
    {
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in files)
            {
                using var writer = new StreamWriter(archive.CreateEntry(name).Open(), new UTF8Encoding(false));
                writer.Write(content);
            }
        }

        return buffer.ToArray();
    }

    [Fact]
    public async Task An_unknown_supplier_stays_new_a_line_can_be_matched_by_hand_and_an_item_is_ignored_with_a_reason()
    {
        var supplier = await NewSupplier();
        var (item, _) = await NewStockItem();
        var unknown = await Send(Upload(Xml(Unique("TL "), "19999999", 21m, ("X-1", "Transport Cluj", 1m, 500m))));
        var stranger = await Send(new GetInboxItem(unknown.Created[0]));
        Assert.Equal((InboxStatus.New, (int?)null), (stranger.Header.Status, stranger.Header.PartnerId));
        Assert.Equal(InboxErrorCodes.PartnerUnknown, (await Refused(() => Send(new RegisterInboxItem(stranger.Header.Id)))).Code);

        var fiscal = await FiscalCode(supplier);
        var known = await Send(Upload(Xml(Unique("OL "), fiscal, 21m, ("NECUNOSCUT", "Hârtie A4", 10m, 25m))));
        var detail = await Send(new GetInboxItem(known.Created[0]));
        Assert.Equal(InboxStatus.PartiallyMatched, detail.Header.Status);
        Assert.Null(detail.Lines.Single().ItemVariantId);
        Assert.Equal(InboxErrorCodes.LineUnmatched, (await Refused(() => Send(new RegisterInboxItem(detail.Header.Id)))).Code);

        var matched = await Send(new MatchInboxLine(detail.Header.Id, detail.Lines.Single().Id, item, null));
        Assert.Equal((item, (byte)MatchConfidence.Certain), (matched.Lines.Single().ItemVariantId!.Value, matched.Lines.Single().Confidence));

        Assert.Equal(CoreErrorCodes.Validation, (await Refused(() => Send(new IgnoreInboxItem(stranger.Header.Id, " ")))).Code);
        await Send(new IgnoreInboxItem(stranger.Header.Id, "Factură de test"));
        Assert.Equal(InboxStatus.Ignored, (await Send(new GetInboxItem(stranger.Header.Id))).Header.Status);
        Assert.DoesNotContain(await Send(new ListInboxItems()), r => r.Id == stranger.Header.Id);
        Assert.Contains(await Send(new ListInboxItems(InboxStatus.Ignored)), r => r.Id == stranger.Header.Id);
    }
}
