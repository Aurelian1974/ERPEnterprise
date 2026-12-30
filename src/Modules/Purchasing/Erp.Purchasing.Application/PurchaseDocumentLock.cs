namespace Erp.Purchasing.Application;

/// <summary>
/// Blocarea documentelor atinse de salvarea, de validarea sau de stornarea unui document ori de decizia pe o diferență a facturii (purch.usp_PurchaseDocument_Lock;
/// A5 4.11, R210, R217): documentul însuși, facturile, retururile și NIR-urile din care vin liniile lui, până la sfârșitul tranzacției. Se ia la începutul comenzii,
/// înaintea primei citiri, a setărilor, a seriei și a numărului de document al furnizorului, în aceeași ordine peste tot: limitele pe cantitate (facturat, returnat,
/// creditat) se judecă pe date care nu se mai schimbă, iar două comenzi pornite simultan se așteaptă una pe alta. Documentul nou, generat din surse, le ia la fel cu
/// <see cref="Erp.Core.Contracts.IDocumentLinkService.LockSourcesAsync"/>.
/// </summary>
public interface IPurchaseDocumentLock
{
    /// <summary>
    /// <paramref name="documentType"/>: PurchaseDocumentTypes.SupplierInvoice (factura, avansul sau nota de credit), SupplierReturn sau GoodsReceipt. Documentul lipsă
    /// nu blochează nimic; îl refuză comanda, la citire. <paramref name="withOrders"/>: și comenzile sursă, la salvarea ciornei, care le consumă din nou.
    /// Așteptarea depășită: 50006.
    /// </summary>
    Task LockAsync(int companyId, string documentType, long documentId, CancellationToken ct, bool withOrders = false);
}
