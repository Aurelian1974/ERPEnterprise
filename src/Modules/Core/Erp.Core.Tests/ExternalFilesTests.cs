using System.IO.Compression;
using System.Text;
using System.Xml;
using Erp.Core.Contracts;
using Erp.Testing.Sql;

namespace Erp.Core.Tests;

/// <summary>Fisierele primite din afara: limita arhivelor dupa dezarhivare (SEC-05), XML-ul fara DTD (SEC-01), celulele CSV.</summary>
public sealed class ExternalFilesTests
{
    private const long Limit = 1024 * 1024;

    private static byte[] Zip(params int[] sizes)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var size in sizes)
            {
                using var entry = zip.CreateEntry($"f{size}.xml").Open();
                entry.Write(new byte[size]);
            }
        }

        return buffer.ToArray();
    }

    [Fact]
    [Trait("Criteriu", "SEC-05")]
    public void The_limit_counts_the_expanded_size_of_all_the_files_not_the_size_of_the_archive()
    {
        var bomb = Zip(600_000, 600_001);
        Assert.True(bomb.Length < 10_000);
        Assert.True(ArchiveLimits.ExpandsBeyond(bomb, Limit));
        Assert.False(ArchiveLimits.ExpandsBeyond(Zip((int)Limit), Limit));
        Assert.True(ArchiveLimits.ExpandsBeyond(Zip((int)Limit + 1), Limit));
    }

    [Fact]
    [Trait("Criteriu", "SEC-05")]
    public void An_archive_that_declares_less_than_it_holds_gives_only_what_it_declares()
    {
        var lying = TestArchives.Declaring("a.xml", new byte[5_000_000], 1_000);
        Assert.False(ArchiveLimits.ExpandsBeyond(lying, Limit));

        using var zip = new ZipArchive(new MemoryStream(lying), ZipArchiveMode.Read);
        using var entry = zip.Entries[0].Open();
        using var read = new MemoryStream();
        try
        {
            entry.CopyTo(read);
        }
        catch (InvalidDataException)
        {
            // Si refuzul arhivei e bun; important e ca nu se citeste peste marimea declarata.
        }

        Assert.True(read.Length <= 1_000);
    }

    [Theory]
    [Trait("Criteriu", "SEC-05")]
    [InlineData(CompressionLevel.NoCompression, 1_000)]
    [InlineData(CompressionLevel.NoCompression, 0)]
    [InlineData(CompressionLevel.Optimal, 0)]
    public void An_archive_never_gives_more_than_the_size_it_was_counted_with(CompressionLevel level, int declared)
    {
        var lying = TestArchives.Declaring("a.xml", new byte[5_000_000], (uint)declared, level);
        if (ArchiveLimits.ExpandsBeyond(lying, Limit))
        {
            return;
        }

        using var zip = new ZipArchive(new MemoryStream(lying), ZipArchiveMode.Read);
        using var entry = zip.Entries[0].Open();
        using var read = new MemoryStream();
        try
        {
            entry.CopyTo(read);
        }
        catch (InvalidDataException)
        {
            // Si refuzul arhivei e bun.
        }

        Assert.InRange(read.Length, 0, Limit);
    }

    [Fact]
    [Trait("Criteriu", "SEC-05")]
    public void A_workbook_that_declares_less_than_it_holds_does_not_expand_past_what_it_declares()
    {
        // ExcelDataReader cere pagina de cod 1252, ca in InsNomenclatureReader.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        // Ambele biblioteci de Excel citesc arhiva prin ZipArchive: foaia declarata la 2.000 de octeti nu da cele 3.000 de randuri.
        using var workbook = new ClosedXML.Excel.XLWorkbook();
        var sheet = workbook.AddWorksheet("Parteneri");
        for (var r = 1; r <= 3_000; r++)
        {
            sheet.Cell(r, 1).Value = r;
        }

        using var saved = new MemoryStream();
        workbook.SaveAs(saved);
        var content = saved.ToArray();
        Assert.Equal(3_000, ClosedXmlRows(content));
        Assert.Equal(3_000, ReaderRows(content));

        var lying = TestArchives.Redeclared(content, 2_000, "xl/worksheets/sheet1.xml");
        Assert.True(Refused(() => ClosedXmlRows(lying)) is null or < 100);
        Assert.True(Refused(() => ReaderRows(lying)) is null or < 100);

        static int? Refused(Func<int> read)
        {
            try
            {
                return read();
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                return null;
            }
        }

        static int ClosedXmlRows(byte[] bytes)
        {
            using var book = new ClosedXML.Excel.XLWorkbook(new MemoryStream(bytes));
            return book.Worksheet(1).RowsUsed().Count();
        }

        static int ReaderRows(byte[] bytes)
        {
            using var reader = ExcelDataReader.ExcelReaderFactory.CreateReader(new MemoryStream(bytes));
            var rows = 0;
            while (reader.Read())
            {
                rows++;
            }

            return rows;
        }
    }

    [Fact]
    public void Other_files_and_damaged_archives_are_left_to_their_reader_and_the_stream_keeps_its_position()
    {
        Assert.False(ArchiveLimits.ExpandsBeyond("<Invoice/>"u8.ToArray(), Limit));
        Assert.False(ArchiveLimits.ExpandsBeyond([0x50, 0x4B, 0x03, 0x04, 1, 2, 3], Limit));

        using var stream = new MemoryStream(Zip(10));
        Assert.False(ArchiveLimits.ExpandsBeyond(stream, Limit));
        Assert.Equal(0, stream.Position);
    }

    [Fact]
    [Trait("Criteriu", "SEC-01")]
    public void Xml_with_a_dtd_is_refused_and_ordinary_xml_is_read_without_the_formatting_whitespace()
    {
        const string withDtd = "<!DOCTYPE a [<!ENTITY b 'x'>]><a>&b;</a>";
        Assert.Throws<XmlException>(() => ExternalXml.Parse(withDtd));
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(withDtd));
        Assert.Throws<XmlException>(() => ExternalXml.Load(stream));

        const string plain = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<a>\n  <b> ș </b>\n</a>";
        Assert.Equal(System.Xml.Linq.XDocument.Parse(plain).ToString(), ExternalXml.Parse(plain).ToString());
        Assert.Equal(" ș ", ExternalXml.Parse(plain).Root!.Value);
    }

    [Theory]
    [InlineData("=1+1", "'=1+1")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData("-cmd", "'-cmd")]
    [InlineData("-2+3+cmd|' /C calc'!A0", "'-2+3+cmd|' /C calc'!A0")]
    [InlineData("-1+1", "'-1+1")]
    [InlineData("-", "'-")]
    [InlineData("-12,50", "-12,50")]
    [InlineData("-1.234.567,89", "-1.234.567,89")]
    [InlineData("=A;\"B\"", "\"'=A;\"\"B\"\"\"")]
    [InlineData("Agro Nord SRL", "Agro Nord SRL")]
    [InlineData(null, "")]
    public void Csv_cells_never_start_a_formula(string? value, string expected) => Assert.Equal(expected, CsvText.Cell(value));
}
