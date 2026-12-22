using System.Globalization;
using System.Text;
using System.Xml;
using Erp.Core.Contracts;
using Erp.Finance.Application.Declarations;
using Erp.Finance.Domain;

namespace Erp.Finance.Infrastructure.Declarations;

/// <summary>
/// Fisierul XML al D100 pentru impozitul pe profit sau pe veniturile microintreprinderii (C4.6b): antetul firmei (luna sfarsitului trimestrului,
/// anul, declarantul nu se completeaza aici), un element <c>obligatie</c> cu codul obligatiei din regulile versionate (fin.ProfitTaxRule:
/// D100_CODE_PROFIT, D100_CODE_MICRO), scadenta, impozitul datorat (suma_dat), impozitul de plata (suma_plata), cota microintreprinderii si suma de
/// control totalPlata_A (suma tuturor sumelor). Codul bugetar, numarul de evidenta si declarantul lipsesc inca: alinierea la structura ANAF si
/// validarea cu DUKIntegrator, ca la D101, sunt in RAMAS 4.5.
/// </summary>
public sealed class D100XmlGenerator(ICompanyDirectory companies, IProfitTaxStore profitTax) : ITaxReturnFileGenerator
{
    public const string Namespace = "mfp:anaf:dgti:d100:declaratie:v2";

    public string FormCode => "D100";

    public async Task<TaxFile> GenerateAsync(int companyId, TaxReturnDto taxReturn, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(taxReturn);
        var company = await companies.GetAtAsync(companyId, taxReturn.PeriodTo, ct).ConfigureAwait(false);
        var sheet = await profitTax.GetAsync(companyId, null, null, taxReturn.PeriodTo, ct).ConfigureAwait(false)
            ?? throw new ErpException(ErpErrorKind.Conflict, "FIN_PROFIT_TAX_MISSING", "Calculați întâi fișa impozitului pe profit a perioadei.");
        var rules = await profitTax.RulesAsync(taxReturn.PeriodTo, ct).ConfigureAwait(false);
        var code = (int)(sheet.Regime == 2 ? rules.GetValueOrDefault("D100_CODE_MICRO", 121m) : rules.GetValueOrDefault("D100_CODE_PROFIT", 103m));
        var lines = taxReturn.Lines.ToDictionary(l => l.RowCode, l => Money.ParseOptional(l.ManualValue ?? l.CalculatedValue) ?? 0, StringComparer.Ordinal);
        var content = Write(company, taxReturn.PeriodTo, code, taxReturn.DueDate, lines.GetValueOrDefault("TAX"), lines.GetValueOrDefault("DUE"),
            sheet.Regime == 2 ? sheet.TaxRate : null);
        return new TaxFile($"D100_{company.FiscalCode}_{taxReturn.PeriodTo:yyyy-MM}.xml", content);
    }

    /// <summary>
    /// Impozitul datorat cumulat (TAX) si cel de plata in trimestru (DUE); suma deductibila (suma_ded) este impozitul declarat anterior plus
    /// creditele si sponsorizarile, adica diferenta dintre cele doua.
    /// </summary>
    public static byte[] Write(CompanySnapshotDto company, DateOnly periodTo, int obligationCode, DateOnly? dueDate, decimal tax, decimal due, decimal? microRate)
    {
        ArgumentNullException.ThrowIfNull(company);
        var owed = Lei(tax);
        var pay = Lei(due);
        var deducted = Math.Max(0, owed - pay);
        using var stream = new MemoryStream();
        using (var xml = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true }))
        {
            xml.WriteStartDocument();
            xml.WriteStartElement("declaratie100", Namespace);
            Attr(xml, "luna", periodTo.Month);
            Attr(xml, "an", periodTo.Year);
            xml.WriteAttributeString("d_anulare", "0");
            xml.WriteAttributeString("cui", company.FiscalCode);
            xml.WriteAttributeString("den", company.Name);
            xml.WriteAttributeString("adresa", $"{company.Address}, {company.City}");
            Attr(xml, "totalPlata_A", owed + deducted + pay);
            xml.WriteStartElement("obligatie", Namespace);
            xml.WriteAttributeString("cod_oblig", obligationCode.ToString(CultureInfo.InvariantCulture));
            if (dueDate is { } d)
            {
                xml.WriteAttributeString("scadenta", d.ToString("d.M.yyyy", CultureInfo.InvariantCulture));
            }

            Attr(xml, "suma_dat", owed);
            Attr(xml, "suma_ded", deducted);
            Attr(xml, "suma_plata", pay);
            Attr(xml, "suma_rest", 0);
            if (microRate is { } rate)
            {
                xml.WriteAttributeString("cota", rate.ToString("0.##", CultureInfo.InvariantCulture));
            }

            xml.WriteEndElement();
            xml.WriteEndElement();
            xml.WriteEndDocument();
        }

        return stream.ToArray();
    }

    // NET-14, exceptie: declaratia se depune in lei intregi (schema ANAF)
    internal static long Lei(decimal value) => (long)Math.Round(value, 0, MidpointRounding.AwayFromZero);

    internal static void Attr(XmlWriter xml, string name, long value) => xml.WriteAttributeString(name, value.ToString(CultureInfo.InvariantCulture));
}

