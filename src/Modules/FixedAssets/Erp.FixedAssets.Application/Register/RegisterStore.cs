namespace Erp.FixedAssets.Application.Register;

/// <summary>Un numar de inventar alocat unei fise.</summary>
public sealed record AllocatedInventoryNumber(long AssetId, string InventoryNumber);

/// <summary>
/// Numerele de inventar (02.15 M1 3.8), folosite de documentele de intrare in tranzactia lor: alocarea la validare (fa.usp_Asset_AssignInventoryNumbers)
/// si pastrarea unui numar existent la preluarea initiala (fa.usp_InventoryNumber_Reserve). Erorile SQL: 65104 numar existent, 65112 fara serie,
/// 65113 componenta fara numarul parintelui, 65114 apel in afara tranzactiei, 65015 fisa altei firme.
/// </summary>
public interface IInventoryNumberStore
{
    Task<IReadOnlyList<AllocatedInventoryNumber>> AssignAsync(int companyId, int userId, IReadOnlyCollection<long> assetIds, CancellationToken ct);

    Task ReserveAsync(int companyId, int userId, string inventoryNumber, long? excludeAssetId, CancellationToken ct);
}
