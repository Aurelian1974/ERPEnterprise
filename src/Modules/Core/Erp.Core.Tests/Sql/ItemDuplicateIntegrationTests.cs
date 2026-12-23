using Dapper;
using Erp.Core.Application;
using Erp.Core.Application.Items;
using Erp.Core.Application.Partners;
using Erp.Core.Contracts;
using Microsoft.Data.SqlClient;

namespace Erp.Core.Tests.Sql;

/// <summary>Unirea articolelor dublate pe SQL Server real (02.01, 3.6 punctul 7).</summary>
public sealed partial class UserIntegrationTests
{
    [Fact]
    [Trait("Criteriu", "02.01-3.6")]
    public async Task Duplicate_items_are_merged_with_their_barcodes()
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        var keep = await Send((await NewItem(Unique("DA"))) with { Name = $"Cablu Omega {tag} 2,5" });
        var remove = await Send((await NewItem(Unique("DB"))) with { Name = $"CABLU OMEGA {tag} 2.5" });
        var barcode = "2" + Random.Shared.NextInt64(10_000_000_000, 99_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        await Send(new SaveItemBarcode(null, remove.Id, barcode, 4, null, true, null));

        Assert.Contains(await Send(new FindDuplicates(DuplicateEntity.Item)), p => p.FirstId == keep.Id && p.SecondId == remove.Id && p.Reasons == "Name");
        await Send(new MergeItems(keep.Id, remove.Id));
        Assert.Contains((await Send(new GetItem(keep.Id))).Barcodes, b => b.Barcode == barcode);
        Assert.False((await Send(new GetItem(remove.Id))).IsActive);
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.6")]
    [Trait("Criteriu", "R204")]
    public async Task Merging_items_moves_the_block_of_the_removed_one_onto_the_kept_one()
    {
        // R204: blocarea articolului unit trece pe cel pastrat, ca la parteneri (R149), si ajunge in auditul unirii.
        var tag = Guid.NewGuid().ToString("N")[..6];
        var keep = await Send((await NewItem(Unique("DB"))) with { Name = $"Garnitura Sigma {tag} A" });
        var remove = await Send((await NewItem(Unique("DB"))) with { Name = $"Garnitura Sigma {tag} B" });
        await Send(new SetItemBlock(keep.Id, BlockFlags.Purchases, "Furnizor retras", null));
        await Send(new SetItemBlock(remove.Id, BlockFlags.Sales, "Rechemare de produs", null));
        var before = await Send(new GetItemBlock(keep.Id));

        await Send(new MergeItems(keep.Id, remove.Id));
        var state = await Send(new GetItemBlock(keep.Id));
        Assert.Equal((BlockFlags.ItemAll, "Furnizor retras; Rechemare de produs", before.BlockedAt), (state.BlockedFor, state.Reason, state.BlockedAt));
        await using (var connection = new SqlConnection(database.ConnectionString))
        {
            var audit = await connection.QuerySingleAsync<(int BlockedFor, string Reason)>("""
                SELECT CAST(JSON_VALUE(Changes, '$.blockedFor') AS int), JSON_VALUE(Changes, '$.blockReason') FROM core.AuditEntry
                WHERE EntityType = N'Core.Item' AND EntityId = @Id AND Action = N'Core.Duplicate.Merge';
                """, new { keep.Id });
            Assert.Equal((3, "Furnizor retras; Rechemare de produs"), audit);
        }

        // Blocarea nu se mai salveaza pe articolul unit.
        var onMerged = await Assert.ThrowsAsync<ErpException>(() => Send(new SetItemBlock(remove.Id, 0, null, null)));
        Assert.Equal("CORE_INVALID_REFERENCE", onMerged.Code);

        async Task<string> MergeAudit(int keepId)
        {
            await using var connection = new SqlConnection(database.ConnectionString);
            return await connection.QuerySingleAsync<string>(
                "SELECT Changes FROM core.AuditEntry WHERE EntityType = N'Core.Item' AND EntityId = @keepId AND Action = N'Core.Duplicate.Merge';", new { keepId });
        }

        async Task SetBlockedAt(int itemId)
        {
            await using var connection = new SqlConnection(database.ConnectionString);
            await connection.ExecuteAsync("UPDATE core.ItemBlock SET BlockedAt = '2026-01-15T08:30:00' WHERE ItemId = @itemId;", new { itemId });
        }

        // Pastratul fara rand de blocare ia masca, motivul si data celui unit (ramura INSERT); blocarea ajunge in audit.
        keep = await Send((await NewItem(Unique("DB"))) with { Name = $"Garnitura Sigma {tag} C" });
        remove = await Send((await NewItem(Unique("DB"))) with { Name = $"Garnitura Sigma {tag} D" });
        await Send(new SetItemBlock(remove.Id, BlockFlags.Sales, "Rechemare de produs", null));
        await SetBlockedAt(remove.Id);
        await Send(new MergeItems(keep.Id, remove.Id));
        state = await Send(new GetItemBlock(keep.Id));
        Assert.Equal((BlockFlags.Sales, "Rechemare de produs", (DateTime?)new DateTime(2026, 1, 15, 8, 30, 0, DateTimeKind.Utc)), (state.BlockedFor, state.Reason, state.BlockedAt));
        var insertAudit = await MergeAudit(keep.Id);
        Assert.Contains($"\"mergedFrom\":{remove.Id}", insertAudit, StringComparison.Ordinal);
        Assert.Contains("\"blockedFor\":1", insertAudit, StringComparison.Ordinal);

        // Pastratul deblocat (rand cu BlockedFor = 0) ia blocarea celui unit, cu motivul si data ei.
        keep = await Send((await NewItem(Unique("DB"))) with { Name = $"Garnitura Sigma {tag} E" });
        remove = await Send((await NewItem(Unique("DB"))) with { Name = $"Garnitura Sigma {tag} F" });
        var first = await Send(new SetItemBlock(keep.Id, BlockFlags.Sales, "Vechi", null));
        await Send(new SetItemBlock(keep.Id, 0, null, first.RowVersion));
        await Send(new SetItemBlock(remove.Id, BlockFlags.Purchases, "Furnizor retras", null));
        await SetBlockedAt(remove.Id);
        await Send(new MergeItems(keep.Id, remove.Id));
        state = await Send(new GetItemBlock(keep.Id));
        Assert.Equal((BlockFlags.Purchases, "Furnizor retras", (DateTime?)new DateTime(2026, 1, 15, 8, 30, 0, DateTimeKind.Utc)), (state.BlockedFor, state.Reason, state.BlockedAt));

        // Cel unit nu aduce niciun scop nou: randul pastratului ramane neatins, iar auditul unirii nu pomeneste blocarea.
        keep = await Send((await NewItem(Unique("DB"))) with { Name = $"Garnitura Sigma {tag} G" });
        remove = await Send((await NewItem(Unique("DB"))) with { Name = $"Garnitura Sigma {tag} H" });
        await Send(new SetItemBlock(keep.Id, BlockFlags.ItemAll, "Al pastratului", null));
        await Send(new SetItemBlock(remove.Id, BlockFlags.Sales, "Al eliminatului", null));
        before = await Send(new GetItemBlock(keep.Id));
        await Send(new MergeItems(keep.Id, remove.Id));
        state = await Send(new GetItemBlock(keep.Id));
        Assert.Equal((BlockFlags.ItemAll, "Al pastratului"), (state.BlockedFor, state.Reason));
        Assert.Equal(before.RowVersion, state.RowVersion);
        Assert.DoesNotContain("blockedFor", await MergeAudit(keep.Id), StringComparison.Ordinal);
    }
}
