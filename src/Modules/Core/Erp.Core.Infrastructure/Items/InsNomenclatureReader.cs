using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Erp.Core.Application.Items;
using Erp.Core.Contracts;
using ExcelDataReader;

namespace Erp.Core.Infrastructure.Items;

/// <summary>
/// Fisierele INS ale nomenclatoarelor de comert exterior (02.04 A6 3.6 si 3.7). XLS: registrul INS, foile recunoscute dupa nume
/// (`NC8_&lt;an&gt;`, termenii de livrare, natura tranzactiei, transportul; tarile si judetele se ignora); XML: un fisier pe nomenclator, cu
/// namespace-ul INS, recunoscut dupa `Id` si anul dupa `Version` (azi doar `CN`). Parintele NC8 vine din XML (`parentCode`) sau, in XLS,
/// din ordinea randurilor si numarul de liniute; cheia gruparilor e „@” + CNKEY, calculata la fel din XML, ca sursele sa se poata compara.
/// </summary>
public sealed partial class InsNomenclatureReader : IInsNomenclatureReader
{
    private static readonly XNamespace Ns = "http://www.intrastat.ro/xml/NomenclaturesSchema";

    static InsNomenclatureReader() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public InsNomenclatureFile Read(string fileName, Stream content, short year, IReadOnlyCollection<string> nomenclatures)
    {
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        return extension switch
        {
            ".xls" or ".xlsx" => ReadWorkbook(content, year, nomenclatures),
            ".xml" => ReadXml(content, year, nomenclatures),
            _ => throw TradeNomenclatureCodes.InvalidFile("Fișierul trebuie să fie registrul INS (.xls) sau un fișier INS .xml."),
        };
    }

    private static InsNomenclatureFile ReadWorkbook(Stream content, short year, IReadOnlyCollection<string> nomenclatures)
    {
        if (ArchiveLimits.ExpandsBeyond(content, ArchiveLimits.MaxWorkbookBytes))
        {
            throw TradeNomenclatureCodes.InvalidFile("Registrul Excel dezarhivat depășește 200 MB.");
        }

        Dictionary<string, List<object?[]>> sheets;
        try
        {
            using var reader = ExcelReaderFactory.CreateReader(content);
            sheets = new Dictionary<string, List<object?[]>>(StringComparer.OrdinalIgnoreCase);
            do
            {
                var rows = new List<object?[]>();
                while (reader.Read())
                {
                    var row = new object?[reader.FieldCount];
                    for (var i = 0; i < reader.FieldCount; i++)
                    {
                        row[i] = reader.GetValue(i);
                    }

                    rows.Add(row);
                }

                sheets[reader.Name.Trim()] = rows;
            }
            while (reader.NextResult());
        }
        catch (Exception e) when (e is not ErpException)
        {
            throw TradeNomenclatureCodes.InvalidFile("Fișierul nu este un registru Excel citibil.");
        }

        List<object?[]> Sheet(string name) => sheets.TryGetValue(name, out var rows)
            ? rows
            : throw TradeNomenclatureCodes.InvalidFile($"Registrul nu are foaia „{name}”.");

        IReadOnlyList<InsCnRow>? cn = null;
        IReadOnlyList<string>? deleted = null;
        if (nomenclatures.Contains(TradeNomenclatureCodes.Cn))
        {
            var sheetName = "NC8_" + year.ToString(CultureInfo.InvariantCulture);
            if (!sheets.ContainsKey(sheetName))
            {
                throw TradeNomenclatureCodes.InvalidFile(
                    $"Registrul nu are foaia „{sheetName}”; anul ales diferă de cel din fișier sau fișierul nu e registrul INS.");
            }

            cn = ParseCnSheet(Sheet(sheetName), year);
            deleted = sheets.TryGetValue("CODURI NC STERSE", out var del)
                ? [.. del.Skip(1).Select(r => Text(r, 0)).Where(t => t.Length > 0).Select(Code8)]
                : null;
        }

        return new InsNomenclatureFile(year, 1, cn,
            nomenclatures.Contains(TradeNomenclatureCodes.DeliveryTerm) ? ParseDeliveryTerms(Sheet("Nomenclator termeni de livrare")) : null,
            nomenclatures.Contains(TradeNomenclatureCodes.TransactionNature) ? ParseNatures(Sheet("Natura Tranzactiei")) : null,
            nomenclatures.Contains(TradeNomenclatureCodes.TransportMode) ? ParseTransport(Sheet("Nomenclator transport")) : null,
            deleted);
    }

