using System.Globalization;
using System.Text;
using Erp.Core.Contracts;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Catalog;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// TVA-ul facturii înregistrate din inbox (02.04 A5 4.1, 4.7; R303), până în contabilitate: linia fără NIR sau comandă, cota din XML pe orice linie, taxarea inversă, linia
/// cu minus, cota care lipsește din nomenclator și motivul scutirii.
/// </summary>
[Trait("Category", "Integration")]
[Trait("Criteriu", "02.04-A5-4.7")]
public sealed class EInvoiceVatIntegrationTests : InvoiceAccountingTestBase, IClassFixture<PurchasingDatabase>
{
    public EInvoiceVatIntegrationTests(PurchasingDatabase database) : base(database) =>
        Permissions.UnionWith([PurchasingPermissions.InboxView, PurchasingPermissions.InboxProcess, PurchasingPermissions.SupplierItemManage]);

    /// <summary>Un furnizor cu CUI și un articol al lui, găsit sigur după cod; articolul e la cota de 21%.</summary>
    private sealed record Catalog(int Supplier, string Fiscal, string Code, int Item, int Uom);

    private async Task<Catalog> NewCatalog(bool stock = false)
    {
        var supplier = await NewSupplier();
        var fiscal = Random.Shared.Next(10_000_000, 99_999_999).ToString(CultureInfo.InvariantCulture);
        await Execute("UPDATE core.Partner SET FiscalCode = @fiscal WHERE Id = @supplier", new { fiscal, supplier });
        var (item, uom) = stock ? await NewStockItem() : await ServiceItem();
        var code = Unique("EF-");
        await Send(new SaveSupplierItem(null, supplier, item, false, code, "Articolul furnizorului", null, uom, null, null, null, true, null, 1, true, null));
        return new Catalog(supplier, fiscal, code, item, uom);
    }

    private Task<InboxItemDetail> Import(Catalog c, string? reasonCode, string? reason, params (decimal Qty, decimal Price, decimal VatPct, string Category)[] lines) =>
        ImportXml(EInvoiceXml.Invoice(Unique("EF "), c.Fiscal, Today, Lines(c, lines), reasonCode, reason));

    private static List<EInvoiceXmlLine> Lines(Catalog c, params (decimal Qty, decimal Price, decimal VatPct, string Category)[] lines) =>
        [.. lines.Select(l => new EInvoiceXmlLine(c.Code, "Articolul furnizorului", l.Qty, l.Price, l.VatPct, l.Category))];

    private async Task<InboxItemDetail> ImportXml(string xml)
    {
        var imported = await Send(new ImportEInvoices("factura.xml", Convert.ToBase64String(Encoding.UTF8.GetBytes(xml))));
        return await Send(new GetInboxItem(Assert.Single(imported.Created)));
    }

    private Task<InboxItemDetail> Import(Catalog c, params (decimal Qty, decimal Price, decimal VatPct, string Category)[] lines) => Import(c, null, null, lines);

    private async Task<SupplierInvoiceDetail> Registered(InboxItemDetail item) => await Send(new GetSupplierInvoice((await Send(new RegisterInboxItem(item.Header.Id))).Id));

    /// <summary>Ciorna salvată din nou cu liniile ei neschimbate și cu tipul de TVA dat (null: netrimis), pe centrul de cost dat.</summary>
    private static SaveSupplierInvoice Again(SupplierInvoiceDetail invoice, string? type, int? costCenter) => new(invoice.Header.Id, null, invoice.Header.PartnerId, null,
        new InvoiceHeaderInput(invoice.Header.SupplierDocNo, invoice.Header.DocumentDate, invoice.Header.ReceivedDate, invoice.Header.AccountingDate, invoice.Header.EInvoiceStatus,
            invoice.Header.EInvoiceIndexNo, invoice.Header.SupplierTotalAmount, null, costCenter, invoice.Header.ProjectId, invoice.Header.Notes),
        [.. invoice.Lines.Select(l => new SupplierInvoiceLineInput(l.Id, l.ItemVariantId, l.UomId, l.Qty, l.UnitPrice, null, null, type, null, null, null, null))], null,
        invoice.Header.RowVersion);

