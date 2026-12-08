using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Integrations.Application.Inbox;
using Erp.Integrations.Domain;
using Erp.Integrations.Infrastructure.Connections;

namespace Erp.Integrations.Infrastructure.Inbox;

/// <summary>Inboxul SPV si listele ecranului i2-01 (02.14, 3.4, 4.4, 11).</summary>
public sealed class AnafInboxStore(IDbSession session) : IAnafInboxStore
{
    public async Task<IReadOnlyList<AnafInboxDue>> DueAsync(int? companyId, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<DueRow>(Command("intg.usp_AnafCompany_InboxDue", new { CompanyId = companyId }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new AnafInboxDue(r.CompanyId, r.ConnectionId, r.Cif, AnafConnectionStore.Utc(r.InboxSyncedUntil), r.InboxFailures))];
    }

    public Task<int> SetResultAsync(int companyId, DateTime runAt, DateTime? syncedUntil, string? error, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(Command("intg.usp_AnafCompany_InboxResult",
            new { CompanyId = companyId, RunAt = runAt, SyncedUntil = syncedUntil, Error = error }, ct));

    public async Task<IReadOnlyList<AnafPendingMessage>> PendingAsync(int companyId, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<PendingRow>(Command("intg.usp_AnafMessage_Pending", new { CompanyId = companyId }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new AnafPendingMessage(r.Id, r.ConnectionId, r.AnafId, r.Kind[0], r.UploadIndex, r.IssuerCif,
            DateTime.SpecifyKind(r.CreatedAtAnaf, DateTimeKind.Utc), r.ZipAttachmentId))];
    }

    public Task SetZipAsync(long id, int zipAttachmentId, DateTime at, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("intg.usp_AnafMessage_SetZip", new { Id = id, ZipAttachmentId = zipAttachmentId, At = at }, ct));

    public Task SetStatusAsync(long id, byte status, DateTime at, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("intg.usp_AnafMessage_SetStatus", new { Id = id, Status = status, At = at }, ct));

    public async Task<IReadOnlyList<AnafUndownloaded>> UndownloadedAsync(DateTime before, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<UndownloadedRow>(Command("intg.usp_AnafMessage_Undownloaded", new { Before = before }, ct))
            .ConfigureAwait(false);
        return [.. rows.Select(r => new AnafUndownloaded(r.CompanyId, r.Count, DateTime.SpecifyKind(r.Oldest, DateTimeKind.Utc)))];
    }

    public async Task<IReadOnlyList<AnafMessageDto>> ListMessagesAsync(int companyId, DateTime? from, DateTime? to, char? kind, byte? status, long? id,
        CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<MessageRow>(Command("intg.usp_AnafMessage_List", new
        {
            CompanyId = companyId, From = from, To = to, Kind = kind?.ToString(), Status = status, Id = id,
        }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new AnafMessageDto(r.Id, r.AnafId, r.Kind, r.UploadIndex, r.IssuerCif, r.BuyerCif, DateTime.SpecifyKind(r.CreatedAtAnaf, DateTimeKind.Utc),
            r.Details, AnafConnectionStore.Utc(r.DownloadedAt), r.ZipAttachmentId, AnafConnectionStore.Utc(r.HandedOverAt), r.Status, r.RequestId, r.SourceModule,
            r.SourceDocumentType, r.SourceDocumentId))];
    }

    public async Task<IReadOnlyList<AnafRequestRowDto>> ListRequestsAsync(int companyId, DateTime? from, DateTime? to, AnafRequestStatus? status, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<RequestRow>(Command("intg.usp_AnafRequest_List", new
        {
            CompanyId = companyId, From = from, To = to, Status = (byte?)status,
        }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new AnafRequestRowDto(r.Id, r.RequestId, (AnafRequestKind)r.Kind, r.SourceModule, r.SourceDocumentType, r.SourceDocumentId,
            r.SourceAttempt, (AnafRequestStatus)r.Status, r.UploadIndex, r.DownloadId, r.Attempts, AnafConnectionStore.Utc(r.NextAttemptAt), r.LastError,
            DateTime.SpecifyKind(r.CreatedAt, DateTimeKind.Utc), r.ResponseMessageId, r.ResponseZipAttachmentId))];
    }

    public Task RetryRequestAsync(int companyId, long id, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("intg.usp_AnafRequest_Retry", new { CompanyId = companyId, Id = id }, ct));

    private CommandDefinition Command(string procedure, object? parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record DueRow(int CompanyId, int ConnectionId, string Cif, DateTime? InboxSyncedUntil, int InboxFailures);

    private sealed record PendingRow(long Id, int ConnectionId, long AnafId, string Kind, long? UploadIndex, string? IssuerCif, DateTime CreatedAtAnaf,
        int? ZipAttachmentId);

    private sealed record UndownloadedRow(int CompanyId, int Count, DateTime Oldest);

    private sealed record MessageRow(long Id, long AnafId, string Kind, long? UploadIndex, string? IssuerCif, string? BuyerCif, DateTime CreatedAtAnaf,
        string? Details, DateTime? DownloadedAt, int? ZipAttachmentId, DateTime? HandedOverAt, byte Status, Guid? RequestId, string? SourceModule,
        string? SourceDocumentType, long? SourceDocumentId);

    private sealed record RequestRow(long Id, Guid RequestId, byte Kind, string SourceModule, string SourceDocumentType, long SourceDocumentId, short SourceAttempt,
        byte Status, long? UploadIndex, long? DownloadId, int Attempts, DateTime? NextAttemptAt, string? LastError, DateTime CreatedAt, long? ResponseMessageId,
        int? ResponseZipAttachmentId);
}
