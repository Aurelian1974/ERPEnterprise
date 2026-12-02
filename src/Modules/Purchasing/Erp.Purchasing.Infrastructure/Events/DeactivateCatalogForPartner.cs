using Erp.Core.Contracts;
using Erp.Purchasing.Application.Catalog;

namespace Erp.Purchasing.Infrastructure.Events;

/// <summary>
/// Consumatorul PartenerModificat (02.04, A1 5.2): partenerul care nu mai e furnizor activ isi pierde randurile active de catalog.
/// ArticolModificat nu cere un consumator: o varianta inactiva se vede din legatura cu Nucleul (VariantIsActive) si nu mai intra in potrivire.
/// Idempotent (02.01, 4.5).
/// </summary>
public sealed class DeactivateCatalogForPartner(ISupplierCatalogStore store) : IIntegrationEventHandler<PartenerModificat>
{
    public Task HandleAsync(PartenerModificat evt, CancellationToken ct) => store.DeactivateForPartnerAsync(evt.PartnerId, 1, ct);
}
