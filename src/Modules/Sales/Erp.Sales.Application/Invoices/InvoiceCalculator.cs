using Erp.Core.Contracts;
using Erp.Sales.Contracts;

namespace Erp.Sales.Application.Invoices;

/// <summary>O linie de factura vazuta de rezumatul TVA: categoria, cota, baza in moneda facturii si in lei, motivul de scutire.</summary>
public sealed record InvoiceVatLine(string Category, decimal VatPercent, decimal NetAmount, decimal NetAmountRon, string? ReasonCode, string? ReasonText);

/// <summary>Un rand al rezumatului TVA (V5 3.1, SalesInvoiceVatSummary).</summary>
public sealed record InvoiceVatRow(string Category, decimal VatPercent, decimal TaxableAmount, decimal VatAmount, decimal TaxableAmountRon, decimal VatAmountRon,
    string? ReasonCode, string? ReasonText);

/// <summary>Totalurile facturii din rezumatul TVA.</summary>
public sealed record InvoiceTotals(decimal NetAmount, decimal VatAmount, decimal TotalAmount, decimal NetAmountRon, decimal VatAmountRon, decimal TotalAmountRon);

/// <summary>O scadenta a facturii (V5 3.1, SalesInvoiceDueDate).</summary>
public sealed record InvoiceDue(byte Seq, DateOnly DueDate, decimal Amount);

/// <summary>Ce decide categoria de TVA a unei linii (V5 3.4).</summary>
/// <param name="RateCategory">Categoria cotei liniei (din articol sau din sursa): alta decat S e categoria fortata a articolului.</param>
/// <param name="IsGoods">Linie de bunuri (articol, nu serviciu): regulile K si G privesc livrarile de bunuri.</param>
/// <param name="HasDomesticReverseCharge">Articolul are cod de taxare inversa interna (Codul fiscal art. 331).</param>
public sealed record VatCategoryInput(string RateCategory, bool IsGoods, bool HasDomesticReverseCharge, string PartnerCountryCode, bool PartnerIsEu,
    bool PartnerVatPayer, bool PartnerHasVatCode);

/// <summary>
/// Calculele facturii, fara acces la date (V5 regula 4, 3.4, 3.1): rezumatul TVA pe categorie si cota (baza = suma liniilor, TVA = baza × cota rotunjit la 2
/// zecimale, EN 16931 BR-CO-17; in lei la cursul facturii, Codul fiscal art. 290), totalurile, alegerea categoriei de TVA si scadentele in transe.
/// </summary>
public static class InvoiceCalculator
{
    /// <summary>Categoriile care cer motiv si mentiune (52506).</summary>
    public static readonly IReadOnlySet<string> ExemptCategories = new HashSet<string>(StringComparer.Ordinal) { "AE", "K", "G", "E", "O" };

    /// <summary>O suma a facturii cu zecimalele valorii si modul de rotunjire ale firmei (NET-14, IPrecisionService).</summary>
    public static decimal Money(decimal value, PrecisionInfo amounts) => PrecisionRounding.Amount(value, amounts);

