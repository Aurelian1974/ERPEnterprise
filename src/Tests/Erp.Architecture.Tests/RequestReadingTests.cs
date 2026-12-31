using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Erp.Core.Api;
using Erp.Core.Contracts;

namespace Erp.Architecture.Tests;

/// <summary>Citirea cererilor (NET-10, R104, R110): o lista lipsa sau un element null da o eroare de citire (400), nu una neprevazuta (500).</summary>
public sealed class RequestReadingTests
{
    private static List<Type> Requests() => Directory.EnumerateFiles(AppContext.BaseDirectory, "Erp.*.Application.dll").Select(Assembly.LoadFrom)
        .SelectMany(a => a.GetTypes())
        .Where(t => t is { IsAbstract: false, IsGenericTypeDefinition: false } && typeof(MediatR.IBaseRequest).IsAssignableFrom(t))
        .ToList();

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver().WithAddedModifier(DecimalText.Apply).WithAddedModifier(RequiredValues.Apply),
    };

    /// <summary>
    /// Alegerile verificate de validarea comuna sunt fie cele trimise (parametru al comenzii), fie calculate de ea; o comanda care le calculeaza, dar le si
    /// primeste din cerere, ar trece validarea cu alte alegeri decat cele folosite de handler (R111).
    /// </summary>
    [Fact]
    public void A_generation_command_does_not_accept_picks_it_computes_itself()
    {
        var commands = Requests().Where(t => typeof(IGenerateFromSources).IsAssignableFrom(t)).ToList();
        Assert.True(commands.Count >= 10, $"Prea putine comenzi de generare: {commands.Count}.");
        Assert.Empty(commands.Where(t => t.GetProperty(nameof(IGenerateFromSources.Picks)) is not null
            && t.GetConstructors().All(c => c.GetParameters().All(p => p.Name != nameof(IGenerateFromSources.Picks)))).Select(t => t.FullName));
    }

    /// <summary>
    /// O comanda nu citeste elementele listelor in constructor: el ruleaza inaintea verificarii comune, deci o lista lipsa sau un element null ar da 500.
    /// Alegerile calculate ale unei generari se expun prin implementarea explicita a lui IGenerateFromSources.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "NET-10")]
    public void No_request_throws_an_unexpected_error_while_it_is_read()
    {
        var requests = Requests();
        Assert.True(requests.Count > 500, $"Prea putine cereri gasite: {requests.Count}.");

        var checkedLists = 0;
        var problems = new List<string>();
        foreach (var request in requests)
        {
            var lists = request.GetProperties().Where(p => p.PropertyType != typeof(string) && p.PropertyType != typeof(byte[])
                && typeof(IEnumerable).IsAssignableFrom(p.PropertyType)).Select(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name)).ToList();
            checkedLists += lists.Count;
            foreach (var json in lists.SelectMany(l => new[] { $$"""{"{{l}}":[null]}""", $$"""{"{{l}}":null}""" }))
            {
                try
                {
                    JsonSerializer.Deserialize(json, request, Options);
                }
                catch (Exception error) when (error is JsonException or NotSupportedException)
                {
                    // Refuzul asteptat, respectiv un tip care nu se citeste din JSON (fisierele incarcate).
                }
                catch (Exception error)
                {
                    problems.Add($"{request.FullName} {json}: {error.GetType().Name}");
                }
            }
        }

        Assert.True(checkedLists > 150, $"Prea putine liste verificate: {checkedLists}.");
        Assert.Empty(problems);
    }

    /// <summary>
    /// Versiunea se primeste ca byte[], pe cerere si in elementele listelor ei: un text care nu e Base64 e refuzat la citire (400); primit ca text, conversia
    /// din store ar da 500 (R250).
    /// </summary>
    [Fact]
    [Trait("Criteriu", "NET-10")]
    public void A_row_version_is_never_received_as_text()
    {
        var read = new HashSet<Type>();
        var waiting = new Stack<Type>(Requests());
        while (waiting.TryPop(out var type))
        {
            if (type.FullName?.StartsWith("Erp.", StringComparison.Ordinal) != true || !read.Add(type))
            {
                continue;
            }

            foreach (var part in type.GetProperties().Select(p => p.PropertyType))
            {
                waiting.Push(part.GetElementType() ?? part);
                foreach (var argument in part.GetGenericArguments())
                {
                    waiting.Push(argument);
                }
            }
        }

        var versions = read.SelectMany(t => t.GetProperties()).Where(p => p.Name.EndsWith("RowVersion", StringComparison.Ordinal)).ToList();
        Assert.True(versions.Count > 200, $"Prea putine versiuni gasite: {versions.Count}.");
        Assert.Contains(versions, p => p.DeclaringType == typeof(Erp.Core.Application.Items.VatRateInput));
        Assert.Empty(versions.Where(p => p.PropertyType != typeof(byte[])).Select(p => $"{p.DeclaringType!.FullName}.{p.Name}"));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Erp.Core.Application.Reports.SaveReportView>("""{"rowVersion":"nu e Base64"}""", Options));
    }

    /// <summary>
    /// Comenzile fara <c>Id</c>, dupa alta cheie (firma, partenerul, articolul, codul), a caror versiune lipsa inseamna „prima salvare”: procedura fiecareia refuza
    /// salvarea fara versiune cand inregistrarea exista deja (cele doua generari de factura cer versiunea in validator, cand se adauga la o ciorna). O comanda
    /// noua se adauga aici numai dupa ce i s-a verificat procedura.
    /// </summary>
    private static readonly string[] RefusedByTheirOwnRule =
    [
        "GenerateInvoice", "IssueAdvanceInvoice", "SaveAnafCompany", "SaveCloseStep", "SaveCustomerTerms", "SaveDimensionType", "SaveInstallationSettings",
        "SaveItemPurchaseSettings", "SaveItemStockSettings", "SaveItemTradeInfo", "SavePartnerFinanceProfile", "SaveRetentionSettings", "SaveSmtpSettings",
        "SaveSupplierTerms", "SetItemBlock", "SetItemFamily", "SetPartnerBlock",
    ];

    /// <summary>
    /// O versiune care poate lipsi, oriunde in comanda, e ceruta de undeva cand inregistrarea exista: altfel salvarea ar suprascrie modificarea altcuiva fara refuz
    /// (SP-18, R242). Comanda cu <c>Id</c> obligatoriu o cere prin tip (<c>byte[] RowVersion</c>, fara <c>?</c>), deci la citirea cererii; cele cu <c>int? Id</c>,
    /// randurile lor si obiectul interior al unei comenzi cu <c>Id</c> obligatoriu, prin validarea comuna (<c>RowVersionRule</c>).
    /// </summary>
    [Fact]
    [Trait("Criteriu", "SP-18")]
    public void A_version_that_may_be_missing_is_required_when_the_record_exists()
    {
        var nullability = new NullabilityInfoContext();
        var found = 0;
        var unprotected = new List<string>();
        foreach (var command in Requests().Where(t => t.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ICommand<>))))
        {
            var existing = HasRequiredId(command);
            foreach (var (path, owner, version, inList, depth) in Versions(command, string.Empty, false, []))
            {
                found++;
                // Conditiile validarii comune (VersionedPart): numai numele exact RowVersion, iar fara Id propriu numai obiectul pus direct in comanda.
                var common = version.Name == "RowVersion" && (owner == command
                    ? owner.GetProperty("Id") is not null && !existing
                    : owner.GetProperty("Id") is not null || (existing && !inList && depth == 1));
                var asked = common || nullability.Create(version).ReadState == NullabilityState.NotNull;
                if (!asked)
                {
                    unprotected.Add(path.Length == 0 && !existing ? command.Name : $"{command.FullName}: {path}{version.Name}");
                }
            }
        }

        Assert.True(found > 350, $"Prea putine versiuni gasite: {found}.");
        Assert.Equal(RefusedByTheirOwnRule, unprotected.Order(StringComparer.Ordinal));
    }

    private static bool HasRequiredId(Type type) => type.GetProperty("Id") is { } id && Nullable.GetUnderlyingType(id.PropertyType) is null;

    private static IEnumerable<(string Path, Type Owner, PropertyInfo Version, bool InList, int Depth)> Versions(Type type, string path, bool inList,
        IReadOnlyList<Type> parents)
    {
        if (type.FullName?.StartsWith("Erp.", StringComparison.Ordinal) != true || type.IsEnum || parents.Contains(type))
        {
            yield break;
        }

        foreach (var property in type.GetProperties())
        {
            if (property.PropertyType == typeof(byte[]) && property.Name.EndsWith("RowVersion", StringComparison.Ordinal))
            {
                yield return (path, type, property, inList, parents.Count);
                continue;
            }

            var element = property.PropertyType.GetElementType() ?? property.PropertyType.GetGenericArguments().FirstOrDefault();
            foreach (var inner in Versions(element ?? property.PropertyType, $"{path}{property.Name}.", inList || element is not null, [.. parents, type]))
            {
                yield return inner;
            }
        }
    }
}
