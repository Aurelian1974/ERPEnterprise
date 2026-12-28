using System.Text.Json.Nodes;
using Erp.Configuration;
using Erp.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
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

    /// <summary>R229: antetele de securitate pe raspunsurile Host-ului: starea, pagina de autentificare, API-ul si un fisier lipsa (fara baza de date, ultimele trei sunt refuzate de garda schemei).</summary>
    [Theory]
    [InlineData("/health/live")]
    [InlineData("/account/login")]
    [InlineData("/api/nu-exista")]
    [InlineData("/nu-exista.js")]
    public async Task Every_response_carries_the_security_headers(string path)
    {
        using var client = host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.True(response.Headers.TryGetValues("X-Content-Type-Options", out var values), $"{path}: {(int)response.StatusCode}");
        Assert.Equal(["nosniff"], values);
        Assert.Equal([SecurityHeaders.ContentSecurityPolicy], response.Headers.GetValues("Content-Security-Policy"));
    }

    /// <summary>R229: si pe pagina de mentenanta, servita inaintea restului pipeline-ului (10.4): antetele se pun inaintea ei.</summary>
    [Fact]
    public async Task The_maintenance_page_carries_the_security_headers()
    {
        var flag = Path.Combine(Path.GetTempPath(), $"erp-mentenanta-{Guid.NewGuid():N}.flag");
        await File.WriteAllTextAsync(flag, string.Empty, TestContext.Current.CancellationToken);
        try
        {
            await using var maintenance = host.WithWebHostBuilder(web => web.UseSetting("Erp:MaintenanceFlagPath", flag));
            // Cererea serverului de test nu are adresa, deci nu e socotita de pe masina serverului.
            using var client = maintenance.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });
            using var response = await client.GetAsync(new Uri("/", UriKind.Relative), TestContext.Current.CancellationToken);

            Assert.Equal(System.Net.HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal("300", Assert.Single(response.Headers.GetValues("Retry-After")));
            Assert.Equal(["nosniff"], response.Headers.GetValues("X-Content-Type-Options"));
            Assert.Equal([SecurityHeaders.ContentSecurityPolicy], response.Headers.GetValues("Content-Security-Policy"));
        }
        finally
        {
            File.Delete(flag);
        }
    }

    /// <summary>R229: tratarea exceptiilor goleste antetele scrise inainte; cele de securitate se pun la plecarea raspunsului, deci raman si pe eroarea 500.</summary>
    [Fact]
    public async Task The_security_headers_survive_the_exception_handling()
    {
        using var failing = new HostBuilder().ConfigureWebHost(web => web.UseTestServer().Configure(app =>
        {
            app.UseSecurityHeaders();
            app.UseExceptionHandler(new ExceptionHandlerOptions { ExceptionHandler = static context => context.Response.WriteAsync("eroare") });
            app.Run(static _ => throw new InvalidOperationException("proba"));
        })).Build();
        await failing.StartAsync(TestContext.Current.CancellationToken);

        using var client = failing.GetTestClient();
        using var response = await client.GetAsync(new Uri("/", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(System.Net.HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(["nosniff"], response.Headers.GetValues("X-Content-Type-Options"));
        Assert.Equal([SecurityHeaders.ContentSecurityPolicy], response.Headers.GetValues("Content-Security-Policy"));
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
