using System.Collections.Concurrent;
using System.Text.Json;
using Erp.Core.Contracts;
using Erp.Finance.Application.Periods;
using Erp.Finance.Contracts.Periods;
using Erp.Inventory.Application.Costing;
using Erp.Inventory.Application.Items;
using Erp.Inventory.Application.Warehouses;
using Erp.Inventory.Contracts;
using Erp.Inventory.Domain;
using Erp.Inventory.Infrastructure.Events;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Inventory.Tests.Sql;

/// <summary>
/// Contarea si inchiderea pe SQL Server real (02.05, S3 3.5–3.7; cu C2 si C3 din Finante): blocul de contare al miscarilor ajunge la C2 prin
/// consumatorul Stocurilor, concordanta pe gestiune iese egala dupa contare, iar pasii Stocurilor din lista de inchidere gasesc coada de
/// recalculare, stocul negativ si descarcarea lipsa.
/// </summary>
[Trait("Category", "Integration")]
public sealed class StockAccountingIntegrationTests(InventoryDatabase database) : InventoryTestBase(database), IClassFixture<InventoryDatabase>
{
    private static readonly DateOnly Today = BusinessDay.Today(TimeProvider.System);

    /// <summary>Ziua de acum <paramref name="days"/> zile, dar din anul curent: soldul contabil al concordantei porneste de la inceputul anului financiar (C3 3.4).</summary>
    private static DateOnly DaysAgo(int days) => Today.DayOfYear > days ? Today.AddDays(-days) : new DateOnly(Today.Year, 1, 1);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static long nextSource = 1_100_000;

    private async Task<int> NewDepot() =>
        (await Send(new SaveWarehouse(null, Unique("AC-"), "Gestiune", Database.ClujDepotId, WarehouseKind.Depot, ValuationBasis.Cost, null, null, null, null, 1,
            null, WarehousePurpose.Regular, null))).Id;

    private async Task<int> Variant()
    {
        var (item, variants) = await NewItem(Unique("AC"), true, "U");
        await Send(new SaveItemStockSettings(item, null, ValuationMethod.Fifo, TrackingMode.None, null, null, null, false, null));
        return variants[0];
    }

    private static StockMovementRequest Line(string type, int warehouse, int variant, decimal qty, decimal? cost = null, long? source = null, byte role = 1) =>
        new(source ?? Interlocked.Increment(ref nextSource), role, type, null, warehouse, variant, qty, cost, null, null, null, null, null, null, null);

    private Task<StockPostingResult> Post(DateOnly date, bool external, params StockMovementRequest[] lines) =>
        InTransaction(sp => sp.GetRequiredService<IStockLedger>().PostAsync(new StockPostingRequest(Database.CompanyId, "test", "TEST",
            Interlocked.Increment(ref nextSource), "T", date, date, null, external, lines), Ct));

    private Task<IReadOnlyList<ReconciliationRowDto>> Reconciliation() =>
        WithService<IPeriodCloseStore, IReadOnlyList<ReconciliationRowDto>>(s => s.ReconciliationAsync(Database.CompanyId, Today, Ct));

    private Task<CloseCheckResult> Check(string code) =>
        WithService<IEnumerable<IPeriodCloseCheck>, CloseCheckResult>(checks => checks.Single(c => c.Code == code)
            .RunAsync(Database.CompanyId, new DateOnly(Today.Year, Today.Month, 1), new DateOnly(Today.Year, Today.Month, 1).AddMonths(1).AddDays(-1), Ct));

    /// <summary>Trimite la contare evenimentele MiscareStocValidata ale gestiunii, ca procesatorul outbox-ului (consumatorul PostStockEvents).</summary>
    private async Task PostEventsOf(int warehouse)
    {
        var payloads = await QueryList("""
            SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%.MiscareStocValidata' AND Payload LIKE @W ORDER BY Id
            """, new { W = $"%\"warehouseId\":{warehouse},%" });
        foreach (var payload in payloads)
        {
            var evt = JsonSerializer.Deserialize<MiscareStocValidata>(payload, Json)!;
            await InTransaction(sp => ActivatorUtilities.CreateInstance<PostStockEvents>(sp).HandleAsync(evt, Ct));
        }
    }

