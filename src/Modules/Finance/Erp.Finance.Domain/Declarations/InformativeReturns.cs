namespace Erp.Finance.Domain.Declarations;

/// <summary>
/// Registrul perioadei pe partener, tip de operatiune si cota (C4 4.2). C4.4b: tipul partenerului din Nucleu (4 persoana fizica), regimul
/// special (art. 311-312 Cod fiscal), bonurile fiscale si perioada corectata a stornarilor din perioade anterioare („AAAA-LL”).
/// </summary>
public sealed record PartnerVatRow(int? PartnerId, string? PartnerFiscalCode, string? PartnerCountryCode, string? PartnerName, string OperationTypeCode,
    decimal VatRatePercent, int Documents, decimal BaseRon, decimal VatRon, byte PartnerType = 1, bool IsSpecialRegime = false, bool IsReceipt = false,
    string? CorrectionPeriod = null);

/// <summary>
/// O linie pe partener a unei declaratii informative: sectiunea (D394) sau codul operatiunii (D390) si problema gasita, daca e. PartnerKind:
/// 1 partener cu cod fiscal, 2 persoane fizice (cumulate pe sectiune si cota), 3 bonuri fiscale (fara partener); CorrectionPeriod: D390, luna
/// corectata de o stornare din perioada.
/// </summary>
public sealed record PartnerLine(string Section, int? PartnerId, string? PartnerFiscalCode, string? PartnerCountryCode, string? PartnerName, decimal VatRatePercent,
    int Documents, decimal BaseRon, decimal VatRon, string? Issue, byte PartnerKind = 1, string? CorrectionPeriod = null);

public sealed record InformativeComputation(TaxComputation Summary, IReadOnlyList<PartnerLine> Lines);

/// <summary>
/// Declaratiile informative (C4 4.2, regula 2: tipul de operatiune decide sectiunea), ca functii pure din registrul pe partener: D394 pentru
/// operatiunile din tara (L livrari, V livrari cu taxare inversa, A achizitii, C achizitii cu taxare inversa), D390 pentru cele intracomunitare
/// (L livrari de bunuri, S prestari de servicii, A achizitii de bunuri, P achizitii de servicii). Partenerii fara cod fiscal (D394) sau fara
/// cod de TVA UE (D390) se semnaleaza pe linie; verificarea la ANAF si VIES vine cu Integrari. C4.4b: persoanele fizice se cumuleaza pe
/// sectiune si cota (PartnerKind 2), bonurile fiscale intra in sectiunea I (PartnerKind 3), operatiunile in regim special in sectiunea R, iar
/// D390 separa corectiile perioadelor anterioare (stornarile) pe luna corectata.
/// </summary>
public static class InformativeReturns
{
    private static readonly Dictionary<string, string> D394Sections = new(StringComparer.Ordinal)
    {
        ["L-S21"] = "L", ["L-S19"] = "L", ["L-S11"] = "L", ["L-S9"] = "L", ["L-S5"] = "L", ["L-AE"] = "V",
        ["A-S21"] = "A", ["A-S19"] = "A", ["A-S11"] = "A", ["A-S9"] = "A", ["A-S5"] = "A", ["A-NOD"] = "A", ["A-AE"] = "C",
    };

    private static readonly Dictionary<string, string> D390Codes = new(StringComparer.Ordinal)
    {
        ["L-IC"] = "L", ["L-O"] = "S", ["A-IC-B"] = "A", ["A-IC-S"] = "P",
    };

    public static string? D394Section(string operationTypeCode) => D394Sections.GetValueOrDefault(operationTypeCode);

    public static string? D390Code(string operationTypeCode) => D390Codes.GetValueOrDefault(operationTypeCode);

    /// <summary>Sectiunea bonurilor fiscale (totalurile pe cota, fara partener).</summary>
    public const string ReceiptSection = "I";

    /// <summary>Sectiunea operatiunilor in regim special (art. 311-312 Cod fiscal).</summary>
    public const string SpecialRegimeSection = "R";

    public const byte NaturalPersonType = 4;

