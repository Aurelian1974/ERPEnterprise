using Erp.Core.Contracts;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Analysis;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>Analiza achizitiilor, tabloul de bord si catalogul rapoartelor pe SQL Server real (02.04 A7.4).</summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class PurchaseAnalysisIntegrationTests(PurchasingDatabase database) : ReceiptTestBase(database), IClassFixture<PurchasingDatabase>
{
    /// <summary>Comanda trimisa, NIR-ul validat si factura validata din NIR (FF-NIR), la pretul dat.</summary>
    private async Task Invoiced(int supplier, int warehouse, int variant, int uom, decimal qty, decimal price)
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
}
