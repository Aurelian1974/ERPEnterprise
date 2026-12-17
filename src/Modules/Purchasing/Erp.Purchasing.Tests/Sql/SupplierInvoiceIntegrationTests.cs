using System.Text.Json;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Infrastructure.Events;
using Erp.Inventory.Contracts;
using Erp.Inventory.Infrastructure.Events;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;
using Erp.Purchasing.Infrastructure.Receipts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Factura de furnizor pe SQL Server real, cu Stocurile și Finanțele (02.04, A5.1): factura din NIR închide 408 și mută TVA-ul NIR-ului pe deductibil (A5-A2), dublurile
/// după numărul normalizat (A5-A5), tipurile de TVA: taxarea inversă, TVA la încasare, furnizorul inactiv (A5-A7).
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class SupplierInvoiceIntegrationTests(PurchasingDatabase database) : ReceiptTestBase(database), IClassFixture<PurchasingDatabase>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static async Task<ErpException> Refused(Func<Task> action) => await Assert.ThrowsAnyAsync<ErpException>(action);

    private static InvoiceHeaderInput Header(string number, decimal? total = null) =>
        new(number, Today, null, null, 4, null, total, null, null, null, null);

    private async Task<GoodsReceiptDetail> ValidatedReceipt(int supplier, int warehouse, int variant, int uom, decimal qty, decimal price)
    {
        var order = await SentOrder(supplier, warehouse, OrderLine(variant, uom, qty, price));
        var generated = await Send(new GenerateGoodsReceipt(await PalletTransaction(), [OrderPick(order.Header.Id, order.Lines[0].Id, qty)], null, null));
        var draft = await Send(new GetGoodsReceipt(generated.Single().Id));
        var h = draft.Header;
        await Send(new SaveGoodsReceipt(h.Id, null, h.PartnerId, h.DepotId, h.WarehouseId, h.ReceiptDate, null, SupplierDocKind.DeliveryNote, Unique("AV "), Today, null,
            [CountedLine(draft.Lines[0], qty)], h.RowVersion));
        await Send(new ValidateGoodsReceipt(h.Id));
        return await Send(new GetGoodsReceipt(h.Id));
    }

    /// <summary>Contează, ca procesatorul outbox-ului, mișcările, NIR-urile și facturile de până acum (consumatori idempotenți).</summary>
    private async Task PostAccounting()
    {
        foreach (var payload in await QueryList<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%.MiscareStocValidata' ORDER BY Id"))
        {
            var evt = JsonSerializer.Deserialize<MiscareStocValidata>(payload, Json)!;
            await InTransaction(sp => ActivatorUtilities.CreateInstance<PostStockEvents>(sp).HandleAsync(evt, Ct));
        }

        foreach (var payload in await QueryList<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%.ReceptieNIRValidata' ORDER BY Id"))
        {
            var evt = JsonSerializer.Deserialize<ReceptieNIRValidata>(payload, Json)!;
            await InTransaction(sp => ActivatorUtilities.CreateInstance<PostReceiptEvents>(sp).HandleAsync(evt, Ct));
        }

        foreach (var payload in await QueryList<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%.FacturaFurnizorValidata' ORDER BY Id"))
        {
            var evt = JsonSerializer.Deserialize<FacturaFurnizorValidata>(payload, Json)!;
            await InTransaction(sp => ActivatorUtilities.CreateInstance<PostEvents>(sp).HandleAsync(evt, Ct));
        }
    }

    /// <summary>Sumele notei unui document pe cont și parte (debit pozitiv, credit negativ).</summary>
    private async Task<Dictionary<string, decimal>> Entry(string documentType, long documentId) =>
        (await QueryList<(string Code, decimal Amount)>("""
            SELECT a.Code, SUM(l.DebitRon - l.CreditRon) AS Amount
            FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId JOIN fin.GlAccount AS a ON a.Id = l.AccountId
            WHERE e.SourceDocumentType = @documentType AND e.SourceDocumentId = @documentId
            GROUP BY a.Code;
            """, new { documentType, documentId })).ToDictionary(r => r.Code, r => r.Amount);

    [Fact]
    [Trait("Criteriu", "02.04-A5-A2")]
    public async Task An_invoice_from_a_receipt_closes_408_and_moves_the_receipt_vat_to_deductible()
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (variant, uom) = await NewStockItem();
        var receipt = await ValidatedReceipt(supplier, warehouse, variant, uom, 100m, 10m);
        var line = receipt.Lines.Single();

        var generated = await Send(new GenerateSupplierInvoice(await TransactionId("FF-NIR"),
            [new GenerationPick(PurchaseDocumentTypes.GoodsReceipt, receipt.Header.Id, line.Id, 100m, null, null)], Header("FA 1001")));
        var draft = await Send(new GetSupplierInvoice(generated.Id));
        var invoiceLine = draft.Lines.Single();
        Assert.Equal((InvoiceLineKind.Goods, 1000m, line.VatAmountRon, line.VatAmountRon), (invoiceLine.LineKind, invoiceLine.NetAmountRon, invoiceLine.VatAmountRon,
            invoiceLine.ReceiptVatAmountRon));
        var total = 1000m + line.VatAmountRon;
        Assert.Equal(total, draft.Header.TotalAmountRon);

        // Totalul de control diferit e refuzat la validare (53405).
        await Send(new SaveSupplierInvoice(draft.Header.Id, null, supplier, null, Header("FA 1001", total + 1m),
            [new SupplierInvoiceLineInput(invoiceLine.Id, variant, null, 100m, 10m, null, null, null, null, null, null, null)], null, draft.Header.RowVersion));
        Assert.Equal("PURCH_INVOICE_TOTAL_MISMATCH", (await Refused(() => Send(new ValidateSupplierInvoice(generated.Id)))).Code);
        var current = await Send(new GetSupplierInvoice(generated.Id));
        await Send(new SaveSupplierInvoice(current.Header.Id, null, supplier, null, Header("FA 1001", total),
            [new SupplierInvoiceLineInput(current.Lines.Single().Id, variant, null, 100m, 10m, null, null, null, null, null, null, null)], null, current.Header.RowVersion));

        var validated = await Send(new ValidateSupplierInvoice(generated.Id));
        Assert.StartsWith("FF", validated.Number, StringComparison.Ordinal);
        Assert.Empty(validated.Warnings);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.DocumentLink WHERE DestDocumentType = 'Purchasing.SupplierInvoice' AND DestDocumentId = @Id AND State = 2",
            new { generated.Id }));
        Assert.DoesNotContain(await Send(new GetReceivedNotInvoiced(Today)), r => r.DocumentId == receipt.Header.Id);

        // Nota (A5 4.10): 408 = 401 valoarea și TVA-ul NIR-ului, 4426 = 4428 TVA-ul NIR-ului; 408 se închide pentru NIR.
        await PostAccounting();
        var entry = await Entry(FacturaFurnizorValidata.DocumentType, generated.Id);
        Assert.Equal(total, entry["408"]);
        Assert.Equal(-total, entry["401"]);
        Assert.Equal(line.VatAmountRon, entry["4426"]);
        Assert.Equal(-line.VatAmountRon, entry["4428"]);
        // Mișcarea de stoc a NIR-ului se contează cu tipul sursă al Stocurilor („Inventory.” + documentul), NIR-ul și factura cu tipurile lor.
        var balance408 = await Query<decimal>("""
            SELECT ISNULL(SUM(l.DebitRon - l.CreditRon), 0) FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId JOIN fin.GlAccount AS a ON a.Id = l.AccountId
            WHERE a.Code = N'408' AND ((e.SourceDocumentType IN ('Purchasing.GoodsReceipt', 'Inventory.Purchasing.GoodsReceipt') AND e.SourceDocumentId = @receipt)
                OR (e.SourceDocumentType = @invoiceType AND e.SourceDocumentId = @invoice));
            """, new { receipt = receipt.Header.Id, invoiceType = FacturaFurnizorValidata.DocumentType, invoice = generated.Id });
        Assert.Equal(0m, balance408);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-A2")]
    [Trait("Criteriu", "02.02-C3-3.4")]
    public async Task An_invoice_with_vat_on_collection_moves_the_receipt_vat_to_the_supplier_on_4428()
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        await Execute("UPDATE core.Partner SET VatOnCollection = 1 WHERE Id = @supplier", new { supplier });
        var (variant, uom) = await NewStockItem();
        var receipt = await ValidatedReceipt(supplier, warehouse, variant, uom, 100m, 10m);
        var line = receipt.Lines.Single();
        var generated = await Send(new GenerateSupplierInvoice(await TransactionId("FF-NIR"),
            [new GenerationPick(PurchaseDocumentTypes.GoodsReceipt, receipt.Header.Id, line.Id, 100m, null, null)], Header("FA TVI 1")));
        Assert.True((await Send(new GetSupplierInvoice(generated.Id))).Header.IsVatOnCollection);
        await Send(new ValidateSupplierInvoice(generated.Id));
        await PostAccounting();

        // TVA-ul NIR-ului iese de pe 4428 fără partener și rămâne pe 4428 al furnizorului, până la plată.
        Assert.Equal([(null, -line.VatAmountRon), (supplier, line.VatAmountRon)], await QueryList<(int?, decimal)>("""
            SELECT l.PartnerId, SUM(l.DebitRon - l.CreditRon)
            FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId JOIN fin.GlAccount AS a ON a.Id = l.AccountId
            WHERE e.SourceDocumentType = @type AND e.SourceDocumentId = @id AND a.Code = N'4428'
            GROUP BY l.PartnerId ORDER BY l.PartnerId;
            """, new { type = FacturaFurnizorValidata.DocumentType, id = generated.Id }));
        Assert.False((await Entry(FacturaFurnizorValidata.DocumentType, generated.Id)).ContainsKey("4426"));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-A5")]
    public async Task The_supplier_number_is_unique_per_supplier_and_year_after_normalisation()
    {
        var supplier = await NewSupplier();
        var other = await NewSupplier();
        var (service, uom) = await NewStockItem();
        SaveSupplierInvoice Manual(int partner, string number) => new(null, null, partner, "RON", Header(number),
            [new SupplierInvoiceLineInput(null, service, uom, 1m, 100m, null, null, null, null, null, null, null)], null, null);

        await Send(Manual(supplier, "fa-9921"));
        Assert.Equal("PURCH_INVOICE_DUPLICATE", (await Refused(() => Send(Manual(supplier, "FA 9921")))).Code);
        var elsewhere = await Send(Manual(other, "FA 9921"));
        Assert.True(elsewhere.Id > 0);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A1-3.6")]
    public async Task Validating_an_invoice_records_the_last_price_in_the_supplier_catalog_and_an_older_invoice_does_not_overwrite_it()
    {
        var (item, uom) = await NewStockItem();
        await Execute("UPDATE i SET IsStockable = 0, ItemType = 6 FROM core.Item AS i JOIN core.ItemVariant AS v ON v.ItemId = i.Id WHERE v.Id = @item", new { item });
        var costCenter = await Query<int>("""
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, IsActive, CreatedBy) VALUES (@CompanyId, 'COST_CENTER', @Code, N'Administrativ', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Database.CompanyId, Code = Unique("CC") });
        var supplier = await NewSupplier();
        await Execute("""
            INSERT INTO purch.SupplierItem (CompanyId, PartnerId, ItemVariantId, SupplierCode, PurchaseUomId, CreatedBy) VALUES (NULL, @supplier, @item, N'S-1', @uom, 1);
            """, new { supplier, item, uom });
        async Task Validated(string number, DateOnly date, decimal price, decimal discount)
        {
            var saved = await Send(new SaveSupplierInvoice(null, null, supplier, "RON", Header(number) with { DocumentDate = date, CostCenterId = costCenter },
                [new SupplierInvoiceLineInput(null, item, uom, 2m, price, discount, null, null, null, null, null, null)], null, null));
            await Send(new ValidateSupplierInvoice(saved.Id));
        }

        await Validated(Unique("LP "), Today.AddDays(-1), 50m, 10m);
        var last = await Query<(decimal Price, string Currency, DateTime Date)>(
            "SELECT LastPrice, LastPriceCurrency, LastPurchaseDate FROM purch.SupplierItem WHERE PartnerId = @supplier AND ItemVariantId = @item", new { supplier, item });
        Assert.Equal((45m, "RON", Today.AddDays(-1).ToDateTime(TimeOnly.MinValue)), last);

        // O factura mai veche, validata dupa, nu inlocuieste pretul mai nou.
        await Validated(Unique("LP "), Today.AddDays(-5), 70m, 0m);
        Assert.Equal(45m, await Query<decimal>("SELECT LastPrice FROM purch.SupplierItem WHERE PartnerId = @supplier AND ItemVariantId = @item", new { supplier, item }));

        // Formularul comenzii vede ultimul pret inainte de salvare (sursa 3), fara reducere (pretul e deja net).
        var proposed = Assert.Single(await Send(new Erp.Purchasing.Application.Orders.ProposeOrderPrices(supplier, Today, "RON", [new Erp.Purchasing.Application.Orders.OrderPriceRequestLine(item, uom, 3m)])));
        Assert.Equal((45m, (byte)3, 0m), (proposed!.UnitPrice, proposed.Source, proposed.DiscountPct));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-A7")]
    public async Task Vat_types_reverse_charge_vat_on_collection_and_inactive_supplier_reach_the_right_accounts()
    {
        var (item, uom) = await NewStockItem();
        await Execute("UPDATE i SET IsStockable = 0, ItemType = 6 FROM core.Item AS i JOIN core.ItemVariant AS v ON v.ItemId = i.Id WHERE v.Id = @item", new { item });
        // Cheltuiala (628) cere centrul de cost: liniile de serviciu îl primesc din antet.
        var costCenter = await Query<int>("""
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, IsActive, CreatedBy) VALUES (@CompanyId, 'COST_CENTER', @Code, N'Administrativ', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Database.CompanyId, Code = Unique("CC") });
        InvoiceHeaderInput WithCc(string number) => Header(number) with { CostCenterId = costCenter };

        // Taxarea inversă internă (A-AE): TVA-ul nu se datorează furnizorului, se autolichidează 4426 = 4427.
        var supplier = await NewSupplier();
        var reverse = await Send(new SaveSupplierInvoice(null, null, supplier, "RON", WithCc(Unique("AE ")),
            [new SupplierInvoiceLineInput(null, item, uom, 1m, 1000m, null, null, "A-AE", null, null, null, null)], null, null));
        var reverseDraft = await Send(new GetSupplierInvoice(reverse.Id));
        Assert.True(reverseDraft.Header.IsReverseCharge);
        Assert.Equal(1000m, reverseDraft.Header.TotalAmountRon);
        await Send(new ValidateSupplierInvoice(reverse.Id));

        // Furnizorul cu TVA la încasare: TVA-ul stă pe 4428 până la plată.
        var collection = await NewSupplier();
        await Execute("UPDATE core.Partner SET VatOnCollection = 1 WHERE Id = @collection", new { collection });
        var onCollection = await Send(new SaveSupplierInvoice(null, null, collection, "RON", WithCc(Unique("TI ")),
            [new SupplierInvoiceLineInput(null, item, uom, 1m, 1000m, null, null, null, null, null, null, null)], null, null));
        Assert.True((await Send(new GetSupplierInvoice(onCollection.Id))).Header.IsVatOnCollection);
        await Send(new ValidateSupplierInvoice(onCollection.Id));

        // Furnizorul inactiv ANAF: tipul propus A-NOD, TVA nedeductibil (pe cheltuială); alt tip fără drept e refuzat (53418).
        var inactive = await NewSupplier();
        await Execute("UPDATE core.Partner SET AnafInactive = 1 WHERE Id = @inactive", new { inactive });
        var noDeduct = await Send(new SaveSupplierInvoice(null, null, inactive, "RON", WithCc(Unique("IN ")),
            [new SupplierInvoiceLineInput(null, item, uom, 1m, 1000m, null, null, null, null, null, null, null)], null, null));
        var nod = (await Send(new GetSupplierInvoice(noDeduct.Id))).Lines.Single();
        Assert.Equal(("A-NOD", 0m), (nod.VatOperationType, nod.DeductiblePct));
        Permissions.Remove(PurchasingPermissions.InvoiceEditVat);
        Assert.Equal(InvoiceErrorCodes.VatTypeLocked, (await Refused(() => Send(new SaveSupplierInvoice(null, null, inactive, "RON", WithCc(Unique("IN ")),
            [new SupplierInvoiceLineInput(null, item, uom, 1m, 1000m, null, null, "A-S21", null, null, null, null)], null, null)))).Code);
        Permissions.Add(PurchasingPermissions.InvoiceEditVat);
        await Send(new ValidateSupplierInvoice(noDeduct.Id));

        await PostAccounting();
        var queue = await QueryList<string>("SELECT CONCAT(EventType, ' ', SourceDocumentId, ' ', Reason, ' ', Details) FROM fin.PostingQueue");
        var ae = await Entry(FacturaFurnizorValidata.DocumentType, reverse.Id);
        Assert.True(ae.ContainsKey("401"), string.Join(" | ", queue) + " || " + string.Join(",", ae.Select(kv => kv.Key + "=" + kv.Value)));
        var vat = reverseDraft.Lines.Single().VatAmountRon;
        Assert.Equal((-1000m, vat, -vat), (ae["401"], ae["4426"], ae["4427"]));
        var tli = await Entry(FacturaFurnizorValidata.DocumentType, onCollection.Id);
        Assert.True(tli.ContainsKey("4428") && !tli.ContainsKey("4426"));
        var nodEntry = await Entry(FacturaFurnizorValidata.DocumentType, noDeduct.Id);
        Assert.False(nodEntry.ContainsKey("4426"));
        Assert.Equal(-nodEntry["401"], nodEntry.Where(kv => kv.Key != "401").Sum(kv => kv.Value));
    }
}
