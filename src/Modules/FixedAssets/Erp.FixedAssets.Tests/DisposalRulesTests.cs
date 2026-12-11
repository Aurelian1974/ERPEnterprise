using Erp.FixedAssets.Application.Disposals;

namespace Erp.FixedAssets.Tests;

/// <summary>Regulile pure ale iesirilor (02.15 M5): nota iesirii si felul dupa comportamentul tranzactiei.</summary>
public sealed class DisposalRulesTests
{
    private static DisposalEffect Effect(string book, decimal gross, decimal accumulated, decimal exit, decimal impairment = 0m, decimal reserve = 0m) =>
        new(7, 118, "MF 000118", 3, 12, null, null, book, gross, accumulated, exit, 1, impairment, reserve, gross - accumulated - impairment);

    [Fact]
    [Trait("Criteriu", "02.15-M5-A2")]
    public void The_disposal_note_books_the_exit_rate_the_depreciation_the_net_value_and_the_reserve_only_on_book()
    {
        var payload = DisposalAccounting.Build(31, "IMF 000031", null, new DateOnly(2026, 12, 10),
            [Effect("BOOK", 52_000m, 48_533.34m, 866.67m, reserve: 1_200m), Effect("TAX", 52_000m, 52_000m, 0m)], reversal: false)!;

        Assert.Equal([DisposalAccounting.ExitDepreciation, DisposalAccounting.Depreciation, DisposalAccounting.Net, DisposalAccounting.Reserve],
            payload.Components.Select(c => c.OperationTypeCode));
        Assert.Equal([866.67m, 48_533.34m, 3_466.66m, 1_200m], payload.Components.Select(c => c.AmountRon));
        Assert.Equal([12, null, 12, null], payload.Components.Select(c => c.CostCenterId));
        Assert.All(payload.Components, c => Assert.Equal(3, c.AssetGroupId));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M5-A8")]
    public void The_reversal_note_has_the_opposite_amounts_and_a_fully_written_off_asset_has_no_net_line()
    {
        var payload = DisposalAccounting.Build(32, "IMF 000032", null, new DateOnly(2026, 12, 15), [Effect("BOOK", 64_300m, 64_300m, 0m)], reversal: true)!;

        Assert.True(payload.IsReversal);
        Assert.Equal([DisposalAccounting.Depreciation], payload.Components.Select(c => c.OperationTypeCode));
        Assert.Equal(-64_300m, payload.Components.Single().AmountRon);
        Assert.Null(DisposalAccounting.Build(33, null, null, new DateOnly(2026, 12, 15), [Effect("TAX", 100m, 0m, 0m)], reversal: false));
    }

    [Theory]
    [InlineData("Disposal.Scrap", "SCRAP", true)]
    [InlineData("Disposal.Sale", "SALE", false)]
    [InlineData("Disposal.IntraGroup", "GROUP", false)]
    public void The_kind_follows_the_transaction_behavior(string behavior, string kind, bool manual)
    {
        Assert.Equal(kind, DisposalKinds.FromBehavior(behavior));
        Assert.Equal(manual, DisposalKinds.IsManual(kind));
        Assert.Null(DisposalKinds.FromBehavior("Conservation.Start"));
    }
}
