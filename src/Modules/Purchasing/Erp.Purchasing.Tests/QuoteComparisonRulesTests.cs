using Erp.Purchasing.Application.Quotations;

namespace Erp.Purchasing.Tests;

/// <summary>Pretul comparabil si scorul din A2 4.5, pe exemplul CO 0056 (curs 5,0910, transportul PackPro de 250 lei repartizat pe liniile atribuite).</summary>
public sealed class QuoteComparisonRulesTests
{
    private static readonly DateOnly Today = new(2026, 11, 26);

    private static readonly ComparisonSettings Basis1 = new(1, 70, 15, 10, 5);

    private static ComparisonData Example()
    {
        ComparisonRfqLine Line(long id, short no, string label, decimal qty) => new(id, no, (int)id, label, qty, 1m, null, null, null, 1);
        ComparisonQuoteLine Quote(long id, long quotation, long line, decimal price) => new(id, quotation, line, (int)line, null, 1, 1m, 1m, 0m, price, 0m, null, false);
        return new ComparisonData(1, "CO 0056", RfqStatus.Sent, 35520m, 1, null,
            [Line(1, 1, "FOLIE23", 480m), Line(2, 2, "ETT100", 720m), Line(3, 3, "BANDA48", 960m)],
            [
                new(10, "OF 0191", null, 1, "Furnizor Ambalaje", "RON", 0m, null, 3, 30, null, null, Today.AddDays(30), 3, 4),
                new(20, "OF 0192", null, 2, "PackPro", "RON", 250m, null, 5, 45, null, null, Today.AddDays(30), 3, null),
                new(30, "OF 0193", null, 3, "Ambalaje Vest", "EUR", 0m, 1000m, 7, 30, "DAP", "Cluj", Today.AddDays(30), 3, 3),
            ],
            [
                Quote(101, 10, 1, 38.50m), Quote(102, 10, 2, 18.20m), Quote(103, 10, 3, 4.10m),
                Quote(201, 20, 1, 36.90m), Quote(202, 20, 2, 17.40m), Quote(203, 20, 3, 4.35m),
                Quote(301, 30, 1, 7.60m), Quote(302, 30, 2, 3.80m), Quote(303, 30, 3, 0.79m),
            ],
            []);
    }

    private static readonly AwardInput[] Award = [new(1, 201, 480m), new(2, 202, 720m), new(3, 103, 960m, "Sub minimul de comandă al Ambalaje Vest")];

    private static QuotationComparison Compute(ComparisonData data, IReadOnlyList<AwardInput> selection, ComparisonSettings? settings = null) =>
        QuoteComparisonRules.Compute(data, selection, Today, new Dictionary<string, decimal> { ["EUR"] = 5.0910m }, settings ?? Basis1, v => Math.Round(v, 4),
            v => Math.Round(v, 2));

    private static decimal Price(QuotationComparison result, long rfqLine, long quoteLine) =>
        Math.Round(result.Lines.Single(l => l.RfqLineId == rfqLine).Candidates.Single(c => c.QuotationLineId == quoteLine).ComparablePriceRon, 2);

    [Fact]
    [Trait("Criteriu", "02.04-A2-A12")]
    public void The_freight_is_spread_over_the_awarded_lines_and_foreign_prices_use_the_bnr_rate()
    {
        var result = Compute(Example(), Award);

        Assert.Equal(37.21m, Price(result, 1, 201));
        Assert.Equal(17.54m, Price(result, 2, 202));
        Assert.Equal(4.39m, Price(result, 3, 203));
        Assert.Equal(38.69m, Price(result, 1, 301));
        Assert.Equal(4.02m, Price(result, 3, 303));
        Assert.Equal((201L, 202L, 303L), (result.Lines[0].BestQuotationLineId!.Value, result.Lines[1].BestQuotationLineId!.Value, result.Lines[2].BestQuotationLineId!.Value));
        Assert.False(result.Lines[2].Candidates.Single(c => c.QuotationLineId == 103).IsBest);
        Assert.Equal("Sub minimul de comandă al Ambalaje Vest", result.Lines[2].Candidates.Single(c => c.QuotationLineId == 103).AwardReason);
        Assert.All(result.Lines.SelectMany(l => l.Candidates).Where(c => c.QuotationLineId != 103), c => Assert.Null(c.AwardReason));
        Assert.Equal(34426.00m, result.AwardedValueRon);
        Assert.Equal(35520.00m, result.IncumbentValueRon);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A2-A12")]
    public void Without_an_award_the_freight_is_spread_over_all_the_quoted_lines_and_an_expired_quotation_is_never_the_best()
    {
        var data = Example();
        var result = Compute(data, []);
        Assert.Equal(Math.Round(36.90m * (1 + 250m / (480m * 36.90m + 720m * 17.40m + 960m * 4.35m)), 2), Price(result, 1, 201));

        var expired = data with { Quotations = [.. data.Quotations.Select(q => q.Id == 30 ? q with { ValidUntil = Today.AddDays(-1) } : q)] };
        var line = Compute(expired, Award).Lines[2];
        Assert.Equal(103L, line.BestQuotationLineId);
        Assert.True(line.Candidates.Single(c => c.QuotationLineId == 303).IsExpired);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A2-A12")]
    public void The_weighted_score_rewards_lead_time_and_payment_term_and_uses_sixty_for_an_unrated_supplier()
    {
        var result = Compute(Example(), Award, new ComparisonSettings(2, 70, 15, 10, 5));
        var folie = result.Lines[0];
        var packPro = folie.Candidates.Single(c => c.QuotationLineId == 201);
        var ambalaje = folie.Candidates.Single(c => c.QuotationLineId == 101);

        // PackPro: pret 100, termen 3/5 × 100 = 60, plata 45/45 = 100, rating 60 (nou) → 70 + 9 + 10 + 3 = 92.
        // Furnizor Ambalaje: pret 37,2051 / 38,50 = 96,64, termen 100, plata 30/45 = 66,67, rating 4/5 = 80 → 93,31: castiga pe scor, desi e mai scump.
        Assert.Equal(92.00m, packPro.Score);
        Assert.Equal(93.31m, ambalaje.Score);
        Assert.Equal(101L, folie.BestQuotationLineId);
        Assert.Equal(60m, QuoteComparisonRules.RatingScore(null));
        Assert.Equal(80m, QuoteComparisonRules.RatingScore(4));
    }

    [Theory]
    [InlineData(480, 0, 480)]
    [InlineData(480, 5, 504)]
    [InlineData(1, 50, 1.5)]
    [InlineData(10, -3, 10)]
    [Trait("Criteriu", "02.04-A2-A12")]
    public void The_award_limit_is_the_requested_quantity_plus_the_tolerance_of_the_order_transaction(decimal requested, decimal tolerancePct, decimal limit) =>
        Assert.Equal(limit, QuotationRules.AwardLimit(requested, tolerancePct));
}
