namespace Erp.FixedAssets.Application.Disposals;

// Raspunsul HTTP al iesirii cu sumele si cantitatile ca text (UI-05; plan 5.1, E19e). Tipurile *Data cu decimal raman pentru validare, note,
// evenimente, imputari si formularele tiparite; aici se formateaza numai ce pleaca spre ecran.

public sealed record AssetDisposalLineDto(long Id, short LineNumber, long AssetId, string InventoryNumber, string AssetName, byte AssetStatus,
    int AssetGroupId, string AssetGroupCode, long? ParentLineId, string? ParentInventoryNumber, long? SourceLineId, string? IncomeAmount,
    byte? PriorAssetStatus, bool IsPosted, string? ConditionNote = null, string? ContractValue = null);

public sealed record AssetDisposalBookDto(long LineId, string BookCode, string GrossValue, string AccumulatedDepreciation, string ExitDepreciation,
    short ExitMonths, string Impairment, string RevaluationReserve, string NetValue);

public sealed record AssetDisposalRecoveryDto(long Id, short LineNumber, int ItemVariantId, string VariantCode, string VariantName, string UomCode,
    string Qty, string UnitPrice, string Amount);

public sealed record AssetDisposalChargeDto(long AssetId, byte Treatment, int? EmployeeId, string? EmployeeName, int? PartnerId, string? PartnerName,
    string? Amount, DateOnly? DueDate, string? DecisionRef, bool IsCalamity = false);

/// <summary>Iesirea pentru ecran; BookNetValue = valoarea neta BOOK a documentului, adunata pe server (M5.7).</summary>
public sealed record AssetDisposalDto(long Id, int TransactionTypeId, string TransactionCode, string TransactionName, string DisposalKind, string? Number,
    DateOnly DocumentDate, int? ReasonId, string? ReasonName, int? PartnerId, string? PartnerName, string? SourceDocumentType, long? SourceDocumentId,
    DateTime? ApprovedAt, string? ApprovedByName, byte Status, string? Notes, DateTime? ValidatedAt, DateOnly? ReversalDate, string? ReversalReason,
    DateTime CreatedAt, int CreatedBy, IReadOnlyList<AssetDisposalLineDto> Lines, IReadOnlyList<AssetDisposalBookDto> Books,
    IReadOnlyList<AssetDisposalMemberDto> Members, int? RecoveryWarehouseId, int? RecoveryStockDocumentId, string? RecoveryStockNumber,
    IReadOnlyList<AssetDisposalRecoveryDto> Recoveries, byte[] RowVersion, string BookNetValue)
{
    public string? ContractRef { get; init; }

    public bool IsSponsorship { get; init; }

    public string? InvestmentAccountCode { get; init; }

    public byte? ToInUseCause { get; init; }

    public IReadOnlyList<AssetDisposalChargeDto> Charges { get; init; } = [];

    public IReadOnlyList<AssetDisposalInUseItemDto> InUseItems { get; init; } = [];

    public long? InUseIssueId { get; init; }

    public string? InUseIssueNumber { get; init; }
}

internal static class DisposalResponses
{
    public static AssetDisposalDto ToDto(this AssetDisposalData d) => new(d.Id, d.TransactionTypeId, d.TransactionCode, d.TransactionName,
        d.DisposalKind, d.Number, d.DocumentDate, d.ReasonId, d.ReasonName, d.PartnerId, d.PartnerName, d.SourceDocumentType, d.SourceDocumentId,
        d.ApprovedAt, d.ApprovedByName, d.Status, d.Notes, d.ValidatedAt, d.ReversalDate, d.ReversalReason, d.CreatedAt, d.CreatedBy,
        [.. d.Lines.Select(l => new AssetDisposalLineDto(l.Id, l.LineNumber, l.AssetId, l.InventoryNumber, l.AssetName, l.AssetStatus, l.AssetGroupId,
            l.AssetGroupCode, l.ParentLineId, l.ParentInventoryNumber, l.SourceLineId, FaAmounts.Money(l.IncomeAmount), l.PriorAssetStatus, l.IsPosted,
            l.ConditionNote, FaAmounts.Money(l.ContractValue)))],
        [.. d.Books.Select(b => new AssetDisposalBookDto(b.LineId, b.BookCode, FaAmounts.Money(b.GrossValue), FaAmounts.Money(b.AccumulatedDepreciation),
            FaAmounts.Money(b.ExitDepreciation), b.ExitMonths, FaAmounts.Money(b.Impairment), FaAmounts.Money(b.RevaluationReserve),
            FaAmounts.Money(b.NetValue)))],
        d.Members, d.RecoveryWarehouseId, d.RecoveryStockDocumentId, d.RecoveryStockNumber,
        [.. d.Recoveries.Select(r => new AssetDisposalRecoveryDto(r.Id, r.LineNumber, r.ItemVariantId, r.VariantCode, r.VariantName, r.UomCode,
            FaAmounts.Qty(r.Qty), FaAmounts.Qty(r.UnitPrice), FaAmounts.Money(r.Amount)))],
        d.RowVersion, FaAmounts.Money(d.BookNetValue))
    {
        ContractRef = d.ContractRef,
        IsSponsorship = d.IsSponsorship,
        InvestmentAccountCode = d.InvestmentAccountCode,
        ToInUseCause = d.ToInUseCause,
        Charges = [.. d.Charges.Select(c => new AssetDisposalChargeDto(c.AssetId, c.Treatment, c.EmployeeId, c.EmployeeName, c.PartnerId, c.PartnerName,
            FaAmounts.Money(c.Amount), c.DueDate, c.DecisionRef, c.IsCalamity))],
        InUseItems = d.InUseItems,
        InUseIssueId = d.InUseIssueId,
        InUseIssueNumber = d.InUseIssueNumber,
    };
}
