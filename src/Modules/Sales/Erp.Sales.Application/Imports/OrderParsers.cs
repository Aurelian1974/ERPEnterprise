using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Erp.Core.Contracts;

namespace Erp.Sales.Application.Imports;

// Citirea comenzilor primite (02.03, V3 3.10, 4.5) intr-un model comun: un mesaj pe comanda clientului, cu liniile lui. Excel-ul (sablonul livrat) il
// citeste infrastructura (ClosedXML) in aceleasi randuri ca un CSV cu profilul sablonului.

public enum OrderImportFormat : byte
{
    Excel = 1,
    Csv = 2,
    Edifact = 3,
    Ubl = 4,
}

public sealed record ImportedLine(short LineNo, string? OurCode, string? Gtin, string? CustomerCode, string? Name, string? UomCode, decimal Qty, decimal? UnitPrice,
    DateOnly? RequestedDate);

public sealed record ImportedOrder(short MessageNo, string? CustomerOrderRef, DateOnly? CustomerOrderDate, string? BuyerFiscalCode, string? BuyerGln,
    string? DeliveryGln, DateOnly? RequestedDate, IReadOnlyList<ImportedLine> Lines);

/// <summary>Coloanele unui profil (numerotate de la 1) si formatul numerelor si datelor.</summary>
public sealed record ImportColumns(IReadOnlyDictionary<string, int> Columns, bool HasHeader, char Delimiter, char DecimalSeparator, string DateFormat)
{
    /// <summary>Campurile cunoscute; Qty si unul dintre OurCode, Gtin, CustomerCode, Name sunt obligatorii.</summary>
    public static readonly IReadOnlyList<string> Fields =
    [
        "CustomerOrderRef", "CustomerOrderDate", "BuyerFiscalCode", "BuyerGln", "DeliveryGln", "RequestedDate", "OurCode", "Gtin", "CustomerCode", "Name",
        "UomCode", "Qty", "UnitPrice",
    ];

    /// <summary>Sablonul Excel livrat: coloanele in ordinea campurilor, cu antet, data zz.ll.aaaa.</summary>
    public static ImportColumns Template { get; } = new(Fields.Select((f, i) => (f, i + 1)).ToDictionary(x => x.f, x => x.Item2), true, ';', ',', "dd.MM.yyyy");

    public static ImportColumns FromJson(string columnsJson, bool hasHeader, char delimiter, char decimalSeparator, string dateFormat)
    {
        Dictionary<string, int>? map;
        try
        {
            map = JsonSerializer.Deserialize<Dictionary<string, int>>(columnsJson);
        }
        catch (JsonException)
        {
            map = null;
        }

        if (map is null || !map.ContainsKey("Qty") || !map.Keys.Any(k => k is "OurCode" or "Gtin" or "CustomerCode" or "Name")
            || map.Keys.Any(k => !Fields.Contains(k)) || map.Values.Any(v => v < 1))
        {
            throw OrderParsers.ProfileInvalid("Profilul nu are coloana cantității și a unui cod sau denumiri, ori are câmpuri necunoscute.");
        }

        return new ImportColumns(map, hasHeader, delimiter, decimalSeparator, dateFormat);
    }
}

public static class OrderParsers
{
    public static ErpException ProfileInvalid(string message) => new(ErpErrorKind.Validation, "SALES_IMPORT_PROFILE_INVALID", message);

    /// <summary>
    /// Randuri tabelare (CSV sau Excel) dupa profil: randurile cu acelasi CUI, GLN al punctului de livrare si referinta formeaza un mesaj; randurile goale
    /// se sar. Un numar sau o data care nu se citesc dau 52225 cu randul.
    /// </summary>
    public static IReadOnlyList<ImportedOrder> FromRows(IEnumerable<IReadOnlyList<string?>> rows, ImportColumns profile)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(profile);
        var number = new NumberFormatInfo { NumberDecimalSeparator = profile.DecimalSeparator.ToString(), NumberGroupSeparator = profile.DecimalSeparator == ',' ? "." : "," };
        var groups = new List<(string Key, ImportedOrder Head, List<ImportedLine> Lines)>();
        var rowNo = 0;
        foreach (var row in rows)
        {
            rowNo++;
            if (rowNo == 1 && profile.HasHeader)
            {
                continue;
            }

            string? Cell(string field) =>
                profile.Columns.TryGetValue(field, out var col) && col <= row.Count && !string.IsNullOrWhiteSpace(row[col - 1]) ? row[col - 1]!.Trim() : null;
            if (row.All(string.IsNullOrWhiteSpace))
            {
                continue;
            }

            decimal? Dec(string field)
            {
                var text = Cell(field);
                if (text is null)
                {
                    return null;
                }

                return decimal.TryParse(text, NumberStyles.Number, number, out var v) || decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out v)
                    ? v
                    : throw ProfileInvalid($"Rândul {rowNo}: „{text}” nu este un număr ({field}).");
            }

