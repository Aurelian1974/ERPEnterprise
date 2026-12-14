using Erp.Core.Application.Licensing;
using Erp.Core.Contracts;

namespace Erp.Core.Infrastructure.Licensing;

/// <summary>
/// Licenta incarcata in alt proces (02.01, 5, <see cref="LicentaActualizata"/>): procesul consumatorului, de exemplu Worker-ul, isi reincarca
/// licenta din baza imediat, ca modulele activate sa-si porneasca consumatorii si joburile fara sa astepte reincarcarea la 5 minute.
/// </summary>
public sealed class ReloadLicenseOnUpdate(ILicenseRefresh refresh) : IIntegrationEventHandler<LicentaActualizata>
{
    public Task HandleAsync(LicentaActualizata evt, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(evt);
        refresh.RequestRefresh();
        return Task.CompletedTask;
    }
}
