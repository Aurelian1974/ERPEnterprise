using System.Collections.Concurrent;
using Erp.Core.Contracts;
using Erp.Sales.Application;
using Erp.Sales.Application.Orders;
using Erp.Sales.Application.Pricing;
using Erp.Sales.Application.Quotes;
using Erp.Sales.Application.Settings;
using Erp.Sales.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Sales.Tests.Sql;

/// <summary>
/// Registrul de stoc al testelor comenzii: rezervarile pe (modul, linie) si disponibilul proiectat fixat pe varianta (Stocurile nu sunt in containerul
/// testelor vanzarilor). Static: fiecare cerere isi face containerul ei.
/// </summary>
public sealed class FakeStockLedger : IStockLedger
{
    public static ConcurrentDictionary<(string Module, long LineId), ReservationRequest> Reservations => PerTestClass.Get<ConcurrentDictionary<(string Module, long LineId), ReservationRequest>>(typeof(FakeStockLedger));

    public static ConcurrentDictionary<int, decimal[]> Projections => PerTestClass.Get<ConcurrentDictionary<int, decimal[]>>(typeof(FakeStockLedger));

    /// <summary>Consumul rezervarii pe linia sursa, din iesirile cu ConsumesReservationOfSourceLineId (ca S5: nu revine la stornare).</summary>
    public static ConcurrentDictionary<long, decimal> Consumed => PerTestClass.Get<ConcurrentDictionary<long, decimal>>(typeof(FakeStockLedger));

    /// <summary>Miscarile scrise, pe documentul sursa.</summary>
    public static ConcurrentDictionary<long, StockPostingRequest> Postings => PerTestClass.Get<ConcurrentDictionary<long, StockPostingRequest>>(typeof(FakeStockLedger));

    /// <summary>Toate miscarile scrise, in ordine (returul scrie de mai multe ori pe acelasi document).</summary>
    public static ConcurrentQueue<StockPostingRequest> Log => PerTestClass.Get<ConcurrentQueue<StockPostingRequest>>(typeof(FakeStockLedger));

    /// <summary>Loturile propuse FEFO pe varianta si costul unitar pe varianta (implicit 2,5).</summary>
    public static ConcurrentDictionary<int, LotAllocationDto[]> Lots => PerTestClass.Get<ConcurrentDictionary<int, LotAllocationDto[]>>(typeof(FakeStockLedger));

    public static ConcurrentDictionary<int, decimal> Costs => PerTestClass.Get<ConcurrentDictionary<int, decimal>>(typeof(FakeStockLedger));

    /// <summary>Stocul faptic pe gestiune si varianta (de exemplu, marfa in consignatie la client).</summary>
    public static ConcurrentDictionary<(int WarehouseId, int ItemVariantId), decimal> OnHand => PerTestClass.Get<ConcurrentDictionary<(int WarehouseId, int ItemVariantId), decimal>>(typeof(FakeStockLedger));

    /// <summary>Variantele a caror iesire esueaza (stoc insuficient), pentru tranzactia facturii cu livrare (V1-A6).</summary>
    public static ConcurrentDictionary<int, bool> Failing => PerTestClass.Get<ConcurrentDictionary<int, bool>>(typeof(FakeStockLedger));

    private static long movementId;

    /// <summary>Starea testului anterior (alta baza, aceleasi Id-uri de linie) nu trece in testul urmator.</summary>
    public static void Reset()
    {
        Reservations.Clear();
        Projections.Clear();
        Consumed.Clear();
        Postings.Clear();
        Log.Clear();
        Lots.Clear();
        Costs.Clear();
        OnHand.Clear();
        Failing.Clear();
    }

    public bool IsEnabled => true;

    /// <summary>Ca S5: rezervarea tine totalul liniei, consumul inclus; blocat = max(total, consumat) − consumat.</summary>
    public static decimal Open(long lineId) =>
        Reservations.TryGetValue(("sales", lineId), out var r) ? Math.Max(r.QtyBase, Consumed.GetValueOrDefault(lineId)) - Consumed.GetValueOrDefault(lineId) : 0m;

    public Task<ReservationResult> ReserveAsync(ReservationRequest request, CancellationToken ct)
    {
        Reservations[(request.SourceModule, request.SourceLineId)] = request;
        var consumed = request.SourceModule == "sales" ? Consumed.GetValueOrDefault(request.SourceLineId) : 0m;
        return Task.FromResult(new ReservationResult(request.SourceLineId, Math.Max(request.QtyBase, consumed) - consumed, 0m, ReservationStatus.Active));
    }

