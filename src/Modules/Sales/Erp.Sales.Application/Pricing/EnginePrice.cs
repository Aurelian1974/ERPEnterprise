using Erp.Core.Contracts;
using Erp.Sales.Contracts;

namespace Erp.Sales.Application.Pricing;

/// <summary>
/// Pretul unitar pe care il pastreaza documentul din rezultatul motorului (V2 3.7, pasul 6): discounturile de nivel document se repartizeaza proportional pe
/// linii si intra in pretul unitar al liniei, inaintea discountului ei manual; randul discountului ramane pe antet (sales.DocumentLineDiscount).
/// </summary>
public static class EnginePrice
{
    /// <summary>Linia are un pret de la motor: reguli pe linie sau o parte dintr-un discount pe document.</summary>
    public static bool HasRules(PricedLineDto line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.ListPrice is not null && (line.Discounts.Any(d => !d.IsManual) || line.HeaderDiscountAmount > 0m);
    }

    public static decimal? UnitPrice(PricedLineDto line, decimal manualDiscountPct, int priceDecimals, MidpointRounding rounding)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (line.UnitPrice is not { } unit || line.HeaderDiscountAmount <= 0m || line.Qty is not > 0m)
        {
            return line.UnitPrice;
        }

        var factor = 1m - (manualDiscountPct / 100m);
        return factor <= 0m ? unit : Math.Max(0m, PrecisionRounding.Round(unit - (line.HeaderDiscountAmount / (line.Qty.Value * factor)), priceDecimals, rounding));
    }
}
