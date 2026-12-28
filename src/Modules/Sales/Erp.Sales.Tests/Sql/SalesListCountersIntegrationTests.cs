using Erp.Core.Contracts;
using Erp.Sales.Application;
using Erp.Sales.Application.Agents;
using Erp.Sales.Application.Orders;
using Erp.Sales.Application.Quotes;
using Erp.Sales.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Sales.Tests.Sql;

/// <summary>
/// Contoarele din capul listelor de comenzi și oferte pe SQL Server real (V3 11; R258): numără toate documentele vizibile ale firmei, nu primele 1.000 aduse de listă.
/// Documentele se scriu direct în tabele, în firme noi, ca fiecare test să-și compare contoarele întregi.
/// </summary>
[Trait("Category", "Integration")]
[Trait("Regula", "SP-10")]
public sealed class SalesListCountersIntegrationTests(SalesDatabase database) : SalesTestBase(database), IClassFixture<SalesDatabase>
{
    private static readonly DateOnly Day = new(2026, 6, 10);

    /// <summary>10 iunie, 01:30 la București: în UTC e încă 9 iunie, deci „azi” trebuie luat după ora României (NET-29).</summary>
    protected override void Configure(IServiceCollection services) =>
        services.AddSingleton<TimeProvider>(new FixedClock(new DateTimeOffset(2026, 6, 9, 22, 30, 0, TimeSpan.Zero)));

    private static DateTime At(DateOnly day) => day.ToDateTime(TimeOnly.MinValue);

    private static string Unique(string prefix) => prefix + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

    private Task<int> Variant() => Query<int>("""
        DECLARE @Base int, @Set int;
        SELECT TOP (1) @Set = l.UomSetId, @Base = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
        INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
        VALUES (@code, N'Articol ' + @code, 1, @Set, @Base, (SELECT TOP (1) Id FROM core.VatRate ORDER BY Id), 1, 1);
        DECLARE @ItemId int = SCOPE_IDENTITY();
        INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@ItemId, @Base, 1);
        INSERT INTO core.ItemVariant (ItemId, Code, Name, CreatedBy) VALUES (@ItemId, @code, @code, 1);
        SELECT CAST(SCOPE_IDENTITY() AS int);
        """, new { code = Unique("C") });

    /// <summary>Comenzi confirmate fără livrări, mai noi decât cele de verificat: lista se umple cu ele.</summary>
    private Task<int> Fill(int companyId, int count) => Query<int>("""
        WITH N AS (SELECT TOP (@count) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS n FROM sys.all_columns AS a CROSS JOIN sys.all_columns AS b)
        INSERT INTO sales.SalesOrder (CompanyId, TransactionTypeId, Number, DocDate, PartnerId, CurrencyCode, PriceDate, PaymentTermDays, WarehouseId, [Status], NetAmount, CreatedBy)
        SELECT @companyId, (SELECT TOP (1) Id FROM core.TransactionType ORDER BY Id), CONCAT(N'NOU-', n), @day, @customer, 'RON', @day, 30, 1, 3, 1, 1 FROM N;
        SELECT @@ROWCOUNT;
        """, new { companyId, count, day = At(Day), customer = Database.CustomerId });

    /// <summary>O comandă veche; cu dată promisă are o linie cu o livrare nelivrată.</summary>
    private Task<long> Order(int companyId, SalesOrderStatus status, decimal net, string currency = "RON", DateOnly? promised = null, DateOnly? risk = null, int? variant = null,
        bool creditHold = false, bool advanceHold = false, bool approvalHold = false, int? partnerId = null) => Query<long>("""
            INSERT INTO sales.SalesOrder (CompanyId, TransactionTypeId, Number, DocDate, PartnerId, CurrencyCode, PriceDate, PaymentTermDays, WarehouseId, [Status], NetAmount,
                CreditHold, AdvanceHold, ApprovalHold, CreatedBy)
            VALUES (@companyId, (SELECT TOP (1) Id FROM core.TransactionType ORDER BY Id), @number, @old, @partner, @currency, @old, 30, 1, @status, @net,
                @creditHold, @advanceHold, @approvalHold, 1);
            DECLARE @Id bigint = SCOPE_IDENTITY();
            IF @promised IS NOT NULL
            BEGIN
                INSERT INTO sales.SalesOrderLine (SalesOrderId, [LineNo], LineKind, ItemVariantId, UomId, Qty, QtyBase)
                VALUES (@Id, 1, 1, @variant, (SELECT i.BaseUomId FROM core.ItemVariant AS v JOIN core.Item AS i ON i.Id = v.ItemId WHERE v.Id = @variant), 10, 10);
                INSERT INTO sales.SalesOrderSchedule (LineId, Seq, RequestedDate, PromisedDate, PromiseRiskDate, Qty, QtyBase)
                VALUES (SCOPE_IDENTITY(), 1, @promised, @promised, @risk, 10, 10);
            END;
            SELECT @Id;
            """, new
        {
            companyId, number = Unique("CV-"), old = new DateTime(2026, 1, 15), partner = partnerId ?? Database.CustomerId, currency, status = (byte)status, net, creditHold,
            advanceHold, approvalHold, promised = promised is { } p ? At(p) : (DateTime?)null, risk = risk is { } r ? At(r) : (DateTime?)null, variant,
        });