            DateOnly? Day(string field)
            {
                var text = Cell(field);
                if (text is null)
                {
                    return null;
                }

                return DateOnly.TryParseExact(text, profile.DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                    || DateOnly.TryParse(text, CultureInfo.GetCultureInfo("ro-RO"), DateTimeStyles.None, out d)
                    ? d
                    : throw ProfileInvalid($"Rândul {rowNo}: „{text}” nu este o dată în formatul {profile.DateFormat} ({field}).");
            }

            var qty = Dec("Qty") ?? throw ProfileInvalid($"Rândul {rowNo}: lipsește cantitatea.");
            var head = new ImportedOrder(0, Cell("CustomerOrderRef"), Day("CustomerOrderDate"), Cell("BuyerFiscalCode"), Cell("BuyerGln"), Cell("DeliveryGln"),
                null, []);
            var key = $"{head.BuyerFiscalCode}|{head.BuyerGln}|{head.DeliveryGln}|{head.CustomerOrderRef}";
            var group = groups.FirstOrDefault(g => g.Key == key);
            if (group.Lines is null)
            {
                group = (key, head, []);
                groups.Add(group);
            }

            group.Lines.Add(new ImportedLine((short)(group.Lines.Count + 1), Cell("OurCode"), Cell("Gtin"), Cell("CustomerCode"), Cell("Name"), Cell("UomCode"), qty,
                Dec("UnitPrice"), Day("RequestedDate")));
        }

