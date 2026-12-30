using Erp.Core.Contracts;
using Erp.Finance.Contracts.Settlement;
using Erp.Inventory.Contracts;
using Erp.Sales.Application;
using Erp.Sales.Application.Analysis;
using Erp.Sales.Application.Credits;
using Erp.Sales.Application.DeliveryNotes;
using Erp.Sales.Application.Invoices;
using Erp.Sales.Application.Orders;
using Erp.Sales.Application.Pricing;
using Erp.Sales.Application.Quotes;
using Erp.Sales.Application.Returns;
using Erp.Sales.Application.Settings;
using Erp.Sales.Contracts;
using Erp.Sales.Infrastructure.Analysis;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Erp.Sales.Tests.Sql;

/// <summary>Partea incasata a unei facturi, ca in Finante F3 (fals): suma data pe identificatorul documentului, in moneda facturii.</summary>
public sealed class FakeAllocations : IOpenItemAllocationQuery
{
    public static System.Collections.Concurrent.ConcurrentDictionary<long, decimal> Allocated => PerTestClass.Get<System.Collections.Concurrent.ConcurrentDictionary<long, decimal>>(typeof(FakeAllocations));

    public Task<decimal> GetAllocatedAmountAsync(int companyId, string sourceDocumentType, long sourceDocumentId, CancellationToken ct) =>
        Task.FromResult(Allocated.GetValueOrDefault(sourceDocumentId));

    public Task<IReadOnlyDictionary<long, decimal>> GetAllocatedAmountsAsync(int companyId, string sourceDocumentType, IReadOnlyCollection<long> sourceDocumentIds,
        CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<long, decimal>>(Allocated.Where(a => sourceDocumentIds.Contains(a.Key)).ToDictionary());
}

/// <summary>
/// Rapoartele si comisioanele pe baza reala (02.03, V7.1): faptul de vanzare scris la validare, corectia de cost si marja definitiva, reatribuirea, tintele,
/// extrasul de comision pe incasari, nivelul de servire, drumul documentului, vizibilitatea si ascunderea marjei.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SalesAnalysisIntegrationTests(SalesDatabase database) : SalesTestBase(database), IClassFixture<SalesDatabase>
{
    private static readonly DateOnly Today = SalesDays.Today(TimeProvider.System);

    private static readonly DateOnly Month = new(Today.Year, Today.Month, 1);

    private static string Unique(string prefix) => prefix + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAsync<ErpException>(action)).Code;

    protected override void Configure(IServiceCollection services)
    {
        services.AddSingleton<IStockLedger, FakeStockLedger>();
        services.AddSingleton<IViesClient, FakeVies>();
        services.AddSingleton<IOpenItemAllocationQuery, FakeAllocations>();
        services.AddSingleton<ISystemContextScope, SameCompany>();
    }

    private async Task Ensure()
    {
        FakeVies.Valid = true;
        await InTransaction(services => services.GetRequiredService<ISalesSettingsStore>().EnsureAsync(Database.CompanyId, 1, Ct));
        await Query<int>("""
            UPDATE sales.SalesSettings SET ReservationHorizonDays = 14, ReserveOnConfirm = 1, PromiseMode = 1, ReturnQualityCheck = 0, AutoCreditOnReturn = 1
            WHERE CompanyId = @C; SELECT 1;
            """, new { C = Database.CompanyId });
    }

    private Task<int> Transaction(string code) =>
        Query<int>("SELECT TOP (1) Id FROM core.TransactionType WHERE Module = 'sales' AND Code = @Code AND (CompanyId = @C OR CompanyId IS NULL) ORDER BY CompanyId DESC",
            new { Code = code, C = Database.CompanyId });

    private Task<int> Reason(string code) => Query<int>("SELECT Id FROM sales.ReasonCode WHERE CodeKey = @Code", new { Code = code });

