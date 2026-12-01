using Erp.Core.Contracts;

namespace Erp.Inventory.Contracts;

/// <summary>
/// Pornirea unui inventar (02.05, S6 5.1): gestiunea, tipul, momentul de referinta, modul de blocare si perimetrul (variantele selectiei; gol =
/// toata gestiunea). Consumatori: WMS (blocheaza celulele), POS (avertizare), Notificari.
/// </summary>
public sealed record InventarPornit(long InventoryCountId, string Number, int WarehouseId, InventoryCountType CountType, DateTime ReferenceAt,
    CountFreezeMode FreezeMode, IReadOnlyList<int> ScopeItemVariantIds) : IntegrationEvent;
