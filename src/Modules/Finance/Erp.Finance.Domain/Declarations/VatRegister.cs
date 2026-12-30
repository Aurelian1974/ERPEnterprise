using System.Globalization;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;

namespace Erp.Finance.Domain.Declarations;

/// <summary>O cota TVA din nomenclatorul Nucleului: codul, procentul, categoria UBL (S, Z, E, AE, K, G, O) si vigoarea.</summary>
public sealed record VatRateInfo(string Code, decimal Percent, string Category, DateOnly ValidFrom, DateOnly? ValidTo);

/// <summary>Un rand al registrului de TVA (C4 3.1), inainte de datele partenerului si de perioada.</summary>
/// <remarks>
/// DeductionPercent: deducerea limitata (art. 298 Cod fiscal, C4.1b) sau dupa pro-rata a achizitiilor marcate Prorata (IsProrata, art. 300, C4.3b).
/// </remarks>
public sealed record VatRow(string OperationTypeCode, string VatRateCode, decimal VatRatePercent, decimal BaseRon, decimal VatRon, decimal DeductionPercent = 100,
    bool IsProrata = false)
{
    /// <summary>Furnizorul si documentul liniei, cand difera de antetul documentului (randurile deconturilor de cheltuieli, C4.1b).</summary>
    public string? PartnerFiscalCode { get; init; }
    public string? DocumentNumber { get; init; }
    public DateOnly? DocumentDate { get; init; }

    /// <summary>Operatiune in regim special (art. 311-312 Cod fiscal, documentul marcat SpecialRegime): sectiunea R din D394 (C4.4b).</summary>
    public bool IsSpecialRegime { get; init; }

    /// <summary>TVA-ul dedus al randului (factura de furnizor, R209), in locul celui din DeductionPercent; null = dupa procent.</summary>
    public decimal? DeductibleVatRon { get; init; }

    /// <summary>TVA la incasare pe rand (factura de furnizor, R209; factura de vanzare, R207); null = marcajul documentului.</summary>
    public bool? IsVatOnCollection { get; init; }

    /// <summary>
    /// Baza randului fara TVA al notei de credit pe mai multe facturi, impartita pe facturile scazute (R160); null = nota pe o singura factura sau randul are TVA.
    /// </summary>
    public IReadOnlyList<CreditedBase>? CreditedBases { get; init; }
}

/// <summary>Cat din baza unui rand al notei de credit scade o factura; InvoiceId null = liniile fara factura.</summary>
public sealed record CreditedBase(long? InvoiceId, decimal BaseRon);

/// <summary>
/// Registrul de TVA al unui document (C4 3.1, 3.2), ca functie pura: componentele Net (si DeliveredNet, baza facturata din avize, V5; Advance, baza
/// facturii de avans si a regularizarii ei, A5 4.9 si V5 3.3) si Vat ale
/// contractului de contare (C2 3.1) se grupeaza pe
/// cota; tipul de operatiune vine din sensul documentului, categoria cotei, tipul partenerului (1 RO, 2 UE, 3 non-UE, 4 persoana fizica),
/// articolul (bunuri sau servicii) si marcaje (ReverseCharge, Services; Regularization: corectia unei perioade anterioare, pe randurile de
/// regularizari L-REG / A-REG, C4.3b). Documentele fara cota pe componente (facturile pe totaluri) primesc
/// cota standard cea mai apropiata de raportul TVA / baza la data documentului; fara TVA, regimul dupa partener. La factura de vanzare cu TVA la incasare,
/// randul fara TVA (scutit, taxare inversa, export) e exigibil la data facturii (Codul fiscal art. 282 alin. (6); R207), ca la furnizor.
/// </summary>
public static class VatRegister
{
    public const byte Sales = 1;
    public const byte Purchases = 2;

    /// <summary>
    /// Achizitiile cu taxare inversa (4426 = 4427): TVA-ul lor nu e datorat furnizorului, intra si la colectata. A-IMP-AM: importul cu certificat de amanare
    /// (art. 326 alin. (4)-(5) Cod fiscal), din declaratia vamala (R211).
    /// </summary>
    public static readonly IReadOnlyList<string> ReverseChargePurchases = ["A-IC-B", "A-IC-S", "A-AE", "A-IMP-AM"];

    /// <summary>Tipul propus de Achizitii pentru cota de 0% in tara; nu e un tip al registrului (C4 3.2).</summary>
    private const string DomesticZeroRate = "A-S0";

