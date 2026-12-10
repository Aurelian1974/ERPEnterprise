using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Depreciation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.FixedAssets.Infrastructure.Depreciation;

/// <summary>
/// Jobul zilnic al amortizarii (02.15 M1 3.11 DepreciationRunDay, M3 3.2; pasul M3.6; 06:00 ora Romaniei): pentru fiecare firma cu ziua setata, comanda
/// RunScheduledDepreciation in contextul de sistem, in tranzactia proprie. Comanda e idempotenta (o singura ciorna pe luna); o firma cu eroare (licenta,
/// tranzactia AML-LUN lipsa) se jurnalizeaza si nu le opreste pe celelalte.
/// </summary>
public sealed class DepreciationRunJob(IServiceScopeFactory scopes, TimeProvider time, ILogger<DepreciationRunJob> log)
{
    public const string JobId = "fa-depreciation-run";

    public const string Schedule = "0 6 * * *";

    private static readonly TimeZoneInfo Romania = TimeZoneInfo.FindSystemTimeZoneById("Europe/Bucharest");

    public async Task<int> RunAsync(CancellationToken ct)
    {
        IReadOnlyList<int> companies;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var session = scope.ServiceProvider.GetRequiredService<IDbSession>();
            companies = (await session.Connection.QueryAsync<int>(new CommandDefinition(
                "SELECT CompanyId FROM fa.FixedAssetSettings WHERE DepreciationRunDay > 0", transaction: session.Transaction, cancellationToken: ct))
                .ConfigureAwait(false)).ToList();
        }

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), Romania).DateTime);
        var generated = 0;
        foreach (var company in companies)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                scope.ServiceProvider.GetRequiredService<ISystemContextScope>().Enter(company);
                var id = await scope.ServiceProvider.GetRequiredService<MediatR.ISender>().Send(new RunScheduledDepreciation(today), ct).ConfigureAwait(false);
                generated += id is null ? 0 : 1;
            }
            catch (ErpException ex)
            {
                log.LogWarning("Amortizarea lunară nu s-a generat pentru firma {CompanyId}: {Code} {Message}", company, ex.Code, ex.Message);
            }
        }

        log.LogInformation("Amortizarea lunară: {Count} ciorne generate.", generated);
        return generated;
    }
}