/// <summary>Declarantul si codul CAEN din D101 (setarile Fin.Tax.*, VatSettings), obligatorii la DUKIntegrator.</summary>
public sealed record D101Declarant(string LastName, string FirstName, string Function, string Caen);

/// <summary>
/// Fisierul XML al D101 (C4.6b) din fisa anului financiar, in structura ANAF pentru anii incheiati din 2024 (OPANAF 206/2025, corectata la 26.01.2026;
/// spatiul de nume v10), validat cu DUKIntegrator (D101Validator J11.0.4, 13.12.2026; 02.15 plan 5.4). Antetul: optiunile nebifate (d_rec, d_reg,
/// d_anulare, d_succ, d_alte, d_reglem), perioada (luna_i, an_i, luna, an, Data_I, Data_S), codul obligatiei (D101_CODE din regulile versionate),
/// scadenta (ZZLLAA: ziua 25 a lunii a sasea dupa sfarsitul exercitiului, regula R17), codul bugetar, numarul de evidenta a platii (11 + obligatia + 01 +
/// LLAA + scadenta + 0 + 000 + suma cifrelor), declarantul si CAEN din setari, CIF-ul fara „RO”. Randurile: P1/P2/P3 veniturile, cheltuielile si diferenta
/// (fara separarea activitatii financiare, P4-P6 zero), P7 rezultatul brut, P8 elementele similare veniturilor (rezerva din reevaluare devenita impozabila,
/// 02.15 M4.4), P10 = P7 + P8 (P9 zero), P11 amortizarea fiscala, P15 celelalte deduceri, P16 totalul deducerilor, P20/P21 veniturile neimpozabile, P22,
/// P26 protocolul peste limita, P28 amortizarea contabila, P33 celelalte cheltuieli nedeductibile (inclusiv cele sociale peste limita), P34 totalul lor,
/// P35/P38a rezultatul fiscal, P39/P39a pierderea de recuperat si cea recuperata, P40/P40a profitul impozabil sau pierderea, P41/P411 impozitul,
/// P42/P421 creditele, P43/P431 sponsorizarile, P48/P481 impozitul anual, P50 impozitul declarat in D100, P52/P53 de plata sau de recuperat.
/// </summary>
public sealed class D101XmlGenerator(ICompanyDirectory companies, IProfitTaxStore profitTax, IVatSettingsStore settings) : ITaxReturnFileGenerator
{
    public const string Namespace = "mfp:anaf:dgti:d101:declaratie:v10";

    /// <summary>Codul bugetar al impozitului pe profit din structura ANAF a D101 (DUKIntegrator nu il verifica).</summary>
    public const string BudgetCode = "20470101XX";

    public string FormCode => "D101";

