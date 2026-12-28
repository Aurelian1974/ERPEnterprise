using Erp.Core.Contracts;
using Erp.Purchasing.Application.Catalog;
using Erp.Purchasing.Application.Prices;

namespace Erp.Purchasing.Infrastructure.Events;

/// <summary>
/// Consumatorul PartenerModificat (02.04, A1 4.5 si 5.2): partenerul care nu mai e furnizor activ isi pierde randurile active de catalog si listele de
/// preturi active (cele care au inceput se inchid ieri, cele viitoare revin la ciorna). ArticolModificat nu cere un consumator: o varianta inactiva se vede
/// din legatura cu Nucleul (VariantIsActive) si nu mai intra in potrivire. Idempotent (02.01, 4.5).
/// </summary>
public sealed class DeactivateCatalogForPartner(IDbSession session, ISupplierCatalogStore catalog, ISupplierPriceStore prices, ICurrentContext context)
    : IIntegrationEventHandler<PartenerModificat>
{
    public async Task HandleAsync(PartenerModificat evt, CancellationToken ct)
    {
        session.RequireTransaction();
        await catalog.DeactivateForPartnerAsync(evt.PartnerId, context.UserId, ct).ConfigureAwait(false);
        await prices.DeactivateForPartnerAsync(evt.PartnerId, context.UserId, ct).ConfigureAwait(false);
    }
}
