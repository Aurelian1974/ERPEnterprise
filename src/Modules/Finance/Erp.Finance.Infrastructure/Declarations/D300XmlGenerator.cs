using System.Globalization;
using System.Text;
using System.Xml;
using Erp.Core.Contracts;
using Erp.Finance.Application.Declarations;
using Erp.Finance.Domain;
using Erp.Finance.Domain.Declarations;

namespace Erp.Finance.Infrastructure.Declarations;

/// <summary>
/// Fisierul XML al decontului de TVA (C4 3.4, 4.1 pasul 4): antetul firmei la sfarsitul perioadei, luna, anul, tipul decontului dupa
/// lungimea perioadei, randurile formularului dupa maparea versiunii in vigoare (fin.TaxFormRowMapping, C4.3b: R{rand}_1 baza, R{rand}_2 TVA, in
/// lei intregi), pro-rata si optiunea de rambursare a soldului negativ. Validarea cu DUKIntegrator si PDF-ul cu XML-ul atasat vin de la Integrari
/// (02.14); pana atunci XML-ul se valideaza doar structural, iar numele atributelor se confirma pe XSD-ul versiunii (RAMAS 4).
/// </summary>
public sealed class D300XmlGenerator(ICompanyDirectory companies, ITaxReturnStore store) : ITaxReturnFileGenerator
{
    public const string Namespace = "mfp:anaf:dgti:d300:declaratie:v11";

    public string FormCode => "D300";

    public async Task<TaxFile> GenerateAsync(int companyId, TaxReturnDto taxReturn, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(taxReturn);
        var company = await companies.GetAtAsync(companyId, taxReturn.PeriodTo, ct).ConfigureAwait(false);
        var mapping = await store.FormMappingAsync(FormCode, taxReturn.PeriodFrom, ct).ConfigureAwait(false);
        var lines = taxReturn.Lines.Select(l => new TaxLine(l.RowCode, l.ColumnCode, l.Label, 0, Money.ParseOptional(l.ManualValue ?? l.CalculatedValue) ?? 0)).ToList();
        var prorata = lines.FirstOrDefault(l => l is { RowCode: "PRORATA", ColumnCode: "PERCENT" })?.Value;
        var refundable = (Money.ParseOptional(taxReturn.AmountRefundable) ?? 0) != 0;
        var content = Write(company, taxReturn.PeriodFrom, taxReturn.PeriodTo, D300Layout.Aggregate(lines, mapping), mapping.XmlNamespace ?? Namespace, prorata,
            refundable ? taxReturn.RefundRequested : null);
        return new TaxFile($"D300_{company.FiscalCode}_{taxReturn.PeriodFrom:yyyy-MM}.xml", content);
    }

    public static byte[] Write(CompanySnapshotDto company, DateOnly from, DateOnly to, IReadOnlyList<FormRowValue> rows, string xmlNamespace = Namespace,
        decimal? prorataPercent = null, bool? refundRequested = null)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(rows);
        var months = (to.Year - from.Year) * 12 + to.Month - from.Month + 1;
        using var stream = new MemoryStream();
        using (var xml = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true }))
        {
            xml.WriteStartDocument();
            xml.WriteStartElement("declaratie300", xmlNamespace);
            Attr(xml, "luna", to.Month);
            Attr(xml, "an", to.Year);
            xml.WriteAttributeString("tip_decont", months switch { 1 => "L", 3 => "T", 6 => "S", _ => "A" });
            xml.WriteAttributeString("cui", company.FiscalCode);
            xml.WriteAttributeString("den", company.Name);
            xml.WriteAttributeString("adresa", $"{company.Address}, {company.City}");
            if (prorataPercent is { } prorata)
            {
                xml.WriteAttributeString("pro_rata", prorata.ToString("0.##", CultureInfo.InvariantCulture));
            }

            if (refundRequested is { } refund)
            {
                xml.WriteAttributeString("solicit_ramb", refund ? "D" : "N");
            }

            foreach (var row in rows)
            {
                if (row.Base != 0)
                {
                    Attr(xml, $"R{row.RowCode.Replace('.', '_')}_1", Lei(row.Base));
                }

                if (row.Vat != 0 || row.Always)
                {
                    Attr(xml, $"R{row.RowCode.Replace('.', '_')}_2", Lei(row.Vat));
                }
            }

            Attr(xml, "totalPlata_A", rows.Sum(r => Lei(r.Base) + Lei(r.Vat)));
            xml.WriteEndElement();
            xml.WriteEndDocument();
        }

        return stream.ToArray();
    }

    // NET-14, exceptie: declaratia se depune in lei intregi (schema ANAF)
    private static long Lei(decimal value) => (long)Math.Round(value, 0, MidpointRounding.AwayFromZero);

    private static void Attr(XmlWriter xml, string name, long value) => xml.WriteAttributeString(name, value.ToString(CultureInfo.InvariantCulture));
}
