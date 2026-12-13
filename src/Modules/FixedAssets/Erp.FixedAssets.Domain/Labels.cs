using System.Globalization;
using System.Text;

namespace Erp.FixedAssets.Domain;

// Etichetele fiselor (02.15 M2 3.10, M1 3.10; pasul M2.7g): codul de bare Code 128 (setul B) desenat de aplicatie, fara componente platite, si sablonul ZPL
// pentru imprimantele de etichete. QR-ul il genereaza infrastructura (QRCoder).

/// <summary>Codul Code 128, setul B (ASCII 32–126): start B, datele, cifra de control modulo 103 si stop.</summary>
public static class Code128
{
    private static readonly string[] Patterns =
    [
        "212222", "222122", "222221", "121223", "121322", "131222", "122213", "122312", "132212", "221213", "221312", "231212", "112232", "122132", "122231",
        "113222", "123122", "123221", "223211", "221132", "221231", "213212", "223112", "312131", "311222", "321122", "321221", "312212", "322112", "322211",
        "212123", "212321", "232121", "111323", "131123", "131321", "112313", "132113", "132311", "211313", "231113", "231311", "112133", "112331", "132131",
        "113123", "113321", "133121", "313121", "211331", "231131", "213113", "213311", "213131", "311123", "311321", "331121", "312113", "312311", "332111",
        "314111", "221411", "431111", "111224", "111422", "121124", "121421", "141122", "141221", "112214", "112412", "122114", "122411", "142112", "142211",
        "241211", "221114", "413111", "241112", "134111", "111242", "121142", "121241", "114212", "124112", "124211", "411212", "421112", "421211", "212141",
        "214121", "412121", "111143", "111341", "131141", "114113", "114311", "411113", "411311", "113141", "114131", "311141", "411131", "211412", "211214",
        "211232",
    ];

    private const int StartB = 104;
    private const string Stop = "2331112";

    /// <summary>Textul se poate coda in setul B (caractere ASCII tiparibile, cel mult 60).</summary>
    public static bool CanEncode(string text) => !string.IsNullOrEmpty(text) && text.Length <= 60 && text.All(c => c is >= ' ' and <= '~');

    /// <summary>Valorile simbolurilor: start B, datele si cifra de control (fara stop).</summary>
    public static IReadOnlyList<int> Symbols(string text)
    {
        if (!CanEncode(text))
        {
            throw new ArgumentException("Textul nu se poate coda în Code 128 (setul B).", nameof(text));
        }

        var symbols = new List<int>(text.Length + 2) { StartB };
        var sum = StartB;
        for (var i = 0; i < text.Length; i++)
        {
            var value = text[i] - 32;
            symbols.Add(value);
            sum += value * (i + 1);
        }

        symbols.Add(sum % 103);
        return symbols;
    }

    /// <summary>Latimile alternate bara/spatiu, in module, de la prima bara la ultima (fara zona libera).</summary>
    public static IReadOnlyList<int> Widths(string text)
    {
        var widths = new List<int>();
        foreach (var pattern in Symbols(text).Select(s => Patterns[s]).Append(Stop))
        {
            widths.AddRange(pattern.Select(c => c - '0'));
        }

        return widths;
    }

    /// <summary>Codul ca SVG (bare negre pe fond alb), cu zona libera de 10 module de fiecare parte; inaltimea in module.</summary>
    public static string Svg(string text, int heightModules = 40)
    {
        var widths = Widths(text);
        var total = widths.Sum() + 20;
        var svg = new StringBuilder();
        svg.Append(CultureInfo.InvariantCulture, $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {total} {heightModules}\" preserveAspectRatio=\"none\">");
        svg.Append(CultureInfo.InvariantCulture, $"<rect width=\"{total}\" height=\"{heightModules}\" fill=\"#fff\"/>");
        var x = 10;
        for (var i = 0; i < widths.Count; i++)
        {
            if (i % 2 == 0)
            {
                svg.Append(CultureInfo.InvariantCulture, $"<rect x=\"{x}\" width=\"{widths[i]}\" height=\"{heightModules}\" fill=\"#000\"/>");
            }

            x += widths[i];
        }

        return svg.Append("</svg>").ToString();
    }
}

