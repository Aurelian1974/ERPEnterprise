using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Erp.Core.Api;

/// <summary>
/// Listele si obiectele pe care tipul cererii nu le admite goale sunt verificate la citirea ei, cu 400 pe campul lor (NET-10): lista sau obiectul
/// lipsa ori <c>null</c> (<c>IReadOnlyList&lt;Linie&gt; Lines</c>, <c>Antet Header</c>, fara <c>?</c>) si elementul <c>null</c> al listei. Serializatorul
/// le lasa sa treaca, iar validatorii si handler-ele le citesc fara sa se astepte la null, deci ar da 500. La fel versiunea inregistrarii
/// (<c>byte[] RowVersion</c>), lipsa sau goala: ajunsa null la procedura, ar suprascrie modificarea altcuiva fara refuz (R242). Contractul OpenAPI
/// le cere deja; un validator nou nu trebuie sa le verifice singur. Textele raman ale validatorilor, cu mesajele lor.
/// </summary>
public static class RequiredValues
{
    private const string EmptyElement = "Lista are un element gol.";
    private const string Missing = "Câmpul este obligatoriu.";
    private const string MissingVersion = "Lipsește versiunea înregistrării.";

    /// <summary>Modificatorul de contract pentru <see cref="JsonSerializerOptions"/> ale API-ului; scrierea raspunsurilor ramane neatinsa.</summary>
    public static void Apply(JsonTypeInfo typeInfo)
    {
        ArgumentNullException.ThrowIfNull(typeInfo);
        if (typeInfo.Kind != JsonTypeInfoKind.Object || !DecimalText.IsMigrated(typeInfo.Type))
        {
            return;
        }

        var nullability = new NullabilityInfoContext();
        var rules = typeInfo.Properties
            .Where(p => p.Get is not null && (p.Set is not null || p.AssociatedParameter is not null))   // numai ce vine din cerere, nu si ce se calculeaza
            .Select(p => p.AttributeProvider is PropertyInfo property ? Rule.For(p.Name, p.Get!, nullability.Create(property), property.PropertyType) : null)
            .OfType<Rule>()
            .ToArray();
        if (rules.Length == 0)
        {
            return;
        }

        typeInfo.OnDeserialized += instance =>
        {
            foreach (var rule in rules)
            {
                rule.Check(instance);
            }
        };
    }

    private sealed record Rule(string Name, Func<object, object?> Read, bool ValueRequired, bool ElementsRequired, bool IsVersion)
    {
        public static Rule? For(string name, Func<object, object?> read, NullabilityInfo info, Type type)
        {
            var isBinary = type == typeof(byte[]);
            var isList = type != typeof(string) && !isBinary && typeof(IEnumerable).IsAssignableFrom(type);
            var element = isList ? info.ElementType ?? (info.GenericTypeArguments is [var single] ? single : null) : null;
            var value = info.ReadState == NullabilityState.NotNull && (isList || isBinary || (type.IsClass && DecimalText.IsMigrated(type)));
            var elements = element is { Type.IsValueType: false, ReadState: NullabilityState.NotNull };
            return value || elements ? new Rule(name, read, value, elements, isBinary && name.EndsWith("Version", StringComparison.Ordinal)) : null;
        }

        public void Check(object instance)
        {
            var value = Read(instance);
            if (value is null || (IsVersion && value is byte[] { Length: 0 }))
            {
                if (ValueRequired)
                {
                    throw new RequestValueException(Name, IsVersion ? MissingVersion : Missing);
                }

                return;
            }

            if (ElementsRequired && IndexOfNull((IEnumerable)value) is >= 0 and var index)
            {
                throw new RequestValueException($"{Name}[{index.ToString(CultureInfo.InvariantCulture)}]", EmptyElement);
            }
        }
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
/// O valoare a cererii refuzata la citire, cu mesaj pentru utilizator. <paramref name="relativeField"/> e campul fata de obiectul care il tine, ca
/// <c>lines</c> sau <c>lines[0]</c>, cand refuzul vine dupa citirea obiectului (serializatorul pune in <see cref="JsonException.Path"/> calea lui);
/// gol cand refuza chiar convertorul valorii, iar calea e a ei.
/// </summary>
public sealed class RequestValueException(string? relativeField, string message) : JsonException(message)
{
    /// <summary>Mesajul dat la creare; serializatorul il poate completa pe cel al exceptiei cu detalii tehnice.</summary>
    public string UserMessage { get; } = message;

    /// <summary>Campul in forma erorilor de validare: <c>lines[1].lots[0]</c>.</summary>
    public string Field
    {
        get
        {
            var owner = Path is { Length: > 2 } path && path.StartsWith("$.", StringComparison.Ordinal) ? path[2..] : string.Empty;
            return relativeField is null ? owner : owner.Length == 0 ? relativeField : $"{owner}.{relativeField}";
        }
    }
}
