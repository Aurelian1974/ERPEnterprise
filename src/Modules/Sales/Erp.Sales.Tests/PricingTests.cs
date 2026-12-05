using Erp.Core.Contracts;
using Erp.Sales.Application.Pricing;
using Erp.Sales.Application.Settings;
using Erp.Sales.Contracts;

namespace Erp.Sales.Tests;

/// <summary>Rotunjirea si motorul de pret, fara baza (02.03, V2.1): lantul de liste, regula listei copil, TVA, UM si curs.</summary>
public sealed class PricingTests
{
    [Theory]
    [Trait("Criteriu", "02.03-V2-A17")]
    [InlineData(2.31, 0.01, null, RoundingDirection.Nearest, 2.31)]
    [InlineData(2.31, 0.05, null, RoundingDirection.Nearest, 2.30)]
    [InlineData(1.854, 0.05, null, RoundingDirection.Nearest, 1.85)]
    [InlineData(3.1415, 0.05, null, RoundingDirection.Nearest, 3.15)]
    [InlineData(3.3166, 0.05, null, RoundingDirection.Nearest, 3.30)]
    [InlineData(2.31, 0.10, null, RoundingDirection.Nearest, 2.30)]
    [InlineData(2.31, 1, null, RoundingDirection.Nearest, 2.00)]
    [InlineData(2.31, 1, 0.99, RoundingDirection.Up, 2.99)]
    [InlineData(2.31, 1, 0.90, RoundingDirection.Up, 2.90)]
    [InlineData(2.31, 0.5, 0.49, RoundingDirection.Up, 2.49)]
    [InlineData(2.51, 0.5, 0.49, RoundingDirection.Up, 2.99)]
    [InlineData(2.49, 0.5, 0.49, RoundingDirection.Up, 2.49)]
    [InlineData(2.31, 0.5, 0.49, RoundingDirection.Down, 1.99)]
    [InlineData(2.31, 0.05, null, RoundingDirection.Up, 2.35)]
    public void Rounding_rules_follow_the_specification_examples(double price, double step, double? ending, RoundingDirection direction, double expected) =>
        Assert.Equal((decimal)expected, PriceRounding.Apply((decimal)price, (decimal)step, (decimal?)ending, direction));

