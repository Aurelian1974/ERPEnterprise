using Erp.Finance.Application.Reporting;

namespace Erp.Finance.Tests.Domain;

/// <summary>Potrivirea documentelor care explica o diferenta intra-grup (C5.4b).</summary>
public sealed class IntercompanyMatchingTests
{
    private static IntercompanyDocument Doc(byte side, long id, string? number, decimal amount, int day = 10) =>
        new(side, side == 1 ? "A" : "B", id, (int)id, new DateTime(2026, 1, day), number, null, amount);

    [Fact]
    public void Documents_with_the_same_number_and_amount_on_both_sides_are_matched_and_the_others_come_first()
    {
        var result = IntercompanyMatching.Match(
        [
            Doc(1, 1, "FV-100", 7500m), Doc(1, 2, "FV-101", 2500m, 12), Doc(2, 3, "fv-100 ", 7500m), Doc(2, 4, null, 100m, 11),
        ]);

        Assert.Equal([(2L, false), (4L, false), (1L, true), (3L, true)], result.Select(d => (d.EntryId, d.Matched)).OrderBy(d => d.Matched).ThenBy(d => d.EntryId));
        Assert.False(result[0].Matched);
        Assert.Equal("7500.00", result.Single(d => d.EntryId == 1).Amount);
    }

    [Fact]
    public void A_different_amount_or_a_second_document_with_the_same_number_stays_unmatched()
    {
        var result = IntercompanyMatching.Match([Doc(1, 1, "FV-1", 100m), Doc(1, 2, "FV-1", 100m), Doc(2, 3, "FV-1", 100m), Doc(2, 4, "FV-2", 50m), Doc(1, 5, "FV-2", 49m)]);

        Assert.Equal([2L, 4L, 5L], result.Where(d => !d.Matched).Select(d => d.EntryId).Order());
    }
}
