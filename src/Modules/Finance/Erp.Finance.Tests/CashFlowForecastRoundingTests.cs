using Erp.Core.Contracts;
using Erp.Finance.Application.Planning;
using Erp.Finance.Domain.Planning;

namespace Erp.Finance.Tests;

/// <summary>
/// Prognoza de cash-flow rotunjeste marimea si pune semnul dupa (PrecisionRounding.Magnitude, R112): pe un mod cu directie, o plata are aceeasi
/// valoare in lei ca o incasare de aceeasi marime, cu semnul schimbat.
/// </summary>
public sealed class CashFlowForecastRoundingTests
{
    private static readonly DateOnly Start = new(2026, 12, 14);

    [Theory]
    [Trait("Regula", "NET-14")]
    [Trait("Criteriu", "02.01-A10")]
    [InlineData(MidpointRounding.ToNegativeInfinity, -6.12, -0.12)]
    [InlineData(MidpointRounding.ToPositiveInfinity, -6.13, -0.13)]
    [InlineData(MidpointRounding.AwayFromZero, -6.13, -0.13)]
    public async Task Outflows_are_valued_as_the_rounded_magnitude_with_the_sign_put_after(MidpointRounding mode, double proposalRon, double planned)
    {
        // Propunere de plata de 1,25 EUR la 4,90 = -6,125 lei; plata planificata de 0,25 lei cu probabilitatea 50% = -0,125 lei. Rotunjirea cu semn
        // ar da -6,13 si -0,13 pe modul 3 (in jos) si -6,12 si -0,12 pe modul 4.
        var precision = TestPrecision.Default with { Rounding = mode };
        var inputs = new CashFlowInputs([], [], [new ForecastProposalRow(1, "PP-1", Start.AddDays(2), 7, 3, "EUR", 1.25m)], [],
            [new ForecastPlanRow(1, 20, 2, "Chirie", "RON", 0.25m, null, Start.AddDays(3), Recurrence.Once, null, null, 50)], [], []);
        var forecaster = new CashFlowForecaster(new Store(inputs), new Rates(4.90m), new FixedPrecisionService(precision));

        var result = await forecaster.ComputeAsync(1, Start, Start.AddDays(30), null, null, false, 0, TestContext.Current.CancellationToken);

        var proposal = Assert.Single(result.Entries, e => e.Source == CashFlowSource.Proposal);
        Assert.Equal((-1.25m, (decimal)proposalRon), (proposal.Amount, proposal.AmountRon));
        var plan = Assert.Single(result.Entries, e => e.Source == CashFlowSource.PlanItem);
        Assert.Equal(((decimal)planned, (decimal)planned), (plan.Amount, plan.AmountRon));
    }

    private sealed class Rates(decimal eur) : IExchangeRateProvider
    {
        public Task<ExchangeRateDto> GetRateAsync(string currency, DateOnly date, CancellationToken ct) =>
            Task.FromResult(new ExchangeRateDto(currency, date, eur, 1, "BNR"));

        public Task<ExchangeRateDto> GetClosingRateAsync(string currency, DateOnly date, CancellationToken ct) => GetRateAsync(currency, date, ct);
    }

    /// <summary>Numai intrarile, categoriile si setarile prognozei; restul nu se citeste la calcul.</summary>
    private sealed class Store(CashFlowInputs inputs) : ICashFlowStore
    {
        public Task<CashFlowInputs> InputsAsync(int companyId, DateOnly start, DateOnly to, int? treasuryAccountId, string? currencyCode, CancellationToken ct) =>
            Task.FromResult(inputs);

        public Task<IReadOnlyList<CashFlowCategoryDto>> CategoriesAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<CashFlowCategoryDto>>(
        [
            new(10, CashFlowForecaster.CustomersCategory, "Clienți", 1, 1, null, true, true),
            new(11, CashFlowForecaster.OtherInflowsCategory, "Alte încasări", 1, 2, null, true, true),
            new(12, CashFlowForecaster.SuppliersCategory, "Furnizori", 2, 3, null, true, true),
            new(13, CashFlowForecaster.CommitmentsCategory, "Comenzi", 2, 4, null, true, true),
        ]);

        public Task<ForecastSettings> SettingsAsync(int companyId, CancellationToken ct) => Task.FromResult(new ForecastSettings(1, 5, 12));

        public Task<bool> AutoSnapshotAsync(int companyId, CancellationToken ct) => throw new NotSupportedException();

        public Task SaveSettingAsync(int companyId, string code, string value, int userId, CancellationToken ct) => throw new NotSupportedException();

        public Task<int> RecalculateBehaviorAsync(int companyId, DateOnly asOf, int historyMonths, int userId, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<DelayBucketDto>> BucketsAsync(int companyId, CancellationToken ct) => throw new NotSupportedException();

        public Task SaveBucketsAsync(int companyId, IReadOnlyList<DelayBucketDefinition> buckets, int userId, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<CashFlowPlanItemDto>> PlanItemsAsync(int companyId, bool includeInactive, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<int> SavePlanItemAsync(int companyId, CashFlowPlanItemRecord item, int userId, CancellationToken ct) => throw new NotSupportedException();

        public Task DeletePlanItemAsync(int companyId, int id, CancellationToken ct) => throw new NotSupportedException();
    }
}
