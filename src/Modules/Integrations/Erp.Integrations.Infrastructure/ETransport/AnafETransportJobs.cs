using System.Text;
using Erp.Core.Contracts;
using Erp.Integrations.Application;
using Erp.Integrations.Application.EInvoices;
using Erp.Integrations.Application.ETransport;
using Erp.Integrations.Domain;
using Erp.Integrations.Infrastructure.EInvoices;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.Integrations.Infrastructure.ETransport;

/// <summary>
/// Joburile e-Transport (02.14, 4.7): intg-etransport-send (la fiecare minut) incarca cererile scadente (tipurile 3–7), intg-etransport-status (la 2 minute)
/// urmareste starea celor incarcate. Ca la e-Factura: cererile se iau cu READPAST si scadenta-lease, fiecare in contextul de sistem al firmei ei, fara
/// tranzactie pe durata HTTP. O incarcare cu rezultat necunoscut (timeout dupa trimiterea corpului) nu se reia: lista e-Transport nu leaga sigur
/// declaratia de cerere, iar o reincarcare ar da un al doilea UIT; cererea se abandoneaza cu mesajul de verificare in SPV.
/// </summary>
public sealed class AnafETransportJobs(IServiceScopeFactory scopes, TimeProvider clock, ILogger<AnafETransportJobs> log)
{
    public const string SendJobId = "intg-etransport-send";

    public const string SendSchedule = "* * * * *";

    public const string StatusJobId = "intg-etransport-status";

    public const string StatusSchedule = "*/2 * * * *";

    public async Task<int> SendAsync(CancellationToken ct)
    {
        var claimed = await ClaimAsync(AnafRequestPhase.Upload, ct).ConfigureAwait(false);
        foreach (var request in claimed)
        {
            try
            {
                await UploadAsync(request, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Încărcarea cererii e-Transport {RequestId} a eșuat neprevăzut.", request.RequestId);
                await TryFailAsync(request, Unknown(ex.Message), abandon: true, ct).ConfigureAwait(false);
            }
        }

        return claimed.Count;
    }

    public async Task<int> StatusAsync(CancellationToken ct)
    {
        var claimed = await ClaimAsync(AnafRequestPhase.Status, ct).ConfigureAwait(false);
        foreach (var request in claimed)
        {
            try
            {
                await CheckAsync(request, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "Starea cererii e-Transport {RequestId} nu s-a putut citi.", request.RequestId);
                await using var scope = Enter(request);
                await scope.ServiceProvider.GetRequiredService<IAnafRequestStore>().PostponeAsync(request.Id, Now + AnafEInvoiceJobs.StatusInterval, ex.Message, ct)
                    .ConfigureAwait(false);
            }
        }

        return claimed.Count;
    }

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    private static string Unknown(string error) =>
        $"Nu se știe dacă ANAF a primit declarația ({error}). Verificați lista e-Transport din SPV înainte de a o trimite din nou.";

    private async Task<IReadOnlyList<AnafRequestDue>> ClaimAsync(AnafRequestPhase phase, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var now = Now;
        return await scope.ServiceProvider.GetRequiredService<IAnafRequestStore>().ClaimAsync(phase, AnafRequestKind.ETransportNotification,
            AnafRequestKind.ETransportVehicleChange, now, now + AnafEInvoiceJobs.Lease, AnafEInvoiceJobs.BatchSize, ct).ConfigureAwait(false);
    }

    private AsyncServiceScope Enter(AnafRequestDue request)
    {
        var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ISystemContextScope>().Enter(request.CompanyId);
        return scope;
    }

    private async Task UploadAsync(AnafRequestDue request, CancellationToken ct)
    {
        await using var scope = Enter(request);
        var sp = scope.ServiceProvider;
        var sender = sp.GetRequiredService<ISender>();
        if (request.PayloadAttachmentId is not { } payload)
        {
            await sender.Send(new RecordAnafUploadFailure(request.Id, "Cererea nu are declarația de trimis.", false, Abandon: true), ct).ConfigureAwait(false);
            return;
        }

        string xml;
        await using (var stream = await sp.GetRequiredService<IAttachmentStore>().OpenAsync(payload, ct).ConfigureAwait(false))
        using (var reader = new StreamReader(stream, Encoding.UTF8))
        {
            xml = await reader.ReadToEndAsync(ct).ConfigureAwait(false);
        }

        ETransportUploadResponse response;
        try
        {
            response = await sp.GetRequiredService<AnafETransportClient>().UploadAsync(request.ConnectionId, request.Endpoint, xml, ct).ConfigureAwait(false);
        }
        catch (ErpException ex) when (ex.Code == IntegrationsErrors.AnafOutcomeUnknown)
        {
            await sender.Send(new RecordAnafUploadFailure(request.Id, Unknown(ex.Message), true, Abandon: true), ct).ConfigureAwait(false);
            return;
        }
        catch (ErpException ex) when (ex.Kind is ErpErrorKind.Unavailable or ErpErrorKind.Conflict or ErpErrorKind.NotFound)
        {
            await sender.Send(new RecordAnafUploadFailure(request.Id, ex.Message, false), ct).ConfigureAwait(false);
            return;
        }

        if (response.UploadIndex is { } index)
        {
            await sender.Send(new RecordETransportUpload(request.Id, index, response.Uit), ct).ConfigureAwait(false);
        }
        else
        {
            await sender.Send(new RecordETransportResult(request.Id, false, response.Errors), ct).ConfigureAwait(false);
        }
    }

    private async Task CheckAsync(AnafRequestDue request, CancellationToken ct)
    {
        await using var scope = Enter(request);
        var sp = scope.ServiceProvider;
        var sender = sp.GetRequiredService<ISender>();
        var status = await sp.GetRequiredService<AnafETransportClient>().StatusAsync(request.ConnectionId, request.UploadIndex!.Value, ct).ConfigureAwait(false);
        if (status.IsOk)
        {
            await sender.Send(new RecordETransportResult(request.Id, true, []), ct).ConfigureAwait(false);
        }
        else if (status.IsNok || status.IsNotTaken)
        {
            await sender.Send(new RecordETransportResult(request.Id, false, status.Errors.Count > 0 ? status.Errors : [status.State!]), ct).ConfigureAwait(false);
        }
        else
        {
            // „in prelucrare” sau eroarea cererii de stare: se intreaba din nou.
            await sp.GetRequiredService<IAnafRequestStore>().PostponeAsync(request.Id, Now + AnafEInvoiceJobs.StatusInterval,
                status.State is null ? string.Join(" ", status.Errors) : null, ct).ConfigureAwait(false);
        }
    }

    private async Task TryFailAsync(AnafRequestDue request, string error, bool abandon, CancellationToken ct)
    {
        try
        {
            await using var scope = Enter(request);
            await scope.ServiceProvider.GetRequiredService<ISender>().Send(new RecordAnafUploadFailure(request.Id, error, abandon, Abandon: abandon), ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Eroarea cererii e-Transport {RequestId} nu s-a putut înregistra.", request.RequestId);
        }
    }
}
