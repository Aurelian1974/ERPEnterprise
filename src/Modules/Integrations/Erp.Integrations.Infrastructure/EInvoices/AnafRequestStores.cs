using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Integrations.Application.EInvoices;
using Erp.Integrations.Domain;
using Erp.Integrations.Infrastructure.Connections;

namespace Erp.Integrations.Infrastructure.EInvoices;

/// <summary>Coada de cereri prin intg.usp_AnafRequest_* (02.14, 3.3).</summary>
public sealed class AnafRequestStore(IDbSession session) : IAnafRequestStore
{
    public Task<long> EnqueueAsync(AnafRequestNew request, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        return session.Connection.QuerySingleAsync<long>(Command("intg.usp_AnafRequest_Enqueue", new
        {
            request.RequestId, request.CompanyId, Kind = (byte)request.Kind, request.SourceModule, request.SourceDocumentType, request.SourceDocumentId,
            request.SourceAttempt, request.Endpoint, request.BuyerCif, UserId = userId, request.Uit,
            UitValidUntil = request.UitValidUntil?.ToDateTime(TimeOnly.MinValue),
        }, ct));
    }

    public Task SetPayloadAsync(long id, int attachmentId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("intg.usp_AnafRequest_SetPayload", new { Id = id, PayloadAttachmentId = attachmentId }, ct));

    public async Task<IReadOnlyList<AnafRequestDue>> ClaimAsync(AnafRequestPhase phase, AnafRequestKind kindFrom, AnafRequestKind kindTo, DateTime now,
        DateTime leaseUntil, int take, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<DueRow>(Command("intg.usp_AnafRequest_Claim", new
        {
            Phase = (byte)phase, KindFrom = (byte)kindFrom, KindTo = (byte)kindTo, Now = now, LeaseUntil = leaseUntil, Take = take,
        }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new AnafRequestDue(r.Id, r.RequestId, r.CompanyId, (AnafRequestKind)r.Kind, r.SourceModule, r.SourceDocumentType,
            r.SourceDocumentId, r.SourceAttempt, r.Endpoint, r.PayloadAttachmentId, r.UploadIndex, r.BuyerCif, AnafConnectionStore.Utc(r.FirstUploadAt),
            r.UploadOutcomeUnknown, r.Attempts, r.ConnectionId, r.Cif))];
    }

    public Task<bool> SetUploadedAsync(long id, long uploadIndex, DateTime nextAttemptAt, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<bool>(Command("intg.usp_AnafRequest_SetUploaded",
            new { Id = id, UploadIndex = uploadIndex, NextAttemptAt = nextAttemptAt }, ct));

    public Task<bool> SetResultAsync(long id, AnafRequestStatus status, long? downloadId, long? responseMessageId, string? error, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<bool>(Command("intg.usp_AnafRequest_SetResult", new
        {
            Id = id, Status = (byte)status, DownloadId = downloadId, ResponseMessageId = responseMessageId, Error = error,
        }, ct));

    public async Task<AnafRequestFailure> SetFailedAsync(long id, string error, bool outcomeUnknown, DateTime nextAttemptAt, int maxAttempts,
        CancellationToken ct)
    {
        var row = await session.Connection.QuerySingleAsync<FailureRow>(Command("intg.usp_AnafRequest_SetFailed", new
        {
            Id = id, Error = error, OutcomeUnknown = outcomeUnknown, NextAttemptAt = nextAttemptAt, MaxAttempts = maxAttempts,
        }, ct)).ConfigureAwait(false);
        return new AnafRequestFailure((AnafRequestStatus)row.Status, row.Attempts, row.Publish);
    }

    public Task PostponeAsync(long id, DateTime nextAttemptAt, string? error, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("intg.usp_AnafRequest_Postpone", new { Id = id, NextAttemptAt = nextAttemptAt, Error = error }, ct));

    public async Task<AnafRequestDto?> GetAsync(long id, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleOrDefaultAsync<Row>(Command("intg.usp_AnafRequest_Get", new { Id = id }, ct)).ConfigureAwait(false);
        return r is null ? null : new AnafRequestDto(r.Id, r.RequestId, r.CompanyId, (AnafRequestKind)r.Kind, r.SourceModule, r.SourceDocumentType,
            r.SourceDocumentId, r.SourceAttempt, (AnafRequestStatus)r.Status, r.UploadIndex, r.DownloadId, r.Attempts, r.LastError, r.CreatedBy);
    }

    public async Task<IReadOnlySet<long>> LinkedIndexesAsync(IReadOnlyCollection<long> indexes, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(indexes);
        if (indexes.Count == 0)
        {
            return new HashSet<long>();
        }

        var linked = await session.Connection.QueryAsync<long>(Command("intg.usp_AnafRequest_LinkedIndexes",
            new { Indexes = string.Join(',', indexes) }, ct)).ConfigureAwait(false);
        return linked.ToHashSet();
    }

    private CommandDefinition Command(string procedure, object? parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record DueRow(long Id, Guid RequestId, int CompanyId, byte Kind, string SourceModule, string SourceDocumentType, long SourceDocumentId,
        short SourceAttempt, string Endpoint, int? PayloadAttachmentId, long? UploadIndex, string? BuyerCif, DateTime? FirstUploadAt, bool UploadOutcomeUnknown,
        int Attempts, int ConnectionId, string Cif);

    private sealed record Row(long Id, Guid RequestId, int CompanyId, byte Kind, string SourceModule, string SourceDocumentType, long SourceDocumentId,
        short SourceAttempt, byte Status, long? UploadIndex, long? DownloadId, int Attempts, string? LastError, int CreatedBy);

    private sealed record FailureRow(byte Status, int Attempts, bool Publish);
}

/// <summary>Mesajele SPV prin intg.usp_AnafMessage_* (02.14, 3.4).</summary>
public sealed class AnafMessageStore(IDbSession session) : IAnafMessageStore
{
    public async Task<(long Id, int? ZipAttachmentId)> UpsertAsync(AnafMessageNew message, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);
        var row = await session.Connection.QuerySingleAsync<UpsertRow>(new CommandDefinition("intg.usp_AnafMessage_Upsert", new
        {
            message.ConnectionId, message.AnafId, message.CompanyId, message.Cif, Kind = message.Kind.ToString(), message.UploadIndex, message.IssuerCif,
            message.BuyerCif, message.CreatedAtAnaf, message.Details, message.ZipAttachmentId, message.DownloadedAt,
        }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
        return (row.Id, row.ZipAttachmentId);
    }

    private sealed record UpsertRow(long Id, int? ZipAttachmentId);
}

/// <summary>Serviciile ANAF ale firmei prin intg.usp_AnafCompany_Service (02.14, 6).</summary>
public sealed class AnafCompanyServiceReader(IDbSession session) : IAnafCompanyServiceReader
{
    public async Task<AnafCompanyService?> GetAsync(int companyId, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleOrDefaultAsync<Row>(new CommandDefinition("intg.usp_AnafCompany_Service", new { CompanyId = companyId },
            session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
        return r is null ? null : new AnafCompanyService(r.CompanyId, r.ConnectionId, r.Cif, r.EInvoiceSendEnabled, r.EInvoiceInboxEnabled, r.ETransportEnabled,
            (AnafConnectionStatus)r.ConnectionStatus);
    }

    private sealed record Row(int CompanyId, int ConnectionId, string Cif, bool EInvoiceSendEnabled, bool EInvoiceInboxEnabled, bool ETransportEnabled,
        byte ConnectionStatus);
}
