using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.FixedAssets.Application.Operations;

namespace Erp.FixedAssets.Infrastructure.Operations;

/// <summary>Valorile de inventar ale formularelor M4 (fa.usp_Asset_BookGross).</summary>
public sealed class OperationFormStore(IDbSession session) : IOperationFormStore
{
    public async Task<IReadOnlyList<AssetBookGross>> BookGrossAsync(int companyId, IReadOnlyCollection<long> assetIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(assetIds);
        var rows = await session.Connection.QueryAsync<AssetBookGross>(session.Proc("fa.usp_Asset_BookGross",
            new { CompanyId = companyId, Assets = Tvp.Ids(assetIds, "fa.AssetIdList") }, ct)).ConfigureAwait(false);
        return [.. rows];
    }
}
