using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Operations;

namespace Erp.FixedAssets.Infrastructure.Operations;

/// <summary>Valorile de inventar ale formularelor M4 (fa.usp_Asset_BookGross).</summary>
public sealed class OperationFormStore(IDbSession session) : IOperationFormStore
{
    public async Task<IReadOnlyList<AssetBookGross>> BookGrossAsync(int companyId, IReadOnlyCollection<long> assetIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(assetIds);
        var table = new DataTable();
        table.Columns.Add("Id", typeof(long));
        foreach (var id in assetIds.Distinct())
        {
            table.Rows.Add(id);
        }

        var rows = await session.Connection.QueryAsync<AssetBookGross>(new CommandDefinition("fa.usp_Asset_BookGross",
            new { CompanyId = companyId, Assets = table.AsTableValuedParameter("fa.AssetIdList") }, session.Transaction,
            commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
        return [.. rows];
    }
}
