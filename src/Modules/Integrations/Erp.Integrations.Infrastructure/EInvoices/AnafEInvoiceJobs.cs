using System.Text;
using Erp.Core.Contracts;
using Erp.Integrations.Application;
using Erp.Integrations.Application.EInvoices;
using Erp.Integrations.Domain;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.Integrations.Infrastructure.EInvoices;

/// <summary>
/// Joburile e-Factura emise (02.14, 4.3): intg-efactura-send (la fiecare minut) incarca cererile scadente, intg-efactura-status (la 2 minute) urmareste
/// starea celor incarcate. Cererile se iau cu READPAST si o scadenta-lease (fara tranzactie pe durata HTTP), fiecare in contextul de sistem al firmei ei;
/// rezultatul se scrie prin comenzile Integrarilor (tranzactie, evenimentele de raspuns in outbox). O cerere cu eroare nu le opreste pe celelalte.
/// </summary>
public sealed class AnafEInvoiceJobs(IServiceScopeFactory scopes, TimeProvider clock, ILogger<AnafEInvoiceJobs> log)
{
    public const string SendJobId = "intg-efactura-send";

    public const string SendSchedule = "* * * * *";

    public const string StatusJobId = "intg-efactura-status";

    public const string StatusSchedule = "*/2 * * * *";

    /// <summary>Cat timp o cerere luata nu e vazuta de alt job (durata maxima a apelurilor ei).</summary>
    public static readonly TimeSpan Lease = TimeSpan.FromMinutes(10);

    /// <summary>Urmatoarea intrebare de stare cand factura e „in prelucrare” sau starea nu s-a putut citi.</summary>
    public static readonly TimeSpan StatusInterval = TimeSpan.FromMinutes(2);

    /// <summary>Fereastra de cautare in lista de mesaje inaintea primei incarcari (ceasurile serverelor).</summary>
    public static readonly TimeSpan ListMargin = TimeSpan.FromMinutes(10);

