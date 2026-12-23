using System.Text.Json;
using Erp.Core.Infrastructure.Licensing;
using Erp.Hosting;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Erp.Architecture.Tests;

/// <summary>
/// Pornirea Erp.Host in proces, fara baza (R193): Program.cs ruleaza intreg, containerul e validat, punctele de API se construiesc si
/// documentul OpenAPI se genereaza. Erorile de pornire pe care compilarea si celelalte teste nu le vad (inregistrari DI lipsa, rute duble,
/// tipuri pe care serializatorul le refuza) opresc livrarea inainte de commit. Pornirea cu baza reala ramane pe testele E2E.
/// Limita: testul ruleaza in mediul Development, deci ramurile din Program.cs care exista numai in productie (configurarea din
/// ERP_INSTANCE_DIR, cheile Data Protection din baza cu certificatul instalarii, licenta fara regimul de dezvoltare) nu sunt verificate.
/// </summary>
public sealed class HostStartupTests(HostStartupTests.StartedHost host) : IClassFixture<HostStartupTests.StartedHost>
{
    [Fact]
    [Trait("Criteriu", "R193")]
    public void Every_background_service_is_either_started_or_listed_as_reading_the_database()
    {
        _ = host.Services;

        Assert.True(host.Unclassified.Count == 0, "Servicii de fundal noi, neclasificate: " + string.Join(", ", host.Unclassified)
            + ". Daca serviciul citeste baza la pornire, trece-l in StartedHost.ReadsTheDatabase, cu motivul; altfel in StartsWithoutDatabase.");
        var missing = StartedHost.ReadsTheDatabase.Keys.Except(host.NotStarted.Select(n => n.Type)).Select(t => t.Name).ToList();
        Assert.True(missing.Count == 0, "Servicii din StartedHost.ReadsTheDatabase pe care Erp.Host nu le mai inregistreaza: " + string.Join(", ", missing));
    }

    [Fact]
    [Trait("Criteriu", "R193")]
    public void The_host_is_built_on_the_unreachable_sql_server()
    {
        // Program.cs a citit serverul pus de test, nu pe cel de dezvoltare: conexiunea sesiunii (nedeschisa) e facuta din textul construit acolo.
        using var scope = host.Services.CreateScope();
        var session = scope.ServiceProvider.GetRequiredService<Erp.Core.Infrastructure.Data.DbSession>();
        Assert.Equal(StartedHost.UnreachableSqlServer, session.Connection.DataSource);
    }

    [Fact]
    [Trait("Criteriu", "R193")]
    public void The_services_left_out_of_the_start_can_still_be_built()
    {
        // Lista se umple la pornirea gazdei: testul trebuie sa treaca si rulat singur.
        _ = host.Services;

        // Nu pornesc (ar citi baza), dar se construiesc din container: o dependenta lipsa a lor opreste testul.
        foreach (var (type, create) in host.NotStarted)
        {
            Assert.IsType(type, create(host.Services));
        }

        Assert.Equal(StartedHost.ReadsTheDatabase.Count, host.NotStarted.Count);
    }

    [Fact]
    [Trait("Criteriu", "R193")]
    public void Every_endpoint_is_built()
    {
        var endpoints = Endpoints();

        // Enumerarea construieste fiecare punct (parametri, metadate, tipurile de raspuns); pragul prinde un modul ramas nemapat.
        Assert.True(endpoints.Count > MinimumEndpoints, $"Prea putine puncte de API construite: {endpoints.Count}.");
        Assert.All(endpoints, e => Assert.NotNull(e.RequestDelegate));
        foreach (var module in new[] { "core", "finance", "inventory", "purchasing", "sales", "integrations", "fixed-assets" })
        {
            Assert.Contains(endpoints, e => e.RoutePattern.RawText!.TrimStart('/').StartsWith($"api/{module}/", StringComparison.Ordinal));
        }
    }

    [Fact]
    [Trait("Criteriu", "R193")]
    public void No_two_endpoints_share_method_and_template()
    {
        // Doua rute cu aceeasi metoda si acelasi sablon dau AmbiguousMatchException abia la prima cerere. Numele parametrilor nu despart
        // rutele, iar :int si :long sunt aceeasi constrangere (orice numar intreg mic se potriveste cu amandoua).
        var duplicates = Endpoints()
            .SelectMany(e => (e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["*"])
                .Select(method => (Key: $"{method} {Template(e)} [ordine {e.Order}]", Endpoint: e)))
            .GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => $"{g.Key}: {string.Join(" | ", g.Select(x => x.Endpoint.DisplayName))}")
            .ToList();

