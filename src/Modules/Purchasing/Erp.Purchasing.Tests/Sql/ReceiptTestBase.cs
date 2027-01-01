using Dapper;
using Erp.Core.Application;
using Erp.Core.Application.Documents;
using Erp.Core.Contracts;
using Erp.Core.Infrastructure;
using Erp.Core.Infrastructure.Licensing;
using Erp.Inventory.Application;
using Erp.Inventory.Application.Items;
using Erp.Inventory.Application.Warehouses;
using Erp.Inventory.Contracts;
using Erp.Inventory.Infrastructure;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Application.Settings;
using Erp.Purchasing.Contracts;
using Erp.Purchasing.Infrastructure;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Baza comuna a testelor recepției (02.04, A4.1): Achizițiile compuse cu Stocurile și Finanțele reale (mutarea de stoc, contarea 408, concordanța), gestiuni reale,
/// articole stocabile cu urmărire pe lot, furnizori, comenzi trimise și tranzacțiile livrate sau copiate.
/// </summary>
public abstract class ReceiptTestBase(PurchasingDatabase database) : PurchasingTestBase(database), IAsyncLifetime
{
    protected static readonly DateOnly Today = OrderDays.Today(TimeProvider.System);

    /// <summary>VIES simulat (A6.2): răspunsul dat de test, fără apel în rețea.</summary>
    protected FakeVies Vies { get; } = new();

    /// <summary>Gestiunile (valorile de dimensiune) ascunse utilizatorului din test.</summary>
    protected HashSet<int> DeniedDimensionValues { get; } = [];

    /// <summary>Ceasul dat aplicației; un test îl poate fixa (de exemplu la o oră la care ziua României nu e ziua UTC, NET-29).</summary>
    protected virtual TimeProvider Clock => TimeProvider.System;

    public async ValueTask InitializeAsync()
    {
        Permissions.UnionWith([
            InventoryPermissions.WarehouseView, InventoryPermissions.WarehouseManage, InventoryPermissions.ItemSettingsManage, InventoryPermissions.SettingsManage,
            InventoryPermissions.LotView, InventoryPermissions.LotEdit, InventoryPermissions.DocumentView, InventoryPermissions.MovementBackdate,
            "Core.TransactionType.Manage",
        ]);
        await InTransaction(services => services.GetRequiredService<IPurchaseSettingsStore>().EnsureAsync(Database.CompanyId, 1, Ct));
        // Seriile documentelor Stocurilor (CA-ul diferențelor de preț acceptate, A5 4.4), ca la inițializarea firmei.
        await Execute("""
            INSERT INTO core.NumberSeries (CompanyId, BranchId, DocumentTypeId, Prefix, [Year], NextNumber, Padding, IsFiscal, IsDefault, FirstNumber, CreatedBy)
            SELECT @CompanyId, NULL, t.Id, CONCAT(N'INV', t.Id), YEAR(CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'GTB Standard Time' AS date)), 1, 6, 0, 1, 1, 1
            FROM core.DocumentType AS t
            WHERE t.ModuleCode = N'Inventory'
              AND NOT EXISTS (SELECT 1 FROM core.NumberSeries AS s WHERE s.CompanyId = @CompanyId AND s.DocumentTypeId = t.Id AND s.[Year] = YEAR(CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'GTB Standard Time' AS date)));
            """, new { Database.CompanyId });
        // Seriile de mai sus sunt pe anul curent; testele valideaza si documente din 2026 ori din anul trecut (R187).
        await TestNumberSeries.CoverEarlierYearsAsync(Database.ConnectionString, Database.CompanyId);
        var roles = (await QueryList<(string Code, int Id)>("SELECT Code, Id FROM core.Role")).ToDictionary(r => r.Code, r => r.Id);
        await Send(new SavePurchaseApprovalRules(ApprovalDocumentTypes.PurchaseOrder, [new PurchaseApprovalRuleInput(1, 0, 1, null, ApproverKind.Role, roles["SEF_ACHIZITII"], 1, null)]));
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    protected override ServiceProvider Services(int? userId, int? companyId)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddErpMediator(PurchasingApplication.Assembly, InventoryApplication.Assembly);
        services.AddCoreInfrastructure(Database.ConnectionString, new LicenseOptions(Development: true));
        services.AddPurchasingInfrastructure();
        services.AddInventoryInfrastructure();
        services.AddSingleton(Protection);
        Erp.Finance.Infrastructure.FinanceInfrastructureRegistration.AddFinanceInfrastructure(services, Database.ConnectionString);
        services.AddSingleton(Clock);
        services.AddSingleton<ILicenseInfo>(new FakeLicense());
        services.AddSingleton<Erp.Core.Contracts.IViesClient>(Vies);
        var context = new FakeContext { UserId = userId ?? Database.AdminId, CompanyId = companyId ?? Database.CompanyId };
        context.Permissions.UnionWith(Permissions);
        context.DeniedDimensionValues.UnionWith(DeniedDimensionValues);
        services.AddSingleton<ICurrentContext>(context);
        Configure(services);
        return services.BuildServiceProvider();
    }

