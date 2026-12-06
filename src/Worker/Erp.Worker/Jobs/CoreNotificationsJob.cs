using Erp.Core.Application.Abstractions;
using Erp.Core.Contracts;
using Erp.Core.Infrastructure.Notifications;

namespace Erp.Worker.Jobs;

/// <summary>
/// Joburile de notificari ale Nucleului (02.01, 4.7 si 5): zilnic, la 07:00 ora Romaniei, licenta si accesul extern care expira, rezumatul
/// zilnic pe email si stergerea notificarilor citite de peste 90 de zile; din ora in ora, mesajele outbox esuate definitiv. Fiecare pas ruleaza
/// in scope-ul si tranzactia lui, cu contextul utilizatorului de sistem, deci o eroare la unul nu le opreste pe celelalte.
/// </summary>
public sealed class CoreNotificationsJob(IServiceScopeFactory scopes, ILogger<CoreNotificationsJob> log)
{
    public const string DailyId = "core-notifications-daily";
    public const string HourlyId = "core-notifications-hourly";

    /// <summary>Cat de departe in urma se cauta mesajele esuate (o repornire a Worker-ului nu pierde esecurile recente).</summary>
    public const int FailedOutboxDays = 7;

    public async Task RunDailyAsync(CancellationToken ct)
    {
        await StepAsync("licență", (runner, token) => runner.NotifyLicenseExpiringAsync(token), ct);
        await StepAsync("acces extern", (runner, token) => runner.NotifyExternalAccessExpiringAsync(token), ct);
        await StepAsync("rezumat zilnic", (runner, token) => runner.SendDigestAsync(token), ct);
        await StepAsync("ștergere notificări citite", (runner, token) => runner.PurgeReadAsync(token), ct);
    }

    public Task RunHourlyAsync(CancellationToken ct) =>
        StepAsync("outbox eșuat", (runner, token) => runner.NotifyFailedOutboxAsync(FailedOutboxDays, token), ct);

    private async Task StepAsync(string name, Func<CoreNotificationRunner, CancellationToken, Task<int>> step, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ISystemContextScope>().Enter(0);
        var unit = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        try
        {
            await unit.BeginAsync(ct);
            var count = await step(scope.ServiceProvider.GetRequiredService<CoreNotificationRunner>(), ct);
            await unit.CommitAsync(ct);
            log.LogInformation("Notificări Nucleu, pasul {Step}: {Count}.", name, count);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            await unit.RollbackAsync(CancellationToken.None);
            log.LogError(e, "Notificări Nucleu, pasul {Step} a eșuat.", name);
        }
    }
}