    private Task<long> Quote(int companyId, QuoteStatus status, decimal net, DateOnly validUntil, DateTime? sentAt = null, string currency = "RON", int? partnerId = null) =>
        Query<long>("""
            INSERT INTO sales.SalesQuote (CompanyId, TransactionTypeId, Number, DocDate, PartnerId, CurrencyCode, PriceDate, PaymentTermDays, ValidUntil, [Status], NetAmount,
                SentAt, CreatedBy)
            VALUES (@companyId, (SELECT TOP (1) Id FROM core.TransactionType ORDER BY Id), @number, @old, @partner, @currency, @old, 30, @validUntil, @status, @net, @sentAt, 1);
            SELECT CAST(SCOPE_IDENTITY() AS bigint);
            """, new { companyId, number = Unique("OF-"), old = new DateTime(2026, 1, 15), partner = partnerId ?? Database.CustomerId, currency, validUntil = At(validUntil),
            status = (byte)status, net, sentAt });

    [Fact]
    [Trait("Criteriu", "02.03-V3-11")]
    [Trait("Regula", "SP-25")]
    public async Task The_order_counters_cover_every_order_and_match_the_views_of_the_list()
    {
        var (company, other, variant) = (await NewCompany(), await NewCompany(), await Variant());
        await Fill(company, 1100);
        var late = await Order(company, SalesOrderStatus.Confirmed, 7m, promised: Day.AddDays(-1), variant: variant);
        await Order(company, SalesOrderStatus.Confirmed, 8m, promised: Day, variant: variant);
        var risk = await Order(company, SalesOrderStatus.Confirmed, 9m, "EUR", promised: Day.AddDays(3), risk: Day.AddDays(9), variant: variant);
        await Order(company, SalesOrderStatus.Draft, 100.25m);
        await Order(company, SalesOrderStatus.PendingApproval, 50.10m);
        await Order(company, SalesOrderStatus.Confirmed, 1m, creditHold: true);
        await Order(company, SalesOrderStatus.Confirmed, 2m, advanceHold: true);
        await Order(company, SalesOrderStatus.Confirmed, 4m, approvalHold: true);
        await Order(company, SalesOrderStatus.Closed, 1000m, creditHold: true);
        await Order(company, SalesOrderStatus.Cancelled, 1000m, creditHold: true);
        await Order(other, SalesOrderStatus.Confirmed, 5000m, promised: Day.AddDays(-1), risk: Day.AddDays(9), variant: variant, creditHold: true);

        var counters = await Send(new GetSalesOrderCounters(), companyId: company);
        Assert.Equal(
        [
            new ListCounter((byte)SalesOrderCounter.Open, "EUR", 1, 9m), new((byte)SalesOrderCounter.Open, "RON", 1105, 1122m), new((byte)SalesOrderCounter.AtRisk, "EUR", 1, 9m),
            new((byte)SalesOrderCounter.Late, "RON", 1, 7m), new((byte)SalesOrderCounter.Drafts, "RON", 1, 100.25m), new((byte)SalesOrderCounter.ToApprove, "RON", 1, 50.10m),
            new((byte)SalesOrderCounter.Holds, "RON", 3, 7m),
        ], counters);

        // Lista rămâne la primele 1.000, dar vederile ei găsesc documentele vechi pe care le numără contorul.
        Assert.Equal(1000, (await Send(new GetSalesOrders(SalesOrderStatus.Confirmed), companyId: company)).Count);
        Assert.Equal(late, Assert.Single(await Send(new GetSalesOrders(Attention: SalesOrderAttention.Late), companyId: company)).Id);
        Assert.Equal(risk, Assert.Single(await Send(new GetSalesOrders(Attention: SalesOrderAttention.AtRisk), companyId: company)).Id);
        Assert.Equal(3, (await Send(new GetSalesOrders(OnlyHolds: true), companyId: company)).Count);
        Assert.Single(await Send(new GetSalesOrders(SalesOrderStatus.Draft), companyId: company));
        Assert.Single(await Send(new GetSalesOrders(SalesOrderStatus.PendingApproval), companyId: company));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V3-11")]
    [Trait("Regula", "NET-29")]
    public async Task The_quote_counters_match_the_views_and_count_the_days_after_the_romanian_calendar()
    {
        var (company, other) = (await NewCompany(), await NewCompany());
        var far = Day.AddDays(60);
        await Quote(company, QuoteStatus.PendingApproval, 100.25m, far);
        await Quote(company, QuoteStatus.PendingApproval, 50.10m, far, currency: "EUR");
        // Expiră peste 5 zile (termenul implicit) și azi; peste 6 zile și ieri nu intră.
        var expiring = new[] { await Quote(company, QuoteStatus.Sent, 7m, Day.AddDays(5), Now(-1)), await Quote(company, QuoteStatus.Sent, 8m, Day, Now(-1)) };
        await Quote(company, QuoteStatus.Sent, 1000m, Day.AddDays(6), Now(-1));
        await Quote(company, QuoteStatus.Sent, 1000m, Day.AddDays(-1), Now(-1));
        // Trimise în aceeași zi UTC, 3 iunie, dar la București una la 23:59 (șapte zile până la 10 iunie) și cealaltă după miezul nopții, în 4 iunie (șase).
        var unanswered = await Quote(company, QuoteStatus.Sent, 9m, far, new DateTime(2026, 6, 3, 20, 59, 0));
        var recent = await Quote(company, QuoteStatus.Sent, 1000m, far, new DateTime(2026, 6, 3, 21, 1, 0));
        await Quote(company, QuoteStatus.Draft, 1000m, Day);
        await Quote(other, QuoteStatus.Sent, 5000m, Day, new DateTime(2026, 5, 1));

        var counters = await Send(new GetQuoteCounters(), companyId: company);
        Assert.Equal(
        [
            new ListCounter((byte)QuoteCounter.ToApprove, "EUR", 1, 50.10m), new((byte)QuoteCounter.ToApprove, "RON", 1, 100.25m), new((byte)QuoteCounter.ExpiringSoon, "RON", 2, 15m),
            new((byte)QuoteCounter.Unanswered, "RON", 1, 9m),
        ], counters);

        Assert.Equal(2, (await Send(new GetQuotes(QuoteStatus.PendingApproval), companyId: company)).Count);
        var soon = await Send(new GetQuotes(ExpiringSoon: true), companyId: company);
        Assert.Equal(expiring.Order(), soon.Select(q => q.Id).Order());
        Assert.All(soon, q => Assert.True(q.ExpiringSoon));
        var row = Assert.Single(await Send(new GetQuotes(Unanswered: true), companyId: company));
        Assert.Equal((unanswered, 7), (row.Id, row.DaysWithoutAnswer));
        Assert.Equal(6, (await Send(new GetQuotes(QuoteStatus.Sent), companyId: company)).Single(q => q.Id == recent).DaysWithoutAnswer);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V1-3.7")]
    public async Task A_field_agent_counts_only_the_documents_of_the_portfolio()
    {
        var user = await Database.CreateUser("Agent contoare", "AGENT_VANZARI");
        var agent = await Send(new SaveSalesAgent(null, Unique("A"), "Agent contoare", user, null, null, AgentKind.Field, null, null, 10m, null, new DateOnly(2026, 1, 1), null, true, null));
        var (mine, foreign) = (await Database.CreatePartner("Client portofoliu SRL"), await Database.CreatePartner("Client străin SRL"));
        await Send(new SaveAgentPortfolio(null, agent.Id, mine, null, null, true, null, null, null, new DateOnly(2026, 1, 1), null, null));
        var company = Database.CompanyId;
        await Order(company, SalesOrderStatus.Draft, 10m, partnerId: mine);
        await Order(company, SalesOrderStatus.Draft, 20m, partnerId: foreign);
        await Quote(company, QuoteStatus.PendingApproval, 30m, Day.AddDays(60), partnerId: mine);
        await Quote(company, QuoteStatus.PendingApproval, 40m, Day.AddDays(60), partnerId: foreign);

        Assert.Equal([new ListCounter((byte)SalesOrderCounter.Drafts, "RON", 1, 10m)], await Send(new GetSalesOrderCounters(), userId: user));
        Assert.Equal([new ListCounter((byte)QuoteCounter.ToApprove, "RON", 1, 30m)], await Send(new GetQuoteCounters(), userId: user));
        Assert.Equal([new ListCounter((byte)SalesOrderCounter.Drafts, "RON", 2, 30m)], await Send(new GetSalesOrderCounters(), userId: Database.ChiefUserId));
        Assert.Equal([new ListCounter((byte)QuoteCounter.ToApprove, "RON", 2, 70m)], await Send(new GetQuoteCounters(), userId: Database.ChiefUserId));
    }

    private static DateTime Now(int days) => new DateTime(2026, 6, 9, 12, 0, 0).AddDays(days);

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
