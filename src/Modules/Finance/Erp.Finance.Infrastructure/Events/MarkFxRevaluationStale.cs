using System.Data;
using Dapper;
using Erp.Core.Contracts;

namespace Erp.Finance.Infrastructure.Events;

/// <summary>
/// Consumatorul CursValutarActualizat (02.02, F4 5.2): ciorna reevaluarii din luna cursului devine „de regenerat”, in tranzactia
/// consumatorului (02.01, 4.5). Idempotent: marcajul deja pus ramane.
/// </summary>
public sealed class MarkFxRevaluationStale(IDbSession session) : IIntegrationEventHandler<CursValutarActualizat>
{
    public Task HandleAsync(CursValutarActualizat evt, CancellationToken ct) =>
        session.Connection.ExecuteAsync(new CommandDefinition("fin.usp_FxRevaluation_MarkStale",
            new { RateDate = evt.RateDate.ToDateTime(TimeOnly.MinValue) }, session.RequireTransaction(), commandType: CommandType.StoredProcedure,
            cancellationToken: ct));
}
