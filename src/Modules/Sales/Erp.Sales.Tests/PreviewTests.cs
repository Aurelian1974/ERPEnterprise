using Erp.Sales.Application.Analysis;
using Erp.Sales.Application.BillingPlans;
using Erp.Sales.Application.Credits;
using Erp.Sales.Application.DeliveryPlans;
using Erp.Sales.Application.Invoices;
using Erp.Sales.Application.Pricing;
using Erp.Sales.Contracts;

namespace Erp.Sales.Tests;

/// <summary>Estimarile aratate in formulare, calculate pe server cu aceleasi reguli ca valorile salvate (UI-05, R10).</summary>
public sealed class PreviewTests
{
    private static readonly DateOnly Start = new(2026, 12, 1);

    [Fact]
    public void Free_goods_simulation_counts_whole_multiples_and_stops_at_the_cap()
    {
        var rows = FreeGoods.Simulate(new SimulateFreeGoods(12m, 1m, 20m));

        Assert.Equal([48m, 144m, 68m, 600m], rows.Select(r => r.Qty));
        Assert.Equal([4m, 12m, 5m, 20m], rows.Select(r => r.FreeQty));
        Assert.Equal([false, false, false, true], rows.Select(r => r.IsCapped));
        Assert.Equal(50m, rows[3].Times);
        Assert.Equal([7.7m, 7.7m, 6.8m, 3.2m], rows.Select(r => r.EffectivePct));
    }

    [Fact]
    public async Task Billing_plan_preview_rounds_each_line_and_keeps_only_the_lines_in_force()
    {
        var result = await new PreviewBillingPlanAmountHandler(new FixedPrecisionService(TestPrecision.Default), new FakeContext()).Handle(new PreviewBillingPlanAmount(Start,
        [
            new BillingPlanAmountLine(1.5m, 0.33m),
            new BillingPlanAmountLine(1m, 1000m, Start),
            new BillingPlanAmountLine(1m, 110m, new DateOnly(2027, 1, 1)),
            new BillingPlanAmountLine(1m, 70m, null, new DateOnly(2026, 11, 30)),
        ]), TestContext.Current.CancellationToken);

        // 1,5 × 0,33 = 0,495 -> 0,50, ca pe factura.
        Assert.Equal(1000.50m, result.PeriodAmount);
    }

    [Fact]
    public async Task Price_variations_follow_the_order_of_the_rows()
    {
        var result = await new PreviewPriceVariationsHandler().Handle(new PreviewPriceVariations(
            [new PriceVariationInput(1.8m, 1.85m), new PriceVariationInput(0m, 2m), new PriceVariationInput(100m, 90m)]), TestContext.Current.CancellationToken);

        Assert.Equal([2.8m, null, -10m], result.Select(r => r.ChangePct));
    }

    [Fact]
    public void Percentages_are_null_without_a_base()
    {
        Assert.Null(AnalysisMath.ChangePct(50m, 0m));
        Assert.Equal(-10m, AnalysisMath.ChangePct(90m, 100m));
        Assert.Null(DeliveryLoad.Pct(100m, null));
        Assert.Null(DeliveryLoad.Pct(100m, 0m));
        Assert.Equal(50m, DeliveryLoad.Pct(1750m, 3500m));
        Assert.Equal(97m, Exposure(9702.1m, 10000m).ExposurePct);
        Assert.Null(Exposure(100m, null).ExposurePct);
        Assert.Null(Exposure(100m, 0m).ExposurePct);
    }

    [Fact]
    public void Rebate_vat_is_rounded_as_on_the_credit_note_and_shares_come_from_the_turnover()
    {
        var settlement = new RebateSettlementDto(1, 1, "R1", "Rabat", 1, "Client", RebateBasis.NetAmount, Start, Start, 400m, 2m, 8m, 0m, 8m,
            RebateSettlementStatus.Calculated, null, null, null, null, [],
            [new RebateVatDto(1, 21m, "S", null, 300m, 5.55m), new RebateVatDto(2, 11m, "S", null, 100m, 2.45m)]).WithShares(TestPrecision.Default);

        Assert.Equal([1.17m, 0.27m], settlement.Vat.Select(v => v.VatAmount));
        Assert.Equal([6.72m, 2.72m], settlement.Vat.Select(v => v.TotalAmount));
        Assert.Equal([75m, 25m], settlement.Vat.Select(v => v.SharePct));
    }

