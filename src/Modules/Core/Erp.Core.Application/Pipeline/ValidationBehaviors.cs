using System.Collections;
using System.Globalization;
using System.Reflection;
using Erp.Core.Contracts;
using FluentValidation;
using MediatR;

namespace Erp.Core.Application.Pipeline;

/// <summary>4.1 pasul 4: validatorii FluentValidation ai comenzii sau ai interogarii; 400 cu erorile pe camp (NET-11), cu textele din <see cref="ValidationTexts"/>.</summary>
internal sealed class ValidationBehavior<TRequest, TResponse>(IEnumerable<IValidator<TRequest>> validators) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        var failures = new List<FluentValidation.Results.ValidationFailure>();
        foreach (var validator in validators)
        {
            var result = await validator.ValidateAsync(request, cancellationToken).ConfigureAwait(false);
            failures.AddRange(result.Errors);
        }

        foreach (var version in RowVersionRule<TRequest>.Missing(request).Where(v => failures.TrueForAll(f => f.PropertyName != v)).ToList())
        {
            failures.Add(new FluentValidation.Results.ValidationFailure(version, "Lipsește versiunea înregistrării."));
        }

        if (failures.Count > 0)
        {
            throw new ErpValidationException(failures
                .GroupBy(f => FieldName(f.PropertyName), StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Select(f => f.ErrorMessage).Distinct(StringComparer.Ordinal).ToArray(), StringComparer.Ordinal));
        }

        return await next(cancellationToken).ConfigureAwait(false);
    }

    // Numele campurilor ca in JSON-ul API (camelCase), de exemplu Lines[0].Quantity -> lines[0].quantity.
    internal static string FieldName(string propertyName) =>
        string.Join('.', propertyName.Split('.').Select(p => p.Length == 0 ? p : char.ToLowerInvariant(p[0]) + p[1..]));
}

/// <summary>
/// Comanda care creeaza sau modifica (<c>int? Id</c>, <c>byte[]? RowVersion</c>): cu <c>Id</c> dat, versiunea e obligatorie, altfel procedurile care
/// sar verificarea cand ea lipseste ar suprascrie modificarea altcuiva fara refuz (SP-18, R242). La fel pentru obiectele si randurile din comanda, dupa
/// <c>Id</c>-ul lor; obiectul interior al unei comenzi cu <c>Id</c> obligatoriu (revizia unei comenzi sau a unei oferte) e chiar inregistrarea ei, deci
/// cere versiunea si fara <c>Id</c> propriu. Versiunea obligatorie prin tip (<c>byte[]</c>, fara <c>?</c>) e verificata la citirea cererii.
/// </summary>
internal static class RowVersionRule<TRequest>
{
    private static readonly VersionedPart? Command = RequestMetadata<TRequest>.IsCommand ? VersionedPart.Of(typeof(TRequest), []) : null;

    /// <summary>Caile versiunilor care lipsesc: <c>RowVersion</c>, <c>Order.RowVersion</c>, <c>Rows[2].RowVersion</c>.</summary>
    public static IEnumerable<string> Missing(TRequest request) => Command is null || request is null ? [] : Command.Missing(request, string.Empty, false);
}

/// <summary>Un tip al cererii care are o versiune sau o contine; structura se citeste o data pe tip de comanda.</summary>
internal sealed class VersionedPart
{
    private const string VersionName = "RowVersion";

    private readonly PropertyInfo? _version;
    private readonly PropertyInfo? _id;
    private readonly List<(PropertyInfo Property, bool IsList, VersionedPart Part)> _parts = [];

    private VersionedPart(Type type)
    {
        _version = type.GetProperty(VersionName) is { } version && version.PropertyType == typeof(byte[]) ? version : null;
        _id = type.GetProperty("Id");
    }

    /// <summary>null cand nici tipul, nici ce contine el nu are versiune; <paramref name="parents"/> opreste tipurile care se contin pe ele insele.</summary>
    public static VersionedPart? Of(Type type, IReadOnlyList<Type> parents)
    {
        if (type.FullName?.StartsWith("Erp.", StringComparison.Ordinal) != true || type.IsEnum || parents.Contains(type))
        {
            return null;
        }

        var part = new VersionedPart(type);
        foreach (var property in type.GetProperties().Where(p => p.GetIndexParameters().Length == 0))
        {
            var element = property.PropertyType.IsArray || property.PropertyType.GetInterfaces().Contains(typeof(IEnumerable))
                ? property.PropertyType.GetElementType() ?? property.PropertyType.GetGenericArguments().FirstOrDefault()
                : null;
            if (Of(element ?? property.PropertyType, [.. parents, type]) is { } inner)
            {
                part._parts.Add((property, element is not null, inner));
            }
        }

        return part._version is not null || part._parts.Count > 0 ? part : null;
    }

    public IEnumerable<string> Missing(object value, string path, bool ofExistingRecord)
    {
        var id = _id?.GetValue(value);
        var isCommand = path.Length == 0;
        var isRequiredId = _id is not null && Nullable.GetUnderlyingType(_id.PropertyType) is null;

        // Id-ul obligatoriu al comenzii inseamna o inregistrare existenta, dar versiunea ei e ceruta deja la citirea cererii; la un rand, 0 inseamna unul nou.
        var exists = isRequiredId ? !isCommand && Convert.ToInt64(id, CultureInfo.InvariantCulture) > 0 : id is not null;
        if (_version is not null && (exists || ofExistingRecord) && _version.GetValue(value) is not byte[] { Length: > 0 })
        {
            yield return path + VersionName;
        }

        foreach (var (property, isList, part) in _parts)
        {
            if (property.GetValue(value) is not { } inner)
            {
                continue;
            }

            var index = 0;
            foreach (var item in isList ? (IEnumerable)inner : new[] { inner })
            {
                var itemPath = isList ? string.Create(CultureInfo.InvariantCulture, $"{path}{property.Name}[{index}].") : $"{path}{property.Name}.";
                foreach (var missing in part.Missing(item, itemPath, !isList && isCommand && isRequiredId))
                {
                    yield return missing;
                }

                index++;
            }
        }
    }
}

/// <summary>4.1 pasul 5: comenzile cu data contabila intr-o perioada inchisa sunt refuzate (P4, 409).</summary>
internal sealed class PeriodLockBehavior<TRequest, TResponse>(IPeriodLock periods, ICurrentContext context) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        if (RequestMetadata<TRequest>.IsCommand && request is IAccountingDated dated
            && await periods.IsClosedAsync(context.CompanyId, dated.AccountingDate, cancellationToken).ConfigureAwait(false))
        {
            throw ErpException.Conflict(CoreErrorCodes.PeriodClosed,
                $"Perioada {dated.AccountingDate:MM.yyyy} este închisă; alegeți o dată dintr-o perioadă deschisă sau cereți redeschiderea.");
        }

        return await next(cancellationToken).ConfigureAwait(false);
    }
}
