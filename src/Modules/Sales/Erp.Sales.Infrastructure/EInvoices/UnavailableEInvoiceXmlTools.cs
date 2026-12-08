using Erp.Core.Contracts;
using Erp.Integrations.Contracts;

namespace Erp.Sales.Infrastructure.EInvoices;

/// <summary>Validarea ANAF fara modulul Integrari (02.14, 4.5): indisponibila (503); XML-ul se valideaza din SPV sau cu validatorul ANAF.</summary>
public sealed class UnavailableEInvoiceXmlTools : IEInvoiceXmlTools
{
    public Task<EInvoiceValidation> ValidateAsync(EInvoiceStandard standard, string xml, CancellationToken ct) => throw Unavailable();

    public Task<byte[]> ToPdfAsync(EInvoiceStandard standard, string xml, bool validate, CancellationToken ct) => throw Unavailable();

    private static ErpException Unavailable() =>
        new(ErpErrorKind.Unavailable, "SALES_EINVOICE_VALIDATOR_UNAVAILABLE", "Validarea ANAF cere modulul Integrări ANAF.");
}
