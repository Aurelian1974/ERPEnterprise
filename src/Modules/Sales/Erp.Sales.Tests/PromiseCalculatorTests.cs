using Erp.Core.Contracts;
using Erp.Sales.Application.Orders;

namespace Erp.Sales.Tests;

/// <summary>Data promisa din disponibilul proiectat (02.03, V3 3.9 regula 7; V3-A8).</summary>
public sealed class PromiseCalculatorTests
{
    private static readonly DateOnly Today = new(2026, 12, 4);

    private static List<ProjectedAvailabilityDto> Projection(params decimal[] projected) =>
        [.. projected.Select((p, i) => new ProjectedAvailabilityDto(Today.AddDays(i), 0m, 0m, p))];

    [Fact]
    [Trait("Criteriu", "02.03-V3-A8")]
    public void The_promise_is_the_first_covering_day_plus_the_pick_lead_time_and_never_before_the_request()
    {
        // Disponibil 50 pana in ziua 5, cand intra o receptie de 100: 120 cerute pe ziua 3 se acopera abia in ziua 5 → promis ziua 6.
        var days = Projection(50, 50, 50, 50, 50, 150, 150, 150, 150, 150);
        var result = PromiseCalculator.Calculate(days, 0m, [(Today.AddDays(3), 120m)], pickLeadDays: 1, Today);
        Assert.Equal(Today.AddDays(6), result[0]);

        // 30 cerute pe ziua 3: acoperit din ziua 2 (3 − 1), promis la data ceruta.
        Assert.Equal(Today.AddDays(3), PromiseCalculator.Calculate(days, 0m, [(Today.AddDays(3), 30m)], 1, Today)[0]);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V3-A8")]
    public void Schedules_consume_the_projection_cumulatively_and_an_uncovered_one_has_no_promise()
    {
        var days = Projection(100, 100, 100, 100, 160, 160);
        // 60 pe ziua 1 si 60 pe ziua 2: a doua livrare cere 120 cumulat, acoperite din ziua 4 → promis ziua 5. A treia (500) nu se acopera in orizont.
        var result = PromiseCalculator.Calculate(days, 0m, [(Today.AddDays(2), 60m), (Today.AddDays(1), 60m), (Today.AddDays(3), 500m)], 1, Today);
        Assert.Equal([Today.AddDays(5), Today.AddDays(1), null], result);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V3-A8")]
    public void The_lines_own_part_already_in_the_projection_is_added_back_at_revision()
    {
        // Proiectatul scade deja cele 80 ale liniei (rezervate): fara partea proprie, 80 nu s-ar acoperi in zilele 0–2.
        var days = Projection(20, 20, 20, 120);
        Assert.Equal(Today.AddDays(4), PromiseCalculator.Calculate(days, 0m, [(Today, 80m)], 1, Today)[0]);
        Assert.Equal(Today.AddDays(1), PromiseCalculator.Calculate(days, 80m, [(Today, 80m)], 1, Today)[0]);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V3-A8")]
    public void The_split_proposal_ships_what_is_available_on_the_requested_day_and_the_rest_when_covered()
    {
        // Macheta v3-06 (CEAI05, CV 4452): 1.150 disponibile pana la intrarea confirmata din 10.12; 3.200 cerute pe 08.12 se acopera pe 10.12 → promis 11.12.
        var days = Projection(1150, 1150, 1150, 1150, 1150, 1150, 5950, 5950, 10750);
        var requested = Today.AddDays(4);
        List<(DateOnly, decimal)> schedules = [(requested, 3200m)];
        var covered = PromiseCalculator.Calculate(days, 0m, schedules, 1, Today)[0];
        var available = PromiseCalculator.AvailableAtRequested(days, 0m, schedules, 1, Today)[0];
        Assert.Equal((Today.AddDays(7), 1150m), (covered!.Value, available));
        Assert.Equal([(requested, 1150m), (Today.AddDays(7), 2050m)], PromiseCalculator.Split(requested, 3200m, 3200m, available, covered));

        // In baxuri de 6 buc (600 baxuri = 3.600 buc): 1.150 buc disponibile = 191 baxuri intregi la data ceruta, restul de 409 la acoperire.
        Assert.Equal([(requested, 191m), (Today.AddDays(7), 409m)], PromiseCalculator.Split(requested, 600m, 3600m, 1150m, covered));
    }

    [Fact]
    public void No_split_when_everything_or_nothing_is_available_or_when_coverage_is_not_later()
    {
        var requested = Today.AddDays(4);
        Assert.Empty(PromiseCalculator.Split(requested, 100m, 100m, 100m, requested.AddDays(2)));
        Assert.Empty(PromiseCalculator.Split(requested, 100m, 100m, 0m, requested.AddDays(2)));
        Assert.Empty(PromiseCalculator.Split(requested, 100m, 100m, 40m, null));
        Assert.Empty(PromiseCalculator.Split(requested, 100m, 100m, 40m, requested));
    }

    [Fact]
    public void Later_schedules_get_only_what_the_earlier_ones_leave()
    {
        var days = Projection(100, 100, 100, 100, 100);
        var available = PromiseCalculator.AvailableAtRequested(days, 0m, [(Today.AddDays(3), 60m), (Today.AddDays(1), 70m)], 1, Today);
        Assert.Equal([30m, 70m], available);
    }

    [Fact]
    public void The_risk_date_is_the_coverage_after_the_promise_or_the_day_after_the_horizon()
    {
        var promised = Today.AddDays(5);
        var beyond = PromiseRisk.Beyond(Today, 60);
        Assert.Equal(Today.AddDays(61), beyond);
        Assert.Null(PromiseRisk.Of(promised, promised, beyond));
        Assert.Null(PromiseRisk.Of(promised, Today.AddDays(2), beyond));
        Assert.Equal(Today.AddDays(8), PromiseRisk.Of(promised, Today.AddDays(8), beyond));
        Assert.Equal(beyond, PromiseRisk.Of(promised, null, beyond));
    }
}
