using Erp.Core.Contracts;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Tests;

/// <summary>Regulile și sumele reducerii de preț pe marfa facturată și recepționată (02.04, A5 4.11; R212), fără bază de date.</summary>
public sealed class PriceRebateRulesTests
{
    private static readonly PrecisionInfo Amounts = new(2, 3, 2, MidpointRounding.AwayFromZero);

    /// <summary>Linia de factură 1: 3 bucăți, 100 lei, cu marfa ei pe un singur rând de urmărire.</summary>
    private static readonly RebateLine Line = new(1, 7, "FF-1", (byte)SupplierInvoiceStatus.Validated, (byte)SupplierInvoiceKind.Invoice, 1, (byte)InvoiceLineKind.Goods, 3m, 100m, 0m, 0m,
        false, 0m);

    /// <summary>Linia de imobilizare (R214): serviciu cu fel de mijloc fix, fără marfă de urmărit.</summary>
    private static readonly RebateLine Asset = Line with { InvoiceLineId = 2, LineKind = (byte)InvoiceLineKind.Service, NonStockAssetKind = 1 };

    private static RebateContext Context(RebateLine line, params (long Tracking, decimal Qty)[] goods) =>
        new([line], [.. goods.Select(g => new RebateTarget(line.InvoiceLineId, g.Tracking, g.Qty))]);

    private static string? Refusal(Action check) => (Record.Exception(check) as ErpException)?.Code;

    private static string? Check(RebateLine line, params decimal[] amounts) => Refusal(() => PriceRebateRules.Check(
        [.. amounts.Select((net, i) => new RebateAmount((short)(i + 1), line.InvoiceLineId, net, net, line.NonStockAssetKind))],
        line.NonStockAssetKind > 0 ? Context(line) : Context(line, (11, 3m)), Amounts));

    public static TheoryData<string, RebateLine, string?> Lines => new()
    {
        { "linia de marfă", Line, null },
        { "factura stornată", Line with { DocumentStatus = (byte)SupplierInvoiceStatus.Reversed }, InvoiceErrorCodes.CreditInvoiceNotValidated },
        { "nota de credit", Line with { DocKind = (byte)SupplierInvoiceKind.CreditNote }, InvoiceErrorCodes.RebateInvalid },
        { "serviciul", Line with { LineKind = (byte)InvoiceLineKind.Service }, InvoiceErrorCodes.RebateInvalid },
        { "diferența nedecisă", Line with { HasUndecidedDifference = true }, InvoiceErrorCodes.DifferenceUndecided },
        { "imobilizarea, fără marfă recepționată", Asset, null },
        { "mijlocul fix luat din NIR", Asset with { FromReceipt = true }, InvoiceErrorCodes.CreditAssetLine },
    };

    [Theory]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [MemberData(nameof(Lines))]
    public void Only_received_goods_of_a_validated_invoice_without_an_open_difference_are_reduced(string line, RebateLine source, string? code)
    {
        Assert.NotEmpty(line);
        Assert.Equal(code, Check(source, 10m));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public void A_line_without_goods_from_another_company_or_with_a_negative_amount_is_refused()
    {
        Assert.Equal(InvoiceErrorCodes.RebateInvalid, Refusal(() => PriceRebateRules.Check([new RebateAmount(1, 1, 10m, 10m)], Context(Line), Amounts)));
        Assert.Equal("PURCH_INVALID_REFERENCE", Refusal(() => PriceRebateRules.Check([new RebateAmount(1, 2, 10m, 10m)], Context(Line, (11, 3m)), Amounts)));
        Assert.Equal("PURCH_INVALID_DATA", Check(Line, 10m, -5m));
        Assert.Equal("PURCH_INVALID_DATA", Check(Line, 0m));

        // Linia trecută pe cheltuială după salvarea notei (R214).
        Assert.Equal(InvoiceErrorCodes.CreditAssetLine, Refusal(() => PriceRebateRules.Check([new RebateAmount(1, 2, 10m, 10m, 1)], Context(Asset with { NonStockAssetKind = 0 }), Amounts)));
    }

    /// <summary>Din linia de 3 bucăți, 100 lei: ce rămâne după cantitatea creditată, rotunjit la bani, minus ce s-a redus deja; două linii ale notei se adună.</summary>
    [Theory]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [InlineData(0, 0, "100.00", true)]
    [InlineData(0, 0, "100.01", false)]
    [InlineData(1, 0, "66.67", true)]
    [InlineData(1, 0, "66.68", false)]
    [InlineData(1, 60, "6.67", true)]
    [InlineData(1, 60, "6.68", false)]
    [InlineData(4, 0, "0.01", false)]
    public void The_rebate_is_limited_to_the_value_left_after_the_credited_quantity_and_the_earlier_rebates(int credited, int rebated, string amount, bool allowed)
    {
        var net = decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture);
        var line = Line with { CreditedQtyBase = credited, RebateAmount = rebated };
        Assert.Equal(allowed ? null : InvoiceErrorCodes.RebateExceeded, Check(line, net));
        Assert.Equal(allowed ? null : InvoiceErrorCodes.RebateExceeded, Check(line, net - 0.005m, 0.005m));
    }