    /// <summary>Pune centrul de cost cerut de conturile de cheltuieli, validează factura și o contează; întoarce soldurile conturilor ei.</summary>
    private async Task<Dictionary<string, decimal>> Posted(Catalog c, long invoiceId)
    {
        await Send(Again(await Send(new GetSupplierInvoice(invoiceId)), null, await CostCenter()));
        await Send(new ValidateSupplierInvoice(invoiceId));
        await Settle(c.Supplier);
        return await Balances(invoiceId);
    }

    private async Task<GoodsReceiptDetail> Receipt(Catalog c, decimal qty, decimal price) =>
        await ReceiptFrom(await SentOrder(c.Supplier, await NewWarehouse(), OrderLine(c.Item, c.Uom, qty, price)), qty);

    /// <summary>Soldul unui cont din toate notele furnizorului: NIR-ul, mișcarea lui de stoc și factura.</summary>
    private async Task<decimal> SupplierBalance(Catalog c, string account) => await Query<decimal>("""
        SELECT ISNULL(SUM(l.DebitRon - l.CreditRon), 0)
        FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId JOIN fin.GlAccount AS a ON a.Id = l.AccountId
        WHERE a.Code LIKE @account + '%'
          AND ((e.SourceDocumentType IN ('Purchasing.GoodsReceipt', 'Inventory.Purchasing.GoodsReceipt', 'Purchasing.ReceiptVat') AND e.SourceDocumentId IN (SELECT r.Id FROM purch.GoodsReceipt AS r WHERE r.PartnerId = @supplier))
            OR (e.SourceDocumentType = 'Purchasing.SupplierInvoice' AND e.SourceDocumentId IN (SELECT i.Id FROM purch.SupplierInvoice AS i WHERE i.PartnerId = @supplier)));
        """, new { account, supplier = c.Supplier });

    private Task<string> RateCode(int id) => Query<string>("SELECT Code FROM core.VatRate WHERE Id = @id", new { id });

    [Fact]
    public async Task A_rent_invoice_without_receipt_or_order_is_registered_validated_and_posted()
    {
        var c = await NewCatalog();
        var item = await Import(c, (1m, 1000m, 21m, "S"));
        Assert.Null(item.Lines.Single().SourceLineType);
        var invoice = await Registered(item);
        var line = invoice.Lines.Single();
        Assert.Equal((InvoiceLineKind.Service, "S21", "A-S21", 1000m, 210m), (line.LineKind, await RateCode(line.VatRateId), line.VatOperationType, line.NetAmount, line.VatAmount));
        Assert.Equal((1210m, 1210m), (invoice.Header.TotalAmount, invoice.Header.SupplierTotalAmount));

        var balances = await Posted(c, invoice.Header.Id);
        Assert.Equal((210m, 1000m, -1210m), (balances["4426"], balances["628"], balances["401"]));
    }

    /// <summary>Cota e cea din XML, nu a articolului (21%): cota veche scrisă după 01.08.2025, cota redusă și, la 0%, categoria.</summary>
    [Theory]
    [InlineData("S", 19, "S19", "A-S19", 119)]
    [InlineData("S", 11, "R11", "A-S11", 111)]
    [InlineData("E", 0, "E0", "A-S0", 100)]
    [InlineData("O", 0, "O0", "A-S0", 100)]
    public async Task The_rate_of_the_invoice_is_the_one_written_by_the_supplier(string category, int percent, string code, string type, int total)
    {
        var c = await NewCatalog();
        var invoice = await Registered(await Import(c, (1m, 100m, percent, category)));
        var line = invoice.Lines.Single();
        Assert.Equal((code, type, (decimal)total), (await RateCode(line.VatRateId), line.VatOperationType, invoice.Header.TotalAmount));

        var balances = await Posted(c, invoice.Header.Id);
        Assert.Equal((100m, total - 100m, (decimal)-total), (balances["628"], balances.GetValueOrDefault("4426"), balances["401"]));
    }

