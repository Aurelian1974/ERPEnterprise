using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application;
using Erp.Finance.Application.Bank;
using Erp.Finance.Application.Planning;
using Erp.Finance.Application.Settlement;
using Erp.Finance.Application.Treasury;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Domain.Bank;
using Erp.Finance.Domain.Planning;
using Erp.Finance.Tests.Bank;
using Erp.Testing.Sql;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Finance.Tests.Sql;

/// <summary>Prognoza de cash-flow (02.02, F5 3.4, 3.5, 4.4): soldul scriptic, incasarile pe istoricul clientului, platile, sumele planificate.</summary>
[Trait("Category", "Integration")]
public sealed class CashFlowIntegrationTests : BankTestBase, IClassFixture<FinanceDatabase>
{
    private static long sequence = DateTime.UtcNow.Ticks % 1_000_000_000;

    public CashFlowIntegrationTests(FinanceDatabase database) : base(database)
    {
        Company = database.CashFlowCompanyId;
        Permissions.UnionWith([FinancePermissions.CashFlowView, FinancePermissions.CashFlowPlan, FinancePermissions.CashFlowSnapshot, FinancePermissions.BankView, FinancePermissions.BankStatementImport,
            FinancePermissions.PaymentOrderCreate, FinancePermissions.PaymentOrderValidate]);
    }

    // Firma prognozei; testul care lasa facturi deschise foloseste alta, fiindca totalurile prognozei sunt pe firma.
    private int Company { get; set; }

    private Task<T> Run<T>(MediatR.IRequest<T> request) => Send(request, companyId: Company);

    [Fact]
    [Trait("Criteriu", "02.02-F5-A9")]
    public async Task The_forecast_starts_from_the_book_balance_spreads_collections_on_history_and_counts_unconfirmed_orders_once()
    {
        var today = BusinessDay.Today(TimeProvider.System);
        var (account, iban) = await NewBank("RON", Company);
        await Import(account, StatementFiles.Camt053(iban, "RON", 100_000m, [new TestEntry(today.AddDays(-1), 0.01m, Unique("SOLD"))], "1"), companyId: Company);
        var statementBalance = await Query<decimal>("SELECT TOP (1) ClosingBalance FROM fin.BankStatement WHERE TreasuryAccountId = @Id ORDER BY Id DESC",
            new { Id = account });

        // Un OP validat neconfirmat stinge factura si scade din soldul scriptic; nu mai apare nici ca plata asteptata (A9).
        var (supplier, supplierBank) = await Supplier();
        var paid = await SupplierInvoice(supplier, 10_000m, today.AddDays(-2));
        var order = await Order(account, supplier, supplierBank, "10000", paid, today);
        await Run(new ValidatePaymentOrder(order.Id, order.RowVersion));
        var dueLater = await SupplierInvoice(supplier, 3_000m, today.AddDays(5));
        var inDraft = await SupplierInvoice(supplier, 2_000m, today.AddDays(1));
        await Order(account, supplier, supplierBank, "2000", inDraft, today.AddDays(3));

        // Istoricul clientului: 3 facturi la termen, 2 cu 20 de zile intarziere → 60% la termen, 40% in 1–30 de zile (in medie 20).
        var customer = await Customer();
        for (var i = 0; i < 5; i++)
        {
            var due = today.AddDays(-60);
            var invoice = await CustomerInvoice(customer, 1_000m, due);
            await CustomerPayment(customer, invoice, 1_000m, i < 3 ? due : due.AddDays(20));
        }

        Assert.Equal(1, await Run(new RecalculatePaymentBehavior()));
        await CustomerInvoice(customer, 10_000m, today.AddDays(10));

        var categories = await Run(new GetCashFlowCategories());
        var salaries = categories.Single(c => c.Code == "SALARII");
        await Run(new SaveCashFlowPlanItem(null, salaries.Id, "Salarii nete", "RON", "5000", account, today.AddDays(-40), Recurrence.Monthly, 10, null));
        var expectedSalaries = CashFlowRules.Occurrences(today.AddDays(-40), Recurrence.Monthly, 10, null, today, today.AddDays(40)).Count * -5_000m;

        var forecast = await Run(new GetCashFlowForecast(today, today.AddDays(40), Granularity.Day, Prudent: true));
        // Firma testului poate avea si conturile altor teste: soldul scriptic se verifica pe contul acestui test.
        Assert.Equal(Money(statementBalance - 10_000m), forecast.Accounts.Single(a => a.TreasuryAccountId == account).BalanceRon);
        Assert.Equal(Money(-5_000m), Row(forecast.Base, "PLATI-FURNIZORI").TotalRon);
        var customers = Row(forecast.Base, "INC-CLIENTI");
        Assert.Equal(Money(10_000m), customers.TotalRon);
        Assert.Equal(Money(6_000m), customers.AmountsRon[10]);
        Assert.Equal(Money(4_000m), customers.AmountsRon[30]);
        Assert.Equal(Money(expectedSalaries), Row(forecast.Base, "SALARII").TotalRon);
        Assert.DoesNotContain(salaries.Name, forecast.EmptyCategories);
        Assert.Equal(Money(Amount(forecast.OpeningBalanceRon) + forecast.Base.Rows.Sum(r => Amount(r.TotalRon))), forecast.Base.Periods[^1].ClosingRon);
        Assert.Equal(Money(6_000m), Row(forecast.Prudent!, "INC-CLIENTI").TotalRon);

        var tooLong = await Assert.ThrowsAsync<ErpException>(() => Run(new GetCashFlowForecast(today, today.AddDays(100), Granularity.Day)));
        Assert.Equal("FIN_CASHFLOW_HORIZON_TOO_LONG", tooLong.Code);
        _ = dueLater;
    }

