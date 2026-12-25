namespace Erp.Core.Contracts;

/// <summary>Celulele fisierelor CSV deschise in Excel, cu separatorul „;”: aceeasi scriere in exportul comun si in cele ale modulelor.</summary>
public static class CsvText
{
    private static readonly System.Buffers.SearchValues<char> NumberCharacters = System.Buffers.SearchValues.Create("0123456789.,% \u00A0\u202F");

    /// <summary>
    /// O celula care incepe cu „=”, „+”, „@”, tab sau CR (sau cu „-”, daca nu e un numar negativ intreg) ar fi evaluata ca formula de Excel (injectie CSV): se prefixeaza cu apostrof.
    /// Numerele negative („-12.5”) raman neschimbate.
    /// </summary>
    public static string Cell(string? value)
    {
        var text = value ?? string.Empty;
        if (text.Length > 0 && (text[0] is '=' or '+' or '@' or '\t' or '\r' || (text[0] == '-' && !IsNegativeNumber(text))))
        {
            text = "'" + text;
        }

        return text.IndexOfAny([';', '"', '\r', '\n']) >= 0 ? $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : text;
    }

    // Numai semnul, cifre si separatori (si „%” sau spatiul de mii): „-2+3+cmd|…” incepe ca un numar, dar e formula.
    private static bool IsNegativeNumber(string text) =>
        text.AsSpan(1).IndexOfAnyInRange('0', '9') >= 0 && text.AsSpan(1).IndexOfAnyExcept(NumberCharacters) < 0;
}
