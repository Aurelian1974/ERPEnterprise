using System.Data;
using Dapper;
using Erp.Core.Contracts;

namespace Erp.Purchasing.Infrastructure.Events;

/// <summary>
/// Consumatorul ArticolModificat (02.04, A2 4.7 si 5.2): la dezactivarea articolului sau a unei variante, liniile necesarelor in ciorna cu varianta inactiva trec pe
/// „Amanata”, iar fisa necesarului le arata cu avertizare; achizitorul alege alta varianta. Idempotent.
/// </summary>
public sealed class PostponeNeedLinesOnItemChanged(IDbSession session) : IIntegrationEventHandler<ArticolModificat>
{
    public async Task HandleAsync(ArticolModificat evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        await session.Connection.ExecuteAsync(new CommandDefinition("purch.usp_PurchaseNeedLine_PostponeInactive", new { evt.ItemId }, session.Transaction,
            commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
    }
}
