using Erp.Core.Contracts;
using Erp.Integrations.Application.EInvoices;
using Erp.Integrations.Application.Inbox;
using Erp.Integrations.Infrastructure.EInvoices;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.Integrations.Infrastructure.Inbox;

/// <summary>
/// Sincronizarea inboxului SPV al unei firme (02.14, 4.4): lista paginata a mesajelor primite (P) si ale cumparatorilor (R), de la InboxSyncedUntil minus o zi
/// (cel mult 60 de zile in urma); fiecare mesaj nou se pastreaza „Listat”, iar InboxSyncedUntil avanseaza doar dupa toate paginile ambelor liste. Apoi
/// mesajele nepredate se descarca si se predau prin RecordAnafReceivedMessage (o tranzactie pe mesaj); o descarcare esuata ramane „Eroare la descarcare”
/// si se reia la urmatoarea sincronizare. Fara tranzactie pe durata HTTP.
/// </summary>
public sealed class AnafInboxSync(IAnafInboxStore inbox, IAnafMessageStore messages, AnafEInvoiceClient client, ISender sender, INotificationService notifications,
    TimeProvider clock, ILogger<AnafInboxSync> log) : IAnafInboxSync
{
    /// <summary>Suprapunerea cu sincronizarea anterioara (mesajele intarziate in lista ANAF).</summary>
    public static readonly TimeSpan Overlap = TimeSpan.FromDays(1);

    /// <summary>ANAF tine mesajele in lista 60 de zile.</summary>
    public static readonly TimeSpan MaxHistory = TimeSpan.FromDays(60);

    /// <summary>Rularile esuate la rand dupa care administratorii primesc alerta (4.8).</summary>
    public const int FailureAlert = 3;

    public async Task<AnafInboxSyncResult> SyncAsync(int companyId, CancellationToken ct)
    {
        var company = (await inbox.DueAsync(companyId, ct).ConfigureAwait(false)).SingleOrDefault()
            ?? throw new ErpException(ErpErrorKind.Conflict, "INTG_INBOX_DISABLED",
                "Descărcarea facturilor primite nu este pornită pentru firmă sau conexiunea ANAF nu este activă (Configurare › Integrări ANAF).");
        var now = clock.GetUtcNow().UtcDateTime;
        var oldest = now - MaxHistory + TimeSpan.FromMinutes(5);
        var from = company.InboxSyncedUntil is { } synced && synced - Overlap > oldest ? synced - Overlap : oldest;
        var listed = 0;
        string? error = null;
        try
        {
            foreach (var filter in new[] { "P", "R" })
            {
                for (var page = 1; ; page++)
                {
                    var result = await client.ListAsync(company.ConnectionId, company.Cif, from, now, filter, page, ct).ConfigureAwait(false);
                    foreach (var m in result.Messages)
                    {
                        if (AnafEInvoiceClient.KindOf(m.Type) is not ({ } kind and ('P' or 'R')))
                        {
                            continue;
                        }

                        await messages.UpsertAsync(new AnafMessageNew(company.ConnectionId, m.Id, companyId, company.Cif, kind, m.UploadIndex,
                            AnafDigits(m.IssuerCif), AnafDigits(m.BuyerCif), m.CreatedAtAnaf ?? now, m.Details, null, null), ct).ConfigureAwait(false);
                        listed++;
                    }

                    if (page >= result.TotalPages)
                    {
                        break;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Intervalul ramane (InboxSyncedUntil nu avanseaza) si se reia la urmatoarea rulare; mesajele deja listate sunt idempotente pe AnafId.
            log.LogWarning(ex, "Lista SPV a firmei {CompanyId} nu s-a putut citi.", companyId);
            error = ex is ErpException ? ex.Message : "Lista SPV nu s-a putut citi.";
        }

        var failures = await inbox.SetResultAsync(companyId, now, error is null ? now : null, error, ct).ConfigureAwait(false);
        if (failures >= FailureAlert)
        {
            await notifications.NotifyRoleAsync(companyId, "ADMIN", new NotificationDto(IntegrationsNotifications.InboxSyncFailing,
                "Sincronizarea facturilor primite din SPV eșuează", $"{failures} rulări la rând cu eroare: {error}", IntegrationsNotifications.MessagesLink,
                DedupKey: $"intg-inbox-failing-{companyId}-{now:yyyyMMdd}"), ct).ConfigureAwait(false);
        }

        var handed = 0;
        var downloadErrors = 0;
        foreach (var message in await inbox.PendingAsync(companyId, ct).ConfigureAwait(false))
        {
            try
            {
                var zip = await client.DownloadAsync(message.ConnectionId, message.AnafId, ct).ConfigureAwait(false);
                if (await sender.Send(new RecordAnafReceivedMessage(message.Id, zip), ct).ConfigureAwait(false))
                {
                    handed++;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                downloadErrors++;
                log.LogWarning(ex, "Mesajul SPV {AnafId} nu s-a putut descărca.", message.AnafId);
                await inbox.SetStatusAsync(message.Id, 4, now, ct).ConfigureAwait(false);
            }
        }

        return new AnafInboxSyncResult(listed, handed, downloadErrors, error);
    }

    private static string? AnafDigits(string? cif) => cif is null ? null : Erp.Integrations.Domain.AnafEInvoiceRules.Digits(cif) is { Length: <= 13 } d ? d : null;
}

/// <summary>
/// Jobul intg-efactura-inbox (02.14, 4.4; la fiecare ora): sincronizeaza fiecare firma cu descarcarea pornita, in contextul ei de sistem; o firma cu eroare
/// nu le opreste pe celelalte. La sfarsit, alerta „Mesaje SPV nedescarcate” (peste 24 de ore; critic dupa 50 de zile), zilnic pe firma.
/// </summary>
public sealed class AnafInboxJob(IServiceScopeFactory scopes, TimeProvider clock, ILogger<AnafInboxJob> log)
{
    public const string JobId = "intg-efactura-inbox";

    public const string Schedule = "5 * * * *";

    public static readonly TimeSpan UndownloadedAfter = TimeSpan.FromHours(24);

    public static readonly TimeSpan CriticalAfter = TimeSpan.FromDays(50);

    public async Task<int> RunAsync(CancellationToken ct)
    {
        IReadOnlyList<AnafInboxDue> due;
        await using (var scope = scopes.CreateAsyncScope())
        {
            due = await scope.ServiceProvider.GetRequiredService<IAnafInboxStore>().DueAsync(null, ct).ConfigureAwait(false);
        }

        foreach (var company in due)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                scope.ServiceProvider.GetRequiredService<ISystemContextScope>().Enter(company.CompanyId);
                var result = await scope.ServiceProvider.GetRequiredService<IAnafInboxSync>().SyncAsync(company.CompanyId, ct).ConfigureAwait(false);
                log.LogInformation("Inbox SPV firma {CompanyId}: {Listed} mesaje noi, {HandedOver} predate, {Errors} erori la descărcare.", company.CompanyId,
                    result.Listed, result.HandedOver, result.DownloadErrors);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Sincronizarea inboxului SPV al firmei {CompanyId} a eșuat.", company.CompanyId);
            }
        }

        await AlertUndownloadedAsync(ct).ConfigureAwait(false);
        return due.Count;
    }

    private async Task AlertUndownloadedAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        IReadOnlyList<AnafUndownloaded> late;
        await using (var scope = scopes.CreateAsyncScope())
        {
            late = await scope.ServiceProvider.GetRequiredService<IAnafInboxStore>().UndownloadedAsync(now - UndownloadedAfter, ct).ConfigureAwait(false);
        }

        foreach (var company in late)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                scope.ServiceProvider.GetRequiredService<ISystemContextScope>().Enter(company.CompanyId);
                var critical = now - company.Oldest > CriticalAfter;
                await scope.ServiceProvider.GetRequiredService<INotificationService>().NotifyRoleAsync(company.CompanyId, "ADMIN", new NotificationDto(
                    IntegrationsNotifications.MessagesUndownloaded,
                    critical ? "Mesaje SPV nedescărcate de peste 50 de zile" : "Mesaje SPV nedescărcate",
                    $"{company.Count} mesaje primite în SPV nu au putut fi descărcate" + (critical ? "; ANAF le șterge după 60 de zile." : "."),
                    IntegrationsNotifications.MessagesLink, DedupKey: $"intg-undownloaded-{company.CompanyId}-{now:yyyyMMdd}"), ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Alerta mesajelor SPV nedescărcate a firmei {CompanyId} a eșuat.", company.CompanyId);
            }
        }
    }
}
