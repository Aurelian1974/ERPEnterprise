namespace Erp.FixedAssets.Application.InUse;

// Raspunsurile HTTP ale obiectelor in folosinta cu sumele si cantitatile ca text (UI-05; plan 5.1, E19c). Tipurile *Data cu decimal raman pentru
// validare, notele contabile, verificarea soldului 8035 si tiparire; aici se formateaza numai ce pleaca spre ecran.

public sealed record InUseIssueLineDto(long Id, short LineNumber, long? SourceLineId, int ItemId, string ItemCode, string ItemName, int? ItemVariantId,
    string UomCode, string Quantity, string UnitValue, string Amount, int? EmployeeId, string? EmployeeName, int? LocationId, string? LocationName,
    int? CostCenterId, string? CostCenterName, string? Notes, DateOnly? PlacedOn = null);

public sealed record InUseIssueRecordDto(long Id, long IssueLineId, string? IndividualNumber, string Quantity, string Value);

public sealed record InUseIssueDto(long Id, int TransactionTypeId, string TransactionCode, string Behavior, string? Number, DateOnly DocumentDate,
    long? SourceStockIssueId, string? SourceNumber, bool PostsOffBalance, byte Status, string? Notes, DateTime? ValidatedAt, DateOnly? ReversalDate,
    string? ReversalReason, DateTime CreatedAt, int CreatedBy, IReadOnlyList<InUseIssueLineDto> Lines, IReadOnlyList<InUseIssueRecordDto> Records,
    byte[] RowVersion, string Amount);

public sealed record EmployeeHandoverItemDto(long Id, string Kind, long? AssetId, long? InUseRecordId, string? Code, string Name, string? LocationName,
    string Quantity, string Value, byte? Resolution, string? ResolutionDocumentType, long? ResolutionDocumentId, string? DocumentNumber,
    string? DocumentTransactionCode, byte? DocumentStatus, long? ThirdPartyAssetId = null);

public sealed record EmployeeHandoverDto(long Id, string Number, int EmployeeId, string EmployeeName, DateOnly OpenedOn, DateOnly LeaveDate,
    int? SuccessorEmployeeId, string? SuccessorName, byte Status, string? ChargeTotal, string? Notes, IReadOnlyList<EmployeeHandoverItemDto> Items,
    byte[] RowVersion, byte? WithholdingBasis = null, string? WithholdingAmount = null);

public sealed record ThirdPartyAssetDto(long Id, byte Kind, string OffBalanceAccountCode, string? InventoryNumber, string Name, int OwnerPartnerId,
    string OwnerName, string? ContractNumber, DateOnly? ContractStart, DateOnly? ContractEnd, string DeclaredValue, int LocationId, string LocationName,
    int? EmployeeId, string? EmployeeName, DateOnly ReceivedOn, DateOnly? ReturnedOn, byte Status, string? Notes, byte[] RowVersion);

public sealed record InUseOpeningCheckDto(DateOnly Date, string Register, string Ledger, string Difference, bool Balanced,
    IReadOnlyList<InUseOpeningEmployeeDto>? Employees = null);

public sealed record InUseOpeningEmployeeDto(int? EmployeeId, string Register, string Ledger, string Difference);

public sealed record InUseOperationLineDto(long Id, short LineNumber, long InUseRecordId, int ItemId, string ItemCode, string ItemName, string UomCode,
    string? IndividualNumber, int? FromEmployeeId, string? FromEmployeeName, int? FromLocationId, string? FromLocationName, int? FromCostCenterId,
    string RecordQuantity, string RecordValue, string Quantity, string? Value, int? ToEmployeeId, string? ToEmployeeName, int? ToLocationId,
    string? ToLocationName, int? ToCostCenterId, string? ToCostCenterName, byte? Condition, long? NewRecordId, byte? Treatment, int? ChargeEmployeeId,
    string? ChargeEmployeeName, int? ChargePartnerId, string? ChargePartnerName, string? ChargeAmount, DateOnly? DueDate, string? DecisionRef,
    string? Notes);

public sealed record InUseOperationRecoveryDto(short LineNumber, int ItemVariantId, string VariantCode, string ItemName, string Qty, string UnitPrice,
    string Amount);

/// <summary>Miscarea obiectelor in folosinta pentru ecran (plan 5.1, E19d); Value = totalul liniilor.</summary>
public sealed record InUseOperationDto(long Id, int TransactionTypeId, string TransactionCode, string Behavior, byte Kind, string? Number,
    DateOnly DocumentDate, byte Status, string? Reason, string? Notes, int? RecoveryWarehouseId, int? RecoveryStockDocumentId, string? RecoveryStockNumber,
    DateTime? ValidatedAt, DateOnly? ReversalDate, string? ReversalReason, DateTime CreatedAt, int CreatedBy, IReadOnlyList<InUseOperationLineDto> Lines,
    IReadOnlyList<InUseOperationMemberDto> Members, IReadOnlyList<InUseOperationRecoveryDto> Recoveries, byte[] RowVersion, string Value);

