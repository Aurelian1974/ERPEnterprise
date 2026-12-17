using Erp.Core.Application.Abstractions;
using Erp.Core.Contracts;
using Erp.Core.Infrastructure.Data;
using Erp.Core.Infrastructure.Licensing;
using Erp.Core.Infrastructure.Users;
using Erp.Licensing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.Core.Infrastructure;

public static class CoreInfrastructureRegistration
{
    /// <summary>Accesul la date, outbox, audit, idempotenta, licenta si incarcarea utilizatorului (02.01, 4.1 si 6).</summary>
    public static IServiceCollection AddCoreInfrastructure(this IServiceCollection services, string connectionString, LicenseOptions license)
    {
        services.AddScoped(_ => new DbSession(connectionString));
        services.AddScoped<IDbSession>(sp => sp.GetRequiredService<DbSession>());
        services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<DbSession>());
        services.AddScoped<IDbTransactionRunner, DbTransactionRunner>();
        services.AddScoped<IIdempotencyStore, IdempotencyStore>();
        services.AddScoped<IOutbox, OutboxWriter>();
        services.AddScoped<IAuditWriter, AuditWriter>();
        services.AddScoped<IAttachmentStore, Data.AttachmentStore>();
        services.AddScoped<IEmailOutbox, Data.EmailOutbox>();
        services.AddScoped<IConfidentialEmailOutbox, Data.ConfidentialEmailOutbox>();
        services.AddScoped<Application.Notifications.INotificationStore, Notifications.NotificationStore>();
        services.AddScoped<INotificationService, Notifications.NotificationService>();
        services.AddScoped<Application.Reports.IReportViewStore, Reports.ReportViewStore>();
        services.AddScoped<Application.Organization.IApproverSubstituteStore, Organization.ApproverSubstituteStore>();
        services.AddScoped<Application.Reports.IReportScheduleStore, Reports.ReportScheduleStore>();
        services.AddTransient<Reports.ReportScheduleRunner>();
        services.AddScoped<Notifications.CoreNotificationRunner>();
        services.AddTransient<Retention.RetentionRunner>();
        services.TryAddSingleton<Application.Settings.IEmailTransport, Data.MailKitTransport>();
        services.TryAddSingleton<Application.Settings.ISecretProtector, Data.SecretProtector>();
        services.TryAddSingleton<IViesClient, Anaf.ViesRestClient>();
        services.TryAddSingleton<IPayloadSigner, Data.PayloadSigner>();
        services.AddScoped<IUserContextLoader, UserContextLoader>();
        services.AddScoped<Application.Organization.IOrganizationStore, Organization.OrganizationStore>();
        services.AddScoped<INumberSeriesService, Organization.NumberSeriesService>();
        // Tranzactii si legaturi intre documente (3.6); modulele inregistreaza ITransactionBehavior ca singleton si ILinkableDocumentSource.
        services.TryAddSingleton<Documents.TransactionBehaviorCatalog>();
        services.TryAddSingleton<ITransactionBehaviorCatalog>(sp => sp.GetRequiredService<Documents.TransactionBehaviorCatalog>());
        services.AddScoped<Application.Documents.ITransactionTypeAdminStore, Documents.TransactionTypeAdminStore>();
        services.AddScoped<ITransactionTypeService, Documents.TransactionTypeService>();
        services.AddScoped<IDocumentLinkService, Documents.DocumentLinkService>();
        services.AddScoped<IDocumentStatusLog, Documents.DocumentStatusLog>();
        services.AddScoped<Application.Partners.IPartnerStore, Partners.PartnerStore>();
        services.AddSingleton<Application.Partners.IPartnerSpreadsheet, Partners.PartnerSpreadsheet>();
        services.AddScoped<Application.Settings.ISettingsStore, SettingsStore>();
        services.AddScoped<Application.Properties.IPropertyDefinitionStore, PropertyDefinitionStore>();
        services.AddScoped<Application.Properties.IEntityPropertyStore, EntityPropertyStore>();
        services.AddScoped<IEntityPropertyService, Application.Properties.EntityPropertyService>();
        services.AddScoped<Application.Partners.IImportJobStore, ImportJobStore>();
        services.AddScoped<IImportJobs, ImportJobs>();
        services.AddSingleton<ISpreadsheetFiles, SpreadsheetFiles>();
        services.AddScoped<IReportExporter, Reports.ReportExporter>();
        services.AddScoped<Application.Items.IItemStore, Items.ItemStore>();
        services.AddScoped<Application.Items.IItemFamilyStore, Items.ItemFamilyStore>();
        services.AddScoped<Application.Partners.IPaymentMethodStore, Partners.PaymentMethodStore>();
        services.AddScoped<Items.TradeNomenclatureStore>();
        services.AddScoped<Application.Items.ITradeNomenclatureStore>(sp => sp.GetRequiredService<Items.TradeNomenclatureStore>());
        services.AddScoped<ITradeNomenclatureQuery>(sp => sp.GetRequiredService<Items.TradeNomenclatureStore>());
        services.AddScoped<Items.EInvoiceNomenclatureStore>();
        services.AddScoped<Application.Items.IEInvoiceNomenclatureStore>(sp => sp.GetRequiredService<Items.EInvoiceNomenclatureStore>());
        services.AddScoped<IWorkingCalendar>(sp => sp.GetRequiredService<Items.EInvoiceNomenclatureStore>());
        services.AddSingleton<Application.Items.IInsNomenclatureReader, Items.InsNomenclatureReader>();
        services.AddScoped<Application.Users.IUserStore, UserStore>();
        services.AddScoped<Application.Users.IRoleStore, RoleStore>();
        services.AddScoped<Application.Organization.IOwnerAccess, Organization.OwnerAccess>();
        // Valute si cursuri (02.01, 4.3): adresele BNR implicite, inlocuibile din configurare (Bnr:DailyUrl, Bnr:TenDaysUrl).
        services.TryAddSingleton(Erp.Bnr.BnrOptions.Default);
        services.AddSingleton(_ => new Erp.Bnr.BnrRatesClient(new HttpClient { Timeout = TimeSpan.FromSeconds(30) }));
        services.AddScoped<Application.ExchangeRates.IExchangeRateStore, ExchangeRates.ExchangeRateStore>();
        services.AddScoped<Application.ExchangeRates.IBnrRatesSource, ExchangeRates.BnrRatesSource>();
        services.AddScoped<IExchangeRateProvider, ExchangeRates.ExchangeRateProvider>();
        services.AddScoped<IExchangeRateWriter, ExchangeRates.ExchangeRateWriter>();
        services.AddScoped<Application.Dimensions.IDimensionStore, Dimensions.DimensionStore>();
        services.AddScoped<IDimensionLookup, Dimensions.DimensionLookup>();
        services.AddScoped<Application.Precision.IPrecisionStore, Precision.PrecisionStore>();
        services.AddScoped<Application.Audit.IAuditLogStore, Audit.AuditLogStore>();
        services.AddScoped<Application.Integration.IOutboxMonitorStore, Data.OutboxMonitorStore>();
        services.AddScoped<Application.Organization.ICityStore, Organization.CityStore>();
        services.AddScoped<Application.Organization.IAddressCityStore, Organization.AddressCityStore>();
        services.AddScoped<Application.Partners.IMasterDataBlockStore, Partners.MasterDataBlockStore>();
        services.AddScoped<IMasterDataBlockCheck, Application.Partners.MasterDataBlockCheck>();
        services.AddScoped<Application.Items.IItemCatalogStore, Items.ItemCatalogStore>();
        services.AddScoped<IItemCatalog, Application.Items.ItemCatalog>();
        services.AddScoped<Application.NumberSeries.INumberSeriesRuleStore, Organization.NumberSeriesRuleStore>();
        services.AddScoped<Application.Dimensions.IDimensionRuleStore, Dimensions.DimensionRuleStore>();
        services.AddScoped<IDimensionRules, Application.Dimensions.DimensionRules>();
        services.AddScoped<Application.Organization.ICompanyVersionStore, Organization.CompanyVersionStore>();
        services.AddScoped<ICompanyDirectory, Application.Organization.CompanyDirectory>();
        services.AddScoped<IOrganizationChoices, Employees.OrganizationChoices>();
        services.AddScoped<Application.Partners.IDuplicateStore, Partners.DuplicateStore>();
        services.AddScoped<Items.ItemVariantStore>();
        services.AddScoped<Application.Items.IItemVariantStore>(sp => sp.GetRequiredService<Items.ItemVariantStore>());
        services.AddScoped<IItemVariantService>(sp => sp.GetRequiredService<Items.ItemVariantStore>());
        services.AddScoped<Application.Items.IValueListStore, Items.ValueListStore>();
        // Vanzarile inlocuiesc expunerea implicita cu a lor (SalesPartnerExposure); fara ele, expunerea e 0.
        services.TryAddScoped<IPartnerExposureProvider, Application.Partners.NoPartnerExposure>();
        // Portul de stoc (02.05, S2 6): implementarea goala pana cand Stocurile o inlocuiesc.
        services.TryAddScoped<IStockLedger, NoStockLedger>();
        services.TryAddScoped<IInventoryCountQuery, NoInventoryCountQuery>();
        services.TryAddScoped<IStockReportQuery, NoStockReportQuery>();
        services.TryAddScoped<IStockValuationQuery, NoStockValuationQuery>();
        services.AddScoped<IPrecisionService, Precision.PrecisionService>();
        services.AddScoped<Application.Employees.IEmployeeStore, Employees.EmployeeStore>();
        services.AddSingleton(sp => new Anaf.AnafHttp(sp.GetRequiredService<TimeProvider>()));
        services.AddScoped<Application.Anaf.IAnafVatRegistry, Anaf.AnafVatRegistry>();
        services.AddSingleton<ITransientFailureDetector, SqlServerTransientFailures>();
        services.AddSingleton<ISqlErrorMap, CoreSqlErrors>();
        services.AddSingleton<ISqlErrorTranslator, SqlErrorTranslator>();
        services.AddSingleton<IPeriodLock, NoClosedPeriods>();
        services.AddSingleton(license);
        services.AddSingleton<ILicenseReader>(sp => new LicenseReader(LicenseKeys.Embedded, sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton<LicenseInfo>();
        services.AddSingleton<ILicenseInfo>(sp => sp.GetRequiredService<LicenseInfo>());
        services.AddSingleton<Application.Licensing.ILicenseSnapshot>(sp => sp.GetRequiredService<LicenseInfo>());
        services.AddSingleton(sp => new LicenseRefresher(connectionString, sp.GetRequiredService<LicenseInfo>(),
            sp.GetRequiredService<ILicenseReader>(), sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<LicenseRefresher>>()));
        services.AddSingleton<Application.Licensing.ILicenseRefresh>(sp => sp.GetRequiredService<LicenseRefresher>());
        if (license.LoadFromDatabase)
        {
            services.AddHostedService(sp => sp.GetRequiredService<LicenseRefresher>());
        }

        services.AddScoped<Application.Licensing.ILicenseStore, LicenseStore>();
        return services;
    }
}
