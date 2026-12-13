using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Register;

namespace Erp.FixedAssets.Infrastructure.Register;

/// <summary>Etichetele obiectelor de inventar (fa.usp_InUseLabel_Print; plan 5.1, E9b), in tranzactia sesiunii.</summary>
public sealed class InUseLabelStore(IDbSession session) : IInUseLabelStore
{
    public async Task<(IReadOnlyList<LabelFormatRow> Formats, IReadOnlyList<AssetLabelRow> Labels)> PrintAsync(int companyId, int userId,
        IReadOnlyCollection<long> recordIds, int? labelFormatId, LabelOutput output, short copies, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(recordIds);
        var ids = new DataTable();
        ids.Columns.Add("Id", typeof(long));
        foreach (var id in recordIds)
        {
            ids.Rows.Add(id);
        }

        using var grid = await session.Connection.QueryMultipleAsync(new CommandDefinition("fa.usp_InUseLabel_Print", new
        {
            CompanyId = companyId, UserId = userId, Records = ids.AsTableValuedParameter("fa.InUseRecordIdList"), LabelFormatId = labelFormatId,
            OutputKind = (byte)output, Copies = copies,
        }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
        var formats = (await grid.ReadAsync<LabelFormatRow>().ConfigureAwait(false)).ToList();
        var labels = (await grid.ReadAsync<LabelRow>().ConfigureAwait(false)).Select(l => new AssetLabelRow(l.InUseRecordId, l.LabelFormatId, l.Code, l.Name,
            l.CompanyName, l.LocationName, DateOnly.FromDateTime(l.PlacedOn))).ToList();
        return (formats, labels);
    }

    private sealed record LabelRow(long InUseRecordId, int LabelFormatId, string Code, string Name, string CompanyName, string? LocationName, DateTime PlacedOn);
}
