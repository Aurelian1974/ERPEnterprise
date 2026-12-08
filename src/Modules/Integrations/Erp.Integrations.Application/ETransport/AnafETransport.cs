using Erp.Core.Contracts;
using Erp.Integrations.Application.EInvoices;
using Erp.Integrations.Domain;
using Erp.Sales.Contracts;

namespace Erp.Integrations.Application.ETransport;

// Integrari I6 (02.14, 3.3, 4.7): RO e-Transport. Portul IETransportGateway pune cererea in coada (tipurile 3–7, fara HTTP in tranzactia modulului
// sursa); joburile intg-etransport-send si intg-etransport-status o incarca si ii urmaresc starea, iar raspunsul ajunge in modulul sursa prin
// ETransportRaspuns (UIT-ul si valabilitatea, sau erorile).

/// <summary>O cerere e-Transport (intg.usp_AnafRequest_ETransport), cu UIT-ul, valabilitatea si fisierul declaratiei.</summary>
public sealed record ETransportRequestInfo(long Id, Guid RequestId, int CompanyId, AnafRequestKind Kind, string SourceModule, string SourceDocumentType,
    long SourceDocumentId, string? Uit, DateOnly? UitValidUntil, int? PayloadAttachmentId);

/// <summary>UIT-ul cererilor e-Transport (intg.usp_AnafRequest_SetUit, intg.usp_AnafRequest_ETransport).</summary>
public interface IETransportRequestStore
{
    Task SetUitAsync(long id, string uit, CancellationToken ct);

    Task<ETransportRequestInfo?> GetAsync(long id, CancellationToken ct);

    /// <summary>Ultima notificare sau corectie prelucrata a UIT-ului firmei (declaratia in vigoare).</summary>
    Task<ETransportRequestInfo?> LatestAsync(int companyId, string uit, CancellationToken ct);
}

/// <summary>Incarcarea reusita: „Incarcata” cu indexul si, la notificare, UIT-ul intors (valid dupa stareMesaj ok). Fara eveniment.</summary>
[Module(IntegrationsModule.Code)]
[RequiresPermission(IntegrationsPermissions.MessageRetry)]
public sealed record RecordETransportUpload(long Id, long UploadIndex, string? Uit) : ICommand<bool>;

/// <summary>Rezultatul ANAF: prelucrata (UIT-ul valid, cu valabilitatea) sau respinsa (erorile); ETransportRaspuns o data.</summary>
[Module(IntegrationsModule.Code)]
[RequiresPermission(IntegrationsPermissions.MessageRetry)]
public sealed record RecordETransportResult(long Id, bool Ok, IReadOnlyList<string> Errors) : ICommand<bool>;

internal sealed class RecordETransportUploadHandler(IAnafRequestStore requests, IETransportRequestStore etransport, TimeProvider clock)
    : ICommandHandler<RecordETransportUpload, bool>
{
    public async Task<bool> Handle(RecordETransportUpload request, CancellationToken cancellationToken)
    {
        var next = clock.GetUtcNow().UtcDateTime + RecordAnafUploadHandler.FirstStatusCheck;
        var changed = await requests.SetUploadedAsync(request.Id, request.UploadIndex, next, cancellationToken).ConfigureAwait(false);
        if (request.Uit is { Length: 16 } uit)
        {
            await etransport.SetUitAsync(request.Id, uit.ToUpperInvariant(), cancellationToken).ConfigureAwait(false);
        }

        return changed;
    }
}

internal sealed class RecordETransportResultHandler(IAnafRequestStore requests, IETransportRequestStore etransport, IOutbox outbox, ICurrentContext context)
    : ICommandHandler<RecordETransportResult, bool>
{
    public async Task<bool> Handle(RecordETransportResult request, CancellationToken cancellationToken)
    {
        var r = await etransport.GetAsync(request.Id, cancellationToken).ConfigureAwait(false)
            ?? throw new ErpException(ErpErrorKind.NotFound, "INTG_REQUEST_NOT_FOUND", "Cererea e-Transport nu există.");
        var errors = request.Ok ? null : string.Join(" ", request.Errors.Count > 0 ? request.Errors : ["ANAF a respins declarația fără mesaj."]);
        if (request.Ok && r.Uit is null)
        {
            // Notificarea prelucrata fara UIT (raspuns neasteptat la incarcare): nu se poate da un cod; utilizatorul il ia din SPV.
            errors = "ANAF a prelucrat declarația, dar codul UIT nu a fost primit la încărcare; verificați declarația în SPV.";
        }

        var ok = errors is null;
        if (!await requests.SetResultAsync(r.Id, ok ? AnafRequestStatus.Processed : AnafRequestStatus.Rejected, null, null, errors, cancellationToken)
            .ConfigureAwait(false))
        {
            return false;
        }

        await outbox.EnqueueAsync(new ETransportRaspuns(r.RequestId, ok ? r.Uit : null, ok ? r.UitValidUntil : null, errors)
        {
            CompanyId = r.CompanyId, CorrelationId = context.CorrelationId,
        }, cancellationToken).ConfigureAwait(false);
        return true;
    }
}
