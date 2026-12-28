using Erp.Core.Contracts;
using Erp.Finance.Application.Bank;
using Erp.Finance.Application.Fx;
using Erp.Finance.Domain.Settlement;

namespace Erp.Finance.Tests;

/// <summary>
/// Raportul de expunere valutara rotunjeste marimea si pune semnul dupa (PrecisionRounding.Magnitude, R112), ca reevaluarea din SQL
/// (core.fn_RoundMagnitude): pe un mod cu directie, o datorie are aceeasi valoare in lei ca o creanta de aceeasi marime, cu semnul schimbat.
/// </summary>
public sealed class FxExposureRoundingTests
{
    private static readonly DateOnly AsOf = new(2026, 12, 15);

    [Theory]
    [Trait("Regula", "NET-14")]
    [Trait("Criteriu", "02.01-A10")]
    [InlineData(MidpointRounding.ToNegativeInfinity, "-50.22", "50.22", "-0.50")]
    [InlineData(MidpointRounding.ToPositiveInfinity, "-50.23", "50.23", "-0.51")]
    [InlineData(MidpointRounding.AwayFromZero, "-50.23", "50.23", "-0.50")]
    public async Task A_liability_is_valued_as_the_rounded_magnitude_with_the_sign_put_after(MidpointRounding mode, string liability, string receivable,
        string impact)
    {
        // 10,25 EUR la 4,90 = 50,225 lei: rotunjirea cu semn ar da -50,23 pe modul 3 si -50,22 pe modul 4, adica altceva decat creanta in oglinda.
        var precision = TestPrecision.Default with { Rounding = mode };
        var ct = TestContext.Current.CancellationToken;

        var payable = await Exposure(precision, new FxExposureRow(4, "EUR", "Furnizor", null, null, -10.25m, -50.00m), ct);
        var mirror = await Exposure(precision, new FxExposureRow(2, "EUR", "Client", null, null, 10.25m, 50.00m), ct);

        var currency = Assert.Single(payable.Currencies);
        Assert.Equal(liability, Assert.Single(currency.Items).ValueRon);
        Assert.Equal(liability, currency.NetRon);
        Assert.Equal(liability, payable.TotalRon);
        Assert.Equal(impact, currency.ImpactOnePercentRon);
        Assert.Equal(impact, payable.TotalImpactRon);

        var mirrored = Assert.Single(mirror.Currencies);
        Assert.Equal(receivable, Assert.Single(mirrored.Items).ValueRon);
        Assert.Equal(receivable, mirrored.NetRon);
        Assert.Equal(impact.TrimStart('-'), mirrored.ImpactOnePercentRon);
    }

    private static Task<FxExposureDto> Exposure(PrecisionInfo precision, FxExposureRow row, CancellationToken ct) =>
        new GetFxExposureHandler(new Store(row), new Rates(4.90m), new Settings(), new FixedPrecisionService(precision), new FakeContext(), TimeProvider.System)
            .Handle(new GetFxExposure(AsOf, false), ct);

    private sealed class Store(FxExposureRow row) : IFxReportStore
    {
        public Task<IReadOnlyList<FxDifferenceRow>> DifferencesAsync(FxDifferenceFilter filter, bool all, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlyList<FxAccountTotalRow>> DifferenceTotalsAsync(FxDifferenceFilter filter, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlyList<FxExposureRow>> ExposureAsync(int companyId, DateOnly asOf, bool includeAdvances, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<FxExposureRow>>([row]);
    }

    private sealed class Rates(decimal eur) : IExchangeRateProvider
    {
        public Task<ExchangeRateDto> GetRateAsync(string currency, DateOnly date, CancellationToken ct) =>
            Task.FromResult(new ExchangeRateDto(currency, date, eur, 1, "BNR"));

        public Task<ExchangeRateDto> GetClosingRateAsync(string currency, DateOnly date, CancellationToken ct) => GetRateAsync(currency, date, ct);
    }

    /// <summary>Setarile nu se citesc: cererea spune explicit daca intra avansurile.</summary>
    private sealed class Settings : IFinanceSettings
    {
        public Task<bool> RequireApprovalAsync(int companyId, CancellationToken ct) => throw new NotSupportedException();

        public Task<int> AutoValidateLevelAsync(int companyId, CancellationToken ct) => throw new NotSupportedException();

        public Task<decimal> CardFeeTolerancePercentAsync(int companyId, CancellationToken ct) => throw new NotSupportedException();

        public Task<int> CardSettlementDaysAsync(int companyId, CancellationToken ct) => throw new NotSupportedException();

        public Task<int> RequireSpvInvoiceAsync(int companyId, CancellationToken ct) => throw new NotSupportedException();

        public Task<decimal> WriteOffMaxAmountRonAsync(int companyId, CancellationToken ct) => throw new NotSupportedException();

        public Task<bool> RevalueAdvancesAsync(int companyId, CancellationToken ct) => throw new NotSupportedException();

        public Task<int> AdvanceSettlementWorkingDaysAsync(int companyId, CancellationToken ct) => throw new NotSupportedException();

        public Task<bool> SeparateExpenseReportDutiesAsync(int companyId, CancellationToken ct) => throw new NotSupportedException();

        public Task<bool> RealizeOnTreasuryOutflowAsync(int companyId, CancellationToken ct) => throw new NotSupportedException();

        public Task<CrossRateRule> FxCrossCurrencyRuleAsync(int companyId, CancellationToken ct) => throw new NotSupportedException();

        public Task<decimal> FxCrossCurrencyMarkupPercentAsync(int companyId, CancellationToken ct) => throw new NotSupportedException();

        public Task<bool> BlockAllocationsInRevaluedMonthAsync(int companyId, CancellationToken ct) => throw new NotSupportedException();

        public Task SaveAsync(int companyId, string code, string value, int userId, CancellationToken ct) => throw new NotSupportedException();
    }
}
