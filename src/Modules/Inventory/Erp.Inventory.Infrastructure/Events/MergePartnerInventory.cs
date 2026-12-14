using System.Data;
using Dapper;
using Erp.Core.Contracts;

namespace Erp.Inventory.Infrastructure.Events;

/// <summary>
/// Consumatorul PartenerUnificat in Stocuri (02.01, 3.6 punctul 7; N5.4): documentele de stoc, costurile de achizitie si rechemarile ciorna, rezervarile deschise si regulile partenerului (termen de valabilitate,
/// rezervare) trec pe partenerul pastrat, in tranzactia consumatorului. Miscarile, loturile si seriile raman pe cel unit.
/// Utilizatorul e cel care a unit partenerii; un mesaj vechi, fara el, ramane pe utilizatorul consumatorului (cel de sistem).
/// Idempotent: o a doua rulare nu mai gaseste nimic de mutat.
/// </summary>
public sealed class MergePartnerInventory(IDbSession session, ICurrentContext context) : IIntegrationEventHandler<PartenerUnificat>
{
    public Task HandleAsync(PartenerUnificat evt, CancellationToken ct) =>
        session.Connection.ExecuteAsync(new CommandDefinition("inv.usp_Partner_Merge",
            new { evt.KeptPartnerId, evt.MergedPartnerId, UserId = evt.MergedBy > 0 ? evt.MergedBy : context.UserId },
            session.RequireTransaction(),
            commandType: CommandType.StoredProcedure, cancellationToken: ct));
}