    public const int BatchSize = 50;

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
                // Nu se stie in ce punct a cazut (poate dupa incarcare): la reluare se cauta intai mesajul in lista SPV.
                log.LogError(ex, "Încărcarea cererii ANAF {RequestId} a eșuat neprevăzut.", request.RequestId);
                await TryFailAsync(request, ex.Message, true, ct).ConfigureAwait(false);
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
                // Starea se cere din nou mai tarziu; cererea ramane „Incarcata” (fara incercare numarata).
                log.LogWarning(ex, "Starea cererii ANAF {RequestId} nu s-a putut citi.", request.RequestId);
                await using var scope = Enter(request);
                await scope.ServiceProvider.GetRequiredService<IAnafRequestStore>().PostponeAsync(request.Id, Now + StatusInterval, ex.Message, ct)
                    .ConfigureAwait(false);
            }
        }

        return claimed.Count;
    }

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    private async Task<IReadOnlyList<AnafRequestDue>> ClaimAsync(AnafRequestPhase phase, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var now = Now;
        return await scope.ServiceProvider.GetRequiredService<IAnafRequestStore>().ClaimAsync(phase, AnafRequestKind.EInvoice, AnafRequestKind.EInvoiceCreditNote,
            now, now + Lease, BatchSize, ct).ConfigureAwait(false);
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
        var client = sp.GetRequiredService<AnafEInvoiceClient>();
        if (request.UploadOutcomeUnknown)
        {
            // Cazul limita 1 (4.3): incarcarea anterioara s-a intrerupt dupa trimiterea corpului; se cauta intai mesajul in lista SPV.
            var match = await FindUploadedAsync(sp, client, request, ct).ConfigureAwait(false);
            if (match.Count == 1)
            {
                await sender.Send(new RecordAnafUpload(request.Id, match[0]), ct).ConfigureAwait(false);
                return;
            }

            if (match.Count > 1)
            {
                await sender.Send(new RecordAnafUploadFailure(request.Id,
                    $"Lista SPV are {match.Count} încărcări posibile ale facturii; verificați în SPV și înregistrați răspunsul manual.", false, Abandon: true), ct)
                    .ConfigureAwait(false);
                return;
            }
        }

        if (request.PayloadAttachmentId is not { } payload)
        {
            await sender.Send(new RecordAnafUploadFailure(request.Id, "Cererea nu are fișierul de trimis.", false, Abandon: true), ct).ConfigureAwait(false);
            return;
        }

        string xml;
        await using (var stream = await sp.GetRequiredService<IAttachmentStore>().OpenAsync(payload, ct).ConfigureAwait(false))
        using (var reader = new StreamReader(stream, Encoding.UTF8))
        {
            xml = await reader.ReadToEndAsync(ct).ConfigureAwait(false);
        }

        AnafUploadResponse response;
        try
        {
            response = await client.UploadAsync(request.ConnectionId, request.Endpoint, xml, ct).ConfigureAwait(false);
        }
        catch (ErpException ex) when (ex.Kind is ErpErrorKind.Unavailable or ErpErrorKind.Conflict or ErpErrorKind.NotFound)
        {
            await sender.Send(new RecordAnafUploadFailure(request.Id, ex.Message, ex.Code == IntegrationsErrors.AnafOutcomeUnknown), ct).ConfigureAwait(false);
            return;
        }

        if (response.UploadIndex is { } index)
        {
            await sender.Send(new RecordAnafUpload(request.Id, index), ct).ConfigureAwait(false);
        }
        else
        {
            await sender.Send(new RecordAnafEInvoiceResult(request.Id, false, null, null, response.Errors), ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Mesajele T/E ale CIF-ului firmei de la prima incarcare incoace, nelegate de alta cerere, pentru acelasi cumparator (cif_beneficiar; pentru cumparatorul
    /// fara CIF roman, orice mesaj nelegat).
    /// Lista nu are numarul facturii, deci potrivirea e pe cumparator si fereastra de timp; mai multe potriviri nu se ghicesc (02.14, decizia 14).
    /// </summary>
    private async Task<IReadOnlyList<long>> FindUploadedAsync(IServiceProvider sp, AnafEInvoiceClient client, AnafRequestDue request, CancellationToken ct)
    {
        var from = (request.FirstUploadAt ?? Now) - ListMargin;
        var to = Now;
        var found = new List<AnafListedMessage>();
        foreach (var filter in new[] { "T", "E" })
        {
            for (var page = 1; ; page++)
            {
                var result = await client.ListAsync(request.ConnectionId, request.Cif, from, to, filter, page, ct).ConfigureAwait(false);
                found.AddRange(result.Messages);
                if (page >= result.TotalPages)
                {
                    break;
                }
            }
        }

        var candidates = found.Where(m => m.UploadIndex is not null
                && (request.BuyerCif is null || AnafEInvoiceRules.Digits(m.BuyerCif) == request.BuyerCif))
            .Select(m => m.UploadIndex!.Value).Distinct().ToList();
        var linked = await sp.GetRequiredService<IAnafRequestStore>().LinkedIndexesAsync(candidates, ct).ConfigureAwait(false);
        return [.. candidates.Where(i => !linked.Contains(i))];
    }

    private async Task CheckAsync(AnafRequestDue request, CancellationToken ct)
    {
        await using var scope = Enter(request);
        var sp = scope.ServiceProvider;
        var client = sp.GetRequiredService<AnafEInvoiceClient>();
        var sender = sp.GetRequiredService<ISender>();
        var store = sp.GetRequiredService<IAnafRequestStore>();
        var status = await client.StatusAsync(request.ConnectionId, request.UploadIndex!.Value, ct).ConfigureAwait(false);
        if (status.IsOk && status.DownloadId is { } okId)
        {
            var zip = await client.DownloadAsync(request.ConnectionId, okId, ct).ConfigureAwait(false);
            await sender.Send(new RecordAnafEInvoiceResult(request.Id, true, okId, zip, []), ct).ConfigureAwait(false);
        }
        else if (status.IsNok && status.DownloadId is { } nokId)
        {
            var zip = await client.DownloadAsync(request.ConnectionId, nokId, ct).ConfigureAwait(false);
            var errors = AnafEInvoiceClient.ErrorsFromZip(zip);
            await sender.Send(new RecordAnafEInvoiceResult(request.Id, false, nokId, zip, errors.Count > 0 ? errors : ["ANAF a respins factura (nok)."]), ct)
                .ConfigureAwait(false);
        }
        else if (status.IsNotTaken)
        {
            await sender.Send(new RecordAnafEInvoiceResult(request.Id, false, null, null, [status.State!]), ct).ConfigureAwait(false);
        }
        else
        {
            // „in prelucrare” sau eroarea cererii de stare (de exemplu indexul inca necunoscut): se intreaba din nou.
            await store.PostponeAsync(request.Id, Now + StatusInterval, status.IsPending ? null : string.Join(" ", status.Errors), ct).ConfigureAwait(false);
        }
    }

    private async Task TryFailAsync(AnafRequestDue request, string error, bool outcomeUnknown, CancellationToken ct)
    {
        try
        {
            await using var scope = Enter(request);
            await scope.ServiceProvider.GetRequiredService<ISender>().Send(new RecordAnafUploadFailure(request.Id, error, outcomeUnknown), ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Cererea ramane cu scadenta-lease si se reia dupa ea.
            log.LogError(ex, "Eroarea cererii ANAF {RequestId} nu s-a putut înregistra.", request.RequestId);
        }
    }
}
