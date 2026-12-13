namespace Erp.FixedAssets.Application.Operations;

// Raspunsul HTTP al modificarii valorii cu sumele ca text (UI-05; plan 5.1, E19f). Tipurile *Data cu decimal raman pentru validare, note,
// planul de amortizare, raportul reevaluarii si formularele; aici se formateaza numai ce pleaca spre ecran.

public sealed record AssetValueChangeLineDto(long Id, short LineNumber, long AssetId, string InventoryNumber, string AssetName, byte AssetStatus,
    int AssetGroupId, byte ComponentPolicy, string? BookCode, string? Amount, short? RemainingLifeMonths, bool AsComponent, string? ComponentName,
    long? ComponentAssetId, string? ComponentInventoryNumber, string? SourceDocumentType, long? SourceDocumentId, long? SourceLineId, int? NewAssetGroupId,
    int? NewDepreciationProfileId, string? NewSalvageValue, string? NewUnitsTotal, string? Notes, string? RecoverableValue, int? NewClassificationId = null,
    int? OldAssetGroupId = null, byte? ReclassCause = null, string? TaxPriorYearsDifference = null, string? ReplacementCost = null);

public sealed record AssetValueChangeBookDto(long AssetId, string BookCode, short UsefulLifeMonths, int RemainingMonths, string GrossValue,
    string AccumulatedDepreciation, string Impairment, string NetValue, string RevaluationReserve, string DocumentGrossDelta,
    string DocumentImpairmentDelta, string DocumentDepreciationDelta, string DocumentReserveDelta);

public sealed record AssetValueChangeDto(long Id, int TransactionTypeId, string TransactionCode, string Behavior, string ChangeKind, string? Number,
    DateOnly DocumentDate, DateOnly EffectiveMonth, int? ReasonId, string? ReasonName, long? ConstructionId, string? ConstructionName, byte Status,
    string? Notes, DateTime? ValidatedAt, DateOnly? ReversalDate, string? ReversalReason, DateTime CreatedAt, int CreatedBy,
    IReadOnlyList<AssetValueChangeLineDto> Lines, IReadOnlyList<AssetValueChangeBookDto> Books, byte[] RowVersion);

internal static class ValueChangeResponses
{
    public static AssetValueChangeDto ToDto(this AssetValueChangeData d) => new(d.Id, d.TransactionTypeId, d.TransactionCode, d.Behavior, d.ChangeKind,
        d.Number, d.DocumentDate, d.EffectiveMonth, d.ReasonId, d.ReasonName, d.ConstructionId, d.ConstructionName, d.Status, d.Notes, d.ValidatedAt,
        d.ReversalDate, d.ReversalReason, d.CreatedAt, d.CreatedBy,
        [.. d.Lines.Select(l => new AssetValueChangeLineDto(l.Id, l.LineNumber, l.AssetId, l.InventoryNumber, l.AssetName, l.AssetStatus, l.AssetGroupId,
            l.ComponentPolicy, l.BookCode, FaAmounts.Money(l.Amount), l.RemainingLifeMonths, l.AsComponent, l.ComponentName, l.ComponentAssetId,
            l.ComponentInventoryNumber, l.SourceDocumentType, l.SourceDocumentId, l.SourceLineId, l.NewAssetGroupId, l.NewDepreciationProfileId,
            FaAmounts.Money(l.NewSalvageValue), FaAmounts.Qty(l.NewUnitsTotal), l.Notes, FaAmounts.Money(l.RecoverableValue), l.NewClassificationId,
            l.OldAssetGroupId, l.ReclassCause, FaAmounts.Money(l.TaxPriorYearsDifference), FaAmounts.Money(l.ReplacementCost)))],
        [.. d.Books.Select(b => new AssetValueChangeBookDto(b.AssetId, b.BookCode, b.UsefulLifeMonths, b.RemainingMonths, FaAmounts.Money(b.GrossValue),
            FaAmounts.Money(b.AccumulatedDepreciation), FaAmounts.Money(b.Impairment), FaAmounts.Money(b.NetValue), FaAmounts.Money(b.RevaluationReserve),
            FaAmounts.Money(b.DocumentGrossDelta), FaAmounts.Money(b.DocumentImpairmentDelta), FaAmounts.Money(b.DocumentDepreciationDelta),
            FaAmounts.Money(b.DocumentReserveDelta)))],
        d.RowVersion);
}