    private async Task<IReadOnlyList<string>> QueryList(string sql, object parameters)
    {
        await using var connection = new Microsoft.Data.SqlClient.SqlConnection(Database.ConnectionString);
        return (await Dapper.SqlMapper.QueryAsync<string>(connection, sql, parameters)).ToList();
    }

    [Fact]
    [Trait("Criteriu", "02.05-S3-A10")]
    public async Task The_stock_reconciliation_is_equal_once_every_movement_is_posted()
    {
        var a = await NewDepot();
        var b = await NewDepot();
        var variant = await Variant();
        await Post(DaysAgo(2), false, Line("RECEIPT_PURCHASE", a, variant, 10, 10));
        var line = Interlocked.Increment(ref nextSource);
        await Post(DaysAgo(1), false, Line("TRANSFER_OUT", a, variant, -4, source: line), Line("TRANSFER_IN", b, variant, 4, source: line, role: 2));
        await Post(Today, false, Line("RETURN_TO_SUPPLIER", a, variant, -1));

        var before = (await Reconciliation()).Where(r => r.Area == 4 && (r.KeyId == a || r.KeyId == b)).OrderBy(r => r.KeyId == b).ToList();
        Assert.Equal([("0.00", "50.00"), ("0.00", "40.00")], before.Select(r => (r.Ledger, r.Subledger)));

        await PostEventsOf(a);
        await PostEventsOf(b);

        Assert.DoesNotContain(await Reconciliation(), r => r.Area == 4 && (r.KeyId == a || r.KeyId == b));
        Assert.Equal(50m, await Query<decimal>("""
            SELECT SUM(l.DebitRon - l.CreditRon) FROM fin.JournalLine AS l JOIN fin.GlAccount AS g ON g.Id = l.AccountId
            WHERE l.WarehouseId = @W AND g.Code = N'371'
            """, new { W = a }));
    }

    [Fact]
    [Trait("Criteriu", "02.05-S7-A4")]
    public async Task A_manual_note_on_the_stock_account_shows_in_the_reconciliation_and_its_explanation_unblocks_the_close()
    {
        Permissions.UnionWith([Application.InventoryPermissions.ReconciliationExplain, Application.InventoryPermissions.ReportViewValue]);
        var warehouse = await NewDepot();
        var variant = await Variant();
        await Post(DaysAgo(1), false, Line("RECEIPT_PURCHASE", warehouse, variant, 10, 10));
        await PostEventsOf(warehouse);
        var key = warehouse.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Assert.DoesNotContain((await Check("RECONCILIATION")).Issues, i => i.DocumentRef == key);

        // O nota manuala validata pe 371 cu gestiunea, fara document de stoc.
        await Execute("""
            DECLARE @Entry TABLE (Id bigint);
            INSERT INTO fin.JournalEntry (CompanyId, JournalId, Number, EntryDate, AccountingDate, PeriodYear, PeriodMonth, SourceKind, Status, Description, ValidatedAt, CreatedBy)
            OUTPUT inserted.Id INTO @Entry
            SELECT TOP (1) @C, j.Id, 990001, @D, @D, YEAR(@D), MONTH(@D), 2, 2, N'Corectie manuala', SYSUTCDATETIME(), 1 FROM fin.Journal AS j WHERE j.CompanyId = @C OR j.CompanyId IS NULL ORDER BY j.CompanyId DESC;
            INSERT INTO fin.JournalLine (EntryId, CompanyId, PeriodYear, PeriodMonth, LineNumber, AccountId, Side, AmountRon, WarehouseId)
            SELECT e.Id, @C, YEAR(@D), MONTH(@D), 1, a.Id, 1, 7, @W
            FROM @Entry AS e CROSS JOIN fin.GlAccount AS a JOIN fin.ChartOfAccounts AS c ON c.Id = a.ChartId AND c.Kind = 1 WHERE a.Code = N'371';
            """, new { C = Database.CompanyId, D = Today.ToDateTime(TimeOnly.MinValue), W = warehouse });

        var run = await Send(new Application.Reports.RunStockReconciliation(Today));
        Assert.False(run.IsBalanced);
        var line = Assert.Single(run.Lines, l => l.WarehouseId == warehouse);
        Assert.Equal(("100.00", "107.00", "7.00"), (line.StockValue, line.LedgerValue, line.Difference));
        Assert.Contains(line.Causes, c => c.StartsWith("Notă contabilă fără document de stoc", StringComparison.Ordinal) && c.Contains("371", StringComparison.Ordinal));
        Assert.Contains((await Check("RECONCILIATION")).Issues, i => i.DocumentRef == key);

        var explained = await Send(new Application.Reports.ExplainReconciliationDifference(line.Id, "Corecție aprobată", "NC 990001", line.RowVersion));
        Assert.True(explained.Lines.Single(l => l.WarehouseId == warehouse).IsExplained);
        Assert.DoesNotContain((await Check("RECONCILIATION")).Issues, i => i.DocumentRef == key);
        var stale = await Assert.ThrowsAsync<ErpException>(() => Send(new Application.Reports.ExplainReconciliationDifference(line.Id, "Din nou", null, line.RowVersion)));
        Assert.Equal("INV_CONCURRENCY_CONFLICT", stale.Code);

        // Rerularea aceleiasi zile pastreaza explicatia cat timp diferenta e aceeasi.
        var rerun = await Send(new Application.Reports.RunStockReconciliation(Today));
        Assert.True(rerun.Lines.Single(l => l.WarehouseId == warehouse).IsExplained);
    }