        return [.. groups.Select((g, i) => g.Head with
        {
            MessageNo = (short)(i + 1), Lines = g.Lines, RequestedDate = g.Lines.Select(l => l.RequestedDate).Where(d => d is not null).Min(),
        })];
    }

    /// <summary>CSV cu separatorul profilului, cu ghilimele duble pentru campurile care il contin.</summary>
    public static IReadOnlyList<ImportedOrder> FromCsv(string text, ImportColumns profile)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(profile);
        return FromRows(text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').Select(l => SplitCsv(l, profile.Delimiter)), profile);
    }

    private static IReadOnlyList<string?> SplitCsv(string line, char delimiter)
    {
        var cells = new List<string?>();
        var current = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else if (c == '"')
                {
                    quoted = false;
                }
                else
                {
                    current.Append(c);
                }
            }
            else if (c == '"')
            {
                quoted = true;
            }
            else if (c == delimiter)
            {
                cells.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }

        cells.Add(current.ToString());
        return cells;
    }

    /// <summary>
    /// XML UBL 2.1 Order (unul sau mai multe Order intr-un fisier): referinta (cbc:ID), data, CUI-ul (PartyTaxScheme/CompanyID) si GLN-ul cumparatorului
    /// (EndpointID), GLN-ul locului de livrare (DeliveryLocation/ID), data ceruta (RequestedDeliveryPeriod/StartDate) si liniile (LineItem: cantitatea cu
    /// unitCode, pretul, denumirea, codul nostru, al clientului si GTIN-ul). Elementele se cauta dupa numele local (spatiile de nume nu conteaza).
    /// </summary>
    public static IReadOnlyList<ImportedOrder> FromUbl(Stream content)
    {
        ArgumentNullException.ThrowIfNull(content);
        XDocument doc;
        try
        {
            doc = XDocument.Load(XmlReader.Create(content, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }));
        }
        catch (XmlException ex)
        {
            throw ProfileInvalid($"Fișierul nu este un XML valid: {ex.Message}");
        }

        static XElement? Child(XElement? e, params string[] path)
        {
            foreach (var name in path)
            {
                e = e?.Elements().FirstOrDefault(x => x.Name.LocalName == name);
            }

            return e;
        }

        static string? Text(XElement? e, params string[] path) => Child(e, path)?.Value.Trim() is { Length: > 0 } v ? v : null;

        static DateOnly? Date(string? text) => DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

        static decimal? Num(string? text) => decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : null;

        var orders = doc.Descendants().Where(e => e.Name.LocalName == "Order").ToList();
        if (orders.Count == 0)
        {
            throw ProfileInvalid("Fișierul nu conține niciun element UBL Order.");
        }

        var result = new List<ImportedOrder>();
        foreach (var order in orders)
        {
            var buyer = Child(order, "BuyerCustomerParty", "Party");
            var delivery = Child(order, "Delivery");
            var lines = new List<ImportedLine>();
            foreach (var item in order.Elements().Where(e => e.Name.LocalName == "OrderLine").Select(e => Child(e, "LineItem")).Where(e => e is not null))
            {
                var qtyElement = Child(item, "Quantity");
                var qty = Num(qtyElement?.Value) ?? throw ProfileInvalid($"Comanda {Text(order, "ID")}: linie fără cantitate.");
                lines.Add(new ImportedLine((short)(lines.Count + 1), Text(item, "Item", "SellersItemIdentification", "ID"),
                    Text(item, "Item", "StandardItemIdentification", "ID"), Text(item, "Item", "BuyersItemIdentification", "ID"), Text(item, "Item", "Name"),
                    qtyElement?.Attributes().FirstOrDefault(a => a.Name.LocalName == "unitCode")?.Value, qty, Num(Text(item, "Price", "PriceAmount")),
                    Date(Text(item, "Delivery", "RequestedDeliveryPeriod", "StartDate"))));
            }

            result.Add(new ImportedOrder((short)(result.Count + 1), Text(order, "ID"), Date(Text(order, "IssueDate")),
                Text(buyer, "PartyTaxScheme", "CompanyID") ?? Text(buyer, "PartyLegalEntity", "CompanyID"), Text(buyer, "EndpointID"),
                Text(delivery, "DeliveryLocation", "ID"), Date(Text(delivery, "RequestedDeliveryPeriod", "StartDate")), lines));
        }

        return result;
    }

    /// <summary>
    /// EDIFACT ORDERS D96A (EANCOM): UNA optional, segmentele cu ', elementele cu +, componentele cu :, ? ca semn de eliberare. Pe mesaj (UNH…UNT):
    /// BGM (referinta), DTM 137 (data) si 2 (data ceruta), NAD BY (GLN-ul cumparatorului, RFF VA dupa el = CUI) si NAD DP (GLN-ul de livrare), apoi
    /// LIN (GTIN), PIA SA (codul nostru) si IN (codul clientului), IMD (denumirea), QTY 21 (cantitatea si UM-ul), PRI AAA (pretul).
    /// </summary>
    public static IReadOnlyList<ImportedOrder> FromEdifact(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        char component = ':', element = '+', release = '?', terminator = '\'';
        var body = text.Trim();
        if (body.StartsWith("UNA", StringComparison.Ordinal) && body.Length >= 9)
        {
            (component, element, release, terminator) = (body[3], body[4], body[6], body[8]);
            body = body[9..];
        }

        var segments = Split(body, terminator, release).Select(s => s.Trim('\r', '\n', ' ')).Where(s => s.Length > 0)
            .Select(s => Split(s, element, release).Select(e => Split(e, component, release).Select(Unescape).ToArray()).ToArray()).ToList();
        string Unescape(string value) => value.Replace($"{release}{release}", "\u0001", StringComparison.Ordinal)
            .Replace(release.ToString(), string.Empty, StringComparison.Ordinal).Replace("\u0001", release.ToString(), StringComparison.Ordinal);

        static string? At(string[][] seg, int e, int c = 0) => e < seg.Length && c < seg[e].Length && seg[e][c].Length > 0 ? seg[e][c] : null;

        static DateOnly? Date(string? value) =>
            value is { Length: >= 8 } && DateOnly.TryParseExact(value[..8], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

        var result = new List<ImportedOrder>();
        ImportedOrder? head = null;
        List<ImportedLine>? lines = null;
        string? lastNad = null;
        ImportedLine? line = null;
        void FlushLine()
        {
            if (line is not null)
            {
                lines!.Add(line);
                line = null;
            }
        }

        foreach (var seg in segments)
        {
            var tag = seg[0][0];
            switch (tag)
            {
                case "UNH":
                    head = new ImportedOrder((short)(result.Count + 1), null, null, null, null, null, null, []);
                    lines = [];
                    break;
                case "BGM" when head is not null:
                    head = head with { CustomerOrderRef = At(seg, 2) };
                    break;
                case "DTM" when head is not null:
                    var qualifier = At(seg, 1, 0);
                    var date = Date(At(seg, 1, 1));
                    if (line is not null && qualifier == "2")
                    {
                        line = line with { RequestedDate = date };
                    }
                    else if (qualifier == "137")
                    {
                        head = head with { CustomerOrderDate = date };
                    }
                    else if (qualifier == "2")
                    {
                        head = head with { RequestedDate = date };
                    }

                    break;
                case "NAD" when head is not null:
                    lastNad = At(seg, 1);
                    if (lastNad == "BY")
                    {
                        head = head with { BuyerGln = At(seg, 2) };
                    }
                    else if (lastNad == "DP")
                    {
                        head = head with { DeliveryGln = At(seg, 2) };
                    }

                    break;
                case "RFF" when head is not null && line is null && lastNad == "BY" && At(seg, 1, 0) is "VA" or "FC":
                    head = head with { BuyerFiscalCode = At(seg, 1, 1) };
                    break;
                case "RFF" when head is not null && line is null && At(seg, 1, 0) == "ON":
                    head = head with { CustomerOrderRef = head.CustomerOrderRef ?? At(seg, 1, 1) };
                    break;
                case "LIN" when lines is not null:
                    FlushLine();
                    line = new ImportedLine((short)(lines.Count + 1), null, At(seg, 3), null, null, null, 0m, null, null);
                    break;
                case "PIA" when line is not null:
                    for (var e = 2; e < seg.Length; e++)
                    {
                        var code = At(seg, e);
                        var kind = At(seg, e, 1);
                        if (kind == "SA")
                        {
                            line = line with { OurCode = code };
                        }
                        else if (kind is "IN" or "BP")
                        {
                            line = line with { CustomerCode = code };
                        }
                    }

                    break;
                case "IMD" when line is not null:
                    line = line with { Name = At(seg, 3, 3) ?? At(seg, 3, 0) };
                    break;
                case "QTY" when line is not null && At(seg, 1, 0) is "21" or "1":
                    line = line with
                    {
                        Qty = decimal.TryParse(At(seg, 1, 1), NumberStyles.Number, CultureInfo.InvariantCulture, out var q)
                            ? q
                            : throw ProfileInvalid($"Mesajul {head?.CustomerOrderRef}: cantitate necitibilă."),
                        UomCode = At(seg, 1, 2),
                    };
                    break;
                case "PRI" when line is not null && At(seg, 1, 0) is "AAA" or "AAB":
                    line = line with
                    {
                        UnitPrice = decimal.TryParse(At(seg, 1, 1), NumberStyles.Number, CultureInfo.InvariantCulture, out var p) ? p : null,
                    };
                    break;
                case "UNS":
                    FlushLine();
                    break;
                case "UNT" when head is not null:
                    FlushLine();
                    result.Add(head with { Lines = lines! });
                    head = null;
                    lines = null;
                    lastNad = null;
                    break;
            }
        }

        if (result.Count == 0)
        {
            throw ProfileInvalid("Fișierul nu conține niciun mesaj EDIFACT ORDERS complet (UNH…UNT).");
        }

        return result;
    }

    private static List<string> Split(string text, char separator, char release)
    {
        var parts = new List<string>();
        var current = new StringBuilder();
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == release && i + 1 < text.Length)
            {
                current.Append(c).Append(text[i + 1]);
                i++;
            }
            else if (c == separator)
            {
                parts.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }

        parts.Add(current.ToString());
        return parts;
    }
}
