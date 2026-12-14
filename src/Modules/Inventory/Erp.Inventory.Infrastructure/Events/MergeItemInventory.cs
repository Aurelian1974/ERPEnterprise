using System.Data;
using Dapper;
using Erp.Core.Contracts;

namespace Erp.Inventory.Infrastructure.Events;

/// <summary>
/// Consumatorul ArticolUnificat in Stocuri (02.01, 3.6 punctul 7; N5.5): liniile fara lot ale documentelor de stoc ciorna si regulile de valabilitate pe partener trec de pe varianta implicita
/// a articolului unit pe a celui pastrat, numai in UM-urile cu acelasi factor la ambele; documentele validate nu se ating. In tranzactia consumatorului,
/// cu utilizatorul unificarii (un mesaj vechi, fara el, ramane pe utilizatorul consumatorului). Idempotent.
/// </summary>
public sealed class MergeItemInventory(IDbSession session, ICurrentContext context) : IIntegrationEventHandler<ArticolUnificat>
{
    public Task HandleAsync(ArticolUnificat evt, CancellationToken ct) =>
        session.Connection.ExecuteAsync(new CommandDefinition("inv.usp_Item_Merge",
            new { evt.KeptItemId, evt.MergedItemId, UserId = evt.MergedBy > 0 ? evt.MergedBy : context.UserId },
            session.RequireTransaction(),
            commandType: CommandType.StoredProcedure, cancellationToken: ct));
}
