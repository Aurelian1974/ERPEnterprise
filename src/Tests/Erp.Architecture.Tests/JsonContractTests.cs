using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Erp.Architecture.Tests;

/// <summary>
/// Tipurile care ajung in raspunsurile si cererile API-ului (R193): System.Text.Json refuza un membru „required” care e si ignorat
/// („marked required but does not specify a setter”), iar eroarea apare abia la construirea punctelor de API, deci Host-ul nu mai porneste,
/// desi compilarea si testele trec.
/// </summary>
public sealed class JsonContractTests
{
    private static List<Type> Types() => Directory.EnumerateFiles(AppContext.BaseDirectory, "Erp.*.dll")
        .Where(f => Path.GetFileNameWithoutExtension(f) is var name && (name.EndsWith(".Application", StringComparison.Ordinal)
            || name.EndsWith(".Contracts", StringComparison.Ordinal)))
        .Select(Assembly.LoadFrom).SelectMany(a => a.GetTypes()).Where(t => t is { IsGenericTypeDefinition: false }).ToList();

    [Fact]
    [Trait("Criteriu", "R193")]
    public void No_member_is_both_required_and_ignored_by_the_serializer()
    {
        var types = Types();
        Assert.True(types.Count > 1000, $"Prea putine tipuri gasite: {types.Count}.");

        var offenders = types.SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(p => p.GetCustomAttribute<RequiredMemberAttribute>() is not null
                && p.GetCustomAttribute<JsonIgnoreAttribute>() is { Condition: JsonIgnoreCondition.Always })
            .Select(p => $"{p.DeclaringType!.FullName}.{p.Name}").ToList();

        Assert.True(offenders.Count == 0, "Membri „required” cu [JsonIgnore] (Host-ul nu porneste): " + string.Join(", ", offenders));
    }

    [Fact]
    [Trait("Criteriu", "R193")]
    public void The_billing_plan_detail_can_be_described_by_the_serializer()
    {
        // Tipul care a oprit Host-ul la G65: metadatele lui se construiesc fara eroare si precizia nu apare in raspuns.
        var type = Types().Single(t => t.FullName == "Erp.Sales.Application.BillingPlans.BillingPlanDetail");
        var info = new JsonSerializerOptions(JsonSerializerDefaults.Web) { TypeInfoResolver = new DefaultJsonTypeInfoResolver() }.GetTypeInfo(type);
        // Un membru ignorat ramane in metadate, dar fara citire si fara scriere: nu ajunge in raspuns si nu e cerut la citire.
        Assert.True(Assert.Single(info.Properties, p => p.Name == "amounts") is { Get: null, Set: null, IsRequired: false });
        Assert.Contains(info.Properties, p => p.Name == "header");
    }
}
