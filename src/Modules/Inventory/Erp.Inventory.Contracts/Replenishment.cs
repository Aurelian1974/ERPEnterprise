using Erp.Core.Contracts;

namespace Erp.Inventory.Contracts;

/// <summary>O linie propusa la aprovizionare: gestiunea, varianta, cantitatea in UM de baza si data la care e nevoie de ea.</summary>
public sealed record ReplenishmentProposalLine(int WarehouseId, int ItemVariantId, decimal Qty, DateOnly NeededDate);

/// <summary>
/// Propunerea de aprovizionare din raportul de stoc sub minim (02.05, S7 3.5, 5.1), la cerere: cantitatea pana la maxim, pe baza disponibilului
/// proiectat. Consumator: Achizitii, care decide comanda.
/// </summary>
public sealed record PropunereAprovizionare(IReadOnlyList<ReplenishmentProposalLine> Lines) : IntegrationEvent;
