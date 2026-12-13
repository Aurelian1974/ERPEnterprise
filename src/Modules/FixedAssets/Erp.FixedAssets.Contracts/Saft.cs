namespace Erp.FixedAssets.Contracts;

/// <summary>
/// Un mijloc fix din sectiunea MasterFiles/Assets a D406 anuale (SAF-T Active; 02.15 M7 6; pasul M7.6), pe regimul contabil, in moneda firmei:
/// valoarea bruta la inceputul si la sfarsitul perioadei, intrarile (achizitii si modernizari), transferurile, iesirile (bruta scoasa), valoarea neta la
/// inceput si la sfarsit (bruta - amortizare - depreciere), amortizarea perioadei, reevaluarea neta, deprecierea perioadei si amortizarea cumulata.
/// ValuationClass = codul din catalogul de clasificare (grupa, in lipsa lui); DepreciationMethod = metoda in cuvinte („liniara”).
/// Supplier = furnizorul fisei (din receptie), pentru elementul optional AssetSupplier; null cand fisa nu are furnizor.
/// InvestmentSupport = restul de reluat pe 7584 (4753 donatii, 4754 plusuri) la sfarsitul perioadei (raspunsul 14 al contabilului).
/// </summary>
public sealed record SaftAssetDto(long AssetId, string InventoryNumber, string AccountCode, string Description, DateOnly AcquisitionDate, DateOnly StartUpDate,
    string ValuationClass, int LifeMonths, string DepreciationMethod, decimal GrossBegin, decimal GrossEnd, decimal Additions, decimal Transfers,
    decimal Disposals, decimal BookValueBegin, decimal DepreciationForPeriod, decimal Appreciation, decimal Impairment, decimal AccumulatedDepreciation,
    decimal BookValueEnd, SaftAssetSupplierDto? Supplier = null, decimal InvestmentSupport = 0m);

/// <summary>
/// Furnizorul unei fise in D406 active: Id = codul fiscal (codul partenerului, in lipsa lui), adresa partenerului si tara; IsEu (tara din UE, core.Country)
/// alege prefixul SupplierID scris de Finante (plan 5.4).
/// </summary>
public sealed record SaftAssetSupplierDto(string Name, string Id, string? Address, string? City, string CountryCode, bool IsEu = false);

/// <summary>
/// O tranzactie din SourceDocuments/AssetTransactions (pasul M7.6): miscarea unei fise pe un document, cu codul din nomenclatorul ANAF al miscarilor de
/// active (10 achizitie, 20 vanzare, 30 amortizare, 40 transfer intern, 50 casare, 60/70 reevaluare negativa/pozitiva, 80/90 plus/minus de inventar,
/// 100/110 ajustare/reversare, 120 cu titlu gratuit, 130 alte tranzactii), valoarea de achizitie (numai la intrari), variatia valorii contabile (scaderile
/// negative) si suma tranzactiei (castigul sau pierderea la vanzare, variatia neta la reevaluare). DocumentType/DocumentId leaga tranzactia de nota din
/// Finante.
/// </summary>
public sealed record SaftAssetTransactionDto(long Id, string InventoryNumber, string TypeCode, string Description, DateOnly TransactionDate,
    string DocumentType, long DocumentId, string? DocumentNumber, decimal AcquisitionCost, decimal BookValue, decimal Amount);

public sealed record SaftAssetsDto(IReadOnlyList<SaftAssetDto> Assets, IReadOnlyList<SaftAssetTransactionDto> Transactions);

/// <summary>Pentru C4: sectiunea de active a D406 anuale, pe perioada exercitiului financiar (lunile din from si to).</summary>
public interface ISaftAssetsQuery
{
    Task<SaftAssetsDto> GetAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct);
}
