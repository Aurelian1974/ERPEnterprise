using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;

namespace Erp.Purchasing.Contracts;

/// <summary>
/// DiferentaFacturaFurnizorAcceptata v1 (02.04, A5 4.4): o diferență a facturii de furnizor acceptată după validare. Blocul contabil poartă cantitatea facturată în plus
/// trecută pe cheltuială („6xx = 408”, componenta Expense, după articol și centrul de cost) sau, fără Stocuri licențiate, diferența de preț acceptată pe marfă
/// („371 = 408”, componenta StockDirect); cu Stocurile, diferența de preț o contează documentul CA (CostStocAjustat). Același eveniment, cu suma cu minus, întoarce
/// corecția când factura e stornată sau creditată „se refacturează”, iar stornarea notei o pune la loc (R217). Consumator: C2.
/// </summary>
public sealed record DiferentaFacturaFurnizorAcceptata(long InvoiceId, long MatchId, string Number, int PartnerId) : IntegrationEvent, IAccountable
{
    public const string DocumentType = "Purchasing.SupplierInvoiceDifference";

    public AccountingPayload? Accounting { get; init; }
}

/// <summary>
/// Factura de furnizor aleasă pe linia unui decont de cheltuieli (02.02, F1 3.7): fin.ExpenseReportLine.SupplierInvoiceId nu are cheie străină (altă schemă, P1), deci
/// Finanțele o verifică aici. Fără modul (nicio implementare) decontul nu poate avea factură.
/// </summary>
public interface ISupplierInvoiceDirectory
{
    /// <summary>Factura există în firma dată.</summary>
    Task<bool> ExistsAsync(int companyId, long supplierInvoiceId, CancellationToken ct);
}

/// <summary>
/// O linie de imobilizare a unei facturi de furnizor validate (02.15 M2 3.3, pasul M2.4): NonStockAssetKind 1 mijloc fix (coada „Imobilizări de preluat”, grupul ASSET_IN),
/// 2 investiție în curs (CIP_IN). ValueRon = netul plus TVA-ul nedeductibil (valoarea pusă pe 231.PRL / 231.INV), din care NetAmountRon e netul; cantitatea în UM de bază.
/// Pe linia de NIR (M2.4b, DocumentType = Purchasing.GoodsReceipt): InvoiceId e NIR-ul, DocumentDate data recepției, ValueRon netul NIR-ului plus diferențele de preț ale
/// facturilor luate din ea (soldul liniei pe 231.PRL). Linia creditată de furnizor (R214): cantitatea și valorile rămase după notele de credit
/// validate. SupplierDocNo = numărul documentului furnizorului (doar la factură), pentru legarea facturii de grup de MFI-GRP (M5.8).
/// </summary>
public sealed record AssetPurchaseLineDto(long InvoiceId, string Number, DateOnly DocumentDate, DateOnly AccountingDate, int PartnerId, string PartnerName, long LineId,
    short LineNumber, byte NonStockAssetKind, int ItemId, int ItemVariantId, string VariantCode, string VariantName, decimal QtyBase, decimal NetAmountRon,
    decimal ValueRon, int? CostCenterId, int? ProjectId, byte InvoiceStatus, string DocumentType = PurchaseDocumentTypes.SupplierInvoice,
    string? SupplierDocNo = null);

/// <summary>Liniile de imobilizare ale facturilor de furnizor, citite de Mijloace fixe (coada M2, generarea MFI-FF).</summary>
public interface IAssetPurchaseLineReader
{
    /// <summary>
    /// Liniile cu NonStockAssetKind &gt; 0 ale facturilor validate (fără stornări, fără liniile luate din NIR, a căror fișă intră din NIR, și fără cele creditate integral)
    /// ale firmei; lineIds dat = doar acele linii. Cine folosește valoarea la o preluare blochează întâi factura (IDocumentLinkService.LockSourcesAsync), ca o notă de credit
    /// validată în același timp să nu o schimbe.
    /// </summary>
    Task<IReadOnlyList<AssetPurchaseLineDto>> ListAsync(int companyId, IReadOnlyCollection<long>? lineIds, CancellationToken ct);

    /// <summary>Liniile de mijloc fix ale NIR-urilor validate, nestornate (M2.4b, MFI-NIR); lineIds dat = doar acele linii.</summary>
    Task<IReadOnlyList<AssetPurchaseLineDto>> ListReceiptLinesAsync(int companyId, IReadOnlyCollection<long>? lineIds, CancellationToken ct);
}

/// <summary>
/// Propunerea felului de imobilizare al unei linii de achiziție nestocabile (02.15 M2.4b, M1 6): implementată de Mijloace fixe din profilul de imobilizare al
/// articolului și pragul în vigoare. Întoarce 0 (linie obișnuită), 1 (mijloc fix) sau 2 (investiție în curs, numai cu proiect). Lipsa modulului = nicio propunere.
/// </summary>
public interface IAssetLineKindProposer
{
    Task<byte> ProposeAsync(int companyId, DateOnly date, int itemId, decimal unitValueRon, int? projectId, CancellationToken ct);
}

/// <summary>
/// Bunul unei facturi din grup care intră în registru prin transferul în grup (02.15 M5.8, MFI-GRP), nu din linia facturii: implementat de Mijloace fixe. Cât intrarea e în
/// ciornă sau validată, linia nu mai are valoare de preluat pe 231, deci nu se creditează și nu trece pe cheltuială (R214). Lipsa modulului = nicio intrare.
/// </summary>
public interface IGroupAssetIntakeReader
{
    /// <summary>Din liniile de imobilizare date, cele acoperite de o intrare MFI-GRP, cu numărul ei („(ciornă)” până la validare).</summary>
    Task<IReadOnlyDictionary<long, string>> ListAsync(int companyId, IReadOnlyCollection<long> invoiceLineIds, CancellationToken ct);
}

/// <summary>O diferență de preț NIR → factură pe o linie de mijloc fix recepționată înaintea facturii (M2.4b), în lei, cu semn.</summary>
public sealed record AssetPriceDifferenceLine(long InvoiceLineId, long ReceiptId, long ReceiptLineId, decimal DifferenceRon);

/// <summary>
/// DiferentaPretFactura v1 (02.15 M2 3.4, pasul M2.4b): factura validată (sau stornarea ei internă, cu semn opus) a unei linii de mijloc fix luate din NIR are alt
/// preț decât NIR-ul. Factura pune diferența pe 231.PRL; Mijloace fixe o duce pe fișele intrate din linia NIR-ului (MFI-ADJ) sau pe ciorna lor, iar linia încă nepreluată
/// o are în valoarea din coadă. Fără bloc contabil propriu. Consumator: 02.15.
/// </summary>
public sealed record DiferentaPretFactura(long InvoiceId, string Number, DateOnly AccountingDate, int PartnerId, IReadOnlyList<AssetPriceDifferenceLine> Lines)
    : IntegrationEvent;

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
