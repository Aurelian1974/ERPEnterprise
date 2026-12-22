using Dapper;
using Erp.Core.Application;
using Erp.Core.Contracts;
using Erp.Core.Infrastructure;
using Erp.Core.Infrastructure.Licensing;
using Erp.Inventory.Contracts;
using Erp.Purchasing.Application;
using Erp.Purchasing.Infrastructure;
using MediatR;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

[assembly: AssemblyFixture(typeof(Erp.Purchasing.Tests.Sql.SqlServerFixture))]

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Containerul SQL comun (Erp.Testing.Sql), ca fixture de asamblare: clasele de teste nu mai impart o colectie, deci ruleaza in paralel
/// (fiecare are baza ei), cate permite --max-threads. Containerul porneste la prima baza ceruta, nu la testele unitare.
/// </summary>
public sealed class SqlServerFixture : SqlServerTestServer, IAsyncDisposable
{
    public ValueTask DisposeAsync() => StopAsync();
}

/// <summary>
/// Baza ERP_IT_PURCH_*, creata ca la client (bootstrap, migratiile, programabilitatea si seed-ul tuturor modulelor), cu doua firme, un administrator,
/// achizitoarea Laura Vasile (rolul Achizitor in prima firma), seful de achizitii Dan Toma si doi parteneri (un furnizor si un client).
/// </summary>
public sealed class PurchasingDatabase(SqlServerFixture sql) : IAsyncLifetime
{
    public string ConnectionString { get; private set; } = string.Empty;

    public int AdminId { get; private set; }

    public int BuyerId { get; private set; }

    public int ChiefBuyerId { get; private set; }

    public int CompanyId { get; private set; }

    public int OtherCompanyId { get; private set; }

    public int SupplierId { get; private set; }

    public int CustomerId { get; private set; }

    public int ItemGroupId { get; private set; }

    private string databaseName = string.Empty;

