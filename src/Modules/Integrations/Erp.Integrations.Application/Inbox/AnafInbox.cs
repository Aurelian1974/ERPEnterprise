using Erp.Core.Contracts;
using Erp.Integrations.Application.EInvoices;
using Erp.Integrations.Contracts;
using Erp.Integrations.Domain;
using FluentValidation;

namespace Erp.Integrations.Application.Inbox;

// Integrari I3 (02.14, 3.4, 4.4, 4.8, 11): e-Factura primita. Sincronizarea paginata a listei SPV (P si R), descarcarea ZIP-urilor si predarea lor prin
// FacturaDescarcataSPV (Achizitii, inboxul A5) si MesajCumparatorSPV (Vanzari); ecranul i2-01 cu mesajele si cererile firmei.

/// <summary>O firma de sincronizat (intg.usp_AnafCompany_InboxDue).</summary>
public sealed record AnafInboxDue(int CompanyId, int ConnectionId, string Cif, DateTime? InboxSyncedUntil, int InboxFailures);

/// <summary>Un mesaj primit inca nepredat (intg.usp_AnafMessage_Pending).</summary>
public sealed record AnafPendingMessage(long Id, int ConnectionId, long AnafId, char Kind, long? UploadIndex, string? IssuerCif, DateTime CreatedAtAnaf,
    int? ZipAttachmentId);

/// <summary>Firmele cu mesaje primite nedescarcate de peste 24 de ore (alerta 4.8).</summary>
public sealed record AnafUndownloaded(int CompanyId, int Count, DateTime Oldest);

/// <summary>Un mesaj SPV pe ecranul i2-01, cu cererea pe care o raspunde (pentru T/E).</summary>
public sealed record AnafMessageDto(long Id, long AnafId, string Kind, long? UploadIndex, string? IssuerCif, string? BuyerCif, DateTime CreatedAtAnaf, string? Details,
    DateTime? DownloadedAt, int? ZipAttachmentId, DateTime? HandedOverAt, byte Status, Guid? RequestId, string? SourceModule, string? SourceDocumentType,
    long? SourceDocumentId);

/// <summary>O cerere catre ANAF pe ecranul i2-01: documentul sursa, incercarile, eroarea si raspunsul.</summary>
public sealed record AnafRequestRowDto(long Id, Guid RequestId, AnafRequestKind Kind, string SourceModule, string SourceDocumentType, long SourceDocumentId,
    short SourceAttempt, AnafRequestStatus Status, long? UploadIndex, long? DownloadId, int Attempts, DateTime? NextAttemptAt, string? LastError, DateTime CreatedAt,
    long? ResponseMessageId, int? ResponseZipAttachmentId);

/// <summary>Rezultatul unei sincronizari: mesajele P/R listate in interval, cele predate, cele cu eroare la descarcare si eroarea listei.</summary>
public sealed record AnafInboxSyncResult(int Listed, int HandedOver, int DownloadErrors, string? Error);

/// <summary>Un fisier de descarcat (ZIP-ul SPV).</summary>
public sealed record AnafFile(string FileName, string ContentType, byte[] Content);

/// <summary>Inboxul SPV si listele ecranului i2-01 (intg.usp_AnafCompany_Inbox*, intg.usp_AnafMessage_*, intg.usp_AnafRequest_List/Retry).</summary>
public interface IAnafInboxStore
{
    Task<IReadOnlyList<AnafInboxDue>> DueAsync(int? companyId, CancellationToken ct);

    /// <summary>Rezultatul rularii; intoarce rularile esuate la rand.</summary>
    Task<int> SetResultAsync(int companyId, DateTime runAt, DateTime? syncedUntil, string? error, CancellationToken ct);

    Task<IReadOnlyList<AnafPendingMessage>> PendingAsync(int companyId, CancellationToken ct);

    Task SetZipAsync(long id, int zipAttachmentId, DateTime at, CancellationToken ct);

    Task SetStatusAsync(long id, byte status, DateTime at, CancellationToken ct);

    Task<IReadOnlyList<AnafUndownloaded>> UndownloadedAsync(DateTime before, CancellationToken ct);

