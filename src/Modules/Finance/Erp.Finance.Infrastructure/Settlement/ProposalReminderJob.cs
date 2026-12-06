using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application.Planning;
using Erp.Finance.Infrastructure.Treasury;
using MediatR;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.Finance.Infrastructure.Settlement;

/// <summary>
/// Reamintirea aprobatorilor propunerilor de plata (F5 4.2): din ora in ora, pe fiecare firma cu propuneri in aprobare, in contextul de sistem al
/// firmei, trimite comanda RemindPaymentProposalApprovers (nivelurile care asteapta de 24 de ore, o singura data pe nivel si trimitere).
/// Eroarea unei firme se jurnalizeaza si nu le opreste pe celelalte.
/// </summary>
public sealed class ProposalReminderJob(IServiceScopeFactory scopes, FinanceConnection connection, ILogger<ProposalReminderJob> log)
{
    public const string JobId = "fin-payment-proposal-reminders";

    /// <summary>In minutul 25 al fiecarei ore, UTC.</summary>
    public const string Schedule = "25 * * * *";

    public async Task<int> RunAsync(CancellationToken ct)
    {
        IReadOnlyList<int> companies;
        await using (var sql = new SqlConnection(connection.ConnectionString))
        {
            companies = (await sql.QueryAsync<int>(new CommandDefinition("SELECT DISTINCT CompanyId FROM fin.PaymentProposal WHERE Status = 2", cancellationToken: ct))
                .ConfigureAwait(false)).ToList();
        }

        var sent = 0;
        foreach (var company in companies)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                scope.ServiceProvider.GetRequiredService<ISystemContextScope>().Enter(company);
                sent += await scope.ServiceProvider.GetRequiredService<ISender>().Send(new RemindPaymentProposalApprovers(), ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Reamintirea aprobatorilor a eșuat pentru firma {CompanyId}.", company);
            }
        }

        log.LogInformation("Reamintiri pentru aprobatorii propunerilor de plată: {Count}.", sent);
        return sent;
    }
}
