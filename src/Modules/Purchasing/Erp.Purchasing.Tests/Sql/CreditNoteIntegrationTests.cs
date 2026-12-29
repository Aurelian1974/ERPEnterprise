using System.Text.Json;
using Erp.Core.Contracts;
using Erp.Finance.Application.Settlement;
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
[Trait("Category", "Integration")]
public sealed partial class CreditNoteIntegrationTests : ReceiptTestBase, IClassFixture<PurchasingDatabase>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public CreditNoteIntegrationTests(PurchasingDatabase database) : base(database) =>
        Permissions.UnionWith([PurchasingPermissions.InvoiceDecideDifferences, PurchasingPermissions.InvoiceReverse, PurchasingPermissions.ReturnEdit,
            PurchasingPermissions.ReturnValidate, PurchasingPermissions.ReceiptReverse]);

    private static async Task<ErpException> Refused(Func<Task> action) => await Assert.ThrowsAnyAsync<ErpException>(action);

    private static InvoiceHeaderInput Header(string number, int? costCenter = null) => new(number, Today, null, null, 4, null, null, null, costCenter, null, null);

    private async Task<GoodsReceiptDetail> ReceiptFrom(PurchaseOrderDetail order, decimal qty)
    {
        var generated = await Send(new GenerateGoodsReceipt(await PalletTransaction(), [OrderPick(order.Header.Id, order.Lines[0].Id, qty)], null, null));
        return await ValidatedReceipt(generated.Single().Id, qty);
    }

    /// <summary>Ciorna de NIR cu o linie, numărată la cantitatea dată, cu avizul furnizorului, apoi validată.</summary>
    private async Task<GoodsReceiptDetail> ValidatedReceipt(long receiptId, decimal qty)
    {
        var draft = await Send(new GetGoodsReceipt(receiptId));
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

        // Nota stornării e oglinda notei facturii: numai stornarea internă pleacă spre contare ca stornare la sursă (R210).
        var reversalBlock = (await InvoiceEvent(reversal.Id)).Accounting!;
        Assert.Equal((true, invoiceId), (reversalBlock.IsReversal, reversalBlock.ReversedDocumentId));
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
        Assert.Null(match.Decision);
        await Send(new DecideInvoiceDifference(generated.Id, match.Id, MatchDecision.CreditNoteRequested, "PVR"));
        Assert.Equal((byte?)3, (await Send(new GetSupplierInvoice(generated.Id))).Header.PaymentBlockReason);

        var credit = await Send(new GenerateSupplierCreditNote(await TransactionId("FS-FF"),
            [new GenerationPick(PurchaseDocumentTypes.SupplierInvoice, generated.Id, invoice.Lines[0].Id, 4m, null, null)],
            Header(Unique("FS ")) with { CreditReason = CreditNoteReason.OverInvoiced }));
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

    // ----- R210: nota de credit din factură (FS-FF) se contează din componentele ei -----

    private static int paymentSequence = 880_000;

    private static InvoiceHeaderInput HeaderOn(string number, DateOnly date, int? costCenter) => new(number, date, null, null, 4, null, null, null, costCenter, null, null);

    private async Task<FacturaFurnizorValidata> InvoiceEvent(long invoiceId) =>
        JsonSerializer.Deserialize<FacturaFurnizorValidata>(await Query<string>(
            "SELECT TOP (1) Payload FROM core.Outbox WHERE EventType LIKE N'%.FacturaFurnizorValidata' AND JSON_VALUE(Payload, '$.invoiceId') = @id ORDER BY Id DESC",
            new { id = invoiceId.ToString(System.Globalization.CultureInfo.InvariantCulture) }), Json)!;

    /// <summary>O factură de servicii validată (FF-MAN) a unui furnizor nou: qty × price, cota implicită de 21%, pe un centru de cost.</summary>
    private async Task<(int Supplier, long InvoiceId, long LineId, int Center)> ServiceInvoice(decimal qty, decimal price, bool vatOnCollection = false,
        string currency = "RON", DateOnly? date = null, int? ofSupplier = null)
    {
        var supplier = ofSupplier ?? await NewSupplier();
        if (vatOnCollection)
        {
            await Execute("UPDATE core.Partner SET VatOnCollection = 1 WHERE Id = @supplier", new { supplier });
        }

        var (item, uom) = await ServiceItem();
        var center = await CostCenter();
        var saved = await Send(new SaveSupplierInvoice(null, await TransactionId("FF-MAN"), supplier, currency, HeaderOn(Unique("SV "), date ?? Today, center),
            [new SupplierInvoiceLineInput(null, item, uom, qty, price, null, null, null, null, null, null, null)], null, null));
        await Send(new ValidateSupplierInvoice(saved.Id));
        return (supplier, saved.Id, (await Send(new GetSupplierInvoice(saved.Id))).Lines.Single().Id, center);
    }

    /// <summary>Ciorna notei de credit FS-FF pentru qty bucăți din linia facturii.</summary>
    private async Task<long> CreditDraft(long invoiceId, long lineId, decimal qty, int center, DateOnly? date = null) =>
        (await Send(new GenerateSupplierCreditNote(await TransactionId("FS-FF"),
            [new GenerationPick(PurchaseDocumentTypes.SupplierInvoice, invoiceId, lineId, qty, null, null)], HeaderOn(Unique("NC "), date ?? Today, center)))).Id;

    private async Task<long> Credit(long invoiceId, long lineId, decimal qty, int center)
    {
        var id = await CreditDraft(invoiceId, lineId, qty, center);
        await Send(new ValidateSupplierInvoice(id));
        return id;
    }

    /// <summary>
    /// Ce face Worker-ul cu evenimentele furnizorului: partida fiecărei facturi (o singură dată), contarea și TVA-ul devenit exigibil la plată.
    /// </summary>
    private async Task Settle(int supplier)
    {
        foreach (var payload in await QueryList<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%.FacturaFurnizorValidata' ORDER BY Id"))
        {
            var evt = JsonSerializer.Deserialize<FacturaFurnizorValidata>(payload, Json)!;
            if (evt.PartnerId == supplier && await Query<int>("SELECT COUNT(*) FROM fin.OpenItem WHERE SourceDocumentType = @type AND SourceDocumentId = @id",
                    new { type = FacturaFurnizorValidata.DocumentType, id = evt.InvoiceId }) == 0)
            {
                await InTransaction(sp => ActivatorUtilities.CreateInstance<RegisterInvoices>(sp).HandleAsync(evt, Ct));
            }
        }

        await PostAccounting();
        foreach (var payload in await QueryList<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%.TvaLaIncasareExigibil' ORDER BY Id"))
        {
            var evt = JsonSerializer.Deserialize<TvaLaIncasareExigibil>(payload, Json)!;
            if (evt.PartnerId == supplier)
            {
                await InTransaction(sp => ActivatorUtilities.CreateInstance<PostEvents>(sp).HandleAsync(evt, Ct));
            }
        }

        Assert.Empty(await QueryList<string>("""
            SELECT CONCAT(q.EventType, ' ', q.SourceDocumentId, ' ', q.Details) FROM fin.PostingQueue AS q
            WHERE q.Status = 1 AND q.EventType = 'FacturaFurnizorValidata' AND q.SourceDocumentId IN (SELECT i.Id FROM purch.SupplierInvoice AS i WHERE i.PartnerId = @supplier)
            """, new { supplier }));
    }

    private async Task Pay(int supplier, long invoiceId, decimal amount)
    {
        var item = await Query<long>("SELECT Id FROM fin.OpenItem WHERE SourceDocumentType = @type AND SourceDocumentId = @invoiceId",
            new { type = FacturaFurnizorValidata.DocumentType, invoiceId });
        var number = Interlocked.Increment(ref paymentSequence);
        await InTransaction(sp => sp.GetRequiredService<ISettlementService>().RegisterPaymentAsync(new PaymentSettlementRequest(Database.CompanyId, supplier,
            PartnerRole.Supplier, "Finance.CashDocument", number, "", $"OP-{number}", Today, "RON", 1m, amount, amount, false, [new SettlementTarget(item, null)], false), Ct));
    }

    /// <summary>Soldurile pe conturi (debit minus credit) ale tuturor notelor documentelor date, cu tot cu notele TVA-ului devenit exigibil.</summary>
    private async Task<Dictionary<string, decimal>> Balances(params long[] documents) =>
        (await QueryList<(string Code, decimal Amount)>("""
            SELECT a.Code, SUM(l.DebitRon - l.CreditRon) AS Amount
            FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId JOIN fin.GlAccount AS a ON a.Id = l.AccountId
            WHERE e.SourceDocumentType = @type AND e.SourceDocumentId IN @documents
            GROUP BY a.Code;
            """, new { type = FacturaFurnizorValidata.DocumentType, documents })).ToDictionary(r => r.Code, r => r.Amount);

    /// <summary>Restul partidei facturii (negativ = de plătit furnizorului).</summary>
    private Task<decimal> Open(long invoiceId) =>
        Query<decimal>("SELECT OpenAmount FROM fin.OpenItem WHERE SourceDocumentType = @type AND SourceDocumentId = @invoiceId",
            new { type = FacturaFurnizorValidata.DocumentType, invoiceId });

    /// <summary>Stările notelor contabile ale documentului (2 = validată, 3 = stornată), în ordinea scrierii.</summary>
    private Task<IReadOnlyList<byte>> EntryStatuses(long documentId) =>
        QueryList<byte>("SELECT Status FROM fin.JournalEntry WHERE SourceDocumentType = @type AND SourceDocumentId = @documentId ORDER BY Id",
            new { type = FacturaFurnizorValidata.DocumentType, documentId });

    /// <summary>Rândurile din jurnalul de TVA ale documentelor (baza, TVA-ul), în ordinea scrierii.</summary>
    private Task<IReadOnlyList<(decimal Base, decimal Vat)>> VatJournal(params long[] documents) =>
        QueryList<(decimal, decimal)>("SELECT BaseRon, VatRon FROM fin.VatEntry WHERE SourceDocumentType = @type AND SourceDocumentId IN @documents ORDER BY Id",
            new { type = FacturaFurnizorValidata.DocumentType, documents });

    /// <summary>Rândul „achiziție în țară, cota 21%” din D300 (fin.usp_VatRegister_Summary): baza, TVA-ul și TVA-ul deductibil ale firmei.</summary>
    private async Task<(decimal Base, decimal Vat, decimal Deductible)> D300()
    {
        // Rândul e al firmei: ce au lăsat necontat testele dinainte din aceeași clasă se contează aici, ca diferența să fie numai a testului.
        await PostAccounting();
        var rows = await QueryList<(byte Direction, string Code, string Name, decimal Base, decimal Vat, decimal Deductible)>(
            "EXEC fin.usp_VatRegister_Summary @CompanyId = @CompanyId, @From = @From, @To = @To",
            new { Database.CompanyId, From = Today.AddDays(-40).ToDateTime(TimeOnly.MinValue), To = Today.AddDays(40).ToDateTime(TimeOnly.MinValue) });
        var row = rows.SingleOrDefault(r => r.Direction == 2 && r.Code == "A-S21");
        return (row.Base, row.Vat, row.Deductible);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_partial_credit_note_from_a_service_invoice_posts_its_own_amounts_and_leaves_the_invoice_entry_validated()
    {
        var before = await D300();
        var (supplier, invoiceId, lineId, center) = await ServiceInvoice(10m, 10m);
        var creditId = await Credit(invoiceId, lineId, 4m, center);

        // Blocul contabil al notei: componentele ei, fără stornare la sursă; factura corectată rămâne pe eveniment, pentru partidă.
        var evt = await InvoiceEvent(creditId);
        Assert.Equal((false, null, true, invoiceId), (evt.Accounting!.IsReversal, evt.Accounting.ReversedDocumentId, evt.IsReversal, evt.ReversedInvoiceId));
        await Settle(supplier);

        var credit = await Entry(FacturaFurnizorValidata.DocumentType, creditId);
        Assert.Equal((48.40m, -40m, -8.40m, 3), (credit["401"], credit["628"], credit["4426"], credit.Count));
        Assert.Equal([(byte)2], await EntryStatuses(invoiceId));
        // Contabilitatea și decontările spun același lucru: 401 al facturii și al notei = restul partidei facturii.
        var balances = await Balances(invoiceId, creditId);
        Assert.Equal((-72.60m, 60m, 12.60m), (balances["401"], balances["628"], balances["4426"]));
        Assert.Equal((-72.60m, 0m), (await Open(invoiceId), await Open(creditId)));
        Assert.Equal([(100m, 21m), (-40m, -8.40m)], await VatJournal(invoiceId, creditId));
        var after = await D300();
        Assert.Equal((60m, 12.60m, 12.60m), (after.Base - before.Base, after.Vat - before.Vat, after.Deductible - before.Deductible));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task Three_credit_notes_that_cover_a_service_invoice_leave_nothing_in_the_accounts_the_open_item_or_the_vat_journal()
    {
        // 10 × 0,35 = 3,50 + TVA 0,74 (0,735 rotunjit): notele de 3, 3 și 4 bucăți dau TVA 0,22 + 0,22 + 0,29 = 0,73; restul de un ban vine din rotunjirea
        // pe document și se ia pe ultima notă prin TVA-ul de pe documentul furnizorului (în toleranță), ca la orice factură.
        var before = await D300();
        var (supplier, invoiceId, lineId, center) = await ServiceInvoice(10m, 0.35m);
        var invoice = await Send(new GetSupplierInvoice(invoiceId));
        Assert.Equal((3.50m, 0.74m), (invoice.Header.NetAmountRon, invoice.Header.VatAmountRon));
        var first = await Credit(invoiceId, lineId, 3m, center);
        var second = await Credit(invoiceId, lineId, 3m, center);
        var lastId = await CreditDraft(invoiceId, lineId, 4m, center);
        var last = await Send(new GetSupplierInvoice(lastId));
        Assert.Equal(-0.29m, last.Header.VatAmountRon);
        var line = last.Lines.Single();
        await Send(new SaveSupplierInvoice(lastId, null, supplier, null, HeaderOn(last.Header.SupplierDocNo, Today, center),
            [new SupplierInvoiceLineInput(line.Id, line.ItemVariantId, null, 4m, 0.35m, null, null, null, null, null, null, null)],
            [new InvoiceVatInput(line.VatRateId, null, -0.30m)], last.Header.RowVersion));
        await Send(new ValidateSupplierInvoice(lastId));
        await Settle(supplier);

        var balances = await Balances(invoiceId, first, second, lastId);
        Assert.All(balances, kv => Assert.Equal(0m, kv.Value));
        Assert.Equal(["401", "4426", "628"], balances.Keys.Order(StringComparer.Ordinal));
        Assert.Equal((0m, 0m, 0m, 0m), (await Open(invoiceId), await Open(first), await Open(second), await Open(lastId)));
        var journal = await VatJournal(invoiceId, first, second, lastId);
        Assert.Equal((4, 0m, 0m), (journal.Count, journal.Sum(r => r.Base), journal.Sum(r => r.Vat)));
        Assert.Equal(before, await D300());
        Assert.Equal([(byte)2], await EntryStatuses(invoiceId));
        // Peste cantitatea facturii nu se mai poate credita.
        await Refused(() => CreditDraft(invoiceId, lineId, 1m, center));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_credit_note_for_the_whole_service_invoice_posts_the_same_amounts_as_the_mirror_of_the_invoice_entry()
    {
        var (supplier, invoiceId, lineId, center) = await ServiceInvoice(10m, 10m);
        var creditId = await Credit(invoiceId, lineId, 10m, center);
        Assert.False((await InvoiceEvent(creditId)).Accounting!.IsReversal);
        await Settle(supplier);

        var invoice = await Entry(FacturaFurnizorValidata.DocumentType, invoiceId);
        var credit = await Entry(FacturaFurnizorValidata.DocumentType, creditId);
        Assert.Equal((-121m, 100m, 21m), (invoice["401"], invoice["628"], invoice["4426"]));
        Assert.Equal(invoice.Count, credit.Count);
        Assert.All(invoice, kv => Assert.Equal(-kv.Value, credit[kv.Key]));
        // Nota notei de credit e o notă obișnuită, nu stornarea notei facturii, care rămâne validată.
        Assert.Equal([(byte)2], await EntryStatuses(invoiceId));
        Assert.Equal([(byte)2], await EntryStatuses(creditId));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fin.JournalEntry WHERE SourceDocumentType = @type AND SourceDocumentId = @creditId AND ReversalOfId IS NOT NULL",
            new { type = FacturaFurnizorValidata.DocumentType, creditId }));
        Assert.Equal((0m, 0m), (await Open(invoiceId), await Open(creditId)));
        Assert.Equal([(100m, 21m), (-100m, -21m)], await VatJournal(invoiceId, creditId));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_credit_note_in_foreign_currency_takes_the_exchange_rate_of_the_invoice_it_corrects()
    {
        var invoiceDay = Today.AddDays(-1);
        // Cursul unei zile e cel publicat de BNR în ziua dinainte.
        await TestExchangeRate.SetAsync(Database.ConnectionString, "EUR", invoiceDay.AddDays(-1), 5.0000m);
        await TestExchangeRate.SetAsync(Database.ConnectionString, "EUR", invoiceDay, 5.1000m);
        var (supplier, invoiceId, lineId, center) = await ServiceInvoice(10m, 10m, currency: "EUR", date: invoiceDay);
        var invoice = await Send(new GetSupplierInvoice(invoiceId));
        Assert.Equal((5.0000m, 500m, 105m), (invoice.Header.ExchangeRate, invoice.Header.NetAmountRon, invoice.Header.VatAmountRon));

        // Nota are data de azi (curs 5,10), dar valorile ei în lei sunt la cursul facturii (5,00), și după re-salvarea ciornei.
        var creditId = await CreditDraft(invoiceId, lineId, 10m, center);
        var draft = await Send(new GetSupplierInvoice(creditId));
        Assert.Equal((Today, 5.0000m, invoiceDay, -500m, -105m), (draft.Header.DocumentDate, draft.Header.ExchangeRate, draft.Header.ExchangeRateDate!.Value,
            draft.Header.NetAmountRon, draft.Header.VatAmountRon));
        // O ciornă generată înaintea regulii are cursul zilei ei: re-salvarea o aduce la cursul facturii.
        await Execute("UPDATE purch.SupplierInvoice SET ExchangeRate = 5.1, ExchangeRateDate = @Today WHERE Id = @creditId", new { Today = Today.ToDateTime(TimeOnly.MinValue), creditId });
        draft = await Send(new GetSupplierInvoice(creditId));
        Assert.Equal(5.1000m, draft.Header.ExchangeRate);
        var line = draft.Lines.Single();
        await Send(new SaveSupplierInvoice(creditId, null, supplier, null, HeaderOn(draft.Header.SupplierDocNo, Today, center),
            [new SupplierInvoiceLineInput(line.Id, line.ItemVariantId, null, 10m, 10m, null, null, null, null, null, null, null)], null, draft.Header.RowVersion));
        var saved = await Send(new GetSupplierInvoice(creditId));
        Assert.Equal((5.0000m, invoiceDay, -500m, -105m), (saved.Header.ExchangeRate, saved.Header.ExchangeRateDate!.Value, saved.Header.NetAmountRon, saved.Header.VatAmountRon));
        await Send(new ValidateSupplierInvoice(creditId));
        await Settle(supplier);

        var balances = await Balances(invoiceId, creditId);
        Assert.All(balances, kv => Assert.Equal(0m, kv.Value));
        Assert.Equal((0m, 0m), (await Open(invoiceId), await Open(creditId)));

        // O notă are un singur curs: liniile din facturi la cursuri diferite sunt refuzate.
        var other = await ServiceInvoice(10m, 10m, currency: "EUR", date: Today, ofSupplier: supplier);
        var second = await ServiceInvoice(10m, 10m, currency: "EUR", date: invoiceDay, ofSupplier: supplier);
        var fromInvoice = await TransactionId("FS-FF");
        Assert.Equal(InvoiceErrorCodes.CurrencyMismatch, (await Refused(() => Send(new GenerateSupplierCreditNote(fromInvoice,
        [
            new GenerationPick(PurchaseDocumentTypes.SupplierInvoice, second.InvoiceId, second.LineId, 1m, null, null),
            new GenerationPick(PurchaseDocumentTypes.SupplierInvoice, other.InvoiceId, other.LineId, 1m, null, null),
        ], HeaderOn(Unique("NC "), Today, center))))).Code);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task With_vat_on_collection_a_partial_credit_note_on_an_unpaid_service_invoice_takes_its_vat_off_4428()
    {
        var (supplier, invoiceId, lineId, center) = await ServiceInvoice(10m, 10m, vatOnCollection: true);
        Assert.True((await Send(new GetSupplierInvoice(invoiceId))).Header.IsVatOnCollection);
        var creditId = await Credit(invoiceId, lineId, 4m, center);
        await Settle(supplier);

        var credit = await Entry(FacturaFurnizorValidata.DocumentType, creditId);
        Assert.Equal((48.40m, -40m, -8.40m, 3), (credit["401"], credit["628"], credit["4428"], credit.Count));
        var balances = await Balances(invoiceId, creditId);
        Assert.Equal((-72.60m, 60m, 12.60m, false), (balances["401"], balances["628"], balances["4428"], balances.ContainsKey("4426")));
        Assert.Equal((-72.60m, 0m), (await Open(invoiceId), await Open(creditId)));
        Assert.Equal([(byte)2], await EntryStatuses(invoiceId));
        // Nimic plătit, deci nimic exigibil.
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fin.VatCashEntry AS c JOIN fin.OpenItem AS o ON o.Id = c.OpenItemId WHERE o.PartnerId = @supplier", new { supplier }));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task With_vat_on_collection_a_partial_credit_note_on_a_fully_paid_service_invoice_reduces_the_deducted_vat_and_keeps_the_earlier_entries()
    {
        var (supplier, invoiceId, lineId, center) = await ServiceInvoice(10m, 10m, vatOnCollection: true);
        await Settle(supplier);
        await Pay(supplier, invoiceId, 121m);
        await Settle(supplier);
        var paid = await Balances(invoiceId);
        Assert.Equal((21m, 0m), (paid["4426"], paid["4428"]));

        var creditId = await Credit(invoiceId, lineId, 4m, center);
        await Settle(supplier);

        // Nota facturii și nota TVA-ului devenit exigibil la plată rămân validate; nota de credit scade TVA-ul dedus cu 8,40.
        Assert.Equal([(byte)2, (byte)2], await EntryStatuses(invoiceId));
        var balances = await Balances(invoiceId, creditId);
        Assert.Equal((-72.60m, 60m, 12.60m, 0m), (balances["401"], balances["628"], balances["4426"], balances["4428"]));
        Assert.Equal([(100m, 21m), (-40m, -8.40m)], await QueryList<(decimal, decimal)>("""
            SELECT c.BaseAmountRon, c.VatAmountRon FROM fin.VatCashEntry AS c JOIN fin.OpenItem AS o ON o.Id = c.OpenItemId WHERE o.PartnerId = @supplier ORDER BY c.Id
            """, new { supplier }));
    }

    [Theory]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_credit_note_from_an_invoice_line_split_on_cost_centers_takes_the_expense_off_the_same_cost_centers(bool byPercent)
    {
        var supplier = await NewSupplier();
        var (item, uom) = await ServiceItem();
        var (first, second) = (await CostCenter(), await CostCenter());
        IReadOnlyList<InvoiceSplitInput> parts = byPercent
            ? [new InvoiceSplitInput(first, null, 60m, null), new InvoiceSplitInput(second, null, 40m, null)]
            : [new InvoiceSplitInput(first, null, null, 60m), new InvoiceSplitInput(second, null, null, 40m)];
        var saved = await Send(new SaveSupplierInvoice(null, await TransactionId("FF-MAN"), supplier, "RON", HeaderOn(Unique("SV "), Today, first),
            [new SupplierInvoiceLineInput(null, item, uom, 10m, 10m, null, null, null, null, null, null, null, parts)], null, null));
        await Send(new ValidateSupplierInvoice(saved.Id));
        var lineId = (await Send(new GetSupplierInvoice(saved.Id))).Lines.Single().Id;

        // Nota pentru 5 din 10 bucăți: −30 pe primul centru și −20 pe al doilea, ca factura.
        var creditId = await Credit(saved.Id, lineId, 5m, first);
        await Settle(supplier);
        Task<IReadOnlyList<(int Center, decimal Amount)>> Expense(params long[] documents) => QueryList<(int, decimal)>("""
            SELECT l.CostCenterId, SUM(l.DebitRon - l.CreditRon)
            FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId JOIN fin.GlAccount AS a ON a.Id = l.AccountId
            WHERE e.SourceDocumentType = @type AND e.SourceDocumentId IN @documents AND a.Code = N'628'
            GROUP BY l.CostCenterId ORDER BY l.CostCenterId
            """, new { type = FacturaFurnizorValidata.DocumentType, documents });
        Assert.Equal([(first, -30m), (second, -20m)], await Expense(creditId));

        // Nota pe restul închide cheltuiala pe fiecare centru.
        var restId = await Credit(saved.Id, lineId, 5m, first);
        await Settle(supplier);
        Assert.Equal([(first, 0m), (second, 0m)], await Expense(saved.Id, creditId, restId));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_credit_note_refuses_the_fixed_asset_lines_of_an_invoice_and_takes_its_other_lines()
    {
        var supplier = await NewSupplier();
        var (item, uom) = await ServiceItem();
        var center = await CostCenter();
        var saved = await Send(new SaveSupplierInvoice(null, await TransactionId("FF-MAN"), supplier, "RON", HeaderOn(Unique("SV "), Today, center),
            [
                new SupplierInvoiceLineInput(null, item, uom, 10m, 10m, null, null, null, null, null, null, null),
                new SupplierInvoiceLineInput(null, item, uom, 1m, 1000m, null, null, null, null, null, null, null, NonStockAssetKind: 1),
            ], null, null));
        await Send(new ValidateSupplierInvoice(saved.Id));
        var lines = (await Send(new GetSupplierInvoice(saved.Id))).Lines;
        var (service, asset) = (lines.Single(l => l.NonStockAssetKind == 0).Id, lines.Single(l => l.NonStockAssetKind == 1).Id);
        var transaction = await TransactionId("FS-FF");
        GenerationPick Pick(long lineId, decimal qty) => new(PurchaseDocumentTypes.SupplierInvoice, saved.Id, lineId, qty, null, null);

        // Linia de imobilizare e refuzată singură și alături de cealaltă; nu rămâne nicio ciornă.
        foreach (var picks in new GenerationPick[][] { [Pick(asset, 1m)], [Pick(service, 4m), Pick(asset, 1m)] })
        {
            var refused = await Refused(() => Send(new GenerateSupplierCreditNote(transaction, picks, HeaderOn(Unique("NC "), Today, center))));
            Assert.Equal(InvoiceErrorCodes.CreditAssetLine, refused.Code);
            Assert.Equal("Nota de credit pe linii de imobilizare nu e încă disponibilă.", refused.Message);
        }

        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM purch.SupplierInvoice WHERE PartnerId = @supplier AND DocKind = 3", new { supplier }));

        // Linia obișnuită a aceleiași facturi se creditează.
        var creditId = await Credit(saved.Id, service, 4m, center);
        Assert.Equal(SupplierInvoiceStatus.Validated, (await Send(new GetSupplierInvoice(creditId))).Header.Status);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_draft_credit_note_on_a_fixed_asset_line_is_refused_at_validation()
    {
        var (_, invoiceId, lineId, center) = await ServiceInvoice(1m, 1000m);
        var creditId = await CreditDraft(invoiceId, lineId, 1m, center);

        // Ciorna de dinaintea regulii: linia creditată e una de imobilizare.
        await Execute("UPDATE purch.SupplierInvoiceLine SET NonStockAssetKind = 1 WHERE Id = @lineId", new { lineId });
        var refused = await Refused(() => Send(new ValidateSupplierInvoice(creditId)));
        Assert.Equal(InvoiceErrorCodes.CreditAssetLine, refused.Code);
        Assert.Equal(SupplierInvoiceStatus.Draft, (await Send(new GetSupplierInvoice(creditId))).Header.Status);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_draft_credit_note_split_by_amounts_follows_the_invoice_split_when_its_quantity_changes_and_keeps_a_split_sent_with_the_request()
    {
        var supplier = await NewSupplier();
        var (item, uom) = await ServiceItem();
        var (first, second) = (await CostCenter(), await CostCenter());
        var saved = await Send(new SaveSupplierInvoice(null, await TransactionId("FF-MAN"), supplier, "RON", HeaderOn(Unique("SV "), Today, first),
            [new SupplierInvoiceLineInput(null, item, uom, 10m, 10m, null, null, null, null, null, null, null,
                [new InvoiceSplitInput(first, null, null, 60m), new InvoiceSplitInput(second, null, null, 40m)])], null, null));
        await Send(new ValidateSupplierInvoice(saved.Id));
        var creditId = await CreditDraft(saved.Id, (await Send(new GetSupplierInvoice(saved.Id))).Lines.Single().Id, 5m, first);

        async Task<IReadOnlyList<(int Center, decimal? Amount)>> Parts() =>
            [.. ((await Send(new GetSupplierInvoice(creditId))).Splits ?? []).Select(x => (x.CostCenterId!.Value, x.Amount)).OrderBy(x => x.Item1)];
        async Task Resave(decimal qty, IReadOnlyList<InvoiceSplitInput>? parts)
        {
            var draft = await Send(new GetSupplierInvoice(creditId));
            var line = draft.Lines.Single();
            await Send(new SaveSupplierInvoice(creditId, null, supplier, null, HeaderOn(draft.Header.SupplierDocNo, Today, first),
                [new SupplierInvoiceLineInput(line.Id, line.ItemVariantId, null, qty, 10m, null, null, null, null, null, null, null, parts)], null, draft.Header.RowVersion));
        }

        Assert.Equal([(first, -30m), (second, -20m)], await Parts());

        // Cantitatea schimbată, fără repartizare în cerere: părțile urmează repartizarea facturii, în proporția valorii noi.
        await Resave(3m, null);
        Assert.Equal([(first, -18m), (second, -12m)], await Parts());
        await Resave(5m, null);
        Assert.Equal([(first, -30m), (second, -20m)], await Parts());

        // Repartizarea trimisă în cerere rămâne cum e trimisă, și la re-salvarea fără ea cu aceeași valoare.
        await Resave(5m, [new InvoiceSplitInput(first, null, null, -25m), new InvoiceSplitInput(second, null, null, -25m)]);
        Assert.Equal([(first, -25m), (second, -25m)], await Parts());
        await Resave(5m, null);
        Assert.Equal([(first, -25m), (second, -25m)], await Parts());

        // Repartizarea trimisă care nu dă valoarea liniei e refuzată.
        Assert.Equal(InvoiceErrorCodes.SplitInvalid, (await Refused(() => Resave(5m, [new InvoiceSplitInput(first, null, null, -25m), new InvoiceSplitInput(second, null, null, -20m)]))).Code);
    }
}