    /// <summary>Invers: după reducere, cantitatea creditată nu scade factura peste valoarea liniei; fără reducere nu e nicio limită nouă.</summary>
    [Theory]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [InlineData("66.67", 0, 1, true)]
    [InlineData("66.68", 0, 1, false)]
    [InlineData("33.33", 1, 1, true)]
    [InlineData("33.34", 1, 1, false)]
    [InlineData("0.01", 0, 3, false)]
    [InlineData("0", 3, 3, true)]
    public void After_a_rebate_the_credited_quantity_stays_within_the_value_of_the_line(string rebated, int credited, int qty, bool allowed)
    {
        var line = Line with { CreditedQtyBase = credited, RebateAmount = decimal.Parse(rebated, System.Globalization.CultureInfo.InvariantCulture) };
        Assert.Equal(allowed ? null : InvoiceErrorCodes.CreditQtyExceeded,
            Refusal(() => PriceRebateRules.CheckQuantities(new Dictionary<long, decimal> { [1] = qty }, Context(line, (11, 3m)), Amounts)));
    }

    /// <summary>Motivul 3 îl pune numai generarea din factură: nici nu se cere pe altă notă (ori pe una nouă, scrisă direct), nici nu se scoate de pe nota de reducere.</summary>
    [Theory]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [InlineData(null, null, true)]
    [InlineData(null, CreditNoteReason.OverInvoiced, true)]
    [InlineData(null, CreditNoteReason.PriceRebate, false)]
    [InlineData(CreditNoteReason.OverInvoiced, CreditNoteReason.ToBeReinvoiced, true)]
    [InlineData(CreditNoteReason.OverInvoiced, CreditNoteReason.PriceRebate, false)]
    [InlineData(CreditNoteReason.PriceRebate, null, true)]
    [InlineData(CreditNoteReason.PriceRebate, CreditNoteReason.PriceRebate, true)]
    [InlineData(CreditNoteReason.PriceRebate, CreditNoteReason.OverInvoiced, false)]
    public void The_price_rebate_reason_is_neither_asked_on_another_note_nor_taken_off(CreditNoteReason? existing, CreditNoteReason? requested, bool allowed)
    {
        var header = new SupplierInvoiceHeaderDto(5, SupplierInvoiceKind.CreditNote, null, 1, "FS-MAN", TransactionMode.Manual, "", 1, "Furnizor", "NC 1", new DateOnly(2026, 12, 30), null,
            new DateOnly(2026, 12, 30), "RON", 1m, null, false, false, 0, null, null, false, 0, 0, null, SupplierInvoiceStatus.Draft, 0m, 0m, 0m, 0m, 0m, 0m, null, null, null, null, null,
            null, null, [], CreditReason: existing);
        var code = allowed ? null : InvoiceErrorCodes.CreditReasonRequired;
        // Și pe nota fără linii de factură (din retur sau manuală), unde motivul s-ar fi pierdut tăcut.
        Assert.Equal(code, Refusal(() => PriceRebateRules.EnsureReasonKept(new SupplierInvoiceDetail(header, [], [], []), requested)));
        if (existing is null)
        {
            Assert.Equal(code, Refusal(() => PriceRebateRules.EnsureReasonKept(null, requested)));
        }
    }

    /// <summary>Diferența de preț rămasă pe 408 o acoperă prima linie a notei; restul reducerii scade costul.</summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public void The_first_line_of_the_note_covers_the_open_price_difference_and_the_rest_lowers_the_cost()
    {
        var context = Context(Line with { OpenPriceDiffRon = 10m }, (11, 3m));
        Assert.Equal([((short)1, 1L, 6m), ((short)2, 1L, -5m)],
            PriceRebateRules.CostAdjustments([new RebateAmount(1, 1, 4m, 4m), new RebateAmount(2, 1, 5m, 5m)], context));
    }

    /// <summary>
    /// Costul mărfii recepționate, 60 de lei pe două rânduri de urmărire, e limita reducerii; o corecție cu plus sau marfa fără cost cunoscut (Stocuri nelicențiat) nu se
    /// judecă.
    /// </summary>
    [Theory]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [InlineData(-60, true, null)]
    [InlineData(-60.01, true, InvoiceErrorCodes.RebateExceeded)]
    [InlineData(5, true, null)]
    [InlineData(-70, false, null)]
    public void A_price_rebate_does_not_take_the_cost_of_the_goods_below_zero(double correction, bool hasCost, string? code)
    {
        var context = Context(Line, (11, 1m), (12, 2m));
        context = hasCost ? context with { Costs = new Dictionary<long, decimal> { [11] = 20m, [12] = 40m } } : context;
        Assert.Equal(code, Refusal(() => PriceRebateRules.CheckCosts(PriceRebateRules.Targets([(1, 1L, (decimal)correction)], context), context)));
    }