    /// <summary>Foaia NC8: CNKEY, CN, NBDASH, DASHES, DM_RO, DM_EN, SU; primul rand de date e radacina („NOMENCLATURA COMBINATĂ”).</summary>
    private static List<InsCnRow> ParseCnSheet(List<object?[]> rows, short year)
    {
        if (rows.Count < 3 || Text(rows[0], 0) != "CNKEY" || Text(rows[0], 1) != "CN" || Text(rows[0], 4) != "DM_RO")
        {
            throw TradeNomenclatureCodes.InvalidFile("Foaia NC8 nu are coloanele INS (CNKEY, CN, NBDASH, DM_RO, DM_EN, SU).");
        }

        var root = Text(rows[1], 4);
        if (!root.EndsWith(year.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal))
        {
            throw TradeNomenclatureCodes.InvalidFile("Anul din foaia NC8 diferă de cel ales.");
        }

        var result = new List<InsCnRow>(rows.Count);
        string? section = null, chapter = null, chapterGroup = null;
        var stack = new Dictionary<int, string>();
        var order = 0;
        foreach (var row in rows.Skip(2))
        {
            var cnKey = Text(row, 0);
            if (cnKey.Length == 0)
            {
                continue;
            }

            var code = CodeText(row[1]);
            var dashText = Text(row, 2);
            int? dash = dashText.Length == 0 ? null : (int)decimal.Parse(dashText, CultureInfo.InvariantCulture);
            var kind = KindOf(code);
            var key = code.Length > 0 ? code : "@" + cnKey;
            string? parent;
            switch (kind)
            {
                case 1:
                    parent = null;
                    section = key;
                    chapter = chapterGroup = null;
                    break;
                case 2:
                    parent = section;
                    chapter = key;
                    chapterGroup = null;
                    break;
                default:
                    if (dash is null)
                    {
                        parent = chapter;
                        chapterGroup = key;
                    }
                    else if (dash == 0)
                    {
                        parent = chapterGroup ?? chapter;
                        stack.Clear();
                        stack[0] = key;
                    }
                    else
                    {
                        parent = stack.TryGetValue(dash.Value - 1, out var p)
                            ? p
                            : throw TradeNomenclatureCodes.InvalidFile($"Rândul {cnKey} nu are părinte cu {dash - 1} liniuțe.");
                        stack[dash.Value] = key;
                        foreach (var deeper in stack.Keys.Where(k => k > dash.Value).ToList())
                        {
                            stack.Remove(deeper);
                        }
                    }

                    break;
            }

            result.Add(new InsCnRow(key, code.Length == 0 ? null : code, kind, parent, dash is null ? null : (byte)dash.Value, ++order,
                Clean(Text(row, 4)), Clean(Text(row, 5)), NomenclatureComparer.CleanUom(Text(row, 6))));
        }

        return result;
    }

