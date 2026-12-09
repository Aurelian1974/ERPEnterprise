using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Register;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Infrastructure.Register;

/// <summary>Registrul pentru alte module (02.15 M2 6): fa.usp_AssetRegister_Get si fa.usp_AssetBookValue_List.</summary>
public sealed class AssetRegisterQueries(IDbSession session) : IAssetRegisterQueries
{
    public Task<AssetSummaryDto?> GetAsync(int companyId, long assetId, CancellationToken ct) =>
        GetAsync(new { AssetId = assetId, CompanyId = companyId }, ct);

    public Task<AssetSummaryDto?> FindByInventoryNumberAsync(int companyId, string inventoryNumber, CancellationToken ct) =>
        GetAsync(new { CompanyId = companyId, InventoryNumber = inventoryNumber }, ct);

    public async Task<IReadOnlyList<AssetBookValueDto>> GetBookValuesAsync(int companyId, long assetId, DateOnly asOf, CancellationToken ct)
    {
        if (await GetAsync(companyId, assetId, ct).ConfigureAwait(false) is null)
        {
            return [];
        }

        var rows = await session.Connection.QueryAsync<BookValueRow>(new CommandDefinition("fa.usp_AssetBookValue_List",
            new { AssetId = assetId, AsOf = asOf.ToDateTime(TimeOnly.MinValue) }, session.Transaction, commandType: CommandType.StoredProcedure,
            cancellationToken: ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new AssetBookValueDto(r.BookCode, r.GrossValue, r.AccumulatedDepreciation, r.Impairment, r.RevaluationReserve,
            r.NetValue, r.RemainingMonths, r.IsSuspended))];
    }

    private sealed record BookValueRow(string BookCode, decimal IntakeValue, decimal ImprovementValue, decimal GrossValue, decimal AccumulatedDepreciation,
        decimal Impairment, decimal RevaluationReserve, decimal NetValue, short RemainingMonths, bool IsSuspended);

    private async Task<AssetSummaryDto?> GetAsync(object parameters, CancellationToken ct)
    {
        var row = await session.Connection.QuerySingleOrDefaultAsync<SummaryRow>(new CommandDefinition("fa.usp_AssetRegister_Get", parameters,
            session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
        return row is null
            ? null
            : new AssetSummaryDto(row.Id, row.CompanyId, row.InventoryNumber, row.Name, row.AssetGroupId, row.ClassificationId, row.Status,
                DateOnly.FromDateTime(row.IntakeDate), row.CommissioningDate is { } c ? DateOnly.FromDateTime(c) : null, row.LocationId,
                row.ResponsibleEmployeeId, row.CostCenterId, row.ParentAssetId);
    }

    private sealed record SummaryRow(long Id, int CompanyId, string? InventoryNumber, string Name, int AssetGroupId, int? ClassificationId, byte Status,
        DateTime IntakeDate, DateTime? CommissioningDate, int? LocationId, int? ResponsibleEmployeeId, int? CostCenterId, long? ParentAssetId);
}

/// <summary>Alocarea si rezervarea numerelor de inventar, in tranzactia documentului (02.15 M1 3.8).</summary>
public sealed class InventoryNumberStore(IDbSession session) : IInventoryNumberStore
{
    public async Task<IReadOnlyList<AllocatedInventoryNumber>> AssignAsync(int companyId, int userId, IReadOnlyCollection<long> assetIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(assetIds);
        var ids = new DataTable();
        ids.Columns.Add("Id", typeof(long));
        foreach (var id in assetIds.Distinct())
        {
            ids.Rows.Add(id);
        }

        var rows = await session.Connection.QueryAsync<AllocatedInventoryNumber>(new CommandDefinition("fa.usp_Asset_AssignInventoryNumbers",
            new { CompanyId = companyId, UserId = userId, AssetIds = ids.AsTableValuedParameter("core.BigIdList") }, session.Transaction,
            commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
        return [.. rows];
    }

    public Task ReserveAsync(int companyId, int userId, string inventoryNumber, long? excludeAssetId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(new CommandDefinition("fa.usp_InventoryNumber_Reserve",
            new { CompanyId = companyId, UserId = userId, InventoryNumber = inventoryNumber, ExcludeAssetId = excludeAssetId }, session.Transaction,
            commandType: CommandType.StoredProcedure, cancellationToken: ct));
}
