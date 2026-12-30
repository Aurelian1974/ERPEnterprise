using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Domain.Declarations;

namespace Erp.Finance.Application.Accounting;

/// <summary>
/// Randurile de TVA ale unei facturi (sau ale unei declaratii vamale), aceleasi in registrul de TVA (C4 3.1) si pe partida cu TVA la incasare (F3 3.7, R207):
/// partea exigibila se scrie pe randul cu aceeasi cheie, deci cele doua se fac dintr-un singur loc.
/// </summary>
internal static class InvoiceVatRows
{
    public static IReadOnlyList<VatRow> Build(byte direction, PostingRequest request, ResolutionData data)
    {
        var p = request.Payload;
        if (p.InvoiceVatLines is { } lines)
        {
            // Factura de furnizor (R209) si declaratia vamala (R211): randurile pe tip de operatiune si cota trimise de Achizitii, verificate inainte de nota.
            return VatRegister.FromSupplierInvoice(lines, p.Flags, p.AccountingDate, data.VatRates);
        }

        var kind = p.PartnerId is { } partner && data.PartnerKinds.TryGetValue(partner, out var k) ? k : (byte?)null;
        var rows = Rows(p.Components);
        return p.CreditedInvoices is { } parts ? VatRegister.WithCreditedBases(rows, [.. parts.Select(c => (c.InvoiceId, Rows(c.Components ?? [])))]) : rows;

        IReadOnlyList<VatRow> Rows(IReadOnlyList<AccountingComponent> components) =>
            VatRegister.Build(direction, p.Flags, kind, components, p.AccountingDate, data.VatRates);
    }
}
