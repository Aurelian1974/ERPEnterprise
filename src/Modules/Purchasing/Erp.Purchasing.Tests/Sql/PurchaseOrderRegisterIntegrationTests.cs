using Erp.Core.Contracts;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Registrul comenzilor și contoarele lui pe SQL Server real (A3 4.5, A4 4.1; R258): vederile, contoarele și căutarea lucrează pe toate comenzile firmei, nu pe cele
/// mai noi 500. Comenzile se scriu direct în tabele: 600 închise și mai noi stau înaintea celor deschise, vechi, pe care ecranul le pierdea.
/// </summary>
[Trait("Category", "Integration")]
[Trait("Regula", "SP-10")]
public sealed class PurchaseOrderRegisterIntegrationTests(PurchasingDatabase database) : ReceiptTestBase(database), IClassFixture<PurchasingDatabase>
{
    private static readonly DateOnly Day = new(2026, 6, 10);

    /// <summary>10 iunie, 01:30 la București: în UTC e încă 9 iunie, deci „azi” trebuie luat după ora României (NET-29).</summary>
    protected override TimeProvider Clock { get; } = new FixedClock(new DateTimeOffset(2026, 6, 9, 22, 30, 0, TimeSpan.Zero));

    private Task Closed(int supplier, int warehouse, int tx, int companyId) => Execute("""
        WITH N AS (SELECT TOP (600) CAST(ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS int) AS n FROM sys.all_columns AS a CROSS JOIN sys.all_columns AS b)
        INSERT INTO purch.PurchaseOrder (CompanyId, Number, DocDate, TransactionTypeId, PartnerId, BuyerUserId, CurrencyCode, DeliveryWarehouseId, RequestedDate, DeliveryDate,
            [Status], NetAmount, CreatedBy)
        SELECT @companyId, CONCAT(N'INCH-', @supplier, N'-', n), @day, @tx, @supplier, @user, 'RON', @warehouse, @day, @day, 4, 1, 1 FROM N;
        """, new { companyId, supplier, warehouse, tx, user = Database.AdminId, day = Day.ToDateTime(TimeOnly.MinValue) });

    private async Task<long> Order(int supplier, int warehouse, int tx, PurchaseOrderStatus status, decimal net, string currency = "RON", DateOnly? expected = null,
        int variant = 0, int uom = 0, bool confirmation = false, int? company = null) =>
        await Query<long>("""
            INSERT INTO purch.PurchaseOrder (CompanyId, Number, DocDate, TransactionTypeId, PartnerId, BuyerUserId, CurrencyCode, DeliveryWarehouseId, RequestedDate, DeliveryDate,
                [Status], NetAmount, ConfirmationRequired, CreatedBy)
            VALUES (@companyId, CASE WHEN @Status <> 1 THEN @Number END, @Old, @tx, @supplier, @user, @currency, @warehouse, @Old, @Old, @Status, @net, @confirmation, 1);
            DECLARE @Id bigint = SCOPE_IDENTITY();
            IF @expected IS NOT NULL
            BEGIN
                INSERT INTO purch.PurchaseOrderLine (OrderId, LineNumber, ItemVariantId, UomId, Qty, QtyBase, UnitPrice, VatRateId, NetAmount, CreatedBy)
                VALUES (@Id, 1, @variant, @uom, 10, 10, 1, (SELECT TOP (1) Id FROM core.VatRate ORDER BY Id), 10, 1);
                INSERT INTO purch.PurchaseOrderSchedule (LineId, Seq, RequestedDate, Qty, CreatedBy) VALUES (SCOPE_IDENTITY(), 1, @expected, 10, 1);
            END;
            SELECT @Id;
            """, new
        {
            companyId = company ?? Database.CompanyId, Number = Unique("CF-"), Old = new DateTime(2026, 1, 15), tx, supplier, user = Database.AdminId, currency, warehouse,
            Status = (byte)status, net, confirmation, expected = expected?.ToDateTime(TimeOnly.MinValue), variant, uom,
        });

