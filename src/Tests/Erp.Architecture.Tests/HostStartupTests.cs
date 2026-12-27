using System.Text.Json.Nodes;
using Erp.Configuration;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.OpenApi;

namespace Erp.Architecture.Tests;

/// <summary>
/// Erp.Host porneste (R193): Program.cs ruleaza intreg, cu inregistrarile validate la construire (mediul Development) si cu toate rutele, fara
/// baza de date. Compilarea, testele modulelor si integrarea SQL nu pornesc Host-ul, deci un serviciu neinregistrat, o ruta dubla sau un DTO
/// pe care System.Text.Json nu il accepta se vedeau abia la pornire. Tot aici, contractul din depozit e cel al codului (UI-03b).
/// </summary>
public sealed class HostStartupTests(HostStartupTests.DevelopmentHost host) : IClassFixture<HostStartupTests.DevelopmentHost>
{
    private static readonly string Contract = Path.Combine(TodaySourceTests.RepositoryRoot(), "src", "Web", "erp-web", "openapi", "erp-api.json");

    [Fact]
    public void Every_route_answers_a_single_endpoint()
    {
        var endpoints = host.Services.GetServices<EndpointDataSource>().SelectMany(s => s.Endpoints).OfType<RouteEndpoint>().ToList();
        Assert.True(endpoints.Count > 1_000, $"numai {endpoints.Count} rute");

        var doubled = endpoints
            .SelectMany(e => (e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["*"]).Select(m => $"{m} {Shape(e.RoutePattern)}"))
            .GroupBy(route => route, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).Order(StringComparer.Ordinal);
        Assert.Empty(doubled);
    }

    [Fact]
    public async Task The_committed_contract_is_the_one_of_the_code()
    {
        var provider = host.Services.GetRequiredKeyedService<IOpenApiDocumentProvider>("v1");
        var document = await provider.GetOpenApiDocumentAsync(TestContext.Current.CancellationToken);
        var actual = JsonNode.Parse(await document.SerializeAsJsonAsync(OpenApiSpecVersion.OpenApi3_1, TestContext.Current.CancellationToken))!.AsObject();

        // Aceeasi forma ca scripts/fetch-openapi.mjs: fara versiunea build-ului si adresa serverului, numai API-ul.
        actual["info"]!["version"] = "dev";
        actual.Remove("servers");
        var paths = actual["paths"]!.AsObject();
        foreach (var path in paths.Select(p => p.Key).Where(p => !p.StartsWith("/api/", StringComparison.Ordinal)).ToList())
        {
            paths.Remove(path);
        }

        var expected = JsonNode.Parse(await File.ReadAllTextAsync(Contract, TestContext.Current.CancellationToken));
        var difference = FirstDifference(expected, actual, string.Empty);
        Assert.True(difference is null,
            $"openapi/erp-api.json difera de contractul codului la {difference}. Ruleaza „npm run api” cu Host-ul pornit si pune fisierele in acelasi commit (UI-03b).");
    }

    /// <summary>Adresa fara numele parametrilor: /a/{id} si /a/{code} raspund la aceeasi cerere; constrangerile le deosebesc.</summary>
    private static string Shape(Microsoft.AspNetCore.Routing.Patterns.RoutePattern pattern) =>
        string.Join('/', pattern.PathSegments.Select(segment => string.Concat(segment.Parts.Select(part => part switch
        {
            Microsoft.AspNetCore.Routing.Patterns.RoutePatternLiteralPart literal => literal.Content,
            Microsoft.AspNetCore.Routing.Patterns.RoutePatternParameterPart parameter =>
                "{" + string.Join(':', parameter.ParameterPolicies.Select(p => p.Content)) + (parameter.IsCatchAll ? "**" : string.Empty) + "}",
            _ => part.ToString(),
        }))));

    private static string? FirstDifference(JsonNode? expected, JsonNode? actual, string path)
    {
        switch (expected, actual)
        {
            case (JsonObject a, JsonObject b):
                return a.Select(p => p.Key).Union(b.Select(p => p.Key))
                    .Select(key => a.ContainsKey(key) && b.ContainsKey(key) ? FirstDifference(a[key], b[key], $"{path}/{key}") : $"{path}/{key}")
                    .FirstOrDefault(d => d is not null);
            case (JsonArray a, JsonArray b) when a.Count == b.Count:
                return a.Zip(b).Select((pair, i) => FirstDifference(pair.First, pair.Second, $"{path}/{i}")).FirstOrDefault(d => d is not null);
            default:
                return JsonNode.DeepEquals(expected, actual) ? null : path;
        }
    }

    /// <summary>Host-ul in Development, fara sincronizarea bazei, fara serviciile de fundal (toate citesc baza) si cu o adresa de baza care nu exista.</summary>
    public sealed class DevelopmentHost : WebApplicationFactory<Program>
    {
        // Pe o masina cu ERP-ul instalat, configurarea instantei ar inlocui adresa de mai jos cu baza reala.
        public DevelopmentHost() => Environment.SetEnvironmentVariable(InstanceDataPaths.InstanceDirectoryVariable, null);

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(Environments.Development);
            builder.UseSetting("DevDatabase:AutoSync", "false");
            builder.UseSetting("Database:Server", "tcp:127.0.0.1,1");
            builder.UseSetting("Database:Name", "FARA_BAZA");
            // Fara trimiterea jurnalelor: pe masina de dezvoltare, Seq ar primi evenimentele testului ca ale aplicatiei.
            builder.UseSetting("Telemetry:OtlpEndpoint", string.Empty);
            builder.ConfigureServices(services => services.RemoveAll<IHostedService>());
        }
    }
}
