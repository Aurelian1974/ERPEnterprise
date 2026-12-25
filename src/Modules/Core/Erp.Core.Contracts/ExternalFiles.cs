using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace Erp.Core.Contracts;

/// <summary>
/// Limita fisierelor arhivate primite din afara, dupa dezarhivare (SEC-05): un ZIP de 300 KB se poate desface in sute de MB. Se aduna marimile
/// declarate in arhiva, fara dezarhivare; o marime declarata mai mica decat cea reala nu ocoleste limita, fiindca .NET citeste cel mult cat e declarat.
/// </summary>
public static class ArchiveLimits
{
    /// <summary>Arhiva e-Factura: factura si semnatura MF.</summary>
    public const long MaxInvoiceArchiveBytes = 50L * 1024 * 1024;

    /// <summary>Registrul Excel (.xlsx e tot un ZIP): un import plin, de 50.000 de randuri, are sub 100 MB.</summary>
    public const long MaxWorkbookBytes = 200L * 1024 * 1024;

    /// <summary>Continutul e o arhiva care se desface in peste maxBytes. Ce nu e arhiva sau e o arhiva stricata intoarce false: o refuza cititorul ei.</summary>
    public static bool ExpandsBeyond(byte[] content, long maxBytes)
    {
        ArgumentNullException.ThrowIfNull(content);
        using var stream = new MemoryStream(content, writable: false);
        return ExpandsBeyond(stream, maxBytes);
    }

    /// <summary>La fel, pentru un flux in care se poate cauta; pozitia lui ramane cea de dinainte.</summary>
    public static bool ExpandsBeyond(Stream content, long maxBytes)
    {
        ArgumentNullException.ThrowIfNull(content);
        var position = content.Position;
        try
        {
            using var zip = new ZipArchive(content, ZipArchiveMode.Read, leaveOpen: true);
            var total = 0L;
            foreach (var entry in zip.Entries)
            {
                // Comparatie prin scadere: suma unor marimi declarate uriase ar depasi tipul long.
                if (entry.Length < 0 || entry.Length > maxBytes - total)
                {
                    return true;
                }

                total += entry.Length;
            }

            return false;
        }
        catch (InvalidDataException)
        {
            return false;
        }
        finally
        {
            content.Position = position;
        }
    }
}

/// <summary>
/// Citirea XML-ului primit din afara (SEC-01): un document cu DTD e refuzat cu XmlException, iar nimic extern nu se incarca. XDocument.Parse si
/// XDocument.Load, chemate direct pe text sau pe flux, accepta DTD-ul. Spatiile fara inteles se ignora, ca la XDocument.Parse.
/// </summary>
public static class ExternalXml
{
    public static XDocument Parse(string xml)
    {
        using var text = new StringReader(xml);
        using var reader = XmlReader.Create(text, Settings());
        return XDocument.Load(reader);
    }

    public static XDocument Load(Stream content)
    {
        using var reader = XmlReader.Create(content, Settings());
        return XDocument.Load(reader);
    }

    private static XmlReaderSettings Settings() => new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreWhitespace = true };
}
