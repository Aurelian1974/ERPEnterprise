using Dapper;
using Erp.Core.Contracts;
using Erp.Sales.Application;
using Erp.Sales.Application.Invoices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.Sales.Infrastructure.Invoices;

/// <summary>
/// Facturarea in masa automata (V5 3.5, MassInvoicingMode = 1): jobul ruleaza din ora in ora si porneste rularea firmelor a caror MassInvoicingTime cade in ora
/// curenta (ora Romaniei), pe toate avizele de facturat pana azi, cu validarea automata din setari.
/// </summary>
public sealed class MassInvoicingJob(IServiceScopeFactory scopes, TimeProvider time, ILogger<MassInvoicingJob> log)
{
    public const string JobId = "sales-mass-invoicing";

    public const string Schedule = "0 * * * *";

    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Bucharest");

    public async Task<int> RunAsync(CancellationToken ct)
    {
        var hour = TimeZoneInfo.ConvertTime(time.GetUtcNow(), Zone).Hour;
        IReadOnlyList<int> companies;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var session = scope.ServiceProvider.GetRequiredService<IDbSession>();
            companies = (await session.Connection.QueryAsync<int>(new CommandDefinition(
                "SELECT CompanyId FROM sales.SalesSettings WHERE MassInvoicingMode = 1 AND DATEPART(HOUR, MassInvoicingTime) = @Hour", new { Hour = hour },
                session.Transaction, cancellationToken: ct)).ConfigureAwait(false)).ToList();
        }

        var today = SalesDays.Today(time);
        var invoices = 0;
        foreach (var company in companies)
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ISystemContextScope>().Enter(company);
            var run = await scope.ServiceProvider.GetRequiredService<MassInvoicingRunner>()
                .RunAsync(new MassInvoicingFilter(today, null, null, null, null), null, null, true, ct).ConfigureAwait(false);
            invoices += run.InvoiceCount;
            if (run.FailedCount > 0)
            {
                log.LogWarning("Facturarea în masă, firma {Company}: {Failed} propuneri cu eroare (rularea {Run}).", company, run.FailedCount, run.Id);
            }
        }

        log.LogInformation("Facturarea în masă automată: {Count} facturi.", invoices);
        return invoices;
    }
}
