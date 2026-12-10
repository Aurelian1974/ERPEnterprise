using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Depreciation;

namespace Erp.FixedAssets.Infrastructure.Depreciation;

/// <summary>Citirile pentru unitati produse (fa.usp_AssetUsageReading_Save, _Month), in tranzactia sesiunii.</summary>
public sealed class UsageReadingStore(IDbSession session) : IUsageReadingStore
{
    public async Task<IReadOnlyList<long>> SaveAsync(int companyId, int userId, UsageReadingSource source, IReadOnlyList<UsageReadingInput> readings,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(readings);
        var table = new DataTable();
        table.Columns.Add("RowNo", typeof(int));
        table.Columns.Add("AssetId", typeof(long));
        table.Columns.Add("InventoryNumber", typeof(string));
        table.Columns.Add("PeriodMonth", typeof(DateTime));
        table.Columns.Add("Units", typeof(decimal));
        table.Columns.Add("MeterValue", typeof(decimal));
        var rowNo = 0;
        foreach (var r in readings)
        {
            table.Rows.Add(++rowNo, r.AssetId is { } id ? id : DBNull.Value, (object?)r.InventoryNumber ?? DBNull.Value, r.PeriodMonth.ToDateTime(TimeOnly.MinValue),
                r.Units, r.MeterValue is { } m ? m : DBNull.Value);
        }

        return [.. await session.Connection.QueryAsync<long>(Command("fa.usp_AssetUsageReading_Save", new
        {
            CompanyId = companyId, UserId = userId, Source = (byte)source, Readings = table.AsTableValuedParameter("fa.AssetUsageReadingList"),
        }, ct)).ConfigureAwait(false)];
    }

    public async Task<IReadOnlyList<UsageReadingRecord>> MonthAsync(int companyId, DateOnly periodMonth, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<UsageReadingRecord>(Command("fa.usp_AssetUsageReading_Month", new
        {
            CompanyId = companyId, PeriodMonth = periodMonth.ToDateTime(TimeOnly.MinValue),
        }, ct)).ConfigureAwait(false)];

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);
}
