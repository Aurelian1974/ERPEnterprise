using Erp.Core.Contracts;
using Erp.Inventory.Application.Costing;
using Erp.Inventory.Application.Items;
using Erp.Inventory.Application.Warehouses;
using Erp.Inventory.Contracts;
using Erp.Inventory.Domain;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Inventory.Tests.Sql;

/// <summary>
/// Costurile adaugate pe SQL Server real (02.05, S3 3.3, 4.2): documentul CA, impartirea intre stoc si iesirile deja facute (decizia 3), lantul
/// transferurilor, portul folosit de Achizitii, valoarea stocului egala cu registrul si ajustarile.
/// </summary>
[Trait("Category", "Integration")]
public sealed class LandedCostIntegrationTests : InventoryTestBase, IClassFixture<InventoryDatabase>
{
    private const long InvoiceId = 9001;

    public LandedCostIntegrationTests(InventoryDatabase database) : base(database) =>
        ExtraServices.Add(s => s.AddSingleton<ISupplierInvoiceCheck>(new OneInvoice(Database.CompanyId)));

    /// <summary>Achizitiile simulate: o singura factura, a firmei curente.</summary>
    private sealed class OneInvoice(int owner) : ISupplierInvoiceCheck
    {
        public Task<bool> ExistsAsync(int companyId, long supplierInvoiceId, CancellationToken ct) =>
            Task.FromResult(companyId == owner && supplierInvoiceId == InvoiceId);
    }

    private static readonly DateOnly Today = BusinessDay.Today(TimeProvider.System);
    private static long nextSource = 700000;

    private async Task<int> NewDepot() =>
        (await Send(new SaveWarehouse(null, Unique("LC-"), "Gestiune", Database.ClujDepotId, WarehouseKind.Depot, ValuationBasis.Cost, null, null, null, null, 1,
            null, WarehousePurpose.Regular, null))).Id;

    private async Task<int> Variant(ValuationMethod method)
    {
        var (item, variants) = await NewItem(Unique("LC"), true, "U");
        await Send(new SaveItemStockSettings(item, null, method, TrackingMode.None, null, null, null, false, null));
        return variants[0];
    }

    private static StockMovementRequest Line(string type, int warehouse, int variant, decimal qty, decimal? cost = null, long? source = null, byte role = 1) =>
        new(source ?? Interlocked.Increment(ref nextSource), role, type, null, warehouse, variant, qty, cost, null, null, null, null, null, null, null);

    private async Task<PostedMovementDto> Post(DateOnly date, params StockMovementRequest[] lines) =>
        (await InTransaction(sp => sp.GetRequiredService<IStockLedger>().PostAsync(new StockPostingRequest(Database.CompanyId, "test", "TEST",
            Interlocked.Increment(ref nextSource), "T", date, date, null, false, lines), Ct))).Movements[0];

    private Task<decimal> Value(int warehouse, int variant) =>
        Query<decimal>("SELECT ISNULL(SUM(CostOnHand), 0) FROM inv.Stock WHERE WarehouseId = @W AND ItemVariantId = @V", new { W = warehouse, V = variant });

    private Task<decimal> Cost(long movement) => Query<decimal>("SELECT CostAmount FROM inv.StockMovement WHERE Id = @Id", new { Id = movement });

    private async Task<LandedCostDto> CreateAndValidate(decimal amount, byte basis, params long[] movements)
    {
        var saved = await Send(new SaveLandedCost(null, Today, null, 1, InvoiceId, null, amount.ToString(System.Globalization.CultureInfo.InvariantCulture), basis, null,
            movements.Select(m => new LandedCostLineInput(m, null)).ToList(), null));
        await Send(new ValidateLandedCost(saved.Id, saved.RowVersion));
        return await Send(new GetLandedCost(saved.Id));
    }