    [Fact]
    [Trait("Criteriu", "02.03-V2-A1")]
    public async Task A_child_list_without_its_own_line_takes_the_parent_price_adjusted_and_rounded_with_its_rule()
    {
        // HORECA = BAZA + 3 %, R005: 1,80 × 1,03 = 1,854 → 1,85; adancimea 1, ajustarea 3 %.
        var store = new FakePriceStore(Line(1.80m, depth: 1), Horeca, Baza);
        var result = await Engine(store).PriceAsync(Request("RON", Item(qty: 10m)), CancellationToken.None);

        var line = Assert.Single(result.Lines);
        Assert.Equal(1.85m, line.ListPrice);
        Assert.Equal((1, 3m, PriceTargetKind.Variant, false), (line.Source!.Depth, line.Source.CumulativeAdjustPct, line.Source.Level, line.Source.IsConverted));
        Assert.Equal(18.50m, line.NetAmount);
        Assert.Empty(result.Exceptions);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V2-A3")]
    public async Task The_line_price_is_the_base_price_times_the_unit_factor_and_a_retail_list_drops_vat_on_a_net_document()
    {
        // 1,85 pe bucata × 12 = 22,20 pe bax.
        var box = await Engine(new FakePriceStore(Line(1.85m, depth: 0, factor: 12m), Horeca, Baza))
            .PriceAsync(Request("RON", Item(qty: 50m, uomId: 7)), CancellationToken.None);
        Assert.Equal(22.20m, box.Lines[0].ListPrice);
        Assert.Equal(1110.00m, box.NetAmount);

        // Lista cu amanuntul are TVA inclus: 2,49 / 1,11 = 2,2432… → 2,24 fara TVA.
        var retail = new PriceChainLevel(0, 30, "RETAIL-CJ", "RON", true, 0m, null, 0.5m, 0.49m, 2);
        var net = await Engine(new FakePriceStore(Line(2.49m, depth: 0, vat: 11m), retail)).PriceAsync(Request("RON", Item(qty: 1m)), CancellationToken.None);
        Assert.Equal(2.24m, net.Lines[0].ListPrice);
    }

    [Fact]
    public async Task A_document_in_another_currency_converts_at_the_rate_of_the_price_date_and_marks_the_line()
    {
        var result = await Engine(new FakePriceStore(Line(1.80m, depth: 0), Baza), eur: 5.0m).PriceAsync(Request("EUR", Item(qty: 1m)), CancellationToken.None);
        Assert.Equal(0.36m, result.Lines[0].ListPrice);
        Assert.True(result.Lines[0].Source!.IsConverted);
        Assert.Equal(0.2m, result.Lines[0].Source!.ExchangeRate);
    }

    [Fact]
    public async Task A_line_without_a_list_price_is_a_missing_price_exception_unless_the_price_is_written()
    {
        var store = new FakePriceStore(new ResolvedPriceLine(1, 10, 1m, 5m, 21m, null, null, null, null, null), Baza);
        var missing = await Engine(store).PriceAsync(Request("RON", Item(qty: 5m)), CancellationToken.None);
        Assert.Null(missing.Lines[0].ListPrice);
        Assert.Equal(PriceExceptionKind.MissingPrice, Assert.Single(missing.Exceptions).Kind);

        var written = await Engine(store).PriceAsync(Request("RON", Item(qty: 5m) with { OverrideUnitPrice = 2.10m }), CancellationToken.None);
        Assert.Empty(written.Exceptions);
        Assert.Equal((2.10m, 10.50m, true), (written.Lines[0].UnitPrice, written.NetAmount, written.Lines[0].IsPriceOverridden));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V2-A16")]
    public async Task A_document_of_200_lines_is_priced_with_one_call_for_prices_one_for_rules_and_one_for_costs()
    {
        var store = new CountingStore();
        var engine = new PriceEngine(store, new FakeSettings(), new FakePrecision(), new FakeRates(5m), store, store);
        var lines = Enumerable.Range(1, 200).Select(i => new PriceRequestLine(i, 500 + i, null, 10m, 7, null, null, null, [])).ToList();
        var result = await engine.PriceAsync(new PriceRequest(1, 2, null, SalesDocumentType.SalesOrder, 0, 20, new DateOnly(2026, 11, 27), "RON", null, null, 1, null, [], lines),
            CancellationToken.None);

        Assert.Equal(200, result.Lines.Count);
        Assert.Equal(200 * 18.00m, result.NetAmount);
        Assert.Equal((1, 1, 1), (store.PriceCalls, store.RuleCalls, store.CostCalls));
    }

    /// <summary>Numara apelurile la baza ale motorului: preturile, regulile cu politica si costurile.</summary>
    private sealed class CountingStore : IPriceStore, IDiscountStore, IStockValuationQuery
    {
        public int PriceCalls { get; private set; }

        public int RuleCalls { get; private set; }

        public int CostCalls { get; private set; }

        public Task<PriceResolution> ResolveAsync(int companyId, int priceListId, IReadOnlyList<PriceLookup> lines, CancellationToken ct)
        {
            PriceCalls++;
            return Task.FromResult(new PriceResolution([.. lines.Select(l => new ResolvedPriceLine(l.LineKey, 10, 1m, l.Qty, 11m, 100 + l.LineKey, 0,
                (byte)PriceTargetKind.Variant, 1.80m, null))], [Baza with { Depth = 0 }]));
        }

        public Task<int?> ResolvePriceListAsync(int companyId, int partnerId, string currencyCode, CancellationToken ct) => Task.FromResult<int?>(20);

        public Task<DiscountCandidates> CandidatesAsync(PriceRequest request, CancellationToken ct)
        {
            RuleCalls++;
            return Task.FromResult(new DiscountCandidates([], PricingPolicy.Default));
        }

        public Task<IReadOnlyList<StockUnitCostDto>> GetUnitCostsAsync(int companyId, IReadOnlyCollection<(int WarehouseId, int ItemVariantId)> keys, DateOnly onDate,
            CancellationToken ct)
        {
            CostCalls++;
            return Task.FromResult<IReadOnlyList<StockUnitCostDto>>([.. keys.Select(k => new StockUnitCostDto(k.WarehouseId, k.ItemVariantId, 1.20m))]);
        }

        public Task<IReadOnlyList<DiscountRuleListItem>> ListAsync(int companyId, string? search, DateOnly today, CancellationToken ct) => throw new NotSupportedException();

        public Task<DiscountRuleDto?> GetAsync(int companyId, int id, DateOnly today, CancellationToken ct) => throw new NotSupportedException();

        public Task<DiscountRuleSaved> SaveAsync(int companyId, SaveDiscountRule rule, int userId, CancellationToken ct) => throw new NotSupportedException();

        public Task<DiscountRuleSaved> SetStatusAsync(int companyId, int id, DiscountRuleStatus status, byte[] rowVersion, int userId, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<DiscountRoleDto>> RolesAsync(CancellationToken ct) => throw new NotSupportedException();

        public Task<PriceSettingsDto> GetSettingsAsync(int companyId, CancellationToken ct) => throw new NotSupportedException();

        public Task<Application.SalesSaved> SaveSettingsAsync(int companyId, SavePriceSettings settings, int userId, CancellationToken ct) => throw new NotSupportedException();
    }

    private static readonly PriceChainLevel Horeca = new(0, 20, "HORECA", "RON", false, 3m, null, 0.05m, null, 1);

    private static readonly PriceChainLevel Baza = new(1, 10, "BAZA", "RON", false, 0m, null, null, null, null);

    private static ResolvedPriceLine Line(decimal price, byte depth, decimal factor = 1m, decimal vat = 11m) =>
        new(1, 10, factor, factor, vat, 100, depth, (byte)PriceTargetKind.Variant, price, null);

    private static PriceRequestLine Item(decimal qty, int? uomId = null) => new(1, 500, uomId, qty, null, null, null, null, []);

    private static PriceRequest Request(string currency, PriceRequestLine line) =>
        new(1, 2, null, SalesDocumentType.SalesOrder, 0, 20, new DateOnly(2026, 11, 27), currency, null, null, 1, null, [], [line]);

    private static PriceEngine Engine(IPriceStore store, decimal eur = 5m) => new(store, new FakeSettings(), new FakePrecision(), new FakeRates(eur));

    private sealed class FakePriceStore(ResolvedPriceLine line, params PriceChainLevel[] chain) : IPriceStore
    {
        public Task<PriceResolution> ResolveAsync(int companyId, int priceListId, IReadOnlyList<PriceLookup> lines, CancellationToken ct) =>
            Task.FromResult(new PriceResolution([line], [.. chain.Select((c, i) => c with { Depth = (byte)i })]));

        public Task<int?> ResolvePriceListAsync(int companyId, int partnerId, string currencyCode, CancellationToken ct) => Task.FromResult<int?>(20);
    }

    private sealed class FakeSettings : ISalesSettingsStore
    {
        public Task<SalesSettingsDto> GetAsync(int companyId, CancellationToken ct) => Task.FromResult(new SalesSettingsDto(true, true, 0m, 0m, true, 14,
            CreditCheckMode.Block, CreditCheckPoint.OrderConfirm, true, 30, 48, 30, false, InvoiceGrouping.PerDeliveryNote, 5, 60, null, null, 5, 1, 381, []));

        public Task EnsureAsync(int companyId, int userId, CancellationToken ct) => Task.CompletedTask;

        public Task<Application.SalesSaved> SaveAsync(int companyId, SaveSalesSettings settings, int userId, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class FakePrecision : IPrecisionService
    {
        public Task<PrecisionInfo> ResolveAsync(int companyId, int? itemId, int? priceListId, CancellationToken ct) =>
            Task.FromResult(new PrecisionInfo(2, 3, 2, MidpointRounding.AwayFromZero));

        public decimal RoundPrice(decimal value, PrecisionInfo precision) => Math.Round(value, precision.PriceDecimals, precision.Rounding);

        public decimal RoundQuantity(decimal value, PrecisionInfo precision) => Math.Round(value, precision.QuantityDecimals, precision.Rounding);

        public decimal RoundAmount(decimal value, PrecisionInfo precision) => Math.Round(value, precision.AmountDecimals, precision.Rounding);
    }

    private sealed class FakeRates(decimal eur) : IExchangeRateProvider
    {
        public Task<ExchangeRateDto> GetRateAsync(string currency, DateOnly date, CancellationToken ct) =>
            Task.FromResult(new ExchangeRateDto(currency, date, eur, 1, "BNR"));

        public Task<ExchangeRateDto> GetClosingRateAsync(string currency, DateOnly date, CancellationToken ct) => GetRateAsync(currency, date, ct);
    }
}
