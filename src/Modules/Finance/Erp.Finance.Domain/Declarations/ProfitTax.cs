using Erp.Core.Contracts;

namespace Erp.Finance.Domain.Declarations;

/// <summary>
/// Rulajul net (debit − credit) al conturilor unei clase (6, 7) pe tratamentul fiscal (1 deductibil, 2 nedeductibil, 3 protocol, 4 neimpozabil,
/// 5 cheltuieli sociale, 6 sponsorizari).
/// </summary>
public sealed record ProfitTaxTurnover(char AccountClass, byte TaxTreatment, decimal Net);

/// <summary>Un rand manual al fisei, cu motiv (decizia 6).</summary>
public sealed record ProfitTaxManualRow(string RowCode, decimal Amount, string Reason);

public sealed record ProfitTaxLine(string RowCode, string Label, int SortOrder, bool IsManual, decimal Amount, string? Reason);

public sealed record ProfitTaxResult(IReadOnlyList<ProfitTaxLine> Lines, decimal TaxDue);

/// <summary>
/// Regulile versionate in vigoare la sfarsitul perioadei (fin.ProfitTaxRule, C4.6b): cotele, limitele de protocol, cheltuieli sociale si sponsorizari,
/// partea din profit acoperita de pierderea fiscala si plafonul microintreprinderii in lei (0 = nu se verifica).
/// </summary>
public sealed record ProfitTaxRules(decimal ProfitRate, decimal MicroRate, decimal ProtocolPercent, decimal SocialPercent, decimal SponsorshipTurnoverPercent,
    decimal SponsorshipTaxPercent, decimal LossProfitPercent, decimal MicroThresholdRon)
{
    /// <summary>Valorile de dinaintea regulilor versionate (C4.6): protocol 2%, fara limitele noi.</summary>
    public static readonly ProfitTaxRules Legacy = new(ProfitTax.DefaultProfitRate, ProfitTax.DefaultMicroRate, ProfitTax.ProtocolLimitPercent, 100m, 0m, 0m, 100m, 0m);
}

/// <summary>
/// Bazele limitelor (C4.6b): cheltuielile cu salariile (641), cifra de afaceri neta (70x) si pierderea fiscala de recuperat din anii anteriori; amortizarea
/// mijloacelor fixe din registrul lor (02.15 M3.7, cumulat de la inceputul anului): contabila, adaugata integral ca nedeductibila (D101 rd. 28), si cea fiscala
/// deductibila, scazuta ca deducere (rd. 11); rezerva din reevaluare devenita impozabila (02.15 M4.4, art. 26 alin. (6)), adaugata ca element similar
/// veniturilor (rd. 8). Null = fara modulul Mijloace fixe (randurile lipsesc).
/// </summary>
public sealed record ProfitTaxBases(decimal SalaryExpense, decimal NetTurnover, decimal AvailableLoss, decimal? BookDepreciation = null,
    decimal? TaxDepreciationDeductible = null, decimal? RevaluationReserveTaxable = null);

/// <summary>Rezultatul fiscal al unui an (fisa trimestrului 4) si pierderea recuperata in el; RecoveryYears = anii de recuperare a pierderii anului.</summary>
public sealed record ProfitTaxYear(int Year, decimal FiscalResult, decimal LossUsed, int RecoveryYears);

/// <summary>
/// Fisa de calcul a impozitului pe profit (C4 3.6; C4.6b), cumulat de la inceputul anului, ca functie pura: veniturile si cheltuielile (fara 691,
/// 698), rezultatul contabil, cheltuielile nedeductibile (tratamentele 2 si 6), protocolul peste limita (tratamentul 3: procentul din rezultatul
/// contabil plus cheltuielile de protocol), cheltuielile sociale peste limita (tratamentul 5: procentul din salarii), veniturile neimpozabile (4),
/// deducerile (manuale), rezultatul fiscal, pierderea de recuperat (din anii anteriori, cel mult procentul legal din profit; manuala o inlocuieste),
/// profitul impozabil, impozitul la cota, sponsorizarile scazute din impozit (cel mult procentele din cifra de afaceri si din impozit), creditele
/// fiscale (manuale) si impozitul declarat in trimestrele anterioare. Pentru microintreprinderi: veniturile fara cele neimpozabile, la cota
/// microintreprinderii, cu plafonul verificat (depasirea se arata pe randul MICRO_EXCEEDED).
/// </summary>
public static class ProfitTax
{
    public const decimal DefaultProfitRate = 16m;
    public const decimal DefaultMicroRate = 1m;
    public const decimal ProtocolLimitPercent = 2m;

    public static readonly string[] ManualRows = ["DEDUCTIONS", "LOSS", "CREDITS"];

