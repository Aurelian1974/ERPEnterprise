using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Infrastructure.Commissioning;

/// <summary>PIF-urile (fa.usp_AssetCommissioning_*), in tranzactia sesiunii.</summary>
public sealed class AssetCommissioningStore(IDbSession session) : IAssetCommissioningStore
{
    public async Task<IReadOnlyList<AssetCommissioningListItemDto>> ListAsync(int companyId, byte? status, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<ListRow>(session.Proc("fa.usp_AssetCommissioning_List",
            new { CompanyId = companyId, Status = status, DateFrom = Date(from), DateTo = Date(to) }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new AssetCommissioningListItemDto(r.Id, r.Number, DateOnly.FromDateTime(r.CommissioningDate), r.TransactionCode, r.Status,
            r.IsAutomatic, r.AssetCount, r.ChairmanName))];
    }

    public async Task<AssetCommissioningDto?> GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("fa.usp_AssetCommissioning_Get", new { CompanyId = companyId, Id = id }, ct))
            .ConfigureAwait(false);
        var h = await grid.ReadSingleOrDefaultAsync<HeaderRow>().ConfigureAwait(false);
        if (h is null)
        {
            return null;
        }

        var lines = (await grid.ReadAsync<LineRow>().ConfigureAwait(false)).ToList();
        var members = (await grid.ReadAsync<MemberRow>().ConfigureAwait(false)).ToList();
        var books = (await grid.ReadAsync<StartRow>().ConfigureAwait(false)).ToLookup(b => b.AssetId);
        return new AssetCommissioningDto(h.Id, h.TransactionTypeId, h.TransactionCode, h.Number, DateOnly.FromDateTime(h.CommissioningDate), h.IsAutomatic,
            h.Status, h.Notes, h.ValidatedAt, Date(h.ReversalDate), h.ReversalReason, h.CreatedAt, h.CreatedBy,
            [.. lines.Select(l => new AssetCommissioningLineDto(l.Id, l.LineNumber, l.AssetId, l.InventoryNumber, l.AssetName, l.AssetStatus, l.SourceDocumentType,
                l.SourceDocumentId, l.SourceLineId, l.IntakeNumber, l.Finding, l.Observations,
                [.. books[l.AssetId].Select(b => new AssetBookStart(b.BookCode, Date(b.DepreciationStart)))], l.CustodyId))],
            [.. members.Select(m => new AssetCommissioningMemberDto(m.EmployeeId, m.EmployeeName, m.IsChairman, m.Role))],
            h.RowVersion);
    }

    public async Task<WrittenCommissioning> SaveAsync(CommissioningRecord record, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        var lines = Tvp.Create(("LineNumber", typeof(short)), ("SourceDocumentType", typeof(string)), ("SourceDocumentId", typeof(long)),
            ("SourceLineId", typeof(long)), ("Finding", typeof(byte)), ("Observations", typeof(string)), ("CustodyId", typeof(int)));
        foreach (var l in record.Lines)
        {
            lines.AddRow(l.LineNumber, l.SourceDocumentType, l.SourceDocumentId, l.SourceLineId, l.Finding, l.Observations,
                l.CustodyId);
        }

        var members = Tvp.Create(("EmployeeId", typeof(int)), ("IsChairman", typeof(bool)), ("Role", typeof(string)));
        foreach (var m in record.Members)
        {
            members.AddRow(m.EmployeeId, m.IsChairman, m.Role);
        }

        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("fa.usp_AssetCommissioning_Save", new
        {
            record.Id, record.CompanyId, UserId = userId, record.TransactionTypeId, CommissioningDate = Date(record.CommissioningDate), record.IsAutomatic,
            record.Notes, record.RowVersion, Lines = lines.AsTableValuedParameter("fa.AssetCommissioningLineList"),
            Members = members.AsTableValuedParameter("fa.AssetCommissioningMemberList"),
        }, ct)).ConfigureAwait(false);
        var saved = await grid.ReadSingleAsync<SavedRow>().ConfigureAwait(false);
        var ids = (await grid.ReadAsync<LineIdRow>().ConfigureAwait(false)).ToDictionary(r => r.LineNumber, r => r.Id);
        return new WrittenCommissioning(saved.Id, saved.RowVersion, ids);
    }

    public Task<PostedCommissioning> ValidateAsync(int companyId, int userId, long id, byte[] rowVersion, string number, CancellationToken ct) =>
        PostedAsync("fa.usp_AssetCommissioning_Validate", new { CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion, Number = number }, ct);

    public Task<PostedCommissioning> ReverseAsync(int companyId, int userId, long id, byte[] rowVersion, DateOnly reversalDate, string reason,
        CancellationToken ct) =>
        PostedAsync("fa.usp_AssetCommissioning_Reverse", new
        {
            CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion, ReversalDate = Date(reversalDate), Reason = reason,
        }, ct);

    public async Task<SavedCommissioning> CancelAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct)
    {
        var row = await session.Connection.QuerySingleAsync<SavedRow>(session.Proc("fa.usp_AssetCommissioning_Cancel",
            new { CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion }, ct)).ConfigureAwait(false);
        return new SavedCommissioning(row.Id, row.RowVersion);
    }

    public Task<int> AutomaticTransactionIdAsync(CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(session.Sql(
            "SELECT Id FROM core.TransactionType WHERE CompanyId IS NULL AND IsSystem = 1 AND DocumentType = @DocumentType AND Behavior = @Behavior",
            new { DocumentType = FixedAssetDocumentTypes.AssetCommissioning, Behavior = "Commissioning.FromIntake" }, ct));

    private async Task<PostedCommissioning> PostedAsync(string procedure, object parameters, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc(procedure, parameters, ct)).ConfigureAwait(false);
        var assets = (await grid.ReadAsync<AssetRow>().ConfigureAwait(false)).ToList();
        var books = (await grid.ReadAsync<StartRow>().ConfigureAwait(false)).ToLookup(b => b.AssetId);
        var rowVersion = await grid.ReadSingleAsync<byte[]>().ConfigureAwait(false);
        return new PostedCommissioning(
            [.. assets.Select(a => new CommissionedAssetLine(a.AssetId, a.InventoryNumber,
                [.. books[a.AssetId].Select(b => new AssetBookStart(b.BookCode, Date(b.DepreciationStart)))]))],
            rowVersion);
    }

    private static DateTime? Date(DateOnly? date) => date?.ToDateTime(TimeOnly.MinValue);

    private static DateOnly? Date(DateTime? date) => date is { } d ? DateOnly.FromDateTime(d) : null;

    private sealed record ListRow(long Id, string? Number, DateTime CommissioningDate, string TransactionCode, byte Status, bool IsAutomatic, int AssetCount,
        string? ChairmanName);

    private sealed record HeaderRow(long Id, int TransactionTypeId, string TransactionCode, string? Number, DateTime CommissioningDate, bool IsAutomatic,
        byte Status, string? Notes, DateTime? ValidatedAt, DateTime? ReversalDate, string? ReversalReason, DateTime CreatedAt, int CreatedBy, byte[] RowVersion);

    private sealed record LineRow(long Id, short LineNumber, long AssetId, string? InventoryNumber, string AssetName, byte AssetStatus,
        string SourceDocumentType, long SourceDocumentId, long SourceLineId, string? IntakeNumber, byte Finding, string? Observations,
        int? CustodyId);

    private sealed record MemberRow(int EmployeeId, string EmployeeName, bool IsChairman, string? Role);

    private sealed record StartRow(long AssetId, string BookCode, DateTime? DepreciationStart);

    private sealed record AssetRow(long AssetId, string InventoryNumber);

    private sealed record SavedRow(long Id, byte[] RowVersion);

    private sealed record LineIdRow(short LineNumber, long Id);
}

