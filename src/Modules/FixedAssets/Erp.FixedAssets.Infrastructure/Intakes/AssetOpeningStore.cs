using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.FixedAssets.Application.Intakes;

namespace Erp.FixedAssets.Infrastructure.Intakes;

/// <summary>Preluarea initiala (fa.usp_AssetOpening_*), in tranzactia sesiunii.</summary>
public sealed class AssetOpeningStore(IDbSession session) : IAssetOpeningStore
{
    public async Task<IReadOnlyList<OpeningKey>> ResolveAsync(int companyId, IReadOnlyCollection<(string Kind, string Key)> keys, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(keys);
        if (keys.Count == 0)
        {
            return [];
        }

        var json = JsonSerializer.Serialize(keys.Distinct().Select(k => new { k = k.Kind, v = k.Key }));
        return [.. await session.Connection.QueryAsync<OpeningKey>(session.Proc("fa.usp_AssetOpening_Resolve", new { CompanyId = companyId, Keys = json }, ct))
            .ConfigureAwait(false)];
    }

    public Task<SavedIntake> ApplyAsync(int companyId, int userId, long intakeId, IReadOnlyList<OpeningLineData> lines, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var lineTable = Tvp.Create(("LineNumber", typeof(short)), ("InventoryNumber", typeof(string)), ("IntakeDate", typeof(DateTime)),
            ("CommissioningDate", typeof(DateTime)));
        var bookTable = Tvp.Create(("LineNumber", typeof(short)), ("BookCode", typeof(string)), ("GrossValue", typeof(decimal)),
            ("Impairment", typeof(decimal)), ("RevaluationReserve", typeof(decimal)));
        foreach (var line in lines)
        {
            lineTable.AddRow(line.LineNumber, line.InventoryNumber, line.IntakeDate.ToDateTime(TimeOnly.MinValue),
                line.CommissioningDate.ToDateTime(TimeOnly.MinValue));
            foreach (var book in line.Books)
            {
                bookTable.AddRow(line.LineNumber, book.BookCode, book.GrossValue, book.Impairment, book.RevaluationReserve);
            }
        }

        return session.Connection.QuerySingleAsync<SavedIntake>(session.Proc("fa.usp_AssetOpening_Import", new
        {
            CompanyId = companyId, UserId = userId, IntakeId = intakeId, Lines = lineTable.AsTableValuedParameter("fa.AssetOpeningLineList"),
            Books = bookTable.AsTableValuedParameter("fa.AssetOpeningBookList"),
        }, ct));
    }

    public async Task<IReadOnlyList<OpeningGroupTotals>> TotalsAsync(int companyId, DateOnly openingDate, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<OpeningGroupTotals>(session.Proc("fa.usp_AssetOpening_Totals",
            new { CompanyId = companyId, OpeningDate = openingDate.ToDateTime(TimeOnly.MinValue) }, ct)).ConfigureAwait(false)];
}
