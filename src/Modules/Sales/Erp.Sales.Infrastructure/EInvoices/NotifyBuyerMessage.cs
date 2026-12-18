using Erp.Core.Contracts;
using Erp.Integrations.Contracts;

namespace Erp.Sales.Infrastructure.EInvoices;

/// <summary>
/// Un mesaj al cumparatorului catre emitent descarcat din SPV (MesajCumparatorSPV, 02.14 4.4): notificare pentru operatorii de facturare (sau administrator,
/// daca rolul nu are utilizatori), fara prelucrare automata; o data pe mesaj.
/// </summary>
public sealed class NotifyBuyerMessage(IDbSession session, INotificationService notifications) : IIntegrationEventHandler<MesajCumparatorSPV>
{
    public const string TypeCode = "Sales.EInvoiceBuyerMessage";

    public Task HandleAsync(MesajCumparatorSPV evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        return notifications.NotifyRoleOrFallbackAsync(evt.CompanyId, "OPERATOR_FACTURARE", "ADMIN", new NotificationDto(TypeCode,
            "Mesaj de la un cumpărător în SPV",
            evt.UploadIndex is { } index ? $"Cumpărătorul a trimis un mesaj despre factura cu indexul de încărcare {index}." : "Cumpărătorul a trimis un mesaj în SPV.",
            "/integrari/mesaje-spv", "Intg.AnafMessage", evt.AnafId, $"sales-buyer-message-{evt.AnafId}"), ct);
    }
}