    /// <summary>Calculul cu regulile de dinaintea versiunii C4.6b (fara limitele noi).</summary>
    public static ProfitTaxResult Compute(IReadOnlyList<ProfitTaxTurnover> turnover, IReadOnlyList<ProfitTaxManualRow> manual, byte regime, decimal rate,
        decimal priorTax, PrecisionInfo amounts) =>
        Compute(turnover, manual, regime, rate, priorTax, ProfitTaxRules.Legacy, new ProfitTaxBases(0m, 0m, 0m), amounts);

    public static ProfitTaxResult Compute(IReadOnlyList<ProfitTaxTurnover> turnover, IReadOnlyList<ProfitTaxManualRow> manual, byte regime, decimal rate,
        decimal priorTax, ProfitTaxRules rules, ProfitTaxBases bases, PrecisionInfo amounts)
    {
        ArgumentNullException.ThrowIfNull(turnover);
        ArgumentNullException.ThrowIfNull(manual);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(bases);
        decimal Net(char cls, params byte[] treatments) => turnover.Where(t => t.AccountClass == cls && (treatments.Length == 0 || treatments.Contains(t.TaxTreatment)))
            .Sum(t => t.Net);
        bool HasManual(string row) => manual.Any(m => m.RowCode == row);
        decimal Manual(string row) => manual.Where(m => m.RowCode == row).Sum(m => m.Amount);
        string? Reason(string row) => manual.FirstOrDefault(m => m.RowCode == row)?.Reason;

        var revenues = -Net('7');
        var lines = new List<ProfitTaxLine>();
        var order = 0;
        void Add(string code, string label, decimal amount, bool isManual = false) =>
            lines.Add(new ProfitTaxLine(code, label, ++order, isManual, PrecisionRounding.Magnitude(amount, amounts), isManual ? Reason(code) : null));

        if (regime == 2)
        {
            var nonTaxableMicro = -Net('7', 4);
            Add("REVENUES", "Venituri totale", revenues);
            Add("NON_TAXABLE", "Venituri neimpozabile", nonTaxableMicro);
            var microBase = Math.Max(0, revenues - nonTaxableMicro);
            Add("TAXABLE", "Baza impozabilă", microBase);
            // NET-14, exceptie: impozitul se calculeaza si se declara in lei intregi (D100, D101)
            var microTax = decimal.Round(microBase * rate / 100m, 0, MidpointRounding.AwayFromZero);
            Add("TAX", $"Impozit pe venit ({rate:0.##}%)", microTax);
            Add("PRIOR", "Impozit declarat în trimestrele anterioare", priorTax);
            var microDue = Math.Max(0, microTax - priorTax);
            Add("DUE", "Impozitul trimestrului", microDue);
            if (rules.MicroThresholdRon > 0 && revenues > rules.MicroThresholdRon)
            {
                // Plafonul depasit (art. 47, 52 Cod fiscal): din trimestrul depasirii firma datoreaza impozit pe profit; regimul se schimba din setari.
                Add("MICRO_EXCEEDED", string.Create(System.Globalization.CultureInfo.GetCultureInfo("ro-RO"), $"Plafonul de microîntreprindere ({rules.MicroThresholdRon:N0} lei) depășit: din acest trimestru se aplică impozitul pe profit"),
                    revenues - rules.MicroThresholdRon);
            }

            return new ProfitTaxResult(lines, microDue);
        }

        var expenses = Net('6');
        var result = revenues - expenses;
        var nonDeductible = Net('6', 2, 6);
        var protocol = Net('6', 3);
        var protocolLimit = Math.Max(0, (result + protocol) * rules.ProtocolPercent / 100m);
        var protocolOver = Math.Max(0, protocol - protocolLimit);
        var social = Net('6', 5);
        var socialOver = Math.Max(0, social - Math.Max(0, bases.SalaryExpense) * rules.SocialPercent / 100m);
        var nonTaxable = -Net('7', 4);
        Add("REVENUES", "Venituri totale", revenues);
        Add("EXPENSES", "Cheltuieli totale (fără impozitul pe profit)", expenses);
        Add("RESULT", "Rezultatul contabil", result);
        Add("NON_DEDUCTIBLE", "Cheltuieli nedeductibile (inclusiv sponsorizările)", nonDeductible);
        Add("PROTOCOL_OVER", $"Cheltuieli de protocol peste limita de {rules.ProtocolPercent:0.##}%", protocolOver);
        Add("SOCIAL_OVER", $"Cheltuieli sociale peste limita de {rules.SocialPercent:0.##}% din salarii", socialOver);
        Add("NON_TAXABLE", "Venituri neimpozabile", nonTaxable);
        var bookDepreciation = bases.BookDepreciation ?? 0m;
        var taxDepreciation = bases.TaxDepreciationDeductible ?? 0m;
        var taxableReserve = bases.RevaluationReserveTaxable ?? 0m;
        if (bases.BookDepreciation is not null || bases.TaxDepreciationDeductible is not null || bases.RevaluationReserveTaxable is not null)
        {
            Add("DEPRECIATION_BOOK", "Amortizarea contabilă a mijloacelor fixe (nedeductibilă, D101 rd. 28)", bookDepreciation);
            Add("DEPRECIATION_TAX", "Amortizarea fiscală deductibilă a mijloacelor fixe (D101 rd. 11)", taxDepreciation);
            Add("REVALUATION_RESERVE_TAXABLE", "Rezerva din reevaluare devenită impozabilă (element similar veniturilor, D101 rd. 8)", taxableReserve);
        }

        Add("DEDUCTIONS", "Deduceri și elemente similare", Manual("DEDUCTIONS"), true);
        var fiscalResult = result + nonDeductible + protocolOver + socialOver - nonTaxable - Manual("DEDUCTIONS") + bookDepreciation - taxDepreciation
            + taxableReserve;
        Add("FISCAL_RESULT", "Rezultatul fiscal (profit sau pierdere fiscală)", fiscalResult);
        Add("LOSS_AVAILABLE", "Pierderea fiscală din anii anteriori, de recuperat", bases.AvailableLoss);
        var loss = HasManual("LOSS") ? Manual("LOSS")
            : PrecisionRounding.Amount(Math.Min(Math.Max(0, bases.AvailableLoss), Math.Max(0, fiscalResult) * rules.LossProfitPercent / 100m), amounts);
        Add("LOSS", $"Pierderea fiscală recuperată (cel mult {rules.LossProfitPercent:0.##}% din profit)", loss, HasManual("LOSS"));
        var taxable = Math.Max(0, fiscalResult - loss);
        Add("TAXABLE", "Profitul impozabil", taxable);
        // NET-14, exceptie: impozitul se calculeaza si se declara in lei intregi (D100, D101)
        var tax = decimal.Round(taxable * rate / 100m, 0, MidpointRounding.AwayFromZero);
        Add("TAX", $"Impozit pe profit ({rate:0.##}%)", tax);
        var sponsorship = Math.Max(0, Net('6', 6));
        var sponsorshipCredit = PrecisionRounding.Amount(Math.Min(sponsorship, Math.Min(Math.Max(0, bases.NetTurnover) * rules.SponsorshipTurnoverPercent / 100m,
            tax * rules.SponsorshipTaxPercent / 100m)), amounts);
        Add("SPONSORSHIP", $"Sponsorizări scăzute din impozit (cel mult {rules.SponsorshipTurnoverPercent:0.##}% din cifra de afaceri și {rules.SponsorshipTaxPercent:0.##}% din impozit)",
            sponsorshipCredit);
        Add("CREDITS", "Alte credite fiscale (impozit plătit în străinătate, sponsorizări reportate)", Manual("CREDITS"), true);
        Add("PRIOR", "Impozit declarat în trimestrele anterioare", priorTax);
        var due = Math.Max(0, tax - sponsorshipCredit - Manual("CREDITS") - priorTax);
        Add("DUE", "Impozitul trimestrului", due);
        return new ProfitTaxResult(lines, due);
    }

