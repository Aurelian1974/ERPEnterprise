using Erp.FixedAssets.Domain;

namespace Erp.FixedAssets.Tests;

/// <summary>Calculatorul planului, restrictiile fiscale si pragul (02.15 M1 3.6, 3.10).</summary>
public sealed class DepreciationRulesTests
{
    private const string Coefficients = "2-5:1.5;5-10:2.0;10-:2.5";

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    [Fact]
    [Trait("Criteriu", "02.15-M1-A4")]
    public void Degressive_on_98400_over_8_years_switches_to_linear_and_closes_exactly()
    {
        var plan = DepreciationPlanCalculator.Calculate(
            new DepreciationPlanInput(DepreciationMethod.Degressive, 98_400m, 96, 96, Coefficients), Round);

        Assert.Equal([24_600.00m, 18_450.00m, 13_837.50m, 10_378.13m, 7_783.59m, 7_783.59m, 7_783.59m, 7_783.60m],
            DepreciationPlanCalculator.YearTotals(plan));
        Assert.Equal(98_400.00m, plan.Sum(m => m.Amount));
        Assert.Equal(0m, plan[^1].ClosingNet);
        Assert.Equal(DepreciationPhase.Degressive, plan[47].Phase);
        Assert.Equal(DepreciationPhase.Linear, plan[48].Phase);
        Assert.Equal(2_050.00m, plan[0].Amount);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M1-A4")]
    public void Accelerated_takes_half_in_the_first_year_then_linear()
    {
        var plan = DepreciationPlanCalculator.Calculate(
            new DepreciationPlanInput(DepreciationMethod.Accelerated, 98_400m, 96, 96, AcceleratedFirstYearPct: 50m), Round);

        Assert.Equal([49_200.00m, 7_028.57m, 7_028.57m, 7_028.57m, 7_028.57m, 7_028.57m, 7_028.57m, 7_028.58m],
            DepreciationPlanCalculator.YearTotals(plan));
        Assert.Equal(98_400.00m, plan.Sum(m => m.Amount));
        Assert.All(plan.Take(12), m => Assert.Equal(DepreciationPhase.FirstYear, m.Phase));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M1-A4")]
    public void Linear_is_1025_per_month_and_puts_the_rounding_in_the_last_month()
    {
        var plan = DepreciationPlanCalculator.Calculate(new DepreciationPlanInput(DepreciationMethod.Linear, 98_400m, 96, 96), Round);
        Assert.Equal(96, plan.Count);
        Assert.All(plan, m => Assert.Equal(1_025.00m, m.Amount));

        var odd = DepreciationPlanCalculator.Calculate(new DepreciationPlanInput(DepreciationMethod.Linear, 10_000m, 36, 36), Round);
        Assert.Equal(277.78m, odd[0].Amount);
        Assert.Equal(10_000m - (35 * 277.78m), odd[^1].Amount);
        Assert.Equal(10_000m, odd.Sum(m => m.Amount));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M1-A4")]
    public void Linear_with_yearly_rounding_splits_the_annual_amount_and_closes_in_the_twelfth_month()
    {
        var plan = DepreciationPlanCalculator.Calculate(
            new DepreciationPlanInput(DepreciationMethod.Linear, 10_000m, 36, 36, RoundingMode: 2), Round);

        Assert.Equal([3_333.33m, 3_333.33m, 3_333.34m], DepreciationPlanCalculator.YearTotals(plan));
        Assert.Equal(277.78m, plan[0].Amount);
        Assert.Equal(3_333.33m - (11 * 277.78m), plan[11].Amount);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M1-A4")]
    public void A_prospective_recalculation_keeps_the_operating_year()
    {
        // Dupa 18 luni liniare din 98.400 pe 96: raman 79.950 pe 78 de luni.
        var plan = DepreciationPlanCalculator.Calculate(
            new DepreciationPlanInput(DepreciationMethod.Linear, 79_950m, 78, 96, ElapsedMonths: 18), Round);

        Assert.Equal(19, plan[0].MonthNo);
        Assert.Equal(2, plan[0].OperatingYear);
        Assert.Equal(1_025.00m, plan[0].Amount);
        Assert.Equal(79_950m, plan.Sum(m => m.Amount));
    }

    [Fact]
    public void No_depreciation_and_units_of_production_have_no_fixed_plan()
    {
        Assert.Empty(DepreciationPlanCalculator.Calculate(new DepreciationPlanInput(DepreciationMethod.None, 1_000m, 12, 12), Round));
        Assert.Empty(DepreciationPlanCalculator.Calculate(new DepreciationPlanInput(DepreciationMethod.UnitsOfProduction, 1_000m, 12, 12), Round));
    }

    [Theory]
    [InlineData(2, 1.5)]
    [InlineData(4.99, 1.5)]
    [InlineData(5, 2.0)]
    [InlineData(8, 2.0)]
    [InlineData(10, 2.5)]
    [InlineData(50, 2.5)]
    public void Degressive_coefficients_use_intervals_closed_on_the_left(decimal years, decimal expected) =>
        Assert.Equal(expected, DepreciationPlanCalculator.DegressiveCoefficient(Coefficients, years));

    [Fact]
    public void Coefficient_lists_are_validated()
    {
        Assert.True(DepreciationPlanCalculator.IsValidCoefficientList(Coefficients));
        Assert.Null(DepreciationPlanCalculator.DegressiveCoefficient(Coefficients, 1));
        Assert.False(DepreciationPlanCalculator.IsValidCoefficientList("5-2:1.5"));
        Assert.False(DepreciationPlanCalculator.IsValidCoefficientList("2-5:0"));
        Assert.False(DepreciationPlanCalculator.IsValidCoefficientList("2-5"));
        Assert.False(DepreciationPlanCalculator.IsValidCoefficientList(" "));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M1-A5")]
    public void Tax_methods_follow_the_fiscal_category()
    {
        Assert.False(FiscalRules.IsTaxMethodAllowed(DepreciationMethod.Degressive, AssetNature.Tangible, FiscalCategory.Buildings));
        Assert.True(FiscalRules.IsTaxMethodAllowed(DepreciationMethod.Linear, AssetNature.Tangible, FiscalCategory.Buildings));
        // 2.2.9 (calculatoare si periferice) e in categoria 2.
        Assert.True(FiscalRules.IsTaxMethodAllowed(DepreciationMethod.Accelerated, AssetNature.Tangible, FiscalCategory.TechnologicalEquipment));
        Assert.True(FiscalRules.IsTaxMethodAllowed(DepreciationMethod.Degressive, AssetNature.Tangible, FiscalCategory.OtherDepreciable));
        Assert.False(FiscalRules.IsTaxMethodAllowed(DepreciationMethod.Accelerated, AssetNature.Tangible, FiscalCategory.OtherDepreciable));
        Assert.False(FiscalRules.IsTaxMethodAllowed(DepreciationMethod.UnitsOfProduction, AssetNature.Tangible, FiscalCategory.TechnologicalEquipment));
        Assert.True(FiscalRules.IsTaxMethodAllowed(DepreciationMethod.None, AssetNature.Land, FiscalCategory.NonDepreciable));
        Assert.False(FiscalRules.IsTaxMethodAllowed(DepreciationMethod.Linear, AssetNature.Land, FiscalCategory.NonDepreciable));
        Assert.False(FiscalRules.IsTaxMethodAllowed(DepreciationMethod.Accelerated, AssetNature.Intangible, null));
        // Art. 28 alin. (9): brevetele si degresiv sau accelerat; programele liniar sau degresiv, fara accelerat; celelalte doar liniar.
        Assert.True(FiscalRules.IsTaxMethodAllowed(DepreciationMethod.Accelerated, AssetNature.Intangible, null, IntangibleKind.Patent));
        Assert.True(FiscalRules.IsTaxMethodAllowed(DepreciationMethod.Degressive, AssetNature.Intangible, null, IntangibleKind.Patent));
        Assert.True(FiscalRules.IsTaxMethodAllowed(DepreciationMethod.Degressive, AssetNature.Intangible, null, IntangibleKind.Software));
        Assert.False(FiscalRules.IsTaxMethodAllowed(DepreciationMethod.Accelerated, AssetNature.Intangible, null, IntangibleKind.Software));
        Assert.False(FiscalRules.IsTaxMethodAllowed(DepreciationMethod.Degressive, AssetNature.Intangible, null));
        // Art. 28 alin. (8^1): superacceleratul (peste 50 % in primul an) numai pe subgrupele 2.1 si 2.4.
        Assert.True(FiscalRules.IsSuperAccelerated(DepreciationMethod.Accelerated, 65m));
        Assert.False(FiscalRules.IsSuperAccelerated(DepreciationMethod.Accelerated, 50m));
        Assert.True(FiscalRules.IsSuperAcceleratedClass("2.1.12.3"));
        Assert.True(FiscalRules.IsSuperAcceleratedClass("2.4.1"));
        Assert.False(FiscalRules.IsSuperAcceleratedClass("2.2.9"));
        Assert.False(FiscalRules.IsSuperAcceleratedClass("2.10.1"));
        Assert.True(FiscalRules.IsTaxMethodAllowed(DepreciationMethod.Linear, AssetNature.Intangible, null));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M1-A6")]
    public void Life_outside_the_class_interval_is_refused_on_tax_and_needs_a_reason_on_book()
    {
        Assert.Equal(LifeCheck.InRange, FiscalRules.CheckLife(true, 24, 2, 4));
        Assert.Equal(LifeCheck.TaxOutOfRange, FiscalRules.CheckLife(true, 60, 2, 4));
        Assert.Equal(LifeCheck.InRange, FiscalRules.CheckLife(true, 12, 2, 4, secondHand: true));
        Assert.Equal(LifeCheck.ReasonRequired, FiscalRules.CheckLife(false, 60, 2, 4));
        Assert.Equal(LifeCheck.InRange, FiscalRules.CheckLife(false, 60, null, null));
        Assert.Equal(48, FiscalRules.ProposedLifeMonths(true, 2, 4));
        Assert.Equal(36, FiscalRules.ProposedLifeMonths(false, 2, 4));
        var node = new Erp.FixedAssets.Application.Configuration.ClassificationNodeDto(1, "2.2.9", null, 3, "Calculatoare", 2m, 4m, 2, true, null);
        Assert.Equal((48, 36), (node.ProposedTaxLifeMonths, node.ProposedLifeMonths));
        Assert.Null((node with { MinLifeYears = null }).ProposedTaxLifeMonths);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M1-A7")]
    public void Threshold_proposes_fixed_asset_or_inventory_object()
    {
        var above = ThresholdRules.Propose(5_890m, 5_000m, null, BelowThresholdPolicy.InventoryObject, false);
        Assert.Equal(new ThresholdDecision(ThresholdOutcome.FixedAsset, false, ThresholdRules.AboveThreshold), above);

        var below = ThresholdRules.Propose(4_990m, 5_000m, null, BelowThresholdPolicy.InventoryObject, true);
        Assert.Equal(ThresholdOutcome.InventoryObject, below.Outcome);
        Assert.False(ThresholdRules.MayEnterBelowThreshold(BelowThresholdPolicy.InventoryObject, true));

        // Politica 2 pe grupa IT, care permite bunuri sub prag.
        var it = ThresholdRules.Propose(4_990m, 5_000m, null, BelowThresholdPolicy.FixedAssetIfGroupAllows, true);
        Assert.Equal(new ThresholdDecision(ThresholdOutcome.FixedAsset, true, ThresholdRules.BelowThresholdGroupPolicy), it);
        Assert.Equal(ThresholdOutcome.InventoryObject,
            ThresholdRules.Propose(4_990m, 5_000m, null, BelowThresholdPolicy.FixedAssetIfGroupAllows, false).Outcome);
        Assert.True(ThresholdRules.MayEnterBelowThreshold(BelowThresholdPolicy.Ask, false));

        Assert.Equal(ThresholdRules.ShortLife, ThresholdRules.Propose(50_000m, 5_000m, 6, BelowThresholdPolicy.InventoryObject, false).Reason);
        Assert.Equal(ThresholdOutcome.FixedAsset,
            ThresholdRules.Propose(100m, 5_000m, 36, BelowThresholdPolicy.InventoryObject, false, intangible: true).Outcome);
        Assert.Equal(ThresholdOutcome.FixedAsset, ThresholdRules.Propose(5_000m, 5_000m, null, BelowThresholdPolicy.InventoryObject, false).Outcome);
    }

    [Theory]
    [InlineData(2_500, 1_500, null, 1_500, 1_000)]
    [InlineData(1_200, 1_500, null, 1_200, 0)]
    [InlineData(1_000, null, 50, 500, 500)]
    [InlineData(3_000, 1_500, 20, 1_200, 1_800)]
    [InlineData(-300, 100, null, -300, 0)]
    public void The_tax_deduction_caps_the_reference_month_then_applies_the_group_share(int tax, int? cap, int? share, int deductible,
        int nonDeductible)
    {
        // Decizia M3.7: autoturismul M1 cu 2.500 lei/luna → 1.500 deductibil, 1.000 nedeductibil (fara limita de 50 %); cota grupei dupa plafon.
        var result = FiscalRules.TaxDeduction((decimal)tax, (decimal?)cap, (decimal?)share, Round);

        Assert.Equal(((decimal)deductible, (decimal)nonDeductible), result);
    }
}
