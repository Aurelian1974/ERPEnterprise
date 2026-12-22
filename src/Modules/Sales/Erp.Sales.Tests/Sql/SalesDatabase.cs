using Dapper;
using Erp.Core.Application;
using Erp.Core.Contracts;
using Erp.Core.Infrastructure;
using Erp.Core.Infrastructure.Licensing;
using Erp.Inventory.Contracts;
using Erp.Sales.Application;
using Erp.Sales.Infrastructure;
using MediatR;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

[assembly: AssemblyFixture(typeof(Erp.Sales.Tests.Sql.SqlServerFixture))]

namespace Erp.Sales.Tests.Sql;

/// <summary>
/// Containerul SQL comun (Erp.Testing.Sql), ca fixture de asamblare: clasele de teste nu mai impart o colectie, deci ruleaza in paralel
/// (fiecare are baza ei), cate permite --max-threads. Containerul porneste la prima baza ceruta, nu la testele unitare.
/// </summary>
public sealed class SqlServerFixture : SqlServerTestServer, IAsyncDisposable
{
    public ValueTask DisposeAsync() => StopAsync();
}

/// <summary>
/// Baza ERP_IT_SALES_*, creata ca la client (bootstrap, migratiile, programabilitatea si seed-ul tuturor modulelor), cu doua firme, un administrator,
/// agentul Vlad Georgescu (rolul Agent vânzări in prima firma), seful de vanzari Radu Stan si doi parteneri (un client si un furnizor).
/// </summary>
public sealed class SalesDatabase(SqlServerFixture sql) : IAsyncLifetime
{
    public string ConnectionString { get; private set; } = string.Empty;

    public int AdminId { get; private set; }

    public int AgentUserId { get; private set; }

    public int ChiefUserId { get; private set; }

    public int CompanyId { get; private set; }

    public int OtherCompanyId { get; private set; }

    public int CustomerId { get; private set; }

    public int SupplierId { get; private set; }

    private string databaseName = string.Empty;

    public async ValueTask InitializeAsync()
    {
        databaseName = "ERP_IT_SALES_" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        // Licenta QuestPDF e stare de proces: fiecare clasa o are, in orice ordine ar rula.
        Erp.Pdf.PdfSetup.Configure(null);
        ConnectionString = await sql.CreateErpDatabaseAsync(databaseName, CancellationToken.None);
        await using var connection = new SqlConnection(ConnectionString);
        CompanyId = await NewCompany(connection, "EXDIST", "Exemplu Distribuție SRL", "18547290");
        OtherCompanyId = await NewCompany(connection, "EXPROD", "Exemplu Producție SRL", "14399840");
        AdminId = await NewUser(connection, "administrator", "Administrator", isSystem: true);
        AgentUserId = await NewUser(connection, "vlad.georgescu", "Vlad Georgescu");
        ChiefUserId = await NewUser(connection, "radu.stan", "Radu Stan");
        await Assign(connection, AgentUserId, "AGENT_VANZARI", CompanyId);
        await Assign(connection, ChiefUserId, "SEF_VANZARI", CompanyId);
        CustomerId = await NewPartner(connection, "CL-CAFE", "Cafe Unirii SRL", "14399842", isCustomer: true);
        SupplierId = await NewPartner(connection, "IC-APA", "Izvorul Carpaților SA", "18273645", isCustomer: false);
    }

    public ValueTask DisposeAsync() => databaseName.Length == 0 ? ValueTask.CompletedTask : new(sql.DropTestDatabaseAsync(databaseName));

    /// <summary>Un utilizator nou al firmei curente, cu rolurile date (coduri de rol).</summary>
    public async Task<int> CreateUser(string namePrefix, params string[] roleCodes)
    {
        await using var connection = new SqlConnection(ConnectionString);
        var id = await NewUser(connection, "u." + Guid.NewGuid().ToString("N")[..10], namePrefix);
        foreach (var role in roleCodes)
        {
            await Assign(connection, id, role, CompanyId);
        }

        return id;
    }

    /// <summary>Un partener nou (client sau doar furnizor), cu cod unic.</summary>
    public async Task<int> CreatePartner(string name, bool isCustomer = true)
    {
        await using var connection = new SqlConnection(ConnectionString);
        var code = "P" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        return await NewPartner(connection, code, name, Random.Shared.Next(1000000, 9999999).ToString(), isCustomer);
    }

