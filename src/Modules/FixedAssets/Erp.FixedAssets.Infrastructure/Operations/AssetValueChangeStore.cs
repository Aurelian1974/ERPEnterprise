using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Operations;

namespace Erp.FixedAssets.Infrastructure.Operations;

/// <summary>Documentele de modificare a valorii (fa.usp_AssetValueChange_*), in tranzactia sesiunii.</summary>
public sealed class AssetValueChangeStore(IDbSession session) : IAssetValueChangeStore
{
    public async Task<IReadOnlyList<AssetValueChangeListItemDto>> ListAsync(int companyId, string? changeKind, byte? status, DateOnly? from, DateOnly? to,
        CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<ListRow>(session.Proc("fa.usp_AssetValueChange_List", new
        {
            CompanyId = companyId, ChangeKind = changeKind is null ? null : new DbString { Value = changeKind, IsAnsi = true, Length = 20 }, Status = status,
            DateFrom = Date(from), DateTo = Date(to),
        }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new AssetValueChangeListItemDto(r.Id, r.Number, DateOnly.FromDateTime(r.DocumentDate), DateOnly.FromDateTime(r.EffectiveMonth),
            r.TransactionCode, r.ChangeKind, r.Status, r.ReasonName, r.AssetCount, FaAmounts.Money(r.Amount)))];
    }

