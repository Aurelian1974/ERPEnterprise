using Dapper;
using Erp.Core.Contracts;
using Erp.Sales.Application;
using Erp.Sales.Application.Quotes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.Sales.Infrastructure.Quotes;

/// <summary>
/// Expirarea zilnica a ofertelor (V3 3.2), la 00:15 ora Romaniei: pe fiecare firma cu vanzari initializate, ExpireQuotes in contextul de sistem (ofertele
/// trimise cu valabilitatea depasita expira, cele acceptate se inchid; rezervarile provizorii se elibereaza).
/// </summary>
public sealed class QuoteExpiryJob(IServiceScopeFactory scopes, TimeProvider time, ILogger<QuoteExpiryJob> log)
{
    public const string JobId = "sales-quote-expiry";

    public const string Schedule = "15 0 * * *";

    public async Task<int> RunAsync(CancellationToken ct)
    {
        IReadOnlyList<int> companies;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var session = scope.ServiceProvider.GetRequiredService<IDbSession>();
            companies = (await session.Connection.QueryAsync<int>(new CommandDefinition("SELECT CompanyId FROM sales.SalesSettings", transaction: session.Transaction,
                cancellationToken: ct)).ConfigureAwait(false)).ToList();
        }

        var today = SalesDays.Today(time);
        var changed = 0;
        foreach (var company in companies)
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ISystemContextScope>().Enter(company);
            changed += await scope.ServiceProvider.GetRequiredService<MediatR.ISender>().Send(new ExpireQuotes(today), ct).ConfigureAwait(false);
        }

        log.LogInformation("Ofertele de vânzare: {Count} expirate sau închise.", changed);
        return changed;
    }
}
