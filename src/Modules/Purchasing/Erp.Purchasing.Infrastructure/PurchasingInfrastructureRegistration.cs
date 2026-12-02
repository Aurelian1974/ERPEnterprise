using Erp.Core.Contracts;
using Erp.Purchasing.Application.Behaviors;
using Erp.Purchasing.Application.Buyers;
using Erp.Purchasing.Application.Catalog;
using Erp.Purchasing.Application.Prices;
using Erp.Purchasing.Application.Suppliers;
using Erp.Purchasing.Application.Settings;
using Erp.Purchasing.Contracts;
using Erp.Purchasing.Infrastructure.Catalog;
using Erp.Purchasing.Infrastructure.Prices;
using Erp.Purchasing.Infrastructure.Settings;
using Erp.Purchasing.Infrastructure.Suppliers;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Purchasing.Infrastructure;

public static class PurchasingInfrastructureRegistration
{
    /// <summary>
    /// Accesul la date al Achizitiilor, comportamentele tranzactiilor (A1 3.2) si codurile de eroare SQL ale modulului (53000–53999).
    /// Conexiunea si tranzactia sunt ale Nucleului.
    /// </summary>
    public static IServiceCollection AddPurchasingInfrastructure(this IServiceCollection services)
    {
        services.AddSingleton<ISqlErrorMap, PurchasingSqlErrors>();
        // Comportamentele se declara in cod si se inregistreaza ca singleton; Nucleul le aduna in catalog (3.6, regula 2).
        foreach (var behavior in PurchaseBehaviors.All)
        {
            services.AddSingleton<ITransactionBehavior>(behavior);
        }

        services.AddScoped<IPurchaseSettingsStore, PurchaseSettingsStore>();
        services.AddScoped<IPurchaseSettingsProvider, PurchaseSettingsProvider>();
        services.AddScoped<IBuyerAssignmentStore, BuyerAssignmentStore>();
        services.AddScoped<ISupplierTermsStore, SupplierTermsStore>();
        services.AddScoped<ISupplierCatalogStore, SupplierCatalogStore>();
        services.AddScoped<ISupplierCatalog, SupplierCatalogService>();
        services.AddScoped<ISupplierPriceStore, SupplierPriceStore>();
        services.AddScoped<ISupplierPriceProvider, SupplierPriceProvider>();
        return services;
    }
}

/// <summary>
/// Codurile THROW ale Achizitiilor (02.04, A1 7): plaja 53000–53999, impartita pe parti (A1 53000–53099, A2 53100–53199, A3 53200–53299,
/// A4 53300–53449, A5 53450–53649, A6 53650–53799, A7 53800–53899). 53011–53015 sunt adaugate la implementarea A1.1, 53016–53017 la A1.2 (A1.3 nu adauga coduri noi).
/// </summary>
public sealed class PurchasingSqlErrors : ISqlErrorMap
{
    public IReadOnlyDictionary<int, (ErpErrorKind Kind, string Code)> Errors { get; } = new Dictionary<int, (ErpErrorKind, string)>
    {
        [53001] = (ErpErrorKind.Conflict, "PURCH_SUPPLIER_ITEM_DUPLICATE"),
        [53002] = (ErpErrorKind.Conflict, "PURCH_PARTNER_NOT_SUPPLIER"),
        [53003] = (ErpErrorKind.Conflict, "PURCH_PREFERRED_SUPPLIER_DUPLICATE"),
        [53004] = (ErpErrorKind.Conflict, "PURCH_PRICE_LIST_OVERLAP"),
        [53005] = (ErpErrorKind.Validation, "PURCH_UOM_NOT_IN_ITEM_SET"),
        [53006] = (ErpErrorKind.Validation, "PURCH_PRICE_BREAK_INVALID"),
        [53007] = (ErpErrorKind.Validation, "PURCH_MATCH_RULE_INVALID"),
        [53008] = (ErpErrorKind.Validation, "PURCH_SETTINGS_INVALID"),
        [53009] = (ErpErrorKind.Conflict, "PURCH_NO_ACTIVE_TRANSACTION"),
        [53010] = (ErpErrorKind.Conflict, "PURCH_SUPPLIER_BLOCKED"),
        [53011] = (ErpErrorKind.Validation, "PURCH_BUYER_ASSIGNMENT_INVALID"),
        [53012] = (ErpErrorKind.Conflict, "PURCH_BUYER_PRIMARY_DUPLICATE"),
        [53013] = (ErpErrorKind.NotFound, "PURCH_BUYER_ASSIGNMENT_NOT_FOUND"),
        [53014] = (ErpErrorKind.Conflict, "PURCH_CONCURRENCY_CONFLICT"),
        [53015] = (ErpErrorKind.Validation, "PURCH_INVALID_REFERENCE"),
        [53016] = (ErpErrorKind.Validation, "PURCH_INVALID_DATA"),
        [53017] = (ErpErrorKind.NotFound, "PURCH_NOT_FOUND"),
    };
}
