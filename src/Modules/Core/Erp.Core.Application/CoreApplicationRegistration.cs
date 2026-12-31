using Erp.Core.Application.Pipeline;
using Erp.Core.Contracts;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.Core.Application;

public static class CoreApplicationRegistration
{
    /// <summary>
    /// MediatR cu pipeline-ul comun in ordinea din 02.01, 4.1: corelare, licenta, autorizare, validare, perioada, tranzactie,
    /// audit (in interiorul tranzactiei, dupa handler). Modulele isi adauga doar assembly-ul handler-elor si validatorilor.
    /// </summary>
    public static IServiceCollection AddErpMediator(this IServiceCollection services, params System.Reflection.Assembly[] moduleAssemblies)
    {
        var assemblies = moduleAssemblies.Prepend(typeof(CoreApplicationRegistration).Assembly).Distinct().ToArray();
        // Scanarea assembly-urilor (handler-e, validatori) dureaza zeci de milisecunde si da mereu aceleasi inregistrari: se face o data pe
        // proces pentru un set de assembly-uri, apoi inregistrarile se copiaza. Host-ul si Worker-ul apeleaza o singura data; testele de
        // integrare construiesc un container la fiecare comanda trimisa (mii pe rulare). Daca MediatR e deja inregistrat in colectie,
        // se pastreaza calea directa, cu regulile ei pentru inregistrari repetate.
        if (services.Any(d => d.ServiceType == typeof(MediatR.IMediator)))
        {
            return Scan(services, assemblies);
        }

        var key = string.Join('|', assemblies.Select(a => a.FullName));
        var scanned = Scanned.GetOrAdd(key, _ => [.. Scan(new ServiceCollection(), assemblies).Where(d => d.ServiceType != typeof(TimeProvider))]);
        foreach (var descriptor in scanned)
        {
            services.Add(descriptor);
        }

        // Singura inregistrare conditionata de ce exista deja in colectia apelantului: un TimeProvider pus inainte ramane cel folosit.
        services.TryAddSingleton(TimeProvider.System);
        return services;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, ServiceDescriptor[]> Scanned = new(StringComparer.Ordinal);

    private static IServiceCollection Scan(IServiceCollection services, System.Reflection.Assembly[] assemblies)
    {
        services.AddMediatR(config =>
        {
            config.RegisterServicesFromAssemblies(assemblies);
            config.AddOpenBehavior(typeof(CorrelationBehavior<,>));
            config.AddOpenBehavior(typeof(LicenseBehavior<,>));
            config.AddOpenBehavior(typeof(AuthorizationBehavior<,>));
            config.AddOpenBehavior(typeof(ValidationBehavior<,>));
            config.AddOpenBehavior(typeof(PeriodLockBehavior<,>));
            config.AddOpenBehavior(typeof(TransactionBehavior<,>));
            // Validarea comuna a comenzilor de generare (3.6.5): in tranzactia comenzii, doar pentru IGenerateFromSources.
            config.AddOpenBehavior(typeof(Documents.GenerateFromSourcesBehavior<,>));
            config.AddOpenBehavior(typeof(AuditBehavior<,>));
        });
        ValidationTexts.Use();
        services.AddValidatorsFromAssemblies(assemblies, ServiceLifetime.Scoped, includeInternalTypes: true);
        services.AddScoped<AuditScope>();
        services.AddScoped<Documents.GenerationValidator>();
        services.AddScoped<Partners.PartnerSheetListsProvider>();
        services.AddScoped<Partners.DuplicateActions>();
        services.AddScoped<IAuditScope>(sp => sp.GetRequiredService<AuditScope>());
        services.TryAddSingleton(TimeProvider.System);
        return services;
    }
}

/// <summary>Permisiunile Nucleului (02.01, 8); aceleasi coduri ca in seed-ul core.Permission.</summary>
public static class CorePermissions
{
    public const string CompanyView = "Core.Company.View";
    public const string CompanyManage = "Core.Company.Manage";
    public const string PartnerView = "Core.Partner.View";
    public const string PartnerManage = "Core.Partner.Manage";
    public const string PartnerViewPersonalData = "Core.Partner.ViewPersonalData";
    public const string PartnerExport = "Core.Partner.Export";
    public const string PartnerAnonymize = "Core.Partner.Anonymize";
    public const string ItemView = "Core.Item.View";
    public const string ItemManage = "Core.Item.Manage";
    public const string ItemFamilyManage = "Core.ItemFamily.Manage";
    public const string NomenclatureManage = "Core.Nomenclature.Manage";
    public const string DimensionManage = "Core.Dimension.Manage";
    public const string ExchangeRateManageManual = "Core.ExchangeRate.ManageManual";

    /// <summary>Notificarile proprii: implicita oricarui utilizator cu un rol pe firma (core.usp_User_GetPermissions), nu se acorda prin roluri.</summary>
    public const string NotificationManageOwn = "Core.Notification.ManageOwn";
    /// <summary>Vizualizarile proprii de raport: implicita ca <see cref="NotificationManageOwn"/>.</summary>
    public const string ReportViewManageOwn = "Core.ReportView.ManageOwn";
    /// <summary>Programarea trimiterii rapoartelor pe email; rularea foloseste drepturile destinatarului, nu ale celui care programeaza.</summary>
    public const string ReportScheduleManage = "Core.ReportSchedule.Manage";
    /// <summary>Propriii inlocuitori ca aprobator: implicita ca <see cref="NotificationManageOwn"/>; pentru ai altora cere <see cref="ApproverSubstituteManage"/>.</summary>
    public const string ApproverSubstituteManageOwn = "Core.ApproverSubstitute.ManageOwn";
    public const string ApproverSubstituteManage = "Core.ApproverSubstitute.Manage";
    public const string NumberSeriesManage = "Core.NumberSeries.Manage";
    public const string TransactionTypeManage = "Core.TransactionType.Manage";
    public const string CnNomenclatureManage = "Core.CnNomenclature.Manage";
    public const string PrecisionManage = "Core.Precision.Manage";
    public const string ImportRun = "Core.Import.Run";
    public const string EmployeeView = "Core.Employee.View";
    public const string EmployeeManage = "Core.Employee.Manage";
    public const string UserManage = "Core.User.Manage";
    public const string RoleManage = "Core.Role.Manage";
    public const string AuditView = "Core.Audit.View";
    public const string LicenseManage = "Core.License.Manage";
    public const string SettingsManage = "Core.Settings.Manage";
    public const string PropertyManage = "Core.Property.Manage";
    public const string IntegrationMonitor = "Core.Integration.Monitor";
}
