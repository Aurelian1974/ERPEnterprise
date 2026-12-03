using Erp.Core.Contracts;

namespace Erp.Purchasing.Contracts;

// Necesarul de aprovizionare (02.04 A2 5.1, 6).

public sealed record NecesarValidatLine(int? ItemVariantId, int? WarehouseId, decimal QtyBase, byte Origin, byte Action, int? PartnerId);

/// <summary>Necesarul a fost validat (A2 5.1). Consumatori: MRP (ce a preluat Achizitiile din rularea lui), Raportare.</summary>
public sealed record NecesarValidat(long NeedId, string Number, IReadOnlyList<NecesarValidatLine> Lines) : IntegrationEvent;

/// <summary>O linie de necesar validata cu rest de comandat (A2 6).</summary>
public sealed record OpenNeedRow(long NeedLineId, int ItemVariantId, int WarehouseId, decimal OpenQtyBase, DateOnly NeededBy, byte Origin, byte Action);

/// <summary>Citit de MRP (02.08), ca sa nu replanifice ce e deja preluat de Achizitii.</summary>
public interface IPurchaseNeedReader
{
    Task<IReadOnlyList<OpenNeedRow>> GetOpenNeedAsync(int companyId, IReadOnlyCollection<int> itemVariantIds, CancellationToken ct);
}