    public async Task<AssetValueChangeData?> GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("fa.usp_AssetValueChange_Get", new { CompanyId = companyId, Id = id }, ct))
            .ConfigureAwait(false);
        var h = await grid.ReadSingleOrDefaultAsync<HeaderRow>().ConfigureAwait(false);
        if (h is null)
        {
            return null;
        }

        var lines = await grid.ReadAsync<AssetValueChangeLineData>().ConfigureAwait(false);
        var books = await grid.ReadAsync<BookRow>().ConfigureAwait(false);
        return new AssetValueChangeData(h.Id, h.TransactionTypeId, h.TransactionCode, h.Behavior, h.ChangeKind, h.Number, DateOnly.FromDateTime(h.DocumentDate),
            DateOnly.FromDateTime(h.EffectiveMonth), h.ReasonId, h.ReasonName, h.ConstructionId, h.ConstructionName, h.Status, h.Notes, h.ValidatedAt,
            Date(h.ReversalDate), h.ReversalReason, h.CreatedAt, h.CreatedBy, [.. lines],
            [.. books.Select(b => new AssetValueChangeBookData(b.AssetId, b.BookCode, b.UsefulLifeMonths,
                Math.Max(0, b.UsefulLifeMonths - b.PriorDepreciationMonths - b.DepreciatedMonths), b.GrossValue, b.AccumulatedDepreciation, b.Impairment,
                b.GrossValue - b.AccumulatedDepreciation - b.Impairment, b.RevaluationReserve, b.DocumentGrossDelta, b.DocumentImpairmentDelta,
                b.DocumentDepreciationDelta, b.DocumentReserveDelta))],
            h.RowVersion);
    }

    public async Task<SavedAssetValueChange> SaveAsync(AssetValueChangeRecord record, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        var lines = Tvp.Create(("LineNumber", typeof(short)), ("AssetId", typeof(long)), ("BookCode", typeof(string)), ("Amount", typeof(decimal)),
            ("RemainingLifeMonths", typeof(short)), ("AsComponent", typeof(bool)), ("ComponentName", typeof(string)),
            ("SourceDocumentType", typeof(string)), ("SourceDocumentId", typeof(long)), ("SourceLineId", typeof(long)),
            ("NewAssetGroupId", typeof(int)), ("NewDepreciationProfileId", typeof(int)), ("NewSalvageValue", typeof(decimal)),
            ("NewUnitsTotal", typeof(decimal)), ("Notes", typeof(string)), ("RecoverableValue", typeof(decimal)),
            ("NewClassificationId", typeof(int)), ("ReclassCause", typeof(byte)), ("ReplacementCost", typeof(decimal)));
        foreach (var l in record.Lines)
        {
            lines.AddRow(l.LineNumber, l.AssetId, l.BookCode, l.Amount, l.RemainingLifeMonths, l.AsComponent, l.ComponentName,
                l.SourceDocumentType, l.SourceDocumentId, l.SourceLineId, l.NewAssetGroupId, l.NewDepreciationProfileId,
                l.NewSalvageValue, l.NewUnitsTotal, l.Notes, l.RecoverableValue, l.NewClassificationId, l.ReclassCause, l.ReplacementCost);
        }

        var row = await session.Connection.QuerySingleAsync<SavedRow>(session.Proc("fa.usp_AssetValueChange_Save", new
        {
            record.Id, record.CompanyId, UserId = userId, record.TransactionTypeId,
            ChangeKind = new DbString { Value = record.ChangeKind, IsAnsi = true, Length = 20 }, DocumentDate = Date(record.DocumentDate),
            EffectiveMonth = Date(record.EffectiveMonth), record.ReasonId, record.ConstructionId, record.Notes, record.RowVersion,
            Lines = lines.AsTableValuedParameter("fa.AssetValueChangeLineList"),
        }, ct)).ConfigureAwait(false);
        return new SavedAssetValueChange(row.Id, row.RowVersion);
    }

    public Task<PostedValueChange> ValidateAsync(int companyId, int userId, long id, byte[] rowVersion, string number, CancellationToken ct,
        IReadOnlyList<RevaluationBookDelta>? deltas = null)
    {
        var table = Tvp.Create(("LineId", typeof(long)), ("BookCode", typeof(string)), ("GrossDelta", typeof(decimal)),
            ("DepreciationDelta", typeof(decimal)), ("ImpairmentDelta", typeof(decimal)), ("ReserveDelta", typeof(decimal)));
        foreach (var d in deltas ?? [])
        {
            table.AddRow(d.LineId, d.BookCode, d.GrossDelta, d.DepreciationDelta, d.ImpairmentDelta, d.ReserveDelta);
        }

        return PostedAsync("fa.usp_AssetValueChange_Validate", new
        {
            CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion, Number = number,
            Deltas = table.AsTableValuedParameter("fa.AssetValueChangeBookDeltaList"),
        }, ct);
    }

    public async Task<(byte Method, IReadOnlyList<RevaluationInputRow> Rows)> RevaluationInputsAsync(int companyId, long id, CancellationToken ct,
        bool preview = false)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("fa.usp_AssetValueChange_RevaluationInputs",
            new { CompanyId = companyId, Id = id, Preview = preview }, ct)).ConfigureAwait(false);
        var method = await grid.ReadSingleAsync<byte>().ConfigureAwait(false);
        var rows = (await grid.ReadAsync<RevaluationInputRow>().ConfigureAwait(false)).ToList();
        return (method, rows);
    }

    public async Task<IReadOnlyList<RevaluationCandidate>> RevaluationCandidatesAsync(int companyId, int? assetGroupId, int? locationId, int? custodyId,
        string? classificationCode, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<RevaluationCandidate>(session.Proc("fa.usp_AssetValueChange_RevaluationCandidates",
            new
            {
                CompanyId = companyId, AssetGroupId = assetGroupId, LocationId = locationId, CustodyId = custodyId,
                ClassificationCode = new DbString { Value = classificationCode, IsAnsi = true, Length = 20 },
            }, ct)).ConfigureAwait(false)];

    public Task<PostedValueChange> ReverseAsync(int companyId, int userId, long id, byte[] rowVersion, DateOnly reversalDate, string reason,
        CancellationToken ct) =>
        PostedAsync("fa.usp_AssetValueChange_Reverse", new
        {
            CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion, ReversalDate = Date(reversalDate), Reason = reason,
        }, ct);

    public async Task<SavedAssetValueChange> CancelAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct)
    {
        var row = await session.Connection.QuerySingleAsync<SavedRow>(session.Proc("fa.usp_AssetValueChange_Cancel",
            new { CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion }, ct)).ConfigureAwait(false);
        return new SavedAssetValueChange(row.Id, row.RowVersion);
    }

    private async Task<PostedValueChange> PostedAsync(string procedure, object parameters, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc(procedure, parameters, ct)).ConfigureAwait(false);
        var lines = (await grid.ReadAsync<ValueChangeEffectLine>().ConfigureAwait(false)).ToList();
        var books = (await grid.ReadAsync<ValueChangeEffectBook>().ConfigureAwait(false)).ToList();
        var rowVersion = await grid.ReadSingleAsync<byte[]>().ConfigureAwait(false);
        return new PostedValueChange(lines, books, rowVersion);
    }

    private static DateTime? Date(DateOnly? date) => date?.ToDateTime(TimeOnly.MinValue);

    private static DateOnly? Date(DateTime? date) => date is { } d ? DateOnly.FromDateTime(d) : null;

    private sealed record ListRow(long Id, string? Number, DateTime DocumentDate, DateTime EffectiveMonth, string TransactionCode, string ChangeKind, byte Status,
        string? ReasonName, int AssetCount, decimal? Amount);

    private sealed record HeaderRow(long Id, int TransactionTypeId, string TransactionCode, string Behavior, string ChangeKind, string? Number,
        DateTime DocumentDate, DateTime EffectiveMonth, int? ReasonId, string? ReasonName, long? ConstructionId, string? ConstructionName, byte Status,
        string? Notes, DateTime? ValidatedAt, DateTime? ReversalDate, string? ReversalReason, DateTime CreatedAt, int CreatedBy, byte[] RowVersion);

    private sealed record BookRow(long AssetId, string BookCode, short UsefulLifeMonths, decimal GrossValue, decimal AccumulatedDepreciation, decimal Impairment,
        decimal RevaluationReserve, int DepreciatedMonths, short PriorDepreciationMonths, decimal DocumentGrossDelta, decimal DocumentImpairmentDelta,
        decimal DocumentDepreciationDelta, decimal DocumentReserveDelta);

    private sealed record SavedRow(long Id, byte[] RowVersion);
}