    public async ValueTask InitializeAsync()
    {
        // Licenta QuestPDF e stare de proces: fiecare clasa o are, in orice ordine ar rula.
        Erp.Pdf.PdfSetup.Configure(null);
        databaseName = "ERP_IT_PURCH_" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        ConnectionString = await sql.CreateErpDatabaseAsync(databaseName, CancellationToken.None);
        await using var connection = new SqlConnection(ConnectionString);
        CompanyId = await NewCompany(connection, "EXDIST", "Exemplu Distribuție SRL", "18547290");
        OtherCompanyId = await NewCompany(connection, "EXPROD", "Exemplu Producție SRL", "14399840");
        AdminId = await NewUser(connection, "administrator", "Administrator", isSystem: true);
        BuyerId = await NewUser(connection, "laura.vasile", "Laura Vasile");
        ChiefBuyerId = await NewUser(connection, "dan.toma", "Dan Toma");
        await Assign(connection, BuyerId, "ACHIZITOR", CompanyId);
        await Assign(connection, ChiefBuyerId, "SEF_ACHIZITII", CompanyId);
        SupplierId = await NewPartner(connection, "IC-APA", "Izvorul Carpaților SA", "18273645", isSupplier: true);
        CustomerId = await NewPartner(connection, "CL-ALFA", "Client Alfa SRL", "14399841", isSupplier: false);
        ItemGroupId = await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.ItemGroup (Code, Name, CreatedBy) VALUES (N'BAUT', N'Băuturi', 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """);
    }

    public ValueTask DisposeAsync() => databaseName.Length == 0 ? ValueTask.CompletedTask : new(sql.DropTestDatabaseAsync(databaseName));

    /// <summary>Un utilizator nou al firmei curente, cu rolurile date (coduri de rol), pentru aprobatori si alte persoane ale testelor.</summary>
    public async Task<int> CreateUser(string namePrefix, params string[] roleCodes)
    {
        await using var connection = new SqlConnection(ConnectionString);
        var id = await NewUser(connection, namePrefix + Guid.NewGuid().ToString("N")[..6], namePrefix);
        foreach (var role in roleCodes)
        {
            await Assign(connection, id, role, CompanyId);
        }

        return id;
    }

    private static Task<int> NewCompany(SqlConnection connection, string code, string name, string fiscalCode) =>
        connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.Company (Code, Name, FiscalCode, VatPayer, VatOnCollection, TradeRegisterNo, Address, City, CountyCode, CountryCode,
                DefaultPrecisionPolicyId, IncludeInConsolidation, IsActive, CreatedBy)
            SELECT @Code, @Name, @FiscalCode, 1, 0, N'J40/1234/2015', N'Str. Exemplu 1', N'București', N'B', 'RO', Id, 1, 1, 1
            FROM core.PrecisionPolicy WHERE Code = N'STANDARD';
            DECLARE @Id int = SCOPE_IDENTITY();
            -- Datele firmei pentru documente (core.CompanyVersion), ca la salvarea firmei din ecran: PDF-ul comenzii le cere.
            INSERT INTO core.CompanyVersion (CompanyId, ValidFrom, Name, VatPayer, VatOnCollection, TradeRegisterNo, Address, City, CountyCode, CountryCode,
                ModifiedAt, ModifiedBy)
            VALUES (@Id, '2020-01-01', @Name, 1, 0, N'J40/1234/2015', N'Str. Exemplu 1', N'București', N'B', 'RO', SYSUTCDATETIME(), 1);
            SELECT @Id;
            """, new { Code = code, Name = name, FiscalCode = fiscalCode });

    // Utilizatorii non-sistem sunt angajati (CK_User_Kind), ca la Stocuri.
    private Task<int> NewUser(SqlConnection connection, string userName, string displayName, bool isSystem = false) =>
        isSystem
            ? connection.ExecuteScalarAsync<int>("""
                INSERT INTO core.[User] (SubjectId, UserName, DisplayName, IsActive, IsSystem, IsEmployee, CreatedBy)
                VALUES (NEWID(), @UserName, @DisplayName, 1, 1, 0, 1);
                SELECT CAST(SCOPE_IDENTITY() AS int);
                """, new { UserName = userName, DisplayName = displayName })
            : connection.ExecuteScalarAsync<int>("""
                INSERT INTO core.Employee (CompanyId, EmployeeNo, FirstName, LastName, IsActive, CreatedBy)
                VALUES (@CompanyId, @UserName, @DisplayName, N'Test', 1, 1);
                DECLARE @EmployeeId int = SCOPE_IDENTITY();
                INSERT INTO core.[User] (SubjectId, UserName, DisplayName, IsActive, IsSystem, IsEmployee, EmployeeId, CreatedBy)
                VALUES (NEWID(), @UserName, @DisplayName, 1, 0, 1, @EmployeeId, 1);
                SELECT CAST(SCOPE_IDENTITY() AS int);
                """, new { CompanyId, UserName = userName, DisplayName = displayName });

    private static Task Assign(SqlConnection connection, int userId, string roleCode, int companyId) =>
        connection.ExecuteAsync("""
            INSERT INTO core.UserRoleAssignment (UserId, RoleId, CompanyId, CreatedBy)
            SELECT @UserId, Id, @CompanyId, 1 FROM core.Role WHERE Code = @RoleCode;
            """, new { UserId = userId, RoleCode = roleCode, CompanyId = companyId });

    private static Task<int> NewPartner(SqlConnection connection, string code, string name, string fiscalCode, bool isSupplier) =>
        connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode,
                IsActive, CreatedBy)
            VALUES (@Code, @Name, 1, @FiscalCode, @IsCustomer, @IsSupplier, 1, N'Str. Exemplu 3', N'Ploiești', N'PH', 'RO', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Code = code, Name = name, FiscalCode = fiscalCode, IsCustomer = !isSupplier, IsSupplier = isSupplier });
}

