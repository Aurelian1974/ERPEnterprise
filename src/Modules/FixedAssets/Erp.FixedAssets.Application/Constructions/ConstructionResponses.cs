namespace Erp.FixedAssets.Application.Constructions;

// Raspunsurile investitiilor in curs spre ecran (E19j, UI-05): sumele si cantitatile ca text; regulile, notele si decontarea lucreaza pe tipurile cu decimal.

/// <summary>Un cost al investitiei, cu suma si cantitatea ca text. CostKind: 1 factura · 2 bon de consum · 3 manopera proprie · 4 dobanda. Status: 2 Activ · 3 Stornat.</summary>
public sealed record ConstructionCostDto(long Id, int TransactionTypeId, string TransactionCode, byte CostKind, DateOnly CostDate, string Amount, string? Qty,
    string? Description, int? PartnerId, string? PartnerName, int? CostCenterId, string? SourceDocumentType, long? SourceDocumentId, long? SourceLineId,
    string? SourceDocumentRef, byte Status, DateOnly? ReversalDate, string? ReversalReason, bool IfrsOnly);

/// <summary>Investitia in curs (m2-05), cu sumele ca text. Status: 1 Activa · 2 Decontata partial · 3 Decontata · 9 Anulata. Ramasul = acumulat − decontat.</summary>
public sealed record ConstructionDto(long Id, int TransactionTypeId, string TransactionCode, string Number, string Name, DateOnly StartDate, int AssetGroupId,
    string AssetGroupCode, int ProjectId, string ProjectCode, string ProjectName, int? TargetAssetGroupId, string? TargetAssetGroupCode, int? TargetClassificationId,
    string? TargetClassificationCode, string? Budget, string AccumulatedAmount, string SettledAmount, byte Status, string? Notes, DateTime CreatedAt, int CreatedBy,
    IReadOnlyList<ConstructionCostDto> Costs, byte[] RowVersion, string IfrsOnlyAmount, string IfrsOnlySettled, string RemainingAmount, string IfrsOnlyRemaining,
    bool BudgetExceeded);

internal static class ConstructionResponses
{
    public static ConstructionDto ToDto(this ConstructionData c) => new(c.Id, c.TransactionTypeId, c.TransactionCode, c.Number, c.Name, c.StartDate, c.AssetGroupId,
        c.AssetGroupCode, c.ProjectId, c.ProjectCode, c.ProjectName, c.TargetAssetGroupId, c.TargetAssetGroupCode, c.TargetClassificationId,
        c.TargetClassificationCode, FaAmounts.Money(c.Budget), FaAmounts.Money(c.AccumulatedAmount), FaAmounts.Money(c.SettledAmount), c.Status, c.Notes,
        c.CreatedAt, c.CreatedBy, [.. c.Costs.Select(ToDto)], c.RowVersion, FaAmounts.Money(c.IfrsOnlyAmount), FaAmounts.Money(c.IfrsOnlySettled),
        FaAmounts.Money(c.RemainingAmount), FaAmounts.Money(c.IfrsOnlyRemaining), c.BudgetExceeded);

    private static ConstructionCostDto ToDto(ConstructionCostData c) => new(c.Id, c.TransactionTypeId, c.TransactionCode, c.CostKind, c.CostDate,
        FaAmounts.Money(c.Amount), FaAmounts.Qty(c.Qty), c.Description, c.PartnerId, c.PartnerName, c.CostCenterId, c.SourceDocumentType, c.SourceDocumentId,
        c.SourceLineId, c.SourceDocumentRef, c.Status, c.ReversalDate, c.ReversalReason, c.IfrsOnly);
}