/// <summary>Simbologia formatului de eticheta (fa.LabelFormat.Symbology).</summary>
public enum LabelSymbology
{
    Code128 = 1,
    Qr = 2,
    DataMatrix = 3,
}

/// <summary>
/// O eticheta: numarul de inventar (codat), randurile de text din campurile formatului, in ordinea lor, denumirea bunului (in DataMatrix) si linkul spre
/// fisa (in QR, cand firma are adresa aplicatiei; plan 5.3, punctul 9).
/// </summary>
public sealed record LabelContent(string InventoryNumber, IReadOnlyList<string> Lines, string? Name = null, string? Link = null);

/// <summary>
/// Continutul codului de pe eticheta (plan 5.1, E10; decizia responsabilului proiectului din 13.12.2026): DataMatrix = numarul de inventar, separatorul
/// „|” si denumirea (fara diacritice, numai ASCII tiparibil, cel mult 60 de caractere); Code 128 si QR = numai numarul de inventar. La scanare se
/// citeste numai numarul de inventar, pana la separator (terminalul-tastatura si camera trimit tot textul codului). QR-ul cu link (adresa aplicatiei
/// completata, plan 5.3 punctul 9) contine „{adresa}/mijloace-fixe/fise?nr={numarul}”; la scanare se citeste parametrul nr.
/// </summary>
public static class LabelPayload
{
    public const char Separator = '|';

    /// <summary>Calea fisei din aplicatie, cu numarul de inventar in parametrul nr.</summary>
    public const string AssetPath = "/mijloace-fixe/fise?nr=";

    private const int NameMaxLength = 60;

    /// <summary>Linkul spre fisa pentru QR, din adresa aplicatiei (null fara adresa).</summary>
    public static string? AssetLink(string? baseUrl, string inventoryNumber) =>
        string.IsNullOrWhiteSpace(baseUrl) ? null : string.Concat(baseUrl.Trim().TrimEnd('/'), AssetPath, Uri.EscapeDataString(inventoryNumber));

    public static string Encode(LabelLayout layout, LabelContent label)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(label);
        if (layout.Symbology == LabelSymbology.Qr && !string.IsNullOrEmpty(label.Link))
        {
            return label.Link;
        }

        var name = layout.Symbology == LabelSymbology.DataMatrix && label.Name is { } n ? Ascii(n) : "";
        return name.Length == 0 ? label.InventoryNumber : string.Concat(label.InventoryNumber, Separator.ToString(), name);
    }

    /// <summary>Codul scanat redus la numarul de inventar: textul pana la primul separator, fara spatiile de la capete.</summary>
    public static string ScannedCode(string scanned)
    {
        ArgumentNullException.ThrowIfNull(scanned);
        var link = scanned.Trim();
        if ((link.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || link.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            && link.IndexOf("?nr=", StringComparison.Ordinal) is >= 0 and var at)
        {
            var value = link[(at + 4)..];
            var amp = value.IndexOf('&', StringComparison.Ordinal);
            return Uri.UnescapeDataString((amp < 0 ? value : value[..amp]).Replace('+', ' ')).Trim();
        }

        var end = scanned.IndexOf(Separator, StringComparison.Ordinal);
        return (end < 0 ? scanned : scanned[..end]).Trim();
    }

    private static string Ascii(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            result.Append(c == Separator ? '/' : char.IsWhiteSpace(c) ? ' ' : c is >= ' ' and <= '~' ? c : '?');
        }

        var ascii = result.ToString().Trim();
        return ascii.Length <= NameMaxLength ? ascii : ascii[..NameMaxLength].TrimEnd();
    }
}

