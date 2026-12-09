using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;

namespace Erp.Purchasing.Contracts;

/// <summary>
/// DiferentaFacturaFurnizorAcceptata v1 (02.04, A5 4.4): o diferență a facturii de furnizor acceptată după validare. Blocul contabil poartă cantitatea facturată în plus
/// trecută pe cheltuială („6xx = 408”, componenta Expense, după articol și centrul de cost) sau, fără Stocuri licențiate, diferența de preț acceptată pe marfă
/// („371 = 408”, componenta StockDirect); cu Stocurile, diferența de preț o contează documentul CA (CostStocAjustat). Consumator: C2.
/// </summary>
public sealed record DiferentaFacturaFurnizorAcceptata(long InvoiceId, long MatchId, string Number, int PartnerId) : IntegrationEvent, IAccountable
{
    public const string DocumentType = "Purchasing.SupplierInvoiceDifference";

    public AccountingPayload? Accounting { get; init; }
}

/// <summary>
/// O linie de imobilizare a unei facturi de furnizor validate (02.15 M2 3.3, pasul M2.4): NonStockAssetKind 1 mijloc fix (coada „Imobilizări de preluat”, grupul ASSET_IN),
/// 2 investiție în curs (CIP_IN). ValueRon = netul plus TVA-ul nedeductibil (valoarea pusă pe 231.PRL / 231.INV), din care NetAmountRon e netul; cantitatea în UM de bază.
/// </summary>
public sealed record AssetPurchaseLineDto(long InvoiceId, string Number, DateOnly DocumentDate, DateOnly AccountingDate, int PartnerId, string PartnerName, long LineId,
    short LineNumber, byte NonStockAssetKind, int ItemId, int ItemVariantId, string VariantCode, string VariantName, decimal QtyBase, decimal NetAmountRon,
    decimal ValueRon, int? CostCenterId, int? ProjectId, byte InvoiceStatus);

/// <summary>Liniile de imobilizare ale facturilor de furnizor, citite de Mijloace fixe (coada M2, generarea MFI-FF).</summary>
public interface IAssetPurchaseLineReader
{
    /// <summary>Liniile cu NonStockAssetKind &gt; 0 ale facturilor validate (fără stornări) ale firmei; lineIds dat = doar acele linii.</summary>
    Task<IReadOnlyList<AssetPurchaseLineDto>> ListAsync(int companyId, IReadOnlyCollection<long>? lineIds, CancellationToken ct);
}

/// <summary>„Nu e imobilizare” (M2 3.3): linia de imobilizare nepreluată trece pe cheltuială, cu motivul, în tranzacția apelantului (ImobilizareReincadrata).</summary>
public interface IAssetPurchaseLineRelease
{
    Task ReleaseAsync(long invoiceId, long lineId, string reason, CancellationToken ct);
}

/// <summary>
/// ImobilizareReincadrata v1 (M2.4): o linie de imobilizare a facturii, refuzată de Mijloace fixe, trece pe cheltuială. Blocul contabil: „6xx = 231.PRL” (componentele
/// Net, cheltuiala după articol, și AssetPending). Consumator: C2.
/// </summary>
public sealed record ImobilizareReincadrata(long InvoiceId, long LineId, string Number, int PartnerId, string Reason) : IntegrationEvent, IAccountable
{
    public const string DocumentType = "Purchasing.SupplierInvoiceAssetRelease";

    public AccountingPayload? Accounting { get; init; }
}
