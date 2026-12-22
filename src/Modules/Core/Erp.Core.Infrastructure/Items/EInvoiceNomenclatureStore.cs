using Dapper;
using Erp.Core.Application.Items;
using Erp.Core.Contracts;
using Erp.Data;

namespace Erp.Core.Infrastructure.Items;

/// <summary>Sarbatorile legale, codurile UN/ECE si CPV prin procedurile core.usp_* (NET-06); calendarul zilelor lucratoare pentru celelalte module.</summary>
public sealed class EInvoiceNomenclatureStore(IDbSession session) : IEInvoiceNomenclatureStore, IWorkingCalendar
{
    public async Task<IReadOnlyList<PublicHolidayDto>> ListHolidaysAsync(DateOnly from, DateOnly to, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<HolidayRow>(session.Proc("core.usp_PublicHoliday_List",
                new { From = from, To = to }, ct)).ConfigureAwait(false))
            .Select(r => new PublicHolidayDto(r.HolidayDate, r.Name))];

    public async Task<IReadOnlySet<DateOnly>> GetHolidaysAsync(DateOnly from, DateOnly to, CancellationToken ct) =>
        (await ListHolidaysAsync(from, to, ct).ConfigureAwait(false)).Select(h => h.HolidayDate).ToHashSet();

    public Task SaveHolidayAsync(DateOnly date, string name, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("core.usp_PublicHoliday_Save", new { HolidayDate = date, Name = name, UserId = userId }, ct));

    public Task DeleteHolidayAsync(DateOnly date, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("core.usp_PublicHoliday_Delete", new { HolidayDate = date }, ct));

    public async Task<IReadOnlyList<UneceUnitDto>> SearchUnitsAsync(string? query, bool onlyCommon, int top, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<UneceUnitDto>(session.Proc("core.usp_UneceUnit_Search", new { Query = query, OnlyCommon = onlyCommon, Top = top }, ct))
            .ConfigureAwait(false)];

    public async Task<IReadOnlyList<CpvCodeDto>> SearchCpvAsync(string? query, int top, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<CpvCodeDto>(session.Proc("core.usp_CpvCode_Search", new { Query = query, Top = top }, ct)).ConfigureAwait(false)];

    public Task SetItemCpvAsync(int itemId, string? cpvCode, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("core.usp_Item_SetCpvCode", new { ItemId = itemId, CpvCode = cpvCode, UserId = userId }, ct));

    private sealed record HolidayRow(DateOnly HolidayDate, string Name);
}