/// <summary>Formatul unei etichete: simbologia, dimensiunile in milimetri si campurile tiparite.</summary>
public sealed record LabelLayout(string Code, LabelSymbology Symbology, decimal WidthMm, decimal HeightMm, IReadOnlyList<string> Fields)
{
    public static LabelSymbology ParseSymbology(string value) => value switch
    {
        "Code128" => LabelSymbology.Code128,
        "QR" => LabelSymbology.Qr,
        "DataMatrix" => LabelSymbology.DataMatrix,
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Simbologie necunoscută."),
    };

    /// <summary>Campurile din coloana Fields (lista separata prin virgula: InventoryNumber, Name, Company, Location, CommissioningDate).</summary>
    public static IReadOnlyList<string> ParseFields(string? fields) =>
        [.. (fields ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
}

/// <summary>Sablonul ZPL (Zebra) al etichetelor, la 8 puncte pe milimetru (203 dpi): codul si randurile de text, cate o eticheta pe ^XA…^XZ.</summary>
public static class ZplLabels
{
    private const int DotsPerMm = 8;

    /// <summary>Textul unui camp ZPL: caracterele de control ale limbajului (^ si ~) se inlocuiesc, ca sa nu se interpreteze drept comenzi.</summary>
    public static string Escape(string value) => value.Replace('^', ' ').Replace('~', ' ');

    public static string Render(LabelLayout layout, IReadOnlyList<LabelContent> labels, int copies)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(labels);
        var width = (int)Math.Round(layout.WidthMm * DotsPerMm, MidpointRounding.AwayFromZero);
        var height = (int)Math.Round(layout.HeightMm * DotsPerMm, MidpointRounding.AwayFromZero);
        var zpl = new StringBuilder();
        foreach (var label in labels)
        {
            zpl.Append(CultureInfo.InvariantCulture, $"^XA^CI28^PW{width}^LL{height}");
            int textX;
            if (layout.Symbology == LabelSymbology.Code128)
            {
                var barHeight = Math.Max(height / 2, 40);
                zpl.Append(CultureInfo.InvariantCulture, $"^FO16,16^BY2^BCN,{barHeight},N,N,N^FD{Escape(label.InventoryNumber)}^FS");
                textX = 16;
                var y = 24 + barHeight;
                foreach (var line in label.Lines)
                {
                    zpl.Append(CultureInfo.InvariantCulture, $"^FO{textX},{y}^A0N,22,22^FB{width - 32},1,0,L^FD{Escape(line)}^FS");
                    y += 24;
                }
            }
            else
            {
                if (layout.Symbology == LabelSymbology.DataMatrix)
                {
                    // ^BX: DataMatrix ECC 200 (calitatea 200), modulul in puncte dupa inaltimea etichetei; simbolul patrat il alege imprimanta.
                    var module = Math.Clamp((height - 32) / 24, 2, 12);
                    zpl.Append(CultureInfo.InvariantCulture, $"^FO8,8^BXN,{module},200^FD{Escape(LabelPayload.Encode(layout, label))}^FS");
                }
                else
                {
                    var magnification = Math.Clamp((height - 32) / 30, 2, 10);
                    zpl.Append(CultureInfo.InvariantCulture, $"^FO8,8^BQN,2,{magnification}^FDQA,{Escape(LabelPayload.Encode(layout, label))}^FS");
                }

                textX = Math.Min(height, width / 2);
                var y = 16;
                foreach (var line in label.Lines)
                {
                    zpl.Append(CultureInfo.InvariantCulture, $"^FO{textX},{y}^A0N,22,22^FB{width - textX - 8},2,0,L^FD{Escape(line)}^FS");
                    y += 48;
                }
            }

            zpl.Append(CultureInfo.InvariantCulture, $"^PQ{copies}^XZ\n");
        }

        return zpl.ToString();
    }
}