    public static InformativeComputation ComputeD394(IReadOnlyList<PartnerVatRow> rows, IReadOnlyList<InvoiceSeriesLine>? series = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var domestic = rows.Where(r => D394Section(r.OperationTypeCode) is not null && (r.PartnerCountryCode ?? "RO") == "RO").ToList();
        var receipts = domestic.Where(r => r.IsReceipt)
            .GroupBy(r => r.VatRatePercent)
            .Select(g => Line(ReceiptSection, g, g.Key, null) with
            {
                PartnerId = null, PartnerFiscalCode = null, PartnerCountryCode = "RO", PartnerName = "Bonuri fiscale", PartnerKind = 3,
            });
        var persons = domestic.Where(r => !r.IsReceipt && IsNaturalPerson(r))
            .GroupBy(r => (Section: Section(r), r.VatRatePercent))
            .Select(g => Line(g.Key.Section, g, g.Key.VatRatePercent, null) with
            {
                PartnerId = null, PartnerFiscalCode = null, PartnerCountryCode = "RO", PartnerName = "Persoane fizice", PartnerKind = 2,
            });
        var partners = domestic.Where(r => !r.IsReceipt && !IsNaturalPerson(r))
            .GroupBy(r => (Section: Section(r), r.PartnerId, r.PartnerFiscalCode, r.VatRatePercent))
            .Select(g => Line(g.Key.Section, g, g.Key.VatRatePercent, null));
        var lines = partners.Concat(persons).Concat(receipts)
            .OrderBy(l => l.Section, StringComparer.Ordinal).ThenBy(l => l.PartnerKind).ThenBy(l => l.PartnerFiscalCode, StringComparer.Ordinal)
            .ThenBy(l => l.VatRatePercent).ToList();
        var summary = Summary(lines);
        if (series is { Count: > 0 })
        {
            var order = summary.Lines.Count == 0 ? 0 : summary.Lines.Max(l => l.SortOrder);
            summary = summary with
            {
                Lines = [.. summary.Lines,
                    new TaxLine("SERIES", "ISSUED", "Facturi emise în seriile proprii", order + 1, series.Sum(s => s.Issued)),
                    new TaxLine("SERIES", "CANCELLED", "Facturi anulate", order + 1, series.Sum(s => s.Cancelled)),
                    new TaxLine("SERIES", "MISSING", "Numere lipsă din serii", order + 1, series.Sum(s => s.Missing))],
            };
        }

        return new InformativeComputation(summary, lines);

        static string Section(PartnerVatRow r) => r.IsSpecialRegime ? SpecialRegimeSection : D394Section(r.OperationTypeCode)!;
    }

    private static bool IsNaturalPerson(PartnerVatRow r) => r.PartnerType == NaturalPersonType || string.IsNullOrWhiteSpace(r.PartnerFiscalCode);

    public static InformativeComputation ComputeD390(IReadOnlyList<PartnerVatRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var lines = rows.Where(r => D390Code(r.OperationTypeCode) is not null)
            .GroupBy(r => (Section: D390Code(r.OperationTypeCode)!, r.PartnerId, r.PartnerFiscalCode, r.PartnerCountryCode, r.CorrectionPeriod))
            .Select(g => Line(g.Key.Section, g, 0, string.IsNullOrWhiteSpace(g.Key.PartnerFiscalCode) ? "Partener UE fără cod de TVA"
                : g.Key.PartnerCountryCode is null or "RO" ? "Partenerul nu e dintr-un alt stat membru" : null) with { CorrectionPeriod = g.Key.CorrectionPeriod })
            .OrderBy(l => l.CorrectionPeriod is null ? 0 : 1).ThenBy(l => l.CorrectionPeriod, StringComparer.Ordinal)
            .ThenBy(l => l.Section, StringComparer.Ordinal).ThenBy(l => l.PartnerCountryCode, StringComparer.Ordinal)
            .ThenBy(l => l.PartnerFiscalCode, StringComparer.Ordinal).ToList();
        return new InformativeComputation(Summary(lines), lines);
    }