    public static IReadOnlyList<InvoiceVatRow> Summarize(IEnumerable<InvoiceVatLine> lines, string currencyCode, decimal exchangeRate, PrecisionInfo amounts)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var ron = string.Equals(currencyCode, "RON", StringComparison.OrdinalIgnoreCase);
        return [.. lines.GroupBy(l => (l.Category, l.VatPercent))
            .OrderBy(g => g.Key.Category, StringComparer.Ordinal).ThenByDescending(g => g.Key.VatPercent)
            .Select(g =>
            {
                var taxable = g.Sum(l => l.NetAmount);
                var vat = Money(taxable * g.Key.VatPercent / 100m, amounts);
                var taxableRon = ron ? taxable : g.Sum(l => l.NetAmountRon);
                var reason = g.FirstOrDefault(l => l.ReasonCode is not null);
                return new InvoiceVatRow(g.Key.Category, g.Key.VatPercent, taxable, vat, taxableRon, ron ? vat : Money(vat * exchangeRate, amounts), reason?.ReasonCode,
                    reason?.ReasonText);
            })];
    }

    public static InvoiceTotals Totals(IReadOnlyList<InvoiceVatRow> summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        var net = summary.Sum(r => r.TaxableAmount);
        var vat = summary.Sum(r => r.VatAmount);
        var netRon = summary.Sum(r => r.TaxableAmountRon);
        var vatRon = summary.Sum(r => r.VatAmountRon);
        return new InvoiceTotals(net, vat, net + vat, netRon, vatRon, netRon + vatRon);
    }

    /// <summary>
    /// Categoria liniei, prima regula care se aplica (V5 3.4): categoria fortata a cotei articolului; bunuri catre un client UE cu cod de TVA: K; bunuri catre
    /// un client din afara UE: G; articol cu taxare inversa interna catre un client roman platitor de TVA: AE; altfel S cu cota liniei.
    /// </summary>
    public static string Category(VatCategoryInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!string.Equals(input.RateCategory, "S", StringComparison.Ordinal))
        {
            return input.RateCategory;
        }

        if (!string.Equals(input.PartnerCountryCode, "RO", StringComparison.Ordinal))
        {
            if (input.IsGoods && input.PartnerIsEu && input.PartnerHasVatCode)
            {
                return "K";
            }

            return input.IsGoods && !input.PartnerIsEu ? "G" : "S";
        }

        return input.HasDomesticReverseCharge && input.PartnerVatPayer ? "AE" : "S";
    }

    /// <summary>
    /// Scadentele (V5 3.1, regula 9): fara sablon, una singura la data facturii + termen; cu sablon, transele lui ca procent din suma de plata, ultima
    /// preluand diferenta de rotunjire. Fara suma de plata pozitiva, nicio scadenta.
    /// </summary>
    public static IReadOnlyList<InvoiceDue> DueDates(DateOnly docDate, short termDays, decimal amountDue, IReadOnlyList<(decimal Pct, short DaysAfter)>? template,
        PrecisionInfo amounts)
    {
        if (amountDue <= 0m)
        {
            return [];
        }

        if (template is not { Count: > 0 })
        {
            return [new InvoiceDue(1, docDate.AddDays(termDays), amountDue)];
        }

        var result = new List<InvoiceDue>();
        var left = amountDue;
        for (var i = 0; i < template.Count; i++)
        {
            var amount = i == template.Count - 1 ? left : Money(amountDue * template[i].Pct / 100m, amounts);
            left -= amount;
            if (amount > 0m)
            {
                result.Add(new InvoiceDue((byte)(result.Count + 1), docDate.AddDays(template[i].DaysAfter), amount));
            }
        }

        return result;
    }

    /// <summary>Termenul de plata efectiv: cel al ultimei transe (sau termenul dat, fara transe).</summary>
    public static DateOnly LastDueDate(DateOnly docDate, short termDays, IReadOnlyList<InvoiceDue> dues) =>
        dues.Count == 0 ? docDate.AddDays(termDays) : dues.Max(d => d.DueDate);

    /// <summary>
    /// Termenul e-Factura (V5 3.7): data facturii + zilele lucratoare din setare, fara sambete, duminici si sarbatorile legale din calendarul Nucleului
    /// (isHoliday, V5.5).
    /// </summary>
    /// <summary>
    /// Starea e-Factura la validare (V5 3.7, V5.5): tipul clientului (persoana juridica sau fizica din Romania, UE, din afara UE) si regula activa la data
    /// facturii, cea a firmei inaintea celei livrate, apoi cea mai recenta. Fara regula, factura nu se trimite; modul 2 urmeaza setarea
    /// EInvoiceForeignPartners. Fara reguli in context (apelurile vechi), vechea regula: doar clientii din Romania, strainii dupa setare.
    /// </summary>
    public static SalesEInvoiceStatus EInvoiceStatusAtValidation(InvoiceContext ctx, DateOnly docDate)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var domestic = string.Equals(ctx.CountryCode, "RO", StringComparison.Ordinal);
        if (ctx.EInvoiceRules is null)
        {
            return !domestic && !ctx.EInvoiceForeignPartners ? SalesEInvoiceStatus.NotSent : SalesEInvoiceStatus.ToSend;
        }

        byte scope = domestic ? (ctx.PartnerType == 4 ? (byte)2 : (byte)1) : ctx.PartnerIsEu ? (byte)3 : (byte)4;
        var rule = ctx.EInvoiceRules
            .Where(r => r.PartnerScope == scope && r.ValidFrom <= docDate && (r.ValidTo is null || r.ValidTo >= docDate))
            .OrderByDescending(r => r.IsCompanyRule).ThenByDescending(r => r.ValidFrom)
            .FirstOrDefault();
        return rule?.Mode switch
        {
            1 => SalesEInvoiceStatus.ToSend,
            2 when ctx.EInvoiceForeignPartners => SalesEInvoiceStatus.ToSend,
            _ => SalesEInvoiceStatus.NotSent,
        };
    }

    public static DateOnly AddWorkingDays(DateOnly date, int days, Func<DateOnly, bool>? isHoliday = null)
    {
        var current = date;
        var added = 0;
        while (added < days)
        {
            current = current.AddDays(1);
            if (current.DayOfWeek is not DayOfWeek.Saturday and not DayOfWeek.Sunday && isHoliday?.Invoke(current) != true)
            {
                added++;
            }
        }

        return current;
    }

    /// <summary>Mentiunile legale ale facturii (V5 3.4): textele motivelor de scutire, fara dubluri, si „TVA la incasare” pentru regimul de TVA la incasare.</summary>
    public static string? LegalMentions(IEnumerable<InvoiceVatRow> summary, bool vatOnCollection)
    {
        ArgumentNullException.ThrowIfNull(summary);
        var texts = summary.Where(r => r.ReasonText is not null).Select(r => r.ReasonText!).Distinct(StringComparer.Ordinal).ToList();
        if (vatOnCollection)
        {
            texts.Insert(0, "TVA la încasare");
        }

        return texts.Count == 0 ? null : string.Join("; ", texts);
    }
}