/// <summary>
/// Intrarea de mijloace fixe ca document sursa (Nucleu 3.6.2; 02.15 M2.3): PIF-ul o consuma pe linie, cate o bucata pe fisa (grupul COMMISSION).
/// </summary>
public sealed class AssetIntakeLinkSource(IDbSession session) : ILinkableDocumentSource
{
    public string Module => FixedAssetDocumentTypes.Module;

    public string DocumentType => FixedAssetDocumentTypes.AssetIntake;

    public async Task<IReadOnlyList<SourceDocumentRow>> FindAvailableAsync(SourceQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        var rows = await session.Connection.QueryAsync<FindRow>(session.Proc("fa.usp_AssetIntake_Source", new
        {
            CompanyId = query.CompanyId, Mode = (byte)1, Statuses = JsonSerializer.Serialize(query.Statuses), query.PartnerId,
        }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new SourceDocumentRow(r.DocumentId, r.Number ?? string.Empty, DateOnly.FromDateTime(r.DocDate), r.Status, r.PartnerId,
            r.PartnerName, r.CurrencyCode?.Trim()))];
    }

    public async Task<IReadOnlyList<SourceLineRow>> GetLinesAsync(int companyId, IReadOnlyCollection<long> documentIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(documentIds);
        var rows = await session.Connection.QueryAsync<LineRow>(session.Proc("fa.usp_AssetIntake_Source", new { CompanyId = companyId, Mode = (byte)2, Ids = JsonSerializer.Serialize(documentIds) }, ct))
            .ConfigureAwait(false);
        return [.. rows.Select(r => new SourceLineRow(r.DocumentId, r.LineId, r.DocumentStatus, r.Qty, null, null, r.Label, r.Unit))];
    }

