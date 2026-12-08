using Erp.Core.Contracts;
using Erp.Integrations.Domain;
using Erp.Sales.Contracts;

namespace Erp.Integrations.Application.EInvoices;

// Integrari I2 (02.14, 3.3, 4.3, 5): e-Factura emisa. Portul Vanzarilor pune cererea in coada (fara HTTP in tranzactie, decizia 3); joburile o incarca si
// ii urmaresc starea in afara tranzactiei, iar rezultatele se scriu prin comenzile de mai jos (tranzactie proprie, evenimentele de raspuns in outbox).

/// <summary>O cerere noua (intg.usp_AnafRequest_Enqueue).</summary>
public sealed record AnafRequestNew(Guid RequestId, int CompanyId, AnafRequestKind Kind, string SourceModule, string SourceDocumentType, long SourceDocumentId,
    short SourceAttempt, string Endpoint, string? BuyerCif, string? Uit = null, DateOnly? UitValidUntil = null);

/// <summary>O cerere luata de un job (intg.usp_AnafRequest_Claim), cu conexiunea si CIF-ul firmei.</summary>
public sealed record AnafRequestDue(long Id, Guid RequestId, int CompanyId, AnafRequestKind Kind, string SourceModule, string SourceDocumentType,
    long SourceDocumentId, short SourceAttempt, string Endpoint, int? PayloadAttachmentId, long? UploadIndex, string? BuyerCif, DateTime? FirstUploadAt,
    bool UploadOutcomeUnknown, int Attempts, int ConnectionId, string Cif);

/// <summary>Starea unei cereri (intg.usp_AnafRequest_Get).</summary>
public sealed record AnafRequestDto(long Id, Guid RequestId, int CompanyId, AnafRequestKind Kind, string SourceModule, string SourceDocumentType,
    long SourceDocumentId, short SourceAttempt, AnafRequestStatus Status, long? UploadIndex, long? DownloadId, int Attempts, string? LastError, int CreatedBy);

/// <summary>Rezultatul unei incarcari esuate: starea (5 sau 6), incercarile si daca se publica EFacturaEroareTransmitere.</summary>
public sealed record AnafRequestFailure(AnafRequestStatus Status, int Attempts, bool Publish);

/// <summary>Un mesaj SPV de pastrat (intg.usp_AnafMessage_Upsert).</summary>
public sealed record AnafMessageNew(int ConnectionId, long AnafId, int CompanyId, string Cif, char Kind, long? UploadIndex, string? IssuerCif, string? BuyerCif,
    DateTime CreatedAtAnaf, string? Details, int? ZipAttachmentId, DateTime? DownloadedAt);

/// <summary>Faza jobului: incarcarea cererilor din coada sau verificarea starii celor incarcate.</summary>
public enum AnafRequestPhase : byte
{
    Upload = 1,
    Status = 2,
}

/// <summary>Coada de cereri catre ANAF (intg.usp_AnafRequest_*).</summary>
public interface IAnafRequestStore
{
    /// <summary>55101 daca documentul are deja o trimitere incarcata sau cu rezultat necunoscut.</summary>
    Task<long> EnqueueAsync(AnafRequestNew request, int userId, CancellationToken ct);

    Task SetPayloadAsync(long id, int attachmentId, CancellationToken ct);

    Task<IReadOnlyList<AnafRequestDue>> ClaimAsync(AnafRequestPhase phase, AnafRequestKind kindFrom, AnafRequestKind kindTo, DateTime now, DateTime leaseUntil,
        int take, CancellationToken ct);

    Task<bool> SetUploadedAsync(long id, long uploadIndex, DateTime nextAttemptAt, CancellationToken ct);

    Task<bool> SetResultAsync(long id, AnafRequestStatus status, long? downloadId, long? responseMessageId, string? error, CancellationToken ct);

    Task<AnafRequestFailure> SetFailedAsync(long id, string error, bool outcomeUnknown, DateTime nextAttemptAt, int maxAttempts, CancellationToken ct);

    Task PostponeAsync(long id, DateTime nextAttemptAt, string? error, CancellationToken ct);

    Task<AnafRequestDto?> GetAsync(long id, CancellationToken ct);

    /// <summary>Dintre indexii dati, cei deja legati de o cerere.</summary>
    Task<IReadOnlySet<long>> LinkedIndexesAsync(IReadOnlyCollection<long> indexes, CancellationToken ct);
}

/// <summary>Mesajele SPV (intg.usp_AnafMessage_*).</summary>
public interface IAnafMessageStore
{
    Task<(long Id, int? ZipAttachmentId)> UpsertAsync(AnafMessageNew message, CancellationToken ct);
}

