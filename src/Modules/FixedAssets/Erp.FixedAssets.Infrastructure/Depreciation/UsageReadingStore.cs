using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.FixedAssets.Application.Depreciation;

namespace Erp.FixedAssets.Infrastructure.Depreciation;

/// <summary>Citirile pentru unitati produse (fa.usp_AssetUsageReading_Save, _Month), in tranzactia sesiunii.</summary>
public sealed class UsageReadingStore(IDbSession session) : IUsageReadingStore
{
    public async Task<IReadOnlyList<long>> SaveAsync(int companyId, int userId, UsageReadingSource source, IReadOnlyList<UsageReadingInput> readings,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(readings);
        var table = Tvp.Create(("RowNo", typeof(int)), ("AssetId", typeof(long)), ("InventoryNumber", typeof(string)),
            ("PeriodMonth", typeof(DateTime)), ("Units", typeof(decimal)), ("MeterValue", typeof(decimal)));
        var rowNo = 0;
        foreach (var r in readings)
        {
            table.AddRow(++rowNo, r.AssetId is { } id ? id : null, r.InventoryNumber, r.PeriodMonth.ToDateTime(TimeOnly.MinValue),
                r.Units, r.MeterValue is { } m ? m : null);
        }

        return [.. await session.Connection.QueryAsync<long>(session.Proc("fa.usp_AssetUsageReading_Save", new
        {
            CompanyId = companyId, UserId = userId, Source = (byte)source, Readings = table.AsTableValuedParameter("fa.AssetUsageReadingList"),
        }, ct)).ConfigureAwait(false)];
    }

    public async Task<IReadOnlyList<UsageReadingRecord>> MonthAsync(int companyId, DateOnly periodMonth, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<UsageReadingRecord>(session.Proc("fa.usp_AssetUsageReading_Month", new
        {
            CompanyId = companyId, PeriodMonth = periodMonth.ToDateTime(TimeOnly.MinValue),
        }, ct)).ConfigureAwait(false)];
}
