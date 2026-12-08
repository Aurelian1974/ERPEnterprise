using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Purchasing.Application.Orders;

namespace Erp.Purchasing.Application.Quotations;

/// <summary>
/// Datele PDF-ului cererii de oferta pentru un furnizor (02.04 A2 3.4 „Trimiterea”): liniile cu codurile si denumirile lui din catalog, firma, termenul de raspuns,
/// livrarea (gestiunea si data), Incoterm-ul si mesajul catre furnizori. Limba furnizorului: ro sau en.
/// </summary>
public sealed record RfqPdfData(RfqResponseSheet Sheet, CompanySnapshotDto Company, DateOnly DocDate, string? BuyerName, string? DeliveryPlace, DateOnly? DeliveryDate,
    string? Incoterm, string? Message);

public interface IRfqPrinter
{
    byte[] Print(RfqPdfData data);
}

/// <summary>Un document al furnizorului invitat: numele fisierului si continutul.</summary>
public sealed record RfqSupplierFile(string FileName, byte[] Content);

/// <summary>
/// Documentele trimise unui furnizor invitat: Excelul de raspuns semnat si PDF-ul cererii, construite din aceleasi linii (codurile lui din catalog). Folosit la
/// trimitere si la descarcare, ca furnizorul sa primeasca exact ce vede achizitorul.
/// </summary>
public sealed class RfqSupplierDocuments(IRfqStore store, IRfqResponseFile files, IRfqPrinter printer, IPayloadSigner signer, ICompanyDirectory companies,
    IWarehouseLookup warehouses, ICurrentContext context, TimeProvider time)
{
    public async Task<(RfqSupplierFile Excel, RfqSupplierFile Pdf)> BuildAsync(RfqDetail rfq, (int PartnerId, string PartnerName, string Language) supplier, string number,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(rfq);
        var companyId = context.CompanyId;
        var h = rfq.Header;
        var company = await companies.GetAtAsync(companyId, OrderDays.Today(time), ct).ConfigureAwait(false);
        var lines = await store.GetResponseLinesAsync(companyId, h.Id, supplier.PartnerId, ct).ConfigureAwait(false);
        var token = signer.Protect(RfqRules.ResponsePurpose, RfqRules.Payload(companyId, h.Id, supplier.PartnerId));
        var sheet = new RfqResponseSheet(number, company.Name, supplier.PartnerName, h.ResponseDueAt, h.CurrencyCode, supplier.Language, token, lines);
        var place = h.DeliveryWarehouseId is int warehouseId ? (await warehouses.GetAsync(warehouseId, ct).ConfigureAwait(false))?.Name : null;
        var pdf = printer.Print(new RfqPdfData(sheet, company, h.DocDate, h.BuyerName, place, h.DeliveryDate, h.Incoterm, h.MessageToSuppliers));
        var baseName = FileBaseName(number, supplier.PartnerName);
        return (new RfqSupplierFile(baseName + ".xlsx", files.Write(sheet)), new RfqSupplierFile(baseName + ".pdf", pdf));
    }

    internal static string FileBaseName(string number, string partner)
    {
        var safe = new string([.. partner.Where(c => char.IsLetterOrDigit(c) || c == ' ')]).Trim();
        return $"{number.Replace('/', '-')} {(safe.Length > 40 ? safe[..40] : safe)}";
    }
}
