using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.FixedAssets.Application.InUse;

namespace Erp.FixedAssets.Infrastructure.InUse;

/// <summary>Fisa obiectelor de inventar si confirmarea primirii (fa.usp_InUseSheet, fa.usp_InUseReceipt_Confirm, fa.usp_User_Employee; M6.5).</summary>
public sealed class InUseSheetStore(IDbSession session) : IInUseSheetStore
{
    public async Task<InUseSheetData> SheetAsync(int companyId, int? employeeId, int? locationId, DateOnly atDate, DateOnly? fromDate, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("fa.usp_InUseSheet", new
        {
            CompanyId = companyId, EmployeeId = employeeId, LocationId = locationId, AtDate = atDate,
            FromDate = fromDate,
        }, ct)).ConfigureAwait(false);
        var positions = (await grid.ReadAsync<InUseSheetPositionRow>().ConfigureAwait(false)).ToList();
        var movements = (await grid.ReadAsync<InUseSheetMovementRow>().ConfigureAwait(false)).ToList();
        var header = await grid.ReadSingleAsync<HeaderRow>().ConfigureAwait(false);
        return new InUseSheetData(header.EmployeeName, header.LocationName,
            [.. positions],
            [.. movements]);
    }

    public Task<int?> EmployeeOfUserAsync(int userId, CancellationToken ct) =>
        session.Connection.QuerySingleOrDefaultAsync<int?>(session.Proc("fa.usp_User_Employee", new { UserId = userId }, ct));

    public async Task<int> ConfirmAsync(int companyId, int userId, DateOnly atDate, IReadOnlyCollection<long> recordIds, CancellationToken ct)
    {
        return await session.Connection.QuerySingleAsync<int>(session.Proc("fa.usp_InUseReceipt_Confirm", new
        {
            CompanyId = companyId, UserId = userId, AtDate = atDate, Records = Tvp.Ids(recordIds, "fa.AssetIdList"),
        }, ct)).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<UnconfirmedReceiptDto>> UnconfirmedAsync(int companyId, DateOnly atDate, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<UnconfirmedReceiptDto>(session.Proc("fa.usp_InUseReceipt_Unconfirmed",
            new { CompanyId = companyId, AtDate = atDate }, ct)).ConfigureAwait(false))];

    private sealed record HeaderRow(string? EmployeeName, string? LocationName);
}
