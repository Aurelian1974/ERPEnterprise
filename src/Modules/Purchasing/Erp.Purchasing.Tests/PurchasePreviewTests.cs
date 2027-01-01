using Erp.Core.Contracts;
using Erp.Purchasing.Application.Analysis;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Application.Requests;
using Erp.Purchasing.Application.Returns;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Tests;

/// <summary>Estimarile aratate in formulare, calculate pe server cu aceleasi reguli ca valorile salvate (UI-05, R10).</summary>
public sealed class PurchasePreviewTests
{
    private static readonly FakePrecision Precision = new();

    [Fact]
    public async Task Order_amounts_round_each_line_and_add_them()
    {
        var amounts = await new PreviewOrderAmountsHandler(Precision, new FakeContext())
            .Handle(new PreviewOrderAmounts([new(3m, 25m, 10m), new(1.5m, 1.11m, 0m), new(1m, 0.005m, 0m)]), TestContext.Current.CancellationToken);
        Assert.Equal(new[] { 67.5m, 1.67m, 0.01m }, amounts.Lines.Select(l => l.NetAmount));
        Assert.Equal(69.18m, amounts.NetAmount);
    }

    [Fact]
    public async Task Receipt_amounts_follow_the_accepted_quantity_and_the_discount()
    {
        var rows = await new PreviewReceiptAmountsHandler(new GoodsReceiptBuilder(Precision, null!, new FakeContext()))
            .Handle(new PreviewReceiptAmounts([new(5m, 1m, 25m, 0m), new(3m, 0m, 10m, 10m), new(3m, 8m, 10m, 0m)]), TestContext.Current.CancellationToken);
        Assert.Equal([new ReceiptLineAmounts(4m, 100m), new ReceiptLineAmounts(3m, 27m), new ReceiptLineAmounts(0m, 0m)], rows);
    }

    [Theory]
    [InlineData("1.5", true)]
    [InlineData("9999999999999", true)]
    [InlineData("10000000000000", false)]
    [InlineData("10000000000000000000000000000", false)]
    [InlineData("0.0000001", false)]
    public void A_return_in_the_receipt_unit_refuses_a_quantity_that_would_overflow_the_conversion(string qty, bool accepted)
    {
        var pick = new GenerationPick(PurchaseDocumentTypes.GoodsReceipt, 1, 1, decimal.Parse(qty, System.Globalization.CultureInfo.InvariantCulture), null, null);
        var result = new GenerateSupplierReturnValidator().Validate(new GenerateSupplierReturn(1, [pick], null, null, "Motiv", QtyInReceiptUom: true));
        Assert.Equal(accepted, result.IsValid);
    }

    /// <summary>R106: cantitatea și prețul unei ciorne de retur au plaja coloanelor; mai mult ar depăși tipul decimal la înmulțire.</summary>
    [Theory]
    [Trait("Criteriu", "NET-10")]
    [InlineData("1.5", "4.5", null)]
    [InlineData("9999999999999", "9999999999999", null)]
    [InlineData("0", "1", "Lines[0].Qty")]
    [InlineData("10000000000000", "1", "Lines[0].Qty")]
    [InlineData("79228162514264337593543950335", "1", "Lines[0].Qty")]
    [InlineData("0.0000001", "1", "Lines[0].Qty")]
    [InlineData("1", "-1", "Lines[0].UnitPrice")]
    [InlineData("1", "79228162514264337593543950335", "Lines[0].UnitPrice")]
    [InlineData("1", null, "Lines[0].UnitPrice")]
    public void A_return_draft_refuses_sizes_that_would_overflow(string qty, string? price, string? field)
    {
        static decimal Parse(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
        var result = new SaveSupplierReturnValidator().Validate(new SaveSupplierReturn(null, null, 1, 1, new DateOnly(2026, 12, 16), "RON", null, "Motiv", true, null, null, null, null,
            [new SupplierReturnLineInput(null, 1, 1, Parse(qty), null, null, price is null ? null : Parse(price), null)], null));
        Assert.Equal(field is null ? [] : [field], result.Errors.Select(e => e.PropertyName).Distinct());
    }

    /// <summary>R105: restul se ia întreg numai când diferă de conversie prin rotunjiri; altfel cantitatea cerută rămâne cea cerută.</summary>
    [Theory]
    [InlineData("0.333333", "0.5", "0.166666", "0.166666")]
    [InlineData("0.333331", "0.4", "0.133333", "0.133333")]
    [InlineData("0.000453", "0.5", "0.000226", "0.000226")]
    [InlineData("10000", "1", "10004", "10000")]
    [InlineData("1", "2", "1", "2")]
    [InlineData("1", "2", "0", "2")]
    public void A_return_takes_the_rest_only_when_it_differs_by_rounding(string factor, string qty, string left, string expected)
    {
        static decimal Parse(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
        var row = (ReturnReceiptLine)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ReturnReceiptLine)) with { UomFactor = Parse(factor) };
        Assert.Equal(Parse(expected), SupplierReturnBuilder.ToBase(row, Parse(qty), Parse(left)));
    }

