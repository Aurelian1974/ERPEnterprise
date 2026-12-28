using Erp.Core.Contracts;
using Erp.Purchasing.Application.Settings;

namespace Erp.Purchasing.Infrastructure.Events;

/// <summary>
/// Consumatorul FirmaModificata (02.04, A1 5.2): la activarea modulului pe o firma, setarile implicite si seriile documentelor pe anul curent.
/// Idempotent (02.01, 4.5): ce exista nu se schimba.
/// </summary>
public sealed class InitializeCompanyPurchasing(IDbSession session, IPurchaseSettingsStore settings, ICurrentContext context) : IIntegrationEventHandler<FirmaModificata>
{
    public Task HandleAsync(FirmaModificata evt, CancellationToken ct)
    {
        session.RequireTransaction();
        return settings.EnsureAsync(evt.CompanyId, context.UserId, ct);
    }
}
