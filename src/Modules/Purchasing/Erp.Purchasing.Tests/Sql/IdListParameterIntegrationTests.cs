using Erp.Core.Contracts;
using Erp.Purchasing.Application.Analysis;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Application.Returns;
using Erp.Purchasing.Contracts;
using Erp.Purchasing.Infrastructure.Invoices;
using Erp.Purchasing.Infrastructure.Orders;
using Erp.Purchasing.Infrastructure.Receipts;
using Erp.Purchasing.Infrastructure.Returns;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Listele de identificatori și de stări ale procedurilor Achizițiilor, trecute de pe text JSON pe parametri de tip tabel (pasul R146, SP-07): deosebirea dintre
/// „fără filtru” și o listă dată (inclusiv goală) rămâne cea dinainte, iar identificatorii primiți se verifică pe firmă (SP-25).
/// </summary>
[Trait("Category", "Integration")]
public sealed class IdListParameterIntegrationTests(PurchasingDatabase database) : ReceiptTestBase(database), IClassFixture<PurchasingDatabase>
{
    /// <summary>Comanda cu o linie, primită întreagă pe un NIR validat; întoarce și furnizorul, gestiunea și articolul ei.</summary>
    private async Task<(GoodsReceiptDetail Receipt, int Supplier, int Warehouse, int Variant, int Uom)> ReceivedOrder()
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (variant, uom) = await NewStockItem();
        var order = await SentOrder(supplier, warehouse, OrderLine(variant, uom, 10m, 2m));
        var generated = await Send(new GenerateGoodsReceipt(await TransactionId("NIR-CF"), [OrderPick(order.Header.Id, order.Lines[0].Id, 10m)], null, null));
        var draft = await Send(new GetGoodsReceipt(generated.Single().Id));
        await SaveCounted(draft, 10m);
        await Send(new ValidateGoodsReceipt(draft.Header.Id));
        return (await Send(new GetGoodsReceipt(draft.Header.Id)), supplier, warehouse, variant, uom);
    }

    private async Task<GoodsReceiptDetail> ValidatedReceipt() => (await ReceivedOrder()).Receipt;

    /// <summary>Factura validată cu o linie de mijloc fix (NonStockAssetKind 1), scrisă direct, ca în testele Mijloacelor fixe.</summary>
    private Task<(long InvoiceId, long LineId)> ValidatedAssetInvoice(int supplier, int variant, int uom) => Query<(long, long)>("""
        DECLARE @Vat int = (SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] > 0 ORDER BY Id);
        INSERT INTO purch.SupplierInvoice (CompanyId, DocKind, Number, TransactionTypeId, PartnerId, SupplierDocNo, DocumentDate, AccountingDate, CurrencyCode,
            ExchangeRate, [Status], NetAmount, VatAmount, TotalAmount, NetAmountRon, VatAmountRon, TotalAmountRon, ValidatedAt, ValidatedBy, CreatedBy)
        SELECT @CompanyId, 1, N'FF ' + @DocNo, t.Id, @Partner, @DocNo, @Day, @Day, 'RON', 1, 3, 100, 21, 121, 100, 21, 121, SYSUTCDATETIME(), 1, 1
        FROM core.TransactionType AS t WHERE t.Id = (SELECT MIN(Id) FROM core.TransactionType WHERE DocumentType = 'Purchasing.SupplierInvoice' AND CompanyId IS NULL);
        DECLARE @Invoice bigint = SCOPE_IDENTITY();
        INSERT INTO purch.SupplierInvoiceLine (InvoiceId, LineNumber, LineKind, ItemVariantId, UomId, UomFactor, Qty, QtyBase, UnitPrice, DiscountPct, NetAmount,
            NetAmountRon, VatRateId, VatOperationType, DeductiblePct, VatAmount, VatAmountRon, ReceiptVatAmountRon, NonStockAssetKind)
        VALUES (@Invoice, 1, 2, @Variant, @Uom, 1, 1, 1, 100, 0, 100, 100, @Vat, 'A-S21', 100, 21, 21, 0, 1);
        SELECT @Invoice, CAST(SCOPE_IDENTITY() AS bigint);
        """, new { Database.CompanyId, DocNo = Unique("R146-"), Partner = supplier, Day = Today.ToDateTime(TimeOnly.MinValue), Variant = variant, Uom = uom });

    [Fact]
    [Trait("Criteriu", "R146")]
    public async Task Performance_months_distinguish_all_partners_from_a_given_or_an_empty_list()
    {
        var first = await NewSupplier();
        var second = await NewSupplier();
        var month = new DateOnly(Today.Year, Today.Month, 1);
        foreach (var partner in new[] { first, second })
        {
            await Execute("""
                INSERT INTO purch.SupplierPerformanceMonth (CompanyId, PartnerId, [Month], Deliveries, OnTimeDeliveries, InFullDeliveries, OtifDeliveries, ReceivedQtyBase, IssueQtyBase,
                    DiscrepancyReports, RejectedLots, Recalls, InvoicedNetRon, PriceDeviationRon, InvoicesWithOrder, InvoicesMatched, RfqSent, RfqAnswered, ConfirmDaysSum, Confirmations,
                    LeadTimeDaysWeighted, LeadTimeValueRon, Score, Class, IsFrozen, CalculatedAt)
                VALUES (@CompanyId, @partner, @month, 6, 6, 6, 6, 100, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, NULL, 9, 0, SYSUTCDATETIME());
                """, new { Database.CompanyId, partner, month = month.ToDateTime(TimeOnly.MinValue) });
        }

        Task<IReadOnlyList<PerformanceMonthRow>> Months(IReadOnlyList<int>? partners, int? companyId = null) => WithService<ISupplierPerformanceStore, IReadOnlyList<PerformanceMonthRow>>(
            s => s.GetMonthsAsync(companyId ?? Database.CompanyId, month, month.AddMonths(1).AddDays(-1), partners, null, Ct));

        // Fără filtru: amândoi furnizorii; lista dată: doar cei din ea (dublura nu strică); lista goală: niciunul, nu „toți”.
        var all = (await Months(null)).Select(m => m.PartnerId).ToList();
        Assert.Contains(first, all);
        Assert.Contains(second, all);
        Assert.Equal([first], (await Months([first, first])).Select(m => m.PartnerId).ToList());
        Assert.Empty(await Months([]));
        Assert.Empty(await Months([first], Database.OtherCompanyId));
    }

    [Fact]
    [Trait("Criteriu", "R146")]
    public async Task Asset_lines_distinguish_all_lines_from_a_given_or_an_empty_list()
    {
        var supplier = await NewSupplier();
        var (variant, uom) = await NewStockItem();
        var (_, invoiceLine) = await ValidatedAssetInvoice(supplier, variant, uom);

        Task<IReadOnlyList<AssetPurchaseLineDto>> Invoices(IReadOnlyCollection<long>? lines, int? companyId = null) =>
            WithService<IAssetPurchaseLineReader, IReadOnlyList<AssetPurchaseLineDto>>(r => r.ListAsync(companyId ?? Database.CompanyId, lines, Ct));

        Assert.Contains(await Invoices(null), l => l.LineId == invoiceLine);
        Assert.Equal([invoiceLine], (await Invoices([invoiceLine, invoiceLine])).Select(l => l.LineId).ToList());
        Assert.Empty(await Invoices([]));
        Assert.Empty(await Invoices([invoiceLine], Database.OtherCompanyId));

        // Linia de mijloc fix a unui NIR validat.
        var receipt = await ValidatedReceipt();
        var receiptLine = receipt.Lines[0].Id;
        await Execute("UPDATE purch.GoodsReceiptLine SET NonStockAssetKind = 1 WHERE Id = @Id", new { Id = receiptLine });

        Task<IReadOnlyList<AssetPurchaseLineDto>> Receipts(IReadOnlyCollection<long>? lines, int? companyId = null) =>
            WithService<IAssetPurchaseLineReader, IReadOnlyList<AssetPurchaseLineDto>>(r => r.ListReceiptLinesAsync(companyId ?? Database.CompanyId, lines, Ct));

        Assert.Contains(await Receipts(null), l => l.LineId == receiptLine);
        Assert.Equal([receiptLine], (await Receipts([receiptLine])).Select(l => l.LineId).ToList());
        Assert.Empty(await Receipts([]));
        Assert.Empty(await Receipts([receiptLine], Database.OtherCompanyId));
    }

    [Fact]
    [Trait("Criteriu", "R146")]
    public async Task Open_supply_takes_an_empty_variant_list_as_all_variants()
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (variant, uom) = await NewStockItem();
        var (other, _) = await NewStockItem();
        await SentOrder(supplier, warehouse, OrderLine(variant, uom, 5m, 2m));

        Task<IReadOnlyList<PurchaseSupplyRow>> Supply(IReadOnlyCollection<int> variants) =>
            WithService<IPurchaseOrderSupply, IReadOnlyList<PurchaseSupplyRow>>(s => s.GetOpenSupplyAsync(Database.CompanyId, variants, warehouse, Ct));

        Assert.Equal([variant], (await Supply([])).Select(r => r.ItemVariantId).ToList());
        Assert.Equal([variant], (await Supply([variant, other])).Select(r => r.ItemVariantId).ToList());
        Assert.Empty(await Supply([other]));
    }

    [Fact]
    [Trait("Criteriu", "R146")]
    public async Task Every_document_source_filters_by_the_given_statuses_reads_lines_by_company_and_counts_the_use_of_its_transaction()
    {
        // Câte un document din fiecare tip-sursă, toate ale aceluiași furnizor: comanda trimisă, avizul sosit, NIR-ul validat, factura validată, returul validat.
        var (receipt, supplier, warehouse, variant, uom) = await ReceivedOrder();
        var order = await SentOrder(supplier, warehouse, OrderLine(variant, uom, 5m, 2m));
        var note = await Send(new SaveSupplierDeliveryNote(null, null, supplier, null, warehouse, Unique("AV "), Today, null, null, null, null, null, null,
            [new DeliveryNoteLineInput(variant, uom, 5m, null, null, null, null)], null));
        var (invoice, _) = await ValidatedAssetInvoice(supplier, variant, uom);
        var returned = await Send(new SaveSupplierReturn(null, null, supplier, warehouse, Today, "RON", null, "Retur R146", true, null, null, null, null,
            [new SupplierReturnLineInput(null, variant, uom, 2m, null, null, 2m, null)], null));
        await Send(new ValidateSupplierReturn(returned.Id));

        (string DocumentType, string Table, long Id, Type Probe)[] documents =
        [
            (PurchaseDocumentTypes.PurchaseOrder, "purch.PurchaseOrder", order.Header.Id, typeof(PurchaseOrderUsageProbe)),
            (PurchaseDocumentTypes.SupplierDeliveryNote, "purch.SupplierDeliveryNote", note.Id, typeof(DeliveryNoteUsageProbe)),
            (PurchaseDocumentTypes.GoodsReceipt, "purch.GoodsReceipt", receipt.Header.Id, typeof(GoodsReceiptUsageProbe)),
            (PurchaseDocumentTypes.SupplierInvoice, "purch.SupplierInvoice", invoice, typeof(SupplierInvoiceUsageProbe)),
            (PurchaseDocumentTypes.SupplierReturn, "purch.SupplierReturn", returned.Id, typeof(SupplierReturnUsageProbe)),
        ];
        Assert.Equal(5, documents.Select(d => d.DocumentType).Distinct().Count());

        foreach (var (documentType, table, id, probeType) in documents)
        {
            var (status, transaction) = await Query<(byte, int)>($"SELECT [Status], TransactionTypeId FROM {table} WHERE Id = @id", new { id });
            var otherStatus = status == 9 ? (byte)1 : (byte)9;

            Task<T> Source<T>(Func<ILinkableDocumentSource, Task<T>> work) => WithService<IEnumerable<ILinkableDocumentSource>, T>(
                sources => work(sources.Single(s => s.DocumentType == documentType)));
            Task<IReadOnlyList<SourceDocumentRow>> Find(params byte[] statuses) =>
                Source(s => s.FindAvailableAsync(new SourceQuery(Database.CompanyId, string.Empty, statuses, null, supplier), Ct));

            // Modul 1: lista de stări e mereu filtru. Starea documentului îl găsește (dublura nu strică), altă stare sau lista goală nu.
            Assert.True((await Find(status, status)).Select(d => d.DocumentId).SequenceEqual([id]), $"{documentType}: starea {status} trebuie să găsească documentul {id}.");
            Assert.True((await Find(status, otherStatus)).Select(d => d.DocumentId).SequenceEqual([id]), $"{documentType}: două stări în listă.");
            Assert.True((await Find(otherStatus)).Count == 0, $"{documentType}: altă stare nu găsește documentul.");
            Assert.True((await Find()).Count == 0, $"{documentType}: lista goală de stări nu găsește niciun document.");

            // Modul 2: liniile documentelor cerute, doar din firma dată (SP-25).
            var lines = await Source(s => s.GetLinesAsync(Database.CompanyId, [id, id], Ct));
            Assert.True(lines.Count > 0 && lines.All(l => l.DocumentId == id), $"{documentType}: liniile documentului.");
            Assert.True((await Source(s => s.GetLinesAsync(Database.OtherCompanyId, [id], Ct))).Count == 0, $"{documentType}: altă firmă.");
            Assert.True((await Source(s => s.GetLinesAsync(Database.CompanyId, [], Ct))).Count == 0, $"{documentType}: lista goală.");

            // Modul 3: proba tipului numără documentele tranzacției primite ca parametru propriu (@TransactionTypeId).
            Task<int> Uses(int transactionTypeId) => WithService<IEnumerable<ITransactionUsageProbe>, int>(
                probes => probes.Single(p => p.GetType() == probeType).CountDocumentsAsync(transactionTypeId, Ct));
            Assert.True(await Uses(transaction) >= 1, $"{documentType}: proba numără documentul tranzacției {transaction}.");
            Assert.True(await Uses(int.MaxValue) == 0, $"{documentType}: o tranzacție nefolosită.");
        }
    }

    [Fact]
    [Trait("Criteriu", "R146")]
    public async Task Reversing_with_an_empty_line_list_is_refused_and_is_not_taken_as_all_lines()
    {
        var receipt = await ValidatedReceipt();

        var refused = await Assert.ThrowsAsync<SqlException>(() => InTransaction(sp => sp.GetRequiredService<IGoodsReceiptStore>()
            .ReverseAsync(Database.CompanyId, receipt.Header.Id, [], "R146-X", Today, Today, null, Database.AdminId, Ct)));

        Assert.Equal(53301, refused.Number);
        Assert.Equal(GoodsReceiptStatus.Validated, (await Send(new GetGoodsReceipt(receipt.Header.Id))).Header.Status);
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM purch.GoodsReceipt WHERE ReversalOfId = @Id", new { receipt.Header.Id }));
    }
}