    [Fact]
    [Trait("Criteriu", "02.04-A3-A4")]
    [Trait("Regula", "SP-25")]
    public async Task The_counters_and_the_views_cover_every_order_and_not_the_newest_five_hundred()
    {
        // Firma a doua a bazei: numai testul acesta scrie comenzi in ea, deci contoarele se compara intregi; comanda primei firme nu intra in ele.
        var company = Database.OtherCompanyId;
        var (supplier, warehouse, tx) = (await NewSupplier(), await NewWarehouse(), await TransactionId("NIR-CF"));
        var (variant, uom) = await NewStockItem();
        await Closed(supplier, warehouse, tx, company);
        var toApprove = await Order(supplier, warehouse, tx, PurchaseOrderStatus.PendingApproval, 100.25m, company: company);
        await Order(supplier, warehouse, tx, PurchaseOrderStatus.PendingApproval, 50.10m, "EUR", company: company);
        await Order(supplier, warehouse, tx, PurchaseOrderStatus.Approved, 30m, company: company);
        var late = await Order(supplier, warehouse, tx, PurchaseOrderStatus.Sent, 7m, expected: Day.AddDays(-20), variant: variant, uom: uom, confirmation: true, company: company);
        var later = await Order(supplier, warehouse, tx, PurchaseOrderStatus.Confirmed, 8m, expected: Day.AddDays(-1), variant: variant, uom: uom, company: company);
        var today = await Order(supplier, warehouse, tx, PurchaseOrderStatus.Confirmed, 9m, expected: Day, variant: variant, uom: uom, company: company);
        var tomorrow = await Order(supplier, warehouse, tx, PurchaseOrderStatus.Sent, 11m, expected: Day.AddDays(1), variant: variant, uom: uom, company: company);
        await Order(supplier, warehouse, tx, PurchaseOrderStatus.Draft, 1000m, company: company);
        await Order(supplier, warehouse, tx, PurchaseOrderStatus.Cancelled, 1000m, company: company);
        await Order(supplier, warehouse, tx, PurchaseOrderStatus.PendingApproval, 5000m);

        var counters = await Send(new GetPurchaseOrderCounters(), companyId: company);
        Assert.Equal(
        [
            new ListCounter((byte)OrderListView.ToApprove, "EUR", 1, 50.10m), new((byte)OrderListView.ToApprove, "RON", 1, 100.25m),
            new((byte)OrderListView.ToSend, "RON", 1, 30m), new((byte)OrderListView.Unconfirmed, "RON", 1, 7m), new((byte)OrderListView.Overdue, "RON", 2, 15m),
            new((byte)OrderListView.DueByToday, "RON", 3, 24m), new((byte)OrderListView.Open, "EUR", 1, 50.10m), new((byte)OrderListView.Open, "RON", 6, 165.25m),
        ], counters);

        // Contorul numără exact ce arată vederea lui.
        foreach (var view in counters.GroupBy(c => (OrderListView)c.View))
        {
            Assert.Equal(view.Sum(c => c.Count), (await Send(new SearchPurchaseOrders(view.Key), companyId: company)).Total);
        }

        Assert.Contains((await Send(new SearchPurchaseOrders(OrderListView.ToApprove), companyId: company)).Rows, r => r.Id == toApprove);
        // „Așteptate până azi”: cele mai întârziate întâi.
        Assert.Equal([late, later, today], (await Send(new SearchPurchaseOrders(OrderListView.DueByToday), companyId: company)).Rows.Select(r => r.Id));
        Assert.Equal([true, true, false], (await Send(new SearchPurchaseOrders(OrderListView.DueByToday), companyId: company)).Rows.Select(r => r.IsOverdue));
        Assert.Equal([tomorrow, today], (await Send(new SearchPurchaseOrders(OrderListView.DueThisWeek), companyId: company)).Rows.Select(r => r.Id));
        Assert.Empty((await Send(new SearchPurchaseOrders(OrderListView.ReceivedNotInvoiced), companyId: company)).Rows);
    }

    /// <summary>„Primite nefacturate”: confirmate sau închise, cu mai mult primit decât facturat; legăturile rezervate (starea 1) nu sunt încă recepții.</summary>
    [Fact]
    [Trait("Criteriu", "02.04-A3-A4")]
    public async Task An_order_received_and_not_fully_invoiced_is_in_its_own_view()
    {
        var (supplier, warehouse, tx) = (await NewSupplier(), await NewWarehouse(), await TransactionId("NIR-CF"));
        var (variant, uom) = await NewStockItem();
        async Task<long> Received(PurchaseOrderStatus status, decimal received, decimal invoiced, byte state = 2)
        {
            var order = await Order(supplier, warehouse, tx, status, 10m, expected: Day, variant: variant, uom: uom);
            await Execute("""
                INSERT INTO core.DocumentLink (CompanyId, SourceModule, SourceDocumentType, SourceDocumentId, SourceLineId, DestModule, DestDocumentType, DestDocumentId,
                    TransactionTypeId, ConsumptionGroup, Qty, State, CreatedBy)
                SELECT o.CompanyId, 'purch', 'Purchasing.PurchaseOrder', o.Id, l.Id, 'purch', g.DocumentType, 1, o.TransactionTypeId, g.Name, g.Qty, @state, 1
                FROM purch.PurchaseOrder AS o
                JOIN purch.PurchaseOrderLine AS l ON l.OrderId = o.Id
                CROSS JOIN (VALUES ('RECEIVE', 'Purchasing.GoodsReceipt', @received), ('INVOICE', 'Purchasing.SupplierInvoice', @invoiced)) AS g(Name, DocumentType, Qty)
                WHERE o.Id = @order AND g.Qty > 0;
                """, new { order, received, invoiced, state });
            return order;
        }

        var partly = await Received(PurchaseOrderStatus.Confirmed, 6m, 4m);
        var closed = await Received(PurchaseOrderStatus.Closed, 10m, 0m);
        await Received(PurchaseOrderStatus.Confirmed, 6m, 6m);
        await Received(PurchaseOrderStatus.Confirmed, 6m, 0m, state: 1);

        var rows = (await Send(new SearchPurchaseOrders(OrderListView.ReceivedNotInvoiced, PartnerId: supplier))).Rows;
        Assert.Equal([(partly, 60m, 40m), (closed, 100m, 0m)], rows.OrderBy(r => r.Id).Select(r => (r.Id, r.ReceivedPct, r.InvoicedPct)));
    }

