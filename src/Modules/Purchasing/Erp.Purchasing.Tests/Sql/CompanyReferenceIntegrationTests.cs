using Erp.Core.Contracts;
using Erp.Inventory.Application.Warehouses;
using Erp.Inventory.Contracts;
using Erp.Inventory.Domain;
using Erp.Purchasing.Application.Catalog;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Application.Quotations;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Application.Requests;
using Erp.Purchasing.Application.Suppliers;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Izolarea pe firmă a referințelor primite de salvările Achizițiilor, cu Stocurile reale (SP-25, R115): centrul de cost, proiectul, gestiunea și depozitul
/// altei firme sunt refuzate; ale firmei curente trec.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class CompanyReferenceIntegrationTests(PurchasingDatabase database) : ReceiptTestBase(database), IClassFixture<PurchasingDatabase>
{
    private sealed record References(int CostCenter, int Project, int Warehouse, int Depot);

    private async Task<References> Of(int company)
    {
        var location = await CompanyRows.LocationAsync(Database.ConnectionString, company);
        var warehouse = await Send(new SaveWarehouse(null, Unique("R-"), "Gestiune", location, WarehouseKind.Depot, ValuationBasis.Cost, null, null, null, null, 1, null,
            WarehousePurpose.Regular, null), companyId: company);
        return new References(await CompanyRows.DimensionAsync(Database.ConnectionString, company, "COST_CENTER"),
            await CompanyRows.DimensionAsync(Database.ConnectionString, company, "PROJECT"), warehouse.Id, await CompanyRows.DepotAsync(Database.ConnectionString, company));
    }

    /// <summary>Fiecare cerere e refuzată cu PURCH_INVALID_REFERENCE; mesajul arată care dintre ele a trecut.</summary>
    private static async Task AllRefused(params Func<Task>[] requests)
    {
        for (var i = 0; i < requests.Length; i++)
        {
            var error = await Record.ExceptionAsync(requests[i]);
            Assert.True(error is ErpException { Code: "PURCH_INVALID_REFERENCE" }, $"Cazul {i}: {error?.Message ?? "salvat"}");
        }
    }

    [Fact]
    public async Task Requests_and_rfqs_refuse_the_references_of_another_company()
    {
        var (own, other) = (await Of(Database.CompanyId), await Of(Database.OtherCompanyId));
        var (_, uom) = await NewStockItem();
        var line = new PurchaseRequestLineInput(null, "Raft metalic", 4, uom, 1m, 900m, null, null, null, null, null, null);
        var request = new SavePurchaseRequest(null, null, null, null, own.Warehouse, Today.AddDays(5), 1, null, [line], null);
        SaveRfq Rfq(int warehouse) => new(null, null, warehouse, null, null, null, null, null, [new RfqLineInput(null, "Raft metalic", uom, 1m, null, null, 900m)], [], null);

        await AllRefused(
            () => Send(request with { CostCenterId = other.CostCenter }),
            () => Send(request with { ProjectId = other.Project }),
            () => Send(request with { WarehouseId = other.Warehouse }),
            () => Send(request with { Lines = [line with { CostCenterId = other.CostCenter }] }),
            () => Send(request with { Lines = [line with { ProjectId = other.Project }] }),
            () => Send(request with { Lines = [line with { WarehouseId = other.Warehouse }] }),
            () => Send(Rfq(other.Warehouse)));

        await Send(request with
        {
            CostCenterId = own.CostCenter, ProjectId = own.Project,
            Lines = [line with { CostCenterId = own.CostCenter, ProjectId = own.Project, WarehouseId = own.Warehouse }],
        });
        await Send(Rfq(own.Warehouse));
    }

    [Fact]
    public async Task Supplier_terms_and_match_rules_refuse_the_references_of_another_company()
    {
        var (own, other) = (await Of(Database.CompanyId), await Of(Database.OtherCompanyId));
        var supplier = await NewSupplier();
        var (variant, _) = await NewStockItem();
        var version = (await Send(new GetSupplierTerms(supplier))).RowVersion;
        SaveSupplierTerms Terms(int warehouse) => new(supplier, "RON", 30, null, 7, null, null, null, null, null, warehouse, null, null, null, null, 1, null, null, null, null,
            false, null, false, null, null, version);
        SaveMatchRule Rule(int? costCenter, int? project) => new(null, supplier, "Chirie *", variant, 10, costCenter, project, true, null);

        await AllRefused(
            () => Send(Terms(other.Warehouse)),
            () => Send(Rule(other.CostCenter, null)),
            () => Send(Rule(null, other.Project)));

        await Send(Terms(own.Warehouse));
        await Send(Rule(own.CostCenter, own.Project));
    }

    [Fact]
    public async Task Delivery_notes_and_receipts_refuse_the_depot_of_another_company()
    {
        var (own, other) = (await Of(Database.CompanyId), await Of(Database.OtherCompanyId));
        var supplier = await NewSupplier();
        var (variant, uom) = await NewStockItem();
        SaveSupplierDeliveryNote Note(int depot) => new(null, null, supplier, depot, own.Warehouse, Unique("AV "), Today, null, null, null, null, null, null,
            [new DeliveryNoteLineInput(variant, uom, 5m, null, null, null, null)], null);
        SaveGoodsReceipt Receipt(int depot) => new(null, null, supplier, depot, own.Warehouse, Today, null, SupplierDocKind.DeliveryNote, Unique("AV "), Today, null,
            [new GoodsReceiptLineInput(null, variant, uom, 5m, null, 10m, null, null, null, null, false, null, null, null)], null);

        await AllRefused(() => Send(Note(other.Depot)), () => Send(Receipt(other.Depot)));

        await Send(Note(own.Depot));
        await Send(Receipt(own.Depot));
    }

    [Fact]
    public async Task Supplier_invoices_refuse_the_dimensions_of_another_company_and_exist_only_for_their_own()
    {
        var (own, other) = (await Of(Database.CompanyId), await Of(Database.OtherCompanyId));
        var supplier = await NewSupplier();
        var (item, uom) = await NewStockItem();
        await Execute("UPDATE i SET IsStockable = 0, ItemType = 6 FROM core.Item AS i JOIN core.ItemVariant AS v ON v.ItemId = i.Id WHERE v.Id = @item", new { item });
        var header = new InvoiceHeaderInput(Unique("FF "), Today, null, null, 4, null, null, null, own.CostCenter, null, null);
        var line = new SupplierInvoiceLineInput(null, item, uom, 1m, 500m, null, null, null, null, null, null, null);
        var invoice = new SaveSupplierInvoice(null, null, supplier, "RON", header, [line], null, null);
        SaveSupplierInvoice Split(int? costCenter, int? project) =>
            invoice with { Lines = [line with { Splits = [new InvoiceSplitInput(costCenter, project, 60m, null), new InvoiceSplitInput(own.CostCenter, null, 40m, null)] }] };

        await AllRefused(
            () => Send(invoice with { Header = header with { CostCenterId = other.CostCenter } }),
            () => Send(invoice with { Header = header with { ProjectId = other.Project } }),
            () => Send(invoice with { Lines = [line with { CostCenterId = other.CostCenter }] }),
            () => Send(invoice with { Lines = [line with { ProjectId = other.Project }] }),
            () => Send(Split(other.CostCenter, null)),
            () => Send(Split(own.CostCenter, other.Project)));

        var saved = await Send(Split(own.CostCenter, own.Project));

        // Portul documentului de costuri adăugate al Stocurilor: factura există numai pentru firma ei.
        Assert.True(await WithService<ISupplierInvoiceCheck, bool>(c => c.ExistsAsync(Database.CompanyId, saved.Id, Ct)));
        Assert.False(await WithService<ISupplierInvoiceCheck, bool>(c => c.ExistsAsync(Database.OtherCompanyId, saved.Id, Ct)));
        // Contractul citit de Finanțe pentru linia decontului de cheltuieli (R117).
        Assert.True(await WithService<ISupplierInvoiceDirectory, bool>(c => c.ExistsAsync(Database.CompanyId, saved.Id, Ct)));
        Assert.False(await WithService<ISupplierInvoiceDirectory, bool>(c => c.ExistsAsync(Database.OtherCompanyId, saved.Id, Ct)));
    }
}
