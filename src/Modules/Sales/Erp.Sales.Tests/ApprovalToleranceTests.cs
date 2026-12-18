using Erp.Sales.Application.Approvals;

namespace Erp.Sales.Tests;

/// <summary>
/// Revizia cere reaprobare numai peste valoarea aprobata plus toleranta (V3-A5): pragul e comparat exact, fara rotunjire (R108, pasul G63), deci o
/// valoare egala cu pragul nu cere, iar una cu un ban peste cere.
/// </summary>
public sealed class ApprovalToleranceTests
{
    [Theory]
    [Trait("Criteriu", "02.03-V3-A5")]
    [InlineData("144132.00", "153612.00", "0", false)]
    [InlineData("153612.00", "153612.00", "0", false)]
    [InlineData("153612.01", "153612.00", "0", true)]
    [InlineData("105.00", "100.00", "5", false)]
    [InlineData("105.01", "100.00", "5", true)]
    [InlineData("33.34", "33.33", "0.03", true)]
    [InlineData("33.33", "33.33", "0.03", false)]
    public void A_revision_needs_approval_only_above_the_approved_amount_plus_the_tolerance(string revised, string approved, string tolerancePct,
        bool expected)
    {
        static decimal D(string value) => decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(expected, ApprovalPlanner.OverTolerance(D(revised), D(approved), D(tolerancePct)));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V3-A5")]
    public void A_document_never_approved_is_always_over_the_tolerance() => Assert.True(ApprovalPlanner.OverTolerance(1m, null, 10m));
}