/// <summary>Trimiterea cererilor prin pipeline-ul comun (licenta, permisiuni, validare, tranzactie, audit), ca in Erp.Host.</summary>
public abstract class PurchasingTestBase(PurchasingDatabase database)
{
    protected PurchasingDatabase Database { get; } = database;

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Permisiunile Achizitiilor date utilizatorului de test; testele le pot restrange.</summary>
    protected HashSet<string> Permissions { get; } = new(StringComparer.Ordinal)
    {
        PurchasingPermissions.SupplierTermsView, PurchasingPermissions.SupplierTermsManage, PurchasingPermissions.SupplierBlock,
        PurchasingPermissions.SupplierItemManage, PurchasingPermissions.PriceListView, PurchasingPermissions.PriceListManage,
        PurchasingPermissions.SettingsManage, PurchasingPermissions.BuyerManage, PurchasingPermissions.OrderView, PurchasingPermissions.OrderManage,
        PurchasingPermissions.OrderSend, PurchasingPermissions.OrderCancel, PurchasingPermissions.OrderEditVat, PurchasingPermissions.ApprovalManage,
        PurchasingPermissions.DeliveryNoteManage, PurchasingPermissions.ReceiptView, PurchasingPermissions.ReceiptEdit, PurchasingPermissions.ReceiptValidate,
        PurchasingPermissions.ReceiptEditPrice, PurchasingPermissions.ReceiptNoSupplierDoc, PurchasingPermissions.ReceiptReverse,
        PurchasingPermissions.ReturnEdit, PurchasingPermissions.ReturnValidate, PurchasingPermissions.ReturnManual,
        PurchasingPermissions.InvoiceView, PurchasingPermissions.InvoiceEdit, PurchasingPermissions.InvoiceValidate, PurchasingPermissions.InvoiceEditVat,
        PurchasingPermissions.CustomsView, PurchasingPermissions.CustomsEdit, PurchasingPermissions.CustomsValidate, PurchasingPermissions.CustomsReverse,
        PurchasingPermissions.CustomsTariffManage, PurchasingPermissions.LandedCostEdit, PurchasingPermissions.LandedCostValidate, PurchasingPermissions.ImportShipmentManage,
        PurchasingPermissions.RequestCreate, PurchasingPermissions.RequestViewAll, PurchasingPermissions.NeedManage, PurchasingPermissions.RfqManage,
        PurchasingPermissions.QuotationAward, PurchasingPermissions.ReportView, PurchasingPermissions.ReportViewValue, PurchasingPermissions.PerformanceView,
        PurchasingPermissions.PerformanceSettings, PurchasingPermissions.EvaluationEdit, PurchasingPermissions.EvaluationApprove, PurchasingPermissions.EvaluationCampaign,
        PurchasingPermissions.LeadTimeAccept, PurchasingPermissions.ExceptionLogView, PurchasingPermissions.DashboardView,
    };

    static PurchasingTestBase() => Erp.Pdf.PdfSetup.Configure(null);

    /// <summary>Inelul de chei al „instalarii” de test, comun tuturor furnizorilor de servicii (Excelul de raspuns semnat la trimitere se verifica la import).</summary>
    protected static readonly Microsoft.AspNetCore.DataProtection.IDataProtectionProvider Protection =
        new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider();

    protected async Task<T> Send<T>(IRequest<T> request, int? userId = null, int? companyId = null)
    {
        await using var provider = Services(userId, companyId);
        using var scope = provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ISender>().Send(request, Ct);
    }

    /// <summary>Un serviciu intern (consumatori) in tranzactia proprie, ca Worker-ul.</summary>
    protected async Task InTransaction(Func<IServiceProvider, Task> work, int? companyId = null)
    {
        await using var provider = Services(null, companyId);
        await using var scope = provider.CreateAsyncScope();
        var unit = scope.ServiceProvider.GetRequiredService<Erp.Core.Application.Abstractions.IUnitOfWork>();
        await unit.BeginAsync(Ct);
        await work(scope.ServiceProvider);
        await unit.CommitAsync(Ct);
    }

    protected async Task<T> Query<T>(string sql, object? parameters = null)
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        return await connection.QuerySingleAsync<T>(sql, parameters);
    }

    protected async Task<IReadOnlyList<T>> QueryList<T>(string sql, object? parameters = null)
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        return (await connection.QueryAsync<T>(sql, parameters)).ToList();
    }

    protected async Task<int> NewCompany()
    {
        var code = "T" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        await using var connection = new SqlConnection(Database.ConnectionString);
        return await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.Company (Code, Name, FiscalCode, VatPayer, VatOnCollection, TradeRegisterNo, Address, City, CountyCode, CountryCode,
                DefaultPrecisionPolicyId, IncludeInConsolidation, IsActive, CreatedBy)
            SELECT @Code, @Code, @Fiscal, 1, 0, N'J40/1/2020', N'Str. Test 1', N'București', N'B', 'RO', Id, 1, 1, 1
            FROM core.PrecisionPolicy WHERE Code = N'STANDARD';
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Code = code, Fiscal = Random.Shared.Next(1000000, 9999999).ToString() });
    }

    protected virtual ServiceProvider Services(int? userId, int? companyId)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddErpMediator(PurchasingApplication.Assembly);
        services.AddCoreInfrastructure(Database.ConnectionString, new LicenseOptions(Development: true));
        services.AddPurchasingInfrastructure();
        services.AddSingleton(Protection);
        services.AddSingleton<IWarehouseLookup, FakeWarehouseLookup>();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<ILicenseInfo>(new FakeLicense());
        var context = new FakeContext { UserId = userId ?? Database.AdminId, CompanyId = companyId ?? Database.CompanyId };
        context.Permissions.UnionWith(Permissions);
        services.AddSingleton<ICurrentContext>(context);
        return services.BuildServiceProvider();
    }
}