        Assert.True(duplicates.Count == 0, "Rute duble (aceeasi metoda, acelasi sablon):\n" + string.Join("\n", duplicates));
    }

    [Fact]
    [Trait("Criteriu", "R193")]
    public void No_two_endpoints_share_a_name()
    {
        var duplicates = Endpoints()
            .Select(e => e.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName)
            .Where(name => name is not null)
            .GroupBy(name => name, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToList();

        Assert.True(duplicates.Count == 0, "Puncte de API cu acelasi nume: " + string.Join(", ", duplicates));
    }

    [Fact]
    [Trait("Criteriu", "R193")]
    public async Task The_OpenApi_document_is_generated()
    {
        using var client = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        using var response = await client.GetAsync(new Uri("/openapi/v1.json", UriKind.Relative), TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.True(response.IsSuccessStatusCode, $"Documentul OpenAPI nu s-a generat ({(int)response.StatusCode}): {body[..Math.Min(body.Length, 2000)]}");
        using var document = JsonDocument.Parse(body);
        var operations = document.RootElement.GetProperty("paths").EnumerateObject().Sum(path => path.Value.EnumerateObject().Count());
        Assert.True(operations > MinimumEndpoints, $"Prea putine operatii in documentul OpenAPI: {operations}.");
        Assert.True(document.RootElement.GetProperty("components").GetProperty("schemas").EnumerateObject().Any());
    }

    /// <summary>Sub numarul real, cu rezerva: prinde un modul intreg ramas nemapat, nu fiecare punct sters.</summary>
    private const int MinimumEndpoints = 500;

    private List<RouteEndpoint> Endpoints() =>
        host.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToList();

    // Sablonul fara numele parametrilor si cu :int si :long socotite la fel: /api/x/{id:int} si /api/x/{key:long} sunt aceeasi ruta.
    private static string Template(RouteEndpoint endpoint) => "/" + string.Join('/', endpoint.RoutePattern.PathSegments.Select(segment =>
        string.Concat(segment.Parts.Select(part => part switch
        {
            Microsoft.AspNetCore.Routing.Patterns.RoutePatternLiteralPart literal => literal.Content,
            Microsoft.AspNetCore.Routing.Patterns.RoutePatternSeparatorPart separator => separator.Content,
            Microsoft.AspNetCore.Routing.Patterns.RoutePatternParameterPart parameter =>
                "{" + (parameter.IsCatchAll ? "*" : string.Empty)
                + string.Concat(parameter.ParameterPolicies.Select(policy => ":" + (policy.Content is "int" or "long" ? "intreg" : policy.Content))) + (parameter.IsOptional ? "?" : string.Empty) + "}",
            _ => part.ToString(),
        }))));

    /// <summary>Erp.Host pornit o data pentru toate testele clasei, cu serverul de test in locul lui Kestrel.</summary>
    public sealed class StartedHost : WebApplicationFactory<Program>
    {
        /// <summary>
        /// Singurele servicii de fundal care nu pornesc in test, fiindca citesc baza la pornire. Un serviciu nou nu ajunge aici singur:
        /// pana e clasificat, testul pica.
        /// </summary>
        public static readonly IReadOnlyDictionary<Type, string> ReadsTheDatabase = new Dictionary<Type, string>
        {
            [typeof(SchemaVersionGuard)] = "citeste core.SchemaVersion la pornire si reincearca la 30 de secunde (10.5)",
            [typeof(LicenseRefresher)] = "citeste licenta din baza la pornire si la fiecare 5 minute (08, 4.1)",
        };

        /// <summary>Serviciile de fundal care pornesc si in test: ale platformei si cele care nu ating baza la pornire.</summary>
        public static readonly IReadOnlySet<string> StartsWithoutDatabase = new HashSet<string>(StringComparer.Ordinal)
        {
            // Serverul web (aici serverul de test) si incarcarea cheilor Data Protection, care in Development stau in profilul utilizatorului.
            "Microsoft.AspNetCore.Hosting.GenericWebHostService",
            "Microsoft.AspNetCore.DataProtection.Internal.DataProtectionHostedService",
        };

        /// <summary>Un port pe care nu asculta nimic: conexiunea e refuzata, nu ajunge la serverul de dezvoltare.</summary>
        public const string UnreachableSqlServer = "127.0.0.1,1";

        public List<(Type Type, Func<IServiceProvider, object> Create)> NotStarted { get; } = [];

        public List<string> Unclassified { get; } = [];

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            // Mediul si configurarea sunt cele de dezvoltare (appsettings.Development.json), cu trei valori puse aici: un server SQL care
            // refuza conexiunea pe loc (orice citire a bazei ramasa in pornire pica testul, nu atinge baza de dezvoltare), fara
            // sincronizarea bazei din Debug si fara trimiterea jurnalelor la Seq.
            builder.UseEnvironment(Environments.Development);
            builder.UseSetting("Database:Server", UnreachableSqlServer);
            builder.UseSetting("DevDatabase:AutoSync", "false");
            builder.UseSetting(Telemetry.EndpointKey, string.Empty);
            builder.ConfigureTestServices(services =>
                HostedServiceDescriptors.Classify(services, ReadsTheDatabase, StartsWithoutDatabase, NotStarted, Unclassified));
        }

        protected override IHost CreateHost(IHostBuilder builder)
        {
            // Validarea containerului e ceruta aici, explicit: nu depinde de mediul in care ruleaza testul.
            builder.UseDefaultServiceProvider(options =>
            {
                options.ValidateOnBuild = true;
                options.ValidateScopes = true;
            });
            return base.CreateHost(builder);
        }
    }
}

