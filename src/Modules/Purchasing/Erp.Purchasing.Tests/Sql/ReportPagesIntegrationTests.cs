using System.Globalization;
using System.Text.RegularExpressions;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Analysis;
using Erp.Purchasing.Application.Import;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Quotations;
using Erp.Purchasing.Application.Requests;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Rapoartele din catalog pe SQL Server real, cu mai multe randuri decat o pagina (R192, SP-10): exportul le are pe toate, o singura data si in ordinea listei,
/// iar ecranele care arata aceeasi lista raman la prima pagina. Documentele se scriu direct in tabele, cu cate o treime pe aceeasi data, ca pagina sa se rupa in
/// mijlocul unei zile.
/// </summary>
[Trait("Category", "Integration")]
[Trait("Regula", "SP-10")]
public sealed class ReportPagesIntegrationTests(PurchasingDatabase database) : ReceiptTestBase(database), IClassFixture<PurchasingDatabase>
{
    /// <summary>Doua pagini pline si un rand.</summary>
    private const int Count = (2 * KeysetPages.Size) + 1;

    private static readonly DateOnly Day = new(2024, 5, 20);

    /// <summary>Randurile n = 1…Count in ordinea scrierii, cu zilele Day, Day − 1, Day − 2 pe rand.</summary>
    private const string Numbers = """
        WITH N AS (SELECT TOP (@Count) CAST(ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS int) AS n FROM sys.all_columns AS a CROSS JOIN sys.all_columns AS b)
        """;

    private static readonly IReadOnlyList<int> NewestDayFirst = [.. Enumerable.Range(1, Count).OrderBy(n => n % 3).ThenByDescending(n => n)];

    private static readonly IReadOnlyList<int> LastFirst = [.. Enumerable.Range(1, Count).Reverse()];

    [Fact]
    public async Task Receipts_invoices_and_customs_declarations_are_exported_to_the_last_row()
    {
        var supplier = await NewSupplier();
        var (warehouse, hidden) = (await NewWarehouse(), await NewWarehouse());
        var (nir, invoice, customs) = (Unique("RP-N"), Unique("RP-F"), Unique("RP-D"));
        // Cele mai noi NIR-uri sunt din gestiunea nepermisa: o pagina intreaga dispare la filtrare, dar nu e ultima.
        await Insert("""
            INSERT INTO purch.GoodsReceipt (CompanyId, Number, TransactionTypeId, PartnerId, WarehouseId, ReceiptDate, AccountingDate, CurrencyCode, [Status], CreatedBy)
            SELECT @CompanyId, CONCAT(@prefix, N'-H', n), @tx, @supplier, @hidden, DATEADD(DAY, 1, @day), @day, 'RON', 3, 1 FROM N ORDER BY n;
            """, new { Database.CompanyId, prefix = nir, tx = await TransactionId("NIR-CF"), supplier, hidden, day = Sql(Day), Count });
        await Insert("""
            INSERT INTO purch.GoodsReceipt (CompanyId, Number, TransactionTypeId, PartnerId, WarehouseId, ReceiptDate, AccountingDate, CurrencyCode, [Status], CreatedBy)
            SELECT @CompanyId, CONCAT(@prefix, N'-', n), @tx, @supplier, @warehouse, DATEADD(DAY, -(n % 3), @day), @day, 'RON', 3, 1 FROM N ORDER BY n;
            """, new { Database.CompanyId, prefix = nir, tx = await TransactionId("NIR-CF"), supplier, warehouse, day = Sql(Day), Count });
        await Insert("""
            INSERT INTO purch.SupplierInvoice (CompanyId, Number, TransactionTypeId, PartnerId, SupplierDocNo, DocumentDate, AccountingDate, CurrencyCode, [Status],
                TotalAmount, CreatedBy)
            SELECT @CompanyId, CONCAT(@prefix, N'-', n), @tx, @supplier, CONCAT(N'F', n), DATEADD(DAY, -(n % 3), @day), @day, 'RON', 3, 119, 1 FROM N ORDER BY n;
            """, new { Database.CompanyId, prefix = invoice, tx = await TransactionId("FF-MAN"), supplier, day = Sql(Day), Count });
        await Insert("""
            INSERT INTO purch.ImportCustomsDeclaration (CompanyId, Number, TransactionTypeId, PartnerId, Mrn, DeclarationDate, CustomsCurrencyCode, CustomsExchangeRate,
                [Status], CustomsValueRon, CreatedBy)
            SELECT @CompanyId, CONCAT(@prefix, N'-', n), @tx, @supplier, CONCAT('26ROPAG', RIGHT(CONCAT('00000000000', n), 11)), DATEADD(DAY, -(n % 3), @day), 'USD', 4.41,
                3, 1000, 1 FROM N ORDER BY n;
            """, new { Database.CompanyId, prefix = customs, tx = await TransactionId("DVI-FF"), supplier, day = Sql(Day), Count });

        DeniedDimensionValues.Add(await Query<int>("SELECT DimensionValueId FROM inv.Warehouse WHERE Id = @hidden", new { hidden }));
        var receipts = await Export("receipts", Day.AddDays(-2), Day.AddDays(1));
        Assert.Equal(NewestDayFirst, Rows(receipts, nir));
        Assert.DoesNotContain(nir + "-H", receipts, StringComparison.Ordinal);
        Assert.Equal(NewestDayFirst, Rows(await Export("invoices", Day.AddDays(-2), Day), invoice));
        Assert.Equal(NewestDayFirst, Rows(await Export("customs", Day.AddDays(-2), Day), customs));
    }

