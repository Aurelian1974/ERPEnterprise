using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.InUse;

namespace Erp.FixedAssets.Infrastructure.InUse;

/// <summary>Bunurile tertilor (fa.usp_ThirdPartyAsset_*; pasul M6.7).</summary>
public sealed class ThirdPartyAssetStore(IDbSession session) : IThirdPartyAssetStore
{
    public async Task<IReadOnlyList<ThirdPartyAssetData>> ListAsync(int companyId, byte? status, int? ownerPartnerId, int? employeeId, DateOnly? expiringBy,
        long? id, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<Row>(Command("fa.usp_ThirdPartyAsset_List", new
        {
            CompanyId = companyId, Status = status, OwnerPartnerId = ownerPartnerId, EmployeeId = employeeId, ExpiringBy = Day(expiringBy), Id = id,
        }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new ThirdPartyAssetData(r.Id, r.Kind, r.OffBalanceAccountCode, r.InventoryNumber, r.Name, r.OwnerPartnerId, r.OwnerName,
            r.ContractNumber, Date(r.ContractStart), Date(r.ContractEnd), r.DeclaredValue, r.LocationId, r.LocationName, r.EmployeeId, r.EmployeeName,
            DateOnly.FromDateTime(r.ReceivedOn), Date(r.ReturnedOn), r.Status, r.Notes, r.RowVersion))];
    }

    public async Task<(SavedThirdPartyAsset Saved, bool IsNew)> SaveAsync(int companyId, int userId, ThirdPartyAssetRecord record, CancellationToken ct)
    {
        var row = await session.Connection.QuerySingleAsync<SavedRow>(Command("fa.usp_ThirdPartyAsset_Save", new
        {
            CompanyId = companyId, UserId = userId, record.Id, record.Kind, record.InventoryNumber, record.Name, record.OwnerPartnerId, record.ContractNumber,
            ContractStart = Day(record.ContractStart), ContractEnd = Day(record.ContractEnd), record.DeclaredValue, record.LocationId, record.EmployeeId,
            ReceivedOn = Day(record.ReceivedOn), record.Notes, record.RowVersion, record.AllocateNumber,
        }, ct)).ConfigureAwait(false);
        return (new SavedThirdPartyAsset(row.Id, row.RowVersion), row.IsNew);
    }

    public Task<byte[]> CloseAsync(int companyId, int userId, long id, byte status, DateOnly? returnedOn, byte[] rowVersion, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("fa.usp_ThirdPartyAsset_Close", new
        {
            CompanyId = companyId, UserId = userId, Id = id, Status = status, ReturnedOn = Day(returnedOn), RowVersion = rowVersion,
        }, ct));

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private static DateTime? Day(DateOnly? d) => d?.ToDateTime(TimeOnly.MinValue);

    private static DateOnly? Date(DateTime? d) => d is { } v ? DateOnly.FromDateTime(v) : null;

    private sealed record Row(long Id, byte Kind, string OffBalanceAccountCode, string? InventoryNumber, string Name, int OwnerPartnerId, string OwnerName,
        string? ContractNumber, DateTime? ContractStart, DateTime? ContractEnd, decimal DeclaredValue, int LocationId, string LocationName, int? EmployeeId,
        string? EmployeeName, DateTime ReceivedOn, DateTime? ReturnedOn, byte Status, string? Notes, byte[] RowVersion);

    private sealed record SavedRow(long Id, byte[] RowVersion, bool IsNew);
}
