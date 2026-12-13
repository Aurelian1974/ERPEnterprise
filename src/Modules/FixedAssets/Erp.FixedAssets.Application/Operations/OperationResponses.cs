using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Application.Operations;

// Raspunsurile HTTP ale reevaluarii in masa (previzualizarea), conservarii si restructurarii cu sumele ca text (UI-05; plan 5.1, E19g). Tipurile *Data
// cu decimal raman pentru calcul, validare, note si formulare; procentul cotei din restructurare ramane numar.

public sealed record RevaluationPreviewLineDto(long LineId, long AssetId, string InventoryNumber, string NetValue, string FairValue, string Difference,
    string ReserveDelta, string Result);

public sealed record RevaluationNoteLineDto(string AssetGroupCode, string Operation, string? DebitAccount, string? CreditAccount, string Amount, int Assets);

public sealed record RevaluationPreviewDto(int Assets, int WithoutValue, string NetValue, string FairValue, int Increases, string IncreaseAmount,
    int Decreases, string DecreaseAmount, IReadOnlyList<RevaluationPreviewLineDto> Lines, IReadOnlyList<RevaluationNoteLineDto> Note);

public sealed record AssetConservationLineDto(long Id, short LineNumber, long AssetId, string InventoryNumber, string AssetName, byte AssetStatus,
    string GrossValue, byte? SuspendedBooks, DateOnly? SuspendedFrom, short? SuspendedMonths, bool IsOpen);

public sealed record AssetConservationDto(long Id, int TransactionTypeId, string TransactionCode, string ConservationKind, string? Number,
    DateOnly DocumentDate, DateOnly EffectiveMonth, int? ReasonId, string? ReasonName, DateOnly? ExpectedEndDate, long? SourceConservationId,
    string? SourceNumber, byte Status, string? Notes, DateTime? ValidatedAt, DateOnly? ReversalDate, string? ReversalReason, DateTime CreatedAt,
    int CreatedBy, bool SettingsSuspendBook, bool SettingsSuspendTax, IReadOnlyList<AssetConservationLineDto> Lines, byte[] RowVersion);

public sealed record AssetRestructureSourceDto(long Id, short LineNumber, long AssetId, string InventoryNumber, string AssetName, byte AssetStatus,
    string AssetGroupCode, string GrossValue, string AccumulatedDepreciation);

public sealed record AssetRestructureTargetDto(long Id, short LineNumber, bool KeepsSource, long? AssetId, string? InventoryNumber, string? Name,
    decimal? SharePercent, string? GrossAmount, int? LocationId, string? LocationName, int? ResponsibleEmployeeId, int? CostCenterId,
    short? RemainingLifeMonths);

/// <summary>Efectul restructurarii pe o fisa si un regim, pentru ecran.</summary>
public sealed record AssetValueDeltaDto(long AssetId, string InventoryNumber, string BookCode, string MovementType, string GrossDelta,
    string DepreciationDelta, string ImpairmentDelta, string ReserveDelta);

public sealed record AssetRestructureDto(long Id, int TransactionTypeId, string TransactionCode, string RestructureKind, string? Number,
    DateOnly DocumentDate, DateOnly EffectiveMonth, byte Status, string? Notes, DateTime? ValidatedAt, DateOnly? ReversalDate, string? ReversalReason,
    DateTime CreatedAt, int CreatedBy, IReadOnlyList<AssetRestructureSourceDto> Sources, IReadOnlyList<AssetRestructureTargetDto> Targets,
    IReadOnlyList<AssetValueDeltaDto> Effects, byte[] RowVersion, long? TargetAssetId = null, string? TargetInventoryNumber = null, string? TargetName = null);

internal static class OperationResponses
{
    public static RevaluationPreviewDto ToDto(this RevaluationPreviewData p) => new(p.Assets, p.WithoutValue, FaAmounts.Money(p.NetValue),
        FaAmounts.Money(p.FairValue), p.Increases, FaAmounts.Money(p.IncreaseAmount), p.Decreases, FaAmounts.Money(p.DecreaseAmount),
        [.. p.Lines.Select(l => new RevaluationPreviewLineDto(l.LineId, l.AssetId, l.InventoryNumber, FaAmounts.Money(l.NetValue), FaAmounts.Money(l.FairValue),
            FaAmounts.Money(l.Difference), FaAmounts.Money(l.ReserveDelta), FaAmounts.Money(l.Result)))],
        [.. p.Note.Select(n => new RevaluationNoteLineDto(n.AssetGroupCode, n.Operation, n.DebitAccount, n.CreditAccount, FaAmounts.Money(n.Amount), n.Assets))]);

    public static AssetConservationDto ToDto(this AssetConservationData d) => new(d.Id, d.TransactionTypeId, d.TransactionCode, d.ConservationKind,
        d.Number, d.DocumentDate, d.EffectiveMonth, d.ReasonId, d.ReasonName, d.ExpectedEndDate, d.SourceConservationId, d.SourceNumber, d.Status, d.Notes,
        d.ValidatedAt, d.ReversalDate, d.ReversalReason, d.CreatedAt, d.CreatedBy, d.SettingsSuspendBook, d.SettingsSuspendTax,
        [.. d.Lines.Select(l => new AssetConservationLineDto(l.Id, l.LineNumber, l.AssetId, l.InventoryNumber, l.AssetName, l.AssetStatus,
            FaAmounts.Money(l.GrossValue), l.SuspendedBooks, l.SuspendedFrom, l.SuspendedMonths, l.IsOpen))],
        d.RowVersion);

    public static AssetRestructureDto ToDto(this AssetRestructureData d) => new(d.Id, d.TransactionTypeId, d.TransactionCode, d.RestructureKind,
        d.Number, d.DocumentDate, d.EffectiveMonth, d.Status, d.Notes, d.ValidatedAt, d.ReversalDate, d.ReversalReason, d.CreatedAt, d.CreatedBy,
        [.. d.Sources.Select(s => new AssetRestructureSourceDto(s.Id, s.LineNumber, s.AssetId, s.InventoryNumber, s.AssetName, s.AssetStatus,
            s.AssetGroupCode, FaAmounts.Money(s.GrossValue), FaAmounts.Money(s.AccumulatedDepreciation)))],
        [.. d.Targets.Select(t => new AssetRestructureTargetDto(t.Id, t.LineNumber, t.KeepsSource, t.AssetId, t.InventoryNumber, t.Name, t.SharePercent,
            FaAmounts.Money(t.GrossAmount), t.LocationId, t.LocationName, t.ResponsibleEmployeeId, t.CostCenterId, t.RemainingLifeMonths))],
        [.. d.Effects.Select(e => new AssetValueDeltaDto(e.AssetId, e.InventoryNumber, e.BookCode, e.MovementType, FaAmounts.Money(e.GrossDelta),
            FaAmounts.Money(e.DepreciationDelta), FaAmounts.Money(e.ImpairmentDelta), FaAmounts.Money(e.ReserveDelta)))],
        d.RowVersion, d.TargetAssetId, d.TargetInventoryNumber, d.TargetName);
}