    /// <summary>Înregistrările proprii ale unui test, după cele comune.</summary>
    protected virtual void Configure(IServiceCollection services)
    {
    }

    /// <summary>Un serviciu al unui modul în tranzacția proprie (consumatori, ca Worker-ul).</summary>
    protected async Task<T> WithService<TService, T>(Func<TService, Task<T>> work, int? companyId = null)
        where TService : notnull
    {
        await using var provider = Services(null, companyId);
        await using var scope = provider.CreateAsyncScope();
        var unit = scope.ServiceProvider.GetRequiredService<Erp.Core.Application.Abstractions.IUnitOfWork>();
        await unit.BeginAsync(Ct);
        var result = await work(scope.ServiceProvider.GetRequiredService<TService>());
        await unit.CommitAsync(Ct);
        return result;
    }

    /// <summary>Unificarea articolelor, după variantele lor: cel unit devine inactiv, iar consumatorul Achizițiilor îi mută numai documentele deschise.</summary>
    protected async Task MergeItems(int keptVariant, int mergedVariant)
    {
        Task<int> ItemOf(int variant) => Query<int>("SELECT ItemId FROM core.ItemVariant WHERE Id = @variant", new { variant });
        var (kept, merged) = (await ItemOf(keptVariant), await ItemOf(mergedVariant));
        await Execute("UPDATE core.Item SET IsActive = 0, MergedIntoId = @kept WHERE Id = @merged", new { kept, merged });
        await InTransaction(services => ActivatorUtilities.CreateInstance<Infrastructure.Events.MergeItemPurchasing>(services)
            .HandleAsync(new ArticolUnificat(kept, merged) { MergedBy = 1 }, Ct));
    }

