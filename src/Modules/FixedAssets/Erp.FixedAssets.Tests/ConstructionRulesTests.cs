using Erp.FixedAssets.Domain;

namespace Erp.FixedAssets.Tests;

/// <summary>Regulile pure ale investitiei in curs (02.15 M2 3.5): repartizarea decontarii, starea si alerta de buget.</summary>
public sealed class ConstructionRulesTests
{
    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    [Fact]
    [Trait("Criteriu", "02.15-M2-A6")]
    public void The_ramp_is_settled_by_value_on_two_assets()
    {
        Assert.Equal([155_000m, 31_500m], ConstructionRules.Allocate(0m, SettlementMethod.Value, [155_000m, 31_500m], Round));
        Assert.Equal(186_500m, ConstructionRules.SettledAmount(SettlementMethod.Value, [155_000m, 31_500m], null, 186_500m, Round));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M2-A6")]
    public void Percent_and_key_split_the_amount_and_put_the_rounding_on_the_largest_share()
    {
        Assert.Equal([33.34m, 33.33m, 33.33m], ConstructionRules.Allocate(100m, SettlementMethod.Key, [1m, 1m, 1m], Round));
        Assert.Equal([60.01m, 40m], ConstructionRules.Allocate(100.01m, SettlementMethod.Percent, [60m, 40m], Round).Select(Round));
        var byArea = ConstructionRules.Allocate(186_500m, SettlementMethod.Key, [420m, 85m], Round);
        Assert.Equal(186_500m, byArea.Sum());
        Assert.Equal(31_391.09m, byArea[1]);
        // Fara suma ceruta se deconteaza tot ramasul; partial = suma data.
        Assert.Equal(186_500m, ConstructionRules.SettledAmount(SettlementMethod.Percent, [100m], null, 186_500m, Round));
        Assert.Equal(50_000m, ConstructionRules.SettledAmount(SettlementMethod.Percent, [100m], 50_000m, 186_500m, Round));
    }

    [Fact]
    public void Percent_shares_must_add_to_one_hundred_and_shares_are_positive()
    {
        Assert.Throws<ArgumentException>(() => ConstructionRules.Allocate(100m, SettlementMethod.Percent, [60m, 30m], Round));
        Assert.Throws<ArgumentException>(() => ConstructionRules.Allocate(100m, SettlementMethod.Key, [1m, 0m], Round));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M2-A6")]
    public void Status_follows_the_settled_amount_and_the_budget_alerts_when_exceeded()
    {
        Assert.Equal(ConstructionStatus.Active, ConstructionRules.StatusOf(ConstructionStatus.Active, 186_500m, 0m));
        Assert.Equal(ConstructionStatus.PartiallySettled, ConstructionRules.StatusOf(ConstructionStatus.Active, 186_500m, 155_000m));
        Assert.Equal(ConstructionStatus.Settled, ConstructionRules.StatusOf(ConstructionStatus.PartiallySettled, 186_500m, 186_500m));
        Assert.Equal(ConstructionStatus.Cancelled, ConstructionRules.StatusOf(ConstructionStatus.Cancelled, 0m, 0m));
        Assert.False(ConstructionRules.IsOverBudget(190_000m, 186_500m));
        Assert.True(ConstructionRules.IsOverBudget(190_000m, 190_000.01m));
        Assert.False(ConstructionRules.IsOverBudget(null, 1_000_000m));
    }
}