    [Fact]
    public async Task Request_value_rounds_each_line()
    {
        var value = await new PreviewRequestValueHandler(Precision, new FakeContext())
            .Handle(new PreviewRequestValue([new(30m, 25m), new(1m, 0.125m), new(1m, 0.125m)]), TestContext.Current.CancellationToken);
        Assert.Equal(750.26m, value.EstimatedValueRon);
    }

    [Theory]
    [InlineData("1000", "0.000005", true)]
    [InlineData("1000", "0.0000049", false)]
    [InlineData("0.0000015", "1", false)]
    public void A_request_line_has_at_most_six_decimals_as_stored(string qty, string price, bool valid)
    {
        static decimal Parse(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
        var line = new PurchaseRequestLineInput(1, null, null, null, Parse(qty), Parse(price), null, null, null, null, null, null);
        Assert.Equal(valid, new SavePurchaseRequestValidator().Validate(
            new SavePurchaseRequest(null, null, null, null, null, new DateOnly(2026, 12, 20), 1, null, [line], null)).IsValid);
    }

    [Theory]
    [InlineData(1.16, 1.20, 1000, true)]
    [InlineData(1.16, 1.16, 1000, false)]
    [InlineData(1.16, 1.20, 100, false)]
    [InlineData(100, 100.20, 1000, false)]
    [InlineData(0, 5, 1000, false)]
    public void A_confirmed_price_needs_a_decision_only_over_both_tolerances(decimal ordered, decimal confirmed, decimal qty, bool expected) =>
        Assert.Equal(expected, PurchaseOrderRules.PriceNeedsDecision(ordered, confirmed, qty, 0.5m, 10m));

    /// <summary>Linia păstrată a facturii își duce cu ea sursa și datele de comerț exterior, deci vine pe un singur rând; liniile noi n-au identificator.</summary>
    [Theory]
    [InlineData(true, null, null)]
    [InlineData(true, 7L, null, 8L, null)]
    [InlineData(false, 7L, 8L, 7L)]
    [Trait("Criteriu", "R315")]
    public void An_invoice_line_is_sent_once(bool accepted, params long?[] ids)
    {
        var date = new DateOnly(2026, 12, 31);
        SupplierInvoiceLineInput[] lines = [.. ids.Select(id => new SupplierInvoiceLineInput(id, 1, 1, 2m, 3m, null, null, null, null, null, null, null))];
        string[] expected = accepted ? [] : ["Lines: " + InvoiceLineInputValidator.RepeatedLine];
        var save = new SaveSupplierInvoice(5, null, 1, null, new InvoiceHeaderInput("F 1", date, null, null, 0, null, null, null, null, null, null), lines, null, [1]);
        Assert.Equal(expected, new SaveSupplierInvoiceValidator().Validate(save).Errors.Select(e => $"{e.PropertyName}: {e.ErrorMessage}"));
        Assert.Equal(expected, new PreviewSupplierInvoiceValidator().Validate(new PreviewSupplierInvoice(5, 1, null, date, lines, null)).Errors.Select(e => $"{e.PropertyName}: {e.ErrorMessage}"));
    }

    [Fact]
    public async Task Evaluation_score_ignores_the_unrated_criteria()
    {
        var handler = new PreviewEvaluationScoreHandler();
        Assert.Equal(70m, (await handler.Handle(new PreviewEvaluationScore([5, 4, 4, 3, 3, null]), TestContext.Current.CancellationToken)).ManualScore);
        Assert.Null((await handler.Handle(new PreviewEvaluationScore([null]), TestContext.Current.CancellationToken)).ManualScore);
    }

    [Fact]
    public void Previews_refuse_values_that_would_overflow()
    {
        const decimal huge = 1_000_000_000_000_000m;
        Assert.False(new PreviewOrderAmountsValidator().Validate(new PreviewOrderAmounts([new(huge, huge, 0m)])).IsValid);
        Assert.False(new PreviewOrderAmountsValidator().Validate(new PreviewOrderAmounts([new(1m, 1m, 101m)])).IsValid);
        Assert.False(new PreviewOrderConfirmationValidator().Validate(new PreviewOrderConfirmation(1, [new(1, huge)])).IsValid);
        Assert.False(new PreviewReceiptAmountsValidator().Validate(new PreviewReceiptAmounts([new(1m, 0m, huge, 0m)])).IsValid);
        Assert.False(new PreviewRequestValueValidator().Validate(new PreviewRequestValue([new(huge, 1m)])).IsValid);
        Assert.False(new PreviewEvaluationScoreValidator().Validate(new PreviewEvaluationScore([6])).IsValid);
    }

    private sealed class FakePrecision : IPrecisionService
    {
        public Task<PrecisionInfo> ResolveAsync(int companyId, int? itemId, int? priceListId, CancellationToken ct) =>
            Task.FromResult(new PrecisionInfo(2, 3, 2, MidpointRounding.AwayFromZero));

        public decimal RoundPrice(decimal value, PrecisionInfo precision) => Math.Round(value, precision.PriceDecimals, precision.Rounding);

        public decimal RoundQuantity(decimal value, PrecisionInfo precision) => Math.Round(value, precision.QuantityDecimals, precision.Rounding);

        public decimal RoundAmount(decimal value, PrecisionInfo precision) => Math.Round(value, precision.AmountDecimals, precision.Rounding);
    }
}
