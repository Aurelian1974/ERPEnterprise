using System.Collections.Concurrent;
using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Sales.Application;
using Erp.Sales.Application.BillingPlans;
using Erp.Sales.Application.Consignment;
using Erp.Sales.Application.DeliveryNotes;
using Erp.Sales.Application.Invoices;
using Erp.Sales.Application.Orders;
using Erp.Sales.Application.Pricing;
using Erp.Sales.Application.Quotes;
using Erp.Sales.Application.Settings;
using Erp.Sales.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Sales.Tests.Sql;

/// <summary>
/// Vanzari V5.2 pe baza reala: avansul pe cote si regularizarea lui (V5-A5), factura recurenta o singura data pe perioada (V5-A7), facturarea in masa in care
/// o factura cu eroare nu opreste restul (V5-A3) si factura de consignatie cu iesirea din gestiunea clientului.
/// </summary>
[Trait("Category", "Integration")]
public sealed class InvoicingV52IntegrationTests(SalesDatabase database) : SalesTestBase(database), IClassFixture<SalesDatabase>
{
    private static readonly DateOnly Today = SalesDays.Today(TimeProvider.System);

    private static string Unique(string prefix) => prefix + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAsync<ErpException>(action)).Code;

    protected override void Configure(IServiceCollection services)
    {
        services.AddSingleton<IStockLedger, FakeStockLedger>();
        services.AddSingleton<IViesClient, FakeVies>();
        services.AddSingleton<ISystemContextScope, EnteredCompanies>();
    }

    /// <summary>Un serviciu (rularea in masa, planurile scadente) in scope-ul lui, fara tranzactie: fiecare comanda trimisa are tranzactia ei.</summary>
    private async Task<T> Run<T>(Func<IServiceProvider, Task<T>> work)
    {
        await using var provider = Services(null, null);
        await using var scope = provider.CreateAsyncScope();
        return await work(scope.ServiceProvider);
    }

    private async Task Ensure()
    {
        FakeVies.Valid = true;
        await InTransaction(services => services.GetRequiredService<ISalesSettingsStore>().EnsureAsync(Database.CompanyId, 1, Ct));
        await Query<int>("UPDATE sales.SalesSettings SET ReservationHorizonDays = 14, ReserveOnConfirm = 1, PromiseMode = 1 WHERE CompanyId = @C; SELECT 1;",
            new { C = Database.CompanyId });
    }

    private Task<int> Transaction(string code) =>
        Query<int>("SELECT TOP (1) Id FROM core.TransactionType WHERE Module = 'sales' AND Code = @Code AND (CompanyId = @C OR CompanyId IS NULL) ORDER BY CompanyId DESC",
            new { Code = code, C = Database.CompanyId });

    private Task<int> Vat(string code) => Query<int>("SELECT TOP (1) Id FROM core.VatRate WHERE Code = @Code ORDER BY ValidFrom DESC", new { Code = code });

    private async Task<int> PriceList(bool asDefault = false)
    {
        var list = await Send(new SavePriceList(null, Unique("FV"), "Lista V5.2", PriceListKind.Sales, "RON", false, null, 0m, null, null, false, Today,
            null, null, false, true, null));
        if (asDefault)
        {
            await Query<int>("UPDATE sales.PriceList SET IsDefault = 0 WHERE CompanyId = @C AND Id <> @L; UPDATE sales.PriceList SET IsDefault = 1 WHERE Id = @L; SELECT 1;",
                new { C = Database.CompanyId, L = list.Id });
        }

        return list.Id;
    }

    private async Task<int> Item(int listId, decimal price, string vatCode = "S21", bool stockable = true)
    {
        var code = Unique("V");
        var itemId = await Query<int>("""
            DECLARE @Base int, @Set int;
            SELECT TOP (1) @Set = l.UomSetId, @Base = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
            INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
            VALUES (@Code, N'Articol ' + @Code, 1, @Set, @Base, (SELECT TOP (1) Id FROM core.VatRate WHERE Code = @Vat ORDER BY ValidFrom DESC), @Stockable, 1);
            DECLARE @ItemId int = SCOPE_IDENTITY();
            INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@ItemId, @Base, 1);
            SELECT @ItemId;
            """, new { Code = code, Stockable = stockable, Vat = vatCode });
        var variant = await Query<int>("INSERT INTO core.ItemVariant (ItemId, Code, Name, CreatedBy) VALUES (@ItemId, @Code, @Name, 1); SELECT CAST(SCOPE_IDENTITY() AS int);",
            new { ItemId = itemId, Code = code, Name = $"Articol {code}" });
        await Send(new SavePriceListLine(null, listId, variant, null, 0m, price, null, Today, null, false, null, null));
        return variant;
    }

    private async Task<SalesOrderDetail> ConfirmedOrder(int partnerId, int listId, int warehouseId, params (int Variant, decimal Qty)[] lines)
    {
        var saved = await Send(new SaveSalesOrder(Id: null, TransactionTypeId: null, DocDate: Today, PartnerId: partnerId, DeliveryPointId: null, SalesAgentId: null,
            SalesChannelId: null, CustomerOrderRef: Unique("PO-"), CustomerOrderDate: Today, CurrencyCode: "RON", PriceListId: listId, PaymentTermDays: null,
            PaymentMethodId: null, ShippingMethodId: null, Incoterm: null, IncotermPlace: null, WarehouseId: warehouseId, RequestedDate: null,
            AllowPartialDelivery: null, ReservationPriority: 3, AdvancePct: null, NoteToCustomer: null, NoteToWarehouse: null, InternalNote: null,
            Lines: [.. lines.Select(l => new SalesOrderLineInput(null, QuoteLineKind.Item, l.Variant, null, l.Qty, null, null, 0m, null, null, null, null))],
            RowVersion: null));
        await Send(new ConfirmSalesOrder(saved.Id, saved.RowVersion));
        await Query<int>("UPDATE sales.SalesOrder SET CreditHold = 0, CreditHoldReason = NULL WHERE Id = @Id; SELECT 1;", new { saved.Id });
        return await Send(new GetSalesOrder(saved.Id));
    }

    private async Task<SalesDeliveryNoteDetail> DeliveredAll(SalesOrderDetail order)
    {
        var saved = await Send(new GenerateDeliveryNote(await Transaction("AV-CV"),
            [.. order.Lines.Select(l => new GenerationPick(SalesDocumentTypes.Order, order.Header.Id, l.Id, l.Qty, null, null))]));
        await Send(new ValidateDeliveryNote(saved.Id, saved.RowVersion));
        return await Send(new GetDeliveryNote(saved.Id));
    }

    private async Task<SalesDocumentSaved> InvoiceAll(SalesDeliveryNoteDetail note) =>
        await Send(new GenerateInvoice(await Transaction("FV-AV"),
            [.. note.Lines.Select(l => new GenerationPick(SalesDocumentTypes.DeliveryNote, note.Header.Id, l.Id, l.Qty, null, null))]));

    [Fact]
    [Trait("Criteriu", "02.03-V5-A5")]
    public async Task An_advance_is_split_per_vat_rate_and_settled_on_the_final_invoice_which_leaves_the_rest_to_pay()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Pensiunea Ariesul SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var list = await PriceList();
        var water = await Item(list, 10m, "R11");
        var tea = await Item(list, 1m);
        FakeStockLedger.Costs[water] = 6m;
        FakeStockLedger.Costs[tea] = 0.5m;

        // Comanda: 4.110,00 la 11 % (TVA 452,10) si 1.392,00 la 21 % (TVA 292,32), total 6.246,42.
        var order = await ConfirmedOrder(partner, list, warehouse, (water, 411m), (tea, 1392m));
        Assert.Equal(6246.42m, order.Header.TotalAmount);

        // Avansul peste valoarea comenzii e refuzat (52520); 3.123,21 se imparte proportional pe cote: 2.055,00 + 226,05 si 696,00 + 146,16.
        Assert.Equal("SALES_ADVANCE_OVER_BALANCE", await Error(() => Send(new IssueAdvanceInvoice(null, null, order.Header.Id, null, 7000m, Today, Today, null,
            null, null, null))));
        var advance = await Send(new IssueAdvanceInvoice(null, null, order.Header.Id, null, 3123.21m, Today, Today, null, null, null, null));
        var advanceInvoice = await Send(new GetInvoice(advance.Id));
        Assert.Equal((SalesInvoiceKind.Advance, "FV-AVS", 3123.21m, Today), (advanceInvoice.Header.InvoiceKind, advanceInvoice.Header.TransactionCode,
            advanceInvoice.Header.TotalAmount, advanceInvoice.Header.TaxPointDate));
        Assert.Equal([(11m, 2055m, 226.05m), (21m, 696m, 146.16m)],
            advanceInvoice.Lines.Select(l => (l.VatPercent, l.NetAmount, l.VatAmount)).OrderBy(l => l.VatPercent));
        Assert.All(advanceInvoice.Lines, l => Assert.StartsWith("Avans conform comenzii", l.Description));
        var advanceState = await Send(new ValidateInvoice(advance.Id, advance.RowVersion));
        Assert.Equal(2, (await Send(new GetOpenAdvances(partner))).Count(a => a.AdvanceInvoiceId == advance.Id));

        // Factura finala din aviz: 5.502,00 + 744,42; regularizarea propusa pe cote lasa de plata 2.751,00 + 372,21 = 3.123,21.
        var note = await DeliveredAll(order);
        var final = await InvoiceAll(note);
        var settled = await Send(new SettleAdvances(final.Id, null, final.RowVersion));
        var invoice = await Send(new GetInvoice(final.Id));
        Assert.Equal((2751m, 372.21m, 3123.21m), (invoice.Header.NetAmount, invoice.Header.VatAmount, invoice.Header.TotalAmount));
        var settlement = invoice.Lines.Where(l => l.AdvanceInvoiceId == advance.Id).OrderBy(l => l.VatPercent).ToList();
        Assert.Equal([(-2055m, -226.05m), (-696m, -146.16m)], settlement.Select(l => (l.NetAmount, l.VatAmount)));
        Assert.All(settlement, l => Assert.Equal(advanceState.Number, l.AdvanceInvoiceNumber));
        await Send(new ValidateInvoice(final.Id, settled.RowVersion));
        Assert.DoesNotContain(await Send(new GetOpenAdvances(partner)), a => a.AdvanceInvoiceId == advance.Id);

        // Contarea: regularizarea apare ca 419 (componenta Advance) negativa in blocul facturii finale.
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%FacturaEmisa%' AND Payload LIKE '%' + @N + '%' AND Payload LIKE '%\"Advance\"%'",
            new { N = (await Send(new GetInvoice(final.Id))).Header.Number }));

        // Un avans regularizat integral nu se mai regularizeaza (52520).
        var second = await ConfirmedOrder(partner, list, warehouse, (tea, 100m));
        var secondFinal = await InvoiceAll(await DeliveredAll(second));
        Assert.Equal("SALES_ADVANCE_OVER_BALANCE", await Error(() => Send(new SettleAdvances(secondFinal.Id, [new AdvanceSettlementInput(advance.Id)],
            secondFinal.RowVersion))));
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-4.7")]
    public async Task An_approved_penalty_calculation_becomes_one_draft_invoice_per_partner_outside_the_vat_base_whose_validation_reports_the_calculation()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Client Penalitati SRL");
        var calculation = Random.Shared.Next(100_000, 900_000);
        var evt = new Finance.Contracts.Settlement.PenalitatiCalculate(calculation, "PEN-" + calculation, Today, Today.AddDays(-30), Today,
        [
            new Finance.Contracts.Settlement.PenalitatiPartener(partner, "RON", 52.60m,
            [
                new Finance.Contracts.Settlement.PenalitateLinie(1, 1, "FV-100", Today.AddDays(-40), Today.AddDays(-30), Today, 21, 600m, 0.1m, null, 12.60m),
                new Finance.Contracts.Settlement.PenalitateLinie(2, 1, "FV-100", Today.AddDays(-40), null, null, 0, 1000m, null, null, 40m),
            ]),
        ]) { CompanyId = Database.CompanyId };

        // Consumatorul de doua ori (reluare): o singura ciorna.
        await InTransaction(sp => sp.GetRequiredService<PenaltyInvoices>().CreateAsync(evt, Ct));
        await InTransaction(sp => sp.GetRequiredService<PenaltyInvoices>().CreateAsync(evt, Ct));
        var ids = await QueryList<long>("SELECT InvoiceId FROM sales.PenaltyInvoice WHERE PenaltyCalculationId = @C AND CompanyId = @Company",
            new { C = calculation, Company = Database.CompanyId });
        var invoice = await Send(new GetInvoice(Assert.Single(ids)));
        Assert.Equal((SalesInvoiceStatus.Draft, partner, 52.60m, 0m), (invoice.Header.Status, invoice.Header.PartnerId, invoice.Header.TotalAmount,
            invoice.Header.VatAmount));
        Assert.All(invoice.Lines, l => Assert.Equal(("E", PenaltyInvoices.ExemptionCode), (l.VatCategoryCode, l.VatExemptionReasonCode)));
        Assert.Contains("FV-100", invoice.Lines[0].Description, StringComparison.Ordinal);
        Assert.StartsWith("Sumă fixă", invoice.Lines[1].Description, StringComparison.Ordinal);

        await Send(new ValidateInvoice(invoice.Header.Id, invoice.Header.RowVersion));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%FacturaEmisa%' AND Payload LIKE @Like",
            new { Like = $"%\"penaltyCalculationId\":{calculation}%" }));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V5-A7")]
    public async Task A_billing_plan_bills_each_period_once_and_replaces_the_period_in_the_line_text()
    {
        Assert.SkipWhen(Today.Day > 28, "Ziua planului e cel mult 28.");
        await Ensure();
        var partner = await Database.CreatePartner("Abonament Mentenanta SRL");
        var unit = await Query<int>("SELECT TOP (1) Id FROM core.UnitOfMeasure ORDER BY Id");
        var vat = await Vat("S21");
        var start = new DateOnly(Today.Year, Today.Month, 1);
        SaveBillingPlan Plan(IReadOnlyList<BillingPlanLineInput> lines) => new(null, partner, "CTR-" + Unique(""), "RON", BillingFrequency.Monthly, 1, 1, 1, start,
            null, 0, null, false, 30, null, null, null, null, lines, null);

        // Articolul stocabil nu intra in plan (52541).
        var stock = await Item(await PriceList(), 5m);
        Assert.Equal("SALES_BILLING_PLAN_STOCK_ITEM", await Error(() => Send(Plan([new BillingPlanLineInput(null, stock, null, null, 1m, 5m, vat, null, null, null,
            null)]))));

        var saved = await Send(Plan([new BillingPlanLineInput(null, null, "Mentenanță {perioada}", unit, 1m, 1500m, vat, null, null, null, null)]));
        var activated = await Send(new ActivateBillingPlan(saved.Id, saved.RowVersion));
        var plan = await Send(new GetBillingPlan(saved.Id));
        Assert.Equal((BillingPlanStatus.Active, start, start), (plan.Header.Status, plan.Header.NextPeriodStart, plan.Header.NextBillingDate));
        Assert.NotNull(plan.Header.Number);

        // Jobul: o singura factura pentru luna curenta, cu perioada in text; o a doua rulare nu dubleaza.
        var first = await Run(sp => sp.GetRequiredService<BillingPlansRunner>().RunDueAsync(Today, Ct));
        Assert.Empty(first.Errors);
        var again = await Run(sp => sp.GetRequiredService<BillingPlansRunner>().RunDueAsync(Today, Ct));
        plan = await Send(new GetBillingPlan(saved.Id));
        var billed = Assert.Single(plan.Invoices);
        Assert.Equal((start, start.AddMonths(1).AddDays(-1)), (billed.PeriodFrom, billed.PeriodTo));
        Assert.DoesNotContain(again.Errors, e => e.Contains(plan.Header.Number!, StringComparison.Ordinal));
        var invoice = await Send(new GetInvoice(billed.InvoiceId));
        Assert.Equal((SalesInvoiceKind.Recurring, "FV-REC", 1815m), (invoice.Header.InvoiceKind, invoice.Header.TransactionCode, invoice.Header.TotalAmount));
        Assert.Equal($"Mentenanță {BillingCalendar.PeriodText(billed.PeriodFrom, billed.PeriodTo)}", invoice.Lines[0].Description);

        // Perioada deja facturata e refuzata in baza chiar daca programarea e data inapoi (52540).
        await Query<int>("UPDATE sales.BillingPlan SET NextPeriodStart = @S, NextBillingDate = @S WHERE Id = @Id; SELECT 1;",
            new { S = start.ToDateTime(TimeOnly.MinValue), saved.Id });
        Assert.Equal("SALES_BILLING_PERIOD_BILLED", await Error(() => Send(new RunBillingPlan(saved.Id, Today))));
        Assert.Single((await Send(new GetBillingPlan(saved.Id))).Invoices);
        _ = activated;
    }

    [Fact]
    [Trait("Criteriu", "02.03-V5-A3")]
    public async Task Mass_invoicing_creates_one_invoice_per_group_and_a_failing_invoice_does_not_stop_the_others()
    {
        await Ensure();
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var list = await PriceList();
        var item = await Item(list, 4m);
        FakeStockLedger.Costs[item] = 2m;
        var partners = new[] { await Database.CreatePartner("Masa Unu SRL"), await Database.CreatePartner("Masa Doi SRL"), await Database.CreatePartner("Masa Kunde GmbH") };
        await Query<int>("UPDATE core.Partner SET CountryCode = 'DE', FiscalCode = N'DE987654321', VatPayer = 1 WHERE Id = @Id; SELECT 1;", new { Id = partners[2] });
        foreach (var p in partners)
        {
            await DeliveredAll(await ConfirmedOrder(p, list, warehouse, (item, 10m)));
        }

        // Propunerea: o factura pe client (gruparea implicita); clientul UE cu VIES invalid pica la validare, restul se valideaza.
        var filter = new MassInvoicingFilter(Today, warehouse, null, null, null);
        var preview = await Send(new PreviewMassInvoicing(filter));
        Assert.Equal(3, preview.Proposals.Count(p => partners.Contains(p.PartnerId)));
        FakeVies.Valid = false;
        var run = await Run(sp => sp.GetRequiredService<MassInvoicingRunner>().RunAsync(filter, null, true, false, Ct));
        FakeVies.Valid = true;
        Assert.True(run.IsFinished);
        Assert.Equal((2, 1), (run.InvoiceCount, run.FailedCount));
        var failed = Assert.Single(run.Items, i => i.Status == MassInvoicingItemStatus.Failed);
        Assert.Equal((partners[2], "SALES_INV_VIES_INVALID"), (failed.PartnerId, failed.ErrorCode));

        // Numerele facturilor validate sunt continue, in ordinea rularii.
        var numbers = run.Items.Where(i => i.Status == MassInvoicingItemStatus.Validated).OrderBy(i => i.Seq).Select(i => long.Parse(i.InvoiceNumber![^6..])).ToList();
        Assert.Equal(numbers[0] + 1, numbers[1]);
        Assert.Contains(await Send(new GetMassInvoicingRuns()), r => r.Id == run.Id);

        // A doua rulare nu mai gaseste avizele facturate; avizul clientului cu eroare ramane de facturat.
        var after = await Send(new PreviewMassInvoicing(filter));
        Assert.Equal([partners[2]], after.Proposals.Where(p => partners.Contains(p.PartnerId)).Select(p => p.PartnerId));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V5-A3")]
    public async Task The_automatic_mass_invoicing_runs_only_at_the_hour_of_the_company_and_only_when_it_is_on()
    {
        await Ensure();
        Task Set(int mode, string at) => Query<int>("UPDATE sales.SalesSettings SET MassInvoicingMode = @Mode, MassInvoicingTime = @At WHERE CompanyId = @C; SELECT 1;",
            new { Mode = mode, At = at, C = Database.CompanyId });
        Task RunAt(int hour) => Run(sp => new Infrastructure.Invoices.MassInvoicingJob(sp.GetRequiredService<IServiceScopeFactory>(), new AtHour(hour),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<Infrastructure.Invoices.MassInvoicingJob>.Instance).RunAsync(Ct));

        await Set(1, "23:59");
        await RunAt(22);
        await Set(0, "23:59");
        await RunAt(23);
        Assert.Empty(EnteredCompanies.All);
        await Set(1, "23:59");
        await RunAt(23);
        Assert.Equal([Database.CompanyId], EnteredCompanies.All);
        await Set(0, "20:00");
    }

    [Fact]
    [Trait("Criteriu", "02.03-V5-A3")]
    [Trait("Regula", "NET-14")]
    public async Task The_mass_invoicing_proposal_rounds_the_open_rest_of_a_note_with_the_rounding_mode_of_the_company()
    {
        // sales.usp_MassInvoicing_Candidates: avizul de 1 buc × 1,00 leu (1,00 + TVA 21 % 0,21 = 1,21), cu 0,5 buc deja pe o factura in ciorna: restul cu
        // TVA e 1,21 × 0,5 / 1 = 0,605. Modul implicit: 0,61; modul 0 (la par): 0,60 (R112). Documentele se fac pe modul implicit.
        await Ensure();
        var partner = await Database.CreatePartner("Masa Rotunjire SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var list = await PriceList();
        var item = await Item(list, 1m);
        FakeStockLedger.Costs[item] = 0.5m;
        var note = await DeliveredAll(await ConfirmedOrder(partner, list, warehouse, (item, 1m)));
        await Send(new GenerateInvoice(await Transaction("FV-AV"),
            [new GenerationPick(SalesDocumentTypes.DeliveryNote, note.Header.Id, note.Lines[0].Id, 0.5m, null, null)]));
        Assert.Equal((1m, 0.21m, 1m), await Query<(decimal NetAmount, decimal VatAmount, decimal QtyBase)>(
            "SELECT NetAmount, VatAmount, QtyBase FROM sales.SalesDeliveryNoteLine WHERE Id = @Id", new { note.Lines[0].Id }));

        var filter = new MassInvoicingFilter(Today, warehouse, null, null, partner);
        async Task<decimal> Amount() => Assert.Single((await Send(new PreviewMassInvoicing(filter))).Proposals, p => p.PartnerId == partner).Amount;

        Assert.Equal(0.61m, await Amount());
        await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.ToEven);
        try
        {
            Assert.Equal(0.60m, await Amount());
        }
        finally
        {
            // Celelalte teste ale clasei lucreaza pe politica implicita.
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.AwayFromZero);
        }
    }

    [Fact]
    public async Task A_consignment_invoice_bills_the_validated_report_and_issues_the_goods_from_the_customer_warehouse()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Consignatie Facturare SRL");
        var atCustomer = FakeWarehouseLookup.Add(Database.CompanyId, WarehouseKind.AtThirdParty, partner);
        var list = await PriceList(asDefault: true);
        var item = await Item(list, 7m);
        FakeStockLedger.Costs[item] = 1.5m;
        FakeStockLedger.OnHand[(atCustomer, item)] = 600m;
        var report = await Send(new SaveConsignmentReport(null, Today, partner, atCustomer, Today.AddDays(-30), Today, 1, null,
            [new ConsignmentReportLineInput(item, 420m)], null));

        // Raportul nevalidat nu se factureaza.
        Assert.Equal("SALES_INV_SOURCE_INVOICED", await Error(() => Send(new GenerateConsignmentInvoice(report.Id))));
        await Send(new ValidateConsignmentReport(report.Id, report.RowVersion));

        // Ciorna FV-CSG cu pretul listei: 420 × 7 = 2.940 + TVA 617,40.
        var draft = await Send(new GenerateConsignmentInvoice(report.Id));
        var invoice = await Send(new GetInvoice(draft.Id));
        Assert.Equal((SalesInvoiceKind.Consignment, "FV-CSG", 2940m, 617.40m), (invoice.Header.InvoiceKind, invoice.Header.TransactionCode,
            invoice.Header.NetAmount, invoice.Header.VatAmount));

        // Validarea: iesirea ISSUE_SALE din gestiunea clientului, costul pe factura, raportul facturat; un al doilea raport-factura e refuzat.
        await Send(new ValidateInvoice(draft.Id, draft.RowVersion));
        var posting = FakeStockLedger.Postings[draft.Id];
        Assert.Equal([("ISSUE_SALE", -420m)], posting.Lines.Select(l => (l.MovementTypeCode, l.QtyBase)));
        Assert.Equal(630m, (await Send(new GetInvoice(draft.Id))).Header.CostAmountRon);
        Assert.Equal(4, await Query<int>("SELECT CAST([Status] AS int) FROM sales.ConsignmentReport WHERE Id = @Id", new { report.Id }));
        Assert.Equal("SALES_INV_SOURCE_INVOICED", await Error(() => Send(new GenerateConsignmentInvoice(report.Id))));
    }

    /// <summary>
    /// R203 (f), (j), (l), cap-coada prin validarea facturii. Clientul blocat in firma: factura din raportul de consum validat si factura din aviz cu
    /// regularizarea unui avans validat se valideaza (toate liniile au sursa validata); factura de avans si factura din comanda (FV-CV) sunt refuzate.
    /// Fara blocare: regularizarea unui avans stornat intre timp (starea 8) e refuzata la validare (52520), iar linia din comanda cere comanda inca
    /// confirmata (anulata, starea 9: refuzata).
    /// </summary>
    [Fact]
    [Trait("Criteriu", "R203")]
    public async Task A_blocked_customer_is_invoiced_from_a_consignment_report_or_with_a_settled_advance_but_not_in_advance_or_from_an_order()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Client Blocat Surse SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var atCustomer = FakeWarehouseLookup.Add(Database.CompanyId, WarehouseKind.AtThirdParty, partner);
        var list = await PriceList(asDefault: true);
        var goods = await Item(list, 10m);
        var service = await Item(list, 50m, stockable: false);
        FakeStockLedger.Costs[goods] = 6m;
        FakeStockLedger.OnHand[(atCustomer, goods)] = 100m;

        // Ciornele de dinainte de blocare. Raportul de consum validat si factura lui (FV-CSG).
        var report = await Send(new SaveConsignmentReport(null, Today, partner, atCustomer, Today.AddDays(-30), Today, 1, null,
            [new ConsignmentReportLineInput(goods, 20m)], null));
        await Send(new ValidateConsignmentReport(report.Id, report.RowVersion));
        var consignment = await Send(new GenerateConsignmentInvoice(report.Id));

        // Comanda de 1.210,00 cu avans validat de 605,00, livrata si facturata din aviz, cu regularizarea avansului.
        var order = await ConfirmedOrder(partner, list, warehouse, (goods, 100m));
        var advance = await Send(new IssueAdvanceInvoice(null, null, order.Header.Id, null, 605m, Today, Today, null, null, null, null));
        await Send(new ValidateInvoice(advance.Id, advance.RowVersion));
        var final = await InvoiceAll(await DeliveredAll(order));
        var settled = await Send(new SettleAdvances(final.Id, null, final.RowVersion));

        // O factura de avans ramasa in ciorna si o factura din comanda de servicii (FV-CV).
        var second = await ConfirmedOrder(partner, list, warehouse, (goods, 10m));
        var advanceDraft = await Send(new IssueAdvanceInvoice(null, null, second.Header.Id, null, 50m, Today, Today, null, null, null, null));
        var serviceOrder = await ConfirmedOrder(partner, list, warehouse, (service, 2m));
        var fromOrder = await Send(new GenerateInvoice(await Transaction("FV-CV"),
            [new GenerationPick(SalesDocumentTypes.Order, serviceOrder.Header.Id, serviceOrder.Lines[0].Id, 2m, null, null)]));

        Task<int> AdvanceStatus(byte status) =>
            Query<int>("UPDATE sales.SalesInvoice SET [Status] = @S WHERE Id = @Id; SELECT 1;", new { S = status, advance.Id });
        Task<int> OrderStatus(byte status) =>
            Query<int>("UPDATE sales.SalesOrder SET [Status] = @S WHERE Id = @Id; SELECT 1;", new { S = status, serviceOrder.Header.Id });

        // Fara blocare (j): avansul stornat (8) dupa salvarea regularizarii nu se mai regularizeaza la validare.
        await AdvanceStatus(8);
        Assert.Equal("SALES_ADVANCE_OVER_BALANCE", await Error(() => Send(new ValidateInvoice(final.Id, settled.RowVersion))));
        await AdvanceStatus(3);
        // Fara blocare (l): linia din comanda anulata (9) intre timp e refuzata la validare.
        await OrderStatus(9);
        Assert.Equal("SALES_ORDER_LOCKED", await Error(() => Send(new ValidateInvoice(fromOrder.Id, fromOrder.RowVersion))));
        await OrderStatus((byte)serviceOrder.Header.Status);

        await Query<int>("""
            UPDATE sales.CustomerTerms SET IsBlocked = 1, BlockReason = N'Litigiu' WHERE CompanyId = @C AND PartnerId = @P;
            IF @@ROWCOUNT = 0
                INSERT INTO sales.CustomerTerms (CompanyId, PartnerId, CustomerGroupId, CurrencyCode, IsBlocked, BlockReason, CreatedBy)
                SELECT @C, @P, (SELECT TOP (1) Id FROM sales.CustomerGroup ORDER BY Id), 'RON', 1, N'Litigiu', 1;
            SELECT 1;
            """, new { C = Database.CompanyId, P = partner });

        // Refuzate: factura de avans (nu are document anterior), factura din comanda (comanda nu e document de livrare) si regularizarea unui avans stornat.
        Assert.Equal("SALES_CUSTOMER_BLOCKED", await Error(() => Send(new ValidateInvoice(advanceDraft.Id, advanceDraft.RowVersion))));
        Assert.Equal("SALES_CUSTOMER_BLOCKED", await Error(() => Send(new ValidateInvoice(fromOrder.Id, fromOrder.RowVersion))));
        await AdvanceStatus(8);
        Assert.Equal("SALES_CUSTOMER_BLOCKED", await Error(() => Send(new ValidateInvoice(final.Id, settled.RowVersion))));
        await AdvanceStatus(3);

        // Validate: toate liniile au ca sursa un document validat inaintea blocarii.
        Assert.Equal(SalesInvoiceStatus.Validated, (await Send(new ValidateInvoice(consignment.Id, consignment.RowVersion))).Status);
        Assert.Equal(SalesInvoiceStatus.Validated, (await Send(new ValidateInvoice(final.Id, settled.RowVersion))).Status);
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
            ((FakeContext)context).CompanyId = companyId;
        }
    }
}