    [Fact]
    public async Task A_reverse_charge_line_takes_the_rate_of_the_item_and_keeps_its_type_when_the_draft_is_saved_again()
    {
        var c = await NewCatalog();
        var invoice = await Registered(await Import(c, (1m, 100m, 0m, "AE")));
        var line = invoice.Lines.Single();
        Assert.Equal(("S21", "A-AE", 21m), (await RateCode(line.VatRateId), line.VatOperationType, line.VatAmount));
        Assert.Equal((100m, 0m), (invoice.Header.TotalAmount, invoice.Header.VatAmount));

        // Fără dreptul Purch.Invoice.EditVat, ciorna salvată din nou rămâne cu taxare inversă; alt tip îl cere (53418).
        Permissions.Remove(PurchasingPermissions.InvoiceEditVat);
        await Send(Again(invoice, null, null));
        var saved = await Send(new GetSupplierInvoice(invoice.Header.Id));
        line = saved.Lines.Single();
        Assert.Equal(("A-AE", 21m, 100m), (line.VatOperationType, line.VatAmount, saved.Header.TotalAmount));
        Assert.Equal(InvoiceErrorCodes.VatTypeLocked, (await Assert.ThrowsAnyAsync<ErpException>(() => Send(Again(saved, "A-S21", null)))).Code);

        var balances = await Posted(c, invoice.Header.Id);
        Assert.Equal((21m, -21m, -100m), (balances["4426"], balances["4427"], balances["401"]));
    }

    /// <summary>
    /// Linia cu taxare inversă înlocuită în ciornă (alt articol sau altă UM: linie nouă în locul ei) își ține tipul fără dreptul Purch.Invoice.EditVat; o a doua linie nouă cu
    /// acest tip, fără alta scoasă în schimb, cere dreptul (53418).
    /// </summary>
    [Fact]
    [Trait("Criteriu", "R315")]
    public async Task A_line_put_in_place_of_a_reverse_charge_line_keeps_its_type()
    {
        var c = await NewCatalog();
        var invoice = await Registered(await Import(c, (1m, 100m, 0m, "AE")));
        Permissions.Remove(PurchasingPermissions.InvoiceEditVat);
        var (item, uom) = await ServiceItem();
        var save = Again(invoice, null, null);
        var line = new SupplierInvoiceLineInput(null, item, uom, 1m, 100m, null, null, "A-AE", null, null, null, null);

        foreach (var lines in new SupplierInvoiceLineInput[][] { [line, line], [save.Lines.Single(), line] })
        {
            Assert.Equal(InvoiceErrorCodes.VatTypeLocked, (await Assert.ThrowsAnyAsync<ErpException>(() => Send(save with { Lines = lines }))).Code);
        }

        await Send(save with { Lines = [line] });
        var saved = await Send(new GetSupplierInvoice(invoice.Header.Id));
        var replaced = saved.Lines.Single();
        Assert.Equal((item, "S21", "A-AE", 21m), (replaced.ItemVariantId, await RateCode(replaced.VatRateId), replaced.VatOperationType, replaced.VatAmount));
        Assert.Equal((100m, 0m), (saved.Header.TotalAmount, saved.Header.VatAmount));
    }