    /// <summary>Un agent intern nou, legat de un utilizator nou cu rolul dat (implicit sef de vanzari: vede toate datele).</summary>
    private async Task<(int AgentId, int UserId)> Agent(string name, string role = "SEF_VANZARI", int? managerId = null)
    {
        var userId = await Database.CreateUser(name, role);
        var agentId = await Query<int>("""
            INSERT INTO sales.SalesAgent (CompanyId, Code, Name, UserId, AgentKind, ManagerAgentId, ValidFrom, CreatedBy)
            VALUES (@C, @Code, @Name, @UserId, 1, @Manager, '2020-01-01', 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { C = Database.CompanyId, Code = Unique("AG"), Name = name, UserId = userId, Manager = managerId });
        return (agentId, userId);
    }

    private async Task<(int ListId, int Variant)> Catalog(decimal price)
    {
        var code = Unique("A");
        var itemId = await Query<int>("""
            DECLARE @Base int, @Set int;
            SELECT TOP (1) @Set = l.UomSetId, @Base = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
            INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
            VALUES (@Code, N'Articol ' + @Code, 1, @Set, @Base, (SELECT TOP (1) Id FROM core.VatRate WHERE Code = N'S21' ORDER BY ValidFrom DESC), 1, 1);
            DECLARE @ItemId int = SCOPE_IDENTITY();
            INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@ItemId, @Base, 1);
            SELECT @ItemId;
            """, new { Code = code });
        var list = await Send(new SavePriceList(null, Unique("AN"), "Lista analizelor", PriceListKind.Sales, "RON", false, null, 0m, null, null, false, Today,
            null, null, false, true, null));
        var variant = await Query<int>("INSERT INTO core.ItemVariant (ItemId, Code, Name, CreatedBy) VALUES (@ItemId, @Code, @Name, 1); SELECT CAST(SCOPE_IDENTITY() AS int);",
            new { ItemId = itemId, Code = code, Name = $"Ceai {code}" });
        await Send(new SavePriceListLine(null, list.Id, variant, null, 0m, price, null, Today, null, false, null, null));
        return (list.Id, variant);
    }

    private sealed record Delivery(long OrderId, long OrderLineId, SalesDeliveryNoteDetail Note, int Partner, int Variant, int Warehouse);

    /// <summary>O comanda confirmata de qty bucati la pretul dat si avizul validat pentru deliverQty (implicit toata), la costul dat.</summary>
    private async Task<Delivery> Delivered(decimal qty, decimal price, decimal cost, decimal? deliverQty = null)
    {
        var partner = await Database.CreatePartner("Market Analize SRL");
        var (warehouse, _) = FakeWarehouseLookup.AddWithReturn(Database.CompanyId);
        var c = await Catalog(price);
        FakeStockLedger.Costs[c.Variant] = cost;
        var saved = await Send(new SaveSalesOrder(Id: null, TransactionTypeId: null, DocDate: Today, PartnerId: partner, DeliveryPointId: null, SalesAgentId: null,
            SalesChannelId: null, CustomerOrderRef: Unique("PO-"), CustomerOrderDate: Today, CurrencyCode: "RON", PriceListId: c.ListId, PaymentTermDays: null,
            PaymentMethodId: null, ShippingMethodId: null, Incoterm: null, IncotermPlace: null, WarehouseId: warehouse, RequestedDate: null,
            AllowPartialDelivery: null, ReservationPriority: 3, AdvancePct: null, NoteToCustomer: null, NoteToWarehouse: null, InternalNote: null,
            Lines: [new SalesOrderLineInput(null, QuoteLineKind.Item, c.Variant, null, qty, null, null, 0m, null, null, null, null)], RowVersion: null));
        await Send(new ConfirmSalesOrder(saved.Id, saved.RowVersion));
        await Query<int>("UPDATE sales.SalesOrder SET CreditHold = 0, CreditHoldReason = NULL, ApprovalHold = 0 WHERE Id = @Id; SELECT 1;", new { saved.Id });
        var order = await Send(new GetSalesOrder(saved.Id));
        var note = await Send(new GenerateDeliveryNote(await Transaction("AV-CV"),
            [new GenerationPick(SalesDocumentTypes.Order, order.Header.Id, order.Lines[0].Id, deliverQty ?? qty, null, null)]));
        await Send(new ValidateDeliveryNote(note.Id, note.RowVersion));
        return new Delivery(saved.Id, order.Lines[0].Id, await Send(new GetDeliveryNote(note.Id)), partner, c.Variant, warehouse);
    }

    /// <summary>Factura validata a avizului, cu agentul dat pe factura (agentul de pe document ajunge pe randul de vanzare).</summary>
    private async Task<SalesInvoiceDetail> Invoiced(Delivery d, decimal qty, int? agentId = null)
    {
        var draft = await Send(new GenerateInvoice(await Transaction("FV-AV"),
            [new GenerationPick(SalesDocumentTypes.DeliveryNote, d.Note.Header.Id, d.Note.Lines[0].Id, qty, null, null)], null));
        if (agentId is not null)
        {
            await Query<int>("UPDATE sales.SalesInvoice SET SalesAgentId = @A WHERE Id = @Id; SELECT 1;", new { A = agentId, draft.Id });
        }

        var fresh = await Send(new GetInvoice(draft.Id));
        await Send(new ValidateInvoice(fresh.Header.Id, fresh.Header.RowVersion));
        return await Send(new GetInvoice(draft.Id));
    }

    private async Task<SalesInvoiceDetail> Sold(decimal qty, decimal price, decimal cost, int? agentId = null) =>
        await Invoiced(await Delivered(qty, price, cost), qty, agentId);

    private sealed record Fact(long Id, decimal QtyBase, decimal NetAmountRon, decimal CostAmountRon, decimal MarginAmountRon, int? AgentId, bool IsFinal,
        decimal CollectedAmountRon, long? AdjustmentOfLineId, DateTime PeriodMonth);

    private Task<IReadOnlyList<Fact>> Facts(long invoiceId) => QueryList<Fact>("""
        SELECT Id, QtyBase, NetAmountRon, CostAmountRon, MarginAmountRon, AgentId, IsFinal, CollectedAmountRon, AdjustmentOfLineId, PeriodMonth
        FROM sales.SalesFactLine WHERE InvoiceId = @Id ORDER BY Id
        """, new { Id = invoiceId });

    private Task Handle(Func<SalesFactEvents, Task> work) =>
        InTransaction(services => work(ActivatorUtilities.CreateInstance<SalesFactEvents>(services)));

    private Task Collect(long allocationId, SalesInvoiceDetail invoice, decimal amountRon, DateOnly on, long? creditNoteId = null) =>
        Handle(h => h.HandleAsync(new AlocareInregistrata(allocationId, invoice.Header.PartnerId, PartnerRole.Customer,
            new AllocatedOpenItem(allocationId * 10, FacturaEmisa.DocumentType, invoice.Header.Id, "RON", 1m),
            new AllocatedOpenItem(allocationId * 10 + 1, creditNoteId is null ? "Finance.Receipt" : FacturaEmisa.DocumentType, creditNoteId ?? 999, "RON", 1m),
            amountRon, amountRon, amountRon, on, 1, false) { CompanyId = Database.CompanyId }, Ct));

    /// <summary>Mesajul unei alocari pe factura, dupa ce Finante are alocata, in total, suma data (in moneda facturii).</summary>
    private Task Settle(long invoiceId, decimal allocated, long allocationId, decimal amountRon, bool isUndo = false, PartnerRole role = PartnerRole.Customer,
        string type = FacturaEmisa.DocumentType)
    {
        FakeAllocations.Allocated[invoiceId] = allocated;
        return Handle(h => h.HandleAsync(new AlocareInregistrata(allocationId, 1, role, new AllocatedOpenItem(allocationId * 10, type, invoiceId, "RON", 1m),
            new AllocatedOpenItem(allocationId * 10 + 1, "Finance.Receipt", 999, "RON", 1m), amountRon, amountRon, amountRon, Today, 1, isUndo)
            { CompanyId = Database.CompanyId }, Ct));
    }

    private async Task<SalesInvoiceStatus> StatusOf(long invoiceId) => (await Send(new GetInvoice(invoiceId))).Header.Status;

    [Fact]
    [Trait("Criteriu", "02.01-A10")]
    [Trait("Regula", "NET-14")]
    public async Task The_list_value_of_a_credit_note_cancels_the_one_of_the_invoice_on_a_directional_rounding_mode()
    {
        // 0,5 bucati la pretul de lista 0,25 = 0,125. Pe modul 3 (in jos) sales.usp_Fact_Write rotunjeste marimea si pune semnul dupa: factura
        // scrie 0,12, iar nota de credit a returului intreg -0,12; rotunjirea valorii cu semn ar da -0,13 si un rest de -0,01 (R112).
        await Ensure();
        const string ListValue = """
            SELECT f.ListAmountRon FROM sales.SalesFactLine AS f JOIN sales.SalesInvoiceLine AS l ON l.Id = f.InvoiceLineId
            WHERE f.InvoiceId = @Id AND l.ListPrice IS NOT NULL
            """;
        await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.ToNegativeInfinity);
        try
        {
            var d = await Delivered(0.5m, 0.25m, 0.10m);
            var invoice = await Invoiced(d, 0.5m);
            Assert.Equal(0.12m, await Query<decimal>(ListValue, new { invoice.Header.Id }));

            var saved = await Send(new SaveReturn(null, Today, d.Partner, d.Note.Header.Id, await Reason("DETERIORAT"), null, null, null, null, false, null, null,
                [new ReturnLineInput(d.Note.Lines[0].Id, null, 0.5m)], null));
            var received = await Send(new ReceiveReturn(saved.Id, null, saved.RowVersion));
            var creditId = received.CreditNoteId ?? (await Send(new CreateCreditFromReturn(saved.Id))).Id;
            var credit = await Send(new GetInvoice(creditId));
            await Send(new ValidateInvoice(credit.Header.Id, credit.Header.RowVersion));
            Assert.Equal(-0.12m, await Query<decimal>(ListValue, new { Id = creditId }));
        }
        finally
        {
            // Celelalte teste ale clasei lucreaza pe politica implicita.
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.AwayFromZero);
        }
    }

    [Fact]
    [Trait("Criteriu", "02.03-V7-10")]
    [Trait("Regula", "NET-14")]
    public async Task The_open_orders_and_the_uninvoiced_notes_round_the_open_part_with_the_rounding_mode_of_the_company()
    {
        // sales.usp_Report_OrderBook: comanda de 1 buc × 0,25 lei (valoarea liniei 0,25), livrata 0,5: restul e 0,25 × 0,5 / 1 × curs 1 = 0,125.
        // sales.usp_DeliveryNote_Uninvoiced: avizul de 1 buc × 0,25 (valoare 0,25, TVA 21 % = 0,0525 -> 0,05), facturat 0,5: raman 0,25 × 0,5 / 1 = 0,125
        // si TVA 0,05 × 0,5 / 1 = 0,025. Modul implicit: 0,13, respectiv 0,13 + 0,03; modul 0 (la par): 0,12, respectiv 0,12 + 0,02 (R112).
        // Documentele se fac pe modul implicit: sumele lor scrise de aplicatie nu depind de modul incercat.
        await Ensure();
        var open = await Delivered(1m, 0.25m, 0.10m, 0.5m);
        var note = await Delivered(1m, 0.25m, 0.10m);
        await Invoiced(note, 0.5m);
        Assert.Equal((0.25m, 1m, 1m), await Query<(decimal NetAmount, decimal QtyBase, decimal ExchangeRate)>("""
            SELECT l.NetAmount, l.QtyBase, o.ExchangeRate FROM sales.SalesOrderLine AS l JOIN sales.SalesOrder AS o ON o.Id = l.SalesOrderId WHERE l.Id = @Id
            """, new { Id = open.OrderLineId }));
        Assert.Equal((0.25m, 0.05m, 1m), await Query<(decimal NetAmountRon, decimal VatAmountRon, decimal QtyBase)>(
            "SELECT NetAmountRon, VatAmountRon, QtyBase FROM sales.SalesDeliveryNoteLine WHERE Id = @Id", new { note.Note.Lines[0].Id }));

        async Task<(decimal OpenAmountRon, decimal NetAmountRon, decimal VatAmountRon, decimal TotalAmountRon)> Read()
        {
            var row = Assert.Single((await Send(new GetOrderBook())).Rows, r => r.OrderId == open.OrderId);
            var left = Assert.Single((await Send(new GetDeliveredNotInvoiced())).Rows, r => r.DeliveryNoteId == note.Note.Header.Id);
            return (row.OpenAmountRon, left.NetAmountRon, left.VatAmountRon, left.TotalAmountRon);
        }

        Assert.Equal((0.13m, 0.13m, 0.03m, 0.16m), await Read());
        await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.ToEven);
        try
        {
            Assert.Equal((0.12m, 0.12m, 0.02m, 0.14m), await Read());
        }
        finally
        {
            // Celelalte teste ale clasei lucreaza pe politica implicita.
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.AwayFromZero);
        }
    }

    [Fact]
    [Trait("Criteriu", "02.03-V3-A14")]
    [Trait("Regula", "NET-14")]
    public async Task The_backlog_forecast_rounds_the_open_rest_of_an_order_with_the_rounding_mode_of_the_company()
    {
        // sales.usp_SalesBacklog_Forecast: comanda de 1 buc × 1,00 leu (valoare 1,00 + TVA 21 % 0,21 = 1,21), livrata 0,5, fara proforme: restul cu TVA
        // e 1,21 × 0,5 / 1 = 0,605, in moneda comenzii si in lei (curs 1). Modul implicit: 0,61; modul 0 (la par): 0,60 (R112). Testul e in clasa
        // analizelor (nu langa testul prognozei) pentru ajutorul Delivered: fara o livrare partiala restul e un numar intreg de bani.
        await Ensure();
        var d = await Delivered(1m, 1m, 0.60m, 0.5m);
        Assert.Equal((1m, 0.21m, 1m, 1m), await Query<(decimal NetAmount, decimal VatAmount, decimal QtyBase, decimal ExchangeRate)>("""
            SELECT l.NetAmount, l.VatAmount, l.QtyBase, o.ExchangeRate FROM sales.SalesOrderLine AS l JOIN sales.SalesOrder AS o ON o.Id = l.SalesOrderId WHERE l.Id = @Id
            """, new { Id = d.OrderLineId }));

        async Task<(decimal AmountWithVat, decimal AmountWithVatRon)> Read()
        {
            (decimal, decimal) amounts = default;
            await InTransaction(async services =>
            {
                var rows = await services.GetRequiredService<ISalesBacklogForecast>().GetOpenAsync(Database.CompanyId, Today, Today.AddDays(400), Ct);
                var row = Assert.Single(rows, r => r.DocumentType == SalesDocumentType.SalesOrder && r.DocumentId == d.OrderId);
                amounts = (row.AmountWithVat, row.AmountWithVatRon);
            });
            return amounts;
        }

        Assert.Equal((0.61m, 0.61m), await Read());
        await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.ToEven);
        try
        {
            Assert.Equal((0.60m, 0.60m), await Read());
        }
        finally
        {
            // Celelalte teste ale clasei lucreaza pe politica implicita.
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.AwayFromZero);
        }
    }

    [Fact]
    [Trait("Criteriu", "02.03-V7-A8")]
    [Trait("Regula", "NET-14")]
    public async Task The_lost_sale_of_a_closed_rest_is_rounded_with_the_rounding_mode_of_the_company()
    {
        // sales.usp_Service_Update: comanda de 1 buc × 0,25 lei (valoarea liniei 0,25), livrata 0,5 si inchisa cu restul de 0,5: vanzarea pierduta e
        // 0,5 × 0,25 / 1 × curs 1 = 0,125 (cifra dinaintea lui 5 e para). Modul implicit: 0,13; modul 0 (la par): 0,12 (R112).
        // Doua comenzi identice, facute si inchise pe modul implicit. Procedura sterge si rescrie randurile intervalului la fiecare rulare (raportul o
        // ruleaza la fiecare citire), deci dupa schimbarea modului amandoua randurile sunt recalculate: valoarea nu ramane de la rularea dinainte.
        await Ensure();
        async Task<long> ClosedRest()
        {
            var partial = await Delivered(1m, 0.25m, 0.10m, 0.5m);
            var order = await Send(new GetSalesOrder(partial.OrderId));
            await Send(new CloseSalesOrderLines(partial.OrderId, [partial.OrderLineId], await Reason("STOCLIPSA"), order.Header.RowVersion));
            // Presupunerea calculului, citita din baza.
            Assert.Equal((0.5m, 0.25m, 1m, 1m), await Query<(decimal ClosedQtyBase, decimal NetAmount, decimal QtyBase, decimal ExchangeRate)>("""
                SELECT l.ClosedQtyBase, l.NetAmount, l.QtyBase, o.ExchangeRate FROM sales.SalesOrderLine AS l JOIN sales.SalesOrder AS o ON o.Id = l.SalesOrderId
                WHERE l.Id = @Id
                """, new { Id = partial.OrderLineId }));
            return partial.OrderLineId;
        }

        var (first, second) = (await ClosedRest(), await ClosedRest());

        async Task<IReadOnlyList<(decimal LostQty, decimal LostAmountRon)>> Read()
        {
            await Send(new GetServiceLevel(Today.AddDays(-1), Today.AddDays(30)));
            return await QueryList<(decimal LostQty, decimal LostAmountRon)>(
                "SELECT LostQty, LostAmountRon FROM sales.OrderLineService WHERE OrderLineId IN (@first, @second) ORDER BY OrderLineId", new { first, second });
        }

        Assert.Equal([(0.5m, 0.13m), (0.5m, 0.13m)], await Read());
        await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.ToEven);
        try
        {
            Assert.Equal([(0.5m, 0.12m), (0.5m, 0.12m)], await Read());
        }
        finally
        {
            // Celelalte teste ale clasei lucreaza pe politica implicita.
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.AwayFromZero);
        }
    }

    [Fact]
    [Trait("Criteriu", "02.03-V7-3.3")]
    [Trait("Regula", "NET-14")]
    public async Task The_generated_targets_round_last_years_sales_with_growth_with_the_rounding_mode_of_the_company()
    {
        // sales.usp_SalesTarget_Generate: vanzarea de 1 buc × 1,00 leu (1,00 fara TVA) din aceeasi luna a anului trecut, cu o crestere de 0,5 %:
        // 1,00 × (1 + 0,5 / 100) = 1,005 (cifra dinaintea lui 5 e para). Modul implicit: 1,01; modul 0 (la par): 1,00 (R112).
        // Procedura scrie tinte si nu le mai schimba, deci sunt doua vanzari identice, pe doi agenti, facute pe modul implicit: a doua ajunge in luna
        // de anul trecut abia dupa prima generare, asa ca tinta ei se scrie pe modul 0.
        await Ensure();
        var (standardAgent, _) = await Agent("Agent Ținte Implicit");
        var (evenAgent, _) = await Agent("Agent Ținte Par");
        var standardSale = await Sold(1m, 1m, 0.60m, standardAgent);
        var evenSale = await Sold(1m, 1m, 0.60m, evenAgent);
        var target = Month.AddMonths(1);
        var source = target.AddYears(-1);

        // Vanzarea facturii ajunge in luna-sursa; presupunerea calculului (1,00 pe agentul ei) e citita din baza.
        async Task LastYear(SalesInvoiceDetail invoice, int agentId)
        {
            await Query<int>("UPDATE sales.SalesFactLine SET PeriodMonth = @M, DocDate = @M WHERE InvoiceId = @Id; SELECT 1;",
                new { M = source.ToDateTime(TimeOnly.MinValue), invoice.Header.Id });
            var fact = Assert.Single(await Facts(invoice.Header.Id));
            Assert.Equal((1.00m, (int?)agentId, source.ToDateTime(TimeOnly.MinValue)), (fact.NetAmountRon, fact.AgentId, fact.PeriodMonth));
        }

        async Task<decimal?> Target(int agentId) =>
            (await Send(new GetSalesTargets(target.Year, target.Month))).SingleOrDefault(t => t.Dimension == 1 && t.DimensionId == agentId)?.TargetValue;

        await LastYear(standardSale, standardAgent);
        Assert.True(await Send(new GenerateSalesTargets(target.Year, target.Month, 1, 0.5m)) >= 1);
        Assert.Equal(((decimal?)1.01m, (decimal?)null), (await Target(standardAgent), await Target(evenAgent)));

        await LastYear(evenSale, evenAgent);
        await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.ToEven);
        try
        {
            Assert.True(await Send(new GenerateSalesTargets(target.Year, target.Month, 1, 0.5m)) >= 1);
            Assert.Equal(((decimal?)1.01m, (decimal?)1.00m), (await Target(standardAgent), await Target(evenAgent)));
        }
        finally
        {
            // Celelalte teste ale clasei lucreaza pe politica implicita.
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.AwayFromZero);
        }
    }

    [Fact]
    [Trait("Criteriu", "02.03-V7-A1")]
    [Trait("Criteriu", "02.03-V7-A2")]
    [Trait("Criteriu", "02.03-V7-A13")]
    public async Task Validating_an_invoice_writes_one_sales_row_per_line_and_credit_notes_write_negative_rows()
    {
        await Ensure();
        var d = await Delivered(100m, 2.90m, 1.94m);

        // Scrierea faptului e in tranzactia validarii: daca esueaza (randul exista deja), factura ramane ciorna.
        var draft = await Send(new GenerateInvoice(await Transaction("FV-AV"),
            [new GenerationPick(SalesDocumentTypes.DeliveryNote, d.Note.Header.Id, d.Note.Lines[0].Id, 100m, null, null)], null));
        await Query<int>("EXEC sales.usp_Fact_Write @CompanyId = @C, @InvoiceId = @Id; SELECT 1;", new { C = Database.CompanyId, draft.Id });
        Assert.Equal("SALES_FACT_ALREADY_WRITTEN", await Error(() => Send(new ValidateInvoice(draft.Id, draft.RowVersion))));
        Assert.Equal(SalesInvoiceStatus.Draft, (await Send(new GetInvoice(draft.Id))).Header.Status);
        await Query<int>("DELETE FROM sales.SalesFactLine WHERE InvoiceId = @Id; SELECT 1;", new { draft.Id });

        await Send(new ValidateInvoice(draft.Id, draft.RowVersion));
        var invoice = await Send(new GetInvoice(draft.Id));
        var row = Assert.Single(await Facts(invoice.Header.Id));
        Assert.Equal((100m, 290.00m, 194.00m, 96.00m, false), (row.QtyBase, row.NetAmountRon, row.CostAmountRon, row.MarginAmountRon, row.IsFinal));
        Assert.Equal(Month.ToDateTime(TimeOnly.MinValue), row.PeriodMonth);

        // A doua scriere e refuzata (52800).
        var again = await Assert.ThrowsAsync<SqlException>(() => Query<int>("EXEC sales.usp_Fact_Write @CompanyId = @C, @InvoiceId = @Id; SELECT 1;",
            new { C = Database.CompanyId, invoice.Header.Id }));
        Assert.Equal(52800, again.Number);

        // Nota de credit din retur: 12 buc → −34,80 vanzare si −23,28 cost.
        var saved = await Send(new SaveReturn(null, Today, d.Partner, d.Note.Header.Id, await Reason("DETERIORAT"), null, null, null, null, false, null, null,
            [new ReturnLineInput(d.Note.Lines[0].Id, null, 12m)], null));
        var received = await Send(new ReceiveReturn(saved.Id, null, saved.RowVersion));
        var creditId = received.CreditNoteId ?? (await Send(new CreateCreditFromReturn(saved.Id))).Id;
        var credit = await Send(new GetInvoice(creditId));
        await Send(new ValidateInvoice(credit.Header.Id, credit.Header.RowVersion));
        var back = Assert.Single(await Facts(creditId));
        Assert.Equal((-12m, -34.80m, -23.28m), (back.QtyBase, back.NetAmountRon, back.CostAmountRon));

        // Reducerea de pret: −60,00 vanzare, cost zero.
        var big = await Sold(600m, 1.50m, 1m);
        var difference = await Send(new CreatePriceDifferenceCredit(big.Header.Id, await Reason("PRETGRESIT"), null, [new PriceDifferenceInput(big.Lines[0].Id, 0.10m)]));
        await Send(new ValidateInvoice(difference.Id, difference.RowVersion));
        var reduced = Assert.Single(await Facts(difference.Id));
        Assert.Equal((-60.00m, 0m), (reduced.NetAmountRon, reduced.CostAmountRon));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V7-A3")]
    [Trait("Criteriu", "02.03-V7-A5")]
    public async Task The_margin_follows_the_cost_adjustments_until_the_month_is_final_and_the_report_totals_match_the_example()
    {
        await Ensure();
        var (agentId, _) = await Agent("Agent Marjă");

        // Exemplul 4.1: 418.640,00 vanzare, 320.500,00 cost, 98.140,00 marja.
        var tea = await Delivered(31000m, 13.00m, 10.00m);
        var first = await Invoiced(tea, 31000m, agentId);
        await Sold(1000m, 15.64m, 10.50m, agentId);

        async Task<SalesMarginRow> Row() =>
            (await Send(new GetSalesMargin(Month, Today, 1))).Rows.Single(r => r.KeyId == agentId);

        var before = await Row();
        Assert.Equal((418640.00m, 320500.00m, 98140.00m, 23.44m), (before.NetAmountRon, before.CostAmountRon, before.MarginRon, before.MarginPct));

        // Realizat fata de tinta: 418.640,00 din 400.000,00 = 104,66 %; aceeasi tinta de doua ori e refuzata.
        var target = new SalesTargetInput(1, agentId, 1, 400000m);
        Assert.Equal("SALES_TARGET_DUPLICATE", await Error(() => Send(new SaveSalesTargets(Today.Year, Today.Month, [target, target]))));
        await Send(new SaveSalesTargets(Today.Year, Today.Month, [target]));
        var realized = (await Send(new GetSalesTargets(Today.Year, Today.Month))).Single(t => t.Dimension == 1 && t.DimensionId == agentId);
        Assert.Equal((400000m, 418640.00m, 104.66m), (realized.TargetValue, realized.Realized, realized.AchievementPct));
        Assert.Equal(1, await Send(new CheckSalesTargets(Today)));
        Assert.Equal(0, await Send(new CheckSalesTargets(Today)));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%TintaDepasita%' AND Payload LIKE @P",
            new { P = $"%\"dimensionId\":{agentId},%" }));

        // Costul de transport repartizat (CA, felul 3) de +0,04 lei/buc pe 31.000 buc: marja 96.900,00; acelasi eveniment nu se aplica de doua ori. Linia de stoc a
        // documentului nu e cost al vanzarii, chiar daca poarta aceeasi miscare.
        var movement = await Query<long>("""
            DECLARE @M bigint = (SELECT TOP (1) StockMovementId FROM sales.SalesDeliveryNoteLot WHERE LineId = @L);
            IF @M IS NULL
            BEGIN
                SET @M = 900000000 + @L;
                UPDATE sales.SalesDeliveryNoteLot SET StockMovementId = @M WHERE LineId = @L;
                IF @@ROWCOUNT = 0 INSERT INTO sales.SalesDeliveryNoteLot (LineId, QtyBase, StockMovementId) VALUES (@L, 31000, @M);
            END;
            SELECT @M;
            """, new { L = tea.Note.Lines[0].Id });
        var adjustment = new CostStocAjustat(3, "inv", "CA", 1, Today, [new CostAdjustmentEventLine(tea.Warehouse, tea.Variant, movement, 1240m, "Expense"),
            new CostAdjustmentEventLine(tea.Warehouse, tea.Variant, movement, 500m, "Stock")]) { CompanyId = Database.CompanyId };
        await Handle(h => h.HandleAsync(adjustment, Ct));
        await Handle(h => h.HandleAsync(adjustment, Ct));
        var after = await Row();
        Assert.Equal((321740.00m, 96900.00m, 320500.00m), (after.CostAmountRon, after.MarginRon, after.ProvisionalCostRon));
        Assert.Contains((await Send(new GetSalesMargin(Month, Today, 1))).CostChanges, c => c.AdjustmentKind == 3 && c.AmountRon >= 1240m);

        // Recalcularea (1) si regularizarea negativului (2) poarta schimbarea valorii stocului (S3 5.1): stocul scade cu 25, costul vanzarii creste cu 25, si invers (R294).
        foreach (var (kind, side, stock, cost) in new[] { ((byte)1, "Expense", -25m, 321765.00m), ((byte)2, "Stock", 25m, 321740.00m) })
        {
            await Handle(h => h.HandleAsync(new CostStocAjustat(kind, "test", "TEST", 3, Today, [new CostAdjustmentEventLine(tea.Warehouse, tea.Variant, movement, stock, side)])
                { CompanyId = Database.CompanyId }, Ct));
            Assert.Equal(cost, (await Row()).CostAmountRon);
        }

        // Dupa marja definitiva, costul randului nu se mai schimba (52801); corectia intra ca rand de ajustare in luna ei.
        // Marja devine definitivă la închiderea lunii în Stocuri: luna anterioară închisă nu atinge rândurile lunii curente, luna curentă le finalizează.
        Task Close(DateOnly month) => InTransaction(services => ActivatorUtilities.CreateInstance<FinalizeSalesFactOnClose>(services).HandleAsync(
            new LunaStocInchisa(month.Year, month.Month) { CompanyId = Database.CompanyId }, Ct));
        await Close(Month.AddMonths(-1));
        Assert.DoesNotContain(await Facts(first.Header.Id), f => f.IsFinal);
        await Close(Month);
        await Close(Month);
        Assert.All(await Facts(first.Header.Id), f => Assert.True(f.IsFinal));
        Assert.Equal(0, await Send(new FinalizeSalesFact(Today.Year, Today.Month)));
        var direct = await Assert.ThrowsAsync<SqlException>(() => Query<int>("UPDATE sales.SalesFactLine SET CostAmountRon = CostAmountRon + 1 WHERE InvoiceId = @Id; SELECT 1;",
            new { first.Header.Id }));
        Assert.Equal(52801, direct.Number);
        var next = Month.AddMonths(1);
        await Handle(h => h.HandleAsync(new CostStocAjustat(1, "inventory", "Inventory.Recalculation", 2, next,
            [new CostAdjustmentEventLine(tea.Warehouse, tea.Variant, movement, -310m, "Expense")]) { CompanyId = Database.CompanyId }, Ct));
        var rows = await Facts(first.Header.Id);
        Assert.Equal(2, rows.Count);
        Assert.Equal((311240.00m, true), (rows[0].CostAmountRon, rows[0].IsFinal));
        Assert.Equal((rows[0].Id, 0m, 310m, next.ToDateTime(TimeOnly.MinValue)), (rows[1].AdjustmentOfLineId, rows[1].NetAmountRon, rows[1].CostAmountRon, rows[1].PeriodMonth));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V7-A4")]
    [Trait("Criteriu", "02.03-V7-A10")]
    [Trait("Criteriu", "02.03-V7-A11")]
    public async Task The_agent_on_the_row_stays_until_a_reasoned_reassignment_and_reports_respect_the_data_scope_and_the_margin_right()
    {
        await Ensure();
        var (own, ownUser) = await Agent("Agent Portofoliu", "AGENT_VANZARI");
        var (other, _) = await Agent("=1+1 Agent Vecin");
        var mine = await Sold(10m, 100m, 60m, own);
        var theirs = await Sold(20m, 100m, 70m, other);

        // Schimbarea portofoliului clientului nu muta vanzarea facuta: agentul de pe rand ramane cel de pe document.
        await Query<int>("UPDATE sales.CustomerTerms SET SalesAgentId = @A WHERE PartnerId = @P; SELECT 1;", new { A = other, P = mine.Header.PartnerId });
        Assert.Equal(own, Assert.Single(await Facts(mine.Header.Id)).AgentId);

        // Agentul cu vizibilitatea „portofoliul meu” vede doar vanzarile lui; fara dreptul de marja, costul lipseste si din export.
        var all = await Send(new GetSalesMargin(Month, Today, 1));
        Assert.Contains(all.Rows, r => r.KeyId == other);
        // O denumire care incepe cu „=” nu ajunge formula in Excel.
        var export = await Send(new ExportSalesMargin(Month, Today, 1));
        Assert.Contains("'=1+1 Agent Vecin;", export, StringComparison.Ordinal);
        var scoped = await Send(new GetSalesMargin(Month, Today, 1), ownUser);
        var only = Assert.Single(scoped.Rows);
        Assert.Equal(((int?)own, 1000m, (decimal?)600m), (only.KeyId, only.NetAmountRon, only.CostAmountRon));
        Assert.Contains("Marjă", await Send(new ExportSalesMargin(Month, Today, 1), ownUser));

        Permissions.Remove(SalesPermissions.ReportViewMargin);
        var hidden = await Send(new GetSalesMargin(Month, Today, 1), ownUser);
        var row = Assert.Single(hidden.Rows);
        Assert.Equal((false, 1000m, null, null, null), (hidden.ShowsMargin, row.NetAmountRon, row.CostAmountRon, row.MarginRon, row.MarginPct));
        Assert.Empty(hidden.CostChanges);
        var csv = await Send(new ExportSalesMargin(Month, Today, 1), ownUser);
        Assert.DoesNotContain("Marjă", csv, StringComparison.Ordinal);
        Assert.DoesNotContain("Cost", csv, StringComparison.Ordinal);
        Assert.DoesNotContain("600,00", csv, StringComparison.Ordinal);
        var dashboard = await Send(new GetSalesDashboard(), ownUser);
        Assert.Equal((1000m, null), (dashboard.MonthNetRon, dashboard.MonthMarginRon));
        // Tabloul de bord (macheta v7-01): agentul fata de tinta lunii si clientul din top cu clasa ABC pe 12 luni si fara vanzare anul trecut.
        var agentRow = Assert.Single(dashboard.Agents);
        Assert.Equal((own, 1000m, (decimal?)null, (decimal?)null), (agentRow.AgentId, agentRow.NetAmountRon, agentRow.TargetValue, agentRow.AchievementPct));
        var topRow = Assert.Single(dashboard.TopCustomers);
        Assert.Equal((mine.Header.PartnerId, "A", 0m, (decimal?)null), (topRow.PartnerId, topRow.Class, topRow.PrevYearNetRon, topRow.ChangePct));
        // Trimiterea programata (V7-A10) ruleaza in contextul destinatarului: doar portofoliul lui, fara coloanele de marja cand nu are dreptul.
        var scheduled = await Send(new GetSalesReportTable(SalesReportCodes.Margin, "{\"groupBy\":1}", Today), ownUser);
        Assert.Equal(2, scheduled.Rows.Count);
        Assert.Equal(("Agent Portofoliu", "1.000,00", "Total"), (scheduled.Rows[0][0], scheduled.Rows[0][2], scheduled.Rows[1][0]));
        Assert.DoesNotContain(scheduled.Columns, c => c.Key is "Cost" or "Margin");
        using (var provider = Services(null, null))
        {
            using var sources = provider.CreateScope();
            Assert.Equal(SalesReportCodes.All.Order(StringComparer.Ordinal), sources.ServiceProvider.GetServices<IReportSource>().Select(s => s.ReportCode)
                .Where(c => c.StartsWith("sales.", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        }
        Permissions.Add(SalesPermissions.ReportViewMargin);

        // Reatribuirea cere motiv (52802) si dreptul Sales.Fact.Reassign; cea facuta apare in jurnalul de exceptii.
        Assert.Equal("SALES_REASSIGN_RIGHT", await Error(() => Send(new ReassignSales(other, own, Month, Today, theirs.Header.PartnerId, " "))));
        Permissions.Remove(SalesPermissions.FactReassign);
        Assert.Equal(ErpErrorKind.Forbidden, (await Assert.ThrowsAsync<ErpException>(() =>
            Send(new ReassignSales(other, own, Month, Today, theirs.Header.PartnerId, "Preluare client")))).Kind);
        Permissions.Add(SalesPermissions.FactReassign);
        Assert.Equal(1, await Send(new ReassignSales(other, own, Month, Today, theirs.Header.PartnerId, "Preluare client")));
        Assert.Equal(own, Assert.Single(await Facts(theirs.Header.Id)).AgentId);
        var logged = (await Send(new ListSalesExceptionLog(Today.AddDays(-1), Today.AddDays(1), SalesExceptionCodes.SalesReassign)))
            .Single(e => e.PartnerId == theirs.Header.PartnerId);
        Assert.Equal((2000m, "Preluare client", own), (logged.AmountRon, logged.Reason, logged.AgentId));
        // Fara filtru de tip, jurnalul arata toate exceptiile perioadei.
        Assert.Contains(await Send(new ListSalesExceptionLog(Today.AddDays(-1), Today.AddDays(1))), e => e.Id == logged.Id);

        // Jurnalul e doar de adaugare.
        var immutable = await Assert.ThrowsAsync<SqlException>(() => Query<int>("UPDATE sales.ExceptionLog SET Reason = N'x' WHERE Id = @Id; SELECT 1;", new { logged.Id }));
        Assert.Equal(52803, immutable.Number);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V7-A6")]
    public async Task The_commission_statement_is_calculated_on_what_was_collected_and_is_locked_once_approved()
    {
        await Ensure();
        var (agentId, agentUser) = await Agent("Agent Comision", "AGENT_VANZARI");
        var previous = Month.AddMonths(-1);
        var day = previous.AddDays(14);

        var scheme = await Send(new SaveCommissionScheme(null, Unique("CS"), "Comision pe încasări", CommissionCalculator.BasisCollectedNet, 8m, 2m, 1, 0,
            new DateOnly(2020, 1, 1), null, true, null, null, null));
        Assert.Equal("SALES_COMMISSION_SCHEME_INVALID", await Error(() => Send(new SaveCommissionScheme(null, Unique("CS"), "Fără procent", 2, null, null, null, 0,
            new DateOnly(2020, 1, 1), null, true, null, null, null))));
        await Send(new SetAgentCommissionScheme(agentId, scheme.Id));

        // 20.600,00 (din care 412,00 creditati) + 11.240,00 incasate; 5.000,00 neincasata.
        var a = await Sold(4120m, 5.00m, 3m, agentId);
        var b = await Sold(1124m, 10.00m, 6m, agentId);
        var unpaid = await Sold(500m, 10.00m, 6m, agentId);
        var difference = await Send(new CreatePriceDifferenceCredit(a.Header.Id, await Reason("PRETGRESIT"), null, [new PriceDifferenceInput(a.Lines[0].Id, 0.10m)]));
        await Query<int>("UPDATE sales.SalesInvoice SET SalesAgentId = @A WHERE Id = @Id; SELECT 1;", new { A = agentId, difference.Id });
        var credit = await Send(new GetInvoice(difference.Id));
        await Send(new ValidateInvoice(credit.Header.Id, credit.Header.RowVersion));

        // Vanzarile si incasarile sunt ale lunii trecute (luna extrasului trebuie sa fie incheiata).
        await Query<int>("UPDATE sales.SalesFactLine SET PeriodMonth = @M, DocDate = @D WHERE AgentId = @A; SELECT 1;",
            new { M = previous.ToDateTime(TimeOnly.MinValue), D = day.ToDateTime(TimeOnly.MinValue), A = agentId });
        var allocation = Random.Shared.Next(1_000_000, 9_000_000);
        await Collect(allocation, a, 24926.00m - 498.52m, day);
        await Collect(allocation + 1, a, 498.52m, day, credit.Header.Id);
        await Collect(allocation + 2, b, 13600.40m, day);
        await Collect(allocation + 2, b, 13600.40m, day);
        Assert.Equal(11240.00m, Assert.Single(await Facts(b.Header.Id)).CollectedAmountRon);
        Assert.Equal(0m, Assert.Single(await Facts(unpaid.Header.Id)).CollectedAmountRon);

        // Tinta de 36.907,80: realizat 36.428,00 = 98,7 % → fara bonus.
        await Send(new SaveSalesTargets(previous.Year, previous.Month, [new SalesTargetInput(1, agentId, 1, 36907.80m)]));
        Assert.Equal("SALES_COMMISSION_PERIOD_OPEN", await Error(() => Send(new CalculateCommissionStatements(Today.Year, Today.Month, agentId))));
        Assert.Equal(1, await Send(new CalculateCommissionStatements(previous.Year, previous.Month, agentId)));
        var statement = (await Send(new GetCommissionStatements(previous.Year, previous.Month))).Single(s => s.AgentId == agentId);
        Assert.StartsWith("CMS ", statement.Number, StringComparison.Ordinal);
        Assert.Equal((31428.00m, 8m, 2514.24m, 0m, 2514.24m, 98.7m, (byte)1),
            (statement.BaseAmountRon, statement.RatePct, statement.CommissionRon, statement.BonusRon, statement.TotalRon, statement.AchievementPct, statement.Status));
        var detail = await Send(new GetCommissionStatement(statement.Id));
        Assert.Equal(3, detail.Lines.Count);
        Assert.DoesNotContain(detail.Lines, l => l.InvoiceId == unpaid.Header.Id);
        Assert.Equal(-412.00m, detail.Lines.Single(l => l.InvoiceId == credit.Header.Id).BaseAmountRon);

        // Recalcularea inainte de aprobare inlocuieste extrasul, nu face altul.
        Assert.Equal(1, await Send(new CalculateCommissionStatements(previous.Year, previous.Month, agentId)));
        statement = Assert.Single(await Send(new GetCommissionStatements(previous.Year, previous.Month)), s => s.AgentId == agentId);

        // Agentul isi vede doar extrasul lui si nu si-l poate aproba.
        Permissions.Remove(SalesPermissions.CommissionManage);
        Permissions.Remove(SalesPermissions.CommissionApprove);
        Assert.Equal(statement.Id, Assert.Single(await Send(new GetCommissionStatements(previous.Year, previous.Month), agentUser)).Id);
        Assert.Empty(await Send(new GetCommissionStatements(previous.Year, previous.Month), Database.ChiefUserId));
        Permissions.Add(SalesPermissions.CommissionManage);
        Permissions.Add(SalesPermissions.CommissionApprove);
        Assert.Equal("SALES_COMMISSION_SELF_APPROVAL", await Error(() => Send(new ApproveCommissionStatement(statement.Id, statement.RowVersion), agentUser)));

        var approved = await Send(new ApproveCommissionStatement(statement.Id, statement.RowVersion));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%ExtrasComisionAprobat%' AND Payload LIKE @P",
            new { P = $"%\"statementId\":{statement.Id},%" }));
        Assert.Equal("SALES_COMMISSION_STATEMENT_LOCKED", await Error(() => Send(new CalculateCommissionStatements(previous.Year, previous.Month, agentId))));
        Assert.Equal("SALES_COMMISSION_SCHEME_IN_USE", await Error(() => Send(new SaveCommissionScheme(scheme.Id, "X", "Schimbată", 2, 9m, null, null, 0,
            new DateOnly(2020, 1, 1), null, true, null, null, scheme.RowVersion))));
        await Send(new ExportCommissionStatement(statement.Id, approved.RowVersion));
        Assert.Equal((byte)3, (await Send(new GetCommissionStatement(statement.Id))).Statement.Status);

        // Jobul lunar nu recalculeaza ce exista.
        Assert.Equal(0, await Send(new CalculateDueCommissionStatements(Month.AddDays(27))));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V7-A8")]
    public async Task A_line_delivered_in_full_after_the_promised_date_is_complete_but_late_and_a_closed_rest_is_a_lost_sale()
    {
        await Ensure();
        var yesterday = Today.AddDays(-1);
        var late = await Delivered(100m, 10m, 6m);
        var partial = await Delivered(100m, 10m, 6m, 60m);
        await Query<int>("""
            UPDATE sales.SalesOrderSchedule SET PromisedDate = @Y, RequestedDate = @Y WHERE LineId = @L;
            UPDATE sales.SalesOrder SET RequestedDate = @Y WHERE Id = @O;
            SELECT 1;
            """, new { Y = yesterday.ToDateTime(TimeOnly.MinValue), L = late.OrderLineId, O = late.OrderId });
        var order = await Send(new GetSalesOrder(partial.OrderId));
        await Send(new CloseSalesOrderLines(partial.OrderId, [partial.OrderLineId], await Reason("STOCLIPSA"), order.Header.RowVersion));

        var report = await Send(new GetServiceLevel(yesterday, Today.AddDays(30)));
        Assert.True(report.Lines >= 2);
        // Pe client (macheta v7-05): livrata integral, dar tarziu, nu e OTIF; umplerea liniei inchise cu rest e 60 %.
        var partners = await QueryList<int>("SELECT PartnerId FROM sales.SalesOrder WHERE Id IN (@A, @B) ORDER BY CASE WHEN Id = @A THEN 0 ELSE 1 END",
            new { A = late.OrderId, B = partial.OrderId });
        Assert.Equal((1, (decimal?)0m, (decimal?)100m), report.Customers.Where(c => c.PartnerId == partners[0]).Select(c => (c.Lines, c.OtifPct, c.FillRatePct)).Single());
        Assert.Equal((decimal?)60m, report.Customers.Single(c => c.PartnerId == partners[1]).FillRatePct);
        var rows = await QueryList<(long OrderLineId, bool IsOnTime, bool IsComplete, decimal LostQty, decimal LostAmountRon, int? LostReasonId)>(
            "SELECT OrderLineId, IsOnTime, IsComplete, LostQty, LostAmountRon, LostReasonId FROM sales.OrderLineService WHERE OrderLineId IN (@A, @B)",
            new { A = late.OrderLineId, B = partial.OrderLineId });
        var first = rows.Single(r => r.OrderLineId == late.OrderLineId);
        Assert.Equal((false, true, 0m), (first.IsOnTime, first.IsComplete, first.LostQty));
        var second = rows.Single(r => r.OrderLineId == partial.OrderLineId);
        Assert.Equal((false, 40m, 400.00m), (second.IsComplete, second.LostQty, second.LostAmountRon));
        Assert.NotNull(second.LostReasonId);
        var lost = report.Lost.Single(l => l.ItemVariantId == partial.Variant);
        Assert.Equal(("STOCLIPSA", 40m, 400.00m), (lost.ReasonCode, lost.LostQty, lost.LostAmountRon));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V7-A9")]
    public async Task The_document_trail_of_an_order_holds_the_note_the_invoice_the_return_the_credit_note_and_what_was_collected()
    {
        await Ensure();
        var d = await Delivered(100m, 2.90m, 1.94m);
        // Stornarea partiala a avizului (refuz la livrare): 10 din 100 se intorc inainte de facturare.
        var reversal = await Send(new ReverseDeliveryNote(await Transaction("AV-STO"),
            [new GenerationPick(SalesDocumentTypes.DeliveryNote, d.Note.Header.Id, d.Note.Lines[0].Id, 10m, null, null)],
            await Query<int>("SELECT TOP (1) Id FROM sales.ReasonCode WHERE Kind = 8 AND IsActive = 1 ORDER BY Id"), "Refuz la livrare"));
        var invoice = await Invoiced(d, 90m);
        var saved = await Send(new SaveReturn(null, Today, d.Partner, d.Note.Header.Id, await Reason("DETERIORAT"), null, null, null, null, false, null, null,
            [new ReturnLineInput(d.Note.Lines[0].Id, null, 12m)], null));
        var received = await Send(new ReceiveReturn(saved.Id, null, saved.RowVersion));
        var creditId = received.CreditNoteId ?? (await Send(new CreateCreditFromReturn(saved.Id))).Id;
        var credit = await Send(new GetInvoice(creditId));
        await Send(new ValidateInvoice(credit.Header.Id, credit.Header.RowVersion));
        FakeAllocations.Allocated[invoice.Header.Id] = 150m;

        var trail = await Send(new GetSalesDocumentTrace(SalesDocumentTypes.Order, d.OrderId));
        Assert.Equal(0, trail.Nodes.Single(n => n.DocumentType == SalesDocumentTypes.Order && n.DocumentId == d.OrderId).Depth);
        var note = trail.Nodes.Single(n => n.DocumentType == SalesDocumentTypes.DeliveryNote && n.DocumentId == d.Note.Header.Id);
        Assert.Equal((1, d.Note.Header.Number), (note.Depth, note.Number));
        var storno = trail.Nodes.Single(n => n.DocumentType == SalesDocumentTypes.DeliveryNote && n.DocumentId == reversal.Id);
        Assert.True(storno.Depth >= 1);
        var billed = trail.Nodes.Single(n => n.DocumentId == invoice.Header.Id && n.Number == invoice.Header.Number);
        Assert.True(billed.Depth >= 1);
        Assert.Equal(150m, billed.CollectedRon);
        Assert.Contains(trail.Nodes, n => n.DocumentType == SalesDocumentTypes.CustomerReturn && n.DocumentId == saved.Id && n.Depth >= 1);
        Assert.Contains(trail.Nodes, n => n.DocumentId == creditId && n.Number == (credit.Header.Number ?? n.Number) && n.Depth >= 1 && n.ValueRon < 0);

        // Din factura, in sus: avizul si comanda sunt surse (adancime negativa).
        var up = await Send(new GetSalesDocumentTrace(SalesDocumentTypes.Invoice, invoice.Header.Id));
        Assert.Contains(up.Nodes, n => n.DocumentType == SalesDocumentTypes.Order && n.DocumentId == d.OrderId && n.Depth < 0);

        // Drumul liniei de comanda: 100 comandate, 90 livrate (100 minus stornarea), 12 returnate, 90 facturate, 12 creditate.
        var line = await Send(new GetSalesOrderLineTrace(d.OrderLineId));
        Assert.Equal((100m, 90m, 12m, 90m, 12m), (line.OrderedQty, line.DeliveredQty, line.ReturnedQty, line.InvoicedQty, line.CreditedQty));
        Assert.Equal(226.20m, line.InvoicedRon);
        Assert.True(line.CollectedRon > 0m);

        // A doua nota, partiala, pe aceeasi factura: din factura se vad amandoua, din prima nu se vede a doua, care nu e sursa ei.
        var second = await Send(new CreateInvoiceReversal(invoice.Header.Id, await Reason("CANTGRESITA"), null, [new CreditLineInput(invoice.Lines[0].Id, 1m)]));
        up = await Send(new GetSalesDocumentTrace(SalesDocumentTypes.Invoice, invoice.Header.Id));
        Assert.Equal([creditId, second.Id], up.Nodes.Where(n => n.DocumentType == SalesDocumentTypes.CreditNote).Select(n => n.DocumentId).Order());

        // Din nota de credit, in sus (R76): factura corectata si returul, apoi avizul, comanda si oferta. Legatura oferta – comanda vine si pe factura, si pe
        // retur, dar cantitatea ei se socoteste o data.
        const long quoteId = 987_654_321;
        await Query<int>("""
            INSERT INTO core.DocumentLink (CompanyId, SourceModule, SourceDocumentType, SourceDocumentId, DestModule, DestDocumentType, DestDocumentId,
                TransactionTypeId, ConsumptionGroup, Qty, State, CreatedBy)
            SELECT TOP (1) CompanyId, SourceModule, 'Sales.Quote', @QuoteId, SourceModule, SourceDocumentType, SourceDocumentId, TransactionTypeId, 'ORDER', 100, 2,
                CreatedBy
            FROM core.DocumentLink WHERE SourceDocumentType = 'Sales.Order' AND SourceDocumentId = @OrderId;
            SELECT @@ROWCOUNT;
            """, new { QuoteId = quoteId, d.OrderId });
        var fromCredit = await Send(new GetSalesDocumentTrace(SalesDocumentTypes.CreditNote, creditId));
        Assert.Equal((0, credit.Header.Id), fromCredit.Nodes.Where(n => n.DocumentType == SalesDocumentTypes.CreditNote).Select(n => (n.Depth, n.DocumentId)).Single());
        var corrected = fromCredit.Nodes.Single(n => n.DocumentType == SalesDocumentTypes.Invoice);
        Assert.Equal((-1, invoice.Header.Id, invoice.Header.Number, creditId), (corrected.Depth, corrected.DocumentId, corrected.Number, corrected.ParentId));
        Assert.Equal((-1, saved.Id), fromCredit.Nodes.Where(n => n.DocumentType == SalesDocumentTypes.CustomerReturn).Select(n => (n.Depth, n.DocumentId)).Single());
        var source = fromCredit.Nodes.Single(n => n.DocumentType == SalesDocumentTypes.DeliveryNote);
        Assert.Equal((-2, d.Note.Header.Id), (source.Depth, source.DocumentId));
        var ordered = fromCredit.Nodes.Single(n => n.DocumentType == SalesDocumentTypes.Order);
        Assert.Equal((-2, d.OrderId), (ordered.Depth, ordered.DocumentId));
        var quoted = fromCredit.Nodes.Single(n => n.DocumentType == SalesDocumentTypes.Quote);
        Assert.Equal((-3, quoteId, d.OrderId), (quoted.Depth, quoted.DocumentId, quoted.ParentId));
        Assert.Equal(100m, Assert.Single(quoted.Links).Qty);

        // Din retur, in jos: nota lui de credit.
        var fromReturn = await Send(new GetSalesDocumentTrace(SalesDocumentTypes.CustomerReturn, saved.Id));
        var issued = fromReturn.Nodes.Single(n => n.DocumentType == SalesDocumentTypes.CreditNote);
        Assert.Equal((1, creditId, saved.Id), (issued.Depth, issued.DocumentId, issued.ParentId));

        // Alta firma nu vede nimic din drumul notei.
        var foreign = await Send(new GetSalesDocumentTrace(SalesDocumentTypes.CreditNote, creditId), companyId: Database.OtherCompanyId);
        Assert.Equal((creditId, (string?)null), foreign.Nodes.Select(n => (n.DocumentId, n.Number)).Single());
    }

    [Fact]
    [Trait("Criteriu", "02.03-V7-A9")]
    public async Task The_trail_of_a_full_reversal_marks_the_reversed_invoice_and_not_its_delivery_note()
    {
        await Ensure();
        var d = await Delivered(50m, 10m, 6m);
        var invoice = await Invoiced(d, 50m);
        var result = await Send(new ReverseAndReinvoice(invoice.Header.Id, await Reason("EROARE"), null));

        // Legatura avizului cu factura stornata s-a incheiat, dar avizul nu e anulat (R76).
        var trail = await Send(new GetSalesDocumentTrace(SalesDocumentTypes.CreditNote, result.CreditNoteId));
        var reversed = trail.Nodes.Single(n => n.DocumentType == SalesDocumentTypes.Invoice && n.DocumentId == invoice.Header.Id);
        Assert.Equal((-1, true), (reversed.Depth, reversed.IsCancelled));
        Assert.False(trail.Nodes.Single(n => n.Depth == 0).IsCancelled);
        var delivered = trail.Nodes.Single(n => n.DocumentType == SalesDocumentTypes.DeliveryNote && n.DocumentId == d.Note.Header.Id);
        Assert.Equal((-2, false), (delivered.Depth, delivered.IsCancelled));
        Assert.All(delivered.Links, l => Assert.Equal(0, l.State));

        // Din comanda, factura stornata ramane marcata.
        var down = await Send(new GetSalesDocumentTrace(SalesDocumentTypes.Order, d.OrderId));
        Assert.True(down.Nodes.Single(n => n.DocumentId == invoice.Header.Id && n.DocumentType == SalesDocumentTypes.Invoice).IsCancelled);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V7-10")]
    public async Task The_catalog_reports_show_the_open_orders_the_uninvoiced_notes_the_customer_classes_the_price_history_and_the_promotions()
    {
        await Ensure();
        // Comanda de 10 × 5 lei, livrata 4 si nefacturata: 6 raman deschise (30 lei), avizul are 20 lei de facturat.
        var open = await Delivered(10m, 5m, 3m, 4m);
        var book = await Send(new GetOrderBook());
        var row = Assert.Single(book.Rows, r => r.OrderId == open.OrderId);
        Assert.Equal((1, 30m, false, false), (row.OpenLines, row.OpenAmountRon, row.CreditHold, row.IsLate));
        var uninvoiced = await Send(new GetDeliveredNotInvoiced());
        Assert.Equal(20m, Assert.Single(uninvoiced.Rows, r => r.DeliveryNoteId == open.Note.Header.Id).NetAmountRon);
        Assert.Contains(uninvoiced.Buckets, b => b.Bucket == 1 && b.NetAmountRon >= 20m);

        // Factura de 10 × 7 lei: clientul apare in ABC si in istoricul preturilor, fata de pretul curent al listei lui.
        var invoice = await Sold(10m, 7m, 4m);
        var partner = invoice.Header.PartnerId;
        await Query<int>("""
            UPDATE l SET PartnerId = @P FROM sales.PriceList AS l
            WHERE l.Id = (SELECT TOP (1) o.PriceListId FROM sales.SalesOrder AS o WHERE o.PartnerId = @P); SELECT 1;
            """, new { P = partner });
        var abc = await Send(new GetCustomerAbc(Month, Today));
        var customer = Assert.Single(abc.Rows, r => r.PartnerId == partner);
        Assert.Equal(70m, customer.NetAmountRon);
        Assert.Contains(customer.Class, new[] { "A", "B", "C" });
        Assert.Equal(abc.Rows.Count, abc.ClassA + abc.ClassB + abc.ClassC);
        var history = await Send(new GetCustomerPriceHistory(partner, Month, Today));
        var price = Assert.Single(history.Rows);
        Assert.Equal((invoice.Header.Id, 10m, 7m, (decimal?)7m, (decimal?)0m), (price.InvoiceId, price.QtyBase, price.NetPriceRon, price.ListPriceNow, price.DiffPct));

        // Clientul cu comanda de azi nu e inactiv; fara reguli de discount, promotiile nu au randul clientului.
        var activity = await Send(new GetCustomerActivity(Month, Today));
        Assert.DoesNotContain(activity.Rows, r => r.PartnerId == partner && r.IsInactive);
        var promotions = await Send(new GetPromotionsReport(Month, Today));
        Assert.Equal(promotions.Rows.Sum(r => r.DiscountAmountRon), promotions.DiscountAmountRon);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V7-3.3")]
    public async Task Targets_are_imported_from_excel_only_when_every_row_is_valid_and_the_margin_report_exports_to_excel()
    {
        await Ensure();
        var (agentId, _) = await Agent("Agent Import Ținte");
        var agentCode = await Query<string>("SELECT Code FROM sales.SalesAgent WHERE Id = @Id AND CompanyId = @CompanyId", new { Id = agentId, Database.CompanyId });
        var partner = await Database.CreatePartner("Client Import Ținte SRL");
        var partnerCode = await Query<string>("SELECT Code FROM core.Partner WHERE Id = @Id", new { Id = partner });
        var year = Today.Year + 1;
        using var provider = Services(null, null);
        var spreadsheets = provider.GetRequiredService<ISpreadsheetFiles>();
        byte[] File(params string?[][] rows) =>
            spreadsheets.Write(TargetSheet.SheetName, TargetSheet.Columns, [.. rows.Select(r => (IReadOnlyList<string?>)r)], []);

        var template = await Send(new GetSalesTargetTemplate());
        Assert.NotEmpty(template);

        // Un cod necunoscut si o masura gresita: nimic nu se salveaza.
        var bad = File(["Agent", agentCode.ToLowerInvariant(), "Vânzare netă", "150.000,50"], ["Zonă", "NU-EXISTA", "Vânzare netă", "10"],
            ["Client", partnerCode, "Profit", "5"]);
        var check = await Send(new ImportSalesTargets(year, 3, "tinte.xlsx", Convert.ToBase64String(bad), true));
        Assert.Equal((3, 1, 2, 0), (check.TotalRows, check.ValidRows, check.ErrorRows, check.ImportedRows));
        Assert.Equal([3, 4], check.Errors.Select(e => e.Row));
        Assert.Empty(await Send(new GetSalesTargets(year, 3)));

        var good = File(["Agent", agentCode.ToLowerInvariant(), "Vânzare netă", "150.000,50"], ["Client", partnerCode, "Cantitate", "120"]);
        Assert.Equal(0, (await Send(new ImportSalesTargets(year, 3, "tinte.xlsx", Convert.ToBase64String(good), false))).ImportedRows);
        var done = await Send(new ImportSalesTargets(year, 3, "tinte.xlsx", Convert.ToBase64String(good), true));
        Assert.Equal((2, 0), (done.ImportedRows, done.ErrorRows));
        var saved = await Send(new GetSalesTargets(year, 3));
        Assert.Contains(saved, t => t.Dimension == 1 && t.DimensionId == agentId && t.Measure == 1 && t.TargetValue == 150000.50m);
        Assert.Contains(saved, t => t.Dimension == 6 && t.DimensionId == partner && t.Measure == 3 && t.TargetValue == 120m);

        var excel = await Send(new ExportSalesMarginExcel(Month, Today));
        Assert.Equal((byte)'P', excel[0]);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V7-3.6")]
    public async Task The_trail_starts_from_a_document_number_and_a_lot_shows_every_delivery_with_its_order_and_invoice()
    {
        await Ensure();
        var d = await Delivered(10m, 5m, 3m);
        var lot = Unique("LOT-");
        await Query<int>("INSERT INTO sales.SalesDeliveryNoteLot (LineId, LotCode, ExpiryDate, QtyBase) VALUES (@L, @Code, '2027-06-30', 10); SELECT 1;",
            new { L = d.Note.Lines[0].Id, Code = lot });
        var invoice = await Invoiced(d, 10m);

        // Dupa numar: prefixul gaseste avizul; un tip necunoscut sau un numar gol nu intorc nimic.
        var number = d.Note.Header.Number!;
        var found = await Send(new FindSalesDocument("Sales.DeliveryNote", number[..Math.Max(1, number.Length - 1)]));
        Assert.Contains(found, f => f.DocumentId == d.Note.Header.Id && f.Number == number);
        Assert.Contains(await Send(new FindSalesDocument("Sales.Invoice", invoice.Header.Number!)), f => f.DocumentId == invoice.Header.Id);
        Assert.Empty(await Send(new FindSalesDocument("Sales.Nimic", number)));
        Assert.Empty(await Send(new FindSalesDocument("Sales.Order", "  ")));

        var trail = await Send(new GetSalesLotTrace(lot));
        var row = Assert.Single(trail.Rows);
        Assert.Equal((d.Note.Header.Id, d.OrderId, 10m, (DateOnly?)new DateOnly(2027, 6, 30)), (row.DeliveryNoteId, row.OrderId!.Value, row.QtyBase, row.ExpiryDate));
        Assert.Equal(invoice.Header.Id, Assert.Single(row.Invoices).Id);
        Assert.Empty(row.Returns);
        Assert.Equal((10m, 1), (trail.QtyBase, trail.Customers));
        Assert.Empty((await Send(new GetSalesLotTrace(lot.ToLowerInvariant() + "X"))).Rows);
    }

    [Fact]
    [Trait("Criteriu", "N5.7")]
    public async Task The_customer_history_of_the_kept_partner_includes_the_sales_of_the_merged_one()
    {
        await Ensure();
        var kept = await Delivered(2m, 100m, 60m);
        var merged = await Delivered(3m, 100m, 60m);
        await Invoiced(kept, 2m);
        await Invoiced(merged, 3m);
        await Query<int>("UPDATE core.Partner SET IsActive = 0, MergedIntoId = @Kept WHERE Id = @Merged; SELECT 1;",
            new { Kept = kept.Partner, Merged = merged.Partner });

        // Istoricul citit de CRM/portal (V7 6) si clasele ABC aduna vanzarile partenerului unit la cel pastrat (N5.7).
        await InTransaction(async services =>
        {
            var summary = await services.GetRequiredService<ICustomerSalesQueries>().GetSummaryAsync(kept.Partner, Today, Today, Ct);
            Assert.Equal((500m, 5m, 2), (summary.NetAmountRon, summary.QtyBase, summary.Invoices));
        });
        var abc = await Query<decimal>("""
            CREATE TABLE #R (PartnerId int, PartnerName nvarchar(400), NetAmountRon decimal(19,2), CostAmountRon decimal(19,2));
            INSERT #R EXEC sales.usp_Report_CustomerSales @CompanyId = @CompanyId, @From = @Day, @To = @Day, @AgentId = NULL, @Team = 0;
            SELECT ISNULL(SUM(CASE WHEN PartnerId = @Kept THEN NetAmountRon END), 0) + 1000 * COUNT(CASE WHEN PartnerId = @Merged THEN 1 END) FROM #R;
            """, new { Database.CompanyId, Day = Today.ToDateTime(TimeOnly.MinValue), Kept = kept.Partner, Merged = merged.Partner });
        Assert.Equal(500m, abc); // un rand al partenerului unit ar adauga 1000
    }

    [Fact]
    [Trait("Criteriu", "02.03-V7-10")]
    [Trait("Regula", "NET-14")]
    public async Task The_open_part_of_orders_and_notes_reaches_the_rounding_with_the_decimals_after_the_sixth()
    {
        // Impartirile valoare × rest / cantitate (R112, G98). Expresia veche, decimal(19,4) × decimal(38,6) / decimal(19,6), avea tipul decimal(38,6):
        // catul era taiat la 6 zecimale, deci o valoare aflata cu mai putin de o milionime peste un ban intreg ajungea la functie ca ban intreg si
        // modul 4 (in sus) nu o mai urca. Expresia trimisa acum: ISNULL(TRY_CAST(valoare AS decimal(15,4)) * TRY_CAST(rest AS decimal(16,6)) /
        // cantitate [decimal(19,6)], ...) = decimal(38,10), care incape intreaga in @Value decimal(28,10).
        // sales.usp_Report_OrderBook: comanda de 300 buc × 0,0001 lei (valoarea liniei 0,03), livrata 199,999: restul e
        //   0,03 × 100,001 / 300 = 0,0100001 lei (taiat la 6 zecimale: 0,010000). Modul 1: 0,01; modul 4 (rest sub jumatate de ban): 0,02.
        // sales.usp_DeliveryNote_Uninvoiced: avizul de 300 buc × 0,0005 (valoare 0,15, TVA 21 % = 0,0315 -> 0,03), facturat 199,999: raman
        //   0,15 × 100,001 / 300 = 0,0500005 si TVA 0,03 × 100,001 / 300 = 0,0100001 (taiate la 6 zecimale: 0,050000 si 0,010000).
        //   Modul 1: 0,05 + 0,01; modul 4: 0,06 + 0,02.
        // sales.usp_MassInvoicing_Candidates: avizul de 500 buc × 0,0001 (valoare 0,05, TVA 0,0105 -> 0,01, cu TVA 0,06), cu 249,999 buc pe o factura
        //   in ciorna: restul cu TVA e 0,06 × 250,001 / 500 = 0,03000012 (taiat: 0,030000). Modul 1: 0,03; modul 4: 0,04.
        // Documentele se fac pe modul implicit; rapoartele nu schimba starea, deci se citesc aceleasi documente pe ambele moduri.
        await Ensure();
        var open = await Delivered(300m, 0.0001m, 0.00005m, 199.999m);
        var note = await Delivered(300m, 0.0005m, 0.00005m);
        await Invoiced(note, 199.999m);
        var mass = await Delivered(500m, 0.0001m, 0.00005m);
        await Send(new GenerateInvoice(await Transaction("FV-AV"),
            [new GenerationPick(SalesDocumentTypes.DeliveryNote, mass.Note.Header.Id, mass.Note.Lines[0].Id, 249.999m, null, null)], null));
        Assert.Equal((0.03m, 300m, 1m), await Query<(decimal NetAmount, decimal QtyBase, decimal ExchangeRate)>("""
            SELECT l.NetAmount, l.QtyBase, o.ExchangeRate FROM sales.SalesOrderLine AS l JOIN sales.SalesOrder AS o ON o.Id = l.SalesOrderId WHERE l.Id = @Id
            """, new { Id = open.OrderLineId }));
        Assert.Equal((0.15m, 0.03m, 300m), await Query<(decimal NetAmountRon, decimal VatAmountRon, decimal QtyBase)>(
            "SELECT NetAmountRon, VatAmountRon, QtyBase FROM sales.SalesDeliveryNoteLine WHERE Id = @Id", new { note.Note.Lines[0].Id }));
        Assert.Equal((0.05m, 0.01m, 500m), await Query<(decimal NetAmount, decimal VatAmount, decimal QtyBase)>(
            "SELECT NetAmount, VatAmount, QtyBase FROM sales.SalesDeliveryNoteLine WHERE Id = @Id", new { mass.Note.Lines[0].Id }));

        var filter = new MassInvoicingFilter(Today, mass.Warehouse, null, null, mass.Partner);
        async Task<(decimal OpenAmountRon, decimal NetAmountRon, decimal VatAmountRon, decimal TotalAmountRon, decimal MassAmount)> Read()
        {
            var row = Assert.Single((await Send(new GetOrderBook())).Rows, r => r.OrderId == open.OrderId);
            var left = Assert.Single((await Send(new GetDeliveredNotInvoiced())).Rows, r => r.DeliveryNoteId == note.Note.Header.Id);
            var proposal = Assert.Single((await Send(new PreviewMassInvoicing(filter))).Proposals, p => p.PartnerId == mass.Partner);
            return (row.OpenAmountRon, left.NetAmountRon, left.VatAmountRon, left.TotalAmountRon, proposal.Amount);
        }

        Assert.Equal((0.01m, 0.05m, 0.01m, 0.06m, 0.03m), await Read());
        await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.ToPositiveInfinity);
        try
        {
            Assert.Equal((0.02m, 0.06m, 0.02m, 0.08m, 0.04m), await Read());
        }
        finally
        {
            // Celelalte teste ale clasei lucreaza pe politica implicita.
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.AwayFromZero);
        }
    }

    [Fact]
    [Trait("Criteriu", "02.03-V7-A8")]
    [Trait("Regula", "NET-14")]
    public async Task The_lost_sale_of_a_closed_rest_reaches_the_rounding_with_the_decimals_after_the_sixth()
    {
        // sales.usp_Service_Update (R112, G98): comanda de 300 buc × 0,0001 lei (valoarea liniei 0,03), livrata 199,999 si inchisa cu restul de 100,001:
        // vanzarea pierduta e 0,03 × 100,001 / 300 × curs 1 = 0,0100001 lei. Expresia veche (decimal(38,6)) o taia la 0,010000; cea noua,
        // ISNULL(TRY_CAST(TRY_CAST(valoare AS decimal(15,4)) * TRY_CAST(rest AS decimal(16,6)) / cantitate AS decimal(27,10)) * TRY_CAST(curs AS
        // decimal(18,8)), ...) = decimal(38,10), o trimite intreaga. Modul 1: 0,01; modul 4 (in sus, rest sub jumatate de ban): 0,02.
        // Doua comenzi identice, facute si inchise pe modul implicit; procedura sterge si rescrie randurile intervalului la fiecare rulare.
        await Ensure();
        async Task<long> ClosedRest()
        {
            var partial = await Delivered(300m, 0.0001m, 0.00005m, 199.999m);
            var order = await Send(new GetSalesOrder(partial.OrderId));
            await Send(new CloseSalesOrderLines(partial.OrderId, [partial.OrderLineId], await Reason("STOCLIPSA"), order.Header.RowVersion));
            // Presupunerea calculului, citita din baza.
            Assert.Equal((100.001m, 0.03m, 300m, 1m), await Query<(decimal ClosedQtyBase, decimal NetAmount, decimal QtyBase, decimal ExchangeRate)>("""
                SELECT l.ClosedQtyBase, l.NetAmount, l.QtyBase, o.ExchangeRate FROM sales.SalesOrderLine AS l JOIN sales.SalesOrder AS o ON o.Id = l.SalesOrderId
                WHERE l.Id = @Id
                """, new { Id = partial.OrderLineId }));
            return partial.OrderLineId;
        }

        var (first, second) = (await ClosedRest(), await ClosedRest());

        async Task<IReadOnlyList<(decimal LostQty, decimal LostAmountRon)>> Read()
        {
            await Send(new GetServiceLevel(Today.AddDays(-1), Today.AddDays(30)));
            return await QueryList<(decimal LostQty, decimal LostAmountRon)>(
                "SELECT LostQty, LostAmountRon FROM sales.OrderLineService WHERE OrderLineId IN (@first, @second) ORDER BY OrderLineId", new { first, second });
        }

        Assert.Equal([(100.001m, 0.01m), (100.001m, 0.01m)], await Read());
        await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.ToPositiveInfinity);
        try
        {
            Assert.Equal([(100.001m, 0.02m), (100.001m, 0.02m)], await Read());
        }
        finally
        {
            // Celelalte teste ale clasei lucreaza pe politica implicita.
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.AwayFromZero);
        }
    }

    [Fact]
    [Trait("Regula", "NET-14")]
    public async Task A_negative_list_price_is_refused_on_the_lines_of_quotes_orders_notes_and_invoices()
    {
        // Migrarea 2026.12.283 (R112, G98): pretul de lista nu e negativ pe nicio linie; sales.usp_Fact_Write ia semnul valorii de lista numai din
        // cantitate. O scriere directa cu pret de lista negativ e refuzata de constrangerea tabelului (eroarea 547), iar linia ramane neschimbata.
        await Ensure();
        var d = await Delivered(1m, 2m, 1m);
        var invoice = await Invoiced(d, 1m);
        var c = await Catalog(2m);
        var quote = await Send(new SaveQuote(Id: null, TransactionTypeId: null, Kind: QuoteKind.Standard, DocDate: Today, PartnerId: d.Partner, ContactId: null,
            QuoteEmail: null, DeliveryPointId: null, SalesAgentId: null, SalesChannelId: null, CustomerRfqRef: "RFQ-LP", CustomerRfqDate: Today, RfqSource: RfqSource.Email,
            CurrencyCode: "RON", PriceListId: c.ListId, PaymentTermDays: 30, PaymentMethodId: null, ShippingMethodId: null, Incoterm: null, IncotermPlace: null,
            WarehouseId: null, RequestedDate: null, ValidUntil: null, TentativeReserve: false, NextFollowUpDate: null, NoteToCustomer: null, InternalNote: null,
            Lines: [new QuoteLineInput(null, QuoteLineKind.Item, c.Variant, null, 1m, null, null, true, false, null, 0m, null, null)], RowVersion: null));

        foreach (var (table, key, id, constraint) in new[]
        {
            ("sales.SalesQuoteLine", "QuoteId", quote.Id, "CK_SalesQuoteLine_ListPrice"),
            ("sales.SalesOrderLine", "SalesOrderId", d.OrderId, "CK_SalesOrderLine_ListPrice"),
            ("sales.SalesDeliveryNoteLine", "DeliveryNoteId", d.Note.Header.Id, "CK_SalesDeliveryNoteLine_ListPrice"),
            ("sales.SalesInvoiceLine", "InvoiceId", invoice.Header.Id, "CK_SalesInvoiceLine_ListPrice"),
        })
        {
            // Linia exista si are pretul de lista scris de aplicatie (2 lei).
            Assert.Equal(2m, await Query<decimal>($"SELECT ListPrice FROM {table} WHERE {key} = @id", new { id }));
            var refused = await Assert.ThrowsAsync<SqlException>(() => Query<int>($"UPDATE {table} SET ListPrice = -0.000001 WHERE {key} = @id; SELECT @@ROWCOUNT", new { id }));
            Assert.Equal(547, refused.Number);
            Assert.Contains(constraint, refused.Message, StringComparison.Ordinal);
            Assert.Equal(2m, await Query<decimal>($"SELECT ListPrice FROM {table} WHERE {key} = @id", new { id }));
            // Zero si lipsa pretului de lista raman permise (linie fara pret in lista, V2 3.9).
            foreach (var allowed in new[] { "0", "NULL", "2" })
            {
                Assert.Equal(1, await Query<int>($"UPDATE {table} SET ListPrice = {allowed} WHERE {key} = @id; SELECT @@ROWCOUNT", new { id }));
            }

            Assert.Equal(2m, await Query<decimal>($"SELECT ListPrice FROM {table} WHERE {key} = @id", new { id }));
        }
    }

    /// <summary>Factura restanta in ziua data, dupa regula comuna a panoului si a drumului documentului (V7 3.6).</summary>
    private Task<bool> OverdueOn(long invoiceId, DateOnly day, int? companyId = null) =>
        Query<bool>("SELECT CAST(CASE WHEN EXISTS (SELECT 1 FROM sales.fn_OverdueInvoices(@C, @day) WHERE InvoiceId = @invoiceId) THEN 1 ELSE 0 END AS bit)",
            new { C = companyId ?? Database.CompanyId, day, invoiceId });

    /// <summary>Doua rate, cu scadenta facturii pe ultima.</summary>
    private Task<int> Instalments(long invoiceId, DateOnly first, decimal firstAmount, DateOnly last, decimal lastAmount) => Query<int>("""
        UPDATE sales.SalesInvoice SET DocDate = DATEADD(DAY, -30, @first), DueDate = @last WHERE Id = @invoiceId;
        DELETE FROM sales.SalesInvoiceDueDate WHERE InvoiceId = @invoiceId;
        INSERT INTO sales.SalesInvoiceDueDate (InvoiceId, Seq, DueDate, Amount) VALUES (@invoiceId, 1, @first, @firstAmount), (@invoiceId, 2, @last, @lastAmount);
        SELECT @@ROWCOUNT;
        """, new { invoiceId, first, firstAmount, last, lastAmount });

    [Fact]
    [Trait("Criteriu", "02.03-V5-3.1")]
    public async Task An_invoice_paid_in_full_is_collected_and_no_longer_overdue_until_the_allocation_is_undone()
    {
        await Ensure();
        // 1.210 lei cu TVA, la un agent care isi vede numai facturile lui: panoul numara numai factura asta, oricare ar fi ziua si celelalte teste.
        var (agent, agentUser) = await Agent("Agent Restante", "AGENT_VANZARI");
        var id = (await Sold(10m, 100m, 60m, agent)).Header.Id;
        // Scadenta trecuta: factura e restanta.
        await Query<int>("UPDATE sales.SalesInvoice SET DocDate = DATEADD(DAY, -40, DocDate), DueDate = DATEADD(DAY, -40, DocDate) WHERE Id = @id; SELECT @@ROWCOUNT;", new { id });
        async Task<(int Overdue, string? Pending)> Overdue() => ((await Send(new GetSalesDashboard(), agentUser)).OverdueInvoices,
            (await Send(new GetSalesDocumentTrace(SalesDocumentTypes.Invoice, id))).Nodes
                .Single(n => n.DocumentType == SalesDocumentTypes.Invoice && n.DocumentId == id).Pending);
        Assert.Equal((1, "OVERDUE"), await Overdue());

        // Partida unui furnizor sau a altui document cu acelasi identificator nu o atinge.
        await Settle(id, 1210m, 9_300_001, 1210m, role: PartnerRole.Supplier);
        await Settle(id, 1210m, 9_300_002, 1210m, type: "Finance.OpeningBalance");
        Assert.Equal(SalesInvoiceStatus.Validated, await StatusOf(id));

        // Un ban neincasat o tine Validata si restanta. Data modificarii se schimba numai cu starea.
        var old = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Unspecified);
        Task<DateTime> ModifiedAt() => Query<DateTime>("SELECT ModifiedAt FROM sales.SalesInvoice WHERE Id = @id", new { id });
        await Query<int>("UPDATE sales.SalesInvoice SET ModifiedAt = @old WHERE Id = @id; SELECT @@ROWCOUNT;", new { id, old });
        await Settle(id, 1209.99m, 9_300_003, 1209.99m);
        Assert.Equal((SalesInvoiceStatus.Validated, old), (await StatusOf(id), await ModifiedAt()));
        Assert.Equal((1, "OVERDUE"), await Overdue());

        // Incasata integral, si la al doilea mesaj; nu mai e restanta nici in panou, nici pe drumul documentului.
        await Settle(id, 1210m, 9_300_004, 0.01m);
        var collectedAt = await ModifiedAt();
        await Settle(id, 1210m, 9_300_004, 0.01m);
        Assert.Equal(SalesInvoiceStatus.Paid, await StatusOf(id));
        Assert.True(collectedAt > old);
        Assert.Equal(collectedAt, await ModifiedAt());
        Assert.Equal((0, (string?)null), await Overdue());

        // Alocarile desfacute o intorc in Validata: iar e restanta.
        await Settle(id, 1209.99m, 9_300_004, 0.01m, isUndo: true);
        await Settle(id, 0m, 9_300_003, 1209.99m, isUndo: true);
        Assert.Equal(SalesInvoiceStatus.Validated, await StatusOf(id));
        Assert.Equal((1, "OVERDUE"), await Overdue());

        // Nota de credit are partida ei, cu acelasi tip de document: ramane Validata.
        var reversal = await Send(new CreateInvoiceReversal(id, await Reason("CANTGRESITA"), null, null));
        var credit = await Send(new GetInvoice(reversal.Id));
        await Send(new ValidateInvoice(credit.Header.Id, credit.Header.RowVersion));
        await Settle(reversal.Id, 1210m, 9_300_005, 1210m);
        Assert.Equal(SalesInvoiceStatus.Validated, await StatusOf(reversal.Id));
        // Factura stornata integral ramane Stornata, desi storno-ul ii inchide partida.
        await Settle(id, 1210m, 9_300_006, 1210m);
        Assert.Equal(SalesInvoiceStatus.Reversed, await StatusOf(id));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V5-3.1")]
    public async Task The_state_of_an_invoice_does_not_depend_on_the_order_in_which_the_messages_arrive()
    {
        await Ensure();
        // In Finante: incasata, apoi desfacuta. Mesajul incasarii, amanat, ajunge dupa cel al desfacerii.
        var undone = (await Sold(10m, 100m, 60m)).Header.Id;
        await Settle(undone, 0m, 9_310_001, 1210m, isUndo: true);
        await Settle(undone, 0m, 9_310_001, 1210m);
        Assert.Equal(SalesInvoiceStatus.Validated, await StatusOf(undone));

        // Desfacuta, apoi incasata din nou: mesajul desfacerii ajunge ultimul.
        var again = (await Sold(10m, 100m, 60m)).Header.Id;
        await Settle(again, 1210m, 9_310_002, 1210m);
        await Settle(again, 1210m, 9_310_003, 1210m);
        await Settle(again, 1210m, 9_310_002, 1210m, isUndo: true);
        Assert.Equal(SalesInvoiceStatus.Paid, await StatusOf(again));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V5-3.1")]
    public async Task Two_messages_of_the_same_invoice_are_handled_one_after_the_other()
    {
        await Ensure();
        var id = (await Sold(10m, 100m, 60m)).Header.Id;
        var second = Task.CompletedTask;
        await InTransaction(async services =>
        {
            // Primul mesaj lucreaza pe factura; al doilea asteapta si citeste suma abia dupa el: intre timp, incasarea s-a desfacut.
            await services.GetRequiredService<ISalesAnalysisStore>().LockInvoiceAsync(Database.CompanyId, id, Ct);
            second = Settle(id, 1210m, 9_330_001, 1210m);
            await Task.Delay(TimeSpan.FromSeconds(1), Ct);
            Assert.False(second.IsCompleted);
            FakeAllocations.Allocated[id] = 0m;
        });
        await second;
        Assert.Equal(SalesInvoiceStatus.Validated, await StatusOf(id));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V5-3.1")]
    [Trait("Regula", "SP-16")]
    public async Task The_message_of_one_invoice_does_not_wait_for_another_invoice()
    {
        await Ensure();
        var (mine, other) = ((await Sold(10m, 100m, 60m)).Header.Id, (await Sold(10m, 100m, 60m)).Header.Id);
        // Planul ramas de la un lot al jobului, mai mare decat tabela de facturi: fara cautarea dupa cheie ar parcurge-o si ar astepta dupa orice factura blocata.
        await Query<int>("EXEC sp_recompile N'sales.usp_Invoice_SetCollected'; SELECT 1;");
        await InTransaction(services => services.GetRequiredService<ISalesAnalysisStore>().SetCollectedAsync(Database.CompanyId,
            Enumerable.Range(1, CheckOlderInvoicesCollected.Batch).Select(i => new InvoiceCollected(long.MaxValue - i, 0m)).ToList(), onlyMissing: true, Ct));
        await InTransaction(async services =>
        {
            await services.GetRequiredService<ISalesAnalysisStore>().LockInvoiceAsync(Database.CompanyId, other, Ct);
            await Settle(mine, 1210m, 9_340_001, 1210m).WaitAsync(TimeSpan.FromSeconds(15), Ct);
        });
        Assert.Equal(SalesInvoiceStatus.Paid, await StatusOf(mine));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V7-3.6")]
    public async Task An_invoice_in_instalments_is_overdue_while_a_passed_instalment_is_not_covered_by_collections()
    {
        await Ensure();
        // Doua rate din 1.210 lei: 400 si 810. Scadenta facturii e a ultimei rate. Zilele sunt date functiei, deci testul nu depinde de ziua rularii.
        var invoice = await Sold(10m, 100m, 60m);
        Assert.Equal(1210m, invoice.Header.TotalAmount);
        var id = invoice.Header.Id;
        var (first, last) = (new DateOnly(2026, 6, 10), new DateOnly(2026, 6, 30));
        await Instalments(id, first, 400m, last, 810m);

        // Prima rata inca nu e restanta in ziua scadentei; de a doua zi da, desi ultima scadenta n-a trecut. Numai la firma ei.
        Assert.False(await OverdueOn(id, first));
        Assert.True(await OverdueOn(id, first.AddDays(1)));
        Assert.False(await OverdueOn(id, first.AddDays(1), await NewCompany()));

        // Un ban din rata ramas neincasat o tine restanta; rata incasata intreaga, nu.
        await Settle(id, 399.99m, 9_200_001, 399.99m);
        Assert.True(await OverdueOn(id, first.AddDays(1)));
        await Settle(id, 400m, 9_200_002, 0.01m);
        Assert.False(await OverdueOn(id, first.AddDays(1)));
        Assert.False(await OverdueOn(id, last));

        // Trece si ultima scadenta: restul e restant, pana la ultimul ban.
        Assert.True(await OverdueOn(id, last.AddDays(1)));
        await Settle(id, 1209.99m, 9_200_003, 809.99m);
        Assert.True(await OverdueOn(id, last.AddDays(1)));
        await Settle(id, 1210m, 9_200_004, 0.01m);
        Assert.False(await OverdueOn(id, last.AddDays(1)));
    }

    /// <summary>R261: dupa o reevaluare, lei incasati si lei facturati sunt la cursuri diferite; starea si ratele se socotesc in valuta facturii.</summary>
    [Fact]
    [Trait("Criteriu", "02.03-V5-3.1")]
    [Trait("Criteriu", "02.03-V7-3.6")]
    public async Task The_state_and_the_instalments_of_an_invoice_in_euro_follow_the_euro_collected()
    {
        await Ensure();
        // 242 EUR la cursul 5 (1.210 lei), in doua rate: 100 si 142.
        async Task<long> Euro()
        {
            var id = (await Sold(10m, 100m, 60m)).Header.Id;
            await Query<int>("""
                UPDATE sales.SalesInvoice SET CurrencyCode = 'EUR', ExchangeRate = 5, ExchangeRateDate = DocDate, NetAmount = 200, VatAmount = 42, TotalAmount = 242,
                    AmountDue = 242
                WHERE Id = @id;
                SELECT @@ROWCOUNT;
                """, new { id });
            return id;
        }

        var (first, last) = (new DateOnly(2026, 6, 10), new DateOnly(2026, 6, 30));
        // Reevaluata la 4,97: rata de 100 EUR stinge 497 lei, iar factura intreaga 1.202,74, mai putin decat s-a facturat.
        var lower = await Euro();
        await Instalments(lower, first, 100m, last, 142m);
        await Settle(lower, 100m, 9_320_001, 497m);
        Assert.False(await OverdueOn(lower, last));
        await Settle(lower, 242m, 9_320_002, 705.74m);
        Assert.Equal(SalesInvoiceStatus.Paid, await StatusOf(lower));
        Assert.False(await OverdueOn(lower, last.AddDays(1)));

        // Reevaluata la 5,10: 240 EUR sting 1.224 lei, mai mult decat s-a facturat, dar mai sunt 2 EUR de incasat.
        var higher = await Euro();
        await Instalments(higher, first, 100m, last, 142m);
        await Settle(higher, 240m, 9_320_003, 1224m);
        Assert.Equal(SalesInvoiceStatus.Validated, await StatusOf(higher));
        Assert.True(await OverdueOn(higher, last.AddDays(1)));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V7-3.6")]
    public async Task An_invoice_covered_by_the_advance_is_never_overdue()
    {
        await Ensure();
        // Avansul scade toata suma: total zero, nicio rata, iar scadenta e data facturii + termenul (InvoiceCalculator.LastDueDate).
        var id = (await Sold(10m, 100m, 60m)).Header.Id;
        await Query<int>("""
            DELETE FROM sales.SalesInvoiceDueDate WHERE InvoiceId = @id;
            UPDATE sales.SalesInvoice SET NetAmount = 0, VatAmount = 0, TotalAmount = 0, AmountDue = 0 WHERE Id = @id;
            SELECT @@ROWCOUNT;
            """, new { id });
        Assert.False(await OverdueOn(id, Today.AddYears(1)));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V5-3.1")]
    public async Task The_invoices_from_before_the_collected_amount_take_it_from_finance_with_their_state()
    {
        await Ensure();
        // Trei incasari pe 7 bucati a 14,29 lei: partile din valoarea neta a randului, rotunjite fiecare, dau 100,0299 in loc de 100,03 si nu ating starea.
        var full = await Sold(7m, 14.29m, 6m);
        Assert.Equal((100.03m, 121.04m), (full.Header.NetAmountRon, full.Header.TotalAmountRon));
        await Settle(full.Header.Id, 20m, 9_100_001, 20m);
        await Settle(full.Header.Id, 50m, 9_100_002, 30m);
        await Settle(full.Header.Id, 121.04m, 9_100_003, 71.04m);
        Assert.Equal(100.0299m, Assert.Single(await Facts(full.Header.Id)).CollectedAmountRon);
        Assert.Equal(SalesInvoiceStatus.Paid, await StatusOf(full.Header.Id));
        var cent = await Sold(7m, 14.29m, 6m);
        await Settle(cent.Header.Id, 121.03m, 9_100_004, 121.03m);
        var unpaid = await Sold(1m, 100m, 60m);
        var reversed = await Sold(1m, 100m, 60m);
        var reversal = await Send(new CreateInvoiceReversal(reversed.Header.Id, await Reason("CANTGRESITA"), null, null));
        await Send(new ValidateInvoice(reversal.Id, (await Send(new GetInvoice(reversal.Id))).Header.RowVersion));

        // Starea de dinainte: fara coloana, cu facturile incasate ramase Validate. Se ruleaza scriptul migrarii, in afara tipului, tinut de procedura.
        await Query<int>("""
            UPDATE sales.SalesInvoice SET [Status] = 3 WHERE [Status] = 4;
            DROP INDEX IX_SalesInvoice_CollectedMissing ON sales.SalesInvoice;
            ALTER TABLE sales.SalesInvoice DROP CONSTRAINT DF_SI_Collected, COLUMN CollectedAmount;
            SELECT 1;
            """);
        var script = await File.ReadAllTextAsync(Path.Combine(TestPaths.RepositoryRoot(), "src", "Modules", "Sales", "Erp.Sales.Infrastructure", "Database", "Migrations",
            "2026.12.291_SalesInvoice_Collected.sql"), Ct);
        foreach (var batch in script.ReplaceLineEndings("\n").Split("\nGO\n", StringSplitOptions.RemoveEmptyEntries).Where(b => !b.Contains("CREATE TYPE", StringComparison.Ordinal)))
        {
            await Query<int>(batch + "\nSELECT 1;");
        }

        Task<decimal?> Collected(long id) => Query<decimal?>("SELECT CollectedAmount FROM sales.SalesInvoice WHERE Id = @id", new { id });
        Assert.Null(await Collected(full.Header.Id));
        Assert.Equal(0m, await Collected(reversed.Header.Id));
        Assert.Equal(0m, await Collected(reversal.Id));
        // O incasare venita inaintea jobului isi scrie suma; jobul nu mai trece peste ea, chiar daca a citit una mai veche.
        await Settle(cent.Header.Id, 121.04m, 9_100_005, 0.01m);
        await InTransaction(services => services.GetRequiredService<ISalesAnalysisStore>().SetCollectedAsync(Database.CompanyId,
            [new InvoiceCollected(cent.Header.Id, 121.03m)], onlyMissing: true, Ct));
        Assert.Equal((SalesInvoiceStatus.Paid, 121.04m), (await StatusOf(cent.Header.Id), await Collected(cent.Header.Id)));

        // Jobul de a doua zi nu mai are ce verifica, deci nu mai scrie nimic in audit.
        var missing = await Query<int>("SELECT COUNT(*) FROM sales.SalesInvoice WHERE CollectedAmount IS NULL");
        await using (var provider = Services(null, null))
        {
            var job = new SalesAnalysisJob(provider.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System, NullLogger<SalesAnalysisJob>.Instance);
            await job.RunAsync(Ct);
            await job.RunAsync(Ct);
        }

        var paid = await Query<int>("SELECT COUNT(*) FROM sales.SalesInvoice WHERE [Status] = 4 AND Id <> @Id", new { cent.Header.Id });
        var entry = Assert.Single(await QueryList<(string EntityType, string Changes)>(
            "SELECT EntityType, Changes FROM core.AuditEntry WHERE Action = 'Sales.Invoice.CheckCollected'"));
        Assert.Equal((SalesDocumentTypes.Invoice, $$"""{"checked":{{missing}},"collected":{{paid}}}"""), entry);
        Assert.Equal((SalesInvoiceStatus.Paid, 121.04m), (await StatusOf(full.Header.Id), await Collected(full.Header.Id)));
        Assert.Equal((SalesInvoiceStatus.Validated, 0m), (await StatusOf(unpaid.Header.Id), await Collected(unpaid.Header.Id)));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM sales.SalesInvoice WHERE CollectedAmount IS NULL"));
        // Factura noua incepe cu zero incasat, nu ca una neverificata.
        Assert.Equal(0m, await Collected((await Sold(1m, 100m, 60m)).Header.Id));
    }

    /// <summary>Firma jobului e cea a contextului de test.</summary>
    private sealed class SameCompany : ISystemContextScope
    {
        public void Enter(int companyId, Guid? correlationId = null)
        {
        }
    }
}