    public static IReadOnlyList<VatRow> Build(byte direction, IReadOnlyList<string> flags, byte? partnerKind, IReadOnlyList<AccountingComponent> components,
        DateOnly date, IReadOnlyList<VatRateInfo> rates)
    {
        ArgumentNullException.ThrowIfNull(flags);
        ArgumentNullException.ThrowIfNull(components);
        ArgumentNullException.ThrowIfNull(rates);
        var relevant = components.Where(c => c.Component is "Net" or "DeliveredNet" or "AssetSale" or "Advance" or "Discount" or "Vat").ToList();
        if (relevant.Count == 0)
        {
            return [];
        }

        var services = flags.Contains("Services", StringComparer.OrdinalIgnoreCase)
            || relevant.Any(c => string.Equals(c.ItemType, "Service", StringComparison.OrdinalIgnoreCase));
        var reverse = flags.Contains("ReverseCharge", StringComparer.OrdinalIgnoreCase);
        var regularization = flags.Contains("Regularization", StringComparer.OrdinalIgnoreCase);
        var special = flags.Contains("SpecialRegime", StringComparer.OrdinalIgnoreCase);
        var onCollection = direction == Sales && flags.Contains("VatOnCollection", StringComparer.OrdinalIgnoreCase);
        return relevant
            .GroupBy(c => (Code: c.VatRateCode, Percent: c.VatRatePercent))
            .Select(g =>
            {
                var net = g.Where(c => c.Component is "Net" or "DeliveredNet" or "AssetSale" or "Advance" or "Discount").Sum(c => c.AmountRon);
                var vat = g.Where(c => c.Component == "Vat").Sum(c => c.AmountRon);
                var rate = g.Key.Code is { } code ? Find(rates, code, date, g.Key.Percent) : Derive(direction, partnerKind, reverse, net, vat, date, rates);
                var type = regularization ? (direction == Sales ? "L-REG" : "A-REG") : OperationType(direction, rate, partnerKind, reverse, services);
                return new VatRow(type, rate.Code, rate.Percent, net, vat) { IsSpecialRegime = special, IsVatOnCollection = onCollection ? vat != 0 : null };
            })
            .Where(r => r.BaseRon != 0 || r.VatRon != 0)
            .ToList();
    }

