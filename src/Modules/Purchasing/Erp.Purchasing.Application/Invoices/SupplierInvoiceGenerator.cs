using Erp.Core.Contracts;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Application.Invoices;

/// <summary>
/// Ce scrie furnizorul în e-Factura pentru o linie din sursă: cantitatea și prețul pe unitatea de bază, valoarea și TVA-ul. Înlocuiesc cantitatea, prețul și cota sursei.
/// Centrul de cost și proiectul sunt ale regulii pe denumire și se pun numai când sursa nu le are (A1 4.3, R312).
/// </summary>
public sealed record InvoiceLineOverride(decimal QtyBase, decimal NetPricePerBase, decimal NetAmount, EInvoiceLineVat Vat, int? CostCenterId = null, int? ProjectId = null);

/// <summary>
/// Generarea facturii din surse (A5 4.2, 4.3), comună asistentului (GenerateSupplierInvoice) și inbox-ului e-Factura (A5 4.1 pasul 6): liniile NIR-urilor și comenzilor alese,
/// eventual cu cantitatea și prețul furnizorului, liniile fără sursă date de apelant, regularizarea avansurilor comenzilor (4.9), legăturile INVOICE în ciornă și potrivirea.
/// Rulează în tranzacția comenzii care o cheamă (fără comenzi MediatR imbricate).
/// </summary>
public sealed class SupplierInvoiceGenerator(ISupplierInvoiceStore store, SupplierInvoiceBuilder builder, IDocumentLinkService links, InvoiceMatching matching,
    InvoiceTradeService trade, IPrecisionService precision, ICurrentContext context)
{
    /// <param name="overrides">Pe poziția fiecărei alegeri, cantitatea, prețul, valoarea și TVA-ul furnizorului (null: ale sursei).</param>
    /// <param name="partner">Furnizorul, când nu se alege nicio sursă.</param>
    /// <param name="currency">Moneda, când nu se alege nicio sursă.</param>
    /// <param name="manualLines">Liniile fără sursă (tranzacția trebuie să le permită).</param>
    public async Task<SupplierInvoiceSaved> GenerateAsync(int transactionTypeId, IReadOnlyList<GenerationPick> picks, InvoiceHeaderInput header,
        IReadOnlyList<InvoiceLineOverride?>? overrides, InvoicePartnerData? partner, string? currency, IReadOnlyList<InvoiceLineDraft>? manualLines, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(picks);
        var companyId = context.CompanyId;
        // Sursele înaintea numărului documentului furnizorului (verificat unic la salvare, cu blocarea numărului vecin), ca la validare și la stornare (SP-16, R210).
        await links.LockSourcesAsync(picks.Select(p => (p.SourceDocumentType, p.SourceDocumentId)), ct).ConfigureAwait(false);
        var amounts = await precision.ResolveAsync(companyId, null, null, ct).ConfigureAwait(false);
        var rows = picks.Count == 0 ? [] : await store.GetSourceLinesAsync(companyId, picks, ct).ConfigureAwait(false);
        if (rows.Count != picks.Count)
        {
            throw new ErpException(ErpErrorKind.Validation, "PURCH_INVALID_REFERENCE", "O linie aleasă nu există în firma curentă.");
        }

        if (rows.Count > 0)
        {
            var first = rows[0];
            if (rows.Any(r => r.PartnerId != first.PartnerId || r.CurrencyCode.Trim() != first.CurrencyCode.Trim())
                || (partner is not null && partner.PartnerId != first.PartnerId) || (currency is not null && currency != first.CurrencyCode.Trim()))
            {
                throw InvoiceErrors.Conflict(InvoiceErrorCodes.CurrencyMismatch, "Factura preia surse ale unui singur furnizor și într-o singură monedă.");
            }

            partner ??= await builder.PartnerAsync(first.PartnerId, ct).ConfigureAwait(false);
            currency = first.CurrencyCode.Trim();
        }

        if (partner is null || currency is null)
        {
            throw new ErpException(ErpErrorKind.Validation, "PURCH_INVALID_DATA", "Factura fără surse cere furnizorul și moneda.");
        }

        var vatPercents = await store.GetVatPercentsAsync([.. rows.Select(r => r.VatRateId).Distinct()], ct).ConfigureAwait(false);
        var drafts = rows.Select((r, i) =>
        {
            var service = !r.IsStockable;
            var percent = vatPercents[r.VatRateId];
            var fromReceipt = r.SourceDocumentType == PurchaseDocumentTypes.GoodsReceipt && !r.AlreadyInvoicedAtReceipt;
            var given = overrides is not null && i < overrides.Count ? overrides[i] : null;
            var vat = given?.Vat.For(partner, r.VatRateId, percent, service)
                ?? new InvoiceLineVat(r.VatRateId, percent, SupplierInvoiceBuilder.ProposeVatType(partner, percent, service));
            var qtyBase = given?.QtyBase ?? r.PickQtyBase;
            // Mijlocul fix recepționat înaintea facturii (02.15 M2.4b): linia facturii rămâne de imobilizare și ține minte netul NIR-ului facturat (închiderea lui 408).
            var asset = r.SourceDocumentType == PurchaseDocumentTypes.GoodsReceipt && r.NonStockAssetKind == 1 ? (byte)1 : (byte)0;
            var receiptNet = asset == 1 ? PrecisionRounding.Amount(r.ReceiptNetPerBaseRon * Math.Min(qtyBase, r.PickQtyBase), amounts) : 0m;
            var taken = InvoiceLineQuantity.Taken(new InvoiceLineDraft(service ? InvoiceLineKind.Service : InvoiceLineKind.Goods, r.ItemVariantId, r.UomId, r.UomFactor, 0m,
                given is null ? r.UnitPrice : given.NetPricePerBase * r.UomFactor, given is null ? r.DiscountPct : 0m, vat.VatRateId, vat.Percent,
                vat.OperationType, vat.OperationType == "A-NOD" ? 0m : 100m,
                fromReceipt ? PrecisionRounding.Amount(r.ReceiptVatPerBaseRon * Math.Min(qtyBase, r.PickQtyBase), amounts) : 0m, r.CostCenterId ?? given?.CostCenterId,
                r.ProjectId ?? given?.ProjectId, r.SourceDocumentType, r.SourceDocumentId, r.SourceLineId, null, NonStockAssetKind: asset, ReceiptNetAmountRon: receiptNet), qtyBase, amounts);
            return given?.NetAmount is { } net ? taken with { KnownNetAmount = net } : taken;
        }).ToList();
        drafts.AddRange(manualLines ?? []);

        var save = await builder.BuildAsync(null, SupplierInvoiceKind.Invoice, transactionTypeId, partner, currency, header, drafts, null, null, ct).ConfigureAwait(false);
        var written = await store.SaveAsync(companyId, save, context.UserId, ct).ConfigureAwait(false);

        // Regularizarea avansurilor (A5 4.9): avansurile validate ale comenzilor din spatele liniilor, încă neregularizate, în moneda facturii; fiecare linie (cantitate −1)
        // ia restul avansului, fără să treacă de valoarea liniilor de marfă și servicii.
        var advances = (await store.GetOpenAdvancesAsync(companyId, written.Id, ct).ConfigureAwait(false))
            .Where(a => a.RemainingNet > 0m && string.Equals(a.CurrencyCode.Trim(), save.CurrencyCode, StringComparison.Ordinal)).ToList();
        if (advances.Count > 0)
        {
            var advancePercents = await store.GetVatPercentsAsync([.. advances.Select(a => a.VatRateId).Distinct()], ct).ConfigureAwait(false);
            var room = save.NetAmount;
            foreach (var a in advances)
            {
                var amount = Math.Min(a.RemainingNet, room);
                if (amount <= 0m)
                {
                    break;
                }

                drafts.Add(new InvoiceLineDraft(InvoiceLineKind.AdvanceSettlement, a.ItemVariantId, a.UomId, 1m, -1m, amount, 0m, a.VatRateId, advancePercents[a.VatRateId],
                    a.VatOperationType, 100m, 0m, null, null, null, null, null, $"Regularizare avans {a.Number}", a.AdvanceInvoiceId));
                room -= amount;
            }

            save = await builder.BuildAsync(written.Id, SupplierInvoiceKind.Invoice, transactionTypeId, partner, currency, header, drafts, null, written.RowVersion, ct)
                .ConfigureAwait(false);
            written = await store.SaveAsync(companyId, save, context.UserId, ct).ConfigureAwait(false);
        }

        var requests = SupplierInvoiceBuilder.Links(save, written.LineIds, await store.GetMatchDataAsync(companyId, written.Id, ct).ConfigureAwait(false));
        if (requests.Count > 0)
        {
            await links.ConsumeAsync(companyId, new DocumentRef(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.SupplierInvoice, written.Id), transactionTypeId, requests,
                LinkState.Draft, ct).ConfigureAwait(false);
        }

        // Datele de comerț exterior ale furnizorului din afara României (A6 4.1, 4.1.1): propuse, cu verificarea VIES și exigibilitatea.
        await trade.EnsureAsync(written.Id, partner.PartnerId, ct).ConfigureAwait(false);
        var detail = await store.GetAsync(companyId, written.Id, ct).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
        var (outcomes, _, _, rowVersion) = await matching.RunAsync(detail, ct).ConfigureAwait(false);
        return new SupplierInvoiceSaved(written.Id, rowVersion ?? detail.Header.RowVersion, InvoiceMatching.Warnings(outcomes));
    }
}
