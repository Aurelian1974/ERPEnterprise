using System.Text.Json;
using Erp.Core.Contracts;
using Erp.Finance.Application.Settlement;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Infrastructure.Events;
using Erp.Inventory.Contracts;
using Erp.Inventory.Infrastructure.Events;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;
using Erp.Purchasing.Infrastructure.Receipts;
using Erp.Purchasing.Infrastructure.Returns;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Testele facturii de furnizor urmărite până în contabilitate (02.04 A5, 02.02 C2 și C4): recepția, serviciul și centrul de cost din care se face factura, ce face
/// Worker-ul cu evenimentele ei (partida, nota, TVA-ul devenit exigibil), plata și soldurile conturilor.
/// </summary>
public abstract class InvoiceAccountingTestBase(PurchasingDatabase database) : ReceiptTestBase(database)
{
    protected static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static int paymentSequence = 880_000;

    protected static InvoiceHeaderInput HeaderOn(string number, DateOnly date, int? costCenter) => new(number, date, null, null, 4, null, null, null, costCenter, null, null);

    protected async Task<GoodsReceiptDetail> ReceiptFrom(PurchaseOrderDetail order, decimal qty)
    {
        var generated = await Send(new GenerateGoodsReceipt(await PalletTransaction(), [OrderPick(order.Header.Id, order.Lines[0].Id, qty)], null, null));
        return await ValidatedReceipt(generated.Single().Id, qty);
    }

    /// <summary>Ciorna de NIR cu o linie, numărată la cantitatea dată, cu avizul furnizorului, apoi validată.</summary>
    protected async Task<GoodsReceiptDetail> ValidatedReceipt(long receiptId, decimal qty)
    {
        var draft = await Send(new GetGoodsReceipt(receiptId));
        var h = draft.Header;
        await Send(new SaveGoodsReceipt(h.Id, null, h.PartnerId, h.DepotId, h.WarehouseId, h.ReceiptDate, null, SupplierDocKind.DeliveryNote, Unique("AV "), Today, null,
            [CountedLine(draft.Lines[0], qty, "Primit în plus")], h.RowVersion));
        await Send(new ValidateGoodsReceipt(h.Id));
        return await Send(new GetGoodsReceipt(h.Id));
    }

    /// <summary>Unificarea furnizorilor: cel unit devine inactiv, iar consumatorul Achizițiilor îi mută numai documentele deschise.</summary>
    protected async Task Merge(int kept, int merged)
    {
        await Execute("UPDATE core.Partner SET IsActive = 0, MergedIntoId = @kept WHERE Id = @merged", new { kept, merged });
        await InTransaction(services => ActivatorUtilities.CreateInstance<Infrastructure.Events.MergePartnerPurchasing>(services)
            .HandleAsync(new PartenerUnificat(kept, merged) { CompanyId = Database.CompanyId, MergedBy = 1 }, Ct));
    }

    protected async Task<(int Item, int Uom)> ServiceItem()
    {
        var (item, uom) = await NewStockItem();
        await Execute("UPDATE i SET IsStockable = 0, ItemType = 6 FROM core.Item AS i JOIN core.ItemVariant AS v ON v.ItemId = i.Id WHERE v.Id = @item", new { item });
        return (item, uom);
    }

