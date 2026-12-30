using Erp.Core.Contracts;
using System.Globalization;
using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Contracts.Settlement;
using Erp.Sales.Application.DeliveryNotes;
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
    /// <param name="assetCostCenters">Centrul de cost al fiecarei fise vandute (FV-MF), pentru venitul 7583.</param>
    public static AccountingPayload Accounting(SalesInvoiceDetail invoice, IReadOnlyDictionary<long, InvoiceDeliverySource> notes,
        IReadOnlyDictionary<int, string> rateCodes, PrecisionInfo amounts, IReadOnlyDictionary<long, int?>? assetCostCenters = null)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(notes);
        ArgumentNullException.ThrowIfNull(rateCodes);
        var h = invoice.Header;
        var components = new List<AccountingComponent> { new("Total", h.TotalAmount, h.TotalAmountRon) { PartnerId = h.PartnerId } };
        // Cat a iesit din fiecare linie de aviz pana la linia curenta, cand factura are mai multe linii din aceeasi linie de aviz.
        var settled = new Dictionary<long, decimal>();
        foreach (var line in invoice.Lines)
        {
            var reference = line.Id.ToString(CultureInfo.InvariantCulture);
            var code = rateCodes.GetValueOrDefault(line.VatRateId);
            var net = line.NetAmount;
            var netRon = line.NetAmountRon;
            if (h.CreditKind is SalesCreditKind.PriceDifference && line.AssetId is { } credited)
            {
                // Diferenta de pret pe linia unei facturi FV-MF (decizia D4, 02.15 M5): venitul vanzarii scade pe 7583 (cu minus), cu centrul de cost al fisei.
                components.Add(new AccountingComponent("AssetSale", net, netRon)
                {
                    CostCenterId = assetCostCenters?.GetValueOrDefault(credited) ?? h.CostCenterId, ProjectId = h.ProjectId, SourceLineRef = reference,
                    VatRateCode = code, VatRatePercent = line.VatPercent, VatCategory = line.VatCategoryCode,
                });
                continue;
            }

            if (h.CreditKind is SalesCreditKind.PriceDifference or SalesCreditKind.Rebate or SalesCreditKind.ValueDiscount)
            {
                // Reducerea acordata dupa facturare (V6 3.5, 3.9): pe 709, cu minus; intra in baza registrului de TVA pe cota ei.
                components.Add(new AccountingComponent("Discount", net, netRon)
                {
                    PartnerId = h.PartnerId, CostCenterId = h.CostCenterId, ProjectId = h.ProjectId, SourceLineRef = reference, VatRateCode = code, VatRatePercent = line.VatPercent,
                    VatCategory = line.VatCategoryCode,
                });
                continue;
            }

            if (line.AssetId is { } asset && !h.IsReversal)
            {
                // Vanzarea mijlocului fix (02.15 M5 3.2 pasul 4): venitul pe 7583 (cheia AssetSaleIncome), cu centrul de cost al fisei; intra in baza
                // registrului de TVA ca Net.
                components.Add(new AccountingComponent("AssetSale", net, netRon)
                {
                    CostCenterId = assetCostCenters?.GetValueOrDefault(asset) ?? h.CostCenterId, ProjectId = h.ProjectId, SourceLineRef = reference,
                    VatRateCode = code, VatRatePercent = line.VatPercent, VatCategory = line.VatCategoryCode,
                });
                continue;
            }

            if (h.InvoiceKind == SalesInvoiceKind.Advance || line.SourceKind == SalesInvoiceLineSource.AdvanceSettlement)
            {
                // Avansul (V5 3.9): 4111 = 419 pe factura de avans; regularizarea pe factura finala are baza negativa (419 = 4111).
                components.Add(new AccountingComponent("Advance", net, netRon)
                {
                    PartnerId = h.PartnerId, SourceLineRef = reference, VatRateCode = code, VatRatePercent = line.VatPercent, VatCategory = line.VatCategoryCode,
                });
                continue;
            }

            if (h.InvoiceKind != SalesInvoiceKind.WithDelivery && line.DeliveryNoteLineId is { } noteLine && notes.TryGetValue(noteLine, out var note))
            {
                // Valoarea cu care avizul a intrat pe 418 (in lei la cursul avizului), partea cantitatii facturate.
                var before = settled.GetValueOrDefault(noteLine, note.SettledQtyBase);
                settled[noteLine] = before + line.QtyBase;
                decimal Part(decimal total) => DeliveredValue.Part(total, note.QtyBase, before, line.QtyBase, amounts);
                var deliveredNet = Part(note.NetAmount);
                var deliveredNetRon = Part(note.NetAmountRon);
                var deliveredVatRon = Part(note.VatAmountRon);
                components.Add(new AccountingComponent("DeliveredNet", deliveredNet, deliveredNetRon)
                {
                    SourceLineRef = reference, VatRateCode = code, VatRatePercent = line.VatPercent, VatCategory = line.VatCategoryCode,
                });
                if (deliveredVatRon != 0m)
                {
                    components.Add(new AccountingComponent("DeliveredVat", Part(note.VatAmount), deliveredVatRon)
                    {
                        SourceLineRef = reference, VatRateCode = code, VatRatePercent = line.VatPercent, VatCategory = line.VatCategoryCode,
                    });
                }

                net -= deliveredNet;
                netRon -= deliveredNetRon;
            }

            if (net != 0m || netRon != 0m)
            {
                components.Add(new AccountingComponent("Net", net, netRon)
                {
                    CostCenterId = h.CostCenterId, ProjectId = h.ProjectId, WarehouseId = h.WarehouseId, ItemVariantId = line.ItemVariantId, SourceLineRef = reference,
                    VatRateCode = code, VatRatePercent = line.VatPercent, VatCategory = line.VatCategoryCode,
                });
            }
        }

        foreach (var row in invoice.Vat.Where(v => v.VatAmountRon != 0m || v.VatAmount != 0m))
        {
            // Doua coduri cu aceeasi categorie si acelasi procent au un singur rand in rezumat: fiecare cod isi ia TVA-ul liniilor lui, iar ultimul, restul
            // (R207), ca baza unui cod sa nu ramana fara TVA in registru.
            var taxed = invoice.Lines.Where(l => l.VatCategoryCode == row.VatCategoryCode && l.VatPercent == row.VatRate)
                .ToLookup(l => rateCodes.GetValueOrDefault(l.VatRateId));
            var codes = taxed.Select(g => g.Key).DefaultIfEmpty(null).ToList();
            var (left, leftRon) = (row.VatAmount, row.VatAmountRon);
            foreach (var code in codes)
            {
                var (vat, vatRon) = code == codes[^1] ? (left, leftRon) : (taxed[code].Sum(l => l.VatAmount), taxed[code].Sum(l => l.VatAmountRon));
                (left, leftRon) = (left - vat, leftRon - vatRon);
                if (vat != 0m || vatRon != 0m)
                {
                    components.Add(new AccountingComponent("Vat", vat, vatRon) { VatRateCode = code, VatRatePercent = row.VatRate, VatCategory = row.VatCategoryCode });
                }
            }
        }

        var flags = new List<string> { "Customer" };
        if (h.VatOnCollection)
        {
            flags.Add("VatOnCollection");
        }

        return new AccountingPayload(FacturaEmisa.DocumentType, h.Number, h.DocDate, h.DocDate, h.CurrencyCode, h.ExchangeRate, flags, components)
        {
            SourceModule = "Sales", DocumentId = h.Id, PartnerId = h.PartnerId,
            // Articolele pentru D406 (C4.5b): codul variantei, denumirea, cantitatea, pretul, valoarea si TVA-ul in lei.
            Items = [.. invoice.Lines.Select(l => new AccountingItemLine(l.LineNo, l.VariantCode, l.Description ?? l.ServiceText ?? l.VariantCode ?? "-", l.Qty,
                l.UomCode, l.UnitPrice, l.NetAmountRon, rateCodes.GetValueOrDefault(l.VatRateId), l.VatPercent, l.VatAmountRon))],
            // Storno integral (V6 3.4): Finantele storneaza nota contabila a facturii initiale; restul notelor se conteaza din componentele lor negative.
            IsReversal = h.CreditKind == SalesCreditKind.FullReversal, ReversedDocumentId = h.CreditKind == SalesCreditKind.FullReversal ? h.ReversedInvoiceId : null,
        };
    }

    public static FacturaEmisa Issued(SalesInvoiceDetail invoice, IReadOnlyDictionary<long, InvoiceDeliverySource> notes,
        IReadOnlyDictionary<int, string> rateCodes, int companyId, Guid correlationId, PrecisionInfo amounts,
        IReadOnlyDictionary<long, int?>? assetCostCenters = null)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        var h = invoice.Header;
        // Nota de credit (V6 5.1): IsReversal, cu factura stinsa cand nota crediteaza o singura factura (F3 o aloca pe partida ei), altfel cu partile ei (R160).
        var originals = invoice.Lines.Where(l => l.OriginalInvoiceId is not null).Select(l => l.OriginalInvoiceId!.Value).Distinct().ToList();
        var reversed = h.ReversedInvoiceId ?? (originals.Count == 1 ? originals[0] : (long?)null);
        var accounting = Accounting(invoice, notes, rateCodes, amounts, assetCostCenters);
        return new FacturaEmisa(h.Id, h.PartnerId, h.Number!, h.DocDate, h.DocDate, h.CurrencyCode, h.ExchangeRate, h.TotalAmount, h.TotalAmountRon,
            h.VatAmount, h.VatAmountRon, h.VatOnCollection, h.IsReversal, h.IsReversal ? reversed : null, h.InvoiceKind == SalesInvoiceKind.Advance,
            [.. invoice.DueDates.Select(d => new InvoiceDueDate(d.DueDate, d.Amount))], h.CostCenterId, h.ProjectId, EInvoiceStatus.NotApplicable, null)
        {
            Accounting = accounting, CompanyId = companyId, CorrelationId = correlationId, CreditedInvoices = Credits.CreditNoteParts.Build(invoice, accounting, rateCodes),
        };
    }
}
