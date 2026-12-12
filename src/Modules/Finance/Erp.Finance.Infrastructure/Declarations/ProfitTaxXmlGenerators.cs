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
/// control totalPlata_A (suma tuturor sumelor). Codul bugetar, numarul de evidenta si declarantul se completeaza la validarea cu DUKIntegrator
/// (Integrari, 02.14); numele atributelor se confirma pe XSD-ul versiunii (RAMAS 4).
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

    internal static long Lei(decimal value) => (long)Math.Round(value, 0, MidpointRounding.AwayFromZero);

    internal static void Attr(XmlWriter xml, string name, long value) => xml.WriteAttributeString(name, value.ToString(CultureInfo.InvariantCulture));
}

/// <summary>
/// Fisierul XML al D101 (C4.6b) din fisa trimestrului 4 a anului financiar: perioada (luna_i, an_i, luna, an, Data_I, Data_S), codul obligatiei
/// (D101_CODE din regulile versionate) si randurile P ale formularului din randurile fisei: P1/P2/P3 veniturile, cheltuielile si diferenta (fara
/// separarea activitatii financiare, P4-P6 zero), P7 rezultatul contabil, P8 elementele similare veniturilor (rezerva din reevaluare devenita
/// impozabila, 02.15 M4.4; fara subrandurile P081-P084, toate zero), P10 = P7 + P8 (P9 zero), P16 deducerile, P21 veniturile neimpozabile, P22, P34 cheltuielile
/// nedeductibile (inclusiv protocolul si cheltuielile sociale peste limita), P35/P38a rezultatul fiscal, P39/P39a pierderea de recuperat si cea
/// recuperata, P40/P40a profitul impozabil sau pierderea, P41/P411 impozitul, P42/P421 creditele, P43/P431 sponsorizarile, P48/P481 impozitul anual,
/// P50 impozitul declarat in D100, P52/P53 de plata sau de recuperat. Codul bugetar, numarul de evidenta, CAEN si declarantul se completeaza la
/// validarea cu DUKIntegrator (02.14); numele si formulele randurilor se confirma pe XSD-ul versiunii (RAMAS 4).
/// </summary>
public sealed class D101XmlGenerator(ICompanyDirectory companies, IProfitTaxStore profitTax) : ITaxReturnFileGenerator
{
    public const string Namespace = "mfp:anaf:dgti:d101:declaratie:v10";

    public string FormCode => "D101";

    public async Task<TaxFile> GenerateAsync(int companyId, TaxReturnDto taxReturn, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(taxReturn);
        var company = await companies.GetAtAsync(companyId, taxReturn.PeriodTo, ct).ConfigureAwait(false);
        var rules = await profitTax.RulesAsync(taxReturn.PeriodTo, ct).ConfigureAwait(false);
        var lines = taxReturn.Lines.ToDictionary(l => l.RowCode, l => Money.ParseOptional(l.ManualValue ?? l.CalculatedValue) ?? 0, StringComparer.Ordinal);
        var content = Write(company, taxReturn.PeriodFrom, taxReturn.PeriodTo, (int)rules.GetValueOrDefault("D101_CODE", 103m), lines);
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
        var deductions = L("DEDUCTIONS") + L("DEPRECIATION_TAX");
        var nonTaxable = L("NON_TAXABLE");
        var similarIncome = L("REVALUATION_RESERVE_TAXABLE");
        var adjusted = result + similarIncome;
        var profit = adjusted - deductions - nonTaxable;
        var nonDeductible = L("NON_DEDUCTIBLE") + L("PROTOCOL_OVER") + L("SOCIAL_OVER") + L("DEPRECIATION_BOOK");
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
            ("P1", revenues), ("P2", expenses), ("P3", result), ("P4", 0), ("P5", 0), ("P6", 0), ("P7", result), ("P8", similarIncome), ("P10", adjusted), ("P16", deductions),
            ("P21", nonTaxable), ("P22", profit), ("P34", nonDeductible), ("P35", fiscal), ("P38a", fiscal), ("P39", L("LOSS_AVAILABLE")), ("P39a", lossUsed),
            ("P40", taxable), ("P40a", fiscal < 0 ? -fiscal : 0), ("P41", tax), ("P411", tax), ("P42", credits), ("P421", credits), ("P43", sponsorship),
            ("P431", sponsorship), ("P48", annual), ("P481", annual), ("P50", prior), ("P52", Math.Max(0, annual - prior)), ("P53", Math.Max(0, prior - annual)),
        ];
    }

    public static byte[] Write(CompanySnapshotDto company, DateOnly from, DateOnly to, int obligationCode, IReadOnlyDictionary<string, decimal> sheet)
    {
        ArgumentNullException.ThrowIfNull(company);
        var rows = Rows(sheet);
        using var stream = new MemoryStream();
        using (var xml = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true }))
        {
            xml.WriteStartDocument();
            xml.WriteStartElement("declaratie101", Namespace);
            xml.WriteAttributeString("d_rec", "0");
            xml.WriteAttributeString("d_anulare", "0");
            xml.WriteAttributeString("cod_obligatie", obligationCode.ToString(CultureInfo.InvariantCulture));
            D100XmlGenerator.Attr(xml, "luna_i", from.Month);
            D100XmlGenerator.Attr(xml, "an_i", from.Year);
            D100XmlGenerator.Attr(xml, "luna", to.Month);
            D100XmlGenerator.Attr(xml, "an", to.Year);
            xml.WriteAttributeString("Data_I", from.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture));
            xml.WriteAttributeString("Data_S", to.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture));
            xml.WriteAttributeString("cif", company.FiscalCode);
            xml.WriteAttributeString("denumire", company.Name);
            xml.WriteAttributeString("adresa", $"{company.Address}, {company.City}");
            foreach (var (name, value) in rows)
            {
                D100XmlGenerator.Attr(xml, name, value);
            }

            // Suma de control: randurile principale P1-P53, fara subranduri si fara P38a.
            D100XmlGenerator.Attr(xml, "totalPlata_A", rows.Where(r => !r.Name.EndsWith('a') && r.Name.Length <= 3).Sum(r => r.Value));
            xml.WriteEndElement();
            xml.WriteEndDocument();
        }

        return stream.ToArray();
    }
}
