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

    [Fact]
    [Trait("Criteriu", "02.15-M5-3.5")]
    public void The_donation_books_the_net_value_on_the_donation_expense_with_the_cost_center()
    {
        var payload = DisposalAccounting.Build(34, "IMF 000034", 9, new DateOnly(2026, 12, 10), [Effect("BOOK", 10_000m, 6_000m, 100m)], reversal: false,
            DisposalKinds.Donation)!;

        Assert.Equal([DisposalAccounting.ExitDepreciation, DisposalAccounting.Depreciation, DisposalAccounting.DonationNet],
            payload.Components.Select(c => c.OperationTypeCode));
        Assert.Equal(4_000m, payload.Components[2].AmountRon);
        Assert.Equal(12, payload.Components[2].CostCenterId);
        Assert.All(payload.Components, c => Assert.Equal(DisposalAccounting.Component, c.Component));
    }

    [Theory]
    [Trait("Criteriu", "02.15-M5-3.5")]
    [InlineData(5_500.00, "CONTRIBUTION_GAIN", 1_000.00)]
    [InlineData(4_000.00, "CONTRIBUTION_LOSS", 500.00)]
    public void The_contribution_books_the_titles_at_the_contribution_value_and_the_difference_to_the_net_value_of_the_asset_and_its_components(
        double contribution, string operation, double difference)
    {
        var parent = Effect("BOOK", 10_000m, 6_000m, 0m) with { IncomeAmount = (decimal)contribution };
        var child = Effect("BOOK", 1_000m, 500m, 0m) with { LineId = 8, AssetId = 119, InventoryNumber = "MF 000119", ParentLineId = 7 };

        var components = DisposalAccounting.Components([parent, child], reversal: false, DisposalKinds.Contribution, "261.01");

        var titles = components.Where(c => c.Component == DisposalAccounting.ContributionComponent).ToList();
        Assert.All(titles, c => Assert.Equal("261.01", c.GlAccountOverride));
        Assert.Equal([4_000m, (decimal)difference, 500m], titles.Select(c => c.AmountRon));
        Assert.Equal([DisposalAccounting.ContributionNet, operation, DisposalAccounting.ContributionNet], titles.Select(c => c.OperationTypeCode));
        var result = components.Single(c => c.Component == DisposalAccounting.Component && c.OperationTypeCode == operation);
        Assert.Equal((decimal)difference, result.AmountRon);
        Assert.Equal(12, result.CostCenterId);
        Assert.Null(result.GlAccountOverride);
        Assert.Equal(2, components.Count(c => c.Component == DisposalAccounting.Component && c.OperationTypeCode == DisposalAccounting.ContributionNet));
    }

    [Theory]
    [Trait("Criteriu", "02.15-M5-3.5")]
    [InlineData("DONATION", null, "C-12", false, null, null, "Alegeți beneficiarul donației.")]
    [InlineData("DONATION", 9, " ", false, null, null, "Treceți contractul de donație sau de sponsorizare.")]
    [InlineData("DONATION", 9, "C-12", true, null, 100.0, "Donația nu are venit pe fișe.")]
    [InlineData("DONATION", 9, "C-12", false, "265", null, "Contul titlurilor primite se trece numai la aport.")]
    [InlineData("SCRAP", null, null, true, null, null, "Sponsorizarea se marchează numai la donație.")]
    [InlineData("CONTRIBUTION", 9, "AGA 3", false, "2651", 100.0, "Alegeți contul titlurilor primite: 261, 262, 263, 265 sau un analitic al lor.")]
    [InlineData("CONTRIBUTION", 9, "AGA 3", false, "264", 100.0, "Alegeți contul titlurilor primite: 261, 262, 263, 265 sau un analitic al lor.")]
    [InlineData("CONTRIBUTION", 9, "AGA 3", false, "263.1", null, "Treceți valoarea de aport a fiecărei fișe.")]
    public void The_donation_and_the_contribution_need_their_details(string kind, int? partner, string? contract, bool sponsorship, string? account,
        double? income, string message)
    {
        var error = Assert.Throws<Erp.Core.Contracts.ErpException>(() => DisposalRules.Details(kind, partner, contract, sponsorship, account,
            [new AssetDisposalLineInput(118, (decimal?)income)]));

        Assert.Equal(DisposalErrorCodes.DetailsRequired, error.Code);
        Assert.Equal(message, error.Message);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M5-3.5")]
    public void A_complete_donation_or_contribution_passes()
    {
        DisposalRules.Details(DisposalKinds.Donation, 9, "C-12", true, null, [new AssetDisposalLineInput(118)]);
        DisposalRules.Details(DisposalKinds.Contribution, 9, "AGA 3", false, "265", [new AssetDisposalLineInput(118, 5_500m)]);
        DisposalRules.Details(DisposalKinds.Scrap, null, null, false, null, [new AssetDisposalLineInput(118)]);
    }

    [Theory]
    [InlineData("Disposal.Donation", "DONATION", true)]
    [InlineData("Disposal.Contribution", "CONTRIBUTION", true)]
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
