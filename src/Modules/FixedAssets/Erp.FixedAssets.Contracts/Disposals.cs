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

    /// <summary>Stornarea iesirii facturii (nota de credit integrala, V6); nimic daca factura nu are iesire. Cu luna iesirii inchisa fisa revine in luna
    /// stornarii cu valorile de la iesire (M5 4.5) si intoarce avertismentul de aratat utilizatorului; altfel null.</summary>
    Task<string?> ReverseAsync(int companyId, long salesInvoiceId, DateOnly reversalDate, CancellationToken ct);

    /// <summary>
    /// Nota de credit pentru diferenta de pret pe liniile unei facturi FV-MF validate (decizia D4, 13.12.2026): ajusteaza venitul iesirii IMF-VZ, deci
    /// rezultatul cedarii, fara a atinge fisa (ramane iesita). 65660 daca factura nu are o vanzare validata, e un transfer in grup sau venitul ar deveni negativ.
    /// </summary>
    Task AdjustSaleIncomeAsync(AssetSaleIncomeAdjustment request, CancellationToken ct);
}

/// <summary>Ajustarea venitului vanzarii din nota de credit: factura creditata, nota, data ei si suma in lei pe fiecare linie (negativa la o reducere).</summary>
public sealed record AssetSaleIncomeAdjustment(int CompanyId, long SalesInvoiceId, long CreditNoteId, DateOnly Date,
    IReadOnlyList<AssetSaleIncomeAdjustmentLine> Lines);

public sealed record AssetSaleIncomeAdjustmentLine(long CreditNoteLineId, long AssetId, decimal AmountRon);

/// <summary>O fisa vandabila: numarul, denumirea, centrul de cost (pentru venitul 7583) si starea.</summary>
public sealed record SaleableAssetDto(long AssetId, string InventoryNumber, string Name, int? CostCenterId, byte Status);

/// <summary>Valorile estimate pe regimul contabil (BOOK) si valoarea fiscala ramasa (TAX) la data facturii; rezultatul = pretul − valoarea neta.
/// PropertyVatRegime: regimul TVA propus pentru un imobil clasificat pe fisa (<see cref="PropertyVatRegimes"/>), null pentru celelalte bunuri.</summary>
public sealed record AssetDisposalPreviewDto(long AssetId, string InventoryNumber, decimal GrossBook, decimal AccumulatedBook,
    decimal ExitMonthDepreciation, decimal NetBook, decimal NetTax, decimal RevaluationReserve, decimal EstimatedGainLoss,
    byte? PropertyVatClass = null, bool PropertyVatOption = false, string? PropertyVatRegime = null);

/// <summary>Regimul TVA propus la vanzarea unui imobil (raspunsul 13 al expertului contabil; Codul fiscal art. 292 alin. (2) lit. f) si art. 331
/// alin. (2) lit. g)). Factura FV-MF (Vanzarile) alege cota; intre persoane inregistrate in scopuri de TVA livrarea taxabila e cu taxare inversa.</summary>
public static class PropertyVatRegimes
{
    /// <summary>Constructie noua sau teren construibil: taxabila prin efectul legii.</summary>
    public const string TaxableByLaw = "TAXABLE_BY_LAW";

    /// <summary>Constructie veche sau teren neconstruibil fara optiune: scutita (art. 292 alin. (2) lit. f)).</summary>
    public const string Exempt = "EXEMPT_292";

    /// <summary>Constructie veche sau teren neconstruibil cu optiunea de taxare exercitata.</summary>
    public const string TaxableByOption = "TAXABLE_BY_OPTION";

    /// <summary>Regimul din felul imobilului (1 constructie noua, 2 teren construibil, 3 constructie veche, 4 teren neconstruibil) si optiune.</summary>
    public static string? Of(byte? propertyVatClass, bool option) => propertyVatClass switch
    {
        1 or 2 => TaxableByLaw,
        3 or 4 => option ? TaxableByOption : Exempt,
        _ => null,
    };
}

public sealed record AssetSaleDisposalRequest(int CompanyId, long SalesInvoiceId, string InvoiceNumber, DateOnly InvoiceDate, int PartnerId,
    IReadOnlyList<AssetSaleLine> Lines);

/// <summary>O linie vanduta: fisa si valoarea fara TVA in lei.</summary>
public sealed record AssetSaleLine(long SalesInvoiceLineId, long AssetId, decimal NetSaleAmount);

