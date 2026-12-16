using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Erp.Core.Api;

/// <summary>
/// Un element <c>null</c> dintr-o lista al carei tip nu il admite (<c>IReadOnlyList&lt;Linie&gt;</c>, nu <c>IReadOnlyList&lt;Linie?&gt;</c>) e refuzat la
/// citirea cererii, cu 400 pe elementul lui (NET-10). Serializatorul il lasa sa treaca, iar validatorii si handler-ele citesc elementele fara
/// sa se astepte la null, deci ar da 500. Regula e generala: un validator nou nu trebuie sa verifice singur elementele.
/// </summary>
public static class RequiredElements
{
    /// <summary>Modificatorul de contract pentru <see cref="JsonSerializerOptions"/> ale API-ului; scrierea raspunsurilor ramane neatinsa.</summary>
    public static void Apply(JsonTypeInfo typeInfo)
    {
        ArgumentNullException.ThrowIfNull(typeInfo);
        if (typeInfo.Kind != JsonTypeInfoKind.Object || !DecimalText.IsMigrated(typeInfo.Type))
        {
            return;
        }

        var nullability = new NullabilityInfoContext();
        var lists = typeInfo.Properties
            .Where(p => p.Get is not null && p.AttributeProvider is PropertyInfo property && RefusesNull(property, nullability))
            .Select(p => (p.Name, Read: p.Get!))
            .ToArray();
        if (lists.Length == 0)
        {
            return;
        }

        typeInfo.OnDeserialized += instance =>
        {
            foreach (var (name, read) in lists)
            {
                if (read(instance) is IEnumerable items && IndexOfNull(items) is >= 0 and var index)
                {
                    throw new NullElementException($"{name}[{index.ToString(CultureInfo.InvariantCulture)}]");
                }
            }
        };
    }

    private static bool RefusesNull(PropertyInfo property, NullabilityInfoContext nullability)
    {
        if (!typeof(IEnumerable).IsAssignableFrom(property.PropertyType))
        {
            return false;
        }

        var info = nullability.Create(property);
        var element = info.ElementType ?? (info.GenericTypeArguments is [var single] ? single : null);
        return element is { Type.IsValueType: false, ReadState: NullabilityState.NotNull };
    }

    private static int IndexOfNull(IEnumerable items)
    {
        var index = 0;
        foreach (var item in items)
        {
            if (item is null)
            {
                return index;
            }

            index++;
        }

        return -1;
    }
}

/// <summary>
/// Elementul null gasit, ca <c>lines[0]</c>, fata de obiectul care tine lista; serializatorul pune in <see cref="JsonException.Path"/> calea acelui obiect.
/// </summary>
public sealed class NullElementException(string element) : JsonException("Lista are un element gol.")
{
    /// <summary>Campul in forma erorilor de validare: <c>lines[1].lots[0]</c>.</summary>
    public string Field => Path is { Length: > 2 } path && path.StartsWith("$.", StringComparison.Ordinal) ? $"{path[2..]}.{element}" : element;
}