internal static class InUseResponses
{
    public static InUseOperationDto ToDto(this InUseOperationData d) => new(d.Id, d.TransactionTypeId, d.TransactionCode, d.Behavior, d.Kind, d.Number,
        d.DocumentDate, d.Status, d.Reason, d.Notes, d.RecoveryWarehouseId, d.RecoveryStockDocumentId, d.RecoveryStockNumber, d.ValidatedAt,
        d.ReversalDate, d.ReversalReason, d.CreatedAt, d.CreatedBy,
        [.. d.Lines.Select(l => new InUseOperationLineDto(l.Id, l.LineNumber, l.InUseRecordId, l.ItemId, l.ItemCode, l.ItemName, l.UomCode,
            l.IndividualNumber, l.FromEmployeeId, l.FromEmployeeName, l.FromLocationId, l.FromLocationName, l.FromCostCenterId,
            FaAmounts.Qty(l.RecordQuantity), FaAmounts.Money(l.RecordValue), FaAmounts.Qty(l.Quantity), FaAmounts.Money(l.Value), l.ToEmployeeId,
            l.ToEmployeeName, l.ToLocationId, l.ToLocationName, l.ToCostCenterId, l.ToCostCenterName, l.Condition, l.NewRecordId, l.Treatment,
            l.ChargeEmployeeId, l.ChargeEmployeeName, l.ChargePartnerId, l.ChargePartnerName, FaAmounts.Money(l.ChargeAmount), l.DueDate, l.DecisionRef,
            l.Notes))],
        d.Members,
        [.. d.Recoveries.Select(r => new InUseOperationRecoveryDto(r.LineNumber, r.ItemVariantId, r.VariantCode, r.ItemName, FaAmounts.Qty(r.Qty),
            FaAmounts.Qty(r.UnitPrice), FaAmounts.Money(r.Amount)))],
        d.RowVersion, FaAmounts.Money(d.Value));

    public static InUseIssueDto ToDto(this InUseIssueData d) => new(d.Id, d.TransactionTypeId, d.TransactionCode, d.Behavior, d.Number, d.DocumentDate,
        d.SourceStockIssueId, d.SourceNumber, d.PostsOffBalance, d.Status, d.Notes, d.ValidatedAt, d.ReversalDate, d.ReversalReason, d.CreatedAt,
        d.CreatedBy,
        [.. d.Lines.Select(l => new InUseIssueLineDto(l.Id, l.LineNumber, l.SourceLineId, l.ItemId, l.ItemCode, l.ItemName, l.ItemVariantId, l.UomCode,
            FaAmounts.Qty(l.Quantity), FaAmounts.Qty(l.UnitValue), FaAmounts.Money(l.Amount), l.EmployeeId, l.EmployeeName, l.LocationId, l.LocationName,
            l.CostCenterId, l.CostCenterName, l.Notes, l.PlacedOn))],
        [.. d.Records.Select(r => new InUseIssueRecordDto(r.Id, r.IssueLineId, r.IndividualNumber, FaAmounts.Qty(r.Quantity), FaAmounts.Money(r.Value)))],
        d.RowVersion, FaAmounts.Money(d.Amount));

    public static EmployeeHandoverDto ToDto(this EmployeeHandoverData h) => new(h.Id, h.Number, h.EmployeeId, h.EmployeeName, h.OpenedOn, h.LeaveDate,
        h.SuccessorEmployeeId, h.SuccessorName, h.Status, FaAmounts.Money(h.ChargeTotal), h.Notes,
        [.. h.Items.Select(i => new EmployeeHandoverItemDto(i.Id, i.Kind, i.AssetId, i.InUseRecordId, i.Code, i.Name, i.LocationName,
            FaAmounts.Qty(i.Quantity), FaAmounts.Money(i.Value), i.Resolution, i.ResolutionDocumentType, i.ResolutionDocumentId, i.DocumentNumber,
            i.DocumentTransactionCode, i.DocumentStatus, i.ThirdPartyAssetId))],
        h.RowVersion, h.WithholdingBasis, FaAmounts.Money(h.WithholdingAmount));

    public static ThirdPartyAssetDto ToDto(this ThirdPartyAssetData a) => new(a.Id, a.Kind, a.OffBalanceAccountCode, a.InventoryNumber, a.Name,
        a.OwnerPartnerId, a.OwnerName, a.ContractNumber, a.ContractStart, a.ContractEnd, FaAmounts.Money(a.DeclaredValue), a.LocationId, a.LocationName,
        a.EmployeeId, a.EmployeeName, a.ReceivedOn, a.ReturnedOn, a.Status, a.Notes, a.RowVersion);

    public static InUseOpeningCheckDto ToDto(this InUseOpeningCheckData c) => new(c.Date, FaAmounts.Money(c.Register), FaAmounts.Money(c.Ledger),
        FaAmounts.Money(c.Difference), c.Balanced,
        c.Employees is null ? null : [.. c.Employees.Select(e => new InUseOpeningEmployeeDto(e.EmployeeId, FaAmounts.Money(e.Register),
            FaAmounts.Money(e.Ledger), FaAmounts.Money(e.Difference)))]);
}