    private static InsNomenclatureFile ReadXml(Stream content, short year, IReadOnlyCollection<string> nomenclatures)
    {
        XDocument document;
        try
        {
            document = ExternalXml.Load(content);
        }
        catch (XmlException)
        {
            throw TradeNomenclatureCodes.InvalidFile("Fișierul XML nu poate fi citit.");
        }

        var rootElement = document.Root;
        if (rootElement is null || rootElement.Name != Ns + "InsNomenclature")
        {
            throw TradeNomenclatureCodes.InvalidFile("Fișierul nu este un nomenclator INS (namespace-ul http://www.intrastat.ro/xml/NomenclaturesSchema).");
        }

        var id = (string?)rootElement.Element(Ns + "Id");
        var version = (string?)rootElement.Element(Ns + "Version");
        if (version != year.ToString(CultureInfo.InvariantCulture))
        {
            throw TradeNomenclatureCodes.InvalidFile($"Anul din fișier ({version}) diferă de cel ales ({year}).");
        }

        if (id != "CN")
        {
            throw TradeNomenclatureCodes.InvalidFile($"Nomenclatorul XML „{id}” nu e recunoscut; din XML se importă nomenclatura combinată (CN).");
        }

        if (!nomenclatures.Contains(TradeNomenclatureCodes.Cn) || nomenclatures.Count != 1)
        {
            throw TradeNomenclatureCodes.InvalidFile("Fișierul XML conține doar nomenclatura combinată; alegeți doar nomenclatorul NC8.");
        }

        var items = rootElement.Elements(Ns + "Item").Select(i => (Code: ((string?)i.Element(Ns + "Code") ?? string.Empty).Trim(),
            NameRo: (string?)i.Element(Ns + "NameRo") ?? string.Empty, NameEn: (string?)i.Element(Ns + "NameEn") ?? string.Empty,
            Su: (string?)i.Element(Ns + "RefCode"), Parent: ((string?)i.Element(Ns + "parentCode"))?.Trim())).ToList();

        // Cheia gruparilor ca in XLS: codul urmator completat la 10 cifre + 10, 20… dupa pozitia in sirul gruparilor consecutive.
        var keys = new Dictionary<string, string>(StringComparer.Ordinal);
        var pending = new List<string>();
        foreach (var item in items)
        {
            if (item.Code.StartsWith('@'))
            {
                pending.Add(item.Code);
                continue;
            }

            for (var i = 0; i < pending.Count; i++)
            {
                keys[pending[i]] = "@" + item.Code.PadRight(10, '0') + ((i + 1) * 10).ToString("00", CultureInfo.InvariantCulture);
            }

            pending.Clear();
        }

        if (pending.Count > 0)
        {
            throw TradeNomenclatureCodes.InvalidFile("Fișierul XML se termină cu un rând de grupare fără cod după el.");
        }

        string Key(string code) => keys.TryGetValue(code, out var key) ? key : code;
        var rows = new List<InsCnRow>(items.Count);
        var order = 0;
        foreach (var item in items)
        {
            var code = item.Code.StartsWith('@') ? string.Empty : item.Code;
            rows.Add(new InsCnRow(Key(item.Code), code.Length == 0 ? null : code, KindOf(code), item.Parent is null ? null : Key(item.Parent), null, ++order,
                Clean(item.NameRo), Clean(item.NameEn), NomenclatureComparer.CleanUom(item.Su)));
        }

        return new InsNomenclatureFile(year, 2, rows, null, null, null, null);
    }

    private static List<InsSimpleRow> ParseDeliveryTerms(List<object?[]> rows) => ParseCodeList(rows, "Cod Incoterm", "Code Incoterm",
        code => code.Length == 3 && code.All(char.IsAsciiLetterUpper), 1, 1);

    private static List<InsSimpleRow> ParseTransport(List<object?[]> rows)
    {
        var header = rows.FindIndex(r => Text(r, 0) == "Cod");
        if (header < 0)
        {
            throw TradeNomenclatureCodes.InvalidFile("Foaia „Nomenclator transport” nu are capul de tabel INS.");
        }

        return [.. rows.Skip(header + 1).Select(r => (Code: CodeText(r[0]), r)).Where(x => x.Code.Length == 1 && char.IsAsciiDigit(x.Code[0]))
            .Select(x => new InsSimpleRow(x.Code, null, Clean(Text(x.r, 1)), Clean(Text(x.r, 2))))];
    }

    /// <summary>Termenii de livrare: blocul in romana, apoi cel in engleza, fiecare dupa capul lui de tabel.</summary>
    private static List<InsSimpleRow> ParseCodeList(List<object?[]> rows, string roHeader, string enHeader, Func<string, bool> isCode, int roColumn, int enColumn)
    {
        var ro = Block(rows, roHeader, isCode, roColumn);
        var en = Block(rows, enHeader, isCode, enColumn).ToDictionary(x => x.Code, x => x.Name, StringComparer.Ordinal);
        if (ro.Count == 0)
        {
            throw TradeNomenclatureCodes.InvalidFile("Foaia termenilor de livrare nu are lista INS.");
        }

        return [.. ro.Select(x => new InsSimpleRow(x.Code, null, x.Name, en.TryGetValue(x.Code, out var name) ? name : x.Name))];
    }

