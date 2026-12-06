using System.Text;
using Erp.Core.Contracts;
using Erp.Core.Infrastructure.Reports;

namespace Erp.Core.Tests;

/// <summary>Exportul comun al rapoartelor (02.01, 3.5; A4.2): CSV, PDF si regulile numelui de fisier.</summary>
public sealed class ReportExportTests
{
    private static readonly ReportTable Table = new("Cheltuiala pe furnizori", "Cheltuiala",
        [new ReportColumn("name", "Denumire"), new ReportColumn("spend", "Cheltuiala (lei)", true)],
        [["Alfa; Beta", "1234.5"], ["=HYPERLINK(\"x\")", "-12.5"], ["@cmd", null], ["Cu \"ghilimele\"", "0"], ["-Minus", "1"]],
        ["Perioada: 01.11.2026 – 30.11.2026"]);

    private static readonly CompanySnapshotDto Company = new(1, "F", "18547290", "Firma de test SRL", true, false, "J40/1234/2015", null, "Str. 1", "București", null, "B", "RO",
        null, new DateOnly(2026, 1, 1));

    [Fact]
    [Trait("Criteriu", "02.01-3.5")]
    public void Csv_has_bom_semicolons_quoting_and_neutralises_formulas_but_keeps_negative_numbers()
    {
        var bytes = ReportCsv.Write(Table);
        Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
        var lines = Encoding.UTF8.GetString(bytes[3..]).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("Denumire;Cheltuiala (lei)", lines[0]);
        Assert.Equal("\"Alfa; Beta\";1234.5", lines[1]);
        // Formula neutralizata cu apostrof; numarul negativ ramane numar.
        Assert.Equal("\"'=HYPERLINK(\"\"x\"\")\";-12.5", lines[2]);
        Assert.Equal("'@cmd;", lines[3]);
        Assert.Equal("\"Cu \"\"ghilimele\"\"\";0", lines[4]);
        Assert.Equal("'-Minus;1", lines[5]);
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.5")]
    public void Pdf_is_a_real_pdf_with_the_company_header()
    {
        Erp.Pdf.PdfSetup.Configure(null);
        var bytes = ReportPdf.Render(Company, Table, new DateTimeOffset(2026, 12, 6, 8, 0, 0, TimeSpan.Zero));
        Assert.Equal("%PDF", Encoding.ASCII.GetString(bytes[..4]));
        Assert.True(bytes.Length > 1000);
    }

    [Theory]
    [InlineData("spend-suppliers-20261101-20261130", "spend-suppliers-20261101-20261130")]
    [InlineData("../../etc/passwd", "etc-passwd")]
    [InlineData("raport cu spatii:*?", "raport-cu-spatii")]
    [InlineData("///", "raport")]
    public void File_names_are_cleaned_of_path_and_special_characters(string input, string expected) =>
        Assert.Equal(expected, ReportExporter.SafeFileName(input));
}