    [Fact]
    public async Task Open_orders_requests_and_rfqs_are_exported_to_the_last_row_and_the_screens_stay_at_the_first_page()
    {
        var (supplier, warehouse, tx) = (await NewSupplier(), await NewWarehouse(), await TransactionId("NIR-CF"));
        var (order, request, rfq) = (Unique("RP-C"), Unique("RP-R"), Unique("RP-O"));
        // Dupa comenzile deschise vin tot atatea inchise, mai noi: altadata umpleau singure cele 500 de randuri citite.
        await Insert("""
            INSERT INTO purch.PurchaseOrder (CompanyId, Number, DocDate, TransactionTypeId, PartnerId, BuyerUserId, CurrencyCode, DeliveryWarehouseId, RequestedDate, DeliveryDate,
                [Status], CreatedBy)
            SELECT @CompanyId, CONCAT(@prefix, N'-', n), DATEADD(DAY, -(n % 3), @day), @tx, @supplier, @user, 'RON', @warehouse, @day, @day, CHOOSE(n % 3 + 1, 3, 5, 6), 1
            FROM N ORDER BY n;
            """, new { Database.CompanyId, prefix = order, tx, supplier, warehouse, user = Database.AdminId, day = Sql(Day), Count });
        await Insert("""
            INSERT INTO purch.PurchaseOrder (CompanyId, Number, DocDate, TransactionTypeId, PartnerId, BuyerUserId, CurrencyCode, DeliveryWarehouseId, RequestedDate, DeliveryDate,
                [Status], CreatedBy)
            SELECT @CompanyId, CONCAT(@prefix, N'-X', n), DATEADD(DAY, 1, @day), @tx, @supplier, @user, 'RON', @warehouse, @day, @day, CHOOSE(n % 3 + 1, 2, 4, 9), 1
            FROM N ORDER BY n;
            """, new { Database.CompanyId, prefix = order, tx, supplier, warehouse, user = Database.AdminId, day = Sql(Day), Count });
        await Insert("""
            INSERT INTO purch.PurchaseRequest (CompanyId, Number, DocDate, TransactionTypeId, RequesterUserId, NeededBy, [Status], CreatedBy)
            SELECT @CompanyId, CONCAT(@prefix, N'-', n), DATEADD(DAY, -(n % 3), @day), @tx, @user, @day, 2, 1 FROM N ORDER BY n;
            """, new { Database.CompanyId, prefix = request, tx, user = Database.AdminId, day = Sql(Day), Count });
        await Insert("""
            INSERT INTO purch.Rfq (CompanyId, Number, DocDate, TransactionTypeId, BuyerUserId, ResponseDueAt, [Status], CreatedBy)
            SELECT @CompanyId, CONCAT(@prefix, N'-', n), DATEADD(DAY, -(n % 3), @day), @tx, @user, @day, 3, 1 FROM N ORDER BY n;
            """, new { Database.CompanyId, prefix = rfq, tx, user = Database.AdminId, day = Sql(Day), Count });

        var open = await Export("orders-open");
        Assert.Equal(NewestDayFirst, Rows(open, order));
        Assert.DoesNotContain(order + "-X", open, StringComparison.Ordinal);
        Assert.Equal(LastFirst, Rows(await Export("requests-pending"), request));
        Assert.Equal(LastFirst, Rows(await Export("rfqs", Day.AddDays(-2), Day), rfq));

        // Perioada ceruta se aplica la citire: numai ziua din mijloc.
        var middle = LastFirst.Where(n => n % 3 == 1).ToList();
        Assert.Equal(middle, Rows(await Export("orders-open", Day.AddDays(-1), Day.AddDays(-1)), order));
        Assert.Equal(middle, Rows(await Export("requests-pending", Day.AddDays(-1), Day.AddDays(-1)), request));
        Assert.Equal(middle, Rows(await Export("rfqs", Day.AddDays(-1), Day.AddDays(-1)), rfq));

        Assert.Equal(LastFirst.Take(KeysetPages.Screen), (await Send(new ListPurchaseRequests(OnlyMine: false))).Select(r => Tail(r.Number!)));
        Assert.Equal(LastFirst.Take(KeysetPages.Screen), (await Send(new ListRfqs())).Select(r => Tail(r.Number!)));
    }