    [Fact]
    [Trait("Regula", "NET-14")]
    public void Rebate_vat_follows_the_company_rounding_mode_like_the_credit_note()
    {
        // R108, varianta 1: 0,50 la 25 % = 0,125; cu jumatatea la par decontul arata 0,12, ca nota de reducere (InvoiceCalculator).
        var even = TestPrecision.Default with { Rounding = MidpointRounding.ToEven };
        var settlement = new RebateSettlementDto(1, 1, "R1", "Rabat", 1, "Client", RebateBasis.NetAmount, Start, Start, 100m, 1m, 0.50m, 0m, 0.50m,
            RebateSettlementStatus.Calculated, null, null, null, null, [], [new RebateVatDto(1, 25m, "S", null, 100m, 0.50m)]);
        Assert.Equal(0.12m, Assert.Single(settlement.WithShares(even).Vat).VatAmount);
        Assert.Equal(0.13m, Assert.Single(settlement.WithShares(TestPrecision.Default).Vat).VatAmount);
        var computed = RebateCalculator.Compute(RebateBasis.NetAmount, true, [new(1m, 1m)],
            new RebateTurnover(50m, 0m, 0m, [new CreditPeriodBase(1, 25m, "S", null, 50m)]), even);
        Assert.Equal((0.50m, 0.12m), (computed.ToGrant, Assert.Single(computed.Vat).VatAmount));
    }

    [Fact]
    public void Previews_refuse_negative_values()
    {
        Assert.False(new SimulateFreeGoodsValidator().Validate(new SimulateFreeGoods(0m, 1m, null)).IsValid);
        Assert.False(new PreviewBillingPlanAmountValidator().Validate(new PreviewBillingPlanAmount(Start, [new BillingPlanAmountLine(-1m, 1m)])).IsValid);
        Assert.False(new PreviewPriceVariationsValidator().Validate(new PreviewPriceVariations([new PriceVariationInput(1m, -1m)])).IsValid);
        Assert.False(new PreviewPriceDifferenceValidator().Validate(new PreviewPriceDifference(1, [new PriceDifferenceInput(1, 0m)])).IsValid);
    }

    [Fact]
    public void Previews_refuse_values_that_would_overflow()
    {
        const decimal huge = 1_000_000_000_000_000m;
        Assert.False(new PreviewBillingPlanAmountValidator().Validate(new PreviewBillingPlanAmount(Start, [new BillingPlanAmountLine(huge, huge)])).IsValid);
        Assert.False(new PreviewPriceVariationsValidator().Validate(new PreviewPriceVariations([new PriceVariationInput(1m, huge)])).IsValid);
        Assert.False(new PreviewPriceVariationsValidator().Validate(new PreviewPriceVariations([new PriceVariationInput(0.0000000000000000000000000001m, 1_000_000m)])).IsValid);
        Assert.False(new PreviewPriceDifferenceValidator().Validate(new PreviewPriceDifference(1, [new PriceDifferenceInput(1, huge)])).IsValid);
        Assert.True(new PreviewPriceDifferenceValidator().Validate(new PreviewPriceDifference(1, [new PriceDifferenceInput(1, 0.1m)])).IsValid);
    }

    private static CreditExposure Exposure(decimal total, decimal? limit) =>
        new(1, total, 0m, 0, 0m, 0m, 0m, total, limit, CreditCheckMode.Warn, 0, false, null);

    /// <summary>R109: valorile din adresa nu trec prin limita comuna a corpului cererii, deci o au in validator (NET-10).</summary>
    [Theory]
    [Trait("Criteriu", "NET-10")]
    [InlineData(9_999_999_999_999L, true)]
    [InlineData(10_000_000_000_000L, false)]
    public void Values_sent_in_the_address_have_the_same_size_limit(long value, bool accepted)
    {
        Assert.Equal(accepted, new GetPriceQuoteValidator().Validate(new GetPriceQuote(1, null, 1, null, value, null, null)).IsValid);
        Assert.Equal(accepted, new GetInvoiceAssetPreviewValidator().Validate(new GetInvoiceAssetPreview(1, Start, value)).IsValid);
    }
}