    private static Task<int> NewCompany(SqlConnection connection, string code, string name, string fiscalCode) =>
        connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.Company (Code, Name, FiscalCode, VatPayer, VatOnCollection, TradeRegisterNo, Address, City, CountyCode, CountryCode,
                DefaultPrecisionPolicyId, IncludeInConsolidation, IsActive, CreatedBy)
            SELECT @Code, @Name, @FiscalCode, 1, 0, N'J40/1234/2015', N'Str. Exemplu 1', N'București', N'B', 'RO', Id, 1, 1, 1
            FROM core.PrecisionPolicy WHERE Code = N'STANDARD';
            DECLARE @Id int = SCOPE_IDENTITY();
            INSERT INTO core.CompanyVersion (CompanyId, ValidFrom, Name, VatPayer, VatOnCollection, TradeRegisterNo, Address, City, CountyCode, CountryCode,
                ModifiedAt, ModifiedBy)
            VALUES (@Id, '2020-01-01', @Name, 1, 0, N'J40/1234/2015', N'Str. Exemplu 1', N'București', N'B', 'RO', SYSUTCDATETIME(), 1);
            SELECT @Id;
            """, new { Code = code, Name = name, FiscalCode = fiscalCode });

    // Utilizatorii non-sistem sunt angajati (CK_User_Kind), ca la Stocuri si Achizitii.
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

    private static Task<int> NewPartner(SqlConnection connection, string code, string name, string fiscalCode, bool isCustomer) =>
        connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode,
                IsActive, CreatedBy)
            VALUES (@Code, @Name, 1, @FiscalCode, @IsCustomer, @IsSupplier, 1, N'Str. Exemplu 3', N'Cluj-Napoca', N'CJ', 'RO', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Code = code, Name = name, FiscalCode = fiscalCode, IsCustomer = isCustomer, IsSupplier = !isCustomer });
}

/// <summary>Trimiterea cererilor prin pipeline-ul comun (licenta, permisiuni, validare, tranzactie, audit), ca in Erp.Host.</summary>
public abstract class SalesTestBase
{
    /// <summary>
    /// Fiecare clasa are baza ei, deci Id-urile liniilor se repeta intre clase; starea registrului simulat (rezervari, consum, miscari) e tinuta pe
    /// clasa de teste (PerTestClass: clasele ruleaza in paralel) si se goleste la fiecare test, ca un consum ramas sa nu schimbe rezervarea.
    /// </summary>
    protected SalesTestBase(SalesDatabase database)
    {
        Database = database;
        FakeStockLedger.Reset();
        FakePartnerBalances.Reset();
    }

    protected SalesDatabase Database { get; }

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Permisiunile Vanzarilor date utilizatorului de test (toate); testele le pot restrange.</summary>
    protected HashSet<string> Permissions { get; } = new(
        typeof(SalesPermissions).GetFields().Select(f => (string)f.GetRawConstantValue()!).Append("Core.Nomenclature.Manage"), StringComparer.Ordinal);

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

    /// <summary>Cursul BNR al euro pentru o zi (pus sau inlocuit), cu multiplicatorul 1.</summary>
    protected Task Rate(DateOnly day, decimal rate) => TestExchangeRate.SetAsync(Database.ConnectionString, "EUR", day, rate);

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
        Erp.Pdf.PdfSetup.Configure(null);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddErpMediator(SalesApplication.Assembly);
        services.AddCoreInfrastructure(Database.ConnectionString, new LicenseOptions(Development: true));
        services.AddSalesInfrastructure();
        services.AddSingleton<IWarehouseLookup, FakeWarehouseLookup>();
        services.AddSingleton<Erp.Finance.Contracts.Settlement.IPartnerBalanceQueries, FakePartnerBalances>();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<ILicenseInfo>(new FakeLicense());
        var context = new FakeContext { UserId = userId ?? Database.AdminId, CompanyId = companyId ?? Database.CompanyId };
        context.Permissions.UnionWith(Permissions);
        services.AddSingleton<ICurrentContext>(context);
        Configure(services);
        return services.BuildServiceProvider();
    }

    /// <summary>Inlocuirile unui test (de exemplu registrul de stoc), dupa inregistrarile comune.</summary>
    protected virtual void Configure(IServiceCollection services)
    {
    }
}
