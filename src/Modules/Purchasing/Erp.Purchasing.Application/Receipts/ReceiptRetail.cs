using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Application.Receipts;

/// <summary>
/// O linie a NIR-ului într-o gestiune la preț cu amănuntul (A4 4.8, decizia 11): prețul de vânzare cu TVA din lista gestiunii, valoarea la amănunt, TVA-ul inclus și adaosul
/// față de cost, în lei și în procente. Fără preț în listă linia e marcată (validarea o refuză, Stocuri 54008).
/// </summary>
public sealed record ReceiptRetailLineDto(long LineId, decimal? RetailPrice, decimal RetailAmount, decimal RetailVatAmount, decimal Markup, decimal? MarkupPct, bool MissingPrice);

/// <summary>Vederea la amănunt a NIR-ului: doar pentru gestiunile la preț cu amănuntul (altfel goală), cu totalurile formularului NIR pentru unitățile de desfacere.</summary>
public sealed record ReceiptRetailView(bool IsRetail, IReadOnlyList<ReceiptRetailLineDto> Lines, decimal RetailAmount, decimal RetailVatAmount, decimal Markup,
    decimal? MarkupPct);

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReceiptView)]
public sealed record GetReceiptRetailView(long Id) : IQuery<ReceiptRetailView>;

public static class ReceiptRetailRules
{
    public const string NegativeMarkup = "PURCH_RECEIPT_NEGATIVE_MARKUP";

    /// <summary>
    /// Valorile la amănunt ale liniilor acceptate (aceleași formule ca Stocurile la înregistrare; Stocurile rotunjesc fix, cu jumătatea departe de zero, în inv.usp_StockMovement_Post, până la R112, deci la altă
    /// politică vederea poate diferi cu un ban): valoarea = cantitatea de bază × prețul cu TVA, rotunjită cu precizia firmei; TVA-ul
    /// inclus = valoarea × cota / (100 + cota); adaosul = valoarea − TVA − costul (valoarea netă în lei a liniei).
    /// </summary>
    public static ReceiptRetailView Compute(GoodsReceiptDetail receipt, IReadOnlyDictionary<int, decimal> prices, PrecisionInfo amounts)
    {
        var lines = receipt.Lines.Where(l => l.AcceptedQty > 0m && !l.IsReversed && l.IsStockable).Select(l =>
        {
            if (!prices.TryGetValue(l.ItemVariantId, out var price))
            {
                return new ReceiptRetailLineDto(l.Id, null, 0m, 0m, 0m, null, true);
            }

            var amount = PrecisionRounding.Amount(l.AcceptedQtyBase * price, amounts);
            var vat = PrecisionRounding.Amount(amount * l.VatPercent / (100m + l.VatPercent), amounts);
            var markup = amount - vat - l.NetAmountRon;
            return new ReceiptRetailLineDto(l.Id, price, amount, vat, markup, Pct(markup, l.NetAmountRon), false);
        }).ToList();
        var cost = receipt.Lines.Where(l => lines.Any(x => x.LineId == l.Id && !x.MissingPrice)).Sum(l => l.NetAmountRon);
        var total = lines.Sum(l => l.Markup);
        return new ReceiptRetailView(true, lines, lines.Sum(l => l.RetailAmount), lines.Sum(l => l.RetailVatAmount), total, Pct(total, cost));
    }

    private static decimal? Pct(decimal markup, decimal cost) => cost == 0m ? null : Indicator.Round(markup * 100m / cost, 2);
}

/// <summary>Citește prețurile la data recepției; fără Stocuri (cititorul lipsește) sau într-o gestiune la cost, vederea e goală.</summary>
public sealed class ReceiptRetailService(IWarehouseLookup warehouses, IEnumerable<IRetailPriceReader> readers, IPrecisionService precision,
    ICurrentContext context)
{
    public async Task<ReceiptRetailView> ComputeAsync(GoodsReceiptDetail receipt, CancellationToken ct)
    {
        var reader = readers.FirstOrDefault();
        var warehouse = await warehouses.GetAsync(receipt.Header.WarehouseId, ct).ConfigureAwait(false);
        if (reader is null || warehouse is null || warehouse.ValuationBasis != ValuationBasis.RetailPrice)
        {
            return new ReceiptRetailView(false, [], 0m, 0m, 0m, null);
        }

        var prices = await reader.GetPricesAsync(warehouse.Id, [.. receipt.Lines.Select(l => l.ItemVariantId).Distinct()], receipt.Header.ReceiptDate, ct).ConfigureAwait(false);
        var amounts = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        return ReceiptRetailRules.Compute(receipt, prices, amounts);
    }
}

internal sealed class GetReceiptRetailViewHandler(IGoodsReceiptStore store, ReceiptWarehouseAccess access, ReceiptRetailService retail, ICurrentContext context)
    : IQueryHandler<GetReceiptRetailView, ReceiptRetailView>
{
    public async Task<ReceiptRetailView> Handle(GetReceiptRetailView request, CancellationToken cancellationToken)
    {
        var detail = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw ReceiptErrors.NotFound();
        await access.EnsureAsync(detail.Header.WarehouseId, ReceiptErrors.NotFound, cancellationToken).ConfigureAwait(false);
        return await retail.ComputeAsync(detail, cancellationToken).ConfigureAwait(false);
    }
}