    private static List<(string Code, string Name)> Block(List<object?[]> rows, string header, Func<string, bool> isCode, int column)
    {
        var start = rows.FindIndex(r => Text(r, 0) == header);
        var result = new List<(string, string)>();
        if (start < 0)
        {
            return result;
        }

        foreach (var row in rows.Skip(start + 1))
        {
            var code = Text(row, 0);
            if (!isCode(code))
            {
                break;
            }

            result.Add((code, Clean(Text(row, column))));
        }

        return result;
    }

    /// <summary>Natura tranzactiei: coloana A grupa („1. …”), coloana B codul din grupa („1. …” → 11); romana, apoi engleza.</summary>
    private static List<InsSimpleRow> ParseNatures(List<object?[]> rows)
    {
        var english = rows.FindIndex(r => Text(r, 0).StartsWith("Nature of", StringComparison.Ordinal));
        var ro = NatureBlock(rows, 0, english < 0 ? rows.Count : english);
        var en = english < 0 ? [] : NatureBlock(rows, english, rows.Count).ToDictionary(x => x.Code, x => x.NameRo, StringComparer.Ordinal);
        if (ro.Count == 0)
        {
            throw TradeNomenclatureCodes.InvalidFile("Foaia „Natura Tranzactiei” nu are lista INS.");
        }

        return [.. ro.Select(x => x with { NameEn = en.TryGetValue(x.Code, out var name) ? name : x.NameRo })];
    }

    private static List<InsSimpleRow> NatureBlock(List<object?[]> rows, int from, int to)
    {
        var result = new List<InsSimpleRow>();
        string? group = null;
        for (var i = from; i < to; i++)
        {
            var a = Text(rows[i], 0);
            var b = Text(rows[i], 1);
            if (NumberedLine().Match(a) is { Success: true } ma)
            {
                group = ma.Groups[1].Value;
                result.Add(new InsSimpleRow(group, null, Clean(ma.Groups[2].Value), string.Empty));
            }

            if (group is not null && NumberedLine().Match(b) is { Success: true } mb)
            {
                result.Add(new InsSimpleRow(group + mb.Groups[1].Value, group, Clean(mb.Groups[2].Value), string.Empty));
            }
        }

        return result;
    }

    private static byte KindOf(string code) => code.Length switch
    {
        0 => 9,
        _ when code.All(c => c is 'I' or 'V' or 'X') => 1,
        _ when !code.All(char.IsAsciiDigit) => throw TradeNomenclatureCodes.InvalidFile($"Codul „{code}” nu are forma unui cod din nomenclatura combinată."),
        2 => 2,
        4 => 3,
        6 => 4,
        8 => 5,
        _ => throw TradeNomenclatureCodes.InvalidFile($"Codul „{code}” nu are forma unui cod din nomenclatura combinată."),
    };

    private static string Text(object?[] row, int index) => index < row.Length && row[index] is { } value
        ? Convert.ToString(value, CultureInfo.InvariantCulture)?.Trim() ?? string.Empty
        : string.Empty;

    /// <summary>Codurile din XLS pot veni ca numere („28419040.0”); se pastreaza zerourile de la inceput din text.</summary>
    private static string CodeText(object? value) => value switch
    {
        null => string.Empty,
        double d => ((long)d).ToString(CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture)?.Trim() ?? string.Empty,
    };

    private static string Code8(string value) => value.Split('.')[0].PadLeft(8, '0');

    private static string Clean(string value) => string.Join(' ', value.Replace(' ', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries));

    [GeneratedRegex(@"^\s*(\d)\.\s*(.+)$", RegexOptions.Singleline)]
    private static partial Regex NumberedLine();
}
