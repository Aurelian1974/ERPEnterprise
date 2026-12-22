using Erp.Core.Contracts;

namespace Erp.Purchasing.Application.Invoices;

/// <summary>Rezultatul potrivirii pe linie (A5 3.3): 1 OK, 2 în toleranță, 3 diferență de cantitate, 4 diferență de preț, 5 fără recepție, 6 fără comandă.</summary>
public enum InvoiceMatchResult : byte
{
    Ok = 1,
    WithinTolerance = 2,
    QuantityDifference = 3,
    PriceDifference = 4,
    NotReceived = 5,
    NoOrder = 6,
}

/// <summary>Decizia pe o diferență (A5 4.4): acceptată, notă de credit cerută, corectată prin alt document.</summary>
public enum MatchDecision : byte
{
    Accepted = 1,
    CreditNoteRequested = 2,
    CorrectedByDocument = 3,
}

/// <summary>Starea potrivirii pe antet (A5 3.2): 0 fără surse, 1 potrivită, 2 diferențe în toleranță, 3 diferențe de decis, 4 diferențe decise.</summary>
public enum InvoiceMatchStatus : byte
{
    NoSources = 0,
    Matched = 1,
    WithinTolerance = 2,
    Undecided = 3,
    Decided = 4,
}

/// <summary>
/// O linie de factură de potrivit: cantitatea și prețul net unitar facturate, iar pentru linia din NIR prețul net al NIR-ului și cantitatea lui încă nefacturată
/// (fără această factură), pentru linia din comandă prețul comenzii.
/// </summary>
public sealed record MatchInput(long LineId, InvoiceLineKind Kind, string? SourceDocumentType, decimal QtyBase, decimal InvoiceNetUnitPrice, decimal ExchangeRate,
    decimal? ReceiptNetUnitPrice, decimal? ReceiptOpenQtyBase, decimal? OrderNetUnitPrice, long? ReceiptLineId, long? OrderLineId);

/// <summary>Rezultatul potrivirii unei linii, cu diferențele în lei.</summary>
public sealed record MatchOutcome(long LineId, long? ReceiptLineId, long? OrderLineId, decimal MatchedQty, decimal? OrderPrice, decimal? ReceiptPrice, decimal InvoicePrice,
    decimal QtyDiff, decimal PriceDiffAmountRon, InvoiceMatchResult Result);

/// <summary>
/// Potrivirea comandă–NIR–factură (A5 4.4, decizia 3), logică pură: cantitatea facturată față de cea recepționată și nefacturată (toleranța QtyVarianceTolerancePct), prețul
/// net facturat față de cel al NIR-ului, cu toleranța „oricare e mai mică” dintre PriceVarianceTolerancePct × valoare și PriceVarianceToleranceAmount (criteriul A5-A4).
/// </summary>
public static class InvoiceMatcher
{
    /// <summary>Toleranța de preț pe linie, în lei: minimul dintre procent din valoare și suma fixă.</summary>
    public static decimal PriceTolerance(decimal valueRon, decimal pct, decimal amount) => Math.Min(Math.Abs(valueRon) * pct / 100m, amount);

    public static MatchOutcome Match(MatchInput line, decimal qtyTolerancePct, decimal priceTolerancePct, decimal priceToleranceAmount,
        PrecisionInfo amounts)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (line.Kind is not (InvoiceLineKind.Goods or InvoiceLineKind.LandedCost))
        {
            return new MatchOutcome(line.LineId, null, line.OrderLineId, line.QtyBase, line.OrderNetUnitPrice, null, line.InvoiceNetUnitPrice, 0m, 0m, InvoiceMatchResult.Ok);
        }

        if (line.ReceiptLineId is null)
        {
            // Factura înaintea mărfii: din comandă nu e diferență, ci „fără recepție”; fără nicio sursă, „fără comandă”.
            var result = line.OrderLineId is null ? InvoiceMatchResult.NoOrder : InvoiceMatchResult.NotReceived;
            return new MatchOutcome(line.LineId, null, line.OrderLineId, line.QtyBase, line.OrderNetUnitPrice, null, line.InvoiceNetUnitPrice, 0m, 0m, result);
        }

        var open = line.ReceiptOpenQtyBase ?? 0m;
        var qtyDiff = line.QtyBase - open;
        var qtyOk = qtyDiff == 0m || (open > 0m && Math.Abs(qtyDiff) * 100m / open <= qtyTolerancePct);
        var receiptPrice = line.ReceiptNetUnitPrice ?? line.InvoiceNetUnitPrice;
        var matched = Math.Min(line.QtyBase, Math.Max(open, 0m));
        var priceDiffRon = PrecisionRounding.Amount((line.InvoiceNetUnitPrice - receiptPrice) * matched * line.ExchangeRate, amounts);
        var priceOk = priceDiffRon == 0m || Math.Abs(priceDiffRon) <= PriceTolerance(receiptPrice * matched * line.ExchangeRate, priceTolerancePct, priceToleranceAmount);

        var outcome = !qtyOk ? InvoiceMatchResult.QuantityDifference
            : !priceOk ? InvoiceMatchResult.PriceDifference
            : qtyDiff == 0m && priceDiffRon == 0m ? InvoiceMatchResult.Ok
            : InvoiceMatchResult.WithinTolerance;
        return new MatchOutcome(line.LineId, line.ReceiptLineId, line.OrderLineId, matched, line.OrderNetUnitPrice, receiptPrice, line.InvoiceNetUnitPrice, qtyDiff, priceDiffRon,
            outcome);
    }

    /// <summary>Starea antetului din rezultatele liniilor și deciziile deja luate (o diferență decisă nu mai ține factura deschisă).</summary>
    public static InvoiceMatchStatus Status(IReadOnlyList<(InvoiceMatchResult Result, MatchDecision? Decision)> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (lines.Count == 0 || lines.All(l => l.Result is InvoiceMatchResult.NoOrder))
        {
            return InvoiceMatchStatus.NoSources;
        }

        var differences = lines.Where(l => l.Result is InvoiceMatchResult.QuantityDifference or InvoiceMatchResult.PriceDifference).ToList();
        if (differences.Any(d => d.Decision is null))
        {
            return InvoiceMatchStatus.Undecided;
        }

        if (differences.Count > 0)
        {
            return InvoiceMatchStatus.Decided;
        }

        return lines.Any(l => l.Result == InvoiceMatchResult.WithinTolerance) ? InvoiceMatchStatus.WithinTolerance : InvoiceMatchStatus.Matched;
    }
}
