using System.Data;
using System.Globalization;
using Dapper;
using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Sales.Application;

namespace Erp.Sales.Infrastructure.Orders;

/// <summary>
/// Agentul comenzii afla ce se intampla cu marfa ei (02.05, S5 3.5 si 5.1; 02.01, 4.7): rezervarea preluata pentru alta comanda, o linie acoperita
/// dupa o intrare, o rezervare ramasa fara marfa si rezervarile care expira curand. Doar rezervarile comenzilor (nu ale ofertelor); comanda fara
/// agent sau cu agent fara cont de utilizator nu notifica pe nimeni. Cheile de deduplicare fac redeliverarea inofensiva.
/// </summary>
public sealed class NotifyOrderAgent(IDbSession session, INotificationService notifications)
    : IIntegrationEventHandler<RezervarePreluata>, IIntegrationEventHandler<RezervareAlocata>, IIntegrationEventHandler<RezervareNeacoperita>,
      IIntegrationEventHandler<RezervariAproapeDeExpirare>
{
    private static readonly CultureInfo Romanian = CultureInfo.GetCultureInfo("ro-RO");

    public Task HandleAsync(RezervarePreluata evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        return NotifyAsync(evt.CompanyId, evt.SourceModule, evt.SourceDocumentType, evt.SourceDocumentId, (number, userId) => new NotificationDto("Sales.ReservationTakenOver",
            $"Rezervarea comenzii {number} a fost preluată",
            string.Create(Romanian, $"{evt.TakenByName} a preluat {evt.Qty:0.######} din marfa rezervată pentru comanda {number}. Motiv: {evt.Reason}. Cantitatea a trecut în așteptare."),
            OrderLink(evt.SourceDocumentId), "SalesOrder", evt.SourceDocumentId, $"taken-over:{evt.EventId}"), ct);
    }

    public Task HandleAsync(RezervareAlocata evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        // Doar cand linia nu mai are nimic in asteptare: „comanda e acum acoperita”; o alocare partiala nu schimba ce are de facut agentul.
        return evt.QtyWaiting > 0 || evt.QtyAllocated <= 0
            ? Task.CompletedTask
            : NotifyAsync(evt.CompanyId, evt.SourceModule, evt.SourceDocumentType, evt.SourceDocumentId, (number, userId) => new NotificationDto("Sales.OrderCovered",
                $"Comanda {number}: o linie are acum marfa rezervată",
                string.Create(Romanian, $"S-au alocat {evt.QtyAllocated:0.######} și linia nu mai așteaptă marfă."), OrderLink(evt.SourceDocumentId), "SalesOrder",
                evt.SourceDocumentId, $"order-covered:{evt.EventId}"), ct);
    }

    public Task HandleAsync(RezervareNeacoperita evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        return NotifyAsync(evt.CompanyId, evt.SourceModule, evt.SourceDocumentType, evt.SourceDocumentId, (number, userId) => new NotificationDto("Sales.ReservationUncovered",
            $"Comanda {number}: o rezervare a rămas fără marfă",
            string.Create(Romanian, $"Lipsesc {evt.QtyUncovered:0.######} din marfa rezervată. Cantitatea a trecut în așteptare și livrarea poate întârzia."),
            OrderLink(evt.SourceDocumentId), "SalesOrder", evt.SourceDocumentId, $"uncovered:{evt.EventId}"), ct);
    }

    public async Task HandleAsync(RezervariAproapeDeExpirare evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        foreach (var line in evt.Reservations)
        {
            await NotifyAsync(evt.CompanyId, line.SourceModule, line.SourceDocumentType, line.SourceDocumentId, (number, userId) => new NotificationDto(
                "Sales.ReservationExpiring", $"Rezervarea comenzii {number} expiră curând",
                $"Rezervarea expiră la {line.ExpiresAt:dd.MM.yyyy HH:mm}. O puteți prelungi din ecranul de rezervări.", OrderLink(line.SourceDocumentId), "SalesOrder",
                line.SourceDocumentId, $"expiring:{line.ReservationId}:{line.ExpiresAt:yyyyMMddHH}"), ct).ConfigureAwait(false);
        }
    }

    private static string OrderLink(long orderId) => $"/vanzari/comenzi/{orderId}";

    private async Task NotifyAsync(int companyId, string sourceModule, string sourceDocumentType, long orderId,
        Func<string, int, NotificationDto> build, CancellationToken ct)
    {
        if (!RecalculateRiskOnReservation.IsOrderReservation(sourceModule, sourceDocumentType))
        {
            return;
        }

        var order = await session.Connection.QuerySingleOrDefaultAsync<OrderAgent>(new CommandDefinition("sales.usp_SalesOrder_GetAgentUser",
            new { CompanyId = companyId, OrderId = orderId }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
        if (order?.UserId is not { } userId)
        {
            return;
        }

        await notifications.NotifyUsersAsync([userId], build(order.Number ?? orderId.ToString(CultureInfo.InvariantCulture), userId), ct).ConfigureAwait(false);
    }

    private sealed record OrderAgent(string? Number, int? UserId);
}
