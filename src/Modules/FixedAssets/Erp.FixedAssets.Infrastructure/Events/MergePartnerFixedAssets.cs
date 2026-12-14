using System.Data;
using Dapper;
using Erp.Core.Contracts;

namespace Erp.FixedAssets.Infrastructure.Events;

/// <summary>
/// Consumatorul PartenerUnificat in Mijloace fixe (02.01, 3.6 punctul 7; N5.4): intrarile, iesirile si operatiile ciorna (cu fisele ciorna si imputarile) si proprietarul bunurilor tertilor in evidenta
/// trec pe partenerul pastrat, in tranzactia consumatorului. Documentele validate raman pe cel unit.
/// Utilizatorul e cel care a unit partenerii; un mesaj vechi, fara el, ramane pe utilizatorul consumatorului (cel de sistem).
/// Idempotent: o a doua rulare nu mai gaseste nimic de mutat.
/// </summary>
public sealed class MergePartnerFixedAssets(IDbSession session, ICurrentContext context) : IIntegrationEventHandler<PartenerUnificat>
{
    public Task HandleAsync(PartenerUnificat evt, CancellationToken ct) =>
        session.Connection.ExecuteAsync(new CommandDefinition("fa.usp_Partner_Merge",
            new { evt.KeptPartnerId, evt.MergedPartnerId, UserId = evt.MergedBy > 0 ? evt.MergedBy : context.UserId },
            session.RequireTransaction(),
            commandType: CommandType.StoredProcedure, cancellationToken: ct));
}
