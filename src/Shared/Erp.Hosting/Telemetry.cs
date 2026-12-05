using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Exporter;
using OpenTelemetry.Logs;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Erp.Hosting;

/// <summary>
/// Jurnalele si urmele (OpenTelemetry, ARHITECTURA_ERP „Observabilitate”) trimise prin OTLP/HTTP la Telemetry:OtlpEndpoint — in dezvoltare Seq
/// local (build/dev-seq.ps1, http://localhost:5341/ingest/otlp). Fara cheie nu se inregistreaza nimic: o instalare nu trimite date nicaieri
/// decat daca IT-ul clientului configureaza explicit un colector.
/// </summary>
public static class Telemetry
{
    public const string EndpointKey = "Telemetry:OtlpEndpoint";

    public static void AddErpTelemetry(this IHostApplicationBuilder builder, string serviceName, ErpBuildInfo build)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(build);
        if (builder.Configuration[EndpointKey] is not { Length: > 0 } endpoint)
        {
            return;
        }

        var root = endpoint.TrimEnd('/');
        void Exporter(OtlpExporterOptions options, string signal)
        {
            options.Protocol = OtlpExportProtocol.HttpProtobuf;
            options.Endpoint = new Uri($"{root}/v1/{signal}");
        }

        var instance = builder.Configuration["Erp:Instance"] ?? "?";
        void Resource(ResourceBuilder resource) => resource
            .AddService(serviceName, serviceVersion: build.Version, serviceInstanceId: instance)
            .AddAttributes([new("deployment.environment", builder.Environment.EnvironmentName)]);

        builder.Logging.AddOpenTelemetry(options =>
        {
            options.IncludeFormattedMessage = true;
            options.IncludeScopes = true;
            options.SetResourceBuilder(ResourceBuilder.CreateDefault().With(Resource));
            options.AddOtlpExporter(o => Exporter(o, "logs"));
        });
        builder.Services.AddOpenTelemetry()
            .ConfigureResource(Resource)
            .WithTracing(tracing => tracing
                .AddAspNetCoreInstrumentation(o => o.Filter = context => !context.Request.Path.StartsWithSegments("/health"))
                .AddHttpClientInstrumentation()
                .AddSource("Erp.*")
                .AddOtlpExporter(o => Exporter(o, "traces")));
    }

    private static ResourceBuilder With(this ResourceBuilder builder, Action<ResourceBuilder> configure)
    {
        configure(builder);
        return builder;
    }
}
