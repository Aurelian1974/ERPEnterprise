namespace Erp.FixedAssets.Contracts;

/// <summary>
/// Vanzarea mijloacelor fixe din factura FV-MF (02.15 M5 3.2, 6; pasul M5.3), apelata de Vanzari in tranzactia sesiunii comune (fara IDbTransaction).
/// Rezervarea tine fisa pe factura ciorna (65603 pe alta factura sau la casare); la validarea facturii DisposeAsync creeaza si valideaza ieșirea IMF-VZ,
/// cu legatura DISPOSE spre linia facturii; ReverseAsync o storneaza odata cu factura (nota de credit integrala). Fara licenta Mijloacelor fixe portul
/// refuza liniile cu fisa (FA_MODULE_INACTIVE), iar cautarea intoarce lista goala.
/// </summary>
public interface IAssetDisposalPort
{
    /// <summary>Fisele care se pot vinde (starile 1-4, neincluse in alta iesire si nerezervate de alta factura), dupa prefixul numarului sau al denumirii.</summary>
    Task<IReadOnlyList<SaleableAssetDto>> SearchAsync(int companyId, string? search, long? salesInvoiceId, CancellationToken ct);

    /// <summary>Fisele firmei cerute de liniile facturii (numarul, denumirea, centrul de cost la data); cele lipsa nu apar.</summary>
    Task<IReadOnlyList<SaleableAssetDto>> GetAsync(int companyId, IReadOnlyList<long> assetIds, DateOnly date, CancellationToken ct);

    /// <summary>Valorile estimate la data facturii (panoul fisei din factura).</summary>
    Task<AssetDisposalPreviewDto> PreviewAsync(int companyId, long assetId, DateOnly invoiceDate, decimal salePrice, CancellationToken ct);

    /// <summary>Inlocuieste rezervarile facturii ciorna (lista goala le elibereaza); 65601 fisa nu poate iesi, 65603 fisa e pe alta factura, 65604 pe alta iesire.</summary>
    Task<IReadOnlyList<SaleableAssetDto>> ReserveAsync(int companyId, long salesInvoiceId, IReadOnlyList<long> assetIds, CancellationToken ct);

    /// <summary>Iesirea IMF-VZ a facturii validate; intoarce Id-ul iesirii. Arunca eroarea M5 (65601, 65602, 65603...) daca o fisa nu poate iesi.</summary>
    Task<long> DisposeAsync(AssetSaleDisposalRequest request, CancellationToken ct);

    /// <summary>Stornarea iesirii facturii (nota de credit integrala, V6); nimic daca factura nu are iesire.</summary>
    Task ReverseAsync(int companyId, long salesInvoiceId, DateOnly reversalDate, CancellationToken ct);
}

/// <summary>O fisa vandabila: numarul, denumirea, centrul de cost (pentru venitul 7583) si starea.</summary>
public sealed record SaleableAssetDto(long AssetId, string InventoryNumber, string Name, int? CostCenterId, byte Status);

/// <summary>Valorile estimate pe regimul contabil (BOOK) si valoarea fiscala ramasa (TAX) la data facturii; rezultatul = pretul − valoarea neta.</summary>
public sealed record AssetDisposalPreviewDto(long AssetId, string InventoryNumber, decimal GrossBook, decimal AccumulatedBook,
    decimal ExitMonthDepreciation, decimal NetBook, decimal NetTax, decimal RevaluationReserve, decimal EstimatedGainLoss);

public sealed record AssetSaleDisposalRequest(int CompanyId, long SalesInvoiceId, string InvoiceNumber, DateOnly InvoiceDate, int PartnerId,
    IReadOnlyList<AssetSaleLine> Lines);

/// <summary>O linie vanduta: fisa si valoarea fara TVA in lei.</summary>
public sealed record AssetSaleLine(long SalesInvoiceLineId, long AssetId, decimal NetSaleAmount);