    public async Task<TaxFile> GenerateAsync(int companyId, TaxReturnDto taxReturn, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(taxReturn);
        var company = await companies.GetAtAsync(companyId, taxReturn.PeriodTo, ct).ConfigureAwait(false);
        var rules = await profitTax.RulesAsync(taxReturn.PeriodTo, ct).ConfigureAwait(false);
        async Task<string> Setting(string code) => (await settings.GetAsync(companyId, code, ct).ConfigureAwait(false))?.Trim() ?? "";
        var declarant = new D101Declarant(await Setting(VatSettings.DeclarantLastNameSetting).ConfigureAwait(false),
            await Setting(VatSettings.DeclarantFirstNameSetting).ConfigureAwait(false), await Setting(VatSettings.DeclarantFunctionSetting).ConfigureAwait(false),
            await Setting(VatSettings.CaenSetting).ConfigureAwait(false));
        if (declarant.LastName.Length == 0 || declarant.FirstName.Length == 0 || declarant.Function.Length == 0 || declarant.Caen.Length == 0)
        {
            throw new ErpException(ErpErrorKind.Conflict, "FIN_D101_DECLARANT_MISSING",
                "Completați în setările declarațiilor numele, prenumele și funcția declarantului și codul CAEN, cerute de D101.");
        }

        var lines = taxReturn.Lines.ToDictionary(l => l.RowCode, l => Money.ParseOptional(l.ManualValue ?? l.CalculatedValue) ?? 0, StringComparer.Ordinal);
        var content = Write(company, taxReturn.PeriodFrom, taxReturn.PeriodTo, (int)rules.GetValueOrDefault("D101_CODE", 103m), lines, declarant);
        return new TaxFile($"D101_{company.FiscalCode}_{taxReturn.PeriodTo:yyyy}.xml", content);
    }

    /// <summary>Randurile P din randurile fisei anuale (codurile ProfitTax); cele lipsa sunt zero.</summary>
    public static IReadOnlyList<(string Name, long Value)> Rows(IReadOnlyDictionary<string, decimal> sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        long L(string code) => D100XmlGenerator.Lei(sheet.TryGetValue(code, out var v) ? v : 0);
        var revenues = L("REVENUES");
        var expenses = L("EXPENSES");
        var result = revenues - expenses;
        var taxDepreciation = L("DEPRECIATION_TAX");
        var otherDeductions = L("DEDUCTIONS");
        var deductions = taxDepreciation + otherDeductions;
        var nonTaxable = L("NON_TAXABLE");
        var similarIncome = L("REVALUATION_RESERVE_TAXABLE");
        var adjusted = result + similarIncome;
        var profit = adjusted - deductions - nonTaxable;
        var protocol = L("PROTOCOL_OVER");
        var bookDepreciation = L("DEPRECIATION_BOOK");
        var otherNonDeductible = L("NON_DEDUCTIBLE") + L("SOCIAL_OVER");
        var nonDeductible = protocol + bookDepreciation + otherNonDeductible;
        var fiscal = profit + nonDeductible;
        var lossUsed = L("LOSS");
        var taxable = Math.Max(0, fiscal - lossUsed);
        var tax = L("TAX");
        var credits = L("CREDITS");
        var sponsorship = L("SPONSORSHIP");
        var annual = Math.Max(0, tax - credits - sponsorship);
        var prior = L("PRIOR");
        return
        [
            ("P1", revenues), ("P2", expenses), ("P3", result), ("P4", 0), ("P5", 0), ("P6", 0), ("P7", result), ("P8", similarIncome), ("P9", 0), ("P10", adjusted),
            ("P11", taxDepreciation), ("P15", otherDeductions), ("P16", deductions), ("P20", nonTaxable), ("P21", nonTaxable), ("P22", profit), ("P26", protocol),
            ("P28", bookDepreciation), ("P33", otherNonDeductible), ("P34", nonDeductible), ("P35", fiscal), ("P38a", fiscal), ("P39", L("LOSS_AVAILABLE")),
            ("P39a", lossUsed), ("P40", taxable), ("P40a", fiscal < 0 ? -fiscal : 0), ("P41", tax), ("P411", tax), ("P42", credits), ("P421", credits),
            ("P43", sponsorship), ("P431", sponsorship), ("P48", annual), ("P481", annual), ("P50", prior), ("P52", Math.Max(0, annual - prior)),
            ("P53", Math.Max(0, prior - annual)),
        ];
    }