    /// <summary>Linia nouă intră numai pe ciorna din e-Factura fără nicio sursă; pe cea cu o linie din NIR, FF-EF rămâne fără linii manuale.</summary>
    [Fact]
    [Trait("Criteriu", "R315")]
    public async Task A_draft_with_a_line_from_a_receipt_still_refuses_new_lines()
    {
        var c = await NewCatalog(stock: true);
        var receipt = await Receipt(c, 3m, 100m);
        var invoice = await Registered(await Import(c, (3m, 100m, 21m, "S")));
        Assert.Equal((receipt.Lines.Single().Id, "FF-EF"), (invoice.Lines.Single().SourceLineId!.Value, invoice.Header.TransactionCode));
        var save = Again(invoice, null, null);
        var (item, uom) = await ServiceItem();

        var refused = await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(save with { Lines = [.. save.Lines, new SupplierInvoiceLineInput(null, item, uom, 1m, 1m, null, null, null, null, null, null, null)] }));
        Assert.Equal((ErpErrorKind.Validation, "PURCH_INVALID_DATA"), (refused.Kind, refused.Code));
        Assert.Contains("nu permite linii fără sursă", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>Ciorna din e-Factura modificată din ecran (R315): centrul de cost se schimbă pe linie, iar sumele, indexul SPV și starea e-Factura rămân ale documentului.</summary>
    [Fact]
    public async Task The_draft_takes_a_cost_center_and_keeps_the_amounts_and_the_spv_data_of_the_document()
    {
        var c = await NewCatalog();
        var before = await Registered(await Import(c, (3m, 33.335m, 21m, "S")));
        Assert.Equal((byte)4, before.Header.EInvoiceStatus);
        var center = await CostCenter();
        var save = Again(before, null, null);

        await Send(save with { Lines = [save.Lines.Single() with { CostCenterId = center }] });

        var after = await Send(new GetSupplierInvoice(before.Header.Id));
        Assert.Equal(center, after.Lines.Single().CostCenterId);
        Assert.Equal((before.Header.EInvoiceStatus, before.Header.EInvoiceIndexNo, before.Header.SupplierTotalAmount, before.Header.TotalAmount, before.Header.VatAmount),
            (after.Header.EInvoiceStatus, after.Header.EInvoiceIndexNo, after.Header.SupplierTotalAmount, after.Header.TotalAmount, after.Header.VatAmount));
        await Send(new ValidateSupplierInvoice(before.Header.Id));
    }

    [Fact]
    public async Task A_reverse_charge_line_of_a_receipt_closes_the_receipt_without_supplier_vat()
    {
        var c = await NewCatalog(stock: true);
        await Receipt(c, 10m, 10m);
        var item = await Import(c, (10m, 10m, 0m, "AE"));
        Assert.Equal((InboxStatus.Ready, PurchaseDocumentTypes.GoodsReceipt), (item.Header.Status, item.Lines.Single().SourceLineType));
        var invoice = await Registered(item);
        Assert.Equal(("A-AE", 100m), (invoice.Lines.Single().VatOperationType, invoice.Header.TotalAmount));
        await Posted(c, invoice.Header.Id);
        Assert.Equal((0m, 0m, 21m, -21m, -100m), (await SupplierBalance(c, "408"), await SupplierBalance(c, "4428"), await SupplierBalance(c, "4426"),
            await SupplierBalance(c, "4427"), await SupplierBalance(c, "401")));
    }

    [Fact]
    public async Task A_receipt_line_is_invoiced_at_the_rate_of_the_xml_and_the_item_rate_is_shown_as_a_warning()
    {
        var c = await NewCatalog(stock: true);
        await Receipt(c, 10m, 10m);
        var item = await Import(c, (10m, 10m, 11m, "S"));
        // Avertizare numai la articolul de stoc cu altă cotă normală: 21% la articol, 11% în XML.
        Assert.Equal((21m, true), (item.Lines.Single().ItemVatRatePct!.Value, item.Lines.Single().VatRateKnown));
        var invoice = await Registered(item);
        Assert.Equal(("R11", "A-S11", 111m), (await RateCode(invoice.Lines.Single().VatRateId), invoice.Lines.Single().VatOperationType, invoice.Header.TotalAmount));
        await Posted(c, invoice.Header.Id);
        Assert.Equal((0m, 0m, 11m, -111m), (await SupplierBalance(c, "408"), await SupplierBalance(c, "4428"), await SupplierBalance(c, "4426"), await SupplierBalance(c, "401")));

        Assert.Null((await Import(c, (1m, 10m, 21m, "S"))).Lines.Single().ItemVatRatePct);
        Assert.Null((await Import(c, (1m, 10m, 0m, "E"))).Lines.Single().ItemVatRatePct);
        Assert.Null((await Import(await NewCatalog(), (1m, 10m, 11m, "S"))).Lines.Single().ItemVatRatePct);
    }

    [Fact]
    public async Task The_warning_takes_the_rate_of_the_code_of_the_item_on_the_invoice_date()
    {
        var c = await NewCatalog(stock: true);
        // Articolul a rămas pe perioada încheiată ieri a codului; fără perioadă în vigoare, codul nu are cotă la data facturii.
        const string Assign = "UPDATE it SET DefaultVatRateId = @rate FROM core.Item AS it JOIN core.ItemVariant AS v ON v.ItemId = it.Id WHERE v.Id = @Item";
        var code = Unique("T");
        await Execute(Assign, new { rate = await NewRate(code, 13m, Today.AddYears(-1), Today.AddDays(-1)), c.Item });
        Assert.Null((await Import(c, (1m, 10m, 21m, "S"))).Lines.Single().ItemVatRatePct);

        await NewRate(code, 14m, Today, null);
        Assert.Equal(14m, (await Import(c, (1m, 10m, 21m, "S"))).Lines.Single().ItemVatRatePct);
        Assert.Null((await Import(c, (1m, 10m, 14m, "S"))).Lines.Single().ItemVatRatePct);
    }

    private Task<int> NewRate(string code, decimal percent, DateOnly from, DateOnly? to) => Query<int>("""
        INSERT INTO core.VatRate (Code, Name, [Percent], Category, ValidFrom, ValidTo, CreatedBy) VALUES (@code, @code, @percent, 'S', @from, @to, 1);
        SELECT CAST(SCOPE_IDENTITY() AS int);
        """, new { code, percent, from, to });

    /// <summary>La furnizorul din altă țară linia ia cota sursei, deci cota din XML nu se caută și nu ține elementul pe loc.</summary>
    [Fact]
    public async Task The_rate_of_a_foreign_supplier_is_not_searched_in_the_nomenclature()
    {
        var c = await NewCatalog(stock: true);
        await Receipt(c, 10m, 10m);
        await Execute("UPDATE core.Partner SET CountryCode = 'DE' WHERE Id = @Supplier", new { c.Supplier });
        var item = await Import(c, (10m, 10m, 20m, "S"));
        Assert.Equal((InboxStatus.Ready, true, null), (item.Header.Status, item.Lines.Single().VatRateKnown, item.Lines.Single().ItemVatRatePct));
        var invoice = await Registered(item);
        Assert.Equal(("S21", "A-IC-B", 100m), (await RateCode(invoice.Lines.Single().VatRateId), invoice.Lines.Single().VatOperationType, invoice.Header.TotalAmount));
    }

    [Fact]
    public async Task A_negative_line_stays_negative_and_takes_no_receipt()
    {
        var service = await NewCatalog();
        var invoice = await Registered(await Import(service, (100m, 1.5m, 21m, "S"), (-20m, 1.5m, 21m, "S")));
        Assert.Equal([(100m, 1.5m, 150m), (-20m, 1.5m, -30m)], invoice.Lines.Select(l => (l.Qty, l.UnitPrice, l.NetAmount)));
        Assert.Equal(145.20m, invoice.Header.TotalAmount);
        var balances = await Posted(service, invoice.Header.Id);
        Assert.Equal((25.20m, 120m, -145.20m), (balances["4426"], balances["628"], balances["401"]));

        // Linia cu minus a unui articol recepționat nu consumă NIR-ul: îl ia linia cu plus.
        var goods = await NewCatalog(stock: true);
        await Receipt(goods, 10m, 10m);
        var item = await Import(goods, (-1m, 10m, 21m, "S"), (10m, 10m, 21m, "S"));
        Assert.Equal([null, PurchaseDocumentTypes.GoodsReceipt], item.Lines.Select(l => l.SourceLineType));
        Assert.Equal(InboxStatus.PartiallyMatched, item.Header.Status);
        Assert.Equal([(-1m, -10m), (10m, 100m)], (await Registered(item)).Lines.OrderBy(l => l.Qty).Select(l => (l.Qty, l.NetAmount)));

        // La fel pe comanda citată, fără NIR.
        var ordered = await NewCatalog(stock: true);
        var order = await SentOrder(ordered.Supplier, await NewWarehouse(), OrderLine(ordered.Item, ordered.Uom, 10m, 10m));
        var cited = await ImportXml(EInvoiceXml.Invoice(Unique("EF "), ordered.Fiscal, Today, Lines(ordered, (-1m, 10m, 21m, "S"), (10m, 10m, 21m, "S")), order: order.Header.Number));
        Assert.Equal([null, PurchaseDocumentTypes.PurchaseOrder], cited.Lines.Select(l => l.SourceLineType));
    }

    [Fact]
    public async Task A_rate_missing_from_the_nomenclature_keeps_the_invoice_in_the_inbox_without_stopping_the_import()
    {
        var c = await NewCatalog(stock: true);
        await Receipt(c, 10m, 10m);
        await Execute("UPDATE purch.PurchaseSettings SET EInvoiceAutoDraft = 1 WHERE CompanyId = @CompanyId", new { Database.CompanyId });
        try
        {
            var item = await Import(c, (4m, 10m, 7m, "S"));
            Assert.Equal((InboxStatus.PartiallyMatched, false), (item.Header.Status, item.Lines.Single().VatRateKnown));
            Assert.Equal(PurchaseDocumentTypes.GoodsReceipt, item.Lines.Single().SourceLineType);
            var error = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new RegisterInboxItem(item.Header.Id)));
            Assert.Equal((InboxErrorCodes.VatRateUnknown, ErpErrorKind.Validation), (error.Code, error.Kind));

            // Cu o cotă din nomenclator, aceeași marfă devine singură ciornă.
            Assert.Equal(InboxStatus.Registered, (await Import(c, (4m, 10m, 21m, "S"))).Header.Status);
        }
        finally
        {
            await Execute("UPDATE purch.PurchaseSettings SET EInvoiceAutoDraft = 0 WHERE CompanyId = @CompanyId", new { Database.CompanyId });
        }
    }

    [Fact]
    public async Task The_exemption_reason_is_kept_and_shown_on_the_lines_of_its_category()
    {
        var c = await NewCatalog();
        var written = await Import(c, "VATEX-EU-135", "Scutit conform art. 292 alin. (2)", (1m, 100m, 0m, "E"), (1m, 50m, 21m, "S"));
        Assert.Equal([("VATEX-EU-135", "Scutit conform art. 292 alin. (2)"), (null, null)], written.Lines.Select(l => (l.VatExemptionReasonCode, l.VatExemptionReason)));
        // Numai codul: textul e denumirea lui din nomenclator.
        var coded = (await Import(c, "VATEX-EU-135", null, (1m, 100m, 0m, "E"))).Lines.Single();
        Assert.Equal(("VATEX-EU-135", "Scutire pentru operațiuni financiare și închirieri"), (coded.VatExemptionReasonCode, coded.VatExemptionReason));
    }

    /// <summary>Textele mai lungi decât coloana se scurtează și când au diacritice (codul e varchar pe collation UTF-8) sau caractere din două unități, nu opresc importul.</summary>
    [Fact]
    public async Task Texts_longer_than_their_columns_are_shortened_without_stopping_the_import()
    {
        var c = await NewCatalog();
        Assert.Equal(500, (await Import(c, null, new string('a', 600), (1m, 100m, 0m, "E"))).Lines.Single().VatExemptionReason!.Length);
        var smile = char.ConvertFromUtf32(0x1F600);
        var line = new EInvoiceXmlLine(c.Code, new string('a', 399) + smile + smile, 1m, 100m, 0m, "E");
        var item = await ImportXml(EInvoiceXml.Invoice(Unique("EF "), c.Fiscal, Today, [line], new string('ă', 40), string.Concat(Enumerable.Repeat(smile, 600))));
        var saved = item.Lines.Single();
        Assert.Equal((new string('Ă', 15), string.Concat(Enumerable.Repeat(smile, 250))), (saved.VatExemptionReasonCode, saved.VatExemptionReason));
        Assert.StartsWith(new string('a', 399), saved.Name, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_invoice_is_received_on_the_day_of_the_import_in_Romania()
    {
        var item = await Import(await NewCatalog(), (1m, 100m, 21m, "S"));
        // 23:00 UTC în ziua dinainte e deja azi în România.
        await Execute("UPDATE purch.EInvoiceInboxItem SET ReceivedAt = DATEADD(HOUR, -1, CAST(@Today AS datetime2(3))) WHERE Id = @Id", new { Today, item.Header.Id });
        Assert.Equal(Today, (await Registered(item)).Header.ReceivedDate);
    }

    /// <summary>Stornarea scrisă de furnizor ca factură obișnuită (380) cu cantități cu minus: scade cheltuiala, TVA-ul și datoria.</summary>
    [Fact]
    public async Task An_invoice_with_all_its_lines_negative_reduces_the_expense_the_vat_and_the_debt()
    {
        var service = await NewCatalog();
        var invoice = await Registered(await Import(service, (-20m, 1.5m, 21m, "S")));
        Assert.Equal(-36.30m, invoice.Header.TotalAmount);
        var balances = await Posted(service, invoice.Header.Id);
        Assert.Equal((-6.30m, -30m, 36.30m), (balances["4426"], balances["628"], balances["401"]));
    }
}
