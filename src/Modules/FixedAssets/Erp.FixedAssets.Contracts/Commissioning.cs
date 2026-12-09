using Erp.Core.Contracts;

namespace Erp.FixedAssets.Contracts;

/// <summary>Luna de inceput a amortizarii pe un regim, fixata de PIF (02.15 M2 3.7); goala dupa stornarea PIF-ului.</summary>
public sealed record AssetBookStart(string BookCode, DateOnly? DepreciationStart);

/// <summary>O fisa pusa in functiune, in evenimentele PIF-ului.</summary>
public sealed record CommissionedAssetLine(long AssetId, string InventoryNumber, IReadOnlyList<AssetBookStart> Books);

/// <summary>
/// Validarea unui PIF (02.15 M2 5.1): fisele, data PIF si luna de inceput pe fiecare regim. Fara nota contabila. IsAutomatic: PIF-ul generat la
/// validarea intrarii (bifa „Pune în funcțiune la intrare” sau setarea firmei). Consumatori: M3 (planul de amortizare), 02.13.
/// </summary>
public sealed record MijlocFixPusInFunctiune(long AssetCommissioningId, string Number, DateOnly CommissioningDate, bool IsAutomatic,
    IReadOnlyList<CommissionedAssetLine> Assets) : IntegrationEvent;

/// <summary>
/// Stornarea unui PIF inainte de prima amortizare (02.15 M2 3.7; precizare M2.3): fisele revin „în curs de punere în funcțiune”, fara luna de inceput.
/// PIF-urile stornate odata cu intrarea lor nu publica acest eveniment (MijlocFixAnulat le acopera).
/// </summary>
public sealed record PunereInFunctiuneStornata(long AssetCommissioningId, string Number, DateOnly ReversalDate, string Reason,
    IReadOnlyList<long> AssetIds) : IntegrationEvent;
