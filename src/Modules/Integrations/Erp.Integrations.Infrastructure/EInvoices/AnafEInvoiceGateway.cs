using System.Text;
using Erp.Core.Contracts;
using Erp.Integrations.Application;
using Erp.Integrations.Application.EInvoices;
using Erp.Integrations.Domain;
using Erp.Sales.Contracts;

namespace Erp.Integrations.Infrastructure.EInvoices;

/// <summary>
/// Portul e-Factura al Vanzarilor prin Integrari (02.14, 4.3 pasul 1, 6; decizia 3): pornit pe firma cu licenta Integrari, serviciul e-Factura pornit si
/// conexiunea activa sau „Expira curand”. SubmitAsync scrie cererea „In coada” si XML-ul (atasament al cererii) in tranzactia apelantului, fara HTTP, si
/// intoarce RequestId; incarcarea si raspunsul vin din joburi, prin evenimente.
/// </summary>
public sealed class AnafEInvoiceGateway(IAnafRequestStore requests, IAnafCompanyServiceReader companies, IAttachmentStore attachments, ILicenseInfo license,
    ICurrentContext context) : IEInvoiceGateway
{
    public const string RequestEntityType = "Intg.AnafRequest";

    public const string SourceDocumentType = "Sales.Invoice";

    public async Task<bool> IsEnabledAsync(int companyId, CancellationToken ct) =>
        license.IsModuleActive(IntegrationsModule.Code)
        && await companies.GetAsync(companyId, ct).ConfigureAwait(false) is { EInvoiceSendEnabled: true, CanSend: true };

    public async Task<EInvoiceUploadResult> SubmitAsync(EInvoiceDocumentDto document, string xml, short attempt, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(xml);
        var service = await companies.GetAsync(document.CompanyId, ct).ConfigureAwait(false)
            ?? throw new ErpException(ErpErrorKind.Conflict, IntegrationsErrors.ConnectionNotFound, "Firma nu are conexiune ANAF pentru e-Factura.");
        var buyer = document.Buyer;
        var requestId = Guid.NewGuid();
        var id = await requests.EnqueueAsync(new AnafRequestNew(requestId, document.CompanyId, AnafEInvoiceRules.Kind(document.InvoiceTypeCode),
            document.SourceModule, SourceDocumentType, document.InvoiceId, attempt,
            AnafEInvoiceRules.Endpoint(document.InvoiceTypeCode, service.Cif, buyer.CountryCode, buyer.VatId, buyer.LegalId),
            AnafEInvoiceRules.BuyerCif(buyer.CountryCode, buyer.VatId, buyer.LegalId)), context.UserId, ct).ConfigureAwait(false);
        using var content = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var payload = await attachments.SaveAsync(RequestEntityType, id, $"{requestId}.xml", "application/xml", content, ct).ConfigureAwait(false);
        await requests.SetPayloadAsync(id, payload, ct).ConfigureAwait(false);
        return new EInvoiceUploadResult(null, requestId);
    }
}
