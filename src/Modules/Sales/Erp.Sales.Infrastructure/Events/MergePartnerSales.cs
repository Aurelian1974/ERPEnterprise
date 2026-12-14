using System.Data;
using Dapper;
using Erp.Core.Contracts;

namespace Erp.Sales.Infrastructure.Events;

/// <summary>
/// Consumatorul PartenerUnificat in Vanzari (02.01, 3.6 punctul 7; N5.4): ciornele, documentele deschise si datele proprii ale modulului
/// (conditii, puncte de livrare, coduri client, liste de preturi, portofoliu) trec pe partenerul pastrat, in tranzactia consumatorului.
/// Utilizatorul e cel care a unit partenerii; un mesaj vechi, fara el, ramane pe utilizatorul consumatorului (cel de sistem).
/// Documentele validate raman pe partenerul unit. Idempotent: o a doua rulare nu mai gaseste nimic de mutat.
/// </summary>
public sealed class MergePartnerSales(IDbSession session, ICurrentContext context) : IIntegrationEventHandler<PartenerUnificat>
{
    public Task HandleAsync(PartenerUnificat evt, CancellationToken ct) =>
        session.Connection.ExecuteAsync(new CommandDefinition("sales.usp_Partner_Merge",
            new { evt.KeptPartnerId, evt.MergedPartnerId, UserId = evt.MergedBy > 0 ? evt.MergedBy : context.UserId },
            session.RequireTransaction(),
            commandType: CommandType.StoredProcedure, cancellationToken: ct));
}
