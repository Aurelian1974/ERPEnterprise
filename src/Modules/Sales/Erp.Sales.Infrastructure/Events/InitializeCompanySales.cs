using Erp.Core.Contracts;
using Erp.Sales.Application.Settings;

namespace Erp.Sales.Infrastructure.Events;

/// <summary>
/// Consumatorul FirmaModificata (02.03, V1 5.2): la activarea modulului pe o firma, setarile implicite si seriile documentelor pe anul curent.
/// Idempotent (02.01, 4.5): ce exista nu se schimba. Tranzactiile si nomenclatoarele sunt ale instalarii (seed).
/// </summary>
public sealed class InitializeCompanySales(IDbSession session, ISalesSettingsStore settings, ICurrentContext context) : IIntegrationEventHandler<FirmaModificata>
{
    public Task HandleAsync(FirmaModificata evt, CancellationToken ct)
    {
        session.RequireTransaction();
        return settings.EnsureAsync(evt.CompanyId, context.UserId, ct);
    }
}
