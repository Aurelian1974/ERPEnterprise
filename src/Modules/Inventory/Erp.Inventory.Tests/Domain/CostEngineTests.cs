using Erp.Inventory.Domain.Costing;

namespace Erp.Inventory.Tests.Domain;

/// <summary>Motorul de cost (02.05, S3 3.1–3.4): FIFO, LIFO, CMP, straturile negative, transferul, stornarea si regulile valorii.</summary>
public sealed class CostEngineTests
{
    private static readonly DateOnly Day = new(2026, 11, 2);
    private static long seq;

    private static CostLineResult Post(CostKeyState key, decimal qty, decimal? unit = null, int day = 0) =>
        CostEngine.Apply(key, new CostLine((int)Interlocked.Increment(ref seq), qty, Day.AddDays(day), seq, unit), TestPrecision.Default);

    [Theory]
    [Trait("Criteriu", "02.05-S3-A3")]
    [InlineData(CostMethod.Fifo, 1600)]
    [InlineData(CostMethod.Lifo, 1700)]
    [InlineData(CostMethod.Average, 1650)]
    public void Issue_cost_follows_the_method(CostMethod method, decimal expected)
    {
        var key = new CostKeyState { Method = method };
        Post(key, 100, 10);
        Post(key, 100, 12, 1);
        var issue = Post(key, -150, day: 2);
        Assert.Equal(-expected, issue.Amount);
        Assert.Equal(2200 - expected, key.Value);
    }

    [Fact]
    [Trait("Criteriu", "02.05-S3-A7")]
    public void A_negative_issue_at_the_last_cost_is_regularised_exactly_by_the_next_receipt()
    {
        foreach (var method in new[] { CostMethod.Fifo, CostMethod.Average })
        {
            var key = new CostKeyState { Method = method };
            Post(key, 10, 5);
            Post(key, -10);
            var negative = Post(key, -4);
            Assert.Equal((-20m, true), (negative.Amount, negative.WentNegative));
            var receipt = Post(key, 10, 6.5m);
            var adjustment = Assert.Single(receipt.Adjustments);
            // 4 bucati iesite la 5,00 costau de fapt 6,50: regularizarea pe iesire e -6,00, iar stocul ramas (6 buc) valoreaza 39,00.
            Assert.Equal((-6m, negative.Row), (adjustment.Amount, adjustment.MovementRow!.Value));
            Assert.Equal((6m, 39m), (key.Qty, key.Value));
        }
    }

    [Fact]
    [Trait("Criteriu", "02.05-S3-A2")]
    [Trait("Criteriu", "02.05-S3-A1")]
    public void Random_sequences_keep_value_equal_to_movements_plus_adjustments_and_zero_quantity_means_zero_value()
    {
        var random = new Random(26112026);
        foreach (var method in new[] { CostMethod.Fifo, CostMethod.Lifo, CostMethod.Average })
        {
            var key = new CostKeyState { Method = method, FallbackUnitCost = 3 };
            decimal movements = 0, adjustments = 0;
            for (var i = 0; i < 400; i++)
            {
                var result = random.Next(3) == 0 || key.Qty <= 0
                    ? Post(key, random.Next(1, 50), random.Next(100, 999) / 37m, i)
                    : Post(key, -random.Next(1, (int)Math.Max(1, key.Qty + 5)), day: i);
                movements += result.Amount;
                adjustments += result.Adjustments.Sum(a => a.Amount);
                Assert.Equal(movements + adjustments, key.Value);
                if (key.Qty == 0)
                {
                    Assert.Equal(0m, key.Value);
                }

                if (method != CostMethod.Average)
                {
                    Assert.Equal(key.Qty, key.Layers.Sum(l => l.QtyRemaining));
                    Assert.Equal(key.Value, key.Layers.Sum(l => l.ValueRemaining));
                }
            }
        }
    }

    [Fact]
    [Trait("Criteriu", "02.05-S3-A4")]
    public void A_transfer_moves_the_layers_with_their_original_dates_and_keeps_the_value()
    {
        var source = new CostKeyState { Method = CostMethod.Fifo };
        var target = new CostKeyState { Method = CostMethod.Fifo };
        Post(source, 3, 10);
        Post(source, 5, 11, 3);
        var issue = Post(source, -6, day: 5);
        var counter = new CostCounter(-issue.Amount, issue.Consumptions.Select(c => new CostCounterPart(c.Qty, c.Value, c.Layer.LayerDate, c.Layer.Seq, c.Layer.Id)).ToList());
        var receipt = CostEngine.Apply(target, new CostLine(999, 6, Day.AddDays(5), 999, null, counter), TestPrecision.Default);

        Assert.Equal(-issue.Amount, receipt.Amount);
        Assert.Equal([Day, Day.AddDays(3)], receipt.CreatedLayers.Select(l => l.LayerDate));
        Assert.Equal(85m, source.Value + target.Value);
    }

    [Fact]
    [Trait("Criteriu", "02.05-S3-3.2")]
    public void Reversing_an_issue_puts_the_quantities_back_into_their_layers_and_a_consumed_receipt_cannot_be_reversed()
    {
        var key = new CostKeyState { Method = CostMethod.Fifo };
        var receipt = Post(key, 4, 2.5m);
        Post(key, 4, 3, 1);
        var issue = Post(key, -6, day: 2);
        CostEngine.Apply(key, new CostLine(500, 6, Day.AddDays(3), 500, null, null,
            new CostReversal(issue.Amount, issue.Consumptions.Select(c => (c.Layer, c.Qty, c.Value)).ToList(), (CostLayerState?)null)), TestPrecision.Default);
        Assert.Equal((8m, 22m), (key.Qty, key.Value));
        Assert.Equal([4m, 4m], key.Layers.Select(l => l.QtyRemaining));

        Post(key, -5, day: 4);
        Assert.Throws<CostLayerConsumedException>(() => CostEngine.Apply(key, new CostLine(501, -4, Day.AddDays(5), 501, null, null,
            new CostReversal(receipt.Amount, [], receipt.CreatedLayers.Single())), TestPrecision.Default));
    }

