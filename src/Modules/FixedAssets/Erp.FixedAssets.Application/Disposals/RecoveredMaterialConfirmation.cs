using Erp.Inventory.Contracts;

namespace Erp.FixedAssets.Application.Disposals;

/// <summary>
/// Intrarea materialelor recuperate ramasa in asteptare (decizia D2, 02.15 M5.2): cand gestionarul valideaza in Stocuri ciorna RC a unei casari (IMF-CAS)
/// sau a unei scoateri din folosinta a obiectelor de inventar, documentul Mijloacelor fixe primeste numarul NIR-REC, in aceeasi tranzactie.
/// </summary>
public sealed class RecoveredMaterialConfirmation(IAssetDisposalStore disposals) : IRecoveredMaterialConfirmationPort
{
    public Task ConfirmedAsync(int companyId, int stockDocumentId, string number, CancellationToken ct) =>
        disposals.ConfirmRecoveryAsync(companyId, stockDocumentId, number, ct);
}
