using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Operations;

namespace Erp.FixedAssets.Infrastructure.Operations;

/// <summary>Conservarile (fa.usp_AssetConservation_*), in tranzactia sesiunii.</summary>
public sealed class AssetConservationStore(IDbSession session) : IAssetConservationStore
{
    public async Task<IReadOnlyList<AssetConservationListItemDto>> ListAsync(int companyId, byte? status, bool open, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<ListRow>(Command("fa.usp_AssetConservation_List",
            new { CompanyId = companyId, Status = status, Open = open }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new AssetConservationListItemDto(r.Id, r.Number, DateOnly.FromDateTime(r.DocumentDate),
            DateOnly.FromDateTime(r.EffectiveMonth), r.TransactionCode, r.ConservationKind, r.Status, r.ReasonName, Date(r.ExpectedEndDate), r.AssetCount,
            r.OpenCount))];
    }

    public async Task<AssetConservationData?> GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_AssetConservation_Get", new { CompanyId = companyId, Id = id }, ct))
            .ConfigureAwait(false);
        var h = await grid.ReadSingleOrDefaultAsync<HeaderRow>().ConfigureAwait(false);
        if (h is null)
        {
            return null;
        }

        var lines = await grid.ReadAsync<LineRow>().ConfigureAwait(false);
        return new AssetConservationData(h.Id, h.TransactionTypeId, h.TransactionCode, h.ConservationKind, h.Number, DateOnly.FromDateTime(h.DocumentDate),
            DateOnly.FromDateTime(h.EffectiveMonth), h.ReasonId, h.ReasonName, Date(h.ExpectedEndDate), h.SourceConservationId, h.SourceNumber, h.Status,
            h.Notes, h.ValidatedAt, Date(h.ReversalDate), h.ReversalReason, h.CreatedAt, h.CreatedBy, h.SettingsSuspendBook, h.SettingsSuspendTax,
            [.. lines.Select(l => new AssetConservationLineData(l.Id, l.LineNumber, l.AssetId, l.InventoryNumber, l.AssetName, l.AssetStatus, l.GrossValue,
                l.SuspendedBooks, Date(l.SuspendedFrom), l.SuspendedMonths, l.IsOpen))],
            h.RowVersion);
    }

    public async Task<SavedAssetConservation> SaveAsync(AssetConservationRecord record, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        var row = await session.Connection.QuerySingleAsync<SavedRow>(Command("fa.usp_AssetConservation_Save", new
        {
            record.Id, record.CompanyId, UserId = userId, record.TransactionTypeId, record.ConservationKind, DocumentDate = Date(record.DocumentDate),
            EffectiveMonth = Date(record.EffectiveMonth), record.ReasonId, ExpectedEndDate = Date(record.ExpectedEndDate), record.SourceConservationId,
            record.Notes, record.RowVersion, Assets = Ids(record.AssetIds),
        }, ct)).ConfigureAwait(false);
        return new SavedAssetConservation(row.Id, row.RowVersion);
    }

    public Task<PostedAssetConservation> ValidateAsync(int companyId, int userId, long id, byte[] rowVersion, string number, CancellationToken ct) =>
        PostedAsync("fa.usp_AssetConservation_Validate", new { CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion, Number = number }, ct);

    public Task<PostedAssetConservation> ReverseAsync(int companyId, int userId, long id, byte[] rowVersion, DateOnly reversalDate, string reason,
        CancellationToken ct) =>
        PostedAsync("fa.usp_AssetConservation_Reverse", new
        {
            CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion, ReversalDate = Date(reversalDate), Reason = reason,
        }, ct);

    public async Task<SavedAssetConservation> CancelAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct)
    {
        var row = await session.Connection.QuerySingleAsync<SavedRow>(Command("fa.usp_AssetConservation_Cancel",
            new { CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion }, ct)).ConfigureAwait(false);
        return new SavedAssetConservation(row.Id, row.RowVersion);
    }

    private async Task<PostedAssetConservation> PostedAsync(string procedure, object parameters, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command(procedure, parameters, ct)).ConfigureAwait(false);
        var lines = (await grid.ReadAsync<EffectRow>().ConfigureAwait(false)).ToList();
        var rowVersion = await grid.ReadSingleAsync<byte[]>().ConfigureAwait(false);
        return new PostedAssetConservation(
            [.. lines.Select(l => new ConservationEffectLine(l.AssetId, l.InventoryNumber, l.SuspendedBooks ?? 0, Date(l.SuspendedFrom), l.SuspendedMonths))],
            rowVersion);
    }

    private static SqlMapper.ICustomQueryParameter Ids(IEnumerable<long> ids)
    {
        var table = new DataTable();
        table.Columns.Add("Id", typeof(long));
        foreach (var id in ids.Distinct())
        {
            table.Rows.Add(id);
        }

        return table.AsTableValuedParameter("fa.AssetIdList");
    }

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private static DateTime? Date(DateOnly? date) => date?.ToDateTime(TimeOnly.MinValue);

    private static DateOnly? Date(DateTime? date) => date is { } d ? DateOnly.FromDateTime(d) : null;

    private sealed record ListRow(long Id, string? Number, DateTime DocumentDate, DateTime EffectiveMonth, string TransactionCode, string ConservationKind,
        byte Status, string? ReasonName, DateTime? ExpectedEndDate, int AssetCount, int OpenCount);

    private sealed record HeaderRow(long Id, int TransactionTypeId, string TransactionCode, string ConservationKind, string? Number, DateTime DocumentDate,
        DateTime EffectiveMonth, int? ReasonId, string? ReasonName, DateTime? ExpectedEndDate, long? SourceConservationId, string? SourceNumber, byte Status,
        string? Notes, DateTime? ValidatedAt, DateTime? ReversalDate, string? ReversalReason, DateTime CreatedAt, int CreatedBy, bool SettingsSuspendBook,
        bool SettingsSuspendTax, byte[] RowVersion);

    private sealed record LineRow(long Id, short LineNumber, long AssetId, string InventoryNumber, string AssetName, byte AssetStatus, decimal GrossValue,
        byte? SuspendedBooks, DateTime? SuspendedFrom, short? SuspendedMonths, bool IsOpen);

    private sealed record EffectRow(long AssetId, string InventoryNumber, byte? SuspendedBooks, DateTime? SuspendedFrom, short SuspendedMonths);

    private sealed record SavedRow(long Id, byte[] RowVersion);
}