    private sealed record FindRow(long DocumentId, string? Number, DateTime DocDate, byte Status, int? PartnerId, string? PartnerName, string? CurrencyCode);

    private sealed record LineRow(long DocumentId, long LineId, byte DocumentStatus, decimal Qty, string Label, string Unit);
}

/// <summary>
/// Compunerea fiselor nepuse in functiune ca document sursa al PIF-ului (02.15 M4 3.4, raspunsul 10, plan 5.1): PIF-ul consuma tinta compunerii,
/// o bucata (grupul COMMISSION).
/// </summary>
public sealed class AssetRestructureLinkSource(IDbSession session) : ILinkableDocumentSource
{
    public string Module => FixedAssetDocumentTypes.Module;

    public string DocumentType => FixedAssetDocumentTypes.AssetRestructure;

    public async Task<IReadOnlyList<SourceDocumentRow>> FindAvailableAsync(SourceQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        var rows = await session.Connection.QueryAsync<FindRow>(session.Proc("fa.usp_AssetRestructure_Source", new
        {
            CompanyId = query.CompanyId, Mode = (byte)1, Statuses = JsonSerializer.Serialize(query.Statuses),
        }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new SourceDocumentRow(r.DocumentId, r.Number ?? string.Empty, DateOnly.FromDateTime(r.DocDate), r.Status, null, null,
            null))];
    }

    public async Task<IReadOnlyList<SourceLineRow>> GetLinesAsync(int companyId, IReadOnlyCollection<long> documentIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(documentIds);
        var rows = await session.Connection.QueryAsync<LineRow>(session.Proc("fa.usp_AssetRestructure_Source", new { CompanyId = companyId, Mode = (byte)2, Ids = JsonSerializer.Serialize(documentIds) }, ct))
            .ConfigureAwait(false);
        return [.. rows.Select(r => new SourceLineRow(r.DocumentId, r.LineId, r.DocumentStatus, r.Qty, null, null, r.Label, r.Unit))];
    }

    private sealed record FindRow(long DocumentId, string? Number, DateTime DocDate, byte Status);

    private sealed record LineRow(long DocumentId, long LineId, byte DocumentStatus, decimal Qty, string Label, string Unit);
}

/// <summary>Cate intrari, PIF-uri, investitii si costuri de investitie folosesc o tranzactie: o tranzactie folosita nu-si schimba comportamentul (Nucleu 3.6.1, 50047).</summary>
public sealed class FixedAssetUsageProbe(IDbSession session) : ITransactionUsageProbe
{
    public Task<int> CountDocumentsAsync(int transactionTypeId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(session.Sql("""
            SELECT (SELECT COUNT(*) FROM fa.AssetIntake WHERE TransactionTypeId = @Id) + (SELECT COUNT(*) FROM fa.AssetCommissioning WHERE TransactionTypeId = @Id)
                + (SELECT COUNT(*) FROM fa.ConstructionInProgress WHERE TransactionTypeId = @Id) + (SELECT COUNT(*) FROM fa.ConstructionCost WHERE TransactionTypeId = @Id)
                + (SELECT COUNT(*) FROM fa.AssetTransfer WHERE TransactionTypeId = @Id)
            """, new { Id = transactionTypeId }, ct));
}