/// <summary>Firma si serviciile ei ANAF, pentru porturi (intg.usp_AnafCompany_Service).</summary>
public sealed record AnafCompanyService(int CompanyId, int ConnectionId, string Cif, bool EInvoiceSendEnabled, bool EInvoiceInboxEnabled, bool ETransportEnabled,
    AnafConnectionStatus ConnectionStatus)
{
    /// <summary>Conexiunea poate fi folosita (activa sau „Expira curand”, 02.14 6).</summary>
    public bool CanSend => AnafTokenRules.CanCall(ConnectionStatus);
}

public interface IAnafCompanyServiceReader
{
    Task<AnafCompanyService?> GetAsync(int companyId, CancellationToken ct);
}

// ---------- Rezultatele joburilor (contextul de sistem al firmei cererii) ----------

/// <summary>Incarcarea reusita sau legata dupa un timeout: „Incarcata” si EFacturaTrimisa (o data).</summary>
[Module(IntegrationsModule.Code)]
[RequiresPermission(IntegrationsPermissions.MessageRetry)]
public sealed record RecordAnafUpload(long Id, long UploadIndex) : ICommand<bool>;

/// <summary>Incarcarea esuata: „Eroare de transmitere” cu reluare, „Abandonata” la MaxAttempts (sau imediat, cand cautarea in lista e ambigua).</summary>
[Module(IntegrationsModule.Code)]
[RequiresPermission(IntegrationsPermissions.MessageRetry)]
public sealed record RecordAnafUploadFailure(long Id, string Error, bool OutcomeUnknown, bool Abandon = false) : ICommand<AnafRequestStatus>;

/// <summary>
/// Raspunsul ANAF al cererii: validata (ZIP-ul cu factura si semnatura MF) sau respinsa (XML nepreluat la incarcare, ori stareMesaj nok cu ZIP-ul erorilor).
/// ZIP-ul devine atasamentul mesajului SPV; EFacturaValidata sau EFacturaRespinsa (o data).
/// </summary>
[Module(IntegrationsModule.Code)]
[RequiresPermission(IntegrationsPermissions.MessageRetry)]
public sealed record RecordAnafEInvoiceResult(long Id, bool Valid, long? DownloadId, byte[]? Zip, IReadOnlyList<string> Messages) : ICommand<bool>;

