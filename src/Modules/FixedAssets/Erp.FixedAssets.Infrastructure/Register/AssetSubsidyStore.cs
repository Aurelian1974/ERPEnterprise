using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Register;

namespace Erp.FixedAssets.Infrastructure.Register;

/// <summary>Subventiile pe fisa (fa.usp_AssetSubsidy_Add, _Delete, _List; raspunsul 14), in tranzactia sesiunii.</summary>
public sealed class AssetSubsidyStore(IDbSession session) : IAssetSubsidyStore
{
    public Task<long> AddAsync(int companyId, int userId, long assetId, string account, decimal amount, DateOnly grantDate, string documentRef, string? notes,
        CancellationToken ct) =>
        session.Connection.QuerySingleAsync<long>(Command("fa.usp_AssetSubsidy_Add", new
        {
            CompanyId = companyId, UserId = userId, AssetId = assetId, SubsidyAccount = account, Amount = amount,
            GrantDate = grantDate.ToDateTime(TimeOnly.MinValue), DocumentRef = documentRef, Notes = notes,
        }, ct));

    public Task<long> DeleteAsync(int companyId, long id, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<long>(Command("fa.usp_AssetSubsidy_Delete", new { CompanyId = companyId, Id = id }, ct));

    public async Task<(IReadOnlyList<AssetSubsidyRow> Rows, decimal Remaining)> ListAsync(int companyId, long assetId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_AssetSubsidy_List", new { CompanyId = companyId, AssetId = assetId }, ct))
            .ConfigureAwait(false);
        var rows = (await grid.ReadAsync<AssetSubsidyRow>().ConfigureAwait(false)).ToList();
        var remaining = await grid.ReadSingleAsync<decimal>().ConfigureAwait(false);
        return (rows, remaining);
    }

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);
}
