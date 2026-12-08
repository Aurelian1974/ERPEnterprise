using Dapper;
using Erp.Core.Contracts;
using Erp.Integrations.Application.Connections;
using Erp.Integrations.Application.Settings;
using Erp.Integrations.Domain;
using Erp.Integrations.Infrastructure.Anaf;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.Integrations.Infrastructure.Connections;

/// <summary>
/// Jobul zilnic intg-token-refresh (02.14, 4.1 pasul 4, 4.8): pentru fiecare conexiune autorizata, in contextul de sistem al primei firme deservite,
/// reimprospateaza token-ul de acces cu AccessRefreshDays inainte de expirare, apoi evalueaza expirarea refresh-ului (Expira curand / Expirata, notificarea
/// administratorilor). La sfarsit sterge jurnalul apelurilor mai vechi de 90 de zile. O conexiune cu eroare nu le opreste pe celelalte.
/// </summary>
public sealed class AnafTokenRefreshJob(IServiceScopeFactory scopes, TimeProvider clock, ILogger<AnafTokenRefreshJob> log)
{
    public const string JobId = "intg-token-refresh";

    /// <summary>Zilnic la 03:20, ora Romaniei.</summary>
    public const string Schedule = "20 3 * * *";

    public static readonly TimeSpan CallLogRetention = TimeSpan.FromDays(90);

    public async Task<int> RunAsync(CancellationToken ct)
    {
        IReadOnlyList<AnafConnectionDue> due;
        IntegrationSettingsDto settings;
        await using (var scope = scopes.CreateAsyncScope())
        {
            due = await scope.ServiceProvider.GetRequiredService<IAnafConnectionStore>().DueAsync(ct).ConfigureAwait(false);
            settings = await scope.ServiceProvider.GetRequiredService<IIntegrationSettingsStore>().GetAsync(ct).ConfigureAwait(false);
        }

        var refreshed = 0;
        foreach (var connection in due.Where(c => c.CompanyId is not null))
        {
            try
            {
                var now = clock.GetUtcNow().UtcDateTime;
                if (connection.RefreshTokenExpiresAt > now && AnafTokenRules.AccessNeedsRefresh(connection.AccessTokenExpiresAt, now, settings.AccessRefreshDays))
                {
                    await using var scope = scopes.CreateAsyncScope();
                    scope.ServiceProvider.GetRequiredService<ISystemContextScope>().Enter(connection.CompanyId!.Value);
                    if (await scope.ServiceProvider.GetRequiredService<IAnafTokenRefresher>().RefreshAsync(connection.Id, ct).ConfigureAwait(false))
                    {
                        refreshed++;
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Reîmprospătarea token-ului conexiunii ANAF {ConnectionId} a eșuat.", connection.Id);
            }

            try
            {
                await using var scope = scopes.CreateAsyncScope();
                scope.ServiceProvider.GetRequiredService<ISystemContextScope>().Enter(connection.CompanyId!.Value);
                await scope.ServiceProvider.GetRequiredService<MediatR.ISender>().Send(new EvaluateAnafConnection(connection.Id), ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Evaluarea conexiunii ANAF {ConnectionId} a eșuat.", connection.Id);
            }
        }

        await using (var scope = scopes.CreateAsyncScope())
        {
            var session = scope.ServiceProvider.GetRequiredService<IDbSession>();
            var deleted = await session.Connection.QuerySingleAsync<int>(new CommandDefinition("intg.usp_AnafCallLog_Purge",
                new { Before = clock.GetUtcNow().UtcDateTime - CallLogRetention }, session.Transaction, commandType: System.Data.CommandType.StoredProcedure,
                cancellationToken: ct)).ConfigureAwait(false);
            log.LogInformation("Conexiuni ANAF: {Refreshed} token-uri reîmprospătate din {Count}; {Deleted} apeluri vechi șterse din jurnal.", refreshed, due.Count,
                deleted);
        }

        return refreshed;
    }
}
