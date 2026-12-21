using System.Data;
using System.Globalization;
using Dapper;
using Erp.Core.Application.Organization;
using Erp.Core.Application.Partners;
using Erp.Core.Contracts;
using Erp.Data;

namespace Erp.Core.Infrastructure.Partners;

/// <summary>Blocarile partenerilor si articolelor (core.usp_PartnerBlock_*, usp_ItemBlock_*, NET-06).</summary>
public sealed class MasterDataBlockStore(IDbSession session) : IMasterDataBlockStore
{
    public async Task<PartnerBlockDto?> GetPartnerAsync(int partnerId, CancellationToken ct)
    {
        var row = await session.Connection.QuerySingleOrDefaultAsync<PartnerRow>(session.Proc("core.usp_PartnerBlock_Get",
            new { PartnerId = partnerId }, ct)).ConfigureAwait(false);
        return row is null ? null : new PartnerBlockDto(row.BlockedFor, row.Reason, Utc(row.BlockedAt), row.BlockedByName, row.BlockRowVersion);
    }

    public async Task<ItemBlockDto?> GetItemAsync(int itemId, CancellationToken ct)
    {
        var row = await session.Connection.QuerySingleOrDefaultAsync<ItemRow>(session.Proc("core.usp_ItemBlock_Get", new { ItemId = itemId }, ct))
            .ConfigureAwait(false);
        return row is null ? null : new ItemBlockDto(row.BlockedFor, row.Reason, Utc(row.BlockedAt), row.BlockedByName, row.RowVersion);
    }

    public Task<SavedEntity> SavePartnerBlockAsync(int partnerId, byte blockedFor, string? reason, byte[]? rowVersion, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SavedEntity>(session.Proc("core.usp_PartnerBlock_Save", new
        {
            PartnerId = partnerId, BlockedFor = blockedFor, Reason = reason, RowVersion = rowVersion, UserId = userId,
        }, ct));

    public Task<SavedEntity> SaveItemBlockAsync(int itemId, byte blockedFor, string? reason, byte[]? rowVersion, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SavedEntity>(session.Proc("core.usp_ItemBlock_Save", new
        {
            ItemId = itemId, BlockedFor = blockedFor, Reason = reason, RowVersion = rowVersion, UserId = userId,
        }, ct));

    public Task<BlockState?> GetItemStateAsync(int itemId, CancellationToken ct) =>
        session.Connection.QuerySingleOrDefaultAsync<BlockState>(session.Proc("core.usp_MasterDataBlock_Check", new { ItemId = itemId }, ct));

    public async Task<IReadOnlyList<BlockedPartner>> ListBlockedPartnersAsync(IReadOnlyCollection<int> partnerIds, byte purpose, CancellationToken ct)
    {
        return (await session.Connection.QueryAsync<BlockedPartner>(session.Proc("core.usp_PartnerBlock_ListBlocked",
            new { PartnerIds = Tvp.Ids(partnerIds, "core.IdList"), Purpose = purpose }, ct)).ConfigureAwait(false)).ToList();
    }

    private static DateTime? Utc(DateTime? value) => value is { } v ? DateTime.SpecifyKind(v, DateTimeKind.Utc) : null;

    private sealed record PartnerRow(byte BlockedFor, string? Reason, DateTime? BlockedAt, string? BlockedByName, byte[]? BlockRowVersion);

    private sealed record ItemRow(byte BlockedFor, string? Reason, DateTime? BlockedAt, string? BlockedByName, byte[]? RowVersion);
}
