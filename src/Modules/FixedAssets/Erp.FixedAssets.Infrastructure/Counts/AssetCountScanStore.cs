using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Counts;

namespace Erp.FixedAssets.Infrastructure.Counts;

/// <summary>Scanarea inventarului (fa.usp_AssetCount_Scan*; pasul M7.2).</summary>
public sealed class AssetCountScanStore(IDbSession session) : IAssetCountScanStore
{
    public async Task<IReadOnlyList<AssetCountScopeDto>> ScopeAsync(int companyId, int userId, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<ScopeRow>(Command("fa.usp_AssetCount_ScanScope", new { CompanyId = companyId, UserId = userId }, ct))
            .ConfigureAwait(false);
        return [.. rows.Select(r => new AssetCountScopeDto(r.AssetCountId, r.Number, DateOnly.FromDateTime(r.CountDate), r.LocationId, r.LocationCode,
            r.LocationName, r.CommitteeNo, r.CommitteeName, r.Expected, r.Found))];
    }

    public async Task<AssetCountScanListDto> ListAsync(int companyId, long id, int userId, int locationId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_AssetCount_ScanList",
            new { CompanyId = companyId, AssetCountId = id, UserId = userId, LocationId = locationId }, ct)).ConfigureAwait(false);
        var h = await grid.ReadSingleAsync<HeaderRow>().ConfigureAwait(false);
        var lines = await grid.ReadAsync<LineRow>().ConfigureAwait(false);
        var extras = await grid.ReadAsync<ExtraRow>().ConfigureAwait(false);
        return new AssetCountScanListDto(
            new AssetCountScanHeaderDto(h.AssetCountId, h.Number, DateOnly.FromDateTime(h.CountDate), h.LocationId, h.LocationCode, h.LocationName,
                h.CommitteeNo, h.CommitteeName),
            [.. lines.Select(l => new AssetCountScanLineDto(l.Id, l.LineKind, l.LabelCode, l.Name, l.ExpectedLocationId, l.ExpectedLocationName,
                l.ExpectedQuantity, l.CheckMode, l.IsConserved, l.FoundQuantity, l.FoundLocationId, l.Condition, Utc(l.ScannedAt)))],
            [.. extras.Select(e => new AssetCountExtraScanDto(e.ScanId, e.ResultKind, e.Code, e.Description, e.Quantity, e.Condition,
                DateTime.SpecifyKind(e.ScannedAt, DateTimeKind.Utc), e.PhotoAttachmentId))]);
    }

    public async Task<IReadOnlyList<AssetCountScanResultDto>> ScanAsync(int companyId, long id, int userId, IReadOnlyList<AssetCountScanInput> scans,
        CancellationToken ct)
    {
        var table = new DataTable();
        table.Columns.Add("ScanId", typeof(Guid));
        table.Columns.Add("LocationId", typeof(int));
        table.Columns.Add("Code", typeof(string));
        table.Columns.Add("Quantity", typeof(decimal));
        table.Columns.Add("Condition", typeof(byte));
        table.Columns.Add("Description", typeof(string));
        table.Columns.Add("ScannedAt", typeof(DateTime));
        foreach (var s in scans)
        {
            table.Rows.Add(s.ScanId, s.LocationId, (object?)s.Code ?? DBNull.Value, (object?)s.Quantity ?? DBNull.Value, (object?)s.Condition ?? DBNull.Value,
                (object?)s.Description ?? DBNull.Value, s.ScannedAt.Kind == DateTimeKind.Local ? s.ScannedAt.ToUniversalTime() : s.ScannedAt);
        }

        var rows = await session.Connection.QueryAsync<ResultRow>(Command("fa.usp_AssetCount_Scan",
            new { CompanyId = companyId, AssetCountId = id, UserId = userId, Scans = table.AsTableValuedParameter("fa.AssetCountScanList") }, ct))
            .ConfigureAwait(false);
        return [.. rows.Select(r => new AssetCountScanResultDto(r.ScanId, r.ResultKind, r.LineId, r.Code, r.LabelCode, r.Name, r.LineKind,
            r.ExpectedLocationId, r.ExpectedLocationName, r.ExpectedQuantity, r.FoundQuantity, r.Condition, r.Duplicate, r.AlreadyFoundCommitteeNo))];
    }

    public Task SetPhotoAsync(int companyId, long id, int userId, Guid scanId, int attachmentId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("fa.usp_AssetCount_ScanPhoto",
            new { CompanyId = companyId, AssetCountId = id, UserId = userId, ScanId = scanId, AttachmentId = attachmentId }, ct));

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private static DateTime? Utc(DateTime? d) => d is { } v ? DateTime.SpecifyKind(v, DateTimeKind.Utc) : null;

    private sealed record ScopeRow(long AssetCountId, string Number, DateTime CountDate, int LocationId, string LocationCode, string LocationName,
        short CommitteeNo, string CommitteeName, int Expected, int Found);

    private sealed record HeaderRow(long AssetCountId, string Number, DateTime CountDate, int LocationId, string LocationCode, string LocationName,
        short CommitteeNo, string CommitteeName);

    private sealed record LineRow(long Id, byte LineKind, string LabelCode, string Name, int? ExpectedLocationId, string? ExpectedLocationName,
        decimal ExpectedQuantity, byte CheckMode, bool IsConserved, decimal? FoundQuantity, int? FoundLocationId, byte? Condition, DateTime? ScannedAt);

    private sealed record ExtraRow(Guid ScanId, byte ResultKind, string? Code, string? Description, decimal? Quantity, byte? Condition, DateTime ScannedAt,
        int? PhotoAttachmentId);

    private sealed record ResultRow(Guid ScanId, byte ResultKind, long? LineId, string? Code, string? LabelCode, string? Name, byte? LineKind,
        int? ExpectedLocationId, string? ExpectedLocationName, decimal? ExpectedQuantity, decimal? FoundQuantity, byte? Condition, bool Duplicate,
        short? AlreadyFoundCommitteeNo);
}
