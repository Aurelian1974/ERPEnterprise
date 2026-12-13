namespace Erp.FixedAssets.Application.Counts;

// Raspunsurile HTTP ale inventarului cu sumele si cantitatile ca text (UI-05; plan 5.1, E19b). Tipurile *Data cu decimal raman pentru reguli
// (AssetCountValuation), generarea documentelor si tiparire; aici se formateaza numai ce pleaca spre ecran.

public sealed record AssetCountProgressDto(int? LocationId, string? LocationName, int Lines, int Checked, int Assets, int InUseRecords, int ThirdParty,
    int Documentary, string BookValue, DateTime? FinishedAt = null);

public sealed record AssetCountDto(long Id, string Number, int TransactionTypeId, string TransactionCode, DateOnly CountDate, DateOnly? DueDate,
    bool IncludeAssets, bool IncludeInUse, bool IncludeThirdParty, string? DecisionReference, byte Status, string? Notes, DateTime? StartedAt, int Lines,
    int Checked, string BookValue, int ChangedLines, IReadOnlyList<AssetCountRefDto> Locations, IReadOnlyList<AssetCountRefDto> Groups,
    IReadOnlyList<AssetCountCommitteeDto> Committees, IReadOnlyList<AssetCountProgressDto> Progress, byte[] RowVersion,
    int? DecisionAttachmentId = null, string? DecisionFileName = null);

public sealed record AssetCountLineDto(long Id, byte LineKind, long? AssetId, long? InUseRecordId, long? ThirdPartyAssetId, string LabelCode, string Name,
    string UomCode, int? ExpectedLocationId, string? ExpectedLocationName, int? ExpectedEmployeeId, string? ExpectedEmployeeName, string ExpectedQuantity,
    string BookValue, byte CheckMode, bool IsConserved, string? FoundQuantity, int? FoundLocationId, string? FoundLocationName, byte? Condition,
    bool LabelRenewal, DateTime? ScannedAt, string? OwnerName, string? ContractNumber, DateOnly? ContractStart, string? ImpairedValue = null,
    string? ImpairmentReason = null, IReadOnlyList<AssetCountComponentDto>? Components = null);

public sealed record AssetCountComponentDto(long AssetId, string? InventoryNumber, string Name, string BookValue);

public sealed record AssetCountDifferenceDto(long? AssetCountLineId, long? AssetCountScanId, byte DifferenceKind, byte? LineKind, long? AssetId,
    long? InUseRecordId, long? ThirdPartyAssetId, string? LabelCode, string? Name, int? ExpectedLocationId, string? ExpectedLocationName,
    int? FoundLocationId, string? FoundLocationName, int? ExpectedEmployeeId, string? ExpectedEmployeeName, string? ExpectedQuantity,
    string? FoundQuantity, string Quantity, string? BookValue, byte? Condition, long? ResolutionId, byte? ResolutionKind, int? ChargeEmployeeId,
    string? ChargeEmployeeName, string? ChargeAmount, string? FairValue, int? AssetGroupId, string? Reason, string? DocumentType, long? DocumentId,
    string? DocumentNumber, bool? DocumentValidated);

/// <summary>Rezultatul inventarului pe conturi, pentru ecran (in Contracts ramane AssetCountAccountRowDto cu decimal, pentru Finante).</summary>
public sealed record AssetCountResultRowDto(string AccountCode, string BookValue, string InventoryValue);

internal static class AssetCountResponses
{
    public static AssetCountDto ToDto(this AssetCountData c) => new(c.Id, c.Number, c.TransactionTypeId, c.TransactionCode, c.CountDate, c.DueDate,
        c.IncludeAssets, c.IncludeInUse, c.IncludeThirdParty, c.DecisionReference, c.Status, c.Notes, c.StartedAt, c.Lines, c.Checked,
        FaAmounts.Money(c.BookValue), c.ChangedLines, c.Locations, c.Groups, c.Committees,
        [.. c.Progress.Select(p => new AssetCountProgressDto(p.LocationId, p.LocationName, p.Lines, p.Checked, p.Assets, p.InUseRecords, p.ThirdParty,
            p.Documentary, FaAmounts.Money(p.BookValue), p.FinishedAt))],
        c.RowVersion, c.DecisionAttachmentId, c.DecisionFileName);

    public static AssetCountLineDto ToDto(this AssetCountLineData l) => new(l.Id, l.LineKind, l.AssetId, l.InUseRecordId, l.ThirdPartyAssetId,
        l.LabelCode, l.Name, l.UomCode, l.ExpectedLocationId, l.ExpectedLocationName, l.ExpectedEmployeeId, l.ExpectedEmployeeName,
        FaAmounts.Qty(l.ExpectedQuantity), FaAmounts.Money(l.BookValue), l.CheckMode, l.IsConserved, FaAmounts.Qty(l.FoundQuantity), l.FoundLocationId,
        l.FoundLocationName, l.Condition, l.LabelRenewal, l.ScannedAt, l.OwnerName, l.ContractNumber, l.ContractStart, FaAmounts.Money(l.ImpairedValue),
        l.ImpairmentReason,
        l.Components is null ? null : [.. l.Components.Select(c => new AssetCountComponentDto(c.AssetId, c.InventoryNumber, c.Name, FaAmounts.Money(c.BookValue)))]);

    public static AssetCountDifferenceDto ToDto(this AssetCountDifferenceData d) => new(d.AssetCountLineId, d.AssetCountScanId, d.DifferenceKind,
        d.LineKind, d.AssetId, d.InUseRecordId, d.ThirdPartyAssetId, d.LabelCode, d.Name, d.ExpectedLocationId, d.ExpectedLocationName,
        d.FoundLocationId, d.FoundLocationName, d.ExpectedEmployeeId, d.ExpectedEmployeeName, FaAmounts.Qty(d.ExpectedQuantity),
        FaAmounts.Qty(d.FoundQuantity), FaAmounts.Qty(d.Quantity), FaAmounts.Money(d.BookValue), d.Condition, d.ResolutionId, d.ResolutionKind,
        d.ChargeEmployeeId, d.ChargeEmployeeName, FaAmounts.Money(d.ChargeAmount), FaAmounts.Money(d.FairValue), d.AssetGroupId, d.Reason,
        d.DocumentType, d.DocumentId, d.DocumentNumber, d.DocumentValidated);
}