    protected async Task<int> CostCenter() =>
        await Query<int>("""
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, IsActive, CreatedBy) VALUES (@CompanyId, 'COST_CENTER', @Code, N'Achiziții', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Database.CompanyId, Code = Unique("CC") });

    /// <summary>Contează, ca procesatorul outbox-ului, mișcările de stoc, NIR-urile (și stornările lor), retururile și facturile de până acum (consumatori idempotenți).</summary>
    protected async Task PostAccounting()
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

        foreach (var payload in await QueryList<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%.ReceptieNIRStornata' ORDER BY Id"))
        {
            var evt = JsonSerializer.Deserialize<ReceptieNIRStornata>(payload, Json)!;
            await InTransaction(sp => ActivatorUtilities.CreateInstance<PostReceiptReversalEvents>(sp).HandleAsync(evt, Ct));
        }

        foreach (var payload in await QueryList<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%.TvaReceptieNefacturata' ORDER BY Id"))
        {
            var evt = JsonSerializer.Deserialize<TvaReceptieNefacturata>(payload, Json)!;
            await InTransaction(sp => ActivatorUtilities.CreateInstance<PostUninvoicedReceiptVatEvents>(sp).HandleAsync(evt, Ct));
        }

        foreach (var payload in await QueryList<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%.ReturFurnizorValidat' ORDER BY Id"))
        {
            var evt = JsonSerializer.Deserialize<ReturFurnizorValidat>(payload, Json)!;
            await InTransaction(sp => ActivatorUtilities.CreateInstance<PostReturnEvents>(sp).HandleAsync(evt, Ct));
        }

        foreach (var payload in await QueryList<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%.ReturFurnizorStornat' ORDER BY Id"))
        {
            var evt = JsonSerializer.Deserialize<ReturFurnizorStornat>(payload, Json)!;
            await InTransaction(sp => ActivatorUtilities.CreateInstance<PostReturnReversalEvents>(sp).HandleAsync(evt, Ct));
        }

        foreach (var payload in await QueryList<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%.FacturaFurnizorValidata' ORDER BY Id"))
        {
            var evt = JsonSerializer.Deserialize<FacturaFurnizorValidata>(payload, Json)!;
            await InTransaction(sp => ActivatorUtilities.CreateInstance<PostEvents>(sp).HandleAsync(evt, Ct));
        }
    }

    /// <summary>
    /// Ce face Worker-ul cu evenimentele furnizorului: partida fiecărei facturi (o singură dată), contarea și TVA-ul devenit exigibil la plată. Cu
    /// <paramref name="queued"/>, o factură a lui poate rămâne în „De contat”.
    /// </summary>
    protected async Task Settle(int supplier, bool queued = false)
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
        await PostExigible(supplier);
        if (queued)
        {
            return;
        }

        Assert.Empty(await QueryList<string>("""
            SELECT CONCAT(q.EventType, ' ', q.SourceDocumentId, ' ', q.Details) FROM fin.PostingQueue AS q
            WHERE q.Status = 1 AND q.EventType IN ('FacturaFurnizorValidata', 'TvaLaIncasareExigibil')
              AND q.SourceDocumentId IN (SELECT i.Id FROM purch.SupplierInvoice AS i WHERE i.PartnerId = @supplier)
            """, new { supplier }));
    }

    /// <summary>TVA-ul devenit exigibil la plățile furnizorului, contat ca de Worker.</summary>
    protected async Task PostExigible(int supplier)
    {
        foreach (var payload in await QueryList<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%.TvaLaIncasareExigibil' ORDER BY Id"))
        {
            var evt = JsonSerializer.Deserialize<TvaLaIncasareExigibil>(payload, Json)!;
            if (evt.PartnerId == supplier)
            {
                await InTransaction(sp => ActivatorUtilities.CreateInstance<PostEvents>(sp).HandleAsync(evt, Ct));
            }
        }
    }

    /// <summary>Plata unei facturi (parțială sau integrală) printr-un document de casă; întoarce documentul, pentru desfacerea ei.</summary>
    protected async Task<int> Pay(int supplier, long invoiceId, decimal amount)
    {
        var item = await Query<long>("SELECT Id FROM fin.OpenItem WHERE SourceDocumentType = @type AND SourceDocumentId = @invoiceId",
            new { type = FacturaFurnizorValidata.DocumentType, invoiceId });
        var number = Interlocked.Increment(ref paymentSequence);
        await InTransaction(sp => sp.GetRequiredService<ISettlementService>().RegisterPaymentAsync(new PaymentSettlementRequest(Database.CompanyId, supplier,
            PartnerRole.Supplier, "Finance.CashDocument", number, "", $"OP-{number}", Today, "RON", 1m, amount, amount, false, [new SettlementTarget(item, null)], false), Ct));
        return number;
    }

    /// <summary>Soldurile pe conturi (debit minus credit) ale tuturor notelor documentelor date, cu tot cu notele TVA-ului devenit exigibil.</summary>
    protected async Task<Dictionary<string, decimal>> Balances(params long[] documents) =>
        (await QueryList<(string Code, decimal Amount)>("""
            SELECT a.Code, SUM(l.DebitRon - l.CreditRon) AS Amount
            FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId JOIN fin.GlAccount AS a ON a.Id = l.AccountId
            WHERE e.SourceDocumentType = @type AND e.SourceDocumentId IN @documents
            GROUP BY a.Code;
            """, new { type = FacturaFurnizorValidata.DocumentType, documents })).ToDictionary(r => r.Code, r => r.Amount);
}
