namespace Erp.FixedAssets.Contracts;

/// <summary>
/// Registrul mijloacelor fixe pentru alte module (02.15 M2 6): fisa si valorile ei pe regim, calculate din jurnal. Toate citirile sunt pe firma data
/// (precizare M2.1: si GetAsync, ca o fisa a altei firme sa nu fie vazuta dupa Id).
/// </summary>
public interface IAssetRegisterQueries
{
    Task<AssetSummaryDto?> GetAsync(int companyId, long assetId, CancellationToken ct);

    Task<AssetSummaryDto?> FindByInventoryNumberAsync(int companyId, string inventoryNumber, CancellationToken ct);

    /// <summary>Valorile pe regim la o data (din jurnal, randurile cu efect pana in luna datei), folosite de M5, C3 si D406.</summary>
    Task<IReadOnlyList<AssetBookValueDto>> GetBookValuesAsync(int companyId, long assetId, DateOnly asOf, CancellationToken ct);
}

public sealed record AssetSummaryDto(long Id, int CompanyId, string? InventoryNumber, string Name, int AssetGroupId,
    int? ClassificationId, byte Status, DateOnly IntakeDate, DateOnly? CommissioningDate, int? LocationId,
    int? ResponsibleEmployeeId, int? CostCenterId, long? ParentAssetId);

public sealed record AssetBookValueDto(string BookCode, decimal GrossValue, decimal AccumulatedDepreciation,
    decimal Impairment, decimal RevaluationReserve, decimal NetValue, short RemainingMonths, bool IsSuspended);
