using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Contracts;
using Erp.Purchasing.Contracts;

namespace Erp.FixedAssets.Infrastructure.Configuration;

/// <summary>Profilurile de imobilizare ale articolelor (fa.usp_ItemAssetProfile_*, 02.15 M2.4b).</summary>
public sealed class ItemAssetProfileStore(IDbSession session) : IItemAssetProfileStore
{
    public async Task<IReadOnlyList<ItemAssetProfileDto>> ListAsync(int companyId, IReadOnlyCollection<int>? itemIds, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<ItemAssetProfileDto>(new CommandDefinition("fa.usp_ItemAssetProfile_List",
            new { CompanyId = companyId, ItemIds = itemIds is null ? null : JsonSerializer.Serialize(itemIds) }, session.Transaction,
            commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false)];

    public Task SaveAsync(int companyId, int userId, int itemId, int? assetGroupId, int? classificationId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(new CommandDefinition("fa.usp_ItemAssetProfile_Save",
            new { CompanyId = companyId, UserId = userId, ItemId = itemId, AssetGroupId = assetGroupId, ClassificationId = classificationId }, session.Transaction,
            commandType: CommandType.StoredProcedure, cancellationToken: ct));
}

/// <summary>
/// Propunerea NonStockAssetKind pentru Achizitii (02.15 M2.4b, M1 6): numai articolele cu profil de imobilizare; incadrarea dupa prag o da IAssetThresholdPolicy pe
/// grupa profilului: mijloc fix = 1, investitie in curs = 2 (doar cu proiect), altfel 0 (obiect de inventar sau cheltuiala, linie obisnuita).
/// </summary>
public sealed class AssetLineKindProposer(IItemAssetProfileStore profiles, IAssetThresholdPolicy thresholds) : IAssetLineKindProposer
{
    public async Task<byte> ProposeAsync(int companyId, DateOnly date, int itemId, decimal unitValueRon, int? projectId, CancellationToken ct)
    {
        var profile = (await profiles.ListAsync(companyId, [itemId], ct).ConfigureAwait(false)).FirstOrDefault();
        if (profile is null)
        {
            return 0;
        }

        var proposal = await thresholds.ProposeAsync(new AssetClassificationRequestDto(companyId, date, itemId, null, unitValueRon, 1m, null, profile.AssetGroupId), ct)
            .ConfigureAwait(false);
        return proposal.Kind switch
        {
            AssetProposalKind.FixedAsset when proposal.AssetGroupId is not null => 1,
            AssetProposalKind.Construction when projectId is not null => 2,
            _ => 0,
        };
    }
}
