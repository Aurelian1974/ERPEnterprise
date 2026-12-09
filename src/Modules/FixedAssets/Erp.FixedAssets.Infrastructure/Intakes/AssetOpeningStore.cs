using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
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
        return [.. await session.Connection.QueryAsync<OpeningKey>(Command("fa.usp_AssetOpening_Resolve", new { CompanyId = companyId, Keys = json }, ct))
            .ConfigureAwait(false)];
    }

    public Task<SavedIntake> ApplyAsync(int companyId, int userId, long intakeId, IReadOnlyList<OpeningLineData> lines, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var lineTable = new DataTable();
        lineTable.Columns.Add("LineNumber", typeof(short));
        lineTable.Columns.Add("InventoryNumber", typeof(string));
        lineTable.Columns.Add("IntakeDate", typeof(DateTime));
        lineTable.Columns.Add("CommissioningDate", typeof(DateTime));
        var bookTable = new DataTable();
        bookTable.Columns.Add("LineNumber", typeof(short));
        bookTable.Columns.Add("BookCode", typeof(string));
        bookTable.Columns.Add("GrossValue", typeof(decimal));
        bookTable.Columns.Add("Impairment", typeof(decimal));
        bookTable.Columns.Add("RevaluationReserve", typeof(decimal));
        foreach (var line in lines)
        {
            lineTable.Rows.Add(line.LineNumber, line.InventoryNumber, line.IntakeDate.ToDateTime(TimeOnly.MinValue),
                line.CommissioningDate.ToDateTime(TimeOnly.MinValue));
            foreach (var book in line.Books)
            {
                bookTable.Rows.Add(line.LineNumber, book.BookCode, book.GrossValue, book.Impairment, book.RevaluationReserve);
            }
        }

        return session.Connection.QuerySingleAsync<SavedIntake>(Command("fa.usp_AssetOpening_Import", new
        {
            CompanyId = companyId, UserId = userId, IntakeId = intakeId, Lines = lineTable.AsTableValuedParameter("fa.AssetOpeningLineList"),
            Books = bookTable.AsTableValuedParameter("fa.AssetOpeningBookList"),
        }, ct));
    }

    public async Task<IReadOnlyList<OpeningGroupTotals>> TotalsAsync(int companyId, DateOnly openingDate, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<OpeningGroupTotals>(Command("fa.usp_AssetOpening_Totals",
            new { CompanyId = companyId, OpeningDate = openingDate.ToDateTime(TimeOnly.MinValue) }, ct)).ConfigureAwait(false)];

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);
}
