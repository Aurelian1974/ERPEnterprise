using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application.Declarations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.Finance.Infrastructure.Declarations;

/// <summary>Coada generarii in fundal prin fin.usp_TaxReturnGeneration_* (NET-06).</summary>
public sealed class TaxReturnGenerationStore(IDbSession session) : ITaxReturnGenerationStore
{
    public Task<int> QueueAsync(int companyId, int returnId, byte[] rowVersion, int hash, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(Command("fin.usp_TaxReturnGeneration_Queue", new
        {
            CompanyId = companyId, Id = returnId, RowVersion = rowVersion, Hash = hash, UserId = userId,
        }, ct));

    public async Task<IReadOnlyList<QueuedTaxReturnGeneration>> NextAsync(int take, CancellationToken ct) =>
        (await session.Connection.QueryAsync<QueuedTaxReturnGeneration>(Command("fin.usp_TaxReturnGeneration_Next", new { Take = take }, ct))
            .ConfigureAwait(false)).ToList();

    public async Task<bool> UpdateAsync(int id, byte status, byte progress, string? stage, int? segments, string? error, CancellationToken ct) =>
        await session.Connection.QuerySingleAsync<int>(Command("fin.usp_TaxReturnGeneration_Update", new
        {
            Id = id, Status = status, Progress = progress, Stage = stage, Segments = segments,
            Error = error is { Length: > 1000 } ? error[..1000] : error,
        }, ct)).ConfigureAwait(false) > 0;

    private CommandDefinition Command(string name, object parameters, CancellationToken ct) =>
        new(name, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);
}

/// <summary>
/// Jobul generarii in fundal (C4 4.3 pasul 2; C4.5b): la fiecare minut preia cererile din coada; pentru fiecare scrie segmentele in fisiere
/// temporare, in contextul de sistem al firmei, cu progresul confirmat pe parcurs (scrieri scurte, in afara tranzactiei), apoi trimite
/// CompleteTaxReturnGeneration (pasul Generate, fisierele, evenimentul, in tranzactia comenzii). O eroare marcheaza cererea esuata, cu mesajul.
/// </summary>
public sealed class TaxReturnGenerationJob(IServiceScopeFactory scopes, ILogger<TaxReturnGenerationJob> log)
{
    public const string JobId = "fin-tax-return-generation";

    public const string Schedule = "* * * * *";

    public async Task<int> RunAsync(CancellationToken ct)
    {
        IReadOnlyList<QueuedTaxReturnGeneration> queued;
        await using (var scope = scopes.CreateAsyncScope())
        {
            queued = await scope.ServiceProvider.GetRequiredService<ITaxReturnGenerationStore>().NextAsync(10, ct).ConfigureAwait(false);
        }

        var done = 0;
        foreach (var item in queued)
        {
            if (await RunOneAsync(item, ct).ConfigureAwait(false))
            {
                done++;
            }
        }

        return done;
    }

    public async Task<bool> RunOneAsync(QueuedTaxReturnGeneration item, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!await UpdateAsync(item.Id, 2, 0, "Pornit", null, ct).ConfigureAwait(false))
        {
            return false;
        }

        var directory = Path.Combine(Path.GetTempPath(), "erp-tax-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            IReadOnlyList<GeneratedTaxFile> files;
            await using (var scope = scopes.CreateAsyncScope())
            {
                scope.ServiceProvider.GetRequiredService<ISystemContextScope>().Enter(item.CompanyId);
                var taxReturn = await scope.ServiceProvider.GetRequiredService<ITaxReturnStore>().GetAsync(item.CompanyId, item.ReturnId, ct).ConfigureAwait(false)
                    ?? throw new ErpException(ErpErrorKind.NotFound, "FIN_TAX_RETURN_NOT_FOUND", "Declarația nu există.");
                var generator = scope.ServiceProvider.GetServices<IStreamingTaxFileGenerator>().Single(g => g.FormCode == taxReturn.FormCode);
                await generator.CheckAsync(item.CompanyId, taxReturn, ct).ConfigureAwait(false);
                byte last = 0;
                files = await generator.WriteAsync(item.CompanyId, taxReturn, directory, async (progress, stage) =>
                {
                    var value = Math.Min(progress, (byte)99);
                    if (value != last)
                    {
                        last = value;
                        await UpdateAsync(item.Id, 2, value, stage, null, ct).ConfigureAwait(false);
                    }
                }, ct).ConfigureAwait(false);
            }

            await UpdateAsync(item.Id, 2, 99, "Salvarea fișierului", files.Count, ct).ConfigureAwait(false);
            await using (var scope = scopes.CreateAsyncScope())
            {
                scope.ServiceProvider.GetRequiredService<ISystemContextScope>().Enter(item.CompanyId);
                await scope.ServiceProvider.GetRequiredService<MediatR.ISender>()
                    .Send(new CompleteTaxReturnGeneration(item.Id, item.ReturnId, item.ReturnVersion, item.RequestedBy, files), ct).ConfigureAwait(false);
            }

            log.LogInformation("Declarația {ReturnId}: fișierul generat în fundal, {Segments} segmente.", item.ReturnId, files.Count);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Generarea declarației {ReturnId} a eșuat.", item.ReturnId);
            var message = ex is ErpException erp ? $"{erp.Code}: {erp.Message}" : "Generarea a eșuat; detaliile sunt în jurnalul serverului.";
            await UpdateAsync(item.Id, 4, 0, "Eșuată", null, ct, message).ConfigureAwait(false);
            return false;
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    private async Task<bool> UpdateAsync(int id, byte status, byte progress, string? stage, int? segments, CancellationToken ct, string? error = null)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ITaxReturnGenerationStore>().UpdateAsync(id, status, progress, stage, segments, error, ct)
            .ConfigureAwait(false);
    }
}
