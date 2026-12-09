using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Register;

namespace Erp.FixedAssets.Infrastructure.Register;

/// <summary>Etichetele fiselor (fa.usp_AssetLabel_Print, _History), in tranzactia sesiunii.</summary>
public sealed class AssetLabelStore(IDbSession session) : IAssetLabelStore
{
    public async Task<(IReadOnlyList<LabelFormatRow> Formats, IReadOnlyList<AssetLabelRow> Labels)> PrintAsync(int companyId, int userId,
        IReadOnlyCollection<long> assetIds, int? labelFormatId, LabelOutput output, short copies, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(assetIds);
        var ids = new DataTable();
        ids.Columns.Add("Id", typeof(long));
        foreach (var id in assetIds)
        {
            ids.Rows.Add(id);
        }

        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_AssetLabel_Print", new
        {
            CompanyId = companyId, UserId = userId, Assets = ids.AsTableValuedParameter("fa.AssetIdList"), LabelFormatId = labelFormatId,
            OutputKind = (byte)output, Copies = copies,
        }, ct)).ConfigureAwait(false);
        var formats = (await grid.ReadAsync<LabelFormatRow>().ConfigureAwait(false)).ToList();
        var labels = (await grid.ReadAsync<LabelRow>().ConfigureAwait(false)).Select(l => new AssetLabelRow(l.AssetId, l.LabelFormatId, l.InventoryNumber, l.Name,
            l.CompanyName, l.LocationName, l.CommissioningDate is { } d ? DateOnly.FromDateTime(d) : null)).ToList();
        return (formats, labels);
    }

    public async Task<IReadOnlyList<AssetLabelPrintDto>> HistoryAsync(int companyId, long assetId, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<HistoryRow>(Command("fa.usp_AssetLabel_History", new { CompanyId = companyId, AssetId = assetId }, ct))
            .ConfigureAwait(false)).Select(h => new AssetLabelPrintDto(DateTime.SpecifyKind(h.PrintedAt, DateTimeKind.Utc), h.PrintedBy, h.LabelFormatCode,
                h.OutputKind, h.Copies, h.IsReprint))];

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record LabelRow(long AssetId, int LabelFormatId, string InventoryNumber, string Name, string CompanyName, string? LocationName,
        DateTime? CommissioningDate);

    private sealed record HistoryRow(DateTime PrintedAt, string PrintedBy, string LabelFormatCode, byte OutputKind, short Copies, bool IsReprint);
}
