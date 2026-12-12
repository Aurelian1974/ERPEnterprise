using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Behaviors;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Tests;

/// <summary>Comportamentele tranzactiilor Mijloacelor fixe (02.15 M1 3.2, 3.3) fata de specificatie.</summary>
public sealed class FixedAssetBehaviorTests
{
    private static readonly HashSet<string> OtherModuleSources = new(StringComparer.Ordinal)
    {
        FixedAssetBehaviors.SupplierInvoice, FixedAssetBehaviors.GoodsReceipt, FixedAssetBehaviors.SalesInvoice, FixedAssetBehaviors.StockIssue,
    };

    [Fact]
    [Trait("Criteriu", "02.15-M1-A1")]
    public void The_catalog_declares_the_46_shipped_transactions_on_45_behaviors()
    {
        Assert.Equal(45, FixedAssetBehaviors.All.Count);
        Assert.Equal(45, FixedAssetBehaviors.All.Select(b => b.Behavior).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(46, FixedAssetBehaviors.Shipped.Count);
        Assert.Equal(46, FixedAssetBehaviors.Shipped.Select(t => t.Code).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(FixedAssetBehaviors.All.Select(b => b.Behavior).Order(StringComparer.Ordinal),
            FixedAssetBehaviors.Shipped.Select(t => t.Behavior).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
        // Doua inventarieri livrate pe acelasi comportament (anuala si partiala).
        Assert.Equal(["INV-ANUAL", "INV-PARTIAL"], FixedAssetBehaviors.Shipped.Where(t => t.Behavior == "Count.Standard").Select(t => t.Code));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M1-A1")]
    public void Manual_behaviors_have_no_group_and_generated_ones_consume_a_known_source_in_a_known_group()
    {
        var types = typeof(FixedAssetDocumentTypes).GetFields().Where(f => f.Name != nameof(FixedAssetDocumentTypes.Module))
            .Select(f => (string)f.GetRawConstantValue()!).ToHashSet(StringComparer.Ordinal);
        var groups = typeof(FixedAssetConsumptionGroups).GetFields().Select(f => (string)f.GetRawConstantValue()!).ToHashSet(StringComparer.Ordinal);
        foreach (var b in FixedAssetBehaviors.All)
        {
            Assert.Contains(b.DocumentType, types);
            Assert.Equal("fa", b.Module);
            Assert.True(b.ForbidsTolerance);
            if (b.Mode == TransactionMode.Manual)
            {
                Assert.Null(b.ConsumptionGroup);
                Assert.Empty(b.Sources);
                continue;
            }

            Assert.Contains(b.ConsumptionGroup!, groups);
            // O singura sursa sau exact una principala; PIF-ul are si sursa secundara a compunerii fiselor nepuse in functiune (raspunsul 10).
            Assert.True(b.Sources.Count == 1 || b.Sources.Count(s => s.IsPrimary) == 1, b.Behavior);
            foreach (var source in b.Sources)
            {
                Assert.True(types.Contains(source.SourceDocumentType) || OtherModuleSources.Contains(source.SourceDocumentType), b.Behavior);
            }
        }

        // Fiecare grup de consum din 3.3 e folosit de cel putin un comportament.
        Assert.Equal(groups.Order(StringComparer.Ordinal), FixedAssetBehaviors.All.Where(b => b.ConsumptionGroup is not null)
            .Select(b => b.ConsumptionGroup!).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
    }

    [Theory]
    [Trait("Criteriu", "02.15-M1-A1")]
    [InlineData("Intake.FromSupplierInvoice", "ASSET_IN", "Purchasing.SupplierInvoice")]
    [InlineData("Intake.FromReceipt", "ASSET_IN", "Purchasing.GoodsReceipt")]
    [InlineData("Intake.FromConstruction", "SETTLE_CIP", "FixedAssets.ConstructionInProgress")]
    [InlineData("Construction.AddStockIssue", "CIP_IN", "Inventory.Consumption")]
    [InlineData("Commissioning.FromIntake", "COMMISSION", "FixedAssets.AssetIntake")]
    [InlineData("ValueChange.ImpairmentReversal", "IMPAIRMENT", "FixedAssets.AssetValueChange")]
    [InlineData("Conservation.End", "CONSERVATION", "FixedAssets.AssetConservation")]
    [InlineData("Disposal.Sale", "DISPOSE", "Sales.Invoice")]
    [InlineData("Intake.IntraGroup", "GROUP_TRANSFER", "FixedAssets.AssetDisposal")]
    [InlineData("InUse.FromStockIssue", "IN_USE", "Inventory.Consumption")]
    [InlineData("InUse.FromAsset", "IN_USE", "FixedAssets.AssetDisposal")]
    [InlineData("InUse.Shortage", "COUNT_DIFF", "FixedAssets.AssetCount")]
    public void Each_generated_behavior_has_the_source_and_group_of_the_specification(string behavior, string group, string primary)
    {
        var b = FixedAssetBehaviors.All.Single(x => x.Behavior == behavior);
        Assert.Equal(group, b.ConsumptionGroup);
        Assert.Equal(primary, b.Sources.Single(s => s.IsPrimary).SourceDocumentType);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M1-A1")]
    public void The_manual_improvement_may_settle_a_construction_but_does_not_require_it()
    {
        var b = FixedAssetBehaviors.All.Single(x => x.Behavior == "ValueChange.Improvement");
        Assert.Equal(TransactionMode.FromSource, b.Mode);
        var source = Assert.Single(b.Sources);
        Assert.False(source.IsPrimary);
        Assert.Equal((LinkLevel.Header, LinkMeasure.Amount), (source.Level, source.Measure));
    }
}