internal sealed class RecordAnafUploadHandler(IAnafRequestStore requests, IOutbox outbox, ICurrentContext context, TimeProvider clock)
    : ICommandHandler<RecordAnafUpload, bool>
{
    /// <summary>Prima intrebare de stare la un minut dupa incarcare.</summary>
    public static readonly TimeSpan FirstStatusCheck = TimeSpan.FromMinutes(1);

    public async Task<bool> Handle(RecordAnafUpload request, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        if (!await requests.SetUploadedAsync(request.Id, request.UploadIndex, now + FirstStatusCheck, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        var r = await AnafRequestEvents.GetAsync(requests, request.Id, cancellationToken).ConfigureAwait(false);
        await outbox.EnqueueAsync(new EFacturaTrimisa(r.RequestId, r.SourceModule, r.SourceDocumentId, r.SourceAttempt, request.UploadIndex)
        {
            CompanyId = r.CompanyId, CorrelationId = context.CorrelationId,
        }, cancellationToken).ConfigureAwait(false);
        return true;
    }
}

internal sealed class RecordAnafUploadFailureHandler(IAnafRequestStore requests, Settings.IIntegrationSettingsStore settings, IOutbox outbox,
    INotificationService notifications, ICurrentContext context, TimeProvider clock) : ICommandHandler<RecordAnafUploadFailure, AnafRequestStatus>
{
    public async Task<AnafRequestStatus> Handle(RecordAnafUploadFailure request, CancellationToken cancellationToken)
    {
        var before = await AnafRequestEvents.GetAsync(requests, request.Id, cancellationToken).ConfigureAwait(false);
        var max = request.Abandon ? 0 : (await settings.GetAsync(cancellationToken).ConfigureAwait(false)).MaxAttempts;
        var next = clock.GetUtcNow().UtcDateTime + AnafEInvoiceRules.Backoff(before.Attempts + 1);
        var failure = await requests.SetFailedAsync(request.Id, request.Error, request.OutcomeUnknown, next, max, cancellationToken).ConfigureAwait(false);
        if (ETransportRules.IsETransport(before.Kind))
        {
            // e-Transport (I6): cererea ramane „Ceruta” in modulul sursa pana la raspuns; doar abandonul inchide declaratia, cu eroarea.
            if (failure.Status == AnafRequestStatus.Abandoned && failure.Publish)
            {
                await outbox.EnqueueAsync(new ETransportRaspuns(before.RequestId, null, null, request.Error)
                {
                    CompanyId = before.CompanyId, CorrelationId = context.CorrelationId,
                }, cancellationToken).ConfigureAwait(false);
            }
        }
        else if (failure.Publish)
        {
            await outbox.EnqueueAsync(new EFacturaEroareTransmitere(before.RequestId, before.SourceModule, before.SourceDocumentId, before.SourceAttempt,
                request.Error, failure.Attempts, failure.Status == AnafRequestStatus.Abandoned)
            {
                CompanyId = before.CompanyId, CorrelationId = context.CorrelationId,
            }, cancellationToken).ConfigureAwait(false);
        }

        if (failure.Status == AnafRequestStatus.Abandoned)
        {
            // Alerta „Trimitere abandonata” (4.8): emitentul documentului si administratorii firmei, o data pe cerere.
            var notification = new NotificationDto(Inbox.IntegrationsNotifications.RequestAbandoned, "Trimitere ANAF abandonată",
                $"Documentul {before.SourceDocumentType} {before.SourceDocumentId} (încercarea {before.SourceAttempt}) nu a putut fi trimis: {request.Error}",
                Inbox.IntegrationsNotifications.MessagesLink, "Intg.AnafRequest", before.Id, $"intg-request-abandoned-{before.Id}");
            if (before.CreatedBy > 1)
            {
                await notifications.NotifyUsersInCompanyAsync(before.CompanyId, [before.CreatedBy], notification, cancellationToken).ConfigureAwait(false);
            }

            await notifications.NotifyRoleAsync(before.CompanyId, "ADMIN", notification, cancellationToken).ConfigureAwait(false);
        }

        return failure.Status;
    }
}

internal sealed class RecordAnafEInvoiceResultHandler(IAnafRequestStore requests, IAnafMessageStore messages, IAnafCompanyServiceReader companies,
    IAttachmentStore attachments, IOutbox outbox, ICurrentContext context, TimeProvider clock) : ICommandHandler<RecordAnafEInvoiceResult, bool>
{
    public const string MessageEntityType = "Intg.AnafMessage";

    public async Task<bool> Handle(RecordAnafEInvoiceResult request, CancellationToken cancellationToken)
    {
        var r = await AnafRequestEvents.GetAsync(requests, request.Id, cancellationToken).ConfigureAwait(false);
        if (r.Status is AnafRequestStatus.Processed or AnafRequestStatus.Rejected or AnafRequestStatus.Abandoned)
        {
            return false;
        }

        if (request.Valid && (request.DownloadId is null || request.Zip is null || r.UploadIndex is null))
        {
            throw new InvalidOperationException("Răspunsul validat are indexul, id-ul de descărcare și arhiva.");
        }

        long? messageId = null;
        int? zipId = null;
        if (request.DownloadId is { } downloadId && request.Zip is { } zip)
        {
            // Mesajul SPV al raspunsului (T validata, E erori), cu ZIP-ul ca atasament al mesajului.
            var service = await companies.GetAsync(r.CompanyId, cancellationToken).ConfigureAwait(false)
                ?? throw new ErpException(ErpErrorKind.Conflict, IntegrationsErrors.ConnectionNotFound, "Firma nu mai are conexiune ANAF.");
            var now = clock.GetUtcNow().UtcDateTime;
            var message = new AnafMessageNew(service.ConnectionId, downloadId, r.CompanyId, service.Cif, request.Valid ? 'T' : 'E', r.UploadIndex, service.Cif,
                null, now, null, null, null);
            var (id, existingZip) = await messages.UpsertAsync(message, cancellationToken).ConfigureAwait(false);
            zipId = existingZip;
            if (zipId is null)
            {
                using var content = new MemoryStream(zip);
                zipId = await attachments.SaveAsync(MessageEntityType, id, $"{downloadId}.zip", "application/zip", content, cancellationToken).ConfigureAwait(false);
                await messages.UpsertAsync(message with { ZipAttachmentId = zipId, DownloadedAt = now }, cancellationToken).ConfigureAwait(false);
            }

            messageId = id;
        }

        var error = request.Valid ? null : string.Join(" ", request.Messages);
        if (!await requests.SetResultAsync(r.Id, request.Valid ? AnafRequestStatus.Processed : AnafRequestStatus.Rejected, request.DownloadId, messageId, error,
            cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        IntegrationEvent evt = request.Valid
            ? new EFacturaValidata(r.RequestId, r.SourceModule, r.SourceDocumentId, r.SourceAttempt, r.UploadIndex!.Value, request.DownloadId!.Value, zipId!.Value)
            : new EFacturaRespinsa(r.RequestId, r.SourceModule, r.SourceDocumentId, r.SourceAttempt, r.UploadIndex,
                request.Messages.Count > 0 ? request.Messages : ["ANAF a respins factura fără mesaj."], zipId);
        await outbox.EnqueueAsync(evt with { CompanyId = r.CompanyId, CorrelationId = context.CorrelationId }, cancellationToken).ConfigureAwait(false);
        return true;
    }
}

internal static class AnafRequestEvents
{
    public static async Task<AnafRequestDto> GetAsync(IAnafRequestStore requests, long id, CancellationToken ct) =>
        await requests.GetAsync(id, ct).ConfigureAwait(false)
        ?? throw new ErpException(ErpErrorKind.NotFound, "INTG_REQUEST_NOT_FOUND", "Cererea către ANAF nu există.");
}
