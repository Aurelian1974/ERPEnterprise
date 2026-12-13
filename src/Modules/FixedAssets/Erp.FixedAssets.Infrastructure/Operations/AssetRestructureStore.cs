using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Operations;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Infrastructure.Operations;

/// <summary>Compunerile si descompunerile (fa.usp_AssetRestructure_*), in tranzactia sesiunii.</summary>
public sealed class AssetRestructureStore(IDbSession session) : IAssetRestructureStore
{
    public async Task<IReadOnlyList<AssetRestructureListItemDto>> ListAsync(int companyId, byte? status, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<ListRow>(Command("fa.usp_AssetRestructure_List", new { CompanyId = companyId, Status = status }, ct))
            .ConfigureAwait(false);
        return [.. rows.Select(r => new AssetRestructureListItemDto(r.Id, r.Number, DateOnly.FromDateTime(r.DocumentDate),
            DateOnly.FromDateTime(r.EffectiveMonth), r.TransactionCode, r.RestructureKind, r.Status, r.SourceCount, r.TargetCount))];
    }

    public async Task<AssetRestructureData?> GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_AssetRestructure_Get", new { CompanyId = companyId, Id = id }, ct))
            .ConfigureAwait(false);
        var h = await grid.ReadSingleOrDefaultAsync<HeaderRow>().ConfigureAwait(false);
        if (h is null)
        {
            return null;
        }