    /// <summary>Scadenta platii (regula R17): ziua 25 a lunii a sasea dupa luna sfarsitului exercitiului (anii 2022+), a treia la d_reglem.</summary>
    public static DateOnly DueDate(DateOnly to) => new DateOnly(to.Year, to.Month, 25).AddMonths(6);

    /// <summary>
    /// Numarul de evidenta a platii: 11, codul obligatiei, 01, luna si anul sfarsitului exercitiului (LLAA), scadenta (ZZLLAA), 0 (fara dizolvare), 000 si
    /// ultimele doua cifre ale sumei primelor 21 de cifre.
    /// </summary>
    public static string PaymentNumber(int obligationCode, DateOnly to, DateOnly due)
    {
        var head = string.Create(CultureInfo.InvariantCulture, $"11{obligationCode:000}01{to:MMyy}{due:ddMMyy}0000");
        var sum = head.Sum(c => c - '0');
        return head + (sum % 100).ToString("00", CultureInfo.InvariantCulture);
    }

    public static byte[] Write(CompanySnapshotDto company, DateOnly from, DateOnly to, int obligationCode, IReadOnlyDictionary<string, decimal> sheet,
        D101Declarant declarant)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(declarant);
        var rows = Rows(sheet);
        var due = DueDate(to);
        using var stream = new MemoryStream();
        using (var xml = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true }))
        {
            xml.WriteStartDocument();
            xml.WriteStartElement("declaratie101", Namespace);
            foreach (var option in (string[])["d_rec", "d_reg", "d_anulare", "d_succ", "d_alte", "d_reglem"])
            {
                xml.WriteAttributeString(option, "0");
            }

            xml.WriteAttributeString("cod_obligatie", obligationCode.ToString(CultureInfo.InvariantCulture));
            D100XmlGenerator.Attr(xml, "luna_i", from.Month);
            D100XmlGenerator.Attr(xml, "an_i", from.Year);
            D100XmlGenerator.Attr(xml, "luna", to.Month);
            D100XmlGenerator.Attr(xml, "an", to.Year);
            xml.WriteAttributeString("Data_I", from.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture));
            xml.WriteAttributeString("Data_S", to.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture));
            xml.WriteAttributeString("scadenta", due.ToString("ddMMyy", CultureInfo.InvariantCulture));
            xml.WriteAttributeString("cod_bug", BudgetCode);
            xml.WriteAttributeString("nr_evid", PaymentNumber(obligationCode, to, due));
            xml.WriteAttributeString("nume_declar", declarant.LastName);
            xml.WriteAttributeString("prenume_declar", declarant.FirstName);
            xml.WriteAttributeString("functie_declar", declarant.Function);
            xml.WriteAttributeString("cif", FiscalDigits(company.FiscalCode));
            xml.WriteAttributeString("caen", declarant.Caen);
            xml.WriteAttributeString("denumire", company.Name);
            xml.WriteAttributeString("adresa", $"{company.Address}, {company.City}");
            foreach (var (name, value) in rows)
            {
                D100XmlGenerator.Attr(xml, name, value);
            }

            // Suma de control (R19): randurile principale, fara subrandurile „din care” si fara P38a-P40a.
            D100XmlGenerator.Attr(xml, "totalPlata_A", rows.Where(r => !r.Name.EndsWith('a') && r.Name.Length <= 3).Sum(r => r.Value));
            xml.WriteEndElement();
            xml.WriteEndDocument();
        }

        return stream.ToArray();
    }

    /// <summary>CIF-ul numeric al firmei (fara prefixul „RO” al platitorului de TVA).</summary>
    internal static string FiscalDigits(string fiscalCode) => string.Concat(fiscalCode.Where(char.IsAsciiDigit));
}
