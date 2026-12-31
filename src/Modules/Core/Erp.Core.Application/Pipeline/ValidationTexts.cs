using System.Globalization;
using FluentValidation;
using FluentValidation.Internal;
using FluentValidation.Resources;

namespace Erp.Core.Application.Pipeline;

/// <summary>
/// Mesajele regulilor de validare care nu au mesaj propriu (R260): in romana, cu numele romanesc al campului (<see cref="FieldLabels"/>), in locul textelor in
/// engleza ale bibliotecii. Se pune o singura data pe proces, la inregistrarea validatorilor.
/// </summary>
internal static class ValidationTexts
{
    private static readonly CultureInfo Romanian = CultureInfo.GetCultureInfo("ro-RO");

    public static void Use()
    {
        ValidatorOptions.Global.LanguageManager = new Texts();
        ValidatorOptions.Global.MessageFormatterFactory = () => new RomanianFormatter();
    }

    private sealed class Texts : LanguageManager
    {
        /// <summary>
        /// O regula noua, fara text aici, nu ajunge in engleza la utilizator: are un text general, iar testul de arhitectura o refuza. Biblioteca intreaba intai
        /// de codul de eroare al regulii (<c>WithErrorCode</c>); pentru el raspunsul e gol, ca sa ceara apoi textul regulii.
        /// </summary>
        public override string GetString(string key, CultureInfo? culture = null) => key switch
        {
            "NotEmptyValidator" or "NotNullValidator" => "{PropertyName}: de completat.",
            "MaximumLengthValidator" => "{PropertyName}: text prea lung; lungimea maximă e {MaxLength}, acum are {TotalLength}.",
            "ExactLengthValidator" => "{PropertyName}: lungimea trebuie să fie {MaxLength}, acum e {TotalLength}.",
            "InclusiveBetweenValidator" => "{PropertyName}: între {From} și {To}.",
            "GreaterThanValidator" => "{PropertyName}: mai mare decât {ComparisonValue}.",
            "GreaterThanOrEqualValidator" => "{PropertyName}: cel puțin {ComparisonValue}.",
            "LessThanOrEqualValidator" => "{PropertyName}: cel mult {ComparisonValue}.",
            "EnumValidator" => "{PropertyName}: valoarea {PropertyValue} nu e cunoscută.",
            _ => key.EndsWith("Validator", StringComparison.Ordinal) ? Missing : string.Empty,
        };
    }

    /// <summary>Textul unei reguli pentru care nu avem mesaj.</summary>
    internal const string Missing = "{PropertyName}: valoarea nu este acceptată.";

    /// <summary>
    /// Numele campului se scrie in romana, iar numerele si datele romaneste (UI-06), oricare ar fi cultura procesului. Biblioteca da numele din cod despartit in cuvinte
    /// („Vehicle No”), si pentru campurile redenumite cu <c>OverridePropertyName</c>; la un camp al unui obiect interior, toata calea („Trade Incoterm Place”).
    /// </summary>
    private sealed class RomanianFormatter : MessageFormatter
    {
        public override string BuildMessage(string messageTemplate)
        {
            if (PlaceholderValues.TryGetValue(PropertyName, out var name) && Label((name as string)?.Replace(" ", string.Empty, StringComparison.Ordinal)) is { } label)
            {
                AppendPropertyName(label);
            }

            // Numerele zecimale se scriu cu separator de mii; cele intregi raman asa cum sunt (un an nu e 2.026).
            foreach (var (key, value) in PlaceholderValues.Where(p => p.Value is decimal).ToList())
            {
                AppendArgument(key, ((decimal)value).ToString("#,##0.##########", Romanian));
            }

            var before = CultureInfo.CurrentCulture;
            CultureInfo.CurrentCulture = Romanian;
            try
            {
                return base.BuildMessage(messageTemplate);
            }
            finally
            {
                CultureInfo.CurrentCulture = before;
            }
        }

        /// <summary>Dupa numele din cod sau, la un camp al unui obiect interior, dupa ultima parte a caii; un nume scris la regula ramane cum e.</summary>
        private string? Label(string? name)
        {
            if (name is null)
            {
                return null;
            }

            if (FieldLabels.Find(name) is { } label)
            {
                return label;
            }

            var parts = (PlaceholderValues.GetValueOrDefault("PropertyPath") as string ?? string.Empty).Split('.').Select(p => p.Split('[')[0]).ToArray();
            return string.Concat(parts).EndsWith(name, StringComparison.OrdinalIgnoreCase) ? FieldLabels.Find(parts[^1]) : null;
        }
    }
}
