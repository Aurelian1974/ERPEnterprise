using Erp.Purchasing.Application.Analysis;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Tests;

/// <summary>Scorul si clasa furnizorului din A7 3.2, pe exemplul Furnizor Ambalaje SRL (ecranul a7-02).</summary>
public sealed class SupplierScoreRulesTests
{
    private static PerformanceSums Sums(int deliveries, int onTime, int inFull, int otif, decimal received, decimal issue, decimal invoiced, decimal deviation, int withOrder,
        int matched, int rfqSent, int rfqAnswered) =>
        PerformanceSums.Zero with
        {
            Deliveries = deliveries, OnTimeDeliveries = onTime, InFullDeliveries = inFull, OtifDeliveries = otif, ReceivedQtyBase = received, IssueQtyBase = issue,
            InvoicedNetRon = invoiced, PriceDeviationRon = deviation, InvoicesWithOrder = withOrder, InvoicesMatched = matched, RfqSent = rfqSent, RfqAnswered = rfqAnswered,
        };

    private static readonly PerformanceSums Ambalaje = Sums(46, 36, 41, 30, 182_400m, 1_284m, 500_000m, 3_000m, 52, 47, 9, 8);

    [Fact]
    [Trait("Criteriu", "02.04-A7-A1")]
    public void Furnizor_Ambalaje_scores_81_6_and_class_B()
    {
        var (delivery, quality, price, invoicing, responsiveness) = SupplierScoreRules.Notes(Ambalaje);
        Assert.Equal((65.2m, 93.0m, 94.0m, 90.4m, 88.9m), (Math.Round(delivery!.Value, 1), Math.Round(quality!.Value, 1), Math.Round(price!.Value, 1),
            Math.Round(invoicing!.Value, 1), Math.Round(responsiveness!.Value, 1)));
        Assert.Equal((81.6m, SupplierClass.B), SupplierScoreRules.Score(Ambalaje, ScoreSettings.Default));

        var dto = SupplierScoreRules.Dto(1, new DateOnly(2025, 12, 1), new DateOnly(2026, 11, 30), Ambalaje, ScoreSettings.Default);
        Assert.Equal((78.3m, 89.1m, 65.2m, 0.70m, 0.60m), (dto.OtdPct!.Value, dto.InFullPct!.Value, dto.OtifPct!.Value, dto.QualityIssuePct!.Value, dto.PriceDeviationPct!.Value));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A7-A2")]
    public void The_period_score_comes_from_the_summed_counts_not_from_the_average_of_monthly_percentages()
    {
        // O lună cu 1 livrare la timp (100%) și una cu 10 livrări din care 2 la timp (20%): media procentelor ar da 60%, sumele dau 3 / 11 = 27,3%.
        var small = Sums(1, 1, 1, 1, 10m, 0m, 0m, 0m, 0, 0, 0, 0);
        var large = Sums(10, 2, 2, 2, 100m, 0m, 0m, 0m, 0, 0, 0, 0);
        var total = small.Add(large);
        Assert.Equal(27.3m, Math.Round(SupplierScoreRules.Notes(total).Delivery!.Value, 1));
        Assert.Equal(27.3m, SupplierScoreRules.Dto(1, default, default, total, ScoreSettings.Default).OtifPct);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A7-A3")]
    public void Two_deliveries_are_insufficient_data_and_a_missing_note_spreads_its_weight_over_the_others()
    {
        Assert.Equal((null, SupplierClass.InsufficientData), SupplierScoreRules.Score(Sums(2, 2, 2, 2, 10m, 0m, 100m, 0m, 1, 1, 0, 0), ScoreSettings.Default));

        // Fără cereri de ofertă: ponderea reactivității (5) se împarte pe celelalte patru note, proporțional (40/30/15/10 din 95).
        var noRfq = Ambalaje with { RfqSent = 0, RfqAnswered = 0 };
        var (d, q, p, i, _) = SupplierScoreRules.Notes(noRfq);
        var expected = Math.Round((d!.Value * 40 + q!.Value * 30 + p!.Value * 15 + i!.Value * 10) / 95m, 1, MidpointRounding.AwayFromZero);
        Assert.Equal(expected, SupplierScoreRules.Score(noRfq, ScoreSettings.Default).Score);
        Assert.NotEqual(SupplierScoreRules.Score(Ambalaje, ScoreSettings.Default).Score, expected);
    }
}
