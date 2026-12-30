using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Contracts.Settlement;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Application.Settings;
using Erp.Purchasing.Contracts;
using FluentValidation;
using System.Globalization;

namespace Erp.Purchasing.Application.Invoices;

// Avansurile, notele de credit și stornarea internă a facturii de furnizor (02.04, A5 4.9, 4.11; pasul A5.3).

/// <summary>Închiderea diferențelor „notă de credit cerută” de nota de credit validată (A5 4.11) și blocarea la plată recalculată.</summary>
internal static class CreditNoteRules
{
    /// <summary>
    /// Repartizarea liniei de notă de credit, după cea a liniei de factură corectate (R210): aceleași procente, sau sumele ei în proporția valorii creditate,
    /// ultima parte luând restul.
    /// </summary>
    public static IReadOnlyList<InvoiceSplitInput> SplitsOf(IReadOnlyList<InvoiceSplitDto> invoiceSplits, decimal invoiceNet, decimal creditNet, PrecisionInfo amounts)
    {
        if (invoiceSplits[0].Pct is not null || invoiceNet == 0m)
        {
            return [.. invoiceSplits.Select(x => new InvoiceSplitInput(x.CostCenterId, x.ProjectId, x.Pct, x.Amount))];
        }

        var result = new List<InvoiceSplitInput>();
        var left = creditNet;
        for (var i = 0; i < invoiceSplits.Count; i++)
        {
            var amount = i == invoiceSplits.Count - 1 ? left : PrecisionRounding.Amount(invoiceSplits[i].Amount!.Value * creditNet / invoiceNet, amounts);
            left -= amount;
            if (amount != 0m)
            {
                result.Add(new InvoiceSplitInput(invoiceSplits[i].CostCenterId, invoiceSplits[i].ProjectId, null, amount));
            }
        }

        return result;
    }

