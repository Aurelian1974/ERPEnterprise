using Dapper;
using Erp.Core.Contracts;
using Erp.Sales.Application;
using Erp.Sales.Application.BillingPlans;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.Sales.Infrastructure.BillingPlans;

/// <summary>Jobul BillingPlansDue (V5 3.6): zilnic, pentru fiecare firma, ciornele FV-REC ale planurilor scadente si validarea celor automate.</summary>
public sealed class BillingPlansDueJob(IServiceScopeFactory scopes, TimeProvider time, ILogger<BillingPlansDueJob> log)
{
    public const string JobId = "sales-billing-plans-due";

    public const string Schedule = "0 6 * * *";

    public async Task<int> RunAsync(CancellationToken ct)
    {
        IReadOnlyList<int> companies;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var session = scope.ServiceProvider.GetRequiredService<IDbSession>();
            companies = (await session.Connection.QueryAsync<int>(new CommandDefinition(
                "SELECT DISTINCT CompanyId FROM sales.BillingPlan WHERE Status = 3", transaction: session.Transaction, cancellationToken: ct))
                .ConfigureAwait(false)).ToList();
        }

        var today = SalesDays.Today(time);
        var invoices = 0;
        foreach (var company in companies)
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ISystemContextScope>().Enter(company);
            var summary = await scope.ServiceProvider.GetRequiredService<BillingPlansRunner>().RunDueAsync(today, ct).ConfigureAwait(false);
            invoices += summary.Invoices;
            foreach (var error in summary.Errors)
            {
                log.LogWarning("Facturarea recurentă, firma {Company}: {Error}", company, error);
            }
        }

        log.LogInformation("Facturarea recurentă: {Count} facturi create.", invoices);
        return invoices;
    }
}