    Task<IReadOnlyList<AnafMessageDto>> ListMessagesAsync(int companyId, DateTime? from, DateTime? to, char? kind, byte? status, long? id, CancellationToken ct);

    Task<IReadOnlyList<AnafRequestRowDto>> ListRequestsAsync(int companyId, DateTime? from, DateTime? to, AnafRequestStatus? status, CancellationToken ct);

    Task RetryRequestAsync(int companyId, long id, CancellationToken ct);
}

/// <summary>Sincronizarea inboxului unei firme (implementata in Infrastructure: lista SPV si descarcarile, fara tranzactie pe durata HTTP).</summary>
public interface IAnafInboxSync
{
    Task<AnafInboxSyncResult> SyncAsync(int companyId, CancellationToken ct);
}

/// <summary>Tipurile notificarilor Integrarilor din catalogul Nucleului (Erp.Core.Application NotificationTypes, 4.8).</summary>
public static class IntegrationsNotifications
{
    public const string RequestAbandoned = "Intg.RequestAbandoned";
    public const string InboxSyncFailing = "Intg.InboxSyncFailing";
    public const string MessagesUndownloaded = "Intg.MessagesUndownloaded";

    /// <summary>Ecranul mesajelor SPV (i2-01).</summary>
    public const string MessagesLink = "/integrari/mesaje-spv";
}

// ---------- Cereri ----------

/// <summary>Mesajele SPV ale firmei curente (i2-01): perioada (zile, ora Romaniei transformata de client in UTC), tipul si starea.</summary>
[Module(IntegrationsModule.Code)]
[RequiresPermission(IntegrationsPermissions.MessageView)]
public sealed record ListAnafMessages(DateTime? From = null, DateTime? To = null, string? Kind = null, byte? Status = null) : IQuery<IReadOnlyList<AnafMessageDto>>;

/// <summary>Cererile catre ANAF ale firmei curente (i2-01).</summary>
[Module(IntegrationsModule.Code)]
[RequiresPermission(IntegrationsPermissions.MessageView)]
public sealed record ListAnafRequests(DateTime? From = null, DateTime? To = null, AnafRequestStatus? Status = null) : IQuery<IReadOnlyList<AnafRequestRowDto>>;

/// <summary>ZIP-ul unui mesaj SPV al firmei curente (factura si semnatura MF, sau erorile).</summary>
[Module(IntegrationsModule.Code)]
[RequiresPermission(IntegrationsPermissions.MessageView)]
public sealed record GetAnafMessageZip(long Id) : IQuery<AnafFile>;

/// <summary>„Sincronizeaza acum” (i2-01): lista SPV si descarcarile firmei curente, in afara tranzactiei; rezultatele se scriu prin comenzile modulului.</summary>
[Module(IntegrationsModule.Code)]
[RequiresPermission(IntegrationsPermissions.MessageRetry)]
public sealed record SyncAnafInboxNow : IQuery<AnafInboxSyncResult>;

/// <summary>„Reincearca” o cerere cu eroare de transmitere: devine scadenta pentru jobul de incarcare.</summary>
[Module(IntegrationsModule.Code)]
[RequiresPermission(IntegrationsPermissions.MessageRetry)]
[Audited("Intg.AnafRequest.Retry")]
public sealed record RetryAnafRequest(long Id) : ICommand<bool>;

/// <summary>Un mesaj primit descarcat: ZIP-ul devine atasamentul mesajului, evenimentul de predare intra in outbox, mesajul trece in „Predat”.</summary>
[Module(IntegrationsModule.Code)]
[RequiresPermission(IntegrationsPermissions.MessageRetry)]
public sealed record RecordAnafReceivedMessage(long Id, byte[] Zip) : ICommand<bool>;

public sealed class ListAnafMessagesValidator : AbstractValidator<ListAnafMessages>
{
    public ListAnafMessagesValidator()
    {
        RuleFor(x => x.Kind).Must(k => k is null or "T" or "E" or "P" or "R").WithMessage("Tipul mesajului este T, E, P sau R.");
        RuleFor(x => x.Status).InclusiveBetween((byte)1, (byte)4).When(x => x.Status is not null);
    }
}

