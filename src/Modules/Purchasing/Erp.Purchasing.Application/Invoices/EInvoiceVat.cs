using System.Globalization;
using Erp.Core.Contracts;

namespace Erp.Purchasing.Application.Invoices;

/// <summary>O cotă din nomenclatorul Nucleului (<c>core.VatRate</c>), cu perioada ei.</summary>
public sealed record EInvoiceVatRate(int Id, decimal Percent, string Category, DateOnly ValidFrom, DateOnly? ValidTo)
{
    public bool IsValidOn(DateOnly date) => ValidFrom <= date && (ValidTo is null || ValidTo >= date);
}

/// <summary>TVA-ul unei linii de factură: cota, procentul ei și tipul de operațiune fiscală.</summary>
public sealed record InvoiceLineVat(int VatRateId, decimal Percent, string OperationType);

/// <summary>
/// TVA-ul scris de furnizor pe o linie de e-Factura (A5 4.7, R303): categoria UBL și procentul, cu data facturii și cotele nomenclatorului. Cota facturii noastre e cea din
/// XML, și pe linia legată de NIR sau de comandă.
/// </summary>
public sealed record EInvoiceLineVat(short LineNo, string Category, decimal Percent, DateOnly IssueDate, IReadOnlyList<EInvoiceVatRate> Rates)
{
    /// <summary>
    /// Cota cu categoria și procentul din XML: întâi cea valabilă la data facturii (dintre mai multe, cea a sursei sau a articolului), altfel cea veche cu același procent, nu una viitoare.
    /// La taxarea inversă și la importul din afara UE XML-ul are 0%, deci linia ia cota sursei sau a articolului, din care se calculează 4426 = 4427.
    /// </summary>
    /// <param name="ownRateId">Cota liniei de NIR sau de comandă; la linia fără sursă, cota articolului.</param>
    /// <param name="ownPercent">Procentul acelei cote.</param>
    public InvoiceLineVat For(InvoicePartnerData partner, int ownRateId, decimal ownPercent, bool isService)
    {
        var type = SupplierInvoiceBuilder.ProposeVatType(partner, Percent, isService, string.Equals(Category, "AE", StringComparison.Ordinal));
        if (IntraEuVatRules.ReverseChargeTypes.Contains(type) || type == IntraEuVatRules.Import)
        {
            return new InvoiceLineVat(ownRateId, ownPercent, type);
        }

        var rate = Rates.Where(r => string.Equals(r.Category, Category, StringComparison.Ordinal) && r.Percent == Percent)
            .OrderByDescending(r => r.IsValidOn(IssueDate)).ThenByDescending(r => r.ValidFrom <= IssueDate).ThenByDescending(r => r.Id == ownRateId)
            .ThenByDescending(r => r.ValidFrom).FirstOrDefault()
            ?? throw new ErpException(ErpErrorKind.Validation, InboxErrorCodes.VatRateUnknown, string.Create(CultureInfo.GetCultureInfo("ro-RO"),
                $"Linia {LineNo} are în e-Factura cota de TVA {Percent:0.##}% (categoria {Category}), care nu există în nomenclatorul de cote; adăugați-o acolo, apoi înregistrați factura."));
        return new InvoiceLineVat(rate.Id, rate.Percent, type);
    }
}