    /// <summary>
    /// Pierderea fiscala de recuperat in anul dat (art. 31 Cod fiscal; C4.6b): pierderile anilor anteriori (rezultatul fiscal negativ al fisei anuale),
    /// fiecare in anii ei de recuperare, din care se scad pierderile recuperate in anii urmatori, in ordinea vechimii.
    /// </summary>
    public static decimal AvailableLoss(int year, IReadOnlyList<ProfitTaxYear> history)
    {
        ArgumentNullException.ThrowIfNull(history);
        var losses = history.Where(h => h.Year < year && h.FiscalResult < 0).OrderBy(h => h.Year)
            .Select(h => new LossLeft(h.Year, -h.FiscalResult, h.RecoveryYears)).ToList();
        foreach (var used in history.Where(h => h.Year < year && h.LossUsed > 0).OrderBy(h => h.Year))
        {
            var left = used.LossUsed;
            foreach (var l in losses.Where(l => l.Year < used.Year && used.Year <= l.Year + l.Years))
            {
                var take = Math.Min(left, l.Remaining);
                l.Remaining -= take;
                left -= take;
            }
        }

        return losses.Where(l => year <= l.Year + l.Years).Sum(l => l.Remaining);
    }

    private sealed class LossLeft(int year, decimal remaining, int years)
    {
        public int Year { get; } = year;

        public decimal Remaining { get; set; } = remaining;

        public int Years { get; } = years;
    }
}
