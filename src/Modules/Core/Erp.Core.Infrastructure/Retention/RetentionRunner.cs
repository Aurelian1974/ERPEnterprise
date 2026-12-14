using System.Data;
using Dapper;
using Erp.Core.Application.Abstractions;
using Erp.Core.Application.Settings;
using Erp.Core.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.Core.Infrastructure.Retention;

/// <summary>Cate randuri a sters un pas al retentiei.</summary>
public sealed record RetentionStepResult(string Step, int Deleted);

/// <summary>
/// Retentia datelor tehnice (02.01, 4.9; PLAN-NUCLEU N2): sterge in loturi datele mai vechi decat duratele din setari (<see cref="RetentionPolicy"/>).
/// Fiecare lot are scope-ul si tranzactia lui, ca o stergere mare sa nu tina blocari lungi si sa nu umple jurnalul tranzactiilor; un pas care
/// esueaza e jurnalizat, iar ceilalti continua.
/// </summary>
public sealed class RetentionRunner(IServiceScopeFactory scopes, TimeProvider clock, ILogger<RetentionRunner> log)
{
    public const int BatchSize = 5000;

    /// <summary>Limita de loturi pe pas si rulare (10 milioane de randuri); restul ramane pentru rularea urmatoare.</summary>
    public const int MaxBatches = 2000;

    public async Task<IReadOnlyList<RetentionStepResult>> RunAsync(CancellationToken ct)
    {
        RetentionPolicy policy;
        await using (var scope = scopes.CreateAsyncScope())
        {
            policy = await RetentionPolicy.LoadAsync(scope.ServiceProvider.GetRequiredService<ISettingsStore>(), ct).ConfigureAwait(false);
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var outboxBefore = now.AddDays(-policy.OutboxDays);
        var results = new List<RetentionStepResult>();
        foreach (var (step, procedure, before) in new[]
                 {
                     ("outbox procesat", "core.usp_Outbox_Purge", outboxBefore),
                     ("inbox procesat", "core.usp_InboxProcessed_Purge", outboxBefore),
                     ("chei de idempotență", "core.usp_IdempotencyKey_Purge", now.AddHours(-policy.IdempotencyHours)),
                     ("jurnalul autentificărilor", "core.usp_LoginEvent_Purge", now.AddDays(-policy.LoginEventDays)),
                     ("fișierele rapoartelor programate", "core.usp_Attachment_PurgeReportSchedule", now.AddDays(-policy.ReportAttachmentDays)),
                 })
        {
            results.Add(new RetentionStepResult(step, await PurgeAsync(step, procedure, before, ct).ConfigureAwait(false)));
        }

        return results;
    }

    private async Task<int> PurgeAsync(string step, string procedure, DateTime before, CancellationToken ct)
    {
        var total = 0;
        try
        {
            for (var batch = 0; batch < MaxBatches; batch++)
            {
                var deleted = await BatchAsync(procedure, before, ct).ConfigureAwait(false);
                total += deleted;
                if (deleted < BatchSize)
                {
                    log.LogInformation("Retenție, pasul {Step}: {Count} rânduri șterse (mai vechi de {Before:u}).", step, total, before);
                    return total;
                }
            }

            log.LogWarning("Retenție, pasul {Step}: limita de {Batches} loturi atinsă după {Count} rânduri; restul rămâne pentru rularea următoare.",
                step, MaxBatches, total);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogError(e, "Retenție, pasul {Step} a eșuat după {Count} rânduri șterse.", step, total);
        }

        return total;
    }

    private async Task<int> BatchAsync(string procedure, DateTime before, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var unit = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var session = scope.ServiceProvider.GetRequiredService<IDbSession>();
        await unit.BeginAsync(ct).ConfigureAwait(false);
        try
        {
            var deleted = await session.Connection.QuerySingleAsync<int>(new CommandDefinition(procedure, new { Before = before, Take = BatchSize },
                session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
            await unit.CommitAsync(ct).ConfigureAwait(false);
            return deleted;
        }
        catch
        {
            await unit.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }
}
