using System.Globalization;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Application.Invoices;

/// <summary>
/// „Nu e imobilizare” (02.15 M2 3.3, pasul M2.4), cerut de Mijloace fixe din coada „Imobilizări de preluat”: linia de mijloc fix a facturii validate, încă nepreluată
/// (50046 dacă are legături ASSET_IN în ciornă sau active) și fără notă de credit (53431, R214), trece pe cheltuială, cu motivul. Nota „6xx = 231.PRL” (ImobilizareReincadrata) are valoarea pusă de factură pe
/// 231.PRL, în luna deschisă a zilei. Linia de investiție în curs (NonStockAssetKind 2, legăturile CIP_IN) trece la fel pe cheltuială, din 231.INV, cu proiectul (M2.5).
/// </summary>
public sealed class AssetPurchaseLineRelease(ISupplierInvoiceStore store, SupplierInvoiceBuilder builder, AssetLineRegister register, IOutbox outbox,
    ICurrentContext context, TimeProvider time) : IAssetPurchaseLineRelease
{
    public async Task ReleaseAsync(long invoiceId, long lineId, string reason, CancellationToken ct)
    {
        var invoice = await store.GetAsync(context.CompanyId, invoiceId, ct).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
        var h = invoice.Header;
        var line = invoice.Lines.FirstOrDefault(l => l.Id == lineId);
        if (h.Status != SupplierInvoiceStatus.Validated || h.DocKind != SupplierInvoiceKind.Invoice || h.IsInternalReversal || line is not { NonStockAssetKind: 1 or 2 })
        {
            throw InvoiceErrors.Conflict(InvoiceErrorCodes.AssetLineNotPending, "Linia nu este o linie de imobilizare de preluat a unei facturi validate.");
        }

        await register.EnsureFreeAsync([new AssetLineRef(h.Id, line.Id, line.NonStockAssetKind, $"Linia {line.LineNumber} a facturii {h.Number}")],
            "treceți linia pe cheltuială", ct).ConfigureAwait(false);
        var date = await builder.AccountingDateAsync(OrderDays.Today(time), null, ct).ConfigureAwait(false);
        await store.ReleaseAssetLineAsync(context.CompanyId, h.Id, lineId, reason, context.UserId, ct).ConfigureAwait(false);

        var (_, ron) = SupplierInvoiceRules.CapitalizedValue(line);
        var number = h.Number ?? h.SupplierDocNo;
        AccountingComponent Component(string name) => new(name, ron, ron)
        {
            PartnerId = h.PartnerId, ItemId = line.ItemId, CostCenterId = line.CostCenterId ?? h.CostCenterId, ProjectId = line.ProjectId ?? h.ProjectId,
            SourceLineRef = line.Id.ToString(CultureInfo.InvariantCulture),
        };
        var payload = ron == 0m
            ? null
            : new AccountingPayload(ImobilizareReincadrata.DocumentType, number, date, date, "RON", 1m, ["Supplier"],
                [Component("Net"), Component(line.NonStockAssetKind == 2 ? "CipPending" : "AssetPending")])
            {
                SourceModule = "Purchasing", DocumentId = line.Id, PartnerId = h.PartnerId,
            };
        await outbox.EnqueueAsync(new ImobilizareReincadrata(h.Id, line.Id, number, h.PartnerId, reason)
        {
            Accounting = payload, CompanyId = context.CompanyId, CorrelationId = context.CorrelationId,
        }, ct).ConfigureAwait(false);
    }
}
