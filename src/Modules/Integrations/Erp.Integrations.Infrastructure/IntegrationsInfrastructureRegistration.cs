using Erp.Core.Contracts;
using Erp.Integrations.Application.Companies;
using Erp.Integrations.Application.Connections;
using Erp.Integrations.Application.EInvoices;
using Erp.Integrations.Application.ETransport;
using Erp.Integrations.Application.Inbox;
using Erp.Integrations.Application.Settings;
using Erp.Integrations.Contracts;
using Erp.Integrations.Infrastructure.Anaf;
using Erp.Integrations.Infrastructure.Connections;
using Erp.Integrations.Infrastructure.EInvoices;
using Erp.Integrations.Infrastructure.ETransport;
using Erp.Integrations.Infrastructure.Inbox;
using Erp.Integrations.Infrastructure.Validators;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.Integrations.Infrastructure;

public static class IntegrationsInfrastructureRegistration
{
    /// <summary>
    /// Accesul la date al Integrarilor, clientii HTTP ANAF (OAuth si API, cu limita comuna instalarii) si codurile de eroare SQL ale modulului (55000–55999).
    /// Adresele ANAF vin din <paramref name="options"/> (sectiunea Integrations:Anaf, validata la pornire); conexiunea, tranzactia si Data Protection sunt ale Nucleului.
    /// </summary>
    public static IServiceCollection AddIntegrationsInfrastructure(this IServiceCollection services, AnafOptions? options = null)
    {
        services.AddSingleton<ISqlErrorMap, IntegrationsSqlErrors>();
        services.AddSingleton(options ?? AnafOptions.Default);
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(new AnafHttpHandler(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }));
        services.AddSingleton<AnafHttp>();
        services.AddSingleton<AnafRateLimiter>();
        services.AddSingleton<AnafSecretProtector>();

        services.AddScoped<IAnafConnectionStore, AnafConnectionStore>();
        services.AddScoped<IAnafCompanyStore, AnafCompanyStore>();
        services.AddScoped<IIntegrationSettingsStore, IntegrationSettingsStore>();
        services.AddScoped<IAnafCallLog, AnafCallLog>();
        services.AddScoped<IAnafOAuthClient, AnafOAuthClient>();
        services.AddScoped<IAnafTokenRefresher, AnafTokenRefresher>();
        services.AddScoped<AnafApiClient>();

        // e-Factura emisa (I2): coada, mesajele SPV, clientul REST si portul Vanzarilor. AddScoped (nu TryAdd) inlocuieste portul fara transmitere
        // inregistrat de Vanzari, indiferent de ordinea inregistrarii.
        services.AddScoped<IAnafRequestStore, AnafRequestStore>();
        services.AddScoped<IAnafMessageStore, AnafMessageStore>();
        services.AddScoped<IAnafCompanyServiceReader, AnafCompanyServiceReader>();
        services.AddScoped<AnafEInvoiceClient>();
        services.AddScoped<Erp.Sales.Contracts.IEInvoiceGateway, AnafEInvoiceGateway>();

        // e-Factura primita (I3): inboxul SPV, sincronizarea si ecranul mesajelor.
        services.AddScoped<IAnafInboxStore, AnafInboxStore>();
        services.AddScoped<IAnafInboxSync, AnafInboxSync>();

        // RO e-TVA (I5): facturile din SPV ale perioadei pentru comparatia P300 a Finantelor (inlocuieste lista goala a instalarilor fara modul).
        services.AddScoped<IEInvoiceSpvQueries, EInvoiceSpvQueries>();

        // Validatoare (I4): serviciile publice ANAF pentru XML-ul e-Factura si DUKIntegrator pentru declaratii. AddScoped inlocuieste implementarile
        // „indisponibil” inregistrate de Vanzari si Finante pentru instalarile fara modul.
        services.AddScoped<IEInvoiceXmlTools, AnafXmlTools>();
        services.AddScoped<IDeclarationValidator, DukIntegratorValidator>();

        // e-Transport (I6): portul Vanzarilor (si al Stocurilor, Achizitiilor), clientul REST si joburile. AddScoped inlocuieste poarta fara transmitere.
        services.AddScoped<IETransportRequestStore, ETransportRequestStore>();
        services.AddScoped<AnafETransportClient>();
        services.AddScoped<Erp.Sales.Contracts.IETransportGateway, AnafETransportGateway>();
        services.AddTransient<AnafETransportJobs>();

        services.AddTransient<AnafTokenRefreshJob>();
        services.AddTransient<AnafEInvoiceJobs>();
        services.AddTransient<AnafInboxJob>();
        return services;
    }
}

/// <summary>Erorile THROW din procedurile intg (02.14; plaja 55000–55999: I1 55000–55099, I2 55100–55199, I3 55200–55299, I4 55300–55399 doar din cod).</summary>
public sealed class IntegrationsSqlErrors : ISqlErrorMap
{
    public IReadOnlyDictionary<int, (ErpErrorKind Kind, string Code)> Errors { get; } = new Dictionary<int, (ErpErrorKind, string)>
    {
        [55001] = (ErpErrorKind.NotFound, "INTG_CONNECTION_NOT_FOUND"),
        [55004] = (ErpErrorKind.Conflict, "INTG_CONNECTION_EXPIRED"),
        [55005] = (ErpErrorKind.Conflict, "INTG_CONNECTION_NAME_DUPLICATE"),
        [55006] = (ErpErrorKind.Conflict, "INTG_CONCURRENCY"),
        [55007] = (ErpErrorKind.NotFound, "INTG_COMPANY_NOT_FOUND"),
        [55008] = (ErpErrorKind.Validation, "INTG_INVALID"),
        [55101] = (ErpErrorKind.Conflict, "INTG_REQUEST_PENDING"),
        [55102] = (ErpErrorKind.NotFound, "INTG_REQUEST_NOT_FOUND"),
        [55103] = (ErpErrorKind.Conflict, "INTG_REQUEST_STATE"),
        [55108] = (ErpErrorKind.Validation, "INTG_REQUEST_INVALID"),
        [55201] = (ErpErrorKind.NotFound, "INTG_MESSAGE_NOT_FOUND"),
        [55208] = (ErpErrorKind.Validation, "INTG_MESSAGE_INVALID"),
    };
}