    [Fact]
    public async Task Delay_buckets_must_cover_the_axis_and_saving_them_recalculates_the_history()
    {
        var defaults = await Run(new GetPaymentDelayBuckets());
        Assert.Equal(["B0", "B1", "B2", "B3", "B4", "B5"], defaults.Select(b => b.Code));
        await Assert.ThrowsAnyAsync<ErpException>(() => Run(new SavePaymentDelayBuckets([new("A", "A", null, 10, false), new("B", "B", 12, null, false)])));
        var saved = await Run(new SavePaymentDelayBuckets([new("T", "La termen", null, 0, false), new("I", "Întârziat", 1, 60, false),
            new("X", "Incert", 61, null, true)]));
        Assert.Equal(["T", "I", "X"], saved.Select(b => b.Code));
        await Run(new SavePaymentDelayBuckets(defaults));
    }

    [Fact]
    public async Task Forecast_settings_have_defaults_validate_their_range_and_are_read_back_after_saving()
    {
        var defaults = await Run(new GetForecastSettings());
        Assert.Equal(new ForecastSettingsDto(1, 5, 12, true), defaults);
        await Assert.ThrowsAnyAsync<ErpException>(() => Run(new SaveForecastSettings(3, 5, 12, true)));
        await Assert.ThrowsAnyAsync<ErpException>(() => Run(new SaveForecastSettings(1, 5, 61, true)));

        await Run(new SaveForecastSettings(2, 3, 6, false));
        Assert.Equal(new ForecastSettingsDto(2, 3, 6, false), await Run(new GetForecastSettings()));
        await Run(new SaveForecastSettings(defaults.CollectionMode, defaults.MinSampleInvoices, defaults.HistoryMonths, defaults.AutoSnapshot));
    }