    [Fact]
    [Trait("Criteriu", "02.05-S7-A4")]
    public async Task The_reconciliation_job_runs_only_for_the_companies_whose_hour_it_is()
    {
        ExtraServices.Add(s => s.AddSingleton<ISystemContextScope, EnteredCompanies>());
        // Setarile firmei apar odata cu prima ei gestiune: testul nu depinde de cele rulate inaintea lui.
        await NewDepot();
        await Execute("UPDATE inv.StockSettings SET ReconciliationTime = CASE CompanyId WHEN @C THEN '23:59' ELSE '00:00' END", new { C = Database.CompanyId });
        Task<int> RunAt(int hour) => WithService<IServiceScopeFactory, int>(scopes => new Infrastructure.Reports.StockReconciliationJob(scopes, new AtHour(hour),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<Infrastructure.Reports.StockReconciliationJob>.Instance).RunAsync(Ct));

        Assert.Equal(0, await RunAt(22));
        Assert.Empty(EnteredCompanies.All);
        Assert.Equal(1, await RunAt(23));
        Assert.Equal([Database.CompanyId], EnteredCompanies.All);
    }

    [Fact]
    [Trait("Criteriu", "02.05-S3-A9")]
    public async Task The_month_does_not_close_with_keys_waiting_for_cost_recalculation()
    {
        var warehouse = await NewDepot();
        var variant = await Variant();
        await Execute("""
            INSERT INTO inv.CostRecalcQueue (CompanyId, WarehouseId, ItemVariantId, FromDate) VALUES (@C, @W, @V, @D)
            """, new { C = Database.CompanyId, W = warehouse, V = variant, D = Today.ToDateTime(TimeOnly.MinValue) });
        try
        {
            var result = await Check("COST_RECALC_PENDING");
            Assert.Equal(CloseCheckOutcome.Failed, result.Outcome);
            Assert.Contains(result.Issues, i => i.DocumentRef == variant.ToString(System.Globalization.CultureInfo.InvariantCulture));

            var check = await WithService<IEnumerable<IPeriodCloseCheck>, IPeriodCloseCheck>(c => Task.FromResult(c.Single(x => x.Code == "COST_RECALC_PENDING")));
            Assert.False(check.AllowOverride);
            var run = new CloseRunDto(1, 1, false, DateTime.UtcNow, null, [new CloseStepDto("COST_RECALC_PENDING", "Coada de recalculare", check.Severity,
                check.AllowOverride, result.Outcome, result.Summary, result.Issues, null, null, null)]);
            Assert.Equal("INV_RECALC_PENDING", PeriodCloseService.Refusal(run).Code);
        }
        finally
        {
            await Execute("DELETE FROM inv.CostRecalcQueue WHERE WarehouseId = @W", new { W = warehouse });
        }
    }