    /// <summary>Repartizarea liniei de notă după linia <paramref name="lineId"/> a facturii; goală, dacă linia facturii nu e repartizată.</summary>
    public static IReadOnlyList<InvoiceSplitInput> SplitsOf(SupplierInvoiceDetail invoice, long lineId, decimal creditNet, PrecisionInfo amounts)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        var own = (invoice.Splits ?? []).Where(x => x.LineId == lineId).ToList();
        return own.Count == 0 ? [] : SplitsOf(own, invoice.Lines.First(l => l.Id == lineId).NetAmount, creditNet, amounts);
    }

    /// <summary>Liniile de imobilizare ale facturilor creditate, pentru întrebarea dacă au intrat în registru (AssetLineRegister, 50046; R214).</summary>
    public static IEnumerable<AssetLineRef> AssetLines(IEnumerable<CreditSourceQty> context) =>
        context.Where(c => c.SourceDocumentType == PurchaseDocumentTypes.SupplierInvoice && c.NonStockAssetKind > 0)
            .Select(c => new AssetLineRef(c.DocumentId, c.SourceLineId, c.NonStockAssetKind, $"Linia {c.LineNumber} a facturii {c.DocumentNumber}"));

    /// <summary>
    /// Linia notei pe o imobilizare ia de pe linia de factură felul, centrul de cost, proiectul și TVA-ul (cota, tipul și procentul deductibil), orice ar trimite cererea și
    /// oricare ar fi azi regimul furnizorului: scade de pe 231 și din 4426 ce a pus factura (R214). Linia obișnuită rămâne cum e.
    /// </summary>
    public static InvoiceLineDraft WithAssetLine(InvoiceLineDraft draft, IReadOnlyList<CreditSourceQty> context)
    {
        var source = draft.SourceDocumentType == PurchaseDocumentTypes.SupplierInvoice
            ? context.FirstOrDefault(c => c.SourceDocumentType == PurchaseDocumentTypes.SupplierInvoice && c.SourceLineId == draft.SourceLineId) : null;
        return source is { NonStockAssetKind: > 0 }
            ? draft with
            {
                NonStockAssetKind = source.NonStockAssetKind, CostCenterId = source.CostCenterId, ProjectId = source.ProjectId, VatRateId = source.VatRateId,
                VatPercent = source.VatPercent, VatOperationType = source.VatOperationType ?? draft.VatOperationType, DeductiblePct = source.DeductiblePct,
            }
            : draft with { NonStockAssetKind = 0 };
    }

    /// <summary>
    /// Linia modificată a notei (R219). Cantitatea schimbată se compară, în unitatea de măsură a liniei, cu tot ce mai poate credita nota din linia sursă; așa linia întreagă
    /// rămâne întreagă și când factorul nu împarte exact, oricâte zecimale ar avea cantitățile firmei. Linia nemodificată își are deja cantitatea și valoarea.
    /// </summary>
    /// <param name="uncredited">Restul liniilor sursă (<see cref="UncreditedAsync"/>).</param>
    public static InvoiceLineDraft WithExactQty(InvoiceLineDraft draft, CreditNoteReason? reason, IReadOnlyList<CreditSourceQty> context,
        IReadOnlyDictionary<(string DocumentType, long LineId), decimal> uncredited, SupplierInvoiceLineDto? invoiceLine, PrecisionInfo precision) =>
        draft.KnownNetAmount is null && context.FirstOrDefault(c => c.SourceDocumentType == draft.SourceDocumentType && c.SourceLineId == draft.SourceLineId) is { } source
            ? InvoiceLineQuantity.Credited(draft, Creditable(source, reason, context, uncredited[(source.SourceDocumentType, source.SourceLineId)]), invoiceLine, precision) : draft;

    /// <summary>
    /// Cât a rămas necreditat din liniile sursă ale liniilor modificate, după legăturile CREDIT, care opresc depășirea la salvare: le numără și pe ale altor note în ciornă, dar
    /// nu ce ține deja nota aceasta.
    /// </summary>
    public static async Task<IReadOnlyDictionary<(string DocumentType, long LineId), decimal>> UncreditedAsync(IDocumentLinkService links, IEnumerable<InvoiceLineDraft> drafts,
        SupplierInvoiceDetail? note, CancellationToken ct)
    {
        var lines = drafts.Where(d => d is { KnownNetAmount: null, SourceDocumentType: not null, SourceDocumentId: not null, SourceLineId: not null })
            .Select(d => new SourceLineKey(PurchaseDocumentTypes.Module, d.SourceDocumentType!, d.SourceDocumentId!.Value, d.SourceLineId!.Value, PurchaseConsumptionGroups.Credit))
            .Distinct().ToList();
        return (await links.GetAvailableAsync(lines, ct).ConfigureAwait(false)).ToDictionary(a => (a.Line.DocumentType, a.Line.LineId!.Value), a => a.Available
            + (note?.Lines.Where(l => l.SourceDocumentType == a.Line.DocumentType && l.SourceLineId == a.Line.LineId).Sum(l => Math.Abs(l.QtyBase)) ?? 0m));
    }

    /// <summary>
    /// Cât se mai poate credita din linia sursă: restul ei necreditat, cel mult cât lasă limitele din <see cref="Check"/>; la „se refacturează”, toată linia, fiindcă regula cere
    /// linia întreagă, necreditată. Cea mai mică, fiindcă două dintre ele se pot scrie la fel în unitatea de măsură a liniei (100 și 99,999996 bucăți la cutia de 12).
    /// </summary>
    private static decimal Creditable(CreditSourceQty source, CreditNoteReason? reason, IReadOnlyList<CreditSourceQty> context, decimal uncredited)
    {
        var isInvoice = source.SourceDocumentType == PurchaseDocumentTypes.SupplierInvoice;
        if (isInvoice && reason == CreditNoteReason.ToBeReinvoiced && (source.ReceiptLineId is not null || IsReceivedAfter(source)))
        {
            return source.QtyBase;
        }

        var creditable = source.ReceiptLineId is null ? uncredited : Math.Min(uncredited, isInvoice ? OverInvoicedLimit(source) : ReturnLimit(source));
        var invoiceLineId = isInvoice ? source.SourceLineId : source.InvoiceLineId;
        return context.FirstOrDefault(c => c.SourceDocumentType == PurchaseDocumentTypes.SupplierInvoice && c.SourceLineId == invoiceLineId) is { ReceiptLineId: null } invoiced
            && invoiced.ReturnedQtyBase != 0m ? Math.Min(creditable, InvoicedBeforeLimit(invoiced)) : creditable;
    }

    /// <summary>„Facturat în plus” pe linia de factură venită din NIR: ce nu mai e legat de NIR și nu e creditat.</summary>
    private static decimal OverInvoicedLimit(CreditSourceQty source) => Math.Max(0m, source.QtyBase - source.LinkedQtyBase - source.CreditedQtyBase);

    /// <summary>Marfa returnată care a fost și facturată, pe linia de NIR a returului.</summary>
    private static decimal ReturnLimit(CreditSourceQty source) => Math.Max(0m, source.CreditQuotaQtyBase - source.CreditedQtyBase);

    /// <summary>Linia de factură sosită înaintea mărfii, cu marfă returnată: creditată o singură dată, din factură sau din retur.</summary>
    private static decimal InvoicedBeforeLimit(CreditSourceQty source) =>
        Math.Max(0m, source.QtyBase - source.ReceivedAfterQtyBase + source.ReturnedQtyBase - source.CreditedQtyBase - source.ReturnCreditedQtyBase);

    /// <summary>Linia de mijloc fix luată din NIR: fișa ei vine din NIR, deci nota de credit din factură nu o poate corecta (53420).</summary>
    public static ErpException AssetFromReceipt(string line) => InvoiceErrors.Conflict(InvoiceErrorCodes.CreditAssetLine,
        $"{line} este un mijloc fix luat din NIR; nota de credit nu se poate face pe ea. Stornați factura și introduceți din nou documentele furnizorului.");

    /// <summary>Felul liniei s-a schimbat după salvarea notei: nota ar scădea alt cont decât cel pe care e valoarea acum (53420); nota nouă îl ia pe cel de acum.</summary>
    public static ErpException AssetKindChanged(string line) => InvoiceErrors.Conflict(InvoiceErrorCodes.CreditAssetLine,
        $"{line} și-a schimbat felul (imobilizare sau cheltuială) după salvarea notei de credit; anulați nota și faceți alta din factură.");

    /// <summary>
    /// Nota de credit cu TVA la încasare scade TVA-ul neexigibil al unei facturi anume (Codul fiscal art. 282 alin. (10)); linia cu TVA și fără factură nu are din
    /// ce să-l scadă, deci nota se refuză la validare (53427; R160, hotărârea responsabilului, 24.12.2026).
    /// </summary>
    public static void EnsureInvoiceOnCollection(bool isVatOnCollection, IEnumerable<SupplierInvoiceLineDto> lines, IReadOnlyDictionary<long, long> creditedInvoices)
    {
        if (isVatOnCollection && lines.FirstOrDefault(l => l.VatAmountRon != 0m && !IntraEuVatRules.ReverseChargeTypes.Contains(l.VatOperationType)
            && !creditedInvoices.ContainsKey(l.Id)) is { } line)
        {
            throw InvoiceErrors.Conflict(InvoiceErrorCodes.CreditInvoiceRequired,
                $"Furnizorul aplică TVA la încasare, iar linia {line.LineNumber} a notei de credit nu are factura din care se scade TVA-ul. Faceți nota din factură (FS-FF), "
                + "din returul mărfii facturate (FS-RT) sau, la o reducere de preț, din liniile facturii (FS-MAN).");
        }
    }

    /// <summary>Partea notei pe fiecare factură scăzută de liniile ei (R160, R215), în ordinea liniilor; liniile fără factură fac o parte a lor.</summary>
    public static IReadOnlyList<CreditNotePart> Parts(IReadOnlyList<SupplierInvoiceLineDto> lines, IReadOnlyDictionary<long, long> creditedInvoices,
        AccountingPayload accounting)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(accounting);
        return [.. lines.GroupBy(l => creditedInvoices.TryGetValue(l.Id, out var invoiceId) ? invoiceId : (long?)null).Select(g =>
        {
            var own = g.ToList();
            var ids = own.Select(l => l.Id.ToString(CultureInfo.InvariantCulture)).ToHashSet(StringComparer.Ordinal);
            var due = own.Where(l => !IntraEuVatRules.ReverseChargeTypes.Contains(l.VatOperationType)).ToList();
            var (vat, vatRon) = (due.Sum(l => l.VatAmount), due.Sum(l => l.VatAmountRon));
            return new CreditNotePart(g.Key, own.Sum(l => l.NetAmount) + vat, own.Sum(l => l.NetAmountRon) + vatRon, vat, vatRon)
            {
                VatLines = SupplierInvoiceRules.VatLines(own, accounting),
                VatOnCollectionAmountRon = SupplierInvoiceRules.VatOnCollection(accounting.Components.Where(c => c.SourceLineRef is { } line && ids.Contains(line))),
            };
        })];
    }

    private static readonly CultureInfo Ro = CultureInfo.GetCultureInfo("ro-RO");

    private static string Qty(decimal value) => value.ToString("0.######", Ro);

    /// <summary>Liniile sursă ale notei (de factură sau de retur), pentru usp_SupplierInvoice_CreditContext.</summary>
    public static IReadOnlyCollection<(string SourceDocumentType, long SourceLineId)> Sources(IEnumerable<(string? SourceDocumentType, long? SourceLineId)> lines) =>
        [.. lines.Where(l => l.SourceLineId is not null && l.SourceDocumentType is PurchaseDocumentTypes.SupplierInvoice or PurchaseDocumentTypes.SupplierReturn)
            .Select(l => (l.SourceDocumentType!, l.SourceLineId!.Value)).Distinct()];

    /// <summary>
    /// Regulile pe cantitate ale notei de credit (A5 4.11; R210, livrarea 2), la generare, la salvare și la validare. <paramref name="lines"/> = liniile notei, cu
    /// cantitatea de bază; <paramref name="context"/> = cantitățile surselor lor. Nota de reducere de preț (R212) nu creditează cantitate, deci are numai regulile ei
    /// (PriceRebates), cât are cel puțin o linie de factură. Linia venită din NIR rămâne la prețul și reducerea facturii, cu oricare motiv
    /// (53425): altfel nota ar scădea de pe 408 altă valoare decât a pus factura pentru aceeași marfă.
    /// FS-FF: motivul e obligatoriu numai dacă nota are cel puțin o linie de factură venită din NIR (53423); liniile fără NIR nu au reguli noi. „Facturat în plus”:
    /// cel mult facturat − recepționat − creditat deja (53424). „Se refacturează”: toată cantitatea liniei, pe o linie fără altă notă de credit și fără marfă
    /// returnată (53425); la fel pe linia facturată înaintea mărfii, din care s-a făcut un NIR (R218), dacă nu e pe o declarație vamală (53425) și dacă NIR-ul se poate
    /// elibera (53432, EnsureReceiptsReleasable). FS-RT: pe fiecare linie de NIR, numai marfa returnată care a fost și facturată (purch.fn_ReturnCreditQuota), fără cea
    /// creditată deja prin FS-RT (53424). Marfa facturată înaintea recepției și returnată se creditează o singură dată, din factură sau din retur: pe linia facturii,
    /// FS-FF și FS-RT împreună, cel mult facturat − recepționat + returnat (53424).
    /// Linia de imobilizare fără NIR (R214) păstrează prețul și reducerea facturii (53425), fiindcă fiecare bucată creditată iese din coada „Imobilizări de preluat” cu
    /// valoarea ei; mijlocul fix se creditează pe bucăți întregi (53425). Reducerea de preț scade numai valoarea și are motivul ei (R212). Linia de mijloc fix luată din NIR
    /// e refuzată (53420).
    /// Întoarce motivul de păstrat pe document: null dacă nota nu are linii venite din NIR; „se refacturează” rămâne și la liniile din care s-a făcut un NIR.
    /// </summary>
    public static CreditNoteReason? Check(CreditNoteReason? reason, IEnumerable<CreditNoteLine> lines, IReadOnlyList<CreditSourceQty> context)
    {
        var sources = context.ToDictionary(c => (c.SourceDocumentType, c.SourceLineId));
        var credited = lines.Where(l => l.SourceLineId is not null && l.SourceDocumentType is not null && sources.ContainsKey((l.SourceDocumentType, l.SourceLineId.Value)))
            .GroupBy(l => (l.SourceDocumentType!, l.SourceLineId!.Value))
            .Select(g => (Source: sources[g.Key], Qty: g.Sum(l => Math.Abs(l.QtyBase)), Lines: g.ToList())).ToList();

        if (reason == CreditNoteReason.PriceRebate)
        {
            return credited.Exists(x => x.Source.SourceDocumentType == PurchaseDocumentTypes.SupplierInvoice) ? reason : null;
        }

        foreach (var (source, qty, noteLines) in credited.Where(x => x.Source.SourceDocumentType == PurchaseDocumentTypes.SupplierInvoice))
        {
            var line = $"Linia {source.LineNumber} a facturii {source.DocumentNumber}";
            if (source is { NonStockAssetKind: > 0, ReceiptLineId: not null })
            {
                throw AssetFromReceipt(line);
            }

            if (noteLines.Any(l => l.NonStockAssetKind != source.NonStockAssetKind))
            {
                throw AssetKindChanged(line);
            }

            if (source.NonStockAssetKind == 0)
            {
                continue;
            }

            if (noteLines.Any(l => l.UnitPrice != source.UnitPrice || l.DiscountPct != source.DiscountPct))
            {
                throw InvoiceErrors.Conflict(InvoiceErrorCodes.CreditWholeLine,
                    $"{line} este de imobilizare: nota de credit păstrează prețul ({Qty(source.UnitPrice)}) și reducerea ({Qty(source.DiscountPct)}%) de pe factură. Pentru o "
                    + "reducere de preț alegeți motivul „reducere de preț” (FS-MAN).");
            }

            // O fișă este o bucată: după o parte de bucată creditată, restul liniei nu s-ar mai putea prelua în registru.
            if (source.NonStockAssetKind == 1 && source.QtyBase == decimal.Truncate(source.QtyBase) && qty != decimal.Truncate(qty))
            {
                throw InvoiceErrors.Conflict(InvoiceErrorCodes.CreditWholeLine,
                    $"{line} este de mijloc fix: se creditează bucăți întregi, nu {Qty(qty)}. Pentru o parte din valoare alegeți motivul „reducere de preț” (FS-MAN).");
            }

            // Nota ar scădea bucățile la prețul întreg, deși o parte din valoarea lor s-a redus deja.
            if (source.RebateAmount != 0m)
            {
                throw InvoiceErrors.Conflict(InvoiceErrorCodes.CreditWholeLine,
                    $"{line} are deja o reducere de preț; stornați întâi nota de reducere, apoi creditați bucățile.");
            }
        }

        var fromReceipt = credited.Where(x => x.Source.SourceDocumentType == PurchaseDocumentTypes.SupplierInvoice && x.Source.ReceiptLineId is not null).ToList();
        if (fromReceipt.Count > 0 && reason is not (CreditNoteReason.OverInvoiced or CreditNoteReason.ToBeReinvoiced))
        {
            throw new ErpException(ErpErrorKind.Validation, InvoiceErrorCodes.CreditReasonRequired,
                "Nota de credit pe linii de factură venite din NIR cere motivul: „facturat în plus” sau „se refacturează”.");
        }

        // Factura sosită înaintea mărfii, cu NIR-ul făcut din ea: „se refacturează” eliberează NIR-ul, deci are regulile liniei venite din NIR (hotărârea
        // responsabilului, 29.12.2026; R218). Fără motiv sau ca „facturat în plus” linia nu are reguli noi (24.12.2026).
        var receivedAfter = reason == CreditNoteReason.ToBeReinvoiced
            ? credited.Where(x => IsReceivedAfter(x.Source) || x.Source.DraftReceiptDate is not null).ToList() : [];
        EnsureReceiptsReleasable(receivedAfter.Select(x => x.Source), "faceți nota de credit");
        if (receivedAfter.FirstOrDefault(x => x.Source.HasCustoms) is { Source: { } imported })
        {
            throw InvoiceErrors.Conflict(InvoiceErrorCodes.CreditWholeLine,
                $"Linia {imported.LineNumber} a facturii {imported.DocumentNumber} este pe o declarație vamală; „se refacturează” nu se poate face pe marfa declarată în "
                + "vamă. Pentru o reducere de preț alegeți motivul „reducere de preț” (FS-MAN).");
        }

        foreach (var (source, qty, noteLines) in fromReceipt.Concat(receivedAfter))
        {
            var line = $"Linia {source.LineNumber} a facturii {source.DocumentNumber}";
            if (noteLines.Any(l => l.UnitPrice != source.UnitPrice || l.DiscountPct != source.DiscountPct))
            {
                throw InvoiceErrors.Conflict(InvoiceErrorCodes.CreditWholeLine,
                    $"{line}: nota de credit păstrează prețul ({Qty(source.UnitPrice)}) și reducerea ({Qty(source.DiscountPct)}%) de pe factură. Pentru o reducere de preț "
                    + "alegeți motivul „reducere de preț” (FS-MAN).");
            }

            if (reason == CreditNoteReason.OverInvoiced)
            {
                var limit = OverInvoicedLimit(source);
                if (qty > limit)
                {
                    throw InvoiceErrors.Conflict(InvoiceErrorCodes.CreditQtyExceeded,
                        $"{line}: ca „facturat în plus” se pot credita cel mult {Qty(limit)} (facturat {Qty(source.QtyBase)}, recepționat {Qty(source.LinkedQtyBase)}, "
                        + $"creditat deja {Qty(source.CreditedQtyBase)}). Pentru marfa returnată folosiți nota de credit din retur (FS-RT), iar pentru o reducere de preț, "
                        + "motivul „reducere de preț” (FS-MAN).");
                }

                continue;
            }

            if (source.CreditedQtyBase != 0m)
            {
                throw InvoiceErrors.Conflict(InvoiceErrorCodes.CreditWholeLine,
                    $"{line} are deja o notă de credit; „se refacturează” se face numai pe o linie întreagă, necreditată.");
            }

            // Nota ar credita toată valoarea facturii, deși o parte s-a redus deja (R212).
            if (source.RebateAmount != 0m)
            {
                throw InvoiceErrors.Conflict(InvoiceErrorCodes.CreditWholeLine,
                    $"{line} are deja o reducere de preț; stornați întâi nota de reducere, apoi creditați linia ca „se refacturează”.");
            }

            if (source.ReturnedQtyBase != 0m)
            {
                throw InvoiceErrors.Conflict(InvoiceErrorCodes.CreditWholeLine,
                    $"{line} are marfă returnată furnizorului; pentru marfa returnată folosiți nota de credit din retur (FS-RT).");
            }

            // O singură linie a notei pe linia de factură: TVA-ul și valoarea NIR-ului se pun întregi pe ea (WithReceiptAmounts), nu se împart.
            if (noteLines.Count > 1)
            {
                throw InvoiceErrors.Conflict(InvoiceErrorCodes.CreditWholeLine,
                    $"{line} apare de mai multe ori pe notă; „se refacturează” o creditează întreagă, pe o singură linie a notei.");
            }

            if (qty != source.QtyBase || noteLines.Exists(l => l.IsPart))
            {
                throw InvoiceErrors.Conflict(InvoiceErrorCodes.CreditWholeLine,
                    $"{line}: „se refacturează” creditează toată cantitatea liniei ({Qty(source.QtyBase)}). Pentru o parte din cantitate folosiți „facturat în plus”, "
                    + "nota de credit din retur (FS-RT) sau, la o reducere de preț, motivul „reducere de preț” (FS-MAN).");
            }
        }

        foreach (var receiptLine in credited.Where(x => x.Source.SourceDocumentType == PurchaseDocumentTypes.SupplierReturn && x.Source.ReceiptLineId is not null)
            .GroupBy(x => x.Source.ReceiptLineId!.Value))
        {
            var source = receiptLine.First().Source;
            var limit = ReturnLimit(source);
            if (receiptLine.Sum(x => x.Qty) > limit)
            {
                throw InvoiceErrors.Conflict(InvoiceErrorCodes.CreditQtyExceeded,
                    $"Linia {source.LineNumber} a returului {source.DocumentNumber}: nota de credit din retur creditează numai marfa returnată care a fost și facturată, "
                    + $"cel mult {Qty(limit)} (recepționat {Qty(source.ReceivedQtyBase)}, facturat {Qty(source.LinkedQtyBase)}, returnat {Qty(source.ReturnedQtyBase)}, "
                    + $"creditat deja {Qty(source.CreditedQtyBase)}).");
            }
        }

        // Marfa facturată înaintea recepției: nota din factură și nota din retur pleacă de la surse diferite, deci limita comună se judecă pe linia facturii. Fără marfă
        // returnată nu e nimic de creditat de două ori, iar FS-FF rămâne cum era (hotărârea responsabilului, 24.12.2026).
        foreach (var invoiceLine in credited
            .GroupBy(x => x.Source.SourceDocumentType == PurchaseDocumentTypes.SupplierInvoice ? x.Source.SourceLineId : x.Source.InvoiceLineId))
        {
            if (invoiceLine.Key is not { } invoiceLineId || sources[(PurchaseDocumentTypes.SupplierInvoice, invoiceLineId)] is not { ReceiptLineId: null } source
                || source.ReturnedQtyBase == 0m)
            {
                continue;
            }

            var limit = InvoicedBeforeLimit(source);
            if (invoiceLine.Sum(x => x.Qty) > limit)
            {
                throw InvoiceErrors.Conflict(InvoiceErrorCodes.CreditQtyExceeded,
                    $"Linia {source.LineNumber} a facturii {source.DocumentNumber} (facturată înaintea mărfii): marfa returnată se creditează o singură dată, din factură sau "
                    + $"din retur; se mai pot credita cel mult {Qty(limit)} (facturat {Qty(source.QtyBase)}, recepționat {Qty(source.ReceivedAfterQtyBase)}, returnat "
                    + $"{Qty(source.ReturnedQtyBase)}, creditat deja din factură {Qty(source.CreditedQtyBase)}, din retur {Qty(source.ReturnCreditedQtyBase)}). Pentru o "
                    + "reducere de preț alegeți motivul „reducere de preț” (FS-MAN).");
            }
        }

        return fromReceipt.Count > 0 || receivedAfter.Count > 0 ? reason : null;
    }

    /// <summary>Linia de factură sosită înaintea mărfii, din care s-a făcut un NIR (în ciornă sau validat; R218).</summary>
    private static bool IsReceivedAfter(CreditSourceQty source) =>
        source is { SourceDocumentType: PurchaseDocumentTypes.SupplierInvoice, ReceiptLineId: null } && source.ReceivedAfterQtyBase != 0m;

    /// <summary>
    /// NIR-ul făcut din factură se poate elibera (nota „se refacturează”, stornarea internă; 53432, R218): nu e în ciornă, fiindcă s-ar valida fără TVA pe o factură care
    /// nu mai există, iar marfa primită peste factură nu e facturată separat, fiindcă TVA-ul liniei nu s-ar mai putea împărți pe facturi.
    /// </summary>
    public static void EnsureReceiptsReleasable(IEnumerable<CreditSourceQty> invoiceLines, string action)
    {
        foreach (var source in invoiceLines.Where(s => s is { SourceDocumentType: PurchaseDocumentTypes.SupplierInvoice, ReceiptLineId: null }))
        {
            var line = $"Linia {source.LineNumber} a facturii {source.DocumentNumber}";
            if (source.DraftReceiptDate is { } date)
            {
                throw InvoiceErrors.Conflict(InvoiceErrorCodes.ReceiptNotReleasable,
                    $"{line} are un NIR în ciornă din {date.ToString("dd.MM.yyyy", Ro)}, creat de {source.DraftReceiptBy ?? "alt utilizator"}. Validați-l sau anulați-l, "
                    + $"apoi {action}.");
            }

            if (source.LinkedQtyBase != 0m)
            {
                throw InvoiceErrors.Conflict(InvoiceErrorCodes.ReceiptNotReleasable,
                    $"{line}: marfa primită peste cantitatea facturată ({Qty(source.LinkedQtyBase)}) este pe altă factură, făcută din NIR. Stornați sau anulați întâi "
                    + $"factura aceea, apoi {action}.");
            }
        }
    }

    /// <summary>
    /// La validare: TVA-ul de pe fiecare linie a notei e chiar al NIR-urilor pe care le eliberează (<paramref name="released"/>, legăturile active de acum; 0 la linia fără
    /// NIR). Dacă după salvare s-a validat sau s-a stornat un NIR făcut din factură, fie și numai pentru una dintre linii, nota se salvează din nou (R218).
    /// </summary>
    public static void EnsureReceiptVatKept(IEnumerable<SupplierInvoiceLineDto> lines, IReadOnlyList<CreditSourceQty> context, IReadOnlyList<InvoiceReceiptLink> released)
    {
        var before = context.Where(c => c is { SourceDocumentType: PurchaseDocumentTypes.SupplierInvoice, ReceiptLineId: null }).Select(c => c.SourceLineId).ToHashSet();
        var vat = released.GroupBy(r => r.InvoiceLineId).ToDictionary(g => g.Key, g => g.Sum(r => r.VatAmountRon));
        if (lines.FirstOrDefault(l => l is { SourceDocumentType: PurchaseDocumentTypes.SupplierInvoice, SourceLineId: { } id } && before.Contains(id)
            && l.ReceiptVatAmountRon != -vat.GetValueOrDefault(id)) is { } changed)
        {
            throw InvoiceErrors.Conflict(InvoiceErrorCodes.CreditWholeLine,
                $"NIR-urile făcute din factură pentru linia {changed.LineNumber} s-au schimbat după salvarea notei de credit; anulați nota și faceți alta din factură.");
        }
    }

    /// <summary>
    /// TVA-ul și valoarea NIR-ului de pe linia notei FS-FF: la „se refacturează”, cele ale liniei de factură, cu minus (nota readuce 408 și 4428 la starea de
    /// dinaintea facturii); altfel 0 (nota se contează din componentele ei, fără 4428). La factura sosită înaintea mărfii linia ei nu le are: TVA-ul e al NIR-urilor
    /// făcute din ea, deci nota îl pune pe 4428, unde l-ar fi pus NIR-ul (R218).
    /// </summary>
    public static InvoiceLineDraft WithReceiptAmounts(InvoiceLineDraft draft, CreditNoteReason? reason, IReadOnlyList<CreditSourceQty> context)
    {
        if (draft.SourceDocumentType != PurchaseDocumentTypes.SupplierInvoice || draft.SourceLineId is not { } sourceLineId)
        {
            return draft;
        }

        var source = context.FirstOrDefault(c => c.SourceDocumentType == PurchaseDocumentTypes.SupplierInvoice && c.SourceLineId == sourceLineId);
        return source switch
        {
            { ReceiptLineId: not null } when reason == CreditNoteReason.ToBeReinvoiced =>
                draft with { ReceiptVatAmountRon = -source.ReceiptVatAmountRon, ReceiptNetAmountRon = -source.ReceiptNetAmountRon },
            { ReceiptLineId: null } when reason == CreditNoteReason.ToBeReinvoiced =>
                draft with { ReceiptVatAmountRon = -source.ReceivedAfterVatAmountRon, ReceiptNetAmountRon = 0m },
            _ => draft with { ReceiptVatAmountRon = 0m, ReceiptNetAmountRon = 0m },
        };
    }

    /// <summary>
    /// Mesajul refuzului la stornarea notei „se refacturează” al cărei NIR nu mai are loc pentru legăturile ei (53426): luat între timp de altă factură sau,
    /// când nicio factură nu îl ține, stornat ori cu linia închisă.
    /// </summary>
    public static ErpException ReceiptReinvoiced(IReadOnlyList<ReceiptLineInvoice> invoices)
    {
        if (invoices.Count == 0)
        {
            return InvoiceErrors.Conflict(InvoiceErrorCodes.CreditReceiptReinvoiced,
                "Nota de credit nu se mai poate storna: NIR-ul eliberat de ea nu mai are cantitatea de facturat (a fost stornat sau linia lui a fost închisă).");
        }

        var first = invoices[0];
        var by = first switch
        {
            { Status: SupplierInvoiceStatus.Draft or SupplierInvoiceStatus.InApproval } when string.IsNullOrWhiteSpace(first.SupplierDocNo) =>
                $"o factură în ciornă din {first.DocumentDate.ToString("dd.MM.yyyy", Ro)}, creată de {first.CreatedByName ?? "alt utilizator"}",
            { Status: SupplierInvoiceStatus.Draft or SupplierInvoiceStatus.InApproval } =>
                $"factura în ciornă {first.SupplierDocNo} din {first.DocumentDate.ToString("dd.MM.yyyy", Ro)}, creată de {first.CreatedByName ?? "alt utilizator"}",
            _ => $"factura {first.SupplierDocNo}" + (first.Number is null ? string.Empty : $" ({first.Number})"),
        };
        return InvoiceErrors.Conflict(InvoiceErrorCodes.CreditReceiptReinvoiced,
            $"Nota de credit nu se mai poate storna: NIR-ul eliberat de ea a fost refacturat cu {by}. Stornați sau anulați întâi acea factură.");
    }

    /// <summary>
    /// Stornarea notei „se refacturează” pe marfa primită peste factură, acceptată la recepție peste toleranță: legătura nu mai încape pe linia facturii (53426, R218).
    /// </summary>
    public static ErpException ReceiptOverInvoice() => InvoiceErrors.Conflict(InvoiceErrorCodes.CreditReceiptReinvoiced,
        "Nota de credit nu se mai poate storna: pe o linie a facturii s-a primit mai multă marfă decât s-a facturat, peste toleranța recepției. Faceți o factură nouă din NIR.");

    /// <summary>
    /// Nota „se refacturează” nu se mai stornează după ce marfa eliberată de ea a fost returnată (53426; A5 4.11, R210): returul s-a contat ca marfă nefacturată, cu
    /// TVA-ul ei scos de pe 408 și 4428, iar stornarea notei l-ar pune înapoi pentru toată linia. La validarea notei linia nu avea marfă returnată, deci orice retur
    /// validat e de după ea.
    /// </summary>
    public static void EnsureNotReturned(IReadOnlyList<CreditSourceQty> context, IReadOnlyList<InvoiceReceiptLink> released)
    {
        var returned = context.Where(c => c is { SourceDocumentType: PurchaseDocumentTypes.SupplierInvoice, ReceiptLineId: not null })
            .Select(c => (Qty: c.ReturnedQtyBase, c.ReturnNumber)).Concat(released.Select(r => (Qty: r.ReturnedQtyBase, r.ReturnNumber))).FirstOrDefault(r => r.Qty != 0m);
        if (returned.Qty != 0m)
        {
            throw InvoiceErrors.Conflict(InvoiceErrorCodes.CreditReceiptReinvoiced,
                $"Nota de credit nu se mai poate storna: din marfa eliberată de ea s-au returnat {Qty(returned.Qty)} (returul {returned.ReturnNumber}). "
                + "Pentru marfa rămasă faceți o factură nouă din NIR.");
        }
    }

    /// <summary>
    /// Închide cererile de notă de credit de pe liniile creditate (<paramref name="lineIds"/>); cele de pe alte linii ale facturii rămân, fiindcă nota nu le acoperă (R212).
    /// Reducerea de preț (<paramref name="priceOnly"/>) lasă deschise cererile liniilor cu marfă facturată în plus: aceea rămâne pe 408 până la nota pe cantitate.
    /// </summary>
    public static async Task CloseRequestsAsync(ISupplierInvoiceStore store, PurchaseSettingsDto settings, IOutbox outbox, ICurrentContext context, long invoiceId,
        IReadOnlyCollection<long> lineIds, bool priceOnly, string creditNoteNumber, CancellationToken ct)
    {
        var invoice = await store.GetAsync(context.CompanyId, invoiceId, ct).ConfigureAwait(false);
        var closed = invoice?.Header.Status != SupplierInvoiceStatus.Validated ? []
            : (invoice.Matches ?? []).Where(m => m.Decision == MatchDecision.CreditNoteRequested && lineIds.Contains(m.LineId)
                && !(priceOnly && OverInvoiced(invoice.Lines, invoice.Matches!, m))).Select(m => m.LineId).ToHashSet();
        if (invoice is null || closed.Count == 0)
        {
            return;
        }

        var status = await store.CloseCreditRequestsAsync(context.CompanyId, invoiceId, closed, $"Notă de credit {creditNoteNumber}", context.UserId, ct)
            .ConfigureAwait(false);
        var h = invoice.Header;
        var decisions = (invoice.Matches ?? []).Select(m => closed.Contains(m.LineId) ? MatchDecision.CorrectedByDocument : m.Decision);
        var reason = InvoiceControlRules.BlockReason(settings, status, decisions, InvoiceControlRules.ApprovalRequired(invoice, settings) && h.ApprovalStatus != 2,
            h.PaymentBlockReason == 3 ? null : h.PaymentBlockReason);
        await PaymentBlocks.ApplyAsync(store, outbox, context, invoiceId, h.PaymentBlockReason, reason, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Diferența de cantitate e marfă facturată în plus numai dacă toate liniile facturii din aceeași linie de NIR depășesc cantitatea rămasă de facturat la potrivire
    /// (cantitatea liniei − QtyDiff). O linie de 6 și una de 4 din 10 primite au fiecare diferență, dar nu e nimic în plus.
    /// </summary>
    internal static bool OverInvoiced(IReadOnlyList<SupplierInvoiceLineDto> lines, IReadOnlyList<InvoiceMatchDto> matches, InvoiceMatchDto match)
    {
        if (match.Result != InvoiceMatchResult.QuantityDifference)
        {
            return false;
        }

        var siblings = matches.Where(m => m.ReceiptLineId == match.ReceiptLineId).Select(m => m.LineId).ToHashSet();
        var open = lines.Single(l => l.Id == match.LineId).QtyBase - match.QtyDiff;
        return lines.Where(l => siblings.Contains(l.Id)).Sum(l => l.QtyBase) > open;
    }
}

/// <summary>Legăturile factură → NIR ale facturii sosite înaintea mărfii (R218), dezactivate de nota „se refacturează” sau de stornarea internă.</summary>
internal static class ReceiptLinks
{
    /// <summary>NIR-urile devin facturabile; documentul care le-a eliberat rămâne pe legături, ca stornarea notei să le poată lega la loc.</summary>
    public static async Task ReleaseAsync(IDocumentLinkService links, IReadOnlyList<InvoiceReceiptLink> receipts, DocumentRef releasedBy, CancellationToken ct)
    {
        foreach (var receipt in receipts.GroupBy(r => r.ReceiptId))
        {
            await links.DeactivateAsync(new DocumentRef(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.GoodsReceipt, receipt.Key), ct,
                [.. receipt.Select(r => r.ReceiptLineId)], releasedBy).ConfigureAwait(false);
        }
    }
}

internal sealed class GenerateSupplierCreditNoteValidator : AbstractValidator<GenerateSupplierCreditNote>
{
    public GenerateSupplierCreditNoteValidator()
    {
        RuleFor(x => x.Picks).NotEmpty().WithMessage("Alegeți cel puțin o linie de factură sau de retur.");
        RuleForEach(x => x.Picks).Must(p => p.SourceDocumentType is PurchaseDocumentTypes.SupplierInvoice or PurchaseDocumentTypes.SupplierReturn
                && p.SourceLineId is not null && p.Qty is > 0m)
            .WithMessage("Nota de credit preia linii de factură sau de retur, cu cantitate pozitivă.");
        RuleFor(x => x).Must(x => x.Picks.Select(p => p.SourceDocumentType).Distinct().Count() <= 1)
            .WithMessage("Nota de credit preia fie linii de factură (FS-FF), fie linii de retur (FS-RT).").OverridePropertyName("Picks");
        RuleFor(x => x.Header).SetValidator(new InvoiceHeaderValidator());
        RuleFor(x => x.Header.CreditReason).NotEqual(CreditNoteReason.PriceRebate)
            .WithMessage("Reducerea de preț se generează cu valoarea ei pe liniile facturii, nu cu o cantitate.");
    }
}

/// <summary>
/// Nota de credit din factură (FS-FF) sau din retur (FS-RT), A5 4.11: liniile alese, cu cantitatea cu minus, prețul, reducerea, cota și tipul TVA din sursă; legăturile CREDIT
/// rămân în ciornă până la validare. FS-FF ține minte factura corectată (ReversedInvoiceId), pentru partida F3.
/// </summary>
internal sealed class GenerateSupplierCreditNoteHandler(ISupplierInvoiceStore store, SupplierInvoiceBuilder builder, IDocumentLinkService links, PriceRebates rebates,
    AssetLineRegister register, IPrecisionService precision, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<GenerateSupplierCreditNote, SupplierInvoiceSaved>
{
    public async Task<SupplierInvoiceSaved> Handle(GenerateSupplierCreditNote request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        // Sursele înaintea numărului documentului furnizorului, ca la validare și la stornare (SP-16, R210).
        await links.LockSourcesAsync(request.Picks.Select(p => (p.SourceDocumentType, p.SourceDocumentId)), cancellationToken).ConfigureAwait(false);
        var rows = await store.GetSourceLinesAsync(companyId, request.Picks, cancellationToken).ConfigureAwait(false);
        if (rows.Count != request.Picks.Count)
        {
            throw new ErpException(ErpErrorKind.Validation, "PURCH_INVALID_REFERENCE", "O linie aleasă nu există în firma curentă.");
        }

        var first = rows[0];
        if (rows.Any(r => r.PartnerId != first.PartnerId || r.CurrencyCode.Trim() != first.CurrencyCode.Trim()))
        {
            throw InvoiceErrors.Conflict(InvoiceErrorCodes.CurrencyMismatch, "Nota de credit preia surse ale unui singur furnizor și într-o singură monedă.");
        }

        var partner = await builder.PartnerAsync(first.PartnerId, cancellationToken).ConfigureAwait(false);
        var percents = await store.GetVatPercentsAsync([.. rows.Select(r => r.VatRateId).Distinct()], cancellationToken).ConfigureAwait(false);
        var amounts = await precision.ResolveAsync(companyId, null, null, cancellationToken).ConfigureAwait(false);
        var drafts = rows.Select(r =>
        {
            var percent = percents[r.VatRateId];
            var kind = r.LineKind is { } k ? (InvoiceLineKind)k : r.IsStockable ? InvoiceLineKind.Goods : InvoiceLineKind.Service;
            var type = r.VatOperationType ?? SupplierInvoiceBuilder.ProposeVatType(partner, percent, kind == InvoiceLineKind.Service);
            return InvoiceLineQuantity.Taken(new InvoiceLineDraft(kind, r.ItemVariantId, r.UomId, r.UomFactor, 0m, r.UnitPrice, r.DiscountPct, r.VatRateId, percent, type,
                r.DeductiblePct ?? (type == "A-NOD" ? 0m : 100m), 0m, r.CostCenterId, r.ProjectId, r.SourceDocumentType, r.SourceDocumentId, r.SourceLineId, null),
                -r.PickQtyBase, amounts);
        }).ToList();

        // Facturile corectate de FS-FF: nota se contează din liniile ei (R210), deci ia de pe ele cursul și repartizarea pe centre de cost.
        var corrected = new Dictionary<long, SupplierInvoiceDetail>();
        foreach (var invoiceId in rows.Where(r => r.SourceDocumentType == PurchaseDocumentTypes.SupplierInvoice).Select(r => r.SourceDocumentId).Distinct())
        {
            corrected[invoiceId] = await store.GetAsync(companyId, invoiceId, cancellationToken).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
        }

        // Motivul și limitele pe cantitate (R210, livrarea 2); la „se refacturează” linia notei poartă, cu minus, TVA-ul și valoarea NIR-ului de pe linia facturii.
        var quantities = await store.GetCreditContextAsync(companyId, CreditNoteRules.Sources(rows.Select(r => ((string?)r.SourceDocumentType, (long?)r.SourceLineId))), null,
            cancellationToken).ConfigureAwait(false);
        drafts = [.. drafts.Select(d => CreditNoteRules.WithAssetLine(corrected.GetValueOrDefault(d.SourceDocumentId!.Value)?.Lines.FirstOrDefault(l => l.Id == d.SourceLineId)
            is { } line && d.KnownQtyBase == -line.QtyBase ? InvoiceLineQuantity.WholeInvoiceLine(d, line, amounts) : d, quantities))];
        var creditLines = rows.Zip(drafts, (r, d) => new CreditNoteLine(r.SourceDocumentType, r.SourceLineId, r.PickQtyBase, r.UnitPrice, r.DiscountPct, d.NonStockAssetKind))
            .ToList();
        var reason = CreditNoteRules.Check(request.Header.CreditReason, creditLines, quantities);
        await rebates.CheckQuantitiesAsync(reason, creditLines, quantities, null, cancellationToken).ConfigureAwait(false);
        await register.EnsureFreeAsync(CreditNoteRules.AssetLines(quantities), "faceți nota de credit", cancellationToken).ConfigureAwait(false);
        drafts = [.. drafts.Select(d => CreditNoteRules.WithReceiptAmounts(d, reason, quantities))];

        // Cu linii din facturi la cursuri diferite nota nu ar avea un singur curs.
        (decimal Rate, DateOnly? RateDate)? correctedRate = null;
        if (corrected.Count > 0 && first.CurrencyCode.Trim() != "RON")
        {
            if (rows.Any(r => r.ExchangeRate != first.ExchangeRate))
            {
                throw InvoiceErrors.Conflict(InvoiceErrorCodes.CurrencyMismatch, "Nota de credit în valută corectează facturi cu același curs; alegeți liniile unei singure facturi.");
            }

            var header = corrected[first.SourceDocumentId].Header;
            correctedRate = (header.ExchangeRate, header.ExchangeRateDate);
        }

        var save = await builder.BuildAsync(null, SupplierInvoiceKind.CreditNote, request.TransactionTypeId, partner, first.CurrencyCode.Trim(), request.Header, drafts, null,
            null, cancellationToken, correctedRate, corrected.Count > 0 ? corrected.Values.Any(i => i.Header.IsVatOnCollection) : null).ConfigureAwait(false);
        if (first.SourceDocumentType == PurchaseDocumentTypes.SupplierInvoice)
        {
            save = save with { ReversedInvoiceId = first.SourceDocumentId };
        }

        save = save with { CreditReason = reason };

        if (corrected.Count > 0)
        {
            var splits = new List<InvoiceSplitSave>();
            for (var i = 0; i < rows.Count; i++)
            {
                if (rows[i].SourceDocumentType != PurchaseDocumentTypes.SupplierInvoice)
                {
                    continue;
                }

                var given = CreditNoteRules.SplitsOf(corrected[rows[i].SourceDocumentId], rows[i].SourceLineId, save.Lines[i].NetAmount, amounts);
                splits.AddRange(InvoiceControlRules.Splits(save.Lines[i], given, save.ExchangeRate, amounts));
            }

            save = save with { Splits = splits };
        }

        var written = await store.SaveAsync(companyId, save, context.UserId, cancellationToken).ConfigureAwait(false);
        await links.ConsumeAsync(companyId, new DocumentRef(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.SupplierCreditNote, written.Id), request.TransactionTypeId,
            SupplierInvoiceBuilder.Links(save, written.LineIds), LinkState.Draft, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.SupplierInvoice", written.Id, new { CreditNote = true, save.PartnerId, save.SupplierDocNo, Lines = save.Lines.Count, save.NetAmountRon });
        return new SupplierInvoiceSaved(written.Id, written.RowVersion, []);
    }
}

internal sealed class CreateAdvanceInvoiceValidator : AbstractValidator<CreateAdvanceInvoice>
{
    public CreateAdvanceInvoiceValidator()
    {
        RuleFor(x => x.ItemVariantId).GreaterThan(0).WithMessage("Alegeți articolul de serviciu pentru avans.");
        RuleFor(x => x.NetAmount).GreaterThan(0m).When(x => x.NetAmount is not null).WithMessage("Avansul are o sumă pozitivă.");
        RuleFor(x => x.Header).SetValidator(new InvoiceHeaderValidator());
    }
}

/// <summary>
/// Factura de avans (A5 4.9): furnizorul și moneda din comanda trimisă sau confirmată, suma dată sau procentul de avans al comenzii aplicat valorii ei fără TVA, pe tranzacția
/// manuală implicită; linia de avans (LineKind 4) cu cota articolului. Comanda rămâne pe factură (AdvanceOrderId), pentru regularizare.
/// </summary>
internal sealed class CreateAdvanceInvoiceHandler(ISupplierInvoiceStore store, SupplierInvoiceBuilder builder, IPurchaseOrderStore orders, ITransactionTypeService transactions,
    IPrecisionService precision, ICurrentContext context, IAuditScope audit) : ICommandHandler<CreateAdvanceInvoice, SupplierInvoiceSaved>
{
    public async Task<SupplierInvoiceSaved> Handle(CreateAdvanceInvoice request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var amounts = await precision.ResolveAsync(companyId, null, null, cancellationToken).ConfigureAwait(false);
        var order = await orders.GetAsync(companyId, request.OrderId, cancellationToken).ConfigureAwait(false)
            ?? throw new ErpException(ErpErrorKind.NotFound, "PURCH_NOT_FOUND", "Comanda nu există.");
        if (order.Header.Status is not (PurchaseOrderStatus.Approved or PurchaseOrderStatus.Sent or PurchaseOrderStatus.Confirmed))
        {
            throw InvoiceErrors.Conflict("PURCH_INVOICE_NOT_EDITABLE", "Avansul se facturează pe o comandă aprobată, trimisă sau confirmată, încă neînchisă.");
        }

        var amount = request.NetAmount ?? PrecisionRounding.Amount(order.Header.NetAmount * order.Header.AdvancePct / 100m, amounts);
        if (amount <= 0m)
        {
            throw new ErpException(ErpErrorKind.Validation, "PURCH_INVALID_DATA", "Comanda nu are procent de avans; introduceți suma avansului.");
        }

        var transaction = await ManualTransactions.RequireAsync(transactions, companyId, null, PurchaseDocumentTypes.SupplierInvoice, cancellationToken).ConfigureAwait(false);
        var partner = await builder.PartnerAsync(order.Header.PartnerId, cancellationToken).ConfigureAwait(false);
        var data = await orders.LoadLineDataAsync(companyId, partner.PartnerId, [new OrderItemKey(request.ItemVariantId, null)], cancellationToken).ConfigureAwait(false);
        var item = data.Items.FirstOrDefault(i => i.ItemVariantId == request.ItemVariantId);
        if (item?.FactorToBase is not { } factor || item.IsStockable)
        {
            throw new ErpException(ErpErrorKind.Validation, "PURCH_INVALID_DATA", "Avansul se facturează pe un articol de serviciu.");
        }

        var vatRateId = request.VatRateId ?? item.VatRateId;
        var percent = (await store.GetVatPercentsAsync([vatRateId], cancellationToken).ConfigureAwait(false))[vatRateId];
        var type = SupplierInvoiceBuilder.ProposeVatType(partner, percent, true);
        var draft = new InvoiceLineDraft(InvoiceLineKind.AdvanceSettlement, request.ItemVariantId, item.UomId, factor, 1m, amount, 0m, vatRateId, percent, type,
            type == "A-NOD" ? 0m : 100m, 0m, request.Header.CostCenterId, request.Header.ProjectId, null, null, null, $"Avans comanda {order.Header.Number}");
        var save = await builder.BuildAsync(null, SupplierInvoiceKind.Advance, transaction.Id, partner, order.Header.CurrencyCode.Trim(), request.Header, [draft], null, null,
            cancellationToken).ConfigureAwait(false);
        var written = await store.SaveAsync(companyId, save with { AdvanceOrderId = order.Header.Id }, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.SupplierInvoice", written.Id, new { Advance = true, OrderId = order.Header.Id, NetAmount = amount });
        return new SupplierInvoiceSaved(written.Id, written.RowVersion, []);
    }
}

/// <summary>
/// Stornarea internă (A5 4.11): fără plăți alocate pe partidă (53413), un document FS cu liniile cu minus, în luna contabilă a facturii dacă e deschisă; legăturile facturii se
/// dezactivează (NIR-urile și comenzile redevin nefacturate), iar FacturaFurnizorValidata a stornării închide partida și inversează nota. La factura sosită înaintea
/// mărfii, NIR-urile făcute din ea redevin și ele nefacturate, cu TVA-ul lor pus pe 4428 prin TvaReceptieNefacturata (R218).
/// </summary>
internal sealed class ReverseSupplierInvoiceHandler(ISupplierInvoiceStore store, IPurchaseDocumentLock documents, SupplierInvoiceBuilder builder, IDocumentLinkService links,
    INumberSeriesService numbers, IPurchaseSettingsStore settingsStore, IOpenItemAllocationQuery allocations, SourceStateRefresher refresher, IEInvoiceInboxStore inbox,
    PriceRebates rebates, InvoiceCorrections corrections, AssetLineRegister register, IOutbox outbox, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<ReverseSupplierInvoice, SupplierInvoiceValidated>
{
    public async Task<SupplierInvoiceValidated> Handle(ReverseSupplierInvoice request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        // Factura (sau nota) și NIR-urile ei, blocate înaintea setărilor și a seriei, în aceeași ordine ca la validarea notei de credit și a returului (R210).
        await documents.LockAsync(companyId, PurchaseDocumentTypes.SupplierInvoice, request.Id, cancellationToken).ConfigureAwait(false);
        var invoice = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
        var h = invoice.Header;
        if (h.Status != SupplierInvoiceStatus.Validated || h.IsInternalReversal)
        {
            throw InvoiceErrors.Conflict("PURCH_INVOICE_NOT_EDITABLE", "Se stornează doar o factură validată, o singură dată.");
        }

        // Liniile de imobilizare preluate în registru (02.15 M2.4) sau rezervate de o ciornă: întâi se stornează intrarea (50046). Nota de credit pe bucăți se stornează și
        // după preluarea celorlalte: bucățile ei revin în coadă, cu valoarea lor. Excepție: linia cu o reducere de preț validată după nota pe bucăți, unde valoarea rămasă
        // s-ar împărți din nou la toate bucățile și o parte ar rămâne pe 231. Stornarea reducerii o verifică PriceRebates.ReverseAsync (R214).
        if (h.DocKind != SupplierInvoiceKind.CreditNote)
        {
            await register.EnsureNotTakenAsync(invoice.Lines.Select(l => new AssetLineRef(h.Id, l.Id, l.NonStockAssetKind, $"Linia {l.LineNumber} a facturii {h.Number}")),
                "stornați factura", cancellationToken).ConfigureAwait(false);
        }
        else if (h.CreditReason != CreditNoteReason.PriceRebate && invoice.Lines.Any(l => l.NonStockAssetKind > 0))
        {
            var credited = await store.GetCreditContextAsync(companyId, CreditNoteRules.Sources(invoice.Lines.Select(l => (l.SourceDocumentType, l.SourceLineId))), h.Id,
                cancellationToken).ConfigureAwait(false);
            await register.EnsureNotTakenAsync(CreditNoteRules.AssetLines(credited.Where(c => c.RebateAmount != 0m)), "stornați nota de credit", cancellationToken)
                .ConfigureAwait(false);
        }

        // Factura sosită înaintea mărfii (R218): NIR-urile făcute din ea se eliberează mai jos, deci nu pot fi în ciornă.
        var lineIds = invoice.Lines.Select(l => l.Id).ToList();
        if (h.DocKind == SupplierInvoiceKind.Invoice)
        {
            CreditNoteRules.EnsureReceiptsReleasable(await store.GetCreditContextAsync(companyId, [.. lineIds.Select(id => (PurchaseDocumentTypes.SupplierInvoice, id))], null,
                cancellationToken).ConfigureAwait(false), "stornați factura");
        }

        var accountingDate = await builder.AccountingDateAsync(h.AccountingDate, null, cancellationToken).ConfigureAwait(false);
        await settingsStore.EnsureAsync(companyId, context.UserId, cancellationToken).ConfigureAwait(false);
        var number = (await numbers.NextAsync(companyId, PurchaseDocumentTypes.SupplierCreditNote, accountingDate, cancellationToken).ConfigureAwait(false)).Formatted;
        // Procedura refuză stornarea cât factura are o notă de credit din ea validată (53421): refuzul vine înaintea celui de alocare,
        // fiindcă nota însăși e alocată pe factură și nu trebuie să depindă de alocarea din Finanțe.
        var reversalId = await store.ReverseAsync(companyId, h.Id, number, accountingDate, request.Reason?.Trim(), context.UserId, cancellationToken).ConfigureAwait(false);
        if (await allocations.GetAllocatedAmountAsync(companyId, FacturaFurnizorValidata.DocumentType, h.Id, cancellationToken).ConfigureAwait(false) != 0m)
        {
            throw InvoiceErrors.Conflict(InvoiceErrorCodes.ReversalHasPayments, "Factura are plăți alocate; desfaceți întâi alocarea în Finanțe.");
        }

        var own = new DocumentRef(PurchaseDocumentTypes.Module, InvoiceDocs.DocumentType(h.DocKind), h.Id);
        await links.DeactivateAsync(own, cancellationToken).ConfigureAwait(false);
        var received = h.DocKind == SupplierInvoiceKind.Invoice
            ? await store.GetReceiptLinksAsync(companyId, lineIds, null, cancellationToken).ConfigureAwait(false) : [];
        await ReceiptLinks.ReleaseAsync(links, received, new DocumentRef(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.SupplierCreditNote, reversalId), cancellationToken)
            .ConfigureAwait(false);

        // Stornarea notei „se refacturează” (R210): legăturile cu NIR-ul dezactivate de ea se reactivează, toate sau niciuna, cu disponibilul verificat sub blocarea
        // surselor; dacă NIR-ul a fost luat între timp de altă factură (ciornă sau validată) sau marfa lui a fost returnată, stornarea e refuzată (53426). La fel la
        // NIR-ul făcut din factură (R218): acolo sursa legăturii e factura, deci facturarea și stornarea NIR-ului se caută pe liniile lui.
        if (h is { DocKind: SupplierInvoiceKind.CreditNote, CreditReason: CreditNoteReason.ToBeReinvoiced })
        {
            var released = await store.GetReceiptLinksAsync(companyId, [.. invoice.Lines.Where(l => l.SourceDocumentType == PurchaseDocumentTypes.SupplierInvoice)
                .Select(l => l.SourceLineId!.Value)], h.Id, cancellationToken).ConfigureAwait(false);
            CreditNoteRules.EnsureNotReturned(await store.GetCreditContextAsync(companyId,
                CreditNoteRules.Sources(invoice.Lines.Select(l => (l.SourceDocumentType, l.SourceLineId))), h.Id, cancellationToken).ConfigureAwait(false), released);
            var reinvoiced = released.Count == 0 ? []
                : await store.GetReceiptLineInvoicesAsync(companyId, [.. released.Select(r => r.ReceiptLineId)], [], cancellationToken).ConfigureAwait(false);
            if (reinvoiced.Count > 0 || released.Any(r => r.IsReversed))
            {
                throw CreditNoteRules.ReceiptReinvoiced(reinvoiced);
            }

            var shortfalls = await links.CheckReactivationAsync(own, cancellationToken).ConfigureAwait(false);
            if (shortfalls.Any(s => s.Line.DocumentType == PurchaseDocumentTypes.SupplierInvoice))
            {
                throw CreditNoteRules.ReceiptOverInvoice();
            }

            if (shortfalls.Count > 0)
            {
                var corrected = invoice.Lines.Where(l => l.SourceDocumentType == PurchaseDocumentTypes.SupplierInvoice).Select(l => l.SourceDocumentId!.Value).Distinct().ToList();
                throw CreditNoteRules.ReceiptReinvoiced(await store.GetReceiptLineInvoicesAsync(companyId, [.. shortfalls.Select(s => s.Line.LineId!.Value)], corrected,
                    cancellationToken).ConfigureAwait(false));
            }

            await links.ReactivateAsync(own, cancellationToken).ConfigureAwait(false);
        }

        // Stornarea notei de reducere de preț (R212): corecția de cost se întoarce prin altă CA, cu sumele opuse, pe aceleași intrări.
        if (h is { DocKind: SupplierInvoiceKind.CreditNote, CreditReason: CreditNoteReason.PriceRebate })
        {
            await rebates.ReverseAsync(invoice, reversalId, accountingDate, cancellationToken).ConfigureAwait(false);
        }
        else if (h.DocKind == SupplierInvoiceKind.Invoice)
        {
            // Corecțiile făcute de factură pentru diferențele față de NIR se întorc odată cu ea (R217).
            await corrections.ReverseInvoiceAsync(invoice, reversalId, accountingDate, cancellationToken).ConfigureAwait(false);
        }
        else if (h is { DocKind: SupplierInvoiceKind.CreditNote, CreditReason: CreditNoteReason.ToBeReinvoiced })
        {
            await corrections.RestoreAsync(invoice, reversalId, accountingDate, cancellationToken).ConfigureAwait(false);
        }

        var sources = invoice.Lines.Where(l => l.SourceDocumentType is not null).Select(l => (l.SourceDocumentType!, l.SourceDocumentId!.Value)).Distinct().ToList();
        await refresher.RefreshAsync(sources, null, cancellationToken).ConfigureAwait(false);
        await inbox.ReopenForInvoiceAsync(companyId, h.Id, context.UserId, cancellationToken).ConfigureAwait(false);

        var reversal = await store.GetAsync(companyId, reversalId, cancellationToken).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
        await outbox.EnqueueAsync(SupplierInvoiceRules.ToEvent(reversal, number, companyId, context.CorrelationId, stockEnabled: rebates.StockEnabled), cancellationToken)
            .ConfigureAwait(false);
        if (SupplierInvoiceRules.AssetPriceDifferences(reversal, number, companyId, context.CorrelationId) is { } differences)
        {
            await outbox.EnqueueAsync(differences, cancellationToken).ConfigureAwait(false);
        }

        // Stornarea inversează nota facturii, care a dedus TVA-ul direct; marfa primită e acum nefacturată, deci TVA-ul NIR-ului trece pe 4428 (R218). Nu înaintea datei
        // contabile a NIR-ului: stornarea o ia pe cea a facturii, iar până la NIR marfa nu e nici în stoc, nici „recepționată și nefacturată”.
        foreach (var receipt in received.GroupBy(r => r.ReceiptId))
        {
            var first = receipt.First();
            if (GoodsReceiptRules.UninvoicedVat(receipt.Key, first.ReceiptNumber!, first.PartnerId,
                first.AccountingDate > accountingDate ? first.AccountingDate : accountingDate, receipt.Select(r => (r.ReceiptLineId, r.VatAmountRon)), companyId,
                context.CorrelationId) is { } uninvoiced)
            {
                await outbox.EnqueueAsync(uninvoiced, cancellationToken).ConfigureAwait(false);
            }
        }

        audit.Describe("Purch.SupplierInvoice", h.Id, new { Reversed = true, ReversalId = reversalId, Number = number, request.Reason });
        return new SupplierInvoiceValidated(reversalId, number, reversal.Header.TotalAmountRon, null, [], reversal.Header.RowVersion);
    }
}
