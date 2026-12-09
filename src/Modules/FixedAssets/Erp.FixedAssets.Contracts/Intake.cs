using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;

namespace Erp.FixedAssets.Contracts;

/// <summary>Valoarea unei fise pe un regim, in evenimentele intrarii: valoarea bruta de intrare si amortizarea preluata (cu semn opus la stornare).</summary>
public sealed record AssetBookAmount(string BookCode, decimal GrossValue, decimal PriorDepreciation);

/// <summary>O fisa a intrarii, in evenimentele ei (02.15 M2 5.1).</summary>
public sealed record AssetIntakeEventLine(long AssetId, string InventoryNumber, int AssetGroupId, int? ClassificationId, long? ParentAssetId,
    int? CostCenterId, IReadOnlyList<AssetBookAmount> Books);

/// <summary>
/// Validarea unei intrari de mijloace fixe (02.15 M2 5.1): fisele cu numerele si valorile pe regim, modul de obtinere si sursa. Accounting: componenta
/// AssetCost pe fiecare fisa (regimul BOOK), cu grupa si modul de obtinere ca OperationTypeCode, din care C2 alege contrapartida; lipseste la preluarea
/// initiala (soldurile vin din balanta de deschidere). Consumatori: C2 (nota), C4 (D406), 02.13.
/// </summary>
public sealed record MijlocFixIntrat(long AssetIntakeId, string Number, DateOnly DocumentDate, DateOnly AccountingDate, string TransactionCode,
    string AcquisitionModeCode, int? PartnerId, string? SourceDocumentRef, bool Commissioned, IReadOnlyList<AssetIntakeEventLine> Assets)
    : IntegrationEvent, IAccountable
{
    public AccountingPayload? Accounting { get; init; }
}

/// <summary>
/// Stornarea unei intrari (02.15 M2 5.1): fisele raman in registru cu numarul lor, in starea Anulata; valorile vin cu semn opus. Accounting cu
/// IsReversal. Consumatori: C2, A5 (linia redevine „de preluat”, M2.4).
/// </summary>
public sealed record MijlocFixAnulat(long AssetIntakeId, string Number, DateOnly ReversalDate, string AcquisitionModeCode, string? Reason,
    IReadOnlyList<AssetIntakeEventLine> Assets) : IntegrationEvent, IAccountable
{
    public AccountingPayload? Accounting { get; init; }
}
