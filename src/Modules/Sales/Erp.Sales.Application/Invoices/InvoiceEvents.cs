using System.Globalization;
using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Contracts.Settlement;
using Erp.Sales.Contracts;

namespace Erp.Sales.Application.Invoices;

/// <summary>
/// FacturaEmisa cu blocul de contare (V5 3.9, 5.1; modelul FacturaEmisa din C2). „Total” = 4111 (totalul in lei). Pe liniile din avize (nu din avizul intern al
/// facturii cu livrare), „DeliveredNet” inchide 418 cu valoarea fara TVA cu care avizul a intrat pe 418, iar „DeliveredVat” muta TVA-ul avizului: 4428 = 418.
/// „Net” = venitul (707) liniilor fara aviz, plus, pe linia din aviz, diferenta dintre valoarea facturii si a avizului (curs, rotunjire). „Vat” = TVA-ul
/// facturii pe cota (4427, sau 4428 cu TVA la incasare). „Advance” = baza facturii de avans (419) si, cu minus, a liniilor de regularizare. Registrul de TVA ia
/// baza din Net + DeliveredNet + Advance si TVA-ul din Vat, pe cota (C4 3.1).
/// </summary>
public static class InvoiceEvents
{
    /// <param name="notes">Liniile de aviz facturate, dupa Id-ul liniei (valorile si cantitatea avizului).</param>
    /// <param name="rateCodes">Codurile cotelor de TVA, dupa Id (registrul de TVA grupeaza pe cod).</param>
    public static AccountingPayload Accounting(SalesInvoiceDetail invoice, IReadOnlyDictionary<long, InvoiceDeliverySource> notes,
        IReadOnlyDictionary<int, string> rateCodes)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(notes);
        ArgumentNullException.ThrowIfNull(rateCodes);
        var h = invoice.Header;
        var components = new List<AccountingComponent> { new("Total", h.TotalAmount, h.TotalAmountRon) { PartnerId = h.PartnerId } };
        foreach (var line in invoice.Lines)
        {
            var reference = line.Id.ToString(CultureInfo.InvariantCulture);
            var code = rateCodes.GetValueOrDefault(line.VatRateId);
            var net = line.NetAmount;
            var netRon = line.NetAmountRon;
            if (h.InvoiceKind == SalesInvoiceKind.Advance || line.SourceKind == SalesInvoiceLineSource.AdvanceSettlement)
            {
                // Avansul (V5 3.9): 4111 = 419 pe factura de avans; regularizarea pe factura finala are baza negativa (419 = 4111).
                components.Add(new AccountingComponent("Advance", net, netRon)
                {
                    PartnerId = h.PartnerId, SourceLineRef = reference, VatRateCode = code, VatCategory = line.VatCategoryCode,
                });
                continue;
            }

            if (h.InvoiceKind != SalesInvoiceKind.WithDelivery && line.DeliveryNoteLineId is { } noteLine && notes.TryGetValue(noteLine, out var note))
            {
                // Valoarea cu care avizul a intrat pe 418 (in lei la cursul avizului), proportional cu cantitatea facturata.
                var share = line.QtyBase / note.QtyBase;
                var deliveredNet = InvoiceCalculator.Money(note.NetAmount * share);
                var deliveredNetRon = InvoiceCalculator.Money(note.NetAmountRon * share);
                var deliveredVatRon = InvoiceCalculator.Money(note.VatAmountRon * share);
                components.Add(new AccountingComponent("DeliveredNet", deliveredNet, deliveredNetRon)
                {
                    SourceLineRef = reference, VatRateCode = code, VatCategory = line.VatCategoryCode,
                });
                if (deliveredVatRon != 0m)
                {
                    components.Add(new AccountingComponent("DeliveredVat", InvoiceCalculator.Money(note.VatAmount * share), deliveredVatRon)
                    {
                        SourceLineRef = reference, VatRateCode = code, VatCategory = line.VatCategoryCode,
                    });
                }

                net -= deliveredNet;
                netRon -= deliveredNetRon;
            }

            if (net != 0m || netRon != 0m)
            {
                components.Add(new AccountingComponent("Net", net, netRon)
                {
                    CostCenterId = h.CostCenterId, ProjectId = h.ProjectId, WarehouseId = h.WarehouseId, SourceLineRef = reference, VatRateCode = code,
                    VatCategory = line.VatCategoryCode,
                });
            }
        }

        foreach (var row in invoice.Vat.Where(v => v.VatAmountRon != 0m || v.VatAmount != 0m))
        {
            var rateId = invoice.Lines.FirstOrDefault(l => l.VatCategoryCode == row.VatCategoryCode && l.VatPercent == row.VatRate)?.VatRateId;
            components.Add(new AccountingComponent("Vat", row.VatAmount, row.VatAmountRon)
            {
                VatRateCode = rateId is { } id ? rateCodes.GetValueOrDefault(id) : null, VatCategory = row.VatCategoryCode,
            });
        }

        var flags = new List<string> { "Customer" };
        if (h.VatOnCollection)
        {
            flags.Add("VatOnCollection");
        }

        return new AccountingPayload(FacturaEmisa.DocumentType, h.Number, h.DocDate, h.DocDate, h.CurrencyCode, h.ExchangeRate, flags, components)
        {
            SourceModule = "Sales", DocumentId = h.Id, PartnerId = h.PartnerId,
        };
    }

    public static FacturaEmisa Issued(SalesInvoiceDetail invoice, IReadOnlyDictionary<long, InvoiceDeliverySource> notes,
        IReadOnlyDictionary<int, string> rateCodes, int companyId, Guid correlationId)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        var h = invoice.Header;
        return new FacturaEmisa(h.Id, h.PartnerId, h.Number!, h.DocDate, h.DocDate, h.CurrencyCode, h.ExchangeRate, h.TotalAmount, h.TotalAmountRon,
            h.VatAmount, h.VatAmountRon, h.VatOnCollection, false, null, h.InvoiceKind == SalesInvoiceKind.Advance,
            [.. invoice.DueDates.Select(d => new InvoiceDueDate(d.DueDate, d.Amount))], h.CostCenterId, h.ProjectId, EInvoiceStatus.NotApplicable, null)
        {
            Accounting = Accounting(invoice, notes, rateCodes), CompanyId = companyId, CorrelationId = correlationId,
        };
    }
}
