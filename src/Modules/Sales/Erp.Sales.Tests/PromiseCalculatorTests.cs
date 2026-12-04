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
}
