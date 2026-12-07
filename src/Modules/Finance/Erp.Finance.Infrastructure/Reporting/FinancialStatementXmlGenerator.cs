using System.Globalization;
using System.Text;
using System.Xml;
using Erp.Core.Contracts;
using Erp.Finance.Application.Reporting;
using Erp.Finance.Domain;
using Erp.Finance.Domain.Reporting;

namespace Erp.Finance.Infrastructure.Reporting;

/// <summary>
/// Fisierul XML al situatiilor financiare anuale (C5.2b; OMF 2036/2025, structura ANAF S1002 / S1003 / S1005): radacina Bilant100x a variantei,
/// antetul firmei (luna, anul, CUI, denumirea, adresa, registrul comertului, tipul bilantului, bifa situatiilor anuale, suma de control
/// totalPlata_A = capitalul), F10 si F20 cu atributele F10_RRRC (coloana 1 inceputul / anul precedent, 2 sfarsitul / anul curent), F30 cu rezultatul
/// (unitati cu profit / pierdere / fara rezultat, completat automat) si valorile manuale. F40 nu intra in fisier: numerotarea ordinului MF (rd.
/// 01-56) difera de cea din structura ANAF (rd. 1-53), de confirmat. Datele de identificare fara sursa in ERP (CAEN, judet, forma de proprietate,
/// administrator, intocmit, audit) si bifa aprobarii se completeaza in formularul PDF ANAF (Import XML) sau la validare (Integrari, 02.14);
/// namespace-ul se confirma pe XSD-ul versiunii (RAMAS 4).
/// </summary>
public sealed class FinancialStatementXmlGenerator(ICompanyDirectory companies) : IFinancialStatementFileGenerator
{
    /// <summary>Randurile pe care structura ANAF le cere goale (venituri / cheltuieli ale entitatilor radiate, impozitul specific).</summary>
    private static readonly HashSet<string> NullRows = new(StringComparer.Ordinal) { "F20.05", "F20.38", "F20.67" };

    public static string Namespace(string variant) => $"mfp:anaf:dgti:s{Form(variant)}:declaratie:v15";

    public async Task<(string FileName, byte[] Content)> GenerateAsync(int companyId, FinancialStatementDto statement, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(statement);
        var variant = statement.Variant ?? throw new InvalidOperationException("Situațiile dinainte de 2025 nu au structura XML curentă.");
        var company = await companies.GetAtAsync(companyId, new DateOnly(statement.Year, 12, 31), ct).ConfigureAwait(false);
        return ($"S{Form(variant)}_{company.FiscalCode}_{statement.Year}.xml", Write(company, statement));
    }

    public static byte[] Write(CompanySnapshotDto company, FinancialStatementDto statement)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(statement);
        var variant = statement.Variant!;
        var ns = Namespace(variant);
        var lines = statement.Lines.ToDictionary(l => l.RowCode, StringComparer.Ordinal);
        long Value(string row) => lines.TryGetValue(row, out var l) ? StatementLei(l.CurrentYear) : 0;
        using var stream = new MemoryStream();
        using (var xml = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true }))
        {
            xml.WriteStartDocument();
            xml.WriteStartElement($"Bilant{Form(variant)}", ns);
            xml.WriteAttributeString("luna", statement.Kind == 1 ? "12" : "6");
            Attr(xml, "an", statement.Year);
            xml.WriteAttributeString("cui", company.FiscalCode);
            xml.WriteAttributeString("den", company.Name);
            xml.WriteAttributeString("adresa", $"{company.Address}, {company.City}");
            xml.WriteAttributeString("regCom", company.TradeRegisterNo);
            xml.WriteAttributeString("bifa_art27", "0");
            xml.WriteAttributeString("tipBIL", variant);
            Attr(xml, "totalPlata_A", Value(variant == "BL" ? "F10.85" : "F10.29"));
            foreach (var form in new[] { "F10", "F20" })
            {
                xml.WriteStartElement(form, ns);
                foreach (var l in statement.Lines.Where(l => l.FormCode == form && !NullRows.Contains(l.RowCode)))
                {
                    if (StatementMath.ElementCode(l.RowCode, 1) is { } prior)
                    {
                        Attr(xml, prior, StatementLei(l.PriorYear));
                        Attr(xml, StatementMath.ElementCode(l.RowCode, 2)!, StatementLei(l.CurrentYear));
                    }
                }

                xml.WriteEndElement();
            }

            xml.WriteStartElement("F30", ns);
            var (profitRow, lossRow) = variant == "UU" ? ("F20.08", "F20.09") : ("F20.69", "F20.70");
            var (profit, loss) = (Value(profitRow), Value(lossRow));
            Attr(xml, "F30_0011", profit > 0 ? 1 : 0);
            Attr(xml, "F30_0012", profit > 0 ? profit : 0);
            Attr(xml, "F30_0021", profit <= 0 && loss > 0 ? 1 : 0);
            Attr(xml, "F30_0022", profit <= 0 && loss > 0 ? loss : 0);
            Attr(xml, "F30_0031", profit <= 0 && loss <= 0 ? 1 : 0);
            Attr(xml, "F30_0032", 0);
            foreach (var m in statement.ManualValues.OrderBy(m => m.ElementCode, StringComparer.Ordinal))
            {
                Attr(xml, m.ElementCode, StatementLei(m.Amount));
            }

            xml.WriteEndElement();
            xml.WriteEndElement();
            xml.WriteEndDocument();
        }

        return stream.ToArray();
    }

    private static string Form(string variant) => variant switch { "BL" => "1002", "BS" => "1003", _ => "1005" };

    private static long StatementLei(string? amount) => (long)StatementMath.Lei(Money.ParseOptional(amount) ?? 0);

    private static void Attr(XmlWriter xml, string name, long value) => xml.WriteAttributeString(name, value.ToString(CultureInfo.InvariantCulture));
}
