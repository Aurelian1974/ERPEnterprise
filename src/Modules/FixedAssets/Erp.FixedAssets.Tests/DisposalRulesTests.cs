using Erp.FixedAssets.Application.Disposals;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Tests;

/// <summary>Regulile pure ale iesirilor (02.15 M5): nota iesirii si felul dupa comportamentul tranzactiei.</summary>
public sealed class DisposalRulesTests
{
    private static DisposalEffect Effect(string book, decimal gross, decimal accumulated, decimal exit, decimal impairment = 0m, decimal reserve = 0m) =>
        new(7, 118, "MF 000118", 3, 12, null, null, book, gross, accumulated, exit, 1, impairment, reserve, gross - accumulated - impairment);

    [Fact]
    [Trait("Criteriu", "02.15-M5-3.7")]
    public void Without_in_use_tracking_the_inventory_object_keeps_the_gross_value_on_8035()
    {
        // Plan 5.3, punctul 10: fara pozitii (InUseTracking = 0), inregistrarea valorica „8035” debit ramane, cu valoarea bruta; stornarea o inverseaza.
        var effects = new[] { Effect("BOOK", 2_400m, 2_000m, 0m), Effect("TAX", 2_400m, 2_400m, 0m) };
        var tracked = DisposalAccounting.Build(40, "IMF 000040", null, new DateOnly(2026, 12, 15), effects, reversal: false, DisposalKinds.ToInventoryObject,
            toInUseCause: ToInUseCauses.NoLongerFixedAsset)!;
        Assert.DoesNotContain(tracked.Components, c => c.OperationTypeCode == DisposalAccounting.ToInUseOffBalance);

        var untracked = DisposalAccounting.Build(40, "IMF 000040", null, new DateOnly(2026, 12, 15), effects, reversal: false, DisposalKinds.ToInventoryObject,
            toInUseCause: ToInUseCauses.NoLongerFixedAsset, offBalanceInUse: true)!;
        Assert.Equal(2_400m, untracked.Components.Single(c => c.OperationTypeCode == DisposalAccounting.ToInUseOffBalance).AmountRon);
        var reversed = DisposalAccounting.Build(40, "IMF 000040", null, new DateOnly(2026, 12, 20), effects, reversal: true, DisposalKinds.ToInventoryObject,
            toInUseCause: ToInUseCauses.NoLongerFixedAsset, offBalanceInUse: true)!;
        Assert.Equal(-2_400m, reversed.Components.Single(c => c.OperationTypeCode == DisposalAccounting.ToInUseOffBalance).AmountRon);
        Assert.DoesNotContain(DisposalAccounting.Build(41, "IMF 000041", null, new DateOnly(2026, 12, 15), effects, reversal: false, DisposalKinds.Scrap,
            offBalanceInUse: true)!.Components, c => c.OperationTypeCode == DisposalAccounting.ToInUseOffBalance);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M5-3.7")]
    public void The_asset_turned_into_an_inventory_object_goes_through_303_to_603_or_to_1174_for_a_prior_years_error_never_6583()
    {
        // Raspunsul 2 al expertului contabil: bunul nu iese din entitate; „303 = 21x”, apoi „603 = 303” (cu centrul de cost) sau „1174 = 303”.
        var effects = new[] { Effect("BOOK", 2_400m, 2_000m, 0m, reserve: 150m), Effect("TAX", 2_400m, 2_400m, 0m) };
        var current = DisposalAccounting.Build(40, "IMF 000040", null, new DateOnly(2026, 12, 15), effects, reversal: false, DisposalKinds.ToInventoryObject,
            toInUseCause: ToInUseCauses.NoLongerFixedAsset)!;
        Assert.Equal([DisposalAccounting.Depreciation, DisposalAccounting.ToInUseNet, DisposalAccounting.Reserve, DisposalAccounting.ToInUseExpense],
            current.Components.Select(c => c.OperationTypeCode));
        Assert.Equal((400m, (int?)12), current.Components.Where(c => c.OperationTypeCode == DisposalAccounting.ToInUseExpense)
            .Select(c => (c.AmountRon, c.CostCenterId)).Single());
        Assert.DoesNotContain(current.Components, c => c.OperationTypeCode == DisposalAccounting.Net);

        var prior = DisposalAccounting.Build(40, "IMF 000040", null, new DateOnly(2026, 12, 15), effects, reversal: true, DisposalKinds.ToInventoryObject,
            toInUseCause: ToInUseCauses.PriorYearsError)!;
        Assert.Equal((-400m, (int?)null), prior.Components.Where(c => c.OperationTypeCode == DisposalAccounting.ToInUsePriorYears)
            .Select(c => (c.AmountRon, c.CostCenterId)).Single());
        Assert.DoesNotContain(prior.Components, c => c.OperationTypeCode == DisposalAccounting.ToInUseExpense);
    }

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
    [Trait("Criteriu", "02.15-M7-A3")]
    public void The_exit_releases_the_rest_of_the_donation_or_surplus_with_the_intake_operation_and_reverses_it_with_the_opposite_sign()
    {
        var surplus = Effect("BOOK", 600m, 100m, 0m) with { GrantRelease = 500m, GrantOperation = "COUNT_SURPLUS" };

        var payload = DisposalAccounting.Build(34, "IMF 000034", null, new DateOnly(2026, 12, 28), [surplus], reversal: false)!;
        var grant = Assert.Single(payload.Components, c => c.Component == DisposalAccounting.GrantComponent);
        Assert.Equal(("COUNT_SURPLUS", 500m), (grant.OperationTypeCode, grant.AmountRon));
        Assert.Equal(-500m, DisposalAccounting.Build(34, "IMF 000034", null, new DateOnly(2026, 12, 28), [surplus], reversal: true)!
            .Components.Single(c => c.Component == DisposalAccounting.GrantComponent).AmountRon);
        // Fara sold de reluat (fisa cumparata), nicio componenta GrantRelease.
        Assert.DoesNotContain(DisposalAccounting.Build(35, "IMF 000035", null, new DateOnly(2026, 12, 28), [Effect("BOOK", 600m, 100m, 0m)], reversal: false)!
            .Components, c => c.Component == DisposalAccounting.GrantComponent);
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

    [Fact]
    [Trait("Criteriu", "02.15-M5-A5")]
    public void The_imputed_shortage_books_the_receivable_on_the_employee_or_the_third_party_without_vat()
    {
        var effects = new[] { Effect("BOOK", 7_200m, 5_400m, 0m) with { AssetId = 402, InventoryNumber = "MF 000402" },
            Effect("BOOK", 3_000m, 3_000m, 0m) with { LineId = 9, AssetId = 403, InventoryNumber = "MF 000403" } };
        var charges = new[]
        {
            new AssetDisposalChargeData(402, ShortageTreatments.Imputed, 17, "Pavel Mihnea", null, null, 2_100m, new DateOnly(2026, 12, 31), "Decizia 21/2026"),
            new AssetDisposalChargeData(403, ShortageTreatments.Imputed, null, null, 44, "Transport Exemplu SRL", 300m, null, null),
        };

        var payload = DisposalAccounting.Build(34, "IMF 000034", null, new DateOnly(2026, 12, 31), effects, reversal: false, DisposalKinds.Shortage,
            null, charges)!;

        var charged = payload.Components.Where(c => c.Component == DisposalAccounting.ChargeComponent).ToList();
        Assert.Equal([(DisposalAccounting.ChargeEmployee, 2_100m, (int?)null), (DisposalAccounting.ChargeThirdParty, 300m, (int?)44)],
            charged.Select(c => (c.OperationTypeCode, c.AmountRon, c.PartnerId)));
        Assert.All(charged, c => Assert.Equal(12, c.CostCenterId));
        Assert.Equal(17, payload.EmployeeId);
        Assert.Equal([17, null], charged.Select(c => c.EmployeeId));

        // Imputari catre doi angajati pe acelasi document: antetul nu are angajat, fiecare componenta il are pe al ei (analiticul 4282, plan 5.1).
        var two = DisposalAccounting.Build(35, "IMF 000035", null, new DateOnly(2026, 12, 31), effects, reversal: false, DisposalKinds.Shortage, null,
            [charges[0], charges[1] with { EmployeeId = 18, EmployeeName = "Ilie Sorin", PartnerId = null, PartnerName = null }])!;
        Assert.Null(two.EmployeeId);
        Assert.Equal([17, 18], two.Components.Where(c => c.Component == DisposalAccounting.ChargeComponent).Select(c => c.EmployeeId));
        Assert.Equal(1_800m, payload.Components.Single(c => c.OperationTypeCode == DisposalAccounting.Net).AmountRon);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M5-A5")]
    public void The_shortage_marks_the_vat_adjustment_and_the_non_deductible_expense_by_treatment_and_the_components_inherit_it()
    {
        var parent = Effect("BOOK", 7_200m, 5_400m, 0m) with { AssetId = 402 };
        var child = Effect("BOOK", 500m, 100m, 0m) with { LineId = 8, AssetId = 404, ParentLineId = 7 };
        var insured = Effect("BOOK", 900m, 100m, 0m) with { LineId = 10, AssetId = 405 };

        var values = DisposalAccounting.Values([parent, child, insured], reversal: false,
        [
            new AssetDisposalChargeData(402, ShortageTreatments.NonImputable, null, null, null, null, null, null, null),
            new AssetDisposalChargeData(405, ShortageTreatments.Insured, null, null, null, null, null, null, null),
        ]);

        Assert.Equal([(true, true), (true, true), (false, false)], values.Select(v => (v.IsNonDeductible, v.RequiresVatAdjustment)));
        Assert.All(DisposalAccounting.Values([parent], reversal: false), v => Assert.False(v.IsNonDeductible || v.RequiresVatAdjustment));

        // Raspunsul 7: lipsa neimputabila din calamitate sau forta majora e deductibila (si componentele ei); ajustarea TVA ramane marcata.
        var calamity = DisposalAccounting.Values([parent, child], reversal: false,
            [new AssetDisposalChargeData(402, ShortageTreatments.NonImputable, null, null, null, null, null, null, null, IsCalamity: true)]);
        Assert.Equal([(false, true), (false, true)], calamity.Select(v => (v.IsNonDeductible, v.RequiresVatAdjustment)));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M5-A5")]
    public void The_charge_event_carries_the_person_the_amount_and_is_negative_on_reversal()
    {
        var document = new AssetDisposalData(34, 5, "IMF-LIP", "Lipsă", DisposalKinds.Shortage, "IMF 000034", new DateOnly(2026, 12, 31), null, null, null, null,
            null, null, null, null, 3, null, null, null, null, DateTime.UtcNow, 1,
            [new AssetDisposalLineData(7, 1, 402, "MF 000402", "Videoproiector", 8, 3, "IT", null, null, null, null, 2, true)], [], [], null, null, null, [], [1])
        {
            Charges = [new AssetDisposalChargeData(402, ShortageTreatments.Imputed, 17, "Pavel Mihnea", null, null, 2_100m, new DateOnly(2026, 12, 31), "D 21")],
        };

        var charge = Assert.Single(DisposalAccounting.Charges(document, "IMF 000034", reversal: true, 1, Guid.Empty));

        Assert.Equal(("MF 000402", 17, -2_100m, true), (charge.InventoryNumber, charge.EmployeeId!.Value, charge.Amount, charge.IsReversal));
    }

    [Theory]
    [InlineData("Disposal.CountShortage", "SHORTAGE", true)]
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

    [Theory]
    [Trait("Criteriu", "02.15-M5-A1")]
    [InlineData((byte)1, false, PropertyVatRegimes.TaxableByLaw)]
    [InlineData((byte)2, false, PropertyVatRegimes.TaxableByLaw)]
    [InlineData((byte)3, false, PropertyVatRegimes.Exempt)]
    [InlineData((byte)4, true, PropertyVatRegimes.TaxableByOption)]
    [InlineData(null, false, null)]
    public void The_property_class_and_the_option_give_the_proposed_vat_regime(byte? propertyClass, bool option, string? regime) =>
        Assert.Equal(regime, PropertyVatRegimes.Of(propertyClass, option));
}