    [Fact]
    [Trait("Criteriu", "02.02-F5-A12")]
    public async Task An_alert_is_sent_once_a_day_and_a_snapshot_is_compared_with_actuals_by_week()
    {
        var today = BusinessDay.Today(TimeProvider.System);
        var (account, iban) = await NewBank("RON", Company);
        await Import(account, StatementFiles.Camt053(iban, "RON", 1_000m, [new TestEntry(today.AddDays(-1), 0.01m, Unique("SOLD"))], "1"), companyId: Company);
        var rent = (await Run(new GetCashFlowCategories())).Single(c => c.Code == "CHIRII-UTILITATI");
        await Run(new SaveCashFlowPlanItem(null, rent.Id, "Chirie depozit", "RON", "5000", account, today.AddDays(3), Recurrence.Once, null, null));

        var rules = await Run(new SaveCashFlowAlertRules([new CashFlowAlertRuleInput(null, account, "0", 14, null, true)]));
        var rule = Assert.Single(rules);
        Assert.Equal(1, await Run(new CheckCashFlowAlerts()));
        Assert.Equal(0, await Run(new CheckCashFlowAlerts()));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE '%AlertaCashFlow' AND Payload LIKE '%CHIRII-UTILITATI%'"));
        Assert.Equal(today, (await Run(new GetCashFlowAlertRules())).Single(r => r.Id == rule.Id).LastAlertedOn);

        var id = await Run(new TakeCashFlowSnapshot("Test", today, today.AddDays(27), Granularity.Week, account));
        Assert.Contains(await Run(new GetCashFlowSnapshots()), s => s.Id == id && !s.IsAutomatic);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM fin.CashFlowSnapshotLine WHERE SnapshotId = @Id AND SourceKind = 1", new { Id = id }));
        var comparison = await Run(new GetCashFlowForecastVsActual(id));
        var row = comparison.Rows.Single(r => r.Code == "CHIRII-UTILITATI");
        var week = comparison.Periods.Select((p, i) => (p, i)).Single(x => x.p.Start <= today.AddDays(3) && x.p.End >= today.AddDays(3)).i;
        Assert.Equal(Money(-5_000m), row.ForecastRon[week]);
        Assert.True(comparison.Periods[0].HasActuals);
        Assert.Null(row.ActualRon[^1]);

        // Documentele din spatele unei celule (F5 4.5 pasul 3): totalul grupelor pe parteneri este totalul celulei, iar o perioada straina se refuza.
        var documents = await Run(new GetCashFlowActualDocuments(id, comparison.Periods[0].Start, row.CategoryId));
        Assert.Equal(documents.TotalRon, Money(documents.Partners.Sum(g => Amount(g.TotalRon))));
        Assert.All(documents.Partners, g => Assert.Equal(Money(g.Documents.Sum(d => Amount(d.AmountRon))), g.TotalRon));
        var foreign = await Assert.ThrowsAsync<ErpException>(() => Run(new GetCashFlowActualDocuments(id, comparison.Periods[0].Start.AddDays(-1))));
        Assert.Equal("FIN_CASHFLOW_PERIOD_NOT_FOUND", foreign.Code);
        await Run(new SaveCashFlowAlertRules([]));
    }

