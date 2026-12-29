using Erp.Finance.Application.Accounting;
using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Contracts.Settlement;

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// TVA-ul pe tip de operatiune si cota al facturii de furnizor din teste (R209), pe care Achizitiile il trimit pe eveniment: fara el factura nu se conteaza.
/// Facturile testelor au un singur rand: cota de 21%, iar fara TVA, achizitie scutita.
/// </summary>
internal static class SupplierInvoiceVat
{
    public static SupplierInvoiceVatLine Line(decimal baseRon, decimal vatRon, decimal? deductible = null) => vatRon == 0m
        ? new SupplierInvoiceVatLine("A-S0", "E0", 0m, baseRon, 0m, 0m)
        : new SupplierInvoiceVatLine("A-S21", "S21", 21m, baseRon, vatRon, deductible ?? vatRon);

    /// <summary>Randul din totalurile evenimentului (TVA dedus integral).</summary>
    public static FacturaFurnizorValidata WithVat(this FacturaFurnizorValidata invoice) =>
        invoice with { VatLines = [Line(invoice.TotalAmountRon - invoice.VatAmountRon, invoice.VatAmountRon)] };

    /// <summary>
    /// Randul din componentele notei: TVA-ul dedus e cel din componente, iar <paramref name="vatRon"/> tot TVA-ul facturii (lipsa: egal cu cel dedus).
    /// Celelalte documente (factura emisa, livrarea) raman neschimbate.
    /// </summary>
    public static PostingRequest WithVat(this PostingRequest request, decimal? vatRon = null)
    {
        if (request.EventType != nameof(FacturaFurnizorValidata))
        {
            return request;
        }

        decimal Sum(params string[] names) => request.Payload.Components.Where(c => names.Contains(c.Component)).Sum(c => c.AmountRon);
        var deducted = Sum("Vat", "VatReceived");
        var vat = vatRon ?? deducted;
        return request with { Payload = request.Payload with { InvoiceVatLines = [Line(Sum("Total") - vat, vat, deducted)] } };
    }
}
