using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.FixedAssets.Application.Register;

namespace Erp.FixedAssets.Infrastructure.Register;

/// <summary>Etichetele fiselor (fa.usp_AssetLabel_Print, _History), in tranzactia sesiunii.</summary>
public sealed class AssetLabelStore(IDbSession session) : IAssetLabelStore
{
    public async Task<(IReadOnlyList<LabelFormatRow> Formats, IReadOnlyList<AssetLabelRow> Labels)> PrintAsync(int companyId, int userId,
        IReadOnlyCollection<long> assetIds, int? labelFormatId, LabelOutput output, short copies, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(assetIds);
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("fa.usp_AssetLabel_Print", new
        {
            CompanyId = companyId, UserId = userId, Assets = Tvp.Ids(assetIds, "fa.AssetIdList"), LabelFormatId = labelFormatId,
            OutputKind = (byte)output, Copies = copies,
        }, ct)).ConfigureAwait(false);
        var formats = (await grid.ReadAsync<LabelFormatRow>().ConfigureAwait(false)).ToList();
        var labels = (await grid.ReadAsync<LabelRow>().ConfigureAwait(false)).Select(l => new AssetLabelRow(l.AssetId, l.LabelFormatId, l.InventoryNumber, l.Name,
            l.CompanyName, l.LocationName, l.CommissioningDate is { } d ? DateOnly.FromDateTime(d) : null)).ToList();
        return (formats, labels);
    }

    public async Task<IReadOnlyList<AssetLabelPrintDto>> HistoryAsync(int companyId, long assetId, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<HistoryRow>(session.Proc("fa.usp_AssetLabel_History", new { CompanyId = companyId, AssetId = assetId }, ct))
            .ConfigureAwait(false)).Select(h => new AssetLabelPrintDto(DateTime.SpecifyKind(h.PrintedAt, DateTimeKind.Utc), h.PrintedBy, h.LabelFormatCode,
                h.OutputKind, h.Copies, h.IsReprint))];

    private sealed record LabelRow(long AssetId, int LabelFormatId, string InventoryNumber, string Name, string CompanyName, string? LocationName,
        DateTime? CommissioningDate);

    private sealed record HistoryRow(DateTime PrintedAt, string PrintedBy, string LabelFormatCode, byte OutputKind, short Copies, bool IsReprint);
}
