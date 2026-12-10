using Erp.Core.Contracts;

namespace Erp.FixedAssets.Contracts;

/// <summary>
/// Locul unei fise la o data (02.15 M4 6): folosit de M3 (centrul de cost), M6 (bunuri pe persoana), 02.11 HR (fisa de lichidare).
/// Fara licenta Mijloacelor fixe intoarce null, respectiv lista goala.
/// </summary>
public interface IAssetPlacementQuery
{
    Task<AssetPlacementDto?> GetAtAsync(long assetId, DateOnly date, CancellationToken ct);

    Task<IReadOnlyList<AssetPlacementDto>> GetByEmployeeAsync(int employeeId, DateOnly date, CancellationToken ct);
}

public sealed record AssetPlacementDto(long AssetId, string InventoryNumber, string Name, int? LocationId, int? ResponsibleEmployeeId, int? CostCenterId,
    int? DepartmentId, DateOnly ValidFrom);

/// <summary>Un loc: locatia, responsabilul, centrul de cost, departamentul.</summary>
public sealed record AssetPlace(int? LocationId, int? ResponsibleEmployeeId, int? CostCenterId, int? DepartmentId);

/// <summary>O fisa mutata: locul vechi si cel nou.</summary>
public sealed record AssetMove(long AssetId, string InventoryNumber, AssetPlace From, AssetPlace To);

/// <summary>
/// Validarea (sau stornarea, IsReversal) unui bon de miscare (02.15 M4 5): fisele, locul vechi si nou, data. Fara nota contabila (analiticele pe
/// gestiuni nu sunt inca implementate). Consumatori: M3 (centrul de cost, citit din fa.AssetPlacement), M7, 02.11 HR.
/// </summary>
public sealed record MijlocFixMutat(long AssetTransferId, string Number, DateOnly TransferDate, bool IsReversal, IReadOnlyList<AssetMove> Assets)
    : IntegrationEvent;
