using Erp.Core.Contracts;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Analysis;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Application.Receipts;
using Erp.Finance.Contracts.Settlement;
using Erp.Purchasing.Contracts;
using Erp.Purchasing.Infrastructure.Events;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>Analiza achizitiilor, tabloul de bord si catalogul rapoartelor pe SQL Server real (02.04 A7.4).</summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class PurchaseAnalysisIntegrationTests(PurchasingDatabase database) : ReceiptTestBase(database), IClassFixture<PurchasingDatabase>
{
    /// <summary>Comanda trimisa, NIR-ul validat si factura validata din NIR (FF-NIR), la pretul dat.</summary>
    private async Task<long> Invoiced(int supplier, int warehouse, int variant, int uom, decimal qty, decimal price)
    {
        var order = await SentOrder(supplier, warehouse, OrderLine(variant, uom, qty, price));
        var generated = await Send(new GenerateGoodsReceipt(await PalletTransaction(), [OrderPick(order.Header.Id, order.Lines[0].Id, qty)], null, null));
        var draft = await Send(new GetGoodsReceipt(generated.Single().Id));
        var h = draft.Header;
        await Send(new SaveGoodsReceipt(h.Id, null, h.PartnerId, h.DepotId, h.WarehouseId, h.ReceiptDate, null, SupplierDocKind.DeliveryNote, Unique("AV "), Today, null,
            [CountedLine(draft.Lines[0], qty)], h.RowVersion));
        await Send(new ValidateGoodsReceipt(h.Id));
        var invoice = await Send(new GenerateSupplierInvoice(await TransactionId("FF-NIR"),
            [new GenerationPick(PurchaseDocumentTypes.GoodsReceipt, h.Id, draft.Lines[0].Id, qty, null, null)],
            new InvoiceHeaderInput(Unique("FA "), Today, null, null, 4, null, null, null, null, null, null)));
        await Send(new ValidateSupplierInvoice(invoice.Id));
        return invoice.Id;
    }

    private Task Paid(long invoiceId, int supplier, DateOnly? closedAt, bool reopened = false) =>
        InTransaction(sp => ActivatorUtilities.CreateInstance<RecordSupplierInvoicePayment>(sp)
            .HandleAsync(new FacturaAchitata(PartnerRole.Supplier, PurchaseDocumentTypes.SupplierInvoice, invoiceId, supplier, closedAt, reopened), Ct));

    [Fact]
    public async Task The_payment_term_is_weighted_with_the_value_and_follows_FacturaAchitata_and_the_exceptions_are_grouped_by_approver_and_repetition()
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (variant, uom) = await NewStockItem();
        var first = await Invoiced(supplier, warehouse, variant, uom, 100m, 10m);
        var second = await Invoiced(supplier, warehouse, variant, uom, 300m, 10m);
        var dueDays = await Query<int>("""
            SELECT DATEDIFF(day, i.DocumentDate, MAX(s.DueDate)) FROM purch.SupplierInvoice AS i JOIN purch.SupplierInvoiceSchedule AS s ON s.InvoiceId = i.Id
            WHERE i.Id = @first GROUP BY i.DocumentDate
            """, new { first });

        // Prima factură achitată după 10 zile, a doua după 30 (evenimentul repetat nu schimbă nimic): termenul real ponderat cu valoarea (1 : 3) e 25 de zile.
        await Paid(first, supplier, Today.AddDays(10));
        await Paid(second, supplier, Today.AddDays(30));
        await Paid(second, supplier, Today.AddDays(30));
        var row = Assert.Single(await Send(new GetPaymentTermAnalysis()), r => r.PartnerId == supplier);
        Assert.Equal((2, 2, 25m, (decimal)dueDays), (row.Invoices, row.PaidInvoices, row.ActualDays!.Value, row.ContractualDays!.Value));

        // Alocarea desfăcută redeschide factura: rămâne doar prima ca achitată.
        await Paid(second, supplier, null, reopened: true);
        row = Assert.Single(await Send(new GetPaymentTermAnalysis()), r => r.PartnerId == supplier);
        Assert.Equal((1, 10m), (row.PaidInvoices, row.ActualDays!.Value));

        // Comparația cu anul trecut: cheltuiala de anul acesta, nimic în aceeași perioadă de anul trecut.
        var comparison = await Send(new GetSpendComparison());
        var compared = Assert.Single(comparison.Rows, r => r.Key == supplier);
        Assert.Equal((4000m, 0m, (decimal?)null), (compared.CurrentRon, compared.PreviousRon, compared.DeltaPct));
        Assert.Equal(comparison.From.AddYears(-1), comparison.PreviousFrom);

        // Excepțiile: aceeași excepție de trei ori, pe linia aceleiași variante, aprobată de cel care a cerut-o.
        var order = await SentOrder(supplier, warehouse, OrderLine(variant, uom, 5m, 12m));
        var code = Unique("T_");
        for (var i = 0; i < 3; i++)
        {
            await Execute("""
                INSERT INTO purch.ExceptionLog (CompanyId, ExceptionCode, DocType, DocId, DocLineId, PartnerId, AmountRon, RequestedBy, ApprovedBy, Reason)
                VALUES (@CompanyId, @code, 'Purchasing.PurchaseOrder', @orderId, @lineId, @supplier, 10, @user, @user, N'Test')
                """, new { Database.CompanyId, code, orderId = order.Header.Id, lineId = order.Lines[0].Id, supplier, user = Database.AdminId });
        }

        var byApprover = Assert.Single(await Send(new GetExceptionsByApprover(Today.AddDays(-1), Today.AddDays(1))), r => r.ExceptionCode == code);
        Assert.Equal((Database.AdminId, 3, 30m, 3, 1), (byApprover.ApprovedBy, byApprover.Exceptions, byApprover.AmountRon!.Value, byApprover.SelfApproved,
            byApprover.Suppliers));
        var repeated = Assert.Single(await Send(new GetRepeatedExceptions(Today.AddDays(-1), Today.AddDays(1))), r => r.ExceptionCode == code);
        Assert.Equal((supplier, (int?)variant, 3, 1), (repeated.PartnerId, repeated.ItemVariantId, repeated.Occurrences, repeated.Months));
        Assert.DoesNotContain(await Send(new GetRepeatedExceptions(Today.AddDays(-1), Today.AddDays(1), MinOccurrences: 4)), r => r.ExceptionCode == code);

        foreach (var report in new[] { "spend-comparison", "payment-terms", "exceptions-by-approver", "exceptions-repeated" })
        {
            Assert.Equal((byte)'P', (await Send(new ExportPurchaseReport(report))).Content[0]);
        }

        // Rapoartele A1–A6 din catalog au export (A7 10): comanda trimisă e în „Comenzi deschise”, iar pe o perioadă trecută nu mai apare.
        var catalog = await Send(new ListPurchaseReports());
        Assert.All(catalog.Where(r => r.Part != "A7"), r => Assert.True(r.Exportable, r.Code));
        string Csv(ExportedFile file) => System.Text.Encoding.UTF8.GetString(file.Content);
        Assert.Contains(order.Header.Number!, Csv(await Send(new ExportPurchaseReport("orders-open", Format: ReportFormat.Csv))), StringComparison.Ordinal);
        Assert.DoesNotContain(order.Header.Number!, Csv(await Send(new ExportPurchaseReport("orders-open", Today.AddYears(-2), Today.AddYears(-1), ReportFormat.Csv))),
            StringComparison.Ordinal);
        var invoiceNumber = (await Send(new GetSupplierInvoice(first))).Header.Number!;
        Assert.Contains(invoiceNumber, Csv(await Send(new ExportPurchaseReport("invoices", Today, Today, ReportFormat.Csv))), StringComparison.Ordinal);
        foreach (var report in catalog.Where(r => r.Part != "A7").Select(r => r.Code))
        {
            Assert.Equal((byte)'P', (await Send(new ExportPurchaseReport(report))).Content[0]);
        }
    }

    [Fact]
    public async Task Spend_is_classified_ABC_the_price_history_shows_the_invoices_and_the_dashboard_and_exports_work()
    {
        var warehouse = await NewWarehouse();
        var (big, small) = (await NewSupplier(), await NewSupplier());
        var (variant, uom) = await NewStockItem();
        await Invoiced(big, warehouse, variant, uom, 1000m, 9m);
        await Invoiced(small, warehouse, variant, uom, 100m, 10m);

        var spend = (await Send(new GetSpendAnalysis())).Where(r => r.Key == big || r.Key == small).ToList();
        Assert.Equal(9000m, spend.Single(r => r.Key == big).SpendRon);
        Assert.Equal(1000m, spend.Single(r => r.Key == small).SpendRon);
        var item = Assert.Single(await Send(new GetSpendAnalysis(GroupBy: 2)), r => r.Key == variant);
        Assert.Equal((10000m, 2), (item.SpendRon, item.Suppliers));

        var history = await Send(new GetPriceHistory(variant));
        Assert.Equal(new[] { 9m, 10m }, history.Points.Where(p => p.FactType == 3).Select(p => Math.Round(p.UnitPriceRon, 2)).Order());

        // Dependența: un singur furnizor are 90% din cheltuiala variantei (peste pragul de 80%).
        var dependency = Assert.Single(await Send(new GetSupplierDependency()), d => d.ItemVariantId == variant);
        Assert.Equal((big, 90.00m), (dependency.PartnerId, dependency.SharePct));

        var dashboard = await Send(new GetPurchasingDashboard());
        Assert.True(dashboard.Kpis.OrderedThisMonthRon >= 10000m);

        var file = await Send(new ExportPurchaseReport("spend-suppliers"));
        Assert.Equal((byte)'P', file.Content[0]);
        Assert.EndsWith(".xlsx", file.FileName, StringComparison.Ordinal);

        // Acelasi raport, in celelalte formaturi ale motorului comun (A4.2): CSV cu BOM si PDF real, cu antetul firmei.
        var csv = await Send(new ExportPurchaseReport("spend-suppliers", Format: ReportFormat.Csv));
        Assert.Equal([0xEF, 0xBB, 0xBF], csv.Content[..3]);
        Assert.EndsWith(".csv", csv.FileName, StringComparison.Ordinal);
        var pdf = await Send(new ExportPurchaseReport("spend-suppliers", Format: ReportFormat.Pdf));
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf.Content[..4]));
        Assert.Equal("application/pdf", pdf.ContentType);
        Assert.Contains(await Send(new ListPurchaseReports()), r => r.Code == "exceptions" && r.Exportable);
    }

    [Fact]
    [Trait("Criteriu", "N5.7")]
    public async Task Spend_of_a_merged_supplier_is_reported_under_the_kept_one()
    {
        var warehouse = await NewWarehouse();
        var (kept, merged) = (await NewSupplier(), await NewSupplier());
        var (variant, uom) = await NewStockItem();
        await Invoiced(kept, warehouse, variant, uom, 10m, 5m);
        await Invoiced(merged, warehouse, variant, uom, 20m, 5m);
        await Execute("UPDATE core.Partner SET IsActive = 0, MergedIntoId = @Kept WHERE Id = @Merged;", new { Kept = kept, Merged = merged });

        // Cheltuiala partenerului unificat apare la cel pastrat; dependenta il vede ca furnizor unic.
        var spend = await Send(new GetSpendAnalysis());
        Assert.Equal(150m, spend.Single(r => r.Key == kept).SpendRon);
        Assert.DoesNotContain(spend, r => r.Key == merged);
        var item = Assert.Single(await Send(new GetSpendAnalysis(GroupBy: 2)), r => r.Key == variant);
        Assert.Equal((150m, 1), (item.SpendRon, item.Suppliers));
        var dependency = Assert.Single(await Send(new GetSupplierDependency()), d => d.ItemVariantId == variant);
        Assert.Equal((kept, 100.00m), (dependency.PartnerId, dependency.SharePct));
    }
}
