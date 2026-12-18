using Erp.Core.Contracts;
using Erp.Inventory.Application.Costing;
using Erp.Sales.Contracts;

namespace Erp.Inventory.Infrastructure.Events;

/// <summary>
/// Consumatorul PreturiVanzareModificate (02.03, V2 3.3; 02.05, S3 3.7, V2-A14): pretul nou al unei liste cu amanuntul intrat in vigoare devine cate un
/// document MP in ciorna pentru fiecare gestiune magazin legata de lista, datat cu intrarea in vigoare; gestionarul il verifica si il valideaza (stocul si
/// diferenta se calculeaza la validare). Se iau numai preturile de baza (prag de cel mult o unitate); pretul pe model se aplica variantelor lui fara pret
/// propriu in acelasi lot. Idempotent prin inbox (02.01, 4.5): un lot reluat nu dubleaza documentele.
/// </summary>
public sealed class CreateRetailPriceChanges(IDbSession session, IRetailValuationStore store, ICurrentContext context) : IIntegrationEventHandler<PreturiVanzareModificate>
{
    public async Task HandleAsync(PreturiVanzareModificate evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        if (evt.Kind != PriceListKind.Retail)
        {
            return;
        }

        var prices = evt.Prices.Where(p => p.MinQty <= 1m).ToList();
        var byVariant = new Dictionary<int, decimal>();
        foreach (var p in prices.Where(p => p.ItemVariantId is not null))
        {
            byVariant[p.ItemVariantId!.Value] = p.Price;
        }

        var byItem = prices.Where(p => p.ItemVariantId is null && p.ItemId is not null).GroupBy(p => p.ItemId!.Value).ToDictionary(g => g.Key, g => g.Last().Price);
        var targets = await store.PriceChangeTargetsAsync(evt.CompanyId, evt.PriceListId, byItem.Keys, ct).ConfigureAwait(false);
        foreach (var (variantId, itemId) in targets.Variants)
        {
            byVariant.TryAdd(variantId, byItem[itemId]);
        }

        if (byVariant.Count == 0)
        {
            return;
        }

        var lines = byVariant.OrderBy(p => p.Key).Select(p => (p.Key, p.Value)).ToList();
        var userId = context.UserId == 0 ? 1 : context.UserId;
        var notes = $"Prețuri noi din lista cu amănuntul, în vigoare de la {evt.EffectiveFrom:dd.MM.yyyy}.";
        foreach (var warehouseId in targets.WarehouseIds)
        {
            await store.SavePriceChangeAsync(evt.CompanyId, null, warehouseId, evt.EffectiveFrom, notes, lines, null, userId, ct).ConfigureAwait(false);
        }
    }
}