internal sealed class ListAnafMessagesHandler(IAnafInboxStore store, ICurrentContext context) : IQueryHandler<ListAnafMessages, IReadOnlyList<AnafMessageDto>>
{
    public Task<IReadOnlyList<AnafMessageDto>> Handle(ListAnafMessages request, CancellationToken cancellationToken) =>
        store.ListMessagesAsync(context.CompanyId, request.From, request.To, request.Kind?[0], request.Status, null, cancellationToken);
}

internal sealed class ListAnafRequestsHandler(IAnafInboxStore store, ICurrentContext context) : IQueryHandler<ListAnafRequests, IReadOnlyList<AnafRequestRowDto>>
{
    public Task<IReadOnlyList<AnafRequestRowDto>> Handle(ListAnafRequests request, CancellationToken cancellationToken) =>
        store.ListRequestsAsync(context.CompanyId, request.From, request.To, request.Status, cancellationToken);
}

internal sealed class GetAnafMessageZipHandler(IAnafInboxStore store, IAttachmentStore attachments, ICurrentContext context)
    : IQueryHandler<GetAnafMessageZip, AnafFile>
{
    public async Task<AnafFile> Handle(GetAnafMessageZip request, CancellationToken cancellationToken)
    {
        var message = (await store.ListMessagesAsync(context.CompanyId, null, null, null, null, request.Id, cancellationToken).ConfigureAwait(false)).SingleOrDefault();
        if (message?.ZipAttachmentId is not { } zip)
        {
            throw new ErpException(ErpErrorKind.NotFound, "INTG_MESSAGE_NOT_FOUND", "Mesajul SPV nu există sau nu este descărcat.");
        }

        await using var stream = await attachments.OpenAsync(zip, cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
        return new AnafFile($"{message.AnafId}.zip", "application/zip", buffer.ToArray());
    }
}

internal sealed class SyncAnafInboxNowHandler(IAnafInboxSync sync, ICurrentContext context) : IQueryHandler<SyncAnafInboxNow, AnafInboxSyncResult>
{
    public Task<AnafInboxSyncResult> Handle(SyncAnafInboxNow request, CancellationToken cancellationToken) => sync.SyncAsync(context.CompanyId, cancellationToken);
}

internal sealed class RetryAnafRequestHandler(IAnafInboxStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<RetryAnafRequest, bool>
{
    public async Task<bool> Handle(RetryAnafRequest request, CancellationToken cancellationToken)
    {
        await store.RetryRequestAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false);
        audit.Describe("Intg.AnafRequest", request.Id, new { Retry = true });
        return true;
    }
}

internal sealed class RecordAnafReceivedMessageHandler(IAnafInboxStore store, IAttachmentStore attachments, IOutbox outbox, ICurrentContext context,
    TimeProvider clock) : ICommandHandler<RecordAnafReceivedMessage, bool>
{
    public async Task<bool> Handle(RecordAnafReceivedMessage request, CancellationToken cancellationToken)
    {
        var message = (await store.PendingAsync(context.CompanyId, cancellationToken).ConfigureAwait(false)).FirstOrDefault(m => m.Id == request.Id);
        if (message is null)
        {
            // Predat deja (alt job sau redescarcare): nimic de facut.
            return false;
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var zip = message.ZipAttachmentId;
        if (zip is null)
        {
            using var content = new MemoryStream(request.Zip);
            zip = await attachments.SaveAsync(RecordAnafEInvoiceResultHandler.MessageEntityType, message.Id, $"{message.AnafId}.zip", "application/zip", content,
                cancellationToken).ConfigureAwait(false);
            await store.SetZipAsync(message.Id, zip.Value, now, cancellationToken).ConfigureAwait(false);
        }

        IntegrationEvent evt = message.Kind == 'P'
            ? new FacturaDescarcataSPV(message.AnafId, message.UploadIndex, message.IssuerCif ?? string.Empty, zip.Value, message.CreatedAtAnaf)
            : new MesajCumparatorSPV(message.AnafId, message.UploadIndex, zip.Value);
        await outbox.EnqueueAsync(evt with { CompanyId = context.CompanyId, CorrelationId = context.CorrelationId }, cancellationToken).ConfigureAwait(false);
        await store.SetStatusAsync(message.Id, 3, now, cancellationToken).ConfigureAwait(false);
        return true;
    }
}
