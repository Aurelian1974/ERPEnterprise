using Erp.Core.Contracts;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Application.Invoices;

/// <summary>Liniile din cerere, gata de calcul, în ordinea ei; <c>ItemIds</c> = articolul fiecărei variante de pe liniile noi.</summary>
public sealed record InvoiceDrafts(IReadOnlyList<InvoiceLineDraft> Lines, IReadOnlyDictionary<int, int> ItemIds);

/// <summary>
/// Liniile facturii din cerere, completate din ciorna salvată sau din articol (UM-ul, factorul, felul, cota) și cu tipul de operațiune TVA (A5 4.7). Comune salvării și
/// previzualizării (R315), ca totalurile arătate înainte de salvare să fie cele salvate.
/// </summary>
public sealed class InvoiceLineDrafter(ISupplierInvoiceStore store, SupplierInvoiceBuilder builder, IPurchaseOrderStore orders, IPrecisionService precision, ICurrentContext context)
{
    /// <summary>Furnizorul și moneda: cele din cerere; ciorna cu linii din surse le păstrează pe ale ei. Fără monedă: cea din condițiile furnizorului, altfel RON.</summary>
    public async Task<(InvoicePartnerData Partner, string Currency)> PartyAsync(SupplierInvoiceDetail? existing, int partnerId, string? currencyCode, CancellationToken ct)
    {
        var sourced = existing?.Lines.Any(l => l.SourceLineId is not null) == true;
        var partner = await builder.PartnerAsync(sourced ? existing!.Header.PartnerId : partnerId, ct).ConfigureAwait(false);
        return (partner, (sourced ? existing!.Header.CurrencyCode : currencyCode ?? partner.TermsCurrencyCode ?? "RON").Trim().ToUpperInvariant());
    }