        var sources = await grid.ReadAsync<AssetRestructureSourceData>().ConfigureAwait(false);
        var targets = await grid.ReadAsync<TargetRow>().ConfigureAwait(false);
        var effects = await grid.ReadAsync<EffectRow>().ConfigureAwait(false);
        return new AssetRestructureData(h.Id, h.TransactionTypeId, h.TransactionCode, h.RestructureKind, h.Number, DateOnly.FromDateTime(h.DocumentDate),
            DateOnly.FromDateTime(h.EffectiveMonth), h.Status, h.Notes, h.ValidatedAt, Date(h.ReversalDate), h.ReversalReason, h.CreatedAt, h.CreatedBy,
            [.. sources],
            [.. targets.Select(t => new AssetRestructureTargetData(t.Id, t.LineNumber, t.KeepsSource, t.AssetId, t.InventoryNumber, t.Name, t.SharePercent,
                t.GrossAmount, t.LocationId, t.LocationName, t.ResponsibleEmployeeId, t.CostCenterId, t.RemainingLifeMonths))],
            [.. effects.Select(Effect)], h.RowVersion, h.TargetAssetId, h.TargetInventoryNumber, h.TargetName);
    }

    public async Task<SavedAssetRestructure> SaveAsync(AssetRestructureRecord record, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        var row = await session.Connection.QuerySingleAsync<SavedRow>(Command("fa.usp_AssetRestructure_Save", new
        {
            record.Id, record.CompanyId, UserId = userId, record.TransactionTypeId, record.RestructureKind, DocumentDate = Date(record.DocumentDate),
            EffectiveMonth = Date(record.EffectiveMonth), record.Notes, record.RowVersion, Sources = Ids(record.SourceAssetIds), Targets = Targets(record.Targets),
            record.TargetAssetId,
        }, ct)).ConfigureAwait(false);
        return new SavedAssetRestructure(row.Id, row.RowVersion);
    }

    public async Task<RestructureInputs> InputsAsync(int companyId, long id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_AssetRestructure_Inputs", new { CompanyId = companyId, Id = id }, ct))
            .ConfigureAwait(false);
        var balances = await grid.ReadAsync<RestructureBalance>().ConfigureAwait(false);
        var targets = await grid.ReadAsync<RestructureShare>().ConfigureAwait(false);
        return new RestructureInputs([.. balances], [.. targets]);
    }

    public Task<PostedAssetRestructure> ValidateAsync(int companyId, int userId, long id, byte[] rowVersion, string number, IReadOnlyList<RestructureMove> moves,
        CancellationToken ct) =>
        PostedAsync("fa.usp_AssetRestructure_Validate", new
        {
            CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion, Number = number, Moves = Moves(moves),
        }, ct);

    public Task<PostedAssetRestructure> ReverseAsync(int companyId, int userId, long id, byte[] rowVersion, DateOnly reversalDate, string reason,
        CancellationToken ct) =>
        PostedAsync("fa.usp_AssetRestructure_Reverse", new
        {
            CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion, ReversalDate = Date(reversalDate), Reason = reason,
        }, ct);

    public async Task<SavedAssetRestructure> CancelAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct)
    {
        var row = await session.Connection.QuerySingleAsync<SavedRow>(Command("fa.usp_AssetRestructure_Cancel",
            new { CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion }, ct)).ConfigureAwait(false);
        return new SavedAssetRestructure(row.Id, row.RowVersion);
    }

    private async Task<PostedAssetRestructure> PostedAsync(string procedure, object parameters, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command(procedure, parameters, ct)).ConfigureAwait(false);
        var effects = (await grid.ReadAsync<EffectRow>().ConfigureAwait(false)).ToList();
        var rowVersion = await grid.ReadSingleAsync<byte[]>().ConfigureAwait(false);
        return new PostedAssetRestructure([.. effects.Select(Effect)], rowVersion);
    }

    private static AssetValueDelta Effect(EffectRow e) => new(e.AssetId, e.InventoryNumber, e.BookCode, e.MovementType, e.GrossDelta, e.DepreciationDelta,
        e.ImpairmentDelta, e.ReserveDelta);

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

    private static SqlMapper.ICustomQueryParameter Targets(IReadOnlyList<RestructureTargetInput> targets)
    {
        var table = new DataTable();
        table.Columns.Add("LineNumber", typeof(short));
        table.Columns.Add("KeepsSource", typeof(bool));
        table.Columns.Add("Name", typeof(string));
        table.Columns.Add("SharePercent", typeof(decimal));
        table.Columns.Add("GrossAmount", typeof(decimal));
        table.Columns.Add("LocationId", typeof(int));
        table.Columns.Add("ResponsibleEmployeeId", typeof(int));
        table.Columns.Add("CostCenterId", typeof(int));
        table.Columns.Add("RemainingLifeMonths", typeof(short));
        short line = 0;
        foreach (var t in targets)
        {
            table.Rows.Add(++line, t.KeepsSource, (object?)t.Name ?? DBNull.Value, (object?)t.SharePercent ?? DBNull.Value,
                (object?)t.GrossAmount ?? DBNull.Value, (object?)t.LocationId ?? DBNull.Value, (object?)t.ResponsibleEmployeeId ?? DBNull.Value,
                (object?)t.CostCenterId ?? DBNull.Value, (object?)t.RemainingLifeMonths ?? DBNull.Value);
        }

        return table.AsTableValuedParameter("fa.AssetRestructureTargetList");
    }

    private static SqlMapper.ICustomQueryParameter Moves(IReadOnlyList<RestructureMove> moves)
    {
        var table = new DataTable();
        table.Columns.Add("TargetLineNumber", typeof(short));
        table.Columns.Add("SourceAssetId", typeof(long));
        table.Columns.Add("BookCode", typeof(string));
        table.Columns.Add("GrossDelta", typeof(decimal));
        table.Columns.Add("DepreciationDelta", typeof(decimal));
        table.Columns.Add("ImpairmentDelta", typeof(decimal));
        table.Columns.Add("ReserveDelta", typeof(decimal));
        foreach (var m in moves)
        {
            table.Rows.Add(m.TargetLineNumber, m.SourceAssetId, m.BookCode, m.GrossDelta, m.DepreciationDelta, m.ImpairmentDelta, m.ReserveDelta);
        }

        return table.AsTableValuedParameter("fa.AssetRestructureMoveList");
    }

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private static DateTime? Date(DateOnly? date) => date?.ToDateTime(TimeOnly.MinValue);

    private static DateOnly? Date(DateTime? date) => date is { } d ? DateOnly.FromDateTime(d) : null;

    private sealed record ListRow(long Id, string? Number, DateTime DocumentDate, DateTime EffectiveMonth, string TransactionCode, string RestructureKind,
        byte Status, int SourceCount, int TargetCount);

    private sealed record HeaderRow(long Id, int TransactionTypeId, string TransactionCode, string RestructureKind, string? Number, DateTime DocumentDate,
        DateTime EffectiveMonth, byte Status, string? Notes, DateTime? ValidatedAt, DateTime? ReversalDate, string? ReversalReason, DateTime CreatedAt,
        int CreatedBy, byte[] RowVersion, long? TargetAssetId = null, string? TargetInventoryNumber = null, string? TargetName = null);

    private sealed record TargetRow(long Id, short LineNumber, bool KeepsSource, long? AssetId, string? InventoryNumber, string? Name, decimal? SharePercent,
        decimal? GrossAmount, int? LocationId, string? LocationName, int? ResponsibleEmployeeId, int? CostCenterId, short? RemainingLifeMonths);

    private sealed record EffectRow(long AssetId, string InventoryNumber, string BookCode, string MovementType, decimal GrossDelta, decimal DepreciationDelta,
        decimal ImpairmentDelta, decimal ReserveDelta);

    private sealed record SavedRow(long Id, byte[] RowVersion);
}