    private static PartnerLine Line(string section, IEnumerable<PartnerVatRow> group, decimal rate, string? issue)
    {
        var rows = group.ToList();
        var first = rows[0];
        return new PartnerLine(section, first.PartnerId, first.PartnerFiscalCode, first.PartnerCountryCode, rows.Select(r => r.PartnerName).FirstOrDefault(n => n is not null),
            rate, rows.Sum(r => r.Documents), rows.Sum(r => r.BaseRon), rows.Sum(r => r.VatRon), issue);
    }

    /// <summary>Totalurile pe sectiune (baza, TVA, numarul de parteneri), randurile calculate ale declaratiei.</summary>
    private static TaxComputation Summary(IReadOnlyList<PartnerLine> lines)
    {
        var result = new List<TaxLine>();
        var order = 0;
        foreach (var g in lines.GroupBy(l => l.Section).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            order++;
            result.Add(new TaxLine(g.Key, "BASE", $"Secțiunea {g.Key}", order, g.Sum(l => l.BaseRon)));
            result.Add(new TaxLine(g.Key, "VAT", $"Secțiunea {g.Key}", order, g.Sum(l => l.VatRon)));
            result.Add(new TaxLine(g.Key, "PARTNERS", $"Secțiunea {g.Key}", order, g.Select(l => (l.PartnerId, l.PartnerFiscalCode)).Distinct().Count()));
        }

        return new TaxComputation(result, 0, 0);
    }
}

/// <summary>Un numar de factura emisa din registru (C4.4b): seria, numarul, daca e in perioada si daca factura a fost anulata.</summary>
public sealed record InvoiceNumber(string Series, long Number, bool InPeriod, bool Cancelled);

/// <summary>Seria facturilor emise in perioada (D394, C4.4b): plaja, facturile emise si anulate, numerele lipsa (cel mult 20 enumerate).</summary>
public sealed record InvoiceSeriesLine(string Series, long FirstNumber, long LastNumber, int Issued, int Cancelled, string? CancelledNumbers, int Missing,
    string? MissingNumbers);

/// <summary>
/// Completitudinea seriilor si plajelor de facturi emise (C4 4.2, C4.4b), ca functie pura: plaja unei serii incepe dupa ultimul numar din anul
/// de dinaintea perioadei (sau la primul numar al perioadei, pentru o serie noua) si se termina la ultimul numar al perioadei; numerele
/// nefolosite din plaja sunt „lipsa”. Facturile anulate (stornate in aceeasi perioada) raman in plaja, enumerate separat.
/// </summary>
public static class InvoiceSeriesCheck
{
    public const int Listed = 20;

    public static IReadOnlyList<InvoiceSeriesLine> Compute(IEnumerable<InvoiceNumber> numbers)
    {
        ArgumentNullException.ThrowIfNull(numbers);
        return numbers.GroupBy(n => n.Series, StringComparer.Ordinal).Where(g => g.Any(n => n.InPeriod)).Select(g =>
        {
            var issued = g.Where(n => n.InPeriod).Select(n => n.Number).ToHashSet();
            var previous = g.Where(n => !n.InPeriod).Select(n => (long?)n.Number).Max();
            var first = previous is { } p && p < issued.Min() ? p + 1 : issued.Min();
            var last = issued.Max();
            var missing = new List<long>();
            var missingCount = 0;
            for (var n = first; n <= last && n - first <= 1_000_000; n++)
            {
                if (!issued.Contains(n))
                {
                    missingCount++;
                    if (missing.Count < Listed)
                    {
                        missing.Add(n);
                    }
                }
            }

            var cancelled = g.Where(n => n.InPeriod && n.Cancelled).Select(n => n.Number).Distinct().Order().ToList();
            return new InvoiceSeriesLine(g.Key, first, last, issued.Count, cancelled.Count, Join(cancelled), missingCount,
                missingCount > Listed ? Join(missing) + ", …" : Join(missing));
        }).OrderBy(s => s.Series, StringComparer.Ordinal).ToList();

        static string? Join(IReadOnlyList<long> values) => values.Count == 0 ? null
            : string.Join(", ", values.Take(Listed).Select(v => v.ToString(System.Globalization.CultureInfo.InvariantCulture))) + (values.Count > Listed ? ", …" : string.Empty);
    }
}