    /// <summary>
    /// Nota de credit pe mai multe facturi (R160): randul fara TVA primeste impartirea bazei lui pe facturi. Randul e exigibil la data notei, in afara de partea
    /// facturilor de dinainte de R207, a caror baza fara TVA asteapta incasarea; care sunt acelea stie registrul (fin.usp_VatEntry_Write). Randurile cu TVA se amana
    /// oricum toate, iar daca partile nu dau baza randului, randul ramane neimpartit.
    /// </summary>
    public static IReadOnlyList<VatRow> WithCreditedBases(IReadOnlyList<VatRow> rows, IReadOnlyList<(long? InvoiceId, IReadOnlyList<VatRow> Rows)> parts)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(parts);
        return [.. rows.Select(row =>
        {
            var own = parts.SelectMany(p => p.Rows.Select(r => (p.InvoiceId, Row: r)))
                .Where(p => p.Row.OperationTypeCode == row.OperationTypeCode && p.Row.VatRateCode == row.VatRateCode && p.Row.VatRatePercent == row.VatRatePercent).ToList();
            return row.VatRon == 0m && own.TrueForAll(p => p.Row.VatRon == 0m) && own.Sum(p => p.Row.BaseRon) == row.BaseRon
                ? row with { CreditedBases = [.. own.Select(p => new CreditedBase(p.InvoiceId, p.Row.BaseRon))] }
                : row;
        })];
    }

    /// <summary>
    /// Randurile facturii de furnizor (R209) si ale declaratiei vamale (R211): cate unul pe tip de operatiune si cota, din TVA-ul trimis de Achizitii pe linii, nu
    /// din componentele notei (marfa receptionata, imobilizarile, TVA-ul nedeductibil si taxele vamale nu au baza in ele). TVA la incasare amana numai randurile
    /// cu TVA dedus care nu sunt cu taxare inversa (Codul fiscal art. 282 alin. (6)); celelalte sunt exigibile la data facturii.
    /// </summary>
    public static IReadOnlyList<VatRow> FromSupplierInvoice(IReadOnlyList<SupplierInvoiceVatLine> lines, IReadOnlyList<string> flags, DateOnly date,
        IReadOnlyList<VatRateInfo> rates)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(flags);
        ArgumentNullException.ThrowIfNull(rates);
        var regularization = flags.Contains("Regularization", StringComparer.OrdinalIgnoreCase);
        var special = flags.Contains("SpecialRegime", StringComparer.OrdinalIgnoreCase);
        var onCollection = flags.Contains("VatOnCollection", StringComparer.OrdinalIgnoreCase);
        return lines
            .GroupBy(l => (Type: regularization ? "A-REG" : PurchaseType(l, date, rates), l.VatRateCode, l.VatRatePercent))
            .Select(g =>
            {
                var deductible = g.Sum(l => l.DeductibleVatRon);
                return new VatRow(g.Key.Type, g.Key.VatRateCode, g.Key.VatRatePercent, g.Sum(l => l.BaseRon), g.Sum(l => l.VatRon))
                {
                    IsSpecialRegime = special, DeductibleVatRon = deductible,
                    IsVatOnCollection = onCollection && deductible != 0 && !ReverseChargePurchases.Contains(g.Key.Type),
                };
            })
            .Where(r => r.BaseRon != 0 || r.VatRon != 0 || r.DeductibleVatRon != 0)
            .ToList();
    }

    /// <summary>
    /// Controalele TVA-ului facturii de furnizor inainte de contare (R209): baza plus TVA-ul datorat furnizorului (fara taxarea inversa) = totalul facturii, iar
    /// TVA-ul dedus = TVA-ul pe care nota il trece pe 4426 sau 4428, la fel si la declaratia vamala (R211). Intoarce sumele care difera; null cand sunt egale.
    /// </summary>
    public static (decimal Lines, decimal Total)? InvoiceTotalDifference(IReadOnlyList<SupplierInvoiceVatLine> lines, IReadOnlyList<AccountingComponent> components)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(components);
        var declared = lines.Sum(l => l.BaseRon + (ReverseChargePurchases.Contains(l.OperationTypeCode) ? 0m : l.VatRon));
        var total = components.Where(c => c.Component == "Total").Sum(c => c.AmountRon);
        return declared == total ? null : (declared, total);
    }

    /// <inheritdoc cref="InvoiceTotalDifference"/>
    public static (decimal Lines, decimal Posted)? DeductedVatDifference(IReadOnlyList<SupplierInvoiceVatLine> lines, IReadOnlyList<AccountingComponent> components)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(components);
        var declared = lines.Sum(l => l.DeductibleVatRon);
        var posted = components.Where(c => c.Component is "Vat" or "VatReceived" or "VatReverse" or "CustomsVat" or "CustomsVatDeferred")
            .Sum(c => c.AmountRon);
        return declared == posted ? null : (declared, posted);
    }

    /// <summary>Tipul de operatiune al randului: cel al liniei; cota de 0% in tara e taxare inversa (categoria AE) sau achizitie scutita ori neimpozabila (A-NOD).</summary>
    private static string PurchaseType(SupplierInvoiceVatLine line, DateOnly date, IReadOnlyList<VatRateInfo> rates) =>
        line.OperationTypeCode != DomesticZeroRate ? line.OperationTypeCode
            : Find(rates, line.VatRateCode, date).Category == "AE" ? "A-AE" : "A-NOD";

    /// <summary>Tipul de operatiune (C4 3.2) pentru sens, cota, partener si marcaje.</summary>
    public static string OperationType(byte direction, VatRateInfo rate, byte? partnerKind, bool reverseCharge, bool services)
    {
        ArgumentNullException.ThrowIfNull(rate);
        var percent = ((int)rate.Percent).ToString(CultureInfo.InvariantCulture);
        if (direction == Sales)
        {
            return rate.Category switch
            {
                "K" => "L-IC",
                "G" => "L-EXP",
                "AE" => "L-AE",
                "E" => "L-E",
                "Z" => "L-Z",
                "O" => "L-O",
                _ when reverseCharge => "L-AE",
                _ => $"L-S{percent}",
            };
        }

        return partnerKind switch
        {
            2 => services ? "A-IC-S" : "A-IC-B",
            3 => "A-IMP",
            _ when reverseCharge || rate.Category == "AE" => "A-AE",
            _ when rate.Category == "E" => "A-NOD",
            _ => $"A-S{percent}",
        };
    }

    /// <summary>
    /// Cota codului la data documentului. <paramref name="percent"/>: procentul de pe linie; daca acelasi cod are azi alt procent, ramane cel de pe linie, ca nota
    /// de credit sa aiba in registru randul facturii ei (R207).
    /// </summary>
    private static VatRateInfo Find(IReadOnlyList<VatRateInfo> rates, string code, DateOnly date, decimal? percent = null)
    {
        var versions = rates.Where(r => string.Equals(r.Code, code, StringComparison.OrdinalIgnoreCase)).OrderByDescending(r => r.ValidFrom).ToList();
        var found = versions.Find(r => r.ValidFrom <= date && (r.ValidTo is null || r.ValidTo >= date) && (percent is null || r.Percent == percent))
            ?? versions.Find(r => r.Percent == percent) ?? versions.FirstOrDefault() ?? new VatRateInfo(code, percent ?? 0m, "S", DateOnly.MinValue, null);
        return percent is { } own ? found with { Percent = own } : found;
    }

    private static VatRateInfo Derive(byte direction, byte? partnerKind, bool reverse, decimal net, decimal vat, DateOnly date, IReadOnlyList<VatRateInfo> rates)
    {
        var valid = rates.Where(r => r.ValidFrom <= date && (r.ValidTo is null || r.ValidTo >= date)).ToList();
        if (vat == 0)
        {
            var category = (direction, partnerKind) switch
            {
                (Sales, 2) => "K",
                (Sales, 3) => "G",
                _ when reverse || partnerKind == 2 => "AE",
                _ => "E",
            };
            return valid.FirstOrDefault(r => r.Category == category) ?? new VatRateInfo(category, 0m, category, DateOnly.MinValue, null);
        }

        var percent = net == 0 ? 0m : Math.Abs(vat / net) * 100m;
        return valid.Where(r => r.Category == "S" && r.Percent > 0).OrderBy(r => Math.Abs(r.Percent - percent)).FirstOrDefault()
            ?? new VatRateInfo("S", Indicator.Round(percent, 0), "S", DateOnly.MinValue, null);
    }
}