    public async Task<InvoiceDrafts> BuildAsync(SupplierInvoiceDetail? existing, SupplierInvoiceKind kind, InvoicePartnerData partner, int? costCenterId, int? projectId,
        IReadOnlyList<SupplierInvoiceLineInput> lines, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(partner);
        ArgumentNullException.ThrowIfNull(lines);
        var amounts = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        var fresh = lines.Where(l => l.Id is null).Select(l => new OrderItemKey(l.ItemVariantId, l.UomId)).Distinct().ToList();
        // Pe articol și UM-ul cerut: aceeași variantă poate sta pe două linii, în unități diferite (R308).
        var items = fresh.Count == 0 ? []
            : (await orders.LoadLineDataAsync(context.CompanyId, partner.PartnerId, fresh, ct).ConfigureAwait(false)).Items
                .ToDictionary(i => new OrderItemKey(i.ItemVariantId, i.RequestedUomId));
        var percents = await store.GetVatPercentsAsync([.. lines.Where(l => l.VatRateId is not null).Select(l => l.VatRateId!.Value)
            .Concat(existing?.Lines.Select(l => l.VatRateId) ?? []).Concat(items.Values.Select(i => i.VatRateId)).Distinct()], ct).ConfigureAwait(false);
        decimal Percent(int vatRateId) => percents.TryGetValue(vatRateId, out var percent) ? percent
            : throw new ErpException(ErpErrorKind.Validation, "PURCH_INVALID_REFERENCE", "O linie are o cotă de TVA inexistentă.");
        // Gol = ce era; 0 = fără centru de cost sau proiect.
        static int? Target(int? given, int? kept) => given is 0 ? null : given ?? kept;
        // Nota de credit are cantitățile cu minus (A5 4.11), oricum ar fi introduse.
        decimal Signed(decimal qty) => kind == SupplierInvoiceKind.CreditNote ? -Math.Abs(qty) : qty;
        // Liniile cu taxare inversă internă scoase din ciornă: linia pusă în locul uneia (alt articol sau altă UM) îi poate ține tipul, fără dreptul de a-l schimba.
        var replaceable = existing?.Lines.Count(l => l.VatOperationType == "A-AE" && lines.All(x => x.Id != l.Id)) ?? 0;
        var drafts = new List<InvoiceLineDraft>();
        foreach (var input in lines)
        {
            InvoiceLineDraft draft;
            if (input.Id is { } lineId)
            {
                var line = existing?.Lines.FirstOrDefault(l => l.Id == lineId)
                    ?? throw new ErpException(ErpErrorKind.Validation, "PURCH_INVALID_REFERENCE", "O linie a facturii nu mai există; reîncărcați factura.");
                var vatRateId = input.VatRateId ?? line.VatRateId;
                // Linia nemodificată își păstrează cantitatea de bază și valoarea (R219).
                draft = InvoiceLineQuantity.Saved(new InvoiceLineDraft(line.LineKind, line.ItemVariantId, line.UomId, line.UomFactor, Signed(input.Qty), input.UnitPrice,
                    input.DiscountPct ?? line.DiscountPct, vatRateId, Percent(vatRateId), line.VatOperationType, input.DeductiblePct ?? line.DeductiblePct, 0m,
                    Target(input.CostCenterId, line.CostCenterId), Target(input.ProjectId, line.ProjectId), line.SourceDocumentType, line.SourceDocumentId, line.SourceLineId,
                    input.Notes?.Trim(), line.AdvanceInvoiceId, input.NonStockAssetKind ?? line.NonStockAssetKind), line);
                var qtyBase = draft.QtyBase(amounts);
                draft = draft with
                {
                    ReceiptVatAmountRon = line.QtyBase == 0m ? 0m : PrecisionRounding.Amount(line.ReceiptVatAmountRon * Math.Min(qtyBase, line.QtyBase) / line.QtyBase, amounts),
                    ReceiptNetAmountRon = line.QtyBase == 0m ? 0m : PrecisionRounding.Amount(line.ReceiptNetAmountRon * Math.Min(qtyBase, line.QtyBase) / line.QtyBase, amounts),
                };
            }
            else
            {
                if (items.GetValueOrDefault(new OrderItemKey(input.ItemVariantId, input.UomId)) is not { FactorToBase: > 0m and { } factor } item)
                {
                    throw new ErpException(ErpErrorKind.Validation, "PURCH_UOM_NOT_IN_ITEM_SET", "O linie are o unitate de măsură care nu face parte din setul articolului.");
                }

                var vatRateId = input.VatRateId ?? item.VatRateId;
                draft = new InvoiceLineDraft(Settings.ItemLineKinds.Propose(item.IsStockable, item.InvoiceLineKind, Percent(vatRateId)), input.ItemVariantId, item.UomId, factor,
                    Signed(input.Qty), input.UnitPrice, input.DiscountPct ?? 0m, vatRateId, Percent(vatRateId), string.Empty, input.DeductiblePct ?? 100m, 0m,
                    Target(input.CostCenterId, costCenterId), Target(input.ProjectId, projectId), null, null, null, input.Notes?.Trim(), NonStockAssetKind: input.NonStockAssetKind ?? 0);
            }

            // Tipul de operațiune TVA: propus după furnizor și cotă; altul cere dreptul Purch.Invoice.EditVat (53418). Taxarea inversă internă nu se vede din cotă, deci
            // linia care o are deja (din e-Factura, R303) o păstrează.
            var before = existing?.Lines.FirstOrDefault(l => l.Id == input.Id);
            var given = string.IsNullOrWhiteSpace(input.VatOperationType) ? null : input.VatOperationType.Trim().ToUpperInvariant();
            var reverse = before?.VatOperationType == "A-AE" || (input.Id is null && given == "A-AE" && replaceable-- > 0);
            var proposed = SupplierInvoiceBuilder.ProposeVatType(partner, draft.VatPercent, Settings.ItemLineKinds.IsService(draft.LineKind), reverse);
            var chosen = given ?? proposed;
            // Nota pe linia de imobilizare ia mai jos TVA-ul facturii, deci tipul din cerere nu schimbă nimic și nu cere dreptul. Felul e cel salvat, luat de pe linia
            // facturii (WithAssetLine), nu cel din cerere: altfel o linie obișnuită ar ocoli dreptul numindu-se imobilizare.
            var fromAsset = before is { NonStockAssetKind: > 0, SourceDocumentType: PurchaseDocumentTypes.SupplierInvoice };
            if (!fromAsset && chosen != proposed && !context.HasPermission(PurchasingPermissions.InvoiceEditVat))
            {
                throw new ErpException(ErpErrorKind.Forbidden, InvoiceErrorCodes.VatTypeLocked, "Schimbarea tipului de operațiune TVA cere dreptul Purch.Invoice.EditVat.");
            }

            // Ciorna trecută de la un furnizor inactiv ANAF la altul își recapătă deducerea: 0 venea din tipul A-NOD, nu de la cineva. Nota o ține pe a facturii.
            var regained = kind == SupplierInvoiceKind.Invoice && chosen != "A-NOD" && before is { VatOperationType: "A-NOD", DeductiblePct: 0m };
            drafts.Add(draft with
            {
                VatOperationType = chosen,
                DeductiblePct = input.DeductiblePct ?? (chosen == "A-NOD" ? 0m : regained ? 100m : draft.DeductiblePct),
            });
        }

        return new InvoiceDrafts(drafts, items.Values.DistinctBy(i => i.ItemVariantId).ToDictionary(i => i.ItemVariantId, i => i.ItemId));
    }
}