    /// <summary>
    /// Factura de 4 × 2,5025 = 10,01 lei, primită pe două NIR-uri de câte 2 bucăți, cu două loturi: fiecare NIR intră cu 5,01, deci loturile au 2,51, 2,50, 2,51 și 2,50.
    /// Reducerea întreagă, împărțită pe toată linia, ar lua 2,51 din lotul de 2,50; banul trece pe lotul care îl are. Peste costul tuturor, 10,02, rămâne refuz.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "R313")]
    public void A_rebate_is_refused_only_over_the_cost_of_all_the_goods_however_the_cents_were_split_at_the_entry()
    {
        var context = Context(Line, (11, 1m), (12, 1m), (13, 1m), (14, 1m)) with
        {
            Costs = new Dictionary<long, decimal> { [11] = 2.51m, [12] = 2.50m, [13] = 2.51m, [14] = 2.50m },
        };
        decimal[] Split(decimal amount) => [.. PriceRebateRules.Targets([(1, 1L, amount)], context).Select(t => t.ManualAmountRon!.Value)];
        string? Refused(decimal amount) => Refusal(() => PriceRebateRules.CheckCosts(PriceRebateRules.Targets([(1, 1L, amount)], context), context));

        Assert.Equal([2.50m, 2.51m, 2.50m, 2.50m], PrecisionRounding.Shares(10.01m, [1m, 1m, 1m, 1m]));
        Assert.Equal([-2.51m, -2.50m, -2.50m, -2.50m], Split(-10.01m));
        Assert.Equal([-2.51m, -2.50m, -2.51m, -2.50m], Split(-10.02m));
        Assert.Equal([-1m, -1m, -1m, -1m], Split(-4m));
        Assert.Equal((null, null, InvoiceErrorCodes.RebateExceeded), (Refused(-10.01m), Refused(-10.02m), Refused(-10.03m)));
    }

    /// <summary>10,00 lei pe trei loturi, reduși în două părți de câte 5,00: prima lasă 1,66, 1,68 și 1,66, iar a doua ia exact cât a rămas, nu 1,67 din primul.</summary>
    [Fact]
    [Trait("Criteriu", "R313")]
    public void A_rebate_given_in_parts_takes_all_the_cost_left()
    {
        var context = Context(Line, (11, 1m), (12, 1m), (13, 1m)) with { Costs = new Dictionary<long, decimal> { [11] = 3.33m, [12] = 3.34m, [13] = 3.33m } };
        var first = PriceRebateRules.Targets([(1, 1L, -5m)], context);
        var left = context with { Costs = first.ToDictionary(t => t.SourceLineId, t => context.Costs[t.SourceLineId] + t.ManualAmountRon!.Value) };
        Assert.Equal([1.66m, 1.68m, 1.66m], left.Costs.Values);

        var second = PriceRebateRules.Targets([(1, 1L, -5m)], left);
        Assert.Equal([-1.66m, -1.68m, -1.66m], second.Select(t => t.ManualAmountRon!.Value));
        Assert.Null(Refusal(() => PriceRebateRules.CheckCosts(second, left)));
    }

    /// <summary>Două linii de factură din aceeași linie de NIR, cu trei loturi: a doua găsește costul lăsat de prima, deci împreună îl pot lua pe tot.</summary>
    [Fact]
    [Trait("Criteriu", "R313")]
    public void Two_invoice_lines_of_the_same_goods_share_their_cost()
    {
        RebateTarget[] goods = [.. new long[] { 1, 2 }.SelectMany(line => new long[] { 11, 12, 13 }.Select(row => new RebateTarget(line, row, 1m)))];
        var context = new RebateContext([Line, Line with { InvoiceLineId = 2, LineNumber = 2 }], goods)
        {
            Costs = new Dictionary<long, decimal> { [11] = 3.33m, [12] = 3.34m, [13] = 3.33m },
        };
        var targets = PriceRebateRules.Targets([(1, 1L, -5m), (2, 2L, -5m)], context);

        Assert.Equal([(11L, -3.33m), (12L, -3.34m), (13L, -3.33m)],
            targets.GroupBy(t => t.SourceLineId).Select(g => (g.Key, g.Sum(t => t.ManualAmountRon!.Value))).OrderBy(g => g.Key));
        Assert.Null(Refusal(() => PriceRebateRules.CheckCosts(targets, context)));
    }

    /// <summary>Corecția se împarte pe marfă după cantitate, la fel ca valoarea ei de intrare pe un singur NIR: reducerea întreagă lasă fiecare rând la zero.</summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public void The_cost_adjustment_is_split_over_the_goods_like_the_value_they_entered_with()
    {
        var targets = PriceRebateRules.Targets([(1, 1L, -6m), (2, 1L, -4m)], Context(Line, (11, 1m), (12, 1m), (13, 1m)));
        Assert.Equal([(11L, -3.33m), (12L, -3.34m), (13L, -3.33m)], targets.Select(t => (t.SourceLineId, t.ManualAmountRon!.Value)));
        Assert.Equal([3.33m, 3.34m, 3.33m], PrecisionRounding.Shares(10m, [1m, 1m, 1m]));
    }
}
