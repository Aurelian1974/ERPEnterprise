using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Sales.Application;
using Erp.Sales.Application.BillingPlans;
using Erp.Sales.Application.Invoices;
using Erp.Sales.Application.Settings;
using Erp.Sales.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Sales.Tests.Sql;

/// <summary>
/// Vanzari V5.7 pe baza reala (V5 3.6, 5.1, 6): indexarea planurilor dupa IPC (cu indicele lipsa planul ramane de indexat) si dupa cursul unei valute,
/// prorata liniilor si a perioadei taiate de sfarsitul planului, PlanFacturareModificat la activare, suspendare, indexare si incheiere, prognoza.
/// </summary>
[Trait("Category", "Integration")]
public sealed class BillingPlanV57IntegrationTests(SalesDatabase database) : SalesTestBase(database), IClassFixture<SalesDatabase>
{
    private static readonly DateOnly Today = SalesDays.Today(TimeProvider.System);
    private static readonly DateOnly ThisMonth = new(Today.Year, Today.Month, 1);

    protected override void Configure(IServiceCollection services)
    {
        services.AddSingleton<IStockLedger, FakeStockLedger>();
        services.AddSingleton<IViesClient, FakeVies>();
    }

    private async Task<(int Partner, int Unit, int Vat)> Ensure(string partnerName)
    {
        FakeVies.Valid = true;
        await InTransaction(services => services.GetRequiredService<ISalesSettingsStore>().EnsureAsync(Database.CompanyId, 1, Ct));
        return (await Database.CreatePartner(partnerName), await Query<int>("SELECT TOP (1) Id FROM core.UnitOfMeasure ORDER BY Id"),
            await Query<int>("SELECT TOP (1) Id FROM core.VatRate WHERE Code = 'S21' ORDER BY ValidFrom DESC"));
    }

    private static SaveBillingPlan Plan(int partner, BillingFrequency frequency, DateOnly start, byte indexation, IReadOnlyList<BillingPlanLineInput> lines,
        DateOnly? end = null, string? indexationCurrency = null) =>
        new(null, partner, "CTR-" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant(), "RON", frequency, 1, 1, 1, start, end, indexation, null, false, 14, null,
            null, null, null, lines, null, indexationCurrency);

    private async Task<long> Activated(SaveBillingPlan plan)
    {
        var saved = await Send(plan);
        await Send(new ActivateBillingPlan(saved.Id, saved.RowVersion));
        return saved.Id;
    }

    /// <summary>
    /// Planul activat luna aceasta, mutat cu un an in urma (seria PR exista doar pentru anul curent): prima perioada si aniversarea ajung scadente azi.
    /// </summary>
    private async Task<long> ActivatedLastYear(SaveBillingPlan plan)
    {
        var id = await Activated(plan with { StartDate = ThisMonth });
        await Query<int>("UPDATE sales.BillingPlan SET StartDate = @S, NextPeriodStart = @S, NextBillingDate = @S, NextIndexationDate = DATEADD(YEAR, 1, @S) "
            + "WHERE Id = @Id; SELECT 1;", new { S = ThisMonth.AddYears(-1).ToDateTime(TimeOnly.MinValue), Id = id });
        return id;
    }