    [Fact]
    public async Task The_register_is_paged_and_searched_among_all_the_orders()
    {
        var (supplier, other, warehouse, tx) = (await NewSupplier(), await NewSupplier(), await NewWarehouse(), await TransactionId("NIR-CF"));
        await Closed(supplier, warehouse, tx, Database.CompanyId);
        var old = await Order(supplier, warehouse, tx, PurchaseOrderStatus.Approved, 30m);
        var foreign = await Order(other, warehouse, tx, PurchaseOrderStatus.Approved, 40m);
        var number = await Query<string>("SELECT Number FROM purch.PurchaseOrder WHERE Id = @old", new { old });

        var first = await Send(new SearchPurchaseOrders(PartnerId: supplier));
        var last = await Send(new SearchPurchaseOrders(PartnerId: supplier, Skip: 600));
        var beyond = await Send(new SearchPurchaseOrders(PartnerId: supplier, Skip: 700));
        Assert.Equal((601, 50), (first.Total, first.Rows.Count));
        Assert.Equal((601, old), (last.Total, Assert.Single(last.Rows).Id));
        Assert.Equal((601, 0), (beyond.Total, beyond.Rows.Count));

        // Numărul se caută oriunde în el, cu orice majuscule; furnizorul, de la începutul denumirii.
        Assert.Equal(old, Assert.Single((await Send(new SearchPurchaseOrders(Search: number[2..].ToLowerInvariant()))).Rows).Id);
        var name = await Query<string>("SELECT Name FROM core.Partner WHERE Id = @other", new { other });
        Assert.Equal(foreign, Assert.Single((await Send(new SearchPurchaseOrders(Search: name.ToLowerInvariant()))).Rows).Id);
        // „%” și „_” se caută literal.
        Assert.Equal(0, (await Send(new SearchPurchaseOrders(Search: "%"))).Total);
        Assert.Equal(0, (await Send(new SearchPurchaseOrders(Search: "INCH_"))).Total);
    }

    [Fact]
    [Trait("Regula", "SP-24")]
    public async Task An_order_of_a_merged_supplier_is_shown_and_found_at_the_kept_one()
    {
        var (merged, kept, warehouse, tx) = (await NewSupplier(), await NewSupplier(), await NewWarehouse(), await TransactionId("NIR-CF"));
        var order = await Order(merged, warehouse, tx, PurchaseOrderStatus.Approved, 30m);
        await Execute("UPDATE core.Partner SET IsActive = 0, MergedIntoId = @kept WHERE Id = @merged", new { merged, kept });
        var name = await Query<string>("SELECT Name FROM core.Partner WHERE Id = @kept", new { kept });

        var row = Assert.Single((await Send(new SearchPurchaseOrders(PartnerId: kept))).Rows);
        Assert.Equal((order, kept, name), (row.Id, row.PartnerId, row.PartnerName));
        Assert.Equal(order, Assert.Single((await Send(new SearchPurchaseOrders(PartnerId: merged))).Rows).Id);
        Assert.Equal(order, Assert.Single((await Send(new SearchPurchaseOrders(Search: name))).Rows).Id);
    }

    [Theory]
    [InlineData((OrderListView)0)]
    [InlineData((OrderListView)10)]
    public async Task An_unknown_view_is_refused(OrderListView view) =>
        await Assert.ThrowsAsync<ErpValidationException>(() => Send(new SearchPurchaseOrders(view)));

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
