using Erp.FixedAssets.Application.Counts;

namespace Erp.FixedAssets.Tests;

/// <summary>Coloanele listei de inventariere tiparite (Cod 14-3-12/b; pasul 5.1): valoarea de inventar si deprecierea hotarata de comisie.</summary>
public sealed class CountRulesTests
{
    private static AssetCountLineData Line(decimal expected, decimal? found, decimal book, decimal? fair = null, string? reason = null) =>
        new(1, 1, 10, null, null, "MF 000402", "Videoproiector", "buc", 1, "Birou", null, null, expected, book, 1, false, found, null, null, null, false,
            null, null, null, null, fair, reason);

    [Fact]
    [Trait("Criteriu", "02.15-M7-A3")]
    public void The_inventory_value_is_the_book_value_when_found_and_the_fair_value_when_impaired()
    {
        Assert.Null(AssetCountValuation.InventoryValue(Line(1m, null, 1_800m)));
        Assert.Null(AssetCountValuation.InventoryValue(Line(1m, 0m, 1_800m)));
        Assert.Null(AssetCountValuation.InventoryValue(Line(3m, 2m, 900m)));
        Assert.Equal(1_800m, AssetCountValuation.InventoryValue(Line(1m, 1m, 1_800m)));
        Assert.Equal(1_200m, AssetCountValuation.InventoryValue(Line(1m, 1m, 1_800m, 1_200m, "Lampa uzată")));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M7-A3")]
    public void The_impairment_is_the_book_value_less_the_fair_value_with_the_reason()
    {
        Assert.Null(AssetCountValuation.Impairment(Line(1m, 1m, 1_800m)));
        Assert.Null(AssetCountValuation.Impairment(Line(1m, 1m, 1_800m, 2_000m)));
        Assert.Equal((600m, "Lampa uzată"), AssetCountValuation.Impairment(Line(1m, 1m, 1_800m, 1_200m, "Lampa uzată")));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M7-A1")]
    public void A_component_follows_its_principal_and_counts_in_the_line_total()
    {
        var motor = new AssetCountComponentData(11, "MF 000402-C1", "Lampă", 300m);
        Assert.Null(AssetCountValuation.ComponentInventoryValue(Line(1m, null, 1_800m) with { Components = [motor] }, motor));
        Assert.Null(AssetCountValuation.ComponentInventoryValue(Line(1m, 0m, 1_800m) with { Components = [motor] }, motor));
        // Deprecierea hotarata pe principal nu schimba componenta.
        Assert.Equal(300m, AssetCountValuation.ComponentInventoryValue(Line(1m, 1m, 1_800m, 1_200m) with { Components = [motor] }, motor));
        Assert.Equal(2_100m, AssetCountValuation.BookValueWithComponents(Line(1m, 1m, 1_800m) with { Components = [motor] }));
        Assert.Equal(1_800m, AssetCountValuation.BookValueWithComponents(Line(1m, 1m, 1_800m)));
    }
}
