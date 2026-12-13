namespace Erp.FixedAssets.Application.Intakes;

// Raspunsul HTTP al receptiei cu sumele, cantitatile si cursul ca text (UI-05; plan 5.1, E19h). Tipurile *Data cu decimal raman pentru verificarea
// liniilor, validare, note, ajustarile de pret si preluarea soldurilor; aici se formateaza numai ce pleaca spre ecran.

public sealed record AssetIntakeBookDto(string BookCode, int DepreciationProfileId, short UsefulLifeMonths, int? LifeReasonId, short PriorDepreciationMonths,
    string PriorAccumulatedDepreciation, string SalvageValue, string? UnitsTotal, DateOnly? DepreciationStart, string? OpeningGrossValue = null,
    string OpeningImpairment = "0.00", string OpeningRevaluationReserve = "0.00");

public sealed record AssetIntakeLineDto(long Id, short LineNumber, long AssetId, string? InventoryNumber, string Name, int? ItemId, int? ItemVariantId,
    int AssetGroupId, string AssetGroupCode, int? ClassificationId, string? ClassificationCode, string IntakeValue, string NonDeductibleVat,
    string AdditionalCost, int? LocationId, int? ResponsibleEmployeeId, int? CostCenterId, int? DepartmentId, string? SerialNumber, short? ManufactureYear,
    DateOnly? WarrantyUntil, short? ParentLineNumber, int? SupplierPartnerId, string? SourceDocumentType, long? SourceDocumentId, long? SourceLineId,
    string? Notes, byte AssetStatus, IReadOnlyList<AssetIntakeBookDto> Books, DateOnly? OpeningIntakeDate = null, DateOnly? OpeningCommissioningDate = null,
    int? CustodyId = null);

public sealed record AssetIntakeDto(long Id, int TransactionTypeId, string TransactionCode, string Behavior, string? Number, DateOnly DocumentDate,
    DateOnly AccountingDate, int AcquisitionModeId, string AcquisitionModeCode, int? PartnerId, string? PartnerName, string? SourceDocumentRef,
    string? CurrencyCode, string? ExchangeRate, bool CommissionImmediately, byte Status, string? Notes, DateTime? ValidatedAt, DateOnly? ReversalDate,
    string? ReversalReason, DateTime CreatedAt, int CreatedBy, IReadOnlyList<AssetIntakeLineDto> Lines, byte[] RowVersion);

internal static class IntakeResponses
{
    public static AssetIntakeDto ToDto(this AssetIntakeData d) => new(d.Id, d.TransactionTypeId, d.TransactionCode, d.Behavior, d.Number, d.DocumentDate,
        d.AccountingDate, d.AcquisitionModeId, d.AcquisitionModeCode, d.PartnerId, d.PartnerName, d.SourceDocumentRef, d.CurrencyCode,
        FaAmounts.Qty(d.ExchangeRate), d.CommissionImmediately, d.Status, d.Notes, d.ValidatedAt, d.ReversalDate, d.ReversalReason, d.CreatedAt,
        d.CreatedBy,
        [.. d.Lines.Select(l => new AssetIntakeLineDto(l.Id, l.LineNumber, l.AssetId, l.InventoryNumber, l.Name, l.ItemId, l.ItemVariantId,
            l.AssetGroupId, l.AssetGroupCode, l.ClassificationId, l.ClassificationCode, FaAmounts.Money(l.IntakeValue), FaAmounts.Money(l.NonDeductibleVat),
            FaAmounts.Money(l.AdditionalCost), l.LocationId, l.ResponsibleEmployeeId, l.CostCenterId, l.DepartmentId, l.SerialNumber, l.ManufactureYear,
            l.WarrantyUntil, l.ParentLineNumber, l.SupplierPartnerId, l.SourceDocumentType, l.SourceDocumentId, l.SourceLineId, l.Notes, l.AssetStatus,
            [.. l.Books.Select(b => new AssetIntakeBookDto(b.BookCode, b.DepreciationProfileId, b.UsefulLifeMonths, b.LifeReasonId, b.PriorDepreciationMonths,
                FaAmounts.Money(b.PriorAccumulatedDepreciation), FaAmounts.Money(b.SalvageValue), FaAmounts.Qty(b.UnitsTotal), b.DepreciationStart,
                FaAmounts.Money(b.OpeningGrossValue), FaAmounts.Money(b.OpeningImpairment), FaAmounts.Money(b.OpeningRevaluationReserve)))],
            l.OpeningIntakeDate, l.OpeningCommissioningDate, l.CustodyId))],
        d.RowVersion);
}