    [Fact]
    [Trait("Criteriu", "02.05-S3-5.1")]
    public async Task Closing_the_accounting_period_publishes_the_stock_month_closed_event_for_each_month_of_the_period()
    {
        // Un trimestru închis în Finanțe (an ales ca să nu se întâlnească cu alte teste): câte un LunaStocInchisa pe lună, pe firma evenimentului.
        var year = 2000 + Random.Shared.Next(100, 900);
        var closed = new PerioadaContabilaInchisa(year, 2, new DateOnly(year, 4, 1), new DateOnly(year, 6, 30)) { CompanyId = Database.CompanyId };
        await InTransaction(sp => ActivatorUtilities.CreateInstance<PublishStockMonthClosed>(sp).HandleAsync(closed, Ct));

        var months = await Query<string>("""
            SELECT STRING_AGG(JSON_VALUE(Payload, '$.month'), ',') WITHIN GROUP (ORDER BY Id)
            FROM core.Outbox WHERE EventType LIKE N'%LunaStocInchisa' AND CompanyId = @C AND JSON_VALUE(Payload, '$.year') = @Y
            """, new { C = Database.CompanyId, Y = year.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        Assert.Equal("4,5,6", months);
    }

    [Fact]
    [Trait("Criteriu", "02.05-S3-3.5")]
    public async Task Negative_stock_and_a_missing_retail_discharge_are_listed_by_the_close_steps()
    {
        var depot = await NewDepot();
        var variant = await Variant();
        await Post(Today, true, Line("POS_SALE", depot, variant, -2));
        var negative = await Check("NEGATIVE_STOCK");
        Assert.Contains(negative.Issues, i => i.DocumentRef == variant.ToString(System.Globalization.CultureInfo.InvariantCulture) && i.Amount == -2m);
        var step = await WithService<IEnumerable<IPeriodCloseCheck>, IPeriodCloseCheck>(c => Task.FromResult(c.Single(x => x.Code == "NEGATIVE_STOCK")));
        Assert.True(step.AllowOverride);

        var store = (await Send(new SaveWarehouse(null, Unique("MG-"), "Magazin", Database.ClujStoreId, WarehouseKind.Store, ValuationBasis.RetailPrice, 7, null,
            null, null, 1, null, WarehousePurpose.Regular, null))).Id;
        await Send(new SetRetailDischargeMethod(store, 1));
        var item = await Variant();
        var month = new DateOnly(Today.Year, Today.Month, 1);
        var price = await Send(new SaveRetailPriceChange(null, store, month, null, [new RetailPriceChangeLineInput(item, "12.10")], null));
        await Send(new ValidateRetailPriceChange(price.Id, price.RowVersion));
        await Post(month, false, Line("LOAD", store, item, 5, 6));
        var storeRef = store.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Assert.Contains((await Check("RETAIL_DISCHARGE")).Issues, i => i.DocumentRef == storeRef);

        await Send(new ValidateRetailDischarge(store, month));
        Assert.DoesNotContain((await Check("RETAIL_DISCHARGE")).Issues, i => i.DocumentRef == storeRef);
    }

    /// <summary>Ceasul jobului: azi, in Romania, la ora data.</summary>
    private sealed class AtHour(int hour) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow()
        {
            var local = RomaniaTime.Today(System).ToDateTime(new TimeOnly(hour, 20));
            return new DateTimeOffset(local, RomaniaTime.Zone.GetUtcOffset(local)).ToUniversalTime();
        }
    }

    /// <summary>Contextul de sistem al Worker-ului: tine minte firmele pentru care ruleaza jobul.</summary>
    private sealed class EnteredCompanies(ICurrentContext context) : ISystemContextScope
    {
        public static ConcurrentQueue<int> All { get; } = new();

        public void Enter(int companyId, Guid? correlationId = null)
        {
            All.Enqueue(companyId);
            var system = (FakeContext)context;
            system.CompanyId = companyId;
            system.Permissions.Add(Application.InventoryPermissions.ReconciliationExplain);
        }
    }
}