    public Task ReleaseAsync(int companyId, string sourceModule, long sourceLineId, ReleaseReason reason, CancellationToken ct)
    {
        Reservations.TryRemove((sourceModule, sourceLineId), out _);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<ProjectedAvailabilityDto>> GetProjectedAvailabilityAsync(int companyId, int? depotId, int warehouseId, int itemVariantId,
        DateOnly from, int days, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ProjectedAvailabilityDto>>(Projections.TryGetValue(itemVariantId, out var p)
            ? [.. p.Take(days).Select((q, i) => new ProjectedAvailabilityDto(from.AddDays(i), 0m, 0m, q))]
            : []);

    public Task<StockPostingResult> PostAsync(StockPostingRequest request, CancellationToken ct)
    {
        if (request.Lines.Any(l => l.QtyBase < 0 && Failing.ContainsKey(l.ItemVariantId)))
        {
            throw new ErpException(ErpErrorKind.Conflict, "INV_STOCK_INSUFFICIENT", "Stoc insuficient (simulat).");
        }

        Postings[request.SourceDocumentId] = request;
        Log.Enqueue(request);
        foreach (var line in request.Lines.Where(l => l.ConsumesReservationOfSourceLineId is not null && l.QtyBase < 0))
        {
            Consumed.AddOrUpdate(line.ConsumesReservationOfSourceLineId!.Value, -line.QtyBase, (_, q) => q - line.QtyBase);
        }

        return Task.FromResult(new StockPostingResult([.. request.Lines.Select(l =>
        {
            var cost = l.InboundUnitCost ?? Costs.GetValueOrDefault(l.ItemVariantId, 2.5m);
            return new PostedMovementDto(Interlocked.Increment(ref movementId), l.SourceLineId, l.QtyBase, cost, l.QtyBase * cost, false);
        })]));
    }

    public Task<StockPostingResult> ReverseAsync(StockReversalRequest request, CancellationToken ct) => throw new NotSupportedException();

    public Task<IReadOnlyList<StockAvailabilityDto>> GetAvailabilityAsync(int companyId, int? depotId, int? warehouseId, IReadOnlyCollection<int> itemVariantIds,
        DateOnly onDate, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<StockAvailabilityDto>>([.. itemVariantIds.Where(v => warehouseId is not null && OnHand.ContainsKey((warehouseId.Value, v)))
            .Select(v => new StockAvailabilityDto(v, warehouseId!.Value, depotId, OnHand[(warehouseId!.Value, v)], 0m, OnHand[(warehouseId!.Value, v)]))]);

    public Task ReverseInboundCostAsync(InboundCostReversalRequest request, CancellationToken ct) => throw new NotSupportedException();

    public Task<IReadOnlyDictionary<long, decimal>> InboundCostsAsync(int companyId, string sourceModule, IReadOnlyCollection<long> sourceLineIds, CancellationToken ct) =>
        throw new NotSupportedException();

    public Task<int> AdjustInboundCostAsync(InboundCostAdjustmentRequest request, CancellationToken ct) => throw new NotSupportedException();

    public Task<IReadOnlyList<LotAllocationDto>> ProposeLotsAsync(LotProposalRequest request, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<LotAllocationDto>>(Lots.TryGetValue(request.ItemVariantId, out var lots) ? lots : []);

    public Task<LotInfoDto?> FindLotAsync(int companyId, int itemVariantId, string lotCode, DateOnly? expiryDate, CancellationToken ct) =>
        Task.FromResult<LotInfoDto?>(null);

    public Task<LotInfoDto?> FindCkuAsync(int companyId, string ckuCodeOrUid, CancellationToken ct) => Task.FromResult<LotInfoDto?>(null);

    public Task<SerialInfoDto?> FindSerialAsync(int itemVariantId, string serialNo, CancellationToken ct) => Task.FromResult<SerialInfoDto?>(null);

    public Task<IReadOnlyList<SerialInfoDto>> FindSerialByIdentifierAsync(string value, string? identifierTypeCode, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<SerialInfoDto>>([]);
}

/// <summary>
/// Comanda pe baza reala (02.03, V3.2): manuala si din oferta, confirmarea cu referinta, creditul si avansul, data promisa, rezervarea ferma pe orizont,
/// revizia, inchiderea liniilor, anularea si cererea deschisa citita de alte module.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SalesOrderIntegrationTests(SalesDatabase database) : SalesTestBase(database), IClassFixture<SalesDatabase>
{
    private static readonly DateOnly Today = SalesDays.Today(TimeProvider.System);

    private static string Unique(string prefix) => prefix + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAsync<ErpException>(action)).Code;

    protected override void Configure(IServiceCollection services) => services.AddSingleton<IStockLedger, FakeStockLedger>();

    private async Task Ensure(int horizonDays = 14, bool reserve = true)
    {
        await InTransaction(services => services.GetRequiredService<ISalesSettingsStore>().EnsureAsync(Database.CompanyId, 1, Ct));
        await Query<int>("UPDATE sales.SalesSettings SET ReservationHorizonDays = @H, ReserveOnConfirm = @R, PromiseMode = 1 WHERE CompanyId = @C; SELECT @@ROWCOUNT;",
            new { H = horizonDays, R = reserve, C = Database.CompanyId });
    }

    private async Task<(int ListId, int[] Variants)> Catalog(params decimal[] prices)
    {
        var code = Unique("C");
        var itemId = await Query<int>("""
            DECLARE @Base int, @Set int;
            SELECT TOP (1) @Set = l.UomSetId, @Base = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
            INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
            VALUES (@Code, N'Articol ' + @Code, 1, @Set, @Base, (SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] > 0 ORDER BY Id), 1, 1);
            DECLARE @ItemId int = SCOPE_IDENTITY();
            INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@ItemId, @Base, 1);
            SELECT @ItemId;
            """, new { Code = code });
        var list = await Send(new SavePriceList(null, Unique("CV"), "Lista comenzilor", PriceListKind.Sales, "RON", false, null, 0m, null, null, false, Today,
            null, null, false, true, null));
        var variants = new int[prices.Length];
        for (var i = 0; i < prices.Length; i++)
        {
            variants[i] = await Query<int>("INSERT INTO core.ItemVariant (ItemId, Code, Name, CreatedBy) VALUES (@ItemId, @Code, @Code, 1); SELECT CAST(SCOPE_IDENTITY() AS int);",
                new { ItemId = itemId, Code = $"{code}-{i}" });
            await Send(new SavePriceListLine(null, list.Id, variants[i], null, 0m, prices[i], null, Today, null, false, null, null));
        }

        return (list.Id, variants);
    }

    private static SalesOrderLineInput Line(int variantId, decimal qty, params SalesOrderScheduleInput[] schedules) =>
        new(null, QuoteLineKind.Item, variantId, null, qty, null, null, 0m, null, null, null, schedules.Length == 0 ? null : schedules);

    private static SaveSalesOrder Order(int partnerId, int listId, int warehouseId, IReadOnlyList<SalesOrderLineInput> lines, string? reference = "PO-1",
        decimal? advancePct = null) =>
        new(Id: null, TransactionTypeId: null, DocDate: Today, PartnerId: partnerId, DeliveryPointId: null, SalesAgentId: null, SalesChannelId: null,
            CustomerOrderRef: reference, CustomerOrderDate: Today, CurrencyCode: "RON", PriceListId: listId, PaymentTermDays: 30, PaymentMethodId: null,
            ShippingMethodId: null, Incoterm: null, IncotermPlace: null, WarehouseId: warehouseId, RequestedDate: null, AllowPartialDelivery: null,
            ReservationPriority: 3, AdvancePct: advancePct, NoteToCustomer: null, NoteToWarehouse: "Rampa 2", InternalNote: null, Lines: lines, RowVersion: null);

    private Task<int> Reason(int kind, string code) =>
        Query<int>("SELECT Id FROM sales.ReasonCode WHERE Kind = @Kind AND CodeKey = @Code", new { Kind = kind, Code = code });

    private async Task<(long Id, SalesOrderConfirmation Confirmation)> Confirmed(SaveSalesOrder order)
    {
        var saved = await Send(order);
        return (saved.Id, await Send(new ConfirmSalesOrder(saved.Id, saved.RowVersion)));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V3-A8")]
    public async Task A_stock_shortfall_after_confirmation_puts_the_order_at_risk_without_changing_the_promise_and_proposes_a_split()
    {
        await Ensure(horizonDays: 14);
        var partner = await Database.CreatePartner("Risc Comandă SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(10m);
        FakeStockLedger.Projections[c.Variants[0]] = [.. Enumerable.Repeat(1000m, 60)];
        var (id, _) = await Confirmed(Order(partner, c.ListId, warehouse, [Line(c.Variants[0], 100m, new SalesOrderScheduleInput(Today.AddDays(5), 100m))]));
        var promised = (await Send(new GetSalesOrder(id))).Lines[0].Schedules[0].PromisedDate;
        Assert.Equal(Today.AddDays(5), promised);

        // Disponibilul scade (lot in carantina): proiectatul fara linie e −50 pana in ziua 10, cand intra marfa. Jobul zilnic recalculeaza riscul.
        FakeStockLedger.Projections[c.Variants[0]] = [.. Enumerable.Repeat(-50m, 10), .. Enumerable.Repeat(1000m, 50)];
        await Send(new ReserveHorizon(Today));
        var schedule = (await Send(new GetSalesOrder(id))).Lines[0].Schedules[0];
        Assert.Equal((promised, Today.AddDays(11)), (schedule.PromisedDate, schedule.PromiseRiskDate));
        var atRisk = await Send(new GetSalesOrders(Attention: SalesOrderAttention.AtRisk));
        Assert.True(atRisk.Single(r => r.Id == id).AtRisk);
        Assert.DoesNotContain(await Send(new GetSalesOrders(Attention: SalesOrderAttention.Late)), r => r.Id == id);

        // Analiza liniei (v3-06): 50 disponibile la data ceruta (partea proprie de 100 adaugata inapoi), restul de 50 acoperit pe ziua 11.
        var line = (await Send(new GetSalesOrder(id))).Lines[0];
        var analysis = await Send(new GetSalesOrderLinePromise(id, line.Id));
        var s0 = analysis.Schedules.Single();
        Assert.Equal((true, 50m, 50m, Today.AddDays(11)), (analysis.HasStockData, s0.AvailableQty, s0.ShortQty, s0.CoveredOn));
        Assert.Equal([new PromiseSplitPart(Today.AddDays(5), 50m), new PromiseSplitPart(Today.AddDays(11), 50m)], s0.Split);

        // Marfa revine: riscul dispare. O livrare cu data promisa trecuta face comanda intarziata.
        FakeStockLedger.Projections[c.Variants[0]] = [.. Enumerable.Repeat(1000m, 60)];
        await Send(new ReserveHorizon(Today));
        Assert.Null((await Send(new GetSalesOrder(id))).Lines[0].Schedules[0].PromiseRiskDate);
        Assert.DoesNotContain(await Send(new GetSalesOrders(Attention: SalesOrderAttention.AtRisk)), r => r.Id == id);
        await Query<int>("UPDATE sales.SalesOrderSchedule SET PromisedDate = DATEADD(DAY, -1, @Today) WHERE LineId = @L; SELECT 1;",
            new { Today = Today.ToDateTime(TimeOnly.MinValue), L = line.Id });
        Assert.True((await Send(new GetSalesOrders(Attention: SalesOrderAttention.Late))).Single(r => r.Id == id).IsLate);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V3-A7")]
    public async Task A_confirmed_order_is_numbered_promised_and_firmly_reserved_only_inside_the_horizon()
    {
        await Ensure(horizonDays: 14);
        var partner = await Database.CreatePartner("Cafe Comandă SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(10m, 20m);
        FakeStockLedger.Projections[c.Variants[0]] = [.. Enumerable.Repeat(1000m, 60)];
        var saved = await Send(Order(partner, c.ListId, warehouse,
            [Line(c.Variants[0], 30m, new(Today.AddDays(3), 10m), new(Today.AddDays(30), 20m)), Line(c.Variants[1], 5m)]));
        var draft = await Send(new GetSalesOrder(saved.Id));
        Assert.Null(draft.Header.Number);
        Assert.Equal((300m + 100m, SalesOrderStatus.Draft), (draft.Header.NetAmount, draft.Header.Status));
        Assert.Equal("CV-MAN", draft.Header.TransactionCode);

        var confirmed = await Send(new ConfirmSalesOrder(saved.Id, saved.RowVersion));
        Assert.Equal(SalesOrderStatus.Confirmed, confirmed.Status);
        Assert.StartsWith("CV", confirmed.Number);
        Assert.False(confirmed.CreditHold);

        var order = await Send(new GetSalesOrder(saved.Id));
        var first = order.Lines[0];
        // Livrarea din ziua 3 intra in orizontul de 14 zile si se rezerva ferm; cea din ziua 30 ramane cerere (flux in proiectat).
        Assert.Equal([true, false], first.Schedules.Select(s => s.IsInReservationHorizon));
        Assert.Equal([Today.AddDays(3), Today.AddDays(30)], first.Schedules.Select(s => s.PromisedDate));
        var reservation = FakeStockLedger.Reservations[(SalesDocumentTypes.Module, first.Id)];
        Assert.Equal((10m, ReservationKind.Firm, (byte?)3, Today.AddDays(3)), (reservation.QtyBase, reservation.Kind, reservation.Priority, reservation.RequiredDate));
        Assert.Equal(Today.AddDays(3 + 14 + 1).ToDateTime(TimeOnly.MinValue), reservation.ExpiresAt);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%ComandaVanzareConfirmata%' AND Payload LIKE '%' + @Number + '%'",
            new { confirmed.Number }));

        // Cererea deschisa (V3-A14): ambele livrari, prima rezervata; fluxul proiectat doar cea din afara orizontului.
        await InTransaction(async services =>
        {
            var demand = await services.GetRequiredService<ISalesOrderDemand>().GetOpenDemandAsync(Database.CompanyId, [c.Variants[0]], warehouse, Ct);
            Assert.Equal([(10m, true), (20m, false)], demand.Where(d => d.SalesOrderId == saved.Id).Select(d => (d.OpenQtyBase, d.IsReserved)));
            var flows = await services.GetServices<Erp.Inventory.Contracts.IProjectedFlowSource>().Single()
                .GetFlowsAsync(Database.CompanyId, warehouse, null, c.Variants[0], Today, Today.AddDays(60), Ct);
            Assert.Equal((Today.AddDays(30), 20m), (flows.Single().Date, flows.Single().Outgoing));
        });

        // Jobul de orizont: cu orizontul marit la 40 de zile, a doua livrare se rezerva si ea.
        await Query<int>("UPDATE sales.SalesSettings SET ReservationHorizonDays = 40 WHERE CompanyId = @C; SELECT 1;", new { C = Database.CompanyId });
        Assert.True(await Send(new ReserveHorizon(Today)) >= 1);
        Assert.Equal(30m, FakeStockLedger.Reservations[(SalesDocumentTypes.Module, first.Id)].QtyBase);
        Assert.All((await Send(new GetSalesOrder(saved.Id))).Lines[0].Schedules, s => Assert.True(s.IsInReservationHorizon));

        // Expunerea clientului contine restul comenzii confirmate (cu TVA).
        var exposure = await Query<decimal>("CREATE TABLE #x (U decimal(19,4), O decimal(19,4)); INSERT INTO #x EXEC sales.usp_Credit_OpenAmounts @C, @P; SELECT O FROM #x;",
            new { C = Database.CompanyId, P = partner });
        Assert.Equal(order.Header.TotalAmountRon, exposure);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V3-A15")]
    public async Task The_customer_reference_is_required_when_asked_and_a_duplicate_is_compared_exactly()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Cafe Referință SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(5m);
        await Query<int>("UPDATE sales.SalesSettings SET RequiresCustomerOrderRef = 1, DuplicateCustomerRefAction = 2 WHERE CompanyId = @C; SELECT 1;",
            new { C = Database.CompanyId });
        try
        {
            var noRef = await Send(Order(partner, c.ListId, warehouse, [Line(c.Variants[0], 1m)], reference: null));
            Assert.Equal("SALES_CUSTOMER_REF_REQUIRED", await Error(() => Send(new ConfirmSalesOrder(noRef.Id, noRef.RowVersion))));

            await Confirmed(Order(partner, c.ListId, warehouse, [Line(c.Variants[0], 1m)], reference: "po-77"));
            var same = await Send(Order(partner, c.ListId, warehouse, [Line(c.Variants[0], 1m)], reference: "po-77"));
            Assert.Equal("SALES_CUSTOMER_REF_DUPLICATE", await Error(() => Send(new ConfirmSalesOrder(same.Id, same.RowVersion))));

            // Alte majuscule: alta referinta (V3-A15).
            var upper = await Confirmed(Order(partner, c.ListId, warehouse, [Line(c.Variants[0], 1m)], reference: "PO-77"));
            Assert.Equal(SalesOrderStatus.Confirmed, upper.Confirmation.Status);

            // Cu actiunea 1, dublura doar avertizeaza.
            await Query<int>("UPDATE sales.SalesSettings SET DuplicateCustomerRefAction = 1 WHERE CompanyId = @C; SELECT 1;", new { C = Database.CompanyId });
            var warned = await Send(new ConfirmSalesOrder(same.Id, (await Send(new GetSalesOrder(same.Id))).Header.RowVersion));
            Assert.Contains(warned.Warnings, w => w.Contains("po-77", StringComparison.Ordinal));
        }
        finally
        {
            await Query<int>("UPDATE sales.SalesSettings SET RequiresCustomerOrderRef = 0, DuplicateCustomerRefAction = 2 WHERE CompanyId = @C; SELECT 1;",
                new { C = Database.CompanyId });
        }
    }

    [Fact]
    [Trait("Criteriu", "02.03-V3-A6")]
    public async Task An_overdue_customer_puts_the_order_on_credit_hold_and_a_payment_recheck_lifts_it()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Cafe Restanță SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(100m);
        FakePartnerBalances.Set(Database.CompanyId, partner, 5000m, 5000m, 45);

        var (id, confirmation) = await Confirmed(Order(partner, c.ListId, warehouse, [Line(c.Variants[0], 2m)], advancePct: 30m));
        Assert.Equal((SalesOrderStatus.Confirmed, true, true), (confirmation.Status, confirmation.CreditHold, confirmation.AdvanceHold));
        var held = await Send(new GetSalesOrder(id));
        Assert.Equal(CreditHoldReason.Overdue, held.Header.CreditHoldReason);
        Assert.Equal(Math.Round(held.Header.TotalAmount * 0.3m, 2), held.Header.AdvanceAmount);
        Assert.Contains(id, (await Send(new GetSalesOrders(OnlyHolds: true, PartnerId: partner))).Select(r => r.Id));

        // Cererea deschisa pentru dispozitii (V4) nu include comenzile oprite decat la cerere.
        await InTransaction(async services =>
        {
            var queries = services.GetRequiredService<ISalesOrderQueries>();
            Assert.DoesNotContain(await queries.GetOpenLinesAsync(Database.CompanyId, warehouse, Today.AddDays(30), partner, false, Ct), l => l.SalesOrderId == id);
            Assert.Contains(await queries.GetOpenLinesAsync(Database.CompanyId, warehouse, Today.AddDays(30), partner, true, Ct), l => l.SalesOrderId == id);
            Assert.Equal("Rampa 2", (await queries.GetAsync(Database.CompanyId, id, Ct))!.NoteToWarehouse);
            Assert.Null(await queries.GetAsync(Database.OtherCompanyId, id, Ct));
        });

        FakePartnerBalances.Set(Database.CompanyId, partner, 0m);
        Assert.Equal(1, await Send(new RecheckCreditHolds(partner)));
        Assert.False((await Send(new GetSalesOrder(id))).Header.CreditHold);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V3-A2")]
    public async Task An_order_from_a_sent_quote_keeps_the_quote_prices_and_accepts_the_quote_at_confirmation()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Cafe Ofertă Comandă SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(10m, 12m);
        var quote = await Send(new SaveQuote(null, null, QuoteKind.Standard, Today, partner, null, null, null, null, null, "RFQ", Today, RfqSource.Email, "RON",
            c.ListId, 30, null, null, null, null, warehouse, null, null, false, null, null, null,
            [new QuoteLineInput(null, QuoteLineKind.Item, c.Variants[0], null, 10m, null, null, true, false, null, 10m, null, null),
             new QuoteLineInput(null, QuoteLineKind.Item, c.Variants[1], null, 4m, null, null, true, true, null, 0m, null, null)], null));
        var submitted = await Send(new SubmitQuote(quote.Id, quote.RowVersion));
        await Send(new SendQuote(quote.Id, SendChannel.Manual, null, submitted.RowVersion));

        // Pretul de lista creste dupa ofertă: comanda pastreaza pretul ofertei (V2 regula 8).
        await Query<int>("UPDATE sales.PriceListLine SET ValidFrom = DATEADD(day, -10, ValidFrom) WHERE PriceListId = @L; SELECT 1;", new { L = c.ListId });
        await Send(new SavePriceListLine(null, c.ListId, c.Variants[0], null, 0m, 15m, null, Today, null, false, null, null));

        var saved = await Send(new CreateSalesOrderFromQuote(quote.Id, null, "PO-Q1", Today, null));
        var draft = await Send(new GetSalesOrder(saved.Id));
        Assert.Equal(("CV-OV", quote.Id), (draft.Header.TransactionCode, draft.Header.SourceQuoteId));
        var line = Assert.Single(draft.Lines); // linia optionala nu intra
        Assert.Equal((9m, 90m), (line.UnitPrice, line.NetAmount));
        Assert.NotNull(line.QuoteLineId);

        var confirmed = await Send(new ConfirmSalesOrder(saved.Id, saved.RowVersion));
        Assert.Equal(SalesOrderStatus.Confirmed, confirmed.Status);
        var accepted = await Send(new GetQuote(quote.Id));
        Assert.Equal(QuoteStatus.Accepted, accepted.Header.Status);
        Assert.Equal([true, false], accepted.Lines.Select(l => l.IsAccepted == true));
        Assert.Equal(quote.Id, (await Send(new GetSalesOrder(saved.Id))).Header.ApprovalSourceQuoteId);
        Assert.Equal(1, await Query<int>("""
            SELECT COUNT(*) FROM core.DocumentLink WHERE DestModule = N'sales' AND DestDocumentType = N'Sales.Order' AND DestDocumentId = @Id AND [State] = 2
            """, new { Id = saved.Id }));

        // Oferta acceptata cu comanda confirmata nu se mai transforma inca o data peste cantitate; ciorna ofertei nu se transforma deloc.
        var other = await Send(new SaveQuote(null, null, QuoteKind.Standard, Today, partner, null, null, null, null, null, "RFQ2", Today, RfqSource.Email, "RON",
            c.ListId, 30, null, null, null, null, warehouse, null, null, false, null, null, null,
            [new QuoteLineInput(null, QuoteLineKind.Item, c.Variants[0], null, 1m, null, null, true, false, null, 0m, null, null)], null));
        Assert.Equal("SALES_QUOTE_STATE_FOR_ORDER", await Error(() => Send(new CreateSalesOrderFromQuote(other.Id, null, null, null, null))));
    }

    [Fact]
    [Trait("Criteriu", "02.01-A10")]
    [Trait("Regula", "NET-14")]
    public async Task The_advance_of_a_revised_order_follows_the_rounding_mode_of_the_company_like_the_one_set_at_confirmation()
    {
        // Avansul de 50% dintr-un total cu numar impar de bani cade la jumatatea unui ban: la confirmare il calculeaza aplicatia (OrderConfirmer),
        // la revizie procedura sales.usp_SalesOrder_Revise (core.fn_RoundAmount); amandoua cu modul firmei (R112).
        await Ensure();
        var partner = await Database.CreatePartner("Cafe Avans Par SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(1m);
        await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.ToEven);
        try
        {
            var (id, _) = await Confirmed(Order(partner, c.ListId, warehouse, [Line(c.Variants[0], 1m)], advancePct: 50m));
            var before = await Send(new GetSalesOrder(id));
            var half = before.Header.TotalAmount / 2m;
            Assert.NotEqual(Math.Round(half, 2, MidpointRounding.AwayFromZero), Math.Round(half, 2, MidpointRounding.ToEven));
            Assert.Equal(PrecisionRounding.Amount(half, Erp.Testing.Sql.TestPrecision.ToEven), before.Header.AdvanceAmount);

            var change = Order(partner, c.ListId, warehouse, [Line(c.Variants[0], 5m) with { LineNo = 1 }], advancePct: 50m) with { RowVersion = before.Header.RowVersion };
            await Send(new ReviseSalesOrder(id, "Clientul mareste cantitatea", change));
            var after = await Send(new GetSalesOrder(id));
            half = after.Header.TotalAmount / 2m;
            Assert.NotEqual(before.Header.TotalAmount, after.Header.TotalAmount);
            Assert.NotEqual(Math.Round(half, 2, MidpointRounding.AwayFromZero), Math.Round(half, 2, MidpointRounding.ToEven));
            Assert.Equal(PrecisionRounding.Amount(half, Erp.Testing.Sql.TestPrecision.ToEven), after.Header.AdvanceAmount);
        }
        finally
        {
            // Celelalte teste ale clasei lucreaza pe politica implicita.
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.AwayFromZero);
        }
    }

    [Fact]
    [Trait("Criteriu", "02.03-V3-A12")]
    public async Task A_revision_keeps_prices_snapshots_the_old_version_and_locks_the_key_fields()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Cafe Revizie SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(10m, 20m);
        var (id, _) = await Confirmed(Order(partner, c.ListId, warehouse, [Line(c.Variants[0], 5m), Line(c.Variants[1], 1m)]));
        var before = await Send(new GetSalesOrder(id));

        // Pretul de lista se schimba; linia pastrata isi tine pretul, cantitatea creste, a doua linie iese.
        await Query<int>("UPDATE sales.PriceListLine SET Price = 50 WHERE PriceListId = @L; SELECT 1;", new { L = c.ListId });
        var change = Order(partner, c.ListId, warehouse, [Line(c.Variants[0], 8m) with { LineNo = 1 }]) with { RowVersion = before.Header.RowVersion };
        await Assert.ThrowsAsync<ErpValidationException>(() => Send(new ReviseSalesOrder(id, " ", change)));
        // R242: fara versiunea citita, revizia ar trece peste schimbarea altcuiva; cu una veche e conflict.
        var unversioned = await Assert.ThrowsAsync<ErpValidationException>(() => Send(new ReviseSalesOrder(id, "Fără versiune", change with { RowVersion = null })));
        Assert.Equal(["order.rowVersion"], unversioned.Errors.Keys);
        Assert.Equal("SALES_CONCURRENCY_CONFLICT", await Error(() => Send(new ReviseSalesOrder(id, "Versiune veche", change with { RowVersion = new byte[8] }))));

        Assert.Equal("SALES_ORDER_KEY_LOCKED", await Error(() => Send(new ReviseSalesOrder(id, "Client", change with { WarehouseId = FakeWarehouseLookup.Add(Database.CompanyId) }))));

        var revised = await Send(new ReviseSalesOrder(id, "Clientul mărește cantitatea", change));
        Assert.Equal((SalesOrderStatus.Confirmed, (short)1), (revised.Status, revised.Revision));
        var after = await Send(new GetSalesOrder(id));
        var line = Assert.Single(after.Lines);
        Assert.Equal((before.Lines[0].Id, 10m, 80m), (line.Id, line.UnitPrice, line.NetAmount));
        Assert.False(FakeStockLedger.Reservations.ContainsKey((SalesDocumentTypes.Module, before.Lines[1].Id)));
        var revision = Assert.Single(await Send(new GetSalesOrderRevisions(id)));
        Assert.Equal("Clientul mărește cantitatea", revision.Reason);
        Assert.Contains("\"Lines\"", await Send(new GetSalesOrderRevisionSnapshot(id, 1)), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V3-A11")]
    public async Task Closing_the_rest_of_every_line_closes_the_order_and_cancelling_releases_the_reservations()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Cafe Închidere SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(10m, 20m);
        var (id, confirmation) = await Confirmed(Order(partner, c.ListId, warehouse, [Line(c.Variants[0], 5m), Line(c.Variants[1], 2m)]));
        var order = await Send(new GetSalesOrder(id));
        Assert.True(FakeStockLedger.Reservations.ContainsKey((SalesDocumentTypes.Module, order.Lines[0].Id)));

        Assert.Equal("SALES_REASON_REQUIRED", await Error(() => Send(new CloseSalesOrderLines(id, [order.Lines[0].Id], 0, confirmation.RowVersion))));
        var closeReason = await Reason(2, "STOCLIPSA");
        var partly = await Send(new CloseSalesOrderLines(id, [order.Lines[0].Id], closeReason, confirmation.RowVersion));
        Assert.Equal(SalesOrderStatus.Confirmed, partly.Status);
        Assert.False(FakeStockLedger.Reservations.ContainsKey((SalesDocumentTypes.Module, order.Lines[0].Id)));

        var reopened = await Send(new ReopenSalesOrderLine(id, order.Lines[0].Id, partly.RowVersion));
        Assert.True(FakeStockLedger.Reservations.ContainsKey((SalesDocumentTypes.Module, order.Lines[0].Id)));
        var closed = await Send(new CloseSalesOrderLines(id, null, closeReason, reopened.RowVersion));
        Assert.Equal(SalesOrderStatus.Closed, closed.Status);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%ComandaVanzareInchisa%' AND Payload LIKE '%' + @N + '%'",
            new { N = closed.Number }));

        // Anularea: comanda confirmata fara documente in aval; rezervarile se elibereaza.
        var (second, secondState) = await Confirmed(Order(partner, c.ListId, warehouse, [Line(c.Variants[0], 1m)], reference: "PO-2"));
        var secondLine = (await Send(new GetSalesOrder(second))).Lines[0].Id;
        Assert.Equal("SALES_REASON_REQUIRED", await Error(() => Send(new CancelSalesOrder(second, closeReason, null, secondState.RowVersion))));
        var cancelled = await Send(new CancelSalesOrder(second, await Reason(7, "RENUNTARE"), null, secondState.RowVersion));
        Assert.Equal(SalesOrderStatus.Cancelled, cancelled.Status);
        Assert.False(FakeStockLedger.Reservations.ContainsKey((SalesDocumentTypes.Module, secondLine)));

        // Ciorna fara numar se sterge.
        var draft = await Send(Order(partner, c.ListId, warehouse, [Line(c.Variants[0], 1m)]));
        Assert.True(await Send(new DeleteSalesOrder(draft.Id, draft.RowVersion)));
        Assert.Equal("SALES_NOT_FOUND", await Error(() => Send(new GetSalesOrder(draft.Id))));
    }
}
