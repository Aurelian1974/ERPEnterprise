using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.FixedAssets.Domain;

namespace Erp.FixedAssets.Infrastructure.Configuration;

/// <summary>
/// Conturile grupelor de mijloace fixe pe cheile C2 (02.15 M1 3.9), pentru lantul override → grupa → rol → implicit din Finante: FixedAsset =
/// contul de imobilizare (si ConstructionInProgress pentru grupele de investitii in curs), AccumulatedDepreciation, DepreciationExpense,
/// ImpairmentAllowance, RevaluationReserve.
/// </summary>
public sealed class AssetGroupAccountSource(IDbSession session) : IAssetGroupAccountSource
{
    public async Task<IReadOnlyDictionary<(int AssetGroupId, string Key), string>> GetAccountsAsync(int companyId, IReadOnlyCollection<int> assetGroupIds,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(assetGroupIds);
        var rows = await session.Connection.QueryAsync<GroupAccountRow>(new CommandDefinition("fa.usp_AssetGroupAccount_List", new { CompanyId = companyId },
            session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
        var wanted = assetGroupIds.ToHashSet();
        var accounts = new Dictionary<(int, string), string>();
        foreach (var g in rows.Where(r => wanted.Contains(r.Id)))
        {
            Add(accounts, g.Id, AssetAccountKeys.FixedAsset, g.AssetAccountCode);
            if (g.Nature == (byte)AssetNature.Construction)
            {
                Add(accounts, g.Id, AssetAccountKeys.ConstructionInProgress, g.AssetAccountCode);
            }

            Add(accounts, g.Id, AssetAccountKeys.AccumulatedDepreciation, g.DepreciationAccountCode);
            Add(accounts, g.Id, AssetAccountKeys.DepreciationExpense, g.DepreciationExpenseAccountCode);
            Add(accounts, g.Id, AssetAccountKeys.ImpairmentAllowance, g.ImpairmentAccountCode);
            Add(accounts, g.Id, AssetAccountKeys.RevaluationReserve, g.RevaluationReserveAccountCode);
        }

        return accounts;
    }

    private static void Add(Dictionary<(int, string), string> accounts, int groupId, string key, string? code)
    {
        if (!string.IsNullOrWhiteSpace(code))
        {
            accounts[(groupId, key)] = code;
        }
    }

    private sealed record GroupAccountRow(int Id, byte Nature, string AssetAccountCode, string? DepreciationAccountCode, string? DepreciationExpenseAccountCode,
        string? ImpairmentAccountCode, string? RevaluationReserveAccountCode);
}
