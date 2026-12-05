using System.Data;
using Dapper;
using Erp.Core.Application.Items;
using Erp.Core.Contracts;

namespace Erp.Core.Infrastructure.Items;

/// <summary>Sarbatorile legale, codurile UN/ECE si CPV prin procedurile core.usp_* (NET-06); calendarul zilelor lucratoare pentru celelalte module.</summary>
public sealed class EInvoiceNomenclatureStore(IDbSession session) : IEInvoiceNomenclatureStore, IWorkingCalendar
{
    public async Task<IReadOnlyList<PublicHolidayDto>> ListHolidaysAsync(DateOnly from, DateOnly to, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<HolidayRow>(Command("core.usp_PublicHoliday_List",
                new { From = from.ToDateTime(TimeOnly.MinValue), To = to.ToDateTime(TimeOnly.MinValue) }, ct)).ConfigureAwait(false))
            .Select(r => new PublicHolidayDto(DateOnly.FromDateTime(r.HolidayDate), r.Name))];

    public async Task<IReadOnlySet<DateOnly>> GetHolidaysAsync(DateOnly from, DateOnly to, CancellationToken ct) =>
        (await ListHolidaysAsync(from, to, ct).ConfigureAwait(false)).Select(h => h.HolidayDate).ToHashSet();

    public Task SaveHolidayAsync(DateOnly date, string name, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("core.usp_PublicHoliday_Save", new { HolidayDate = date.ToDateTime(TimeOnly.MinValue), Name = name, UserId = userId }, ct));

    public Task DeleteHolidayAsync(DateOnly date, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("core.usp_PublicHoliday_Delete", new { HolidayDate = date.ToDateTime(TimeOnly.MinValue) }, ct));

    public async Task<IReadOnlyList<UneceUnitDto>> SearchUnitsAsync(string? query, bool onlyCommon, int top, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<UneceUnitDto>(Command("core.usp_UneceUnit_Search", new { Query = query, OnlyCommon = onlyCommon, Top = top }, ct))
            .ConfigureAwait(false)];

    public async Task<IReadOnlyList<CpvCodeDto>> SearchCpvAsync(string? query, int top, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<CpvCodeDto>(Command("core.usp_CpvCode_Search", new { Query = query, Top = top }, ct)).ConfigureAwait(false)];

    public Task SetItemCpvAsync(int itemId, string? cpvCode, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("core.usp_Item_SetCpvCode", new { ItemId = itemId, CpvCode = cpvCode, UserId = userId }, ct));

    private CommandDefinition Command(string procedure, object? parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, null, CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record HolidayRow(DateTime HolidayDate, string Name);
}