    [Theory]
    [Trait("Criteriu", "02.04-A4-A9")]
    [InlineData(CostMethod.Fifo)]
    [InlineData(CostMethod.Lifo)]
    [InlineData(CostMethod.Average)]
    public void A_return_to_supplier_leaves_at_the_imposed_cost_and_the_difference_stays_as_an_adjustment(CostMethod method)
    {
        // 100 buc la 10 si 100 buc la 12; returul a 50 buc din NIR-ul de la 12 iese la 12, oricare ar fi metoda (S3 3.2, A4 4.11).
        var key = new CostKeyState { Method = method };
        Post(key, 100, 10);
        Post(key, 100, 12, 1);
        var back = Post(key, -50, 12m, 2);
        Assert.Equal((-600m, 12m), (back.Amount, back.UnitCost));
        var adjustments = back.Adjustments.Sum(a => a.Amount);
        Assert.All(back.Adjustments, a => Assert.Equal(CostEngine.RecalculationKind, a.Kind));
        // Valoarea cheii = suma miscarilor + ajustarile (S3 regula 2).
        Assert.Equal(2200m - 600m + adjustments, key.Value);
        Assert.Equal(150m, key.Qty);
        if (method == CostMethod.Average)
        {
            Assert.Empty(back.Adjustments);   // la CMP media se recalculeaza: 1600 / 150
        }
        else
        {
            // FIFO consuma 50 la 10 (500), iar furnizorului i se cer 600: ajustarea +100 pastreaza in cheie valoarea reala (1700); LIFO consuma 50 la 12.
            Assert.Equal(method == CostMethod.Fifo ? 100m : 0m, adjustments);
        }
    }

    [Fact]
    [Trait("Criteriu", "02.04-A4-A9")]
    public void A_return_that_empties_an_average_key_keeps_the_imposed_cost_and_zero_value()
    {
        var key = new CostKeyState { Method = CostMethod.Average };
        Post(key, 3, 10);
        Post(key, 3, 11, 1);
        var back = Post(key, -6, 12m, 2);
        Assert.Equal(-72m, back.Amount);
        Assert.Equal((0m, 0m), (key.Qty, key.Value));
        Assert.Equal(9m, Assert.Single(back.Adjustments).Amount);   // 63 in stoc, 72 cerut furnizorului
    }

    [Fact]
    public void Other_issues_ignore_an_inbound_unit_cost()
    {
        // Calculatorul trimite costul doar pentru RETURN_TO_SUPPLIER; motorul il aplica oricarei iesiri care il primeste.
        Assert.Null(Erp.Inventory.Application.Movements.CostCalculator.CostFor(new Erp.Core.Contracts.StockMovementRequest(1, 1, "ISSUE_SALE", null, 1, 1, -5m, 9m,
            null, null, null, null, null, null, null)));
        Assert.Equal(9m, Erp.Inventory.Application.Movements.CostCalculator.CostFor(new Erp.Core.Contracts.StockMovementRequest(1, 1, "RETURN_TO_SUPPLIER", null, 1, 1,
            -5m, 9m, null, null, null, null, null, null, null)));
    }
}

/// <summary>Schimbarea metodei de evaluare (02.05, S1 4.5): valoarea cheii ramane aceeasi, la ban.</summary>
public sealed class CostMethodChangeTests
{
    [Fact]
    [Trait("Criteriu", "02.05-S1-A11")]
    public void Changing_the_method_keeps_the_value_of_every_key()
    {
        var random = new Random(4511);
        var day = new DateOnly(2026, 11, 2);
        for (var run = 0; run < 300; run++)
        {
            var from = (CostMethod)random.Next(1, 4);
            var to = (CostMethod)random.Next(1, 4);
            var key = new CostKeyState { Method = from };
            var row = 0;
            for (var i = 0; i < random.Next(1, 12); i++)
            {
                row++;
                var qty = random.Next(3) == 0 && key.Qty > 0 ? -random.Next(1, (int)key.Qty + 1) : random.Next(1, 40);
                CostEngine.Apply(key, new CostLine(row, qty, day.AddDays(i), row, qty > 0 ? random.Next(100, 999) / 37m : null), TestPrecision.Default);
            }

            var before = key.Value;
            CostEngine.ChangeMethod(key, to, day.AddDays(20), row, row);
            Assert.Equal(before, key.Value);
            if (to != CostMethod.Average)
            {
                Assert.Equal(key.Value, key.Layers.Sum(l => l.ValueRemaining));
                Assert.Equal(key.Qty, key.Layers.Sum(l => l.QtyRemaining));
            }

            // O iesire care goleste cheia ia toata valoarea, cu noua metoda.
            if (key.Qty > 0)
            {
                var issue = CostEngine.Apply(key, new CostLine(row + 1, -key.Qty, day.AddDays(21), row + 1, null), TestPrecision.Default);
                Assert.Equal(-before, issue.Amount);
                Assert.Equal(0m, key.Value);
            }
        }
    }
}
