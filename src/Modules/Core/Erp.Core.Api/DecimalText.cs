using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Erp.Core.Api;

/// <summary>
/// Sumele, preturile, cantitatile si cursurile circula in API ca text zecimal (NET-25): proprietatile <c>decimal</c> ale tipurilor din modulele
/// trecute se scriu si se citesc ca sir cu punct zecimal, fara pierderea de precizie a numarului JSON. Trecerea se face modul cu modul
/// (planul revizuirii, pasul R13): lista de mai jos creste cu fiecare pas, iar la sfarsit regula devine generala.
/// </summary>
public static class DecimalText
{
    /// <summary>Prefixele de namespace ale modulelor al caror contract foloseste deja text pentru zecimale.</summary>
    private static readonly string[] MigratedNamespaces = ["Erp.Core.", "Erp.Finance.", "Erp.FixedAssets.", "Erp.Integrations.", "Erp.Inventory.", "Erp.Purchasing.", "Erp.Sales."];

    private static readonly Converter Value = new();
    private static readonly NullableConverter NullableValue = new();

    /// <summary>Tipul apartine unui modul trecut la text.</summary>
    public static bool IsMigrated(Type? declaringType) =>
        declaringType?.Namespace is { } ns && MigratedNamespaces.Any(p => ns.StartsWith(p, StringComparison.Ordinal));

    /// <summary>Proprietatea este o zecimala a unui tip trecut la text.</summary>
    public static bool Applies(Type? declaringType, Type propertyType) =>
        (propertyType == typeof(decimal) || propertyType == typeof(decimal?)) && IsMigrated(declaringType);

    /// <summary>Modificatorul de contract pentru <see cref="JsonSerializerOptions"/> ale API-ului.</summary>
    public static void Apply(JsonTypeInfo typeInfo)
    {
        ArgumentNullException.ThrowIfNull(typeInfo);
        if (typeInfo.Kind != JsonTypeInfoKind.Object || !IsMigrated(typeInfo.Type))
        {
            return;
        }

        foreach (var property in typeInfo.Properties)
        {
            if (property.PropertyType == typeof(decimal))
            {
                property.CustomConverter = Value;
            }
            else if (property.PropertyType == typeof(decimal?))
            {
                property.CustomConverter = NullableValue;
            }
        }
    }

    private static decimal Parse(ref Utf8JsonReader reader) =>
        reader.TokenType == JsonTokenType.String
        && decimal.TryParse(reader.GetString(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
            ? value
            : throw new JsonException("Valoarea zecimală se trimite ca text cu punct zecimal, de exemplu \"12.50\".");

    /// <summary>Valoarea exactă, fără zerourile de la coadă ale scalei din bază (12.500000 se scrie 12.5), cum o arăta și numărul JSON.</summary>
    internal static string Format(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);

    private sealed class Converter : JsonConverter<decimal>
    {
        public override decimal Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => Parse(ref reader);

        public override void Write(Utf8JsonWriter writer, decimal value, JsonSerializerOptions options) =>
            writer.WriteStringValue(Format(value));
    }

    private sealed class NullableConverter : JsonConverter<decimal?>
    {
        public override decimal? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.Null ? null : Parse(ref reader);

        public override void Write(Utf8JsonWriter writer, decimal? value, JsonSerializerOptions options)
        {
            if (value is { } number)
            {
                writer.WriteStringValue(Format(number));
            }
            else
            {
                writer.WriteNullValue();
            }
        }
    }
}