    [Fact]
    [Trait("Regula", "NET-14")]
    public async Task The_actuals_of_a_currency_account_are_converted_as_a_rounded_magnitude_on_a_directional_rounding_mode()
    {
        Permissions.UnionWith([FinancePermissions.BankStatementReconcile, FinancePermissions.BankStatementValidate]);
        var today = BusinessDay.Today(TimeProvider.System);
        for (var back = 0; back <= 7; back++)
        {
            await Rate(today.AddDays(-back), 4.90m);
        }

        // Un comision de 10,25 EUR platit azi dintr-un cont in euro: la 4,90 valoreaza -50,225 lei, jumatate de ban.
        var (account, iban) = await NewBank("EUR", Company);
        var imported = Assert.Single((await Import(account, StatementFiles.Camt053(iban, "EUR", 100m,
            [new TestEntry(today, -10.25m, Unique("COM"), null, null, "Comision")], "1"), companyId: Company)).Statements);
        var line = Assert.Single((await Run(new GetBankStatement(imported.BankStatementId))).Lines);
        var fee = await OperationType("BANK-COMISION");
        var explained = await Run(new ExplainBankStatementLine(line.Id, [new BankLinePartInput(fee, "-10.25", null, null, null, null, null, null, null, null, null)],
            line.RowVersion));
        await Run(new ValidateBankStatementLines([new BankLineVersion(line.Id, explained.RowVersion)]));

        await CompanyRoundingMode.SetAsync(Database.ConnectionString, Company, MidpointRounding.ToNegativeInfinity);
        try
        {
            // Modul 3 (in jos): marimea coboara la 50,22 si semnul platii se pune dupa; rotunjirea cu semn ar da -50,23.
            var id = await Run(new TakeCashFlowSnapshot("Valuta", today, today.AddDays(27), Granularity.Week, account));
            var comparison = await Run(new GetCashFlowForecastVsActual(id));
            var row = comparison.Rows.Single(r => r.Code == "CREDITE");
            Assert.Equal(Money(-50.22m), row.ActualRon[0]);
            var documents = await Run(new GetCashFlowActualDocuments(id, comparison.Periods[0].Start, row.CategoryId));
            Assert.Equal(Money(-50.22m), documents.TotalRon);
        }
        finally
        {
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Company, MidpointRounding.AwayFromZero);
        }
    }

    private static decimal Amount(string value) => decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

    private static string Money(decimal value) => Erp.Finance.Domain.Money.Format(value);

    private static CashFlowRowDto Row(CashFlowScenarioDto scenario, string code) => scenario.Rows.Single(r => r.Code == code);

    private async Task<FinanceSaved> Order(int account, int partner, int partnerBank, string amount, long invoice, DateOnly date) =>
        await Run(new SavePaymentOrder(null, account, date, date, false, PaymentPurpose.Suppliers, partner, null, partnerBank, null, null, null, null, null, null,
            [new PaymentOrderLineInput(await OperationType("PLATA-FURNIZOR"), amount, TreasurySettlement.Reference([invoice]), null, null)], null));

    /// <summary>R251: o factura in rate intra in prognoza cu fiecare rata la scadenta ei; numai ce e pe un ordin in ciorna iese, prin ordinul acela.</summary>
    [Fact]
    [Trait("Criteriu", "02.02-F5-A9")]
    public async Task An_invoice_in_instalments_enters_the_forecast_with_each_instalment_on_its_due_date()
    {
        Company = Database.OtherCompanyId;
        var today = BusinessDay.Today(TimeProvider.System);
        var (account, _) = await NewBank("RON", Company);
        var (supplier, supplierBank) = await Supplier();
        async Task<List<(DateOnly DueDate, decimal Amount)>> Items(int partner) => [.. (await InTransaction(sp => sp.GetRequiredService<ICashFlowStore>()
            .InputsAsync(Company, today, today.AddDays(60), null, null, Ct), Company)).OpenItems.Where(i => i.PartnerId == partner).Select(i => (i.DueDate, i.OpenAmount))
            .Order()];

        // Doua rate egale in aceeasi zi raman doua.
        var invoice = await SupplierInvoice(supplier, 400m, today.AddDays(5), (today.AddDays(5), 100m), (today.AddDays(20), 100m), (today.AddDays(35), 100m), (today.AddDays(35), 100m));
        Assert.Equal([(today.AddDays(5), -100m), (today.AddDays(20), -100m), (today.AddDays(35), -100m), (today.AddDays(35), -100m)], await Items(supplier));
        var before = Amount(Row((await Run(new GetCashFlowForecast(today, today.AddDays(60), Granularity.Day))).Base, "PLATI-FURNIZORI").AmountsRon[35]);

        await Order(account, supplier, supplierBank, "100", invoice, today.AddDays(1));
        Assert.Equal([(today.AddDays(20), -100m), (today.AddDays(35), -100m), (today.AddDays(35), -100m)], await Items(supplier));
        var after = Row((await Run(new GetCashFlowForecast(today, today.AddDays(60), Granularity.Day))).Base, "PLATI-FURNIZORI");
        Assert.Equal(before, Amount(after.AmountsRon[35]));
        await SupplierInvoice(supplier, 200m, today.AddDays(35), (today.AddDays(35), 100m), (today.AddDays(35), 100m));
        Assert.Equal(before - 200m, Amount(Row((await Run(new GetCashFlowForecast(today, today.AddDays(60), Granularity.Day))).Base, "PLATI-FURNIZORI").AmountsRon[35]));
    }

    /// <summary>Un ordin in ciorna mai mic decat factura scade din prognoza numai suma lui: restul ramane la scadenta (R251).</summary>
    [Fact]
    [Trait("Criteriu", "02.02-F5-A9")]
    public async Task The_part_of_an_invoice_left_out_of_a_draft_order_stays_in_the_forecast()
    {
        Company = Database.OtherCompanyId;
        var today = BusinessDay.Today(TimeProvider.System);
        var (account, _) = await NewBank("RON", Company);
        var (supplier, supplierBank) = await Supplier();
        async Task<List<(DateOnly DueDate, decimal Amount)>> Items() => [.. (await InTransaction(sp => sp.GetRequiredService<ICashFlowStore>()
            .InputsAsync(Company, today, today.AddDays(60), null, null, Ct), Company)).OpenItems.Where(i => i.PartnerId == supplier).Select(i => (i.DueDate, i.OpenAmount))
            .Order()];

        // 150 din ratele de 100 si 200: prima iese intreaga, din a doua raman 150.
        var instalments = await SupplierInvoice(supplier, 300m, today.AddDays(5), (today.AddDays(5), 100m), (today.AddDays(35), 200m));
        await Order(account, supplier, supplierBank, "150", instalments, today.AddDays(1));
        Assert.Equal([(today.AddDays(35), -150m)], await Items());

        // Fara rate: la fel, din restul facturii.
        var whole = await SupplierInvoice(supplier, 500m, today.AddDays(40));
        await Order(account, supplier, supplierBank, "499.99", whole, today.AddDays(1));
        Assert.Equal([(today.AddDays(35), -150m), (today.AddDays(40), -0.01m)], await Items());
    }

    private async Task<(int Partner, int BankAccount)> Supplier()
    {
        var iban = StatementFiles.RomanianIban("BTRL", $"{Random.Shared.NextInt64(1_000_000_000_000_000, 9_999_999_999_999_999)}");
        await using var connection = new SqlConnection(Database.ConnectionString);
        var partner = await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
            VALUES (@Code, N'Furnizor Prognoză SRL', 1, @FiscalCode, 0, 1, 1, N'Str. 1', N'Brașov', N'BV', 'RO', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Code = Unique("FCF-"), FiscalCode = Random.Shared.Next(10_000_000, 99_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture) });
        var bank = await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.PartnerBankAccount (PartnerId, Iban, BankName, Currency, IsDefault, IsActive, CreatedBy) VALUES (@Partner, @Iban, N'BT', 'RON', 1, 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Partner = partner, Iban = iban });
        return (partner, bank);
    }

    private async Task<int> Customer()
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        return await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
            VALUES (@Code, N'Client Prognoză SRL', 1, @FiscalCode, 1, 0, 1, N'Str. 2', N'Cluj-Napoca', N'CJ', 'RO', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Code = Unique("CCF-"), FiscalCode = Random.Shared.Next(10_000_000, 99_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture) });
    }

    private Task<long> SupplierInvoice(int partner, decimal total, DateOnly due, params (DateOnly Due, decimal Amount)[] rates) =>
        InTransaction(sp => sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync(new FacturaFurnizorValidata(Interlocked.Increment(ref sequence), partner,
            $"FF-{sequence}", due.AddDays(-30), due.AddDays(-30), "RON", 1m, total, total, 0, 0, false, false, null, false,
            rates.Length == 0 ? [new InvoiceDueDate(due, total)] : [.. rates.Select(r => new InvoiceDueDate(r.Due, r.Amount))], null,
            null, EInvoiceStatus.ReceivedFromSpv, null) { CompanyId = Company }, Ct), Company);

    private Task<long> CustomerInvoice(int partner, decimal total, DateOnly due) =>
        InTransaction(sp => sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync(new FacturaEmisa(Interlocked.Increment(ref sequence), partner,
            $"FV-{sequence}", due.AddDays(-30), due.AddDays(-30), "RON", 1m, total, total, 0, 0, false, false, null, false, [new InvoiceDueDate(due, total)], null,
            null, EInvoiceStatus.Accepted, null) { CompanyId = Company }, Ct), Company);

    private Task CustomerPayment(int partner, long invoice, decimal amount, DateOnly date) =>
        InTransaction(sp => sp.GetRequiredService<ISettlementService>().RegisterPaymentAsync(new PaymentSettlementRequest(Company, partner, PartnerRole.Customer,
            "Finance.CashDocument", Interlocked.Increment(ref sequence), "", "INC-CF", date, "RON", 1m, amount, amount, false, [new SettlementTarget(invoice, null)],
            false), Ct), Company);
}