    private async Task AssertLedgerConsistent()
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        Assert.Empty(await Dapper.SqlMapper.QueryAsync(connection, "EXEC inv.usp_Stock_Verify @CompanyId = @C", new { C = Database.CompanyId }));
    }

    /// <summary>
    /// Valoarea stocului văzută de contabilitate, din evenimentele trimise: mișcările și ajustările (la documentul CA, felurile 3 și 4, numai liniile de stoc; la
    /// recalculare și la regularizarea negativului, felurile 1 și 2, toate liniile).
    /// </summary>
    private Task<decimal> Published(int warehouse) => Query<decimal>("""
        SELECT ISNULL(SUM(x.Amount), 0) FROM (
            SELECT m.Amount FROM core.Outbox AS o CROSS APPLY OPENJSON(o.Payload, '$.movements') WITH (WarehouseId int '$.warehouseId', Amount decimal(19,2) '$.costAmount') AS m
            WHERE o.EventType LIKE N'%.MiscareStocValidata' AND m.WarehouseId = @warehouse
            UNION ALL
            SELECT l.Amount FROM core.Outbox AS o
            CROSS APPLY OPENJSON(o.Payload, '$.lines') WITH (WarehouseId int '$.warehouseId', Amount decimal(19,2) '$.amount', TargetKind varchar(10) '$.targetKind') AS l
            WHERE o.EventType LIKE N'%.CostStocAjustat' AND l.WarehouseId = @warehouse
              AND (l.TargetKind = 'Stock' OR JSON_VALUE(o.Payload, '$.adjustmentKind') IN ('1', '2'))) AS x
        """, new { warehouse });

    /// <summary>Valoarea stocului, egală cu registrul și cu ce a primit contabilitatea.</summary>
    private async Task AssertValue(decimal expected, int warehouse, int variant)
    {
        Assert.Equal((expected, expected), (await Value(warehouse, variant), await Published(warehouse)));
        await AssertLedgerConsistent();
    }

    /// <summary>Returul la furnizor, la costul impus al NIR-ului, cu documentul după care îl recunoaște recalcularea.</summary>
    private async Task<long> Return(DateOnly date, int warehouse, int variant, decimal qty, decimal cost, long? document = null, decimal? amount = null) =>
        (await InTransaction(sp => sp.GetRequiredService<IStockLedger>().PostAsync(new StockPostingRequest(Database.CompanyId, "Purchasing", "Purchasing.SupplierReturn",
            document ?? Interlocked.Increment(ref nextSource), "RT", date, date, null, false, [Line("RETURN_TO_SUPPLIER", warehouse, variant, -qty, cost) with { InboundAmount = amount }]),
            Ct))).Movements[0].MovementId;

    private Task Reverse(string module, string type, long document) => InTransaction(sp => sp.GetRequiredService<IStockLedger>().ReverseAsync(
        new StockReversalRequest(Database.CompanyId, module, document, null, Today, type, Interlocked.Increment(ref nextSource), "ST"), Ct));

    /// <summary>Ajustările care schimbă valoarea stocului, scrise pe mișcare.</summary>
    private Task<string> InStock(long movement) => Query<string>("""
        SELECT ISNULL(STRING_AGG(CONVERT(varchar(20), Amount), ' ') WITHIN GROUP (ORDER BY Id), '') FROM inv.CostAdjustment WHERE MovementId = @movement AND InStock = 1
        """, new { movement });

    private Task<int> Recalculate(int warehouse, int variant)
    {
        Permissions.Add(Application.InventoryPermissions.CostRecalculate);
        return Send(new Application.Movements.RecalculateCost(warehouse, null, variant, null));
    }

    /// <summary>Valoarea dată de document (R313), la intrare și la retur, rămâne și după recalculare: 24.000 × 0,833333 ar scoate 19.999,99 din 20.000,00 lei.</summary>
    [Theory]
    [Trait("Criteriu", "R313")]
    [InlineData(ValuationMethod.Fifo)]
    [InlineData(ValuationMethod.WeightedAverage)]
    public async Task The_amount_given_by_the_document_survives_the_recalculation(ValuationMethod method)
    {
        var warehouse = await NewDepot();
        var variant = await Variant(method);
        await Post(Today.AddDays(-3), Line("RECEIPT_PURCHASE", warehouse, variant, 24_000, 0.833333m) with { InboundAmount = 20_000m });
        var back = await Return(Today.AddDays(-2), warehouse, variant, 24_000, 0.833333m, amount: 20_000m);
        await AssertValue(0m, warehouse, variant);

        Assert.Equal(0, await Recalculate(warehouse, variant));
        Assert.Equal((-20_000m, string.Empty), (await Cost(back), await InStock(back)));
        await AssertValue(0m, warehouse, variant);
    }

    /// <summary>
    /// NIR de 10 × 10 lei, retur de 4 la costul NIR-ului (−40), apoi reduceri de 50 și de 10. Pe straturi, bucățile returnate ies din stratul redus, iar diferența până la 40
    /// e ajustare: 100 − 50 − 40 + 20 = 30, apoi 100 − 60 − 40 + 24 = 24. La CMP returul scade 40 din medie, deci rămân 10, apoi 0. Ajustarea se înlocuiește, nu se adună.
    /// </summary>
    [Theory]
    [Trait("Criteriu", "02.05-S3-A6")]
    [InlineData(ValuationMethod.Fifo, 30, 24, "24.00")]
    [InlineData(ValuationMethod.Lifo, 30, 24, "24.00")]
    [InlineData(ValuationMethod.WeightedAverage, 10, 0, "")]
    public async Task A_correction_after_a_return_to_the_supplier_reaches_the_accounts_and_replaces_the_adjustment_of_the_return(ValuationMethod method, int first, int second,
        string adjustment)
    {
        var warehouse = await NewDepot();
        var variant = await Variant(method);
        var receipt = await Post(Today.AddDays(-3), Line("RECEIPT_PURCHASE", warehouse, variant, 10, 10));
        var back = await Return(Today.AddDays(-2), warehouse, variant, 4, 10);
        await AssertValue(60m, warehouse, variant);

        await CreateAndValidate(-50m, 2, receipt.MovementId);
        await AssertValue(first, warehouse, variant);
        var document = await CreateAndValidate(-10m, 2, receipt.MovementId);
        await AssertValue(second, warehouse, variant);
        Assert.Equal((second - first, -10m - (second - first)), (LandedCostService.Parse(document.StockAmount), LandedCostService.Parse(document.ExpenseAmount)));
        Assert.Equal((-40m, adjustment), (await Cost(back), await InStock(back)));

        Assert.Equal(0, await Recalculate(warehouse, variant));
        Assert.Equal(adjustment, await InStock(back));
        await AssertValue(second, warehouse, variant);
    }

    /// <summary>Marfa ieșită toată, 6 bucăți vândute și 4 returnate: reducerea de 50 trece întreagă pe ieșiri, 30 pe vânzare și 20 pe retur, iar stocul rămâne zero.</summary>
    [Theory]
    [Trait("Criteriu", "02.05-S3-A6")]
    [InlineData(ValuationMethod.Fifo)]
    [InlineData(ValuationMethod.WeightedAverage)]
    public async Task A_correction_on_goods_sold_and_returned_goes_entirely_to_the_issues(ValuationMethod method)
    {
        var warehouse = await NewDepot();
        var variant = await Variant(method);
        var receipt = await Post(Today.AddDays(-3), Line("RECEIPT_PURCHASE", warehouse, variant, 10, 10));
        var sale = await Post(Today.AddDays(-2), Line("ISSUE_SALE", warehouse, variant, -6));
        var back = await Return(Today.AddDays(-1), warehouse, variant, 4, 10);

        var document = await CreateAndValidate(-50m, 2, receipt.MovementId);

        Assert.Equal(("0.00", "-50.00"), (document.StockAmount, document.ExpenseAmount));
        Assert.Equal((-30m, "20.00"), (await Cost(sale.MovementId), await InStock(back)));
        await AssertValue(0m, warehouse, variant);
    }

    /// <summary>
    /// Returul stornat după o reducere: marfa revine la costul ei de acum, 10 × 5 lei, iar ce trecuse pe cheltuială cu returul se întoarce, în stoc, în straturi și în
    /// contabilitate. O reducere de după stornare cade pe toate cele 10 bucăți.
    /// </summary>
    [Theory]
    [Trait("Criteriu", "02.05-S3-3.2")]
    [InlineData(ValuationMethod.Fifo)]
    [InlineData(ValuationMethod.WeightedAverage)]
    public async Task A_reversed_return_takes_back_its_adjustment(ValuationMethod method)
    {
        var warehouse = await NewDepot();
        var variant = await Variant(method);
        var receipt = await Post(Today.AddDays(-3), Line("RECEIPT_PURCHASE", warehouse, variant, 10, 10));
        var document = Interlocked.Increment(ref nextSource);
        await Return(Today.AddDays(-2), warehouse, variant, 4, 10, document);
        await CreateAndValidate(-50m, 2, receipt.MovementId);

        await Reverse("Purchasing", "Purchasing.SupplierReturn", document);

        await AssertValue(50m, warehouse, variant);
        Assert.Equal(0, await Recalculate(warehouse, variant));
        await CreateAndValidate(-10m, 2, receipt.MovementId);
        await AssertValue(40m, warehouse, variant);
        if (method == ValuationMethod.Fifo)
        {
            Assert.Equal((10m, 40m), await Query<(decimal, decimal)>("""
                SELECT SUM(QtyRemaining), SUM(ValueRemaining) FROM inv.CostLayer WHERE WarehouseId = @warehouse AND ItemVariantId = @variant
                """, new { warehouse, variant }));
        }
    }

    /// <summary>
    /// Vânzarea pe minus: 10 bucăți la 10, vânzare de 12, apoi 10 la 12; cele 2 pe minus se regularizează cu −4, deci rămân 8 × 12 = 96. Costul adăugat de 50 duce bucata la
    /// 17 (8 × 17 = 136, regularizarea −14), iar reducerea de 20 la 10 (80, fără regularizare). Vânzarea stornată se întoarce cu regularizarea ei: rămâne costul recepțiilor.
    /// </summary>
    [Theory]
    [Trait("Criteriu", "02.05-S3-A6")]
    [InlineData(ValuationMethod.Fifo, 50, 136, "-14.00")]
    [InlineData(ValuationMethod.Fifo, -20, 80, "")]
    [InlineData(ValuationMethod.WeightedAverage, 50, 136, "-14.00")]
    [InlineData(ValuationMethod.WeightedAverage, -20, 80, "")]
    public async Task A_correction_on_goods_that_covered_a_negative_stock_publishes_the_change_of_the_regularization(ValuationMethod method, int amount, int value,
        string regularization)
    {
        var warehouse = await NewDepot();
        var variant = await Variant(method);
        await Post(Today.AddDays(-4), Line("RECEIPT_PURCHASE", warehouse, variant, 10, 10));
        var document = Interlocked.Increment(ref nextSource);
        var sale = await Sell(Today.AddDays(-3), warehouse, variant, 12, document);
        var receipt = await Post(Today.AddDays(-2), Line("RECEIPT_PURCHASE", warehouse, variant, 10, 12));
        await AssertValue(96m, warehouse, variant);

        await CreateAndValidate(amount, 2, receipt.MovementId);

        Assert.Equal((-120m, regularization), (await Cost(sale), await InStock(sale)));
        await AssertValue(value, warehouse, variant);

        await Reverse("test", "TEST", document);
        await AssertValue(220m + amount, warehouse, variant);
        Assert.Equal(0, await Recalculate(warehouse, variant));
    }

    /// <summary>
    /// Două perioade pe minus, fiecare acoperită de o recepție mai scumpă: 10 × 10, vânzare de 12, 10 × 12 (−4), vânzare de 10, 10 × 15 (−6), deci rămân 8 × 15 = 120.
    /// Fiecare regularizare stă pe ieșirea ei încă de la înregistrare, așa că refacerea nu are nimic de schimbat și nu mută nimic între documente.
    /// </summary>
    [Theory]
    [Trait("Criteriu", "02.05-S3-A7")]
    [InlineData(ValuationMethod.Fifo)]
    [InlineData(ValuationMethod.WeightedAverage)]
    public async Task Each_negative_issue_keeps_its_own_regularization_from_posting_and_recalculation_changes_nothing(ValuationMethod method)
    {
        var warehouse = await NewDepot();
        var variant = await Variant(method);
        var (first, second) = await NegativeTwice(warehouse, variant);
        await AssertValue(120m, warehouse, variant);
        Assert.Equal(("-4.00", "-6.00"), (await InStock(first), await InStock(second)));
        Assert.Equal("-4.00 -6.00", await Query<string>("""
            SELECT STRING_AGG(CONVERT(varchar(20), l.Amount), ' ') WITHIN GROUP (ORDER BY l.Movement)
            FROM core.Outbox AS o CROSS APPLY OPENJSON(o.Payload, '$.lines') WITH (Movement bigint '$.sourceMovementId', Amount decimal(19,2) '$.amount') AS l
            WHERE o.EventType LIKE N'%.CostStocAjustat' AND l.Movement IN (@first, @second)
            """, new { first, second }));

        Assert.Equal(0, await Recalculate(warehouse, variant));
        Assert.Equal(("-4.00", "-6.00"), (await InStock(first), await InStock(second)));
        await AssertValue(120m, warehouse, variant);
    }

    private async Task<(long First, long Second)> NegativeTwice(int warehouse, int variant)
    {
        await Post(Today.AddDays(-6), Line("RECEIPT_PURCHASE", warehouse, variant, 10, 10));
        var first = await Sell(Today.AddDays(-5), warehouse, variant, 12);
        await Post(Today.AddDays(-4), Line("RECEIPT_PURCHASE", warehouse, variant, 10, 12));
        var second = await Sell(Today.AddDays(-3), warehouse, variant, 10);
        await Post(Today.AddDays(-2), Line("RECEIPT_PURCHASE", warehouse, variant, 10, 15));
        return (first, second);
    }

    /// <summary>Vânzarea, și pe minus.</summary>
    private async Task<long> Sell(DateOnly date, int warehouse, int variant, decimal qty, long? document = null) =>
        (await InTransaction(sp => sp.GetRequiredService<IStockLedger>().PostAsync(new StockPostingRequest(Database.CompanyId, "test", "TEST",
            document ?? Interlocked.Increment(ref nextSource), "T", date, date, null, true, [Line("ISSUE_SALE", warehouse, variant, -qty)]), Ct))).Movements[0].MovementId;

    /// <summary>
    /// Cheia ajunsă pe minus la FIFO și trecută apoi la CMP: regularizarea stă tot pe vânzare, la înregistrare și la refacere, care nu are deci nimic de schimbat, iar
    /// stornarea vânzării o ia înapoi: 100 + 120.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.05-S3-A7")]
    public async Task A_negative_issue_keeps_its_regularization_after_the_valuation_method_changes()
    {
        var warehouse = await NewDepot();
        var variant = await Variant(ValuationMethod.Fifo);
        var month = new DateOnly(Today.Year, Today.Month, 1);
        await Post(month.AddDays(-2), Line("RECEIPT_PURCHASE", warehouse, variant, 10, 10));
        var document = Interlocked.Increment(ref nextSource);
        var sale = await Sell(month.AddDays(-1), warehouse, variant, 12, document);
        var item = await Query<int>("SELECT ItemId FROM core.ItemVariant WHERE Id = @variant", new { variant });
        var change = await Send(new SaveValuationChange(null, ValuationMethod.WeightedAverage, month, "Decizia administratorului.", [item], null));
        await Send(new ValidateValuationChange(change.Id, change.RowVersion));
        await Post(Today, Line("RECEIPT_PURCHASE", warehouse, variant, 10, 12));
        await AssertValue(96m, warehouse, variant);
        Assert.Equal("-4.00", await InStock(sale));

        Assert.Equal(0, await Recalculate(warehouse, variant));
        Assert.Equal("-4.00", await InStock(sale));

        await Reverse("test", "TEST", document);
        await AssertValue(220m, warehouse, variant);
    }

    /// <summary>Vânzarea pe minus, acoperită de o recepție și apoi stornată, fără nicio refacere între ele: rămâne costul celor două recepții, 100 + 120.</summary>
    [Theory]
    [Trait("Criteriu", "02.05-S3-3.2")]
    [InlineData(ValuationMethod.Fifo)]
    [InlineData(ValuationMethod.WeightedAverage)]
    public async Task A_reversed_negative_issue_takes_back_its_regularization_without_a_recalculation(ValuationMethod method)
    {
        var warehouse = await NewDepot();
        var variant = await Variant(method);
        await Post(Today.AddDays(-4), Line("RECEIPT_PURCHASE", warehouse, variant, 10, 10));
        var document = Interlocked.Increment(ref nextSource);
        await Sell(Today.AddDays(-3), warehouse, variant, 12, document);
        await Post(Today.AddDays(-2), Line("RECEIPT_PURCHASE", warehouse, variant, 10, 12));

        await Reverse("test", "TEST", document);

        await AssertValue(220m, warehouse, variant);
        Assert.Equal(0, await Recalculate(warehouse, variant));
    }

    /// <summary>Recepția cu dată anterioară, la 7 lei, schimbă stratul din care iese returul: ajustarea de 12 se publică pe documentul returului.</summary>
    [Fact]
    [Trait("Criteriu", "02.05-S3-A5")]
    public async Task A_backdated_receipt_publishes_the_new_adjustment_of_the_return()
    {
        var warehouse = await NewDepot();
        var variant = await Variant(ValuationMethod.Fifo);
        await Post(Today.AddDays(-3), Line("RECEIPT_PURCHASE", warehouse, variant, 10, 10));
        var back = await Return(Today.AddDays(-2), warehouse, variant, 4, 10);

        await Post(Today.AddDays(-5), Line("RECEIPT_PURCHASE", warehouse, variant, 10, 7));

        Assert.Equal((-40m, "12.00"), (await Cost(back), await InStock(back)));
        await AssertValue(142m, warehouse, variant);
    }

    /// <summary>
    /// Ajustările scrise înainte de R212: a returului de mai multe ori, de un document CA sau de o refacere de mai târziu care n-a trimis nimic în contabilitate, iar
    /// regularizările de la CMP fără ieșirea lor. După migrare rămâne pe retur numai cea de la înregistrare, fiecare regularizare stă pe ieșirea ei, lunile construite cu
    /// ce s-a scos se refac, iar refacerea cheilor din coadă trimite diferențele: contabilitatea ajunge la valoarea stocului.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.05-S3-A5")]
    public async Task The_migration_keeps_the_published_adjustments_links_them_to_their_issues_and_queues_the_keys()
    {
        var warehouse = await NewDepot();
        async Task<int> Fifo() => await Variant(ValuationMethod.Fifo);
        var (doubled, corrected, late, average) = (await Fifo(), await Fifo(), await Fifo(), await Variant(ValuationMethod.WeightedAverage));
        await Post(Today.AddDays(-5), Line("RECEIPT_PURCHASE", warehouse, doubled, 10, 7), Line("RECEIPT_PURCHASE", warehouse, corrected, 10, 10));
        await Post(Today.AddDays(-4), Line("RECEIPT_PURCHASE", warehouse, doubled, 10, 10), Line("RECEIPT_PURCHASE", warehouse, late, 10, 10));
        var first = await Return(Today.AddDays(-3), warehouse, doubled, 4, 10);
        var second = await Return(Today.AddDays(-3), warehouse, corrected, 4, 10);
        const string copy = """
            INSERT INTO inv.CostAdjustment (CompanyId, WarehouseId, ItemVariantId, MovementId, Kind, InStock, Amount, AccountingDate, SourceDocumentType, SourceDocumentId, CreatedBy)
            SELECT CompanyId, WarehouseId, ItemVariantId, Id, 1, 1, @amount, @date, @type, 1, 1 FROM inv.StockMovement WHERE Id = @movement
            """;
        await Execute(copy, new { amount = 12m, type = "Purchasing.SupplierReturn", movement = first, date = Today.AddDays(-3) });
        await Execute(copy, new { amount = 12m, type = "CA", movement = first, date = Today });
        await Execute(copy, new { amount = 20m, type = "CA", movement = second, date = Today });
        Assert.Equal(("12.00 12.00 12.00", "20.00"), (await InStock(first), await InStock(second)));

        // Returul la costul NIR-ului nu avea ajustare; a scris-o, fără să o trimită, refacerea de după o recepție cu dată anterioară.
        var third = await Return(Today.AddDays(-3), warehouse, late, 4, 10);
        await Post(Today.AddDays(-5), Line("RECEIPT_PURCHASE", warehouse, late, 10, 7));
        await Execute("""
            UPDATE inv.CostAdjustment SET CreatedAt = DATEADD(day, 1, CreatedAt) WHERE MovementId = @third;
            DELETE FROM core.Outbox WHERE EventType LIKE N'%.CostStocAjustat' AND Payload LIKE CONCAT(N'%"sourceMovementId":', @third, N',%');
            """, new { third });
        Assert.Equal("12.00", await InStock(third));

        var (negative, again) = await NegativeTwice(warehouse, average);
        await Execute("""
            ALTER TABLE inv.CostAdjustment DROP CONSTRAINT CK_CostAdjustment_InStockMovement;
            UPDATE inv.CostAdjustment SET MovementId = NULL WHERE MovementId IN (@negative, @again) AND InStock = 1;
            """, new { negative, again });
        Assert.Equal((142m + 60m + 142m + 120m, 130m + 142m + 60m + 120m), (await Query<decimal>(
            "SELECT SUM(CostOnHand) FROM inv.Stock WHERE WarehouseId = @warehouse", new { warehouse }), await Published(warehouse)));
        // Luna construită cu ajustările dublate; cea dinaintea lor rămâne bună. O cheie e deja în coadă, de la o dată mai nouă decât a returului.
        await Execute("""
            INSERT INTO inv.CostRecalcQueue (CompanyId, WarehouseId, ItemVariantId, FromDate) VALUES (@company, @warehouse, @doubled, @today);
            DELETE FROM inv.StockMonthlyBalance WHERE CompanyId = @company; DELETE FROM inv.StockMonthlyPeriod WHERE CompanyId = @company;
            INSERT INTO inv.StockMonthlyPeriod (CompanyId, PeriodEnd, BuiltAt, BuiltBy) VALUES (@company, @before, SYSUTCDATETIME(), 1), (@company, @current, SYSUTCDATETIME(), 1);
            """, new { company = Database.CompanyId, before = EndOfMonth(Today.AddDays(-3).AddMonths(-1)), current = EndOfMonth(Today), warehouse, doubled, today = Today });

        await Execute(await File.ReadAllTextAsync(Path.Combine(TestPaths.RepositoryRoot(), "src", "Modules", "Inventory", "Erp.Inventory.Infrastructure", "Database", "Migrations",
            "2026.12.310_CostAdjustment_InStockPerMovement.sql"), Ct));

        Assert.Equal(("12.00", "", ""), (await InStock(first), await InStock(second), await InStock(third)));
        Assert.Equal(("-4.00", "-6.00"), (await InStock(negative), await InStock(again)));
        Assert.Equal("0 1", await Query<string>("""
            SELECT STRING_AGG(CONVERT(varchar(1), IsStale), ' ') WITHIN GROUP (ORDER BY PeriodEnd) FROM inv.StockMonthlyPeriod WHERE CompanyId = @company
            """, new { company = Database.CompanyId }));
        Assert.Equal(3, await Query<int>("SELECT COUNT(*) FROM inv.CostRecalcQueue WHERE WarehouseId = @warehouse AND FromDate = @returned",
            new { warehouse, returned = Today.AddDays(-3) }));
        Assert.Equal((0, 0, 1, 0), (await Recalculate(warehouse, doubled), await Recalculate(warehouse, corrected), await Recalculate(warehouse, late),
            await Recalculate(warehouse, average)));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM inv.CostRecalcQueue WHERE WarehouseId = @warehouse", new { warehouse }));
        Assert.Equal((142m, 60m, 142m, 120m, 464m), (await Value(warehouse, doubled), await Value(warehouse, corrected), await Value(warehouse, late),
            await Value(warehouse, average), await Published(warehouse)));
        await AssertLedgerConsistent();
        await Execute("DELETE FROM inv.StockMonthlyPeriod WHERE CompanyId = @company", new { company = Database.CompanyId });
    }

    private static DateOnly EndOfMonth(DateOnly day) => new(day.Year, day.Month, DateTime.DaysInMonth(day.Year, day.Month));

    [Theory]
    [Trait("Criteriu", "02.05-S3-A6")]
    [InlineData(ValuationMethod.Fifo)]
    [InlineData(ValuationMethod.Lifo)]
    [InlineData(ValuationMethod.WeightedAverage)]
    public async Task An_added_cost_on_a_receipt_sold_40_percent_goes_60_percent_to_stock_and_40_percent_to_the_issue(ValuationMethod method)
    {
        var warehouse = await NewDepot();
        var variant = await Variant(method);
        var receipt = await Post(Today.AddDays(-3), Line("RECEIPT_PURCHASE", warehouse, variant, 100, 50));
        var issue = await Post(Today.AddDays(-1), Line("ISSUE_SALE", warehouse, variant, -40));
        Assert.Equal(-2000m, issue.CostAmount);

        var document = await CreateAndValidate(1840m, 1, receipt.MovementId);

        Assert.Equal((byte)2, document.Status);
        Assert.NotNull(document.Number);
        Assert.Equal(("1104.00", "736.00"), (document.StockAmount, document.ExpenseAmount));
        Assert.Equal(6840m, await Cost(receipt.MovementId));
        Assert.Equal(-2736m, await Cost(issue.MovementId));
        await AssertValue(4104m, warehouse, variant);
        Assert.Equal(1840m, await Query<decimal>("""
            SELECT SUM(Amount) FROM inv.CostAdjustment WHERE SourceDocumentType = 'CA' AND SourceDocumentId = @Id AND Kind = 3 AND MovementId = @M
            """, new { document.Id, M = receipt.MovementId }));
        Assert.Equal(1, await Query<int>("""
            SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%CostStocAjustat%' AND Payload LIKE @Doc AND Payload LIKE N'%"targetKind":"Expense"%'
            """, new { Doc = $"%\"sourceDocumentType\":\"CA\",\"sourceDocumentId\":{document.Id},%" }));
        await AssertLedgerConsistent();

        // O recalculare ulterioara nu mai schimba nimic: costul adaugat e acum in valoarea receptiei.
        Permissions.Add(Application.InventoryPermissions.CostRecalculate);
        Assert.Equal(0, await Send(new Application.Movements.RecalculateCost(warehouse, null, variant, null)));
    }

    [Fact]
    [Trait("Criteriu", "02.05-S3-4.5")]
    public async Task An_added_cost_follows_the_goods_through_a_transfer()
    {
        var a = await NewDepot();
        var b = await NewDepot();
        var variant = await Variant(ValuationMethod.Fifo);
        var receipt = await Post(Today.AddDays(-4), Line("RECEIPT_PURCHASE", a, variant, 10, 10));
        await Transfer(Today.AddDays(-3), a, b, variant, 4);
        await Post(Today.AddDays(-2), Line("ISSUE_SALE", b, variant, -1));

        var document = await CreateAndValidate(100m, 2, receipt.MovementId);

        Assert.Equal(("90.00", "10.00"), (document.StockAmount, document.ExpenseAmount));
        await AssertValue(120m, a, variant);
        await AssertValue(60m, b, variant);

        var transferIn = await Query<long>("SELECT Id FROM inv.StockMovement WHERE WarehouseId = @W AND ItemVariantId = @V AND QtyBase > 0", new { W = b, V = variant });
        var refused = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveLandedCost(null, Today, null, 1, null, null, "5.00", 1, null,
            [new LandedCostLineInput(transferIn, null)], null)));
        Assert.Equal("INV_LANDED_COST_TARGET_INVALID", refused.Code);

        // Factura care nu e a firmei (portul Achizitiilor) e refuzata, la fel si cand modulul Achizitii nu raspunde (SP-25, R115).
        SaveLandedCost WithInvoice(long invoice) => new(null, Today, null, 1, invoice, null, "5.00", 1, null, [new LandedCostLineInput(transferIn, null)], null);
        Assert.Equal("INV_INVALID_REFERENCE", (await Assert.ThrowsAsync<ErpException>(() => Send(WithInvoice(InvoiceId + 1)))).Code);
        ExtraServices.Clear();
        Assert.Equal("INV_INVALID_REFERENCE", (await Assert.ThrowsAsync<ErpException>(() => Send(WithInvoice(InvoiceId)))).Code);
    }

    /// <summary>
    /// O reducere pe două recepții, câte 10 × 10 în fiecare gestiune, cu 4 bucăți mutate din a doua în prima: cheia primei gestiuni se reface de două ori (ținta ei, apoi
    /// intrarea din transfer), dar reducerea ei de 20 intră o singură dată. Rămân 6 × 8 = 48 și 80 + 4 × 8 = 112, din care s-au vândut 2 bucăți; vânzarea, al cărei cost
    /// se schimbă la CMP la fiecare refacere, are o singură linie în eveniment.
    /// </summary>
    [Theory]
    [Trait("Criteriu", "02.05-S3-A6")]
    [InlineData(ValuationMethod.Fifo)]
    [InlineData(ValuationMethod.WeightedAverage)]
    public async Task A_correction_enters_a_receipt_once_when_its_key_also_receives_corrected_goods_by_transfer(ValuationMethod method)
    {
        var (to, from) = (await NewDepot(), await NewDepot());
        var variant = await Variant(method);
        var receivedTo = await Post(Today.AddDays(-5), Line("RECEIPT_PURCHASE", to, variant, 10, 10));
        var receivedFrom = await Post(Today.AddDays(-4), Line("RECEIPT_PURCHASE", from, variant, 10, 10));
        await Transfer(Today.AddDays(-3), from, to, variant, 4);
        var sale = await Sell(Today.AddDays(-2), to, variant, 2);

        var document = await CreateAndValidate(-40m, 2, receivedTo.MovementId, receivedFrom.MovementId);

        Assert.Equal(("-36.00", "-4.00"), (document.StockAmount, document.ExpenseAmount));
        Assert.Equal((80m, 80m, -16m), (await Cost(receivedTo.MovementId), await Cost(receivedFrom.MovementId), await Cost(sale)));
        Assert.Equal("-4.00", await Query<string>("""
            SELECT STRING_AGG(CONVERT(varchar(20), l.Amount), ' ')
            FROM core.Outbox AS o CROSS APPLY OPENJSON(o.Payload, '$.lines') WITH (Movement bigint '$.sourceMovementId', Amount decimal(19,2) '$.amount') AS l
            WHERE o.EventType LIKE N'%.CostStocAjustat' AND l.Movement = @sale
            """, new { sale }));
        await AssertValue(96m, to, variant);
        await AssertValue(48m, from, variant);
    }

    /// <summary>Marfa dusă în altă gestiune și adusă înapoi: cheile se refac una pe alta, iar reducerea de 50 intră o singură dată, apoi lanțul se oprește.</summary>
    [Theory]
    [Trait("Criteriu", "02.05-S3-A6")]
    [InlineData(ValuationMethod.Fifo)]
    [InlineData(ValuationMethod.WeightedAverage)]
    public async Task A_correction_enters_a_receipt_once_when_the_goods_came_back_by_transfer(ValuationMethod method)
    {
        var (home, away) = (await NewDepot(), await NewDepot());
        var variant = await Variant(method);
        var receipt = await Post(Today.AddDays(-5), Line("RECEIPT_PURCHASE", home, variant, 10, 10));
        await Transfer(Today.AddDays(-4), home, away, variant, 4);
        await Transfer(Today.AddDays(-3), away, home, variant, 4);

        var document = await CreateAndValidate(-50m, 2, receipt.MovementId);

        Assert.Equal(("-50.00", "0.00", 50m), (document.StockAmount, document.ExpenseAmount, await Cost(receipt.MovementId)));
        await AssertValue(50m, home, variant);
        await AssertValue(0m, away, variant);
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM inv.CostRecalcQueue WHERE WarehouseId IN (@home, @away)", new { home, away }));
    }

    /// <summary>
    /// Reducerea unei facturi cu 60 de articole, toate în stoc: fiecare recepție primește partea ei, 10 × 10 − 10 = 90, fără nimic pe cheltuială și fără chei rămase în
    /// coadă. Limita de 50 de pași e numai a lanțului transferurilor.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.05-S3-A6")]
    public async Task A_correction_reaches_every_receipt_of_a_document_with_more_items_than_the_chain_limit()
    {
        var warehouse = await NewDepot();
        var lines = new List<StockMovementRequest>();
        for (var i = 0; i < Application.Movements.CostRecalculator.ChainLimit + 10; i++)
        {
            lines.Add(Line("RECEIPT_PURCHASE", warehouse, await Variant(i % 2 == 0 ? ValuationMethod.Fifo : ValuationMethod.WeightedAverage), 10, 10));
        }

        var receipts = (await InTransaction(sp => sp.GetRequiredService<IStockLedger>().PostAsync(new StockPostingRequest(Database.CompanyId, "test", "TEST",
            Interlocked.Increment(ref nextSource), "T", Today.AddDays(-1), Today.AddDays(-1), null, false, lines), Ct))).Movements;

        var document = await CreateAndValidate(-600m, 2, [.. receipts.Select(r => r.MovementId)]);

        Assert.Equal(("-600.00", "0.00"), (document.StockAmount, document.ExpenseAmount));
        Assert.Equal((60, 90m, 90m), await Query<(int, decimal, decimal)>(
            "SELECT COUNT(*), MIN(CostOnHand), MAX(CostOnHand) FROM inv.Stock WHERE WarehouseId = @warehouse", new { warehouse }));
        Assert.Equal((5400m, 0), (await Published(warehouse), await Query<int>("SELECT COUNT(*) FROM inv.CostRecalcQueue WHERE WarehouseId = @warehouse", new { warehouse })));
        await AssertLedgerConsistent();
    }

    /// <summary>
    /// Marfa plimbată de 30 de ori între două gestiuni: lanțul se oprește la 50 de pași, iar restul rămâne în coadă. Registrul și contabilitatea sunt egale și atunci, pe
    /// fiecare gestiune, și după ce coada se golește. La FIFO (toată marfa) ultimul transfer are numai ieșirea refăcută; la CMP (9 din 10 bucăți) fiecare refacere schimbă
    /// toate transferurile câte puțin, deci la oprire intrarea unui transfer nu mai are valoarea ieșirii lui.
    /// </summary>
    [Theory]
    [Trait("Criteriu", "02.05-S3-A6")]
    [InlineData(ValuationMethod.Fifo, 10)]
    [InlineData(ValuationMethod.WeightedAverage, 9)]
    public async Task A_correction_stopped_at_the_chain_limit_is_finished_by_the_queue_with_the_accounts_equal_to_the_stock(ValuationMethod method, int moved)
    {
        var (home, away) = (await NewDepot(), await NewDepot());
        var variant = await Variant(method);
        var receipt = await Post(Today.AddDays(-5), Line("RECEIPT_PURCHASE", home, variant, 10, 10));
        for (var i = 0; i < 30; i++)
        {
            await Transfer(Today.AddDays(-4), home, away, variant, moved);
            await Transfer(Today.AddDays(-4), away, home, variant, moved);
        }

        Task<int> Queued() => Query<int>("SELECT COUNT(*) FROM inv.CostRecalcQueue WHERE WarehouseId IN (@home, @away)", new { home, away });
        await CreateAndValidate(-50m, 2, receipt.MovementId);

        Assert.NotEqual(0, await Queued());
        await AssertValue(await Value(home, variant), home, variant);
        await AssertValue(await Value(away, variant), away, variant);

        for (var i = 0; i < 5 && await Queued() > 0; i++)
        {
            await Recalculate(home, variant);
            await Recalculate(away, variant);
        }

        Assert.Equal(0, await Queued());
        await AssertValue(50m, home, variant);
        await AssertValue(0m, away, variant);
        Assert.Equal(0m, await Query<decimal>("""
            SELECT SUM(CASE WHEN JSON_VALUE(o.Payload, '$.adjustmentKind') = '1' THEN -l.Amount ELSE l.Amount END)
            FROM core.Outbox AS o
            CROSS APPLY OPENJSON(o.Payload, '$.lines') WITH (WarehouseId int '$.warehouseId', Amount decimal(19,2) '$.amount', TargetKind varchar(10) '$.targetKind') AS l
            WHERE o.EventType LIKE N'%.CostStocAjustat' AND l.WarehouseId IN (@home, @away) AND l.TargetKind = 'Expense'
            """, new { home, away }));
    }

    private async Task Transfer(DateOnly date, int from, int to, int variant, decimal qty)
    {
        var line = Interlocked.Increment(ref nextSource);
        await Post(date, Line("TRANSFER_OUT", from, variant, -qty, source: line), Line("TRANSFER_IN", to, variant, qty, source: line, role: 2));
    }

    [Fact]
    [Trait("Criteriu", "02.05-S3-4.2")]
    public async Task Purchasing_creates_the_document_through_the_port_by_receipt_lines()
    {
        var warehouse = await NewDepot();
        var variant = await Variant(ValuationMethod.Fifo);
        var first = Line("RECEIPT_PURCHASE", warehouse, variant, 30, 10);
        var second = Line("RECEIPT_PURCHASE", warehouse, variant, 10, 10);
        await Post(Today.AddDays(-2), first, second);

        var noWeight = await Assert.ThrowsAsync<ErpException>(() => InTransaction(sp => sp.GetRequiredService<IStockLedger>().AdjustInboundCostAsync(
            new InboundCostAdjustmentRequest(Database.CompanyId, InboundCostSourceKind.ServiceInvoice, 77, Today, 200m, AllocationBasis.Weight,
                [new InboundCostTarget("test", first.SourceLineId, null)], false), Ct)));
        Assert.Equal(Erp.Inventory.Domain.Costing.LandedCostAllocator.BasisMissing, noWeight.Code);

        var id = await InTransaction(sp => sp.GetRequiredService<IStockLedger>().AdjustInboundCostAsync(new InboundCostAdjustmentRequest(Database.CompanyId,
            InboundCostSourceKind.ServiceInvoice, 77, Today, 200m, AllocationBasis.Quantity,
            [new InboundCostTarget("test", first.SourceLineId, null), new InboundCostTarget("test", second.SourceLineId, null)], true), Ct));

        var document = await Send(new GetLandedCost(id));
        Assert.Equal((byte)2, document.Status);
        Assert.Equal(["150.00", "50.00"], document.Lines.Select(l => l.AllocatedAmount));
        Assert.Equal(600m, await Value(warehouse, variant));
        await AssertLedgerConsistent();
    }

    /// <summary>
    /// Corectiile manuale ale unui document (R212): doua pe aceeasi linie de receptie se aduna, cele care se compenseaza intre linii fac doua documente (suma unui
    /// document nu poate fi 0), iar stornarea le intoarce exact pe aceleasi intrari.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.05-S3-4.2")]
    public async Task Manual_corrections_are_merged_per_receipt_line_split_when_they_cancel_out_and_taken_back_on_reversal()
    {
        var warehouse = await NewDepot();
        var variant = await Variant(ValuationMethod.Fifo);
        var first = Line("RECEIPT_PURCHASE", warehouse, variant, 10, 10);
        var second = Line("RECEIPT_PURCHASE", warehouse, variant, 10, 10);
        var a = await Post(Today.AddDays(-2), first);
        var b = await Post(Today.AddDays(-2), second);
        var invoice = Interlocked.Increment(ref nextSource);
        var reversal = Interlocked.Increment(ref nextSource);
        Task<int> Adjust(params (long Source, decimal Amount)[] targets) => InTransaction(sp => sp.GetRequiredService<IStockLedger>().AdjustInboundCostAsync(
            new InboundCostAdjustmentRequest(Database.CompanyId, InboundCostSourceKind.RebateAfterReceipt, invoice, Today, targets.Sum(t => t.Amount), AllocationBasis.Manual,
                [.. targets.Select(t => new InboundCostTarget("test", t.Source, t.Amount))], true), Ct));
        Task<string> Documents(long id) => Query<string>("""
            SELECT STRING_AGG(CONVERT(varchar(20), Amount), ' ') WITHIN GROUP (ORDER BY Id) FROM inv.LandedCost WHERE SupplierInvoiceId = @id AND [Status] = 2
            """, new { id });

        await Adjust((first.SourceLineId, -3m), (first.SourceLineId, -2m));
        Assert.Equal((95m, 100m), (await Cost(a.MovementId), await Cost(b.MovementId)));
        Assert.Equal(0, await Adjust((first.SourceLineId, 4m), (first.SourceLineId, -4m)));
        Assert.NotEqual(0, await Adjust((first.SourceLineId, 7m), (second.SourceLineId, -7m)));
        Assert.Equal((102m, 93m), (await Cost(a.MovementId), await Cost(b.MovementId)));
        Assert.Equal("-5.00 7.00 -7.00", await Documents(invoice));

        // Suma 0 pe alta baza de repartizare sau cu o tinta fara suma nu se imparte pe semne: o refuza documentul CA, ca inainte.
        foreach (var (basis, amount) in new (AllocationBasis, decimal?)[] { (AllocationBasis.Quantity, null), (AllocationBasis.Manual, null) })
        {
            var refused = await Assert.ThrowsAsync<SqlException>(() => InTransaction(sp => sp.GetRequiredService<IStockLedger>().AdjustInboundCostAsync(
                new InboundCostAdjustmentRequest(Database.CompanyId, InboundCostSourceKind.ServiceInvoice, invoice, Today, 0m, basis,
                    [new InboundCostTarget("test", first.SourceLineId, amount)], true), Ct)));
            Assert.Equal(547, refused.Number);
            Assert.Contains("CK_LandedCost_Amount", refused.Message, StringComparison.Ordinal);
        }

        // Costul de acum, după linia sursă; o linie fără intrare e refuzată.
        Task<IReadOnlyDictionary<long, decimal>> Costs(params long[] lines) =>
            InTransaction(sp => sp.GetRequiredService<IStockLedger>().InboundCostsAsync(Database.CompanyId, "test", lines, Ct));
        Assert.Equal([(first.SourceLineId, 102m), (second.SourceLineId, 93m)],
            (await Costs(first.SourceLineId, second.SourceLineId)).OrderBy(c => c.Key).Select(c => (c.Key, c.Value)));
        Assert.Equal("INV_LANDED_COST_TARGET_INVALID", (await Assert.ThrowsAsync<ErpException>(() => Costs(-1))).Code);
        Assert.Equal("-5.00 7.00 -7.00", await Documents(invoice));

        await InTransaction(sp => sp.GetRequiredService<IStockLedger>().ReverseInboundCostAsync(
            new InboundCostReversalRequest(Database.CompanyId, InboundCostSourceKind.RebateAfterReceipt, invoice, reversal, Today), Ct));
        Assert.Equal((100m, 100m), (await Cost(a.MovementId), await Cost(b.MovementId)));
        Assert.Equal("-2.00 7.00", await Documents(reversal));

        // Alt fel de corectie a aceleiasi facturi nu are ce intoarce.
        await InTransaction(sp => sp.GetRequiredService<IStockLedger>().ReverseInboundCostAsync(
            new InboundCostReversalRequest(Database.CompanyId, InboundCostSourceKind.InvoicePriceDifference, invoice, Interlocked.Increment(ref nextSource), Today), Ct));
        Assert.Equal(200m, await Value(warehouse, variant));
        await AssertLedgerConsistent();
    }
}
