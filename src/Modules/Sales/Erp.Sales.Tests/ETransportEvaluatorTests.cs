using Erp.Sales.Application.ETransport;

namespace Erp.Sales.Tests;

/// <summary>Regulile e-Transport (02.03, V4 3.7; V4-A6): pragul pe document sau pe vehicul, codurile NC, domeniul si clasificarea operatiunii.</summary>
public sealed class ETransportEvaluatorTests
{
    private static readonly DateOnly Today = new(2026, 12, 4);

    private static ETransportRuleDto Rule(int id, byte scope, string? prefixes, decimal kg, decimal value, byte basis, int? companyId = null,
        DateOnly? validTo = null) =>
        new(id, companyId, "R" + id, "Regula " + id, scope, prefixes, kg, value, basis, Today.AddYears(-1), validTo, true, companyId is null, []);

    private static ETransportGoods Goods(long note, string? cn, decimal kg, decimal value) => new(note, cn, kg, value);

    [Fact]
    [Trait("Criteriu", "02.03-V4-A6")]
    public void The_vehicle_load_decides_a_vehicle_rule_so_both_notes_of_the_truck_need_a_uit_and_a_note_alone_does_not()
    {
        var rules = new[] { Rule(1, 1, "22", 500m, 0m, basis: 1) };
        var first = new[] { Goods(1, "2201 10 11", 330m, 900m) };
        var truck = new[] { Goods(1, "2201 10 11", 330m, 900m), Goods(2, "2202 10 00", 1070.16m, 3100m) };

        Assert.Equal(1, ETransportEvaluator.Evaluate(rules, 1, Today, first, truck)?.Id);
        Assert.Equal(1, ETransportEvaluator.Evaluate(rules, 1, Today, [Goods(2, "2202 10 00", 1070.16m, 3100m)], truck)?.Id);
        Assert.Null(ETransportEvaluator.Evaluate(rules, 1, Today, first, null));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V4-A6")]
    public void A_document_rule_needs_a_matching_cn_code_and_a_threshold_above_the_limit()
    {
        var rules = new[] { Rule(1, 1, "0701;0702", 500m, 10000m, basis: 2) };

        Assert.Null(ETransportEvaluator.Evaluate(rules, 1, Today, [Goods(1, "2201", 900m, 20000m)], null));
        Assert.Null(ETransportEvaluator.Evaluate(rules, 1, Today, [Goods(1, "0701", 500m, 10000m)], null));
        Assert.Equal(1, ETransportEvaluator.Evaluate(rules, 1, Today, [Goods(1, "0701", 500.01m, 0m)], null)?.Id);
        Assert.Equal(1, ETransportEvaluator.Evaluate(rules, 1, Today, [Goods(1, "0702 00", 10m, 10000.01m)], null)?.Id);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V4-A6")]
    public void Every_intra_eu_shipment_is_declared_and_the_company_rule_comes_before_the_system_rule()
    {
        var rules = new[] { Rule(1, 2, null, 0m, 0m, basis: 2), Rule(2, 1, null, 2500m, 0m, basis: 2), Rule(3, 1, null, 100m, 0m, basis: 2, companyId: 7),
            Rule(4, 1, null, 0m, 0m, basis: 2, validTo: Today.AddDays(-1)) };

        Assert.Equal(1, ETransportEvaluator.Evaluate(rules, ETransportEvaluator.ScopeOf("HU", true), Today, [Goods(1, null, 1m, 1m)], null)?.Id);
        Assert.Equal(3, ETransportEvaluator.Evaluate(rules, ETransportEvaluator.ScopeOf("ro", false), Today, [Goods(1, null, 3000m, 1m)], null)?.Id);
        Assert.Null(ETransportEvaluator.Evaluate(rules, ETransportEvaluator.ScopeOf("RO", false), Today, [Goods(1, null, 50m, 1m)], null));
        Assert.Null(ETransportEvaluator.Evaluate(rules, ETransportEvaluator.ScopeOf("RS", false), Today, [Goods(1, null, 50m, 1m)], null));
    }

    [Theory]
    [InlineData(null, false, false, "30", "101")]
    [InlineData("RO", false, true, "30", "705")]
    [InlineData("DE", true, false, "20", "101")]
    [InlineData("TR", false, false, "50", "9999")]
    public void The_operation_and_the_purpose_follow_the_destination_and_the_consignment(string? country, bool isEu, bool consignment, string operation,
        string purpose) =>
        Assert.Equal((operation, purpose), ETransportEvaluator.Classify(ETransportEvaluator.ScopeOf(country, isEu), consignment));
}
