using Erp.Core.Contracts;
using Erp.Finance.Application.Accounts;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.Finance.Infrastructure.Accounts;

/// <summary>
/// Jobul de recalculare a maparii (02.02, C1 4.4 pasul 2): la fiecare minut ia cererile deschise, cele mai vechi intai, si le parcurge luna cu
/// luna prin comanda RunAltMappingStep, fiecare luna a unei firme in tranzactia ei, cu contextul de sistem al firmei care a cerut. O eroare
/// opreste cererea si o marcheaza esuata cu mesajul (esec vizibil in ecranul Verificarea maparii); lunile deja facute raman.
/// </summary>
public sealed class AltMappingRecalculationJob(IServiceScopeFactory scopes, ILogger<AltMappingRecalculationJob> log)
{
    public const string JobId = "fin-alt-mapping-recalc";

    public const string Schedule = "* * * * *";

    public async Task<int> RunAsync(CancellationToken ct)
    {
        IReadOnlyList<AltMappingRequestDto> open;
        await using (var scope = scopes.CreateAsyncScope())
        {
            open = await scope.ServiceProvider.GetRequiredService<IAltMappingResultStore>().RequestsAsync(null, null, true, 50, ct).ConfigureAwait(false);
        }

        var months = 0;
        foreach (var request in open)
        {
            months += await RunRequestAsync(request, ct).ConfigureAwait(false);
        }

        return months;
    }

    /// <summary>Parcurge o cerere pana la capat; intoarce lunile tratate.</summary>
    public async Task<int> RunRequestAsync(AltMappingRequestDto request, CancellationToken ct)
    {
        var months = 0;
        try
        {
            while (true)
            {
                await using var scope = scopes.CreateAsyncScope();
                scope.ServiceProvider.GetRequiredService<ISystemContextScope>().Enter(request.CompanyId);
                var step = await scope.ServiceProvider.GetRequiredService<ISender>().Send(new RunAltMappingStep(request.Id), ct).ConfigureAwait(false);
                if (step.Finished)
                {
                    break;
                }

                months++;
            }

            log.LogInformation("Recalcularea mapării {RequestId} (planul {ChartId}): {Months} luni tratate.", request.Id, request.ChartId, months);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Recalcularea mapării {RequestId} (planul {ChartId}) a eșuat după {Months} luni.", request.Id, request.ChartId, months);
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ISystemContextScope>().Enter(request.CompanyId);
            await scope.ServiceProvider.GetRequiredService<ISender>()
                .Send(new FailAltMappingRequest(request.Id, ex is ErpException erp ? erp.Message : "Eroare neprevăzută la recalculare; detaliile sunt în jurnal."),
                    CancellationToken.None).ConfigureAwait(false);
        }

        return months;
    }
}