    [Fact]
    public async Task Import_shipments_evaluations_and_exceptions_are_exported_to_the_last_row()
    {
        var supplier = await NewSupplier();
        var (shipment, evaluation, exception) = (Unique("RP-I"), Unique("RP-E"), Unique("RP-X"));
        // Fiecare al patrulea dosar nu are inca data sosirii: sta la sfarsitul listei, iar pagina se rupe si acolo.
        await Insert("""
            INSERT INTO purch.ImportShipment (CompanyId, Number, PartnerId, Eta, [Status], CreatedBy)
            SELECT @CompanyId, CONCAT(@prefix, N'-', n), @supplier, CASE WHEN n % 4 <> 0 THEN DATEADD(DAY, n % 3, @day) END, 2, 1 FROM N ORDER BY n;
            """, new { Database.CompanyId, prefix = shipment, supplier, day = Sql(Day), Count });
        await Insert("""
            INSERT INTO purch.SupplierEvaluation (CompanyId, Number, PartnerId, PeriodFrom, PeriodTo, [Status], Decision, CreatedBy)
            SELECT @CompanyId, CONCAT(@prefix, N'-', n), @supplier, DATEADD(DAY, -n, @day), @day, 3, n % 3 + 1, 1 FROM N ORDER BY n;
            """, new { Database.CompanyId, prefix = evaluation, supplier, day = Sql(Day), Count });
        await Insert("""
            INSERT INTO purch.ExceptionLog (CompanyId, OccurredAt, ExceptionCode, DocType, DocId, PartnerId, AmountRon, RequestedBy, ApprovedBy, Reason)
            SELECT @CompanyId, DATEADD(MILLISECOND, -(n % 3), DATEADD(HOUR, 12, CAST(@day AS datetime2(3)))), 'T_PAGINI', 'Purchasing.PurchaseOrder', 1, @supplier, 10, @user,
                @user, CONCAT(@prefix, N'-', n) FROM N ORDER BY n;
            """, new { Database.CompanyId, prefix = exception, supplier, user = Database.AdminId, day = Sql(Day), Count });

        var arrivals = Enumerable.Range(1, Count).OrderBy(n => n % 4 == 0 ? 9 : n % 3).ThenBy(n => n).ToList();
        Assert.Equal(arrivals, Rows(await Export("import-shipments"), shipment));
        Assert.Equal(arrivals.Take(KeysetPages.Screen), (await Send(new ListImportShipments())).Select(s => Tail(s.Number)));

        var evaluations = await Export("evaluations");
        Assert.Equal(LastFirst, Rows(evaluations, evaluation));
        Assert.Equal(LastFirst.Take(KeysetPages.Screen), (await Send(new ListSupplierEvaluations())).Select(e => Tail(e.Number!)));
        // Decizia se scrie cu textul ecranului, nu cu cifra (n % 3 + 1).
        foreach (var (number, decision) in new[] { (3, "Aprobat"), (4, "Aprobat condiționat"), (5, "Neaprobat") })
        {
            Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"{evaluation}-{number};"), evaluations, StringComparison.Ordinal);
            Assert.Equal(decision, evaluations.Split('\n').Single(l => l.StartsWith($"{evaluation}-{number};", StringComparison.Ordinal)).Split(';')[3]);
        }

        Assert.Equal(NewestDayFirst, Rows(await Export("exceptions", Day, Day), exception));
        Assert.Equal(NewestDayFirst.Skip(200).Take(200), (await Send(new ListExceptionLog(Day, Day, Skip: 200))).Select(e => Tail(e.Reason!)));
        Assert.Empty(await Send(new ListAllExceptions(Day, Day), companyId: Database.OtherCompanyId));
    }

    private static DateTime Sql(DateOnly day) => day.ToDateTime(TimeOnly.MinValue);

    private Task Insert(string statement, object parameters) => Execute(Numbers + "\n" + statement, parameters);

    private async Task<string> Export(string code, DateOnly? from = null, DateOnly? to = null) =>
        System.Text.Encoding.UTF8.GetString((await Send(new ExportPurchaseReport(code, from, to, ReportFormat.Csv))).Content);

    /// <summary>Numerele randurilor testului (dupa prefix), in ordinea din fisier.</summary>
    private static List<int> Rows(string csv, string prefix) =>
        [.. Regex.Matches(csv, Regex.Escape(prefix) + @"-(\d+)\b").Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture))];

    private static int Tail(string number) => int.Parse(number[(number.LastIndexOf('-') + 1)..], CultureInfo.InvariantCulture);
}