/// <summary>Serviciile de fundal ale unei gazde, dupa tipul lor (testele de pornire ale Erp.Host si Erp.Worker).</summary>
internal static class HostedServiceDescriptors
{
    /// <summary>
    /// Tipul serviciului de fundal. AddHostedService(sp => ...) il pastreaza in tipul functiei; o fabrica inregistrata direct ca
    /// IHostedService nu il spune, deci intoarce interfata, care nu e in nicio lista si ajunge la neclasificate.
    /// </summary>
    public static Type ImplementationType(ServiceDescriptor descriptor) =>
        descriptor.ImplementationType ?? descriptor.ImplementationInstance?.GetType()
        ?? descriptor.ImplementationFactory!.GetType().GenericTypeArguments[1];

    public static object Create(ServiceDescriptor descriptor, Type type, IServiceProvider provider) =>
        descriptor.ImplementationInstance ?? descriptor.ImplementationFactory?.Invoke(provider) ?? ActivatorUtilities.CreateInstance(provider, type);

    /// <summary>
    /// Lasa sa porneasca numai serviciile din <paramref name="startsWithoutDatabase"/>. Cele din lista nominala
    /// <paramref name="readsTheDatabase"/> sunt scoase si se construiesc apoi din container, fara a porni. Orice alt serviciu e scos si
    /// trecut in <paramref name="unclassified"/>: nu porneste (ar putea citi baza ori bloca pornirea), iar testul pica cu numele lui.
    /// </summary>
    public static void Classify(IServiceCollection services, IReadOnlyDictionary<Type, string> readsTheDatabase, IReadOnlySet<string> startsWithoutDatabase,
        List<(Type Type, Func<IServiceProvider, object> Create)> notStarted, List<string> unclassified)
    {
        // Gazda porneste numai serviciile fara cheie (IEnumerable<IHostedService>).
        foreach (var descriptor in services.Where(d => d.ServiceType == typeof(IHostedService) && !d.IsKeyedService).ToList())
        {
            var type = ImplementationType(descriptor);
            if (startsWithoutDatabase.Contains(type.FullName!))
            {
                continue;
            }

            services.Remove(descriptor);
            if (readsTheDatabase.ContainsKey(type))
            {
                notStarted.Add((type, provider => Create(descriptor, type, provider)));
            }
            else
            {
                unclassified.Add(type == typeof(IHostedService) ? "o fabrica inregistrata ca IHostedService, fara tipul serviciului" : type.FullName!);
            }
        }
    }
}

/// <summary>Clasificarea serviciilor de fundal folosita de testele de pornire (R193).</summary>
public sealed class HostedServiceDescriptorsTests
{
    private sealed class Listed : BackgroundService
    {
        protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;
    }

    private sealed class Reader : BackgroundService
    {
        protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;
    }

    private sealed class NewByType : BackgroundService
    {
        protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;
    }

    private sealed class NewByTypedFactory : BackgroundService
    {
        protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;
    }

    private sealed class NewByPlainFactory : BackgroundService
    {
        protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;
    }

    [Fact]
    [Trait("Criteriu", "R193")]
    public void An_unclassified_service_does_not_start_and_is_reported_whatever_way_it_was_registered()
    {
        var services = new ServiceCollection();
        services.AddHostedService<Listed>();
        services.AddHostedService(_ => new Reader());
        services.AddHostedService<NewByType>();
        services.AddHostedService(_ => new NewByTypedFactory());
        services.AddSingleton<IHostedService>(_ => new NewByPlainFactory());
        List<(Type Type, Func<IServiceProvider, object> Create)> notStarted = [];
        List<string> unclassified = [];

        HostedServiceDescriptors.Classify(services, new Dictionary<Type, string> { [typeof(Reader)] = "citeste baza" },
            new HashSet<string> { typeof(Listed).FullName! }, notStarted, unclassified);

        using var provider = services.BuildServiceProvider();
        // Porneste numai serviciul din lista celor fara baza; cel care citeste baza se poate construi, dar nu mai e serviciu de fundal.
        Assert.IsType<Listed>(Assert.Single(provider.GetServices<IHostedService>()));
        Assert.IsType<Reader>(Assert.Single(notStarted).Create(provider));
        Assert.Equal(
            [typeof(NewByType).FullName!, typeof(NewByTypedFactory).FullName!, "o fabrica inregistrata ca IHostedService, fara tipul serviciului"],
            unclassified);
    }
}
