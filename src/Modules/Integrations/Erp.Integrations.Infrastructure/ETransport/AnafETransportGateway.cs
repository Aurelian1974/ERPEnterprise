using System.Text;
using Erp.Core.Contracts;
using Erp.Integrations.Application;
using Erp.Integrations.Application.EInvoices;
using Erp.Integrations.Application.ETransport;
using Erp.Integrations.Domain;
using Erp.Sales.Contracts;

namespace Erp.Integrations.Infrastructure.ETransport;

/// <summary>
/// Portul e-Transport prin Integrari (02.14, 4.7, 6): pornit pe firma cu licenta Integrari, serviciul e-Transport pornit si conexiunea activa sau „Expira
/// curand”. Fiecare operatie scrie cererea (tipurile 3–7) si XML-ul v2 (atasament al cererii) in tranzactia apelantului, fara HTTP, si intoarce RequestId.
/// O declaratie care nu poate pleca (data peste fereastra de 3 zile, 55501; date lipsa pentru schema, 55502) se inchide pe loc: cererea e „Respinsa” si
/// ETransportRaspuns cu eroarea intra in outbox, fara apel la ANAF. Corectia, stergerea, confirmarea si schimbarea vehiculului cer un UIT obtinut prin
/// integrare (55503 altfel).
/// </summary>
public sealed class AnafETransportGateway(IAnafRequestStore requests, IETransportRequestStore etransport, IAnafCompanyServiceReader companies,
    IAttachmentStore attachments, ICompanyDirectory directory, IOutbox outbox, ILicenseInfo license, ICurrentContext context, TimeProvider clock)
    : IETransportGateway
{
    public const string RequestEntityType = "Intg.AnafRequest";

    private static readonly TimeZoneInfo Romania = TimeZoneInfo.FindSystemTimeZoneById("Europe/Bucharest");

    public async Task<bool> IsEnabledAsync(int companyId, CancellationToken ct) =>
        license.IsModuleActive(IntegrationsModule.Code)
        && await companies.GetAsync(companyId, ct).ConfigureAwait(false) is { ETransportEnabled: true, CanSend: true };

    public async Task<Guid> SubmitAsync(ETransportDeclarationDto declaration, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(declaration);
        var service = await ServiceAsync(declaration.CompanyId, ct).ConfigureAwait(false);
        var validUntil = ETransportRules.UitValidUntil(declaration.TransportDate, declaration.OperationTypeCode);
        var request = new AnafRequestNew(Guid.NewGuid(), declaration.CompanyId, AnafRequestKind.ETransportNotification, declaration.SourceModule,
            declaration.SourceDocumentType, declaration.SourceDocumentId, 1, ETransportRules.Endpoint(service.Cif), null, null, validUntil);
        if (WindowError(declaration.TransportDate) is { } late)
        {
            return await RejectAsync(request, late, ct).ConfigureAwait(false);
        }

        string xml;
        try
        {
            var company = await directory.GetAtAsync(declaration.CompanyId, declaration.TransportDate, ct).ConfigureAwait(false);
            xml = ETransportXml.Notification(declaration, service.Cif, new ETransportOrganizer(company.CountryCode, company.FiscalCode, company.Name));
        }
        catch (ErpException ex) when (ex.Code == ETransportRules.IncompleteCode)
        {
            return await RejectAsync(request, ex.Message, ct).ConfigureAwait(false);
        }

        return await EnqueueAsync(request, xml, ct).ConfigureAwait(false);
    }

    public async Task<Guid> CorrectAsync(string uit, ETransportCorrectionDto correction, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(correction);
        var (service, latest) = await LatestAsync(uit, ct).ConfigureAwait(false);
        var previous = await ReadAsync(latest, ct).ConfigureAwait(false);
        var xml = ETransportXml.Correction(previous, latest.Uit!, correction);
        var (date, operation) = ETransportXml.Read(xml);
        var validUntil = date is { } d ? ETransportRules.UitValidUntil(d, operation ?? string.Empty) : latest.UitValidUntil;
        var request = New(service, latest, AnafRequestKind.ETransportCorrection, validUntil);
        if (correction.TransportDate is { } changed && WindowError(changed) is { } late)
        {
            return await RejectAsync(request, late, ct).ConfigureAwait(false);
        }

        return await EnqueueAsync(request, xml, ct).ConfigureAwait(false);
    }

    public async Task<Guid> CancelAsync(string uit, string reason, CancellationToken ct)
    {
        var (service, latest) = await LatestAsync(uit, ct).ConfigureAwait(false);
        return await EnqueueAsync(New(service, latest, AnafRequestKind.ETransportDeletion, null), ETransportXml.Deletion(service.Cif, latest.Uit!), ct)
            .ConfigureAwait(false);
    }

    public async Task<Guid> ConfirmArrivalAsync(string uit, DateTime arrivedAt, CancellationToken ct)
    {
        var (service, latest) = await LatestAsync(uit, ct).ConfigureAwait(false);
        return await EnqueueAsync(New(service, latest, AnafRequestKind.ETransportConfirmation, latest.UitValidUntil),
            ETransportXml.Confirmation(service.Cif, latest.Uit!, null), ct).ConfigureAwait(false);
    }

    public async Task<Guid> ChangeVehicleAsync(string uit, string vehicleNo, string? trailerNo, DateTime changedAt, CancellationToken ct)
    {
        var (service, latest) = await LatestAsync(uit, ct).ConfigureAwait(false);
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(changedAt.ToUniversalTime(), DateTimeKind.Utc), Romania);
        return await EnqueueAsync(New(service, latest, AnafRequestKind.ETransportVehicleChange, latest.UitValidUntil),
            ETransportXml.VehicleChange(service.Cif, latest.Uit!, vehicleNo, trailerNo, local), ct).ConfigureAwait(false);
    }

    /// <summary>55501: data transportului dupa ziua curenta (ora Romaniei) plus 3 zile.</summary>
    private string? WindowError(DateOnly transportDate)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(clock.GetUtcNow().UtcDateTime, Romania));
        return ETransportRules.IsWithinWindow(transportDate, today)
            ? null
            : $"Data transportului {transportDate:dd.MM.yyyy} este la mai mult de {ETransportRules.MaxDaysAhead} zile de azi; declarația se trimite cel mult cu "
              + $"{ETransportRules.MaxDaysAhead} zile înainte de transport ({ETransportRules.DateWindowCode}).";
    }

    private static AnafRequestNew New(AnafCompanyService service, ETransportRequestInfo latest, AnafRequestKind kind, DateOnly? validUntil) =>
        new(Guid.NewGuid(), latest.CompanyId, kind, latest.SourceModule, latest.SourceDocumentType, latest.SourceDocumentId, 1,
            ETransportRules.Endpoint(service.Cif), null, latest.Uit, validUntil);

    private async Task<AnafCompanyService> ServiceAsync(int companyId, CancellationToken ct) =>
        await companies.GetAsync(companyId, ct).ConfigureAwait(false) is { ETransportEnabled: true } service
            ? service
            : throw new ErpException(ErpErrorKind.Conflict, IntegrationsErrors.ConnectionNotFound, "Firma nu are serviciul e-Transport pornit în Integrări ANAF.");

    private async Task<(AnafCompanyService Service, ETransportRequestInfo Latest)> LatestAsync(string uit, CancellationToken ct)
    {
        var service = await ServiceAsync(context.CompanyId, ct).ConfigureAwait(false);
        var latest = await etransport.LatestAsync(context.CompanyId, ETransportXml.Uit(uit), ct).ConfigureAwait(false);
        return latest is { PayloadAttachmentId: not null }
            ? (service, latest)
            : throw new ErpException(ErpErrorKind.Conflict, IntegrationsErrors.ETransportUitUnknown,
                $"Codul UIT {uit} nu a fost obținut prin integrare; corectați, ștergeți sau confirmați declarația direct în SPV.");
    }

    private async Task<string> ReadAsync(ETransportRequestInfo latest, CancellationToken ct)
    {
        await using var stream = await attachments.OpenAsync(latest.PayloadAttachmentId!.Value, ct).ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return await reader.ReadToEndAsync(ct).ConfigureAwait(false);
    }

    private async Task<Guid> EnqueueAsync(AnafRequestNew request, string xml, CancellationToken ct)
    {
        var id = await requests.EnqueueAsync(request, context.UserId, ct).ConfigureAwait(false);
        using var content = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var payload = await attachments.SaveAsync(RequestEntityType, id, $"{request.RequestId}.xml", "application/xml", content, ct).ConfigureAwait(false);
        await requests.SetPayloadAsync(id, payload, ct).ConfigureAwait(false);
        return request.RequestId;
    }

    private async Task<Guid> RejectAsync(AnafRequestNew request, string error, CancellationToken ct)
    {
        var id = await requests.EnqueueAsync(request, context.UserId, ct).ConfigureAwait(false);
        await requests.SetResultAsync(id, AnafRequestStatus.Rejected, null, null, error, ct).ConfigureAwait(false);
        await outbox.EnqueueAsync(new ETransportRaspuns(request.RequestId, null, null, error)
        {
            CompanyId = request.CompanyId, CorrelationId = context.CorrelationId,
        }, ct).ConfigureAwait(false);
        return request.RequestId;
    }
}
