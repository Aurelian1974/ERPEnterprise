using System.Data;
using Dapper;
using Erp.Core.Contracts;

namespace Erp.Finance.Infrastructure.Events;

/// <summary>
/// Consumatorul PartenerUnificat in Finante (02.01, 3.6 punctul 7; N5.4): ciornele, liniile de extras nevalidate, profilul financiar si regulile
/// trec pe partenerul pastrat, in tranzactia consumatorului. Partidele si inregistrarile raman pe cel unit si se citesc pe partenerul efectiv (N5.6).
/// Utilizatorul e cel care a unit partenerii; un mesaj vechi, fara el, ramane pe utilizatorul consumatorului (cel de sistem).
/// Idempotent: o a doua rulare nu mai gaseste nimic de mutat.
/// </summary>
public sealed class MergePartnerFinance(IDbSession session, ICurrentContext context) : IIntegrationEventHandler<PartenerUnificat>
{
    public Task HandleAsync(PartenerUnificat evt, CancellationToken ct) =>
        session.Connection.ExecuteAsync(new CommandDefinition("fin.usp_Partner_Merge",
            new { evt.KeptPartnerId, evt.MergedPartnerId, UserId = evt.MergedBy > 0 ? evt.MergedBy : context.UserId },
            session.RequireTransaction(),
            commandType: CommandType.StoredProcedure, cancellationToken: ct));
}
