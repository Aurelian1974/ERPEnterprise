using System.Text.Json;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Infrastructure.Events;
using Erp.Inventory.Contracts;
using Erp.Inventory.Infrastructure.Events;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Analysis;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Application.Returns;
using Erp.Purchasing.Contracts;
using Erp.Purchasing.Infrastructure.Receipts;
using Erp.Purchasing.Infrastructure.Returns;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Avansurile, notele de credit și stornarea internă pe SQL Server real, cu Stocurile și Finanțele (02.04, A5.3): avansul și regularizarea (A5-A8), FS-RT din retur (A5-A9),
/// stornarea internă (A5-A12), FS-FF care închide nota de credit cerută și FS-MAN pe 609.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class CreditNoteIntegrationTests : ReceiptTestBase, IClassFixture<PurchasingDatabase>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public CreditNoteIntegrationTests(PurchasingDatabase database) : base(database) =>
        Permissions.UnionWith([PurchasingPermissions.InvoiceDecideDifferences, PurchasingPermissions.InvoiceReverse, PurchasingPermissions.ReturnEdit,
            PurchasingPermissions.ReturnValidate]);

    private static async Task<ErpException> Refused(Func<Task> action) => await Assert.ThrowsAnyAsync<ErpException>(action);

    private static InvoiceHeaderInput Header(string number, int? costCenter = null) => new(number, Today, null, null, 4, null, null, null, costCenter, null, null);

    private async Task<GoodsReceiptDetail> ReceiptFrom(PurchaseOrderDetail order, decimal qty)
    {
        var generated = await Send(new GenerateGoodsReceipt(await PalletTransaction(), [OrderPick(order.Header.Id, order.Lines[0].Id, qty)], null, null));
        var draft = await Send(new GetGoodsReceipt(generated.Single().Id));
        var h = draft.Header;
        await Send(new SaveGoodsReceipt(h.Id, null, h.PartnerId, h.DepotId, h.WarehouseId, h.ReceiptDate, null, SupplierDocKind.DeliveryNote, Unique("AV "), Today, null,
            [CountedLine(draft.Lines[0], qty)], h.RowVersion));
        await Send(new ValidateGoodsReceipt(h.Id));
        return await Send(new GetGoodsReceipt(h.Id));
    }

    private async Task<long> ValidatedInvoiceFrom(GoodsReceiptDetail receipt, decimal qty, string number)
    {
        var generated = await Send(new GenerateSupplierInvoice(await TransactionId("FF-NIR"),
            [new GenerationPick(PurchaseDocumentTypes.GoodsReceipt, receipt.Header.Id, receipt.Lines[0].Id, qty, null, null)], Header(number)));
        await Send(new ValidateSupplierInvoice(generated.Id));
        return generated.Id;
    }

    private async Task<(int Item, int Uom)> ServiceItem()
    {
        var (item, uom) = await NewStockItem();
        await Execute("UPDATE i SET IsStockable = 0, ItemType = 6 FROM core.Item AS i JOIN core.ItemVariant AS v ON v.ItemId = i.Id WHERE v.Id = @item", new { item });
        return (item, uom);
    }

    private async Task<int> CostCenter() =>
        await Query<int>("""
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, IsActive, CreatedBy) VALUES (@CompanyId, 'COST_CENTER', @Code, N'Achiziții', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Database.CompanyId, Code = Unique("CC") });

    /// <summary>Contează, ca procesatorul outbox-ului, mișcările de stoc, NIR-urile, retururile și facturile de până acum (consumatori idempotenți).</summary>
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

        foreach (var payload in await QueryList<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%.ReturFurnizorValidat' ORDER BY Id"))
        {
            var evt = JsonSerializer.Deserialize<ReturFurnizorValidat>(payload, Json)!;
            await InTransaction(sp => ActivatorUtilities.CreateInstance<PostReturnEvents>(sp).HandleAsync(evt, Ct));
        }

        foreach (var payload in await QueryList<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%.FacturaFurnizorValidata' ORDER BY Id"))
        {
            var evt = JsonSerializer.Deserialize<FacturaFurnizorValidata>(payload, Json)!;
            await InTransaction(sp => ActivatorUtilities.CreateInstance<PostEvents>(sp).HandleAsync(evt, Ct));
        }
    }

    private async Task<Dictionary<string, decimal>> Entry(string documentType, long documentId) =>
        (await QueryList<(string Code, decimal Amount)>("""
            SELECT a.Code, SUM(l.DebitRon - l.CreditRon) AS Amount
            FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId JOIN fin.GlAccount AS a ON a.Id = l.AccountId
            WHERE e.SourceDocumentType = @documentType AND e.SourceDocumentId = @documentId
            GROUP BY a.Code;
            """, new { documentType, documentId })).ToDictionary(r => r.Code, r => r.Amount);

    [Fact]
    [Trait("Criteriu", "02.04-A5-A8")]
    public async Task An_advance_invoice_is_settled_on_the_final_invoice_and_409_closes()
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (variant, uom) = await NewStockItem();
        var (advanceItem, _) = await ServiceItem();
        var order = await SentOrder(supplier, warehouse, OrderLine(variant, uom, 1000m, 10m));

        // Avansul de 30% (3.000 lei fără TVA) pe comandă: 409 = 401.
        var advance = await Send(new CreateAdvanceInvoice(order.Header.Id, advanceItem, 3000m, null, Header(Unique("AV "))));
        var advanceDraft = await Send(new GetSupplierInvoice(advance.Id));
        Assert.Equal((SupplierInvoiceKind.Advance, InvoiceLineKind.AdvanceSettlement, 3000m), (advanceDraft.Header.DocKind, advanceDraft.Lines.Single().LineKind,
            advanceDraft.Header.NetAmountRon));
        await Send(new ValidateSupplierInvoice(advance.Id));

        // Factura finală din NIR propune regularizarea avansului (cantitate −1, aceeași cotă).
        var receipt = await ReceiptFrom(order, 1000m);
        var final = await Send(new GenerateSupplierInvoice(await TransactionId("FF-NIR"),
            [new GenerationPick(PurchaseDocumentTypes.GoodsReceipt, receipt.Header.Id, receipt.Lines[0].Id, 1000m, null, null)], Header(Unique("FF "))));
        var finalDraft = await Send(new GetSupplierInvoice(final.Id));
        var settlement = finalDraft.Lines.Single(l => l.LineKind == InvoiceLineKind.AdvanceSettlement);
        Assert.Equal((-1m, -3000m, advance.Id), (settlement.Qty, settlement.NetAmountRon, settlement.AdvanceInvoiceId!.Value));
        Assert.Equal(7000m, finalDraft.Header.NetAmountRon);

        // Regularizarea peste avans e refuzată la validare (53412).
        var goods = finalDraft.Lines.Single(l => l.LineKind == InvoiceLineKind.Goods);
        await Send(new SaveSupplierInvoice(final.Id, null, supplier, null, Header(finalDraft.Header.SupplierDocNo),
        [
            new SupplierInvoiceLineInput(goods.Id, variant, null, 1000m, 10m, null, null, null, null, null, null, null),
            new SupplierInvoiceLineInput(settlement.Id, advanceItem, null, -1m, 3500m, null, null, null, null, null, null, null),
        ], null, finalDraft.Header.RowVersion));
        Assert.Equal(InvoiceErrorCodes.AdvanceExceeded, (await Refused(() => Send(new ValidateSupplierInvoice(final.Id)))).Code);

        var current = await Send(new GetSupplierInvoice(final.Id));
        await Send(new SaveSupplierInvoice(final.Id, null, supplier, null, Header(current.Header.SupplierDocNo),
        [
            new SupplierInvoiceLineInput(current.Lines.Single(l => l.LineKind == InvoiceLineKind.Goods).Id, variant, null, 1000m, 10m, null, null, null, null, null, null, null),
            new SupplierInvoiceLineInput(current.Lines.Single(l => l.LineKind == InvoiceLineKind.AdvanceSettlement).Id, advanceItem, null, -1m, 3000m, null, null, null, null,
                null, null, null),
        ], null, current.Header.RowVersion));
        await Send(new ValidateSupplierInvoice(final.Id));

        await PostAccounting();
        var advanceEntry = await Entry(FacturaFurnizorValidata.DocumentType, advance.Id);
        var finalEntry = await Entry(FacturaFurnizorValidata.DocumentType, final.Id);
        var queue = await QueryList<string>("SELECT CONCAT(EventType, ' ', SourceDocumentId, ' ', Reason, ' ', Details) FROM fin.PostingQueue");
        Assert.True(advanceEntry.ContainsKey("4091") && finalEntry.ContainsKey("4091"), string.Join(" | ", queue));
        Assert.Equal(3000m, advanceEntry["4091"]);
        Assert.Equal(0m, advanceEntry["4091"] + finalEntry["4091"]);
        // TVA-ul avansului dedus și stornat la regularizare: rămâne deductibil doar TVA-ul mărfii (2.100,00).
        Assert.Equal(2100m, advanceEntry["4426"] + finalEntry["4426"]);
        // Cheltuiala (A7 3.7) numără avansul o singură dată: 3.000 avansul + 7.000 factura finală (10.000 marfa − 3.000 regularizarea).
        Assert.Equal(10000m, Assert.Single(await Send(new GetSpendAnalysis()), r => r.Key == supplier).SpendRon);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-A9")]
    public async Task A_credit_note_from_a_return_reverses_408_and_the_vat_and_closes_408_for_the_return()
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (variant, uom) = await NewStockItem();
        var order = await SentOrder(supplier, warehouse, OrderLine(variant, uom, 240m, 1.21m));
        var receipt = await ReceiptFrom(order, 240m);
        await ValidatedInvoiceFrom(receipt, 240m, Unique("IC "));

        var returned = await Send(new GenerateSupplierReturn(await TransactionId("RT-NIR"),
            [new GenerationPick(PurchaseDocumentTypes.GoodsReceipt, receipt.Header.Id, receipt.Lines[0].Id, 240m, null, null)], Today, null, "Marfă neconformă"));
        await Send(new ValidateSupplierReturn(returned.Id));
        var returnDetail = await Send(new GetSupplierReturn(returned.Id));

        var credit = await Send(new GenerateSupplierCreditNote(await TransactionId("FS-RT"),
            [new GenerationPick(PurchaseDocumentTypes.SupplierReturn, returned.Id, returnDetail.Lines[0].Id, 240m, null, null)], Header(Unique("IC "))));
        var draft = await Send(new GetSupplierInvoice(credit.Id));
        Assert.Equal((SupplierInvoiceKind.CreditNote, -240m, -290.40m), (draft.Header.DocKind, draft.Lines.Single().Qty, draft.Header.NetAmountRon));
        var validated = await Send(new ValidateSupplierInvoice(credit.Id));
        Assert.StartsWith("FS", validated.Number, StringComparison.Ordinal);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.DocumentLink WHERE DestDocumentType = @type AND DestDocumentId = @Id AND State = 2",
            new { type = PurchaseDocumentTypes.SupplierCreditNote, credit.Id }));

        await PostAccounting();
        var entry = await Entry(FacturaFurnizorValidata.DocumentType, credit.Id);
        var vat = draft.Header.VatAmountRon;
        Assert.Equal((-290.40m, vat, -vat - -290.40m), (entry["408"], entry["4426"], entry["401"]));
        var balance408 = await Query<decimal>("""
            SELECT ISNULL(SUM(l.DebitRon - l.CreditRon), 0) FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId JOIN fin.GlAccount AS a ON a.Id = l.AccountId
            WHERE a.Code = N'408' AND ((e.SourceDocumentType IN ('Purchasing.SupplierReturn', 'Inventory.Purchasing.SupplierReturn') AND e.SourceDocumentId = @ret)
                OR (e.SourceDocumentType = @invoiceType AND e.SourceDocumentId = @credit));
            """, new { ret = returned.Id, invoiceType = FacturaFurnizorValidata.DocumentType, credit = credit.Id });
        Assert.Equal(0m, balance408);
        // Nota de credit scade cheltuiala (A7 3.7): factura de 290,40 și nota de −290,40 dau zero, deci furnizorul nu mai apare.
        Assert.DoesNotContain(await Send(new GetSpendAnalysis()), r => r.Key == supplier);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-A12")]
    public async Task An_internal_reversal_is_refused_with_payments_and_otherwise_makes_the_receipt_uninvoiced_again()
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (variant, uom) = await NewStockItem();
        var order = await SentOrder(supplier, warehouse, OrderLine(variant, uom, 50m, 20m));
        var receipt = await ReceiptFrom(order, 50m);
        var invoiceId = await ValidatedInvoiceFrom(receipt, 50m, Unique("GR "));
        Assert.DoesNotContain(await Send(new GetReceivedNotInvoiced(Today)), r => r.DocumentId == receipt.Header.Id);

        // Partida F3 cu o plată alocată parțial: stornarea e refuzată (53413).
        var evt = JsonSerializer.Deserialize<FacturaFurnizorValidata>((await Query<string>(
            "SELECT TOP (1) Payload FROM core.Outbox WHERE EventType LIKE N'%.FacturaFurnizorValidata' AND JSON_VALUE(Payload, '$.invoiceId') = @id ORDER BY Id DESC",
            new { id = invoiceId.ToString(System.Globalization.CultureInfo.InvariantCulture) }))!, Json)!;
        await InTransaction(sp => ActivatorUtilities.CreateInstance<RegisterInvoices>(sp).HandleAsync(evt, Ct));
        await Execute("UPDATE fin.OpenItem SET OpenAmount = OpenAmount - SIGN(Amount) * 100 WHERE SourceDocumentType = @type AND SourceDocumentId = @invoiceId",
            new { type = FacturaFurnizorValidata.DocumentType, invoiceId });
        Assert.Equal(InvoiceErrorCodes.ReversalHasPayments, (await Refused(() => Send(new ReverseSupplierInvoice(invoiceId, "Greșeală de înregistrare")))).Code);
        await Execute("UPDATE fin.OpenItem SET OpenAmount = OpenAmount + SIGN(Amount) * 100 WHERE SourceDocumentType = @type AND SourceDocumentId = @invoiceId",
            new { type = FacturaFurnizorValidata.DocumentType, invoiceId });

        var reversal = await Send(new ReverseSupplierInvoice(invoiceId, "Greșeală de înregistrare"));
        Assert.StartsWith("FS", reversal.Number, StringComparison.Ordinal);
        var original = await Send(new GetSupplierInvoice(invoiceId));
        var mirror = await Send(new GetSupplierInvoice(reversal.Id));
        Assert.Equal(SupplierInvoiceStatus.Reversed, original.Header.Status);
        Assert.Equal((SupplierInvoiceKind.CreditNote, true, invoiceId, SupplierInvoiceStatus.Validated), (mirror.Header.DocKind, mirror.Header.IsInternalReversal,
            mirror.Header.ReversedInvoiceId!.Value, mirror.Header.Status));
        Assert.Equal(-original.Header.TotalAmountRon, mirror.Header.TotalAmountRon);
        Assert.Contains(await Send(new GetReceivedNotInvoiced(Today)), r => r.DocumentId == receipt.Header.Id);

        // Nota stornării e oglinda notei facturii.
        await PostAccounting();
        var first = await Entry(FacturaFurnizorValidata.DocumentType, invoiceId);
        var second = await Entry(FacturaFurnizorValidata.DocumentType, reversal.Id);
        Assert.All(first, kv => Assert.Equal(-kv.Value, second[kv.Key]));

        // Factura se poate reînregistra cu același număr al furnizorului.
        var again = await ValidatedInvoiceFrom(receipt, 50m, original.Header.SupplierDocNo);
        Assert.True(again > 0);
    }

    [Fact]
    public async Task A_credit_note_from_the_invoice_closes_the_requested_credit_and_releases_the_payment()
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (variant, uom) = await NewStockItem();
        var order = await SentOrder(supplier, warehouse, OrderLine(variant, uom, 196m, 38.5m));
        var receipt = await ReceiptFrom(order, 196m);
        var generated = await Send(new GenerateSupplierInvoice(await TransactionId("FF-NIR"),
            [new GenerationPick(PurchaseDocumentTypes.GoodsReceipt, receipt.Header.Id, receipt.Lines[0].Id, 196m, null, null)], Header(Unique("FA "))));
        var draft = await Send(new GetSupplierInvoice(generated.Id));
        await Send(new SaveSupplierInvoice(draft.Header.Id, null, supplier, null, Header(draft.Header.SupplierDocNo),
            [new SupplierInvoiceLineInput(draft.Lines[0].Id, variant, null, 200m, 38.5m, null, null, null, null, null, null, null)], null, draft.Header.RowVersion));
        await Send(new ValidateSupplierInvoice(generated.Id));
        var invoice = await Send(new GetSupplierInvoice(generated.Id));
        var match = invoice.Matches!.Single();
        await Send(new DecideInvoiceDifference(generated.Id, match.Id, MatchDecision.CreditNoteRequested, "PVR"));
        Assert.Equal((byte?)3, (await Send(new GetSupplierInvoice(generated.Id))).Header.PaymentBlockReason);

        var credit = await Send(new GenerateSupplierCreditNote(await TransactionId("FS-FF"),
            [new GenerationPick(PurchaseDocumentTypes.SupplierInvoice, generated.Id, invoice.Lines[0].Id, 4m, null, null)], Header(Unique("FS "))));
        var creditDraft = await Send(new GetSupplierInvoice(credit.Id));
        Assert.Equal((-4m, -154m, generated.Id), (creditDraft.Lines.Single().Qty, creditDraft.Header.NetAmountRon, creditDraft.Header.ReversedInvoiceId!.Value));
        await Send(new ValidateSupplierInvoice(credit.Id));

        var after = await Send(new GetSupplierInvoice(generated.Id));
        Assert.Null(after.Header.PaymentBlockReason);
        Assert.Equal((byte)InvoiceMatchStatus.Decided, after.Header.MatchStatus);
        Assert.Equal(MatchDecision.CorrectedByDocument, after.Matches!.Single().Decision);
        var unblocked = await Query<string>("""
            SELECT TOP (1) Payload FROM core.Outbox WHERE EventType LIKE N'%.PlataFacturiiFurnizorBlocata' AND JSON_VALUE(Payload, '$.invoiceId') = @id ORDER BY Id DESC
            """, new { id = generated.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        Assert.False(JsonSerializer.Deserialize<PlataFacturiiFurnizorBlocata>(unblocked, Json)!.IsBlocked);
    }

    [Fact]
    public async Task A_manual_credit_note_for_a_volume_rebate_goes_to_609()
    {
        var supplier = await NewSupplier();
        var (item, uom) = await ServiceItem();
        var center = await CostCenter();
        var saved = await Send(new SaveSupplierInvoice(null, await TransactionId("FS-MAN"), supplier, "RON", Header(Unique("RB "), center),
            [new SupplierInvoiceLineInput(null, item, uom, 1m, 500m, null, null, null, null, null, null, "Rabat de volum T4")], null, null));
        var draft = await Send(new GetSupplierInvoice(saved.Id));
        Assert.Equal((SupplierInvoiceKind.CreditNote, -500m), (draft.Header.DocKind, draft.Header.NetAmountRon));
        var validated = await Send(new ValidateSupplierInvoice(saved.Id));
        Assert.StartsWith("FS", validated.Number, StringComparison.Ordinal);

        await PostAccounting();
        var entry = await Entry(FacturaFurnizorValidata.DocumentType, saved.Id);
        var vat = draft.Header.VatAmountRon;
        Assert.Equal((-500m, vat, 500m - vat), (entry["609"], entry["4426"], entry["401"]));
    }
}