    private Task<int> Events(long planId, string change) =>
        Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%PlanFacturareModificat%' AND Payload LIKE N'%\"billingPlanId\":' + CAST(@Id AS nvarchar(20)) "
            + "+ N',%' AND Payload LIKE N'%\"change\":\"' + @Change + N'\"%'", new { Id = planId, Change = change });

    private Task Rate(DateOnly day, decimal rate) =>
        Query<int>("""
            MERGE core.ExchangeRate AS t USING (SELECT 'EUR' AS CurrencyCode, @Day AS RateDate) AS s ON t.CurrencyCode = s.CurrencyCode AND t.RateDate = s.RateDate
            WHEN MATCHED THEN UPDATE SET Rate = @Rate
            WHEN NOT MATCHED THEN INSERT (CurrencyCode, RateDate, Rate, Multiplier, Source, CreatedBy) VALUES ('EUR', @Day, @Rate, 1, 'BNR', 1);
            SELECT @@ROWCOUNT;
            """, new { Day = day.ToDateTime(TimeOnly.MinValue), Rate = rate });

    [Fact]
    public async Task The_cpi_indexation_waits_for_the_yearly_index_and_applies_it_at_the_anniversary()
    {
        var (partner, unit, vat) = await Ensure("Chirie Indexata IPC SRL");
        var start = ThisMonth.AddYears(-1);
        var year = BillingIndexation.CpiYear(start.AddYears(1));
        await Query<int>("DELETE FROM sales.ConsumerPriceIndex; SELECT 1;");
        BillingPlanLineInput[] lines = [new(null, null, "Chirie {perioada}", unit, 1m, 1000m, vat, null, null, null, null)];

        // Fara indicele anului: ambele perioade pleaca la pretul vechi, iar planul ramane de indexat.
        var waiting = await ActivatedLastYear(Plan(partner, BillingFrequency.Yearly, start, 2, lines));
        Assert.Equal(2, (await Send(new RunBillingPlan(waiting, Today))).Count);
        var plan = await Send(new GetBillingPlan(waiting));
        Assert.Empty(plan.Indexations);
        Assert.Equal(start.AddYears(1), plan.Header.NextIndexationDate);
        Assert.All(plan.Invoices, i => Assert.Equal(1210m, i.TotalAmount));
        Assert.True(Assert.Single(await Send(new GetBillingPlans(PartnerId: partner)), r => r.Id == waiting).IndexationDue);

        // Cu indicele introdus: a doua perioada (de la aniversare) se factureaza cu pretul indexat.
        await Send(new SaveConsumerPriceIndex(year, 9m));
        Assert.Equal(10m, (await Send(new SaveConsumerPriceIndex(year, 10m))).Pct);
        Assert.Equal(year, Assert.Single(await Send(new GetConsumerPriceIndexes())).Year);
        var indexed = await ActivatedLastYear(Plan(partner, BillingFrequency.Yearly, start, 2, lines));
        Assert.Equal(2, (await Send(new RunBillingPlan(indexed, Today))).Count);
        plan = await Send(new GetBillingPlan(indexed));
        var applied = Assert.Single(plan.Indexations);
        Assert.Equal((start.AddYears(1), 10m, BillingIndexation.SourceCpi, $"IPC {year}", 1000m, 1100m),
            (applied.EffectiveFrom, applied.Pct, applied.Source, applied.Reference, applied.AmountBefore, applied.AmountAfter));
        Assert.Equal(start.AddYears(2), plan.Header.NextIndexationDate);
        Assert.Equal(new[] { 1331m, 1210m }, plan.Invoices.Select(i => i.TotalAmount));
        Assert.False(Assert.Single(await Send(new GetBillingPlans(PartnerId: partner)), r => r.Id == indexed).IndexationDue);
        Assert.Equal(1, await Events(indexed, PlanFacturareModificat.Indexed));
        Assert.Equal(0, await Events(waiting, PlanFacturareModificat.Indexed));
    }

    [Fact]
    public async Task The_list_shows_the_same_period_amount_as_the_plan()
    {
        // R101: lista si fisa au aceeasi regula. Linia a doua (0,004999999999) e 0,00, produsul nu se scurteaza inainte de rotunjire; a treia nu e inca valabila.
        var (partner, unit, vat) = await Ensure("Valoarea Perioadei SRL");
        var later = ThisMonth.AddMonths(6);
        BillingPlanLineInput[] lines = [new(null, null, "Abonament", unit, 1.5m, 0.33m, vat, null, null, null, null),
            new(null, null, "Consum", unit, 0.000001m, 4999.999999m, vat, null, null, null, null),
            new(null, null, "Extensie", unit, 1m, 70m, vat, later, null, null, null)];
        var draft = (await Send(Plan(partner, BillingFrequency.Monthly, ThisMonth, 0, lines))).Id;
        var future = (await Send(Plan(partner, BillingFrequency.Monthly, later, 0, lines))).Id;
        var rows = (await Send(new GetBillingPlans(PartnerId: partner))).ToDictionary(r => r.Id, r => r.PeriodAmount);
        Assert.Equal((0.50m, 70.50m), (rows[draft], rows[future]));
        Assert.Equal((0.50m, 70.50m), ((await Send(new GetBillingPlan(draft))).PeriodAmount, (await Send(new GetBillingPlan(future))).PeriodAmount));
    }

    [Fact]
    public async Task The_rate_indexation_applies_the_change_of_the_rate_since_the_plan_started()
    {
        var (partner, unit, vat) = await Ensure("Chirie Indexata Curs SRL");
        var start = ThisMonth.AddYears(-1);
        await Rate(ThisMonth.AddDays(-1), 5.0000m);
        BillingPlanLineInput[] lines = [new(null, null, "Chirie {perioada}", unit, 1m, 1000m, vat, null, null, null, null)];

        // Indexarea dupa curs cere valuta, alta decat moneda planului si decat leul.
        await Assert.ThrowsAsync<ErpValidationException>(() => Send(Plan(partner, BillingFrequency.Yearly, start, 3, lines)));
        await Assert.ThrowsAsync<ErpValidationException>(() => Send(Plan(partner, BillingFrequency.Yearly, start, 3, lines, indexationCurrency: "RON")));

        // La activare, cursul zilei de inceput devine referinta; la aniversare cursul a ajuns 5,25.
        var id = await ActivatedLastYear(Plan(partner, BillingFrequency.Yearly, start, 3, lines, indexationCurrency: "eur"));
        var plan = await Send(new GetBillingPlan(id));
        Assert.Equal(("EUR", 5.0000m), (plan.Header.IndexationCurrency, plan.Header.IndexationBaseRate));
        await Rate(ThisMonth.AddDays(-1), 5.2500m);

        Assert.Equal(2, (await Send(new RunBillingPlan(id, Today))).Count);
        plan = await Send(new GetBillingPlan(id));
        var applied = Assert.Single(plan.Indexations);
        Assert.Equal((5m, BillingIndexation.SourceRate, "EUR 5.000000 → 5.250000"), (applied.Pct, applied.Source, applied.Reference));
        Assert.Equal((5.2500m, start.AddYears(2)), (plan.Header.IndexationBaseRate, plan.Header.NextIndexationDate));
        Assert.Equal(new[] { 1270.50m, 1210m }, plan.Invoices.Select(i => i.TotalAmount));
        Assert.Equal(1, await Events(id, PlanFacturareModificat.Indexed));
    }

    [Fact]
    public async Task Lines_and_the_last_period_are_prorated_by_their_days()
    {
        var (partner, unit, vat) = await Ensure("Abonament Prorata SRL");
        var days = DateTime.DaysInMonth(ThisMonth.Year, ThisMonth.Month);
        var (planEnd, lineEnd) = (ThisMonth.AddDays(14), ThisMonth.AddDays(9));

        // Planul se incheie dupa 15 zile; a doua linie e valabila doar primele 10.
        var id = await Activated(Plan(partner, BillingFrequency.Monthly, ThisMonth, 0,
        [
            new BillingPlanLineInput(null, null, "Abonament {perioada}", unit, 2m, 300m, vat, null, null, null, null),
            new BillingPlanLineInput(null, null, "Opțiune {perioada}", unit, 1m, 300m, vat, null, lineEnd, null, null),
        ], end: planEnd));

        var created = Assert.Single(await Send(new RunBillingPlan(id, Today)));
        Assert.Equal((ThisMonth, planEnd), (created.PeriodFrom, created.PeriodTo));
        var invoice = await Send(new GetInvoice(created.InvoiceId));
        var (full, option) = (Math.Round(300m * 15 / days, 4, MidpointRounding.AwayFromZero), Math.Round(300m * 10 / days, 4, MidpointRounding.AwayFromZero));
        Assert.Equal(new[] { (2m, full, Math.Round(2m * full, 2, MidpointRounding.AwayFromZero)), (1m, option, Math.Round(option, 2, MidpointRounding.AwayFromZero)) },
            invoice.Lines.Select(l => (l.Qty, l.UnitPrice, l.NetAmount)));
        Assert.Equal(new[] { $"Abonament {BillingCalendar.PeriodText(ThisMonth, planEnd)}", $"Opțiune {BillingCalendar.PeriodText(ThisMonth, lineEnd)}" },
            invoice.Lines.Select(l => l.Description));

        // Planul nu mai are perioade dupa sfarsitul lui.
        Assert.Null((await Send(new GetBillingPlan(id))).Header.NextBillingDate);
        Assert.Empty(await Send(new RunBillingPlan(id, Today.AddMonths(2))));
    }

    [Fact]
    public async Task The_plan_publishes_its_changes_and_feeds_the_forecast_while_active()
    {
        var (partner, unit, vat) = await Ensure("Birou Notarial Prognoza");
        var id = await Activated(Plan(partner, BillingFrequency.Monthly, ThisMonth, 0,
            [new BillingPlanLineInput(null, null, "Chirie dozatoare {perioada}", unit, 6m, 25m, vat, null, null, null, null)]));
        Assert.Equal(1, await Events(id, PlanFacturareModificat.Activated));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%PlanFacturareModificat%' AND Payload LIKE N'%\"billingPlanId\":' "
            + "+ CAST(@Id AS nvarchar(20)) + N',%' AND Payload LIKE N'%\"monthlyAmount\":150%'", new { Id = id }));

        // Prognoza: cate o factura pe luna, cu TVA, incasata la 14 zile de la emitere; in lei la fel, planul fiind in lei.
        var (from, to) = (ThisMonth, ThisMonth.AddMonths(3).AddDays(-1));
        var rows = (await Send(new GetBillingPlanForecast(from, to))).Where(r => r.BillingPlanId == id).ToList();
        Assert.Equal(3, rows.Count);
        Assert.All(rows, r => Assert.Equal((150m, 181.50m, (decimal?)181.50m, r.BillingDate.AddDays(14)),
            (r.NetAmount, r.AmountWithVat, r.AmountWithVatRon, r.ExpectedReceiptDate)));
        Assert.Equal(new[] { ThisMonth, ThisMonth.AddMonths(1), ThisMonth.AddMonths(2) }, rows.Select(r => r.BillingDate));
        await InTransaction(async services => Assert.Equal(3, (await services.GetRequiredService<IBillingPlanForecast>()
            .GetAsync(Database.CompanyId, from, to, Ct)).Count(r => r.BillingPlanId == id)));

        // Perioada facturata iese din prognoza; planul suspendat nu mai apare deloc.
        Assert.Single(await Send(new RunBillingPlan(id, Today)));
        Assert.Equal(2, (await Send(new GetBillingPlanForecast(from, to))).Count(r => r.BillingPlanId == id));
        var plan = await Send(new GetBillingPlan(id));
        var suspended = await Send(new SuspendBillingPlan(id, "Contract în renegociere", plan.Header.RowVersion));
        Assert.DoesNotContain(await Send(new GetBillingPlanForecast(from, to)), r => r.BillingPlanId == id);
        Assert.Equal(1, await Events(id, PlanFacturareModificat.Suspended));

        // Valorile istoricului vin din aplicatie, dintr-o citire fara blocare: versiunea dinaintea suspendarii e refuzata de procedura, sub blocare (52017).
        var stale = await Assert.ThrowsAnyAsync<Exception>(() => InTransaction(services => services.GetRequiredService<IBillingPlanStore>().IndexAsync(
            Database.CompanyId, id, Today, 4m, BillingIndexation.SourceManual, null, null, new BillingIndexedAmounts(0m, 0m), plan.Header.RowVersion, 1, Ct)));
        Assert.True(stale is ErpException { Code: "SALES_CONCURRENCY_CONFLICT" } or Microsoft.Data.SqlClient.SqlException { Number: 52017 }, stale.Message);
        Assert.Empty((await Send(new GetBillingPlan(id))).Indexations);

        // Indexarea manuala si incheierea se anunta si ele.
        var manual = await Send(new IndexBillingPlan(id, 4m, Today, suspended.RowVersion));
        Assert.Equal(BillingIndexation.SourceManual, Assert.Single((await Send(new GetBillingPlan(id))).Indexations).Source);
        Assert.Equal(1, await Events(id, PlanFacturareModificat.Indexed));
        await Send(new CloseBillingPlan(id, manual.RowVersion));
        Assert.Equal(1, await Events(id, PlanFacturareModificat.Closed));
    }

    [Fact]
    public async Task A_plan_refuses_the_dimensions_of_another_company_on_the_header_and_on_the_lines()
    {
        var (partner, unit, vat) = await Ensure("Plan Firma Straina SRL");
        Task<int> Dimension(int company, string type) => CompanyRows.DimensionAsync(Database.ConnectionString, company, type);
        var line = new BillingPlanLineInput(null, null, "Abonament", unit, 1m, 10m, vat, null, null, null, null);
        var plan = Plan(partner, BillingFrequency.Monthly, ThisMonth, 0, [line]);

        // SP-25 (R115).
        var (center, project) = (await Dimension(Database.OtherCompanyId, "COST_CENTER"), await Dimension(Database.OtherCompanyId, "PROJECT"));
        SaveBillingPlan[] foreign = [plan with { CostCenterId = center }, plan with { ProjectId = project }, plan with { Lines = [line with { CostCenterId = center }] },
            plan with { Lines = [line with { ProjectId = project }] }];
        foreach (var refused in foreign)
        {
            Assert.Equal("SALES_INVALID_REFERENCE", (await Assert.ThrowsAsync<ErpException>(() => Send(refused))).Code);
        }

        (center, project) = (await Dimension(Database.CompanyId, "COST_CENTER"), await Dimension(Database.CompanyId, "PROJECT"));
        await Send(plan with { CostCenterId = center, ProjectId = project, Lines = [line with { CostCenterId = center, ProjectId = project }] });
    }
}