    protected async Task Execute(string sql, object? parameters = null)
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        await connection.ExecuteAsync(sql, parameters);
    }

    protected static string Unique(string prefix) => prefix + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

    /// <summary>O gestiune reală a Stocurilor (depozit), cu locația ei.</summary>
    protected async Task<int> NewWarehouse()
    {
        var location = await Query<int>("""
            INSERT INTO core.Location (CompanyId, Code, Name, LocationType, IsActive, CreatedBy) VALUES (@CompanyId, @Code, N'Depozit test', 2, 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Database.CompanyId, Code = Unique("D") });
        return (await Send(new SaveWarehouse(null, Unique("G-"), "Gestiune", location, WarehouseKind.Depot, ValuationBasis.Cost, null, null, null, null, 1, null,
            WarehousePurpose.Regular, null))).Id;
    }

    /// <summary>Un articol stocabil cu o variantă (UM de bază), cu urmărirea dată și, la cerere, carantina la recepție.</summary>
    protected async Task<(int VariantId, int UomId)> NewStockItem(TrackingMode tracking = TrackingMode.None, bool quarantine = false)
    {
        var code = Unique("RC");
        var item = await Query<(int ItemId, int Base)>("""
            DECLARE @Base int, @Set int;
            SELECT TOP (1) @Set = l.UomSetId, @Base = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
            INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
            VALUES (@Code, N'Articol ' + @Code, 1, @Set, @Base, (SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] > 0 ORDER BY Id), 1, 1);
            DECLARE @ItemId int = SCOPE_IDENTITY();
            INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@ItemId, @Base, 1);
            SELECT @ItemId AS ItemId, @Base AS [Base];
            """, new { Code = code });
        var variant = await Query<int>("""
            INSERT INTO core.ItemVariant (ItemId, Code, Name, CreatedBy) VALUES (@ItemId, @Code, @Code, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { item.ItemId, Code = code });
        await Send(new SaveItemStockSettings(item.ItemId, null, ValuationMethod.Fifo, tracking, null, null, null, false, null));
        if (quarantine)
        {
            await Execute("UPDATE inv.ItemStockSettings SET ReceiptQuarantine = 1 WHERE ItemId = @I", new { I = item.ItemId });
        }

        return (variant, item.Base);
    }

    /// <summary>Cutia de 12 bucăți a articolului: altă unitate de măsură decât cea de bază.</summary>
    protected Task<int> BoxOf12(int variant, int uom) => UnitOf(variant, uom, 12m);

    /// <summary>Încă o unitate de măsură a articolului, cu factorul dat față de cea de bază.</summary>
    protected Task<int> UnitOf(int variant, int uom, decimal factor) => Query<int>("""
        DECLARE @Item int = (SELECT ItemId FROM core.ItemVariant WHERE Id = @variant);
        DECLARE @Unit int = (SELECT TOP (1) u.Id FROM core.UnitOfMeasure AS u WHERE u.Id <> @uom ORDER BY u.Id);
        INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@Item, @Unit, @factor);
        SELECT @Unit;
        """, new { variant, uom, factor });

    /// <summary>
    /// Zecimalele cantităților firmei și, la cerere, modul de rotunjire pe durata testului; la sfârșit revin cele ale politicii STANDARD, pentru testele următoare ale
    /// clasei.
    /// </summary>
    protected async Task WithQuantityDecimals(int decimals, Func<Task> test, MidpointRounding? rounding = null)
    {
        const string Set = """
            UPDATE p SET QuantityPrecision = @decimals, RoundingMode = @mode
            FROM core.PrecisionPolicy AS p JOIN core.Company AS c ON c.DefaultPrecisionPolicyId = p.Id WHERE c.Id = @company;
            """;
        var standard = await Query<(byte Decimals, byte Mode)>("""
            SELECT p.QuantityPrecision, p.RoundingMode FROM core.PrecisionPolicy AS p JOIN core.Company AS c ON c.DefaultPrecisionPolicyId = p.Id WHERE c.Id = @company;
            """, new { company = Database.CompanyId });
        await Execute(Set, new { decimals, mode = rounding is { } given ? (int)given : standard.Mode, company = Database.CompanyId });
        try
        {
            await test();
        }
        finally
        {
            await Execute(Set, new { decimals = (int)standard.Decimals, mode = (int)standard.Mode, company = Database.CompanyId });
        }
    }

    protected async Task<int> NewSupplier()
    {
        var code = Unique("F");
        var id = await Query<int>("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
            VALUES (@Code, @Code, 1, @Code, 0, 1, 1, N'Str. Test 1', N'Ploiești', N'PH', 'RO', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Code = code });
        await Query<int>("""
            INSERT INTO purch.SupplierTerms (CompanyId, PartnerId, CurrencyCode, LeadTimeDays, OrderEmail, ConfirmationRequired, AutoEmailSupplier, CreatedBy)
            VALUES (@CompanyId, @Id, 'RON', 0, N'comenzi@furnizor.test', 0, 1, 1);
            SELECT 1;
            """, new { Database.CompanyId, Id = id });
        return id;
    }

    protected static OrderLineInput OrderLine(int variant, int uom, decimal qty, decimal price) => new(variant, uom, qty, price, null, null, null, null, null, null);

    /// <summary>O comandă trimisă furnizorului: ciornă, aprobată de șeful de achiziții și trimisă (fără confirmare cerută ajunge „Confirmată”).</summary>
    protected async Task<PurchaseOrderDetail> SentOrder(int supplier, int? warehouse, params OrderLineInput[] lines)
    {
        var saved = await Send(new SavePurchaseOrder(null, supplier, Today, null, warehouse, null, null, null, null, null, null, null, null, null, null, null, null, lines, null),
            Database.BuyerId);
        await Send(new SubmitPurchaseOrder(saved.Id), Database.BuyerId);
        await Send(new DecidePurchaseApproval("PurchaseOrder", saved.Id, ApprovalDecision.Approved, null), Database.ChiefBuyerId);
        await Send(new SendPurchaseOrder(saved.Id), Database.BuyerId);
        return await Send(new GetPurchaseOrder(saved.Id));
    }

    protected Task<int> TransactionId(string code) =>
        Query<int>("SELECT TOP (1) Id FROM core.TransactionType WHERE Code = @Code AND (CompanyId IS NULL OR CompanyId = @CompanyId) ORDER BY CASE WHEN CompanyId IS NULL THEN 1 ELSE 0 END",
            new { Code = code, Database.CompanyId });

    /// <summary>NIR-CF-PAL: copia lui NIR-CF cu toleranța de 2% a clientului (A4 4.2, exemplul comenzii CF 2280).</summary>
    protected async Task<int> PalletTransaction()
    {
        var existing = await QueryList<int>("SELECT Id FROM core.TransactionType WHERE Code = N'NIR-CF-PAL' AND CompanyId = @CompanyId", new { Database.CompanyId });
        if (existing.Count > 0)
        {
            return existing[0];
        }

        var source = await TransactionId("NIR-CF");
        var saved = await Send(new SaveTransactionType(null, source, Database.CompanyId, "Purchasing.GoodsReceipt", "GoodsReceipt.FromOrder", "NIR-CF-PAL", "NIR din comandă, paleți",
            2m, false, false, [], null, null, true, 25, [], [], null));
        return saved.Id;
    }

    protected static GenerationPick OrderPick(long orderId, long lineId, decimal qtyBase) => new(PurchaseDocumentTypes.PurchaseOrder, orderId, lineId, qtyBase, null, null);

    protected static GenerationPick NotePick(long noteId, long lineId, decimal qtyBase) => new(PurchaseDocumentTypes.SupplierDeliveryNote, noteId, lineId, qtyBase, null, null);

    protected static GoodsReceiptLineInput CountedLine(GoodsReceiptLineDto line, decimal counted, string? overReason = null, IReadOnlyList<ReceiptTrackingInput>? tracking = null) =>
        new(line.Id, line.ItemVariantId, null, counted, null, null, null, null, null, null, false, overReason, null, tracking);

    /// <summary>Salvează un NIR existent cu cantitatea numărată dată pe prima linie și documentul furnizorului completat (avizul).</summary>
    protected Task<GoodsReceiptSaved> SaveCounted(GoodsReceiptDetail receipt, decimal counted, string? overReason = null, params GoodsReceiptLineInput[] more)
    {
        var h = receipt.Header;
        IReadOnlyList<GoodsReceiptLineInput> lines = [CountedLine(receipt.Lines[0], counted, overReason), .. more];
        return Send(new SaveGoodsReceipt(h.Id, null, h.PartnerId, h.DepotId, h.WarehouseId, h.ReceiptDate, null, SupplierDocKind.DeliveryNote, h.SupplierDocNo ?? "IC 5530",
            h.SupplierDocDate ?? Today, null, lines, h.RowVersion));
    }
}

/// <summary>VIES simulat: Valid null = serviciul nu răspunde; data cererii e azi.</summary>
public sealed class FakeVies : Erp.Core.Contracts.IViesClient
{
    public bool? Valid { get; set; } = true;

    public int Calls { get; private set; }

    public Task<Erp.Core.Contracts.ViesResult> CheckAsync(string countryCode, string vatNumber, CancellationToken ct)
    {
        Calls++;
        return Task.FromResult(new Erp.Core.Contracts.ViesResult(Valid, RomaniaTime.Today(TimeProvider.System), Valid == true ? "Test GmbH" : null, null,
            Valid is null ? null : "WAPI" + Calls, Valid is null ? "VIES nu răspunde (test)." : null));
    }
}
