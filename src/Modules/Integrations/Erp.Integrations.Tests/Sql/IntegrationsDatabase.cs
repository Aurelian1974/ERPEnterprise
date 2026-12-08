using Dapper;
using Erp.Core.Application;
using Erp.Core.Contracts;
using Erp.Core.Infrastructure;
using Erp.Core.Infrastructure.Licensing;
using Erp.Core.Infrastructure.Messaging;
using Erp.Integrations.Application;
using Erp.Integrations.Infrastructure;
using Erp.Integrations.Infrastructure.Anaf;
using MediatR;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Integrations.Tests.Sql;

/// <summary>Containerul SQL comun (Erp.Testing.Sql), ca fixture de colectie al acestui assembly.</summary>
public sealed class SqlServerFixture : SqlServerTestServer, IAsyncLifetime
{
    public ValueTask InitializeAsync() => new(StartAsync());

    public ValueTask DisposeAsync() => StopAsync();
}

[CollectionDefinition(Name)]
public sealed class SqlServerCollection : ICollectionFixture<SqlServerFixture>
{
    public const string Name = "IntegrationsSqlServer";
}

/// <summary>
/// Baza ERP_IT_INTG_*, creata ca la client (bootstrap, migratiile, programabilitatea si seed-ul tuturor modulelor), cu doua firme, administratorul Ana Pop
/// (rolul ADMIN in prima firma) si un al doilea utilizator.
/// </summary>
public sealed class IntegrationsDatabase(SqlServerFixture sql) : IAsyncLifetime
{
    public string ConnectionString { get; private set; } = string.Empty;

    public int AdminId { get; private set; }

    public int OtherUserId { get; private set; }

    public int CompanyId { get; private set; }

    public int OtherCompanyId { get; private set; }

    private string databaseName = string.Empty;

    public async ValueTask InitializeAsync()
    {
        databaseName = "ERP_IT_INTG_" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        ConnectionString = await sql.CreateErpDatabaseAsync(databaseName, CancellationToken.None);
        await using var connection = new SqlConnection(ConnectionString);
        CompanyId = await NewCompany(connection, "EXDIST", "Exemplu Distribuție SRL", "18547290");
        OtherCompanyId = await NewCompany(connection, "EXPROD", "Exemplu Producție SRL", "14399840");
        AdminId = await NewUser(connection, "ana.pop", "Ana Pop");
        OtherUserId = await NewUser(connection, "ion.ionescu", "Ion Ionescu");
        await connection.ExecuteAsync("""
            INSERT INTO core.UserRoleAssignment (UserId, RoleId, CompanyId, CreatedBy)
            SELECT @UserId, Id, @CompanyId, 1 FROM core.Role WHERE Code = N'ADMIN';
            """, new { UserId = AdminId, CompanyId });
    }

    public ValueTask DisposeAsync() => databaseName.Length == 0 ? ValueTask.CompletedTask : new(sql.DropTestDatabaseAsync(databaseName));

    private static Task<int> NewCompany(SqlConnection connection, string code, string name, string fiscalCode) =>
        connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.Company (Code, Name, FiscalCode, VatPayer, VatOnCollection, TradeRegisterNo, Address, City, CountyCode, CountryCode,
                DefaultPrecisionPolicyId, IncludeInConsolidation, IsActive, CreatedBy)
            SELECT @Code, @Name, @FiscalCode, 1, 0, N'J40/1234/2015', N'Str. Exemplu 1', N'București', N'B', 'RO', Id, 1, 1, 1
            FROM core.PrecisionPolicy WHERE Code = N'STANDARD';
            DECLARE @Id int = CAST(SCOPE_IDENTITY() AS int);
            -- Datele firmei la data documentului (ICompanyDirectory): organizatorul declaratiei e-Transport.
            INSERT INTO core.CompanyVersion (CompanyId, ValidFrom, Name, VatPayer, VatOnCollection, TradeRegisterNo, Address, City, CountyCode, CountryCode,
                ModifiedAt, ModifiedBy)
            VALUES (@Id, '2020-01-01', @Name, 1, 0, N'J40/1234/2015', N'Str. Exemplu 1', N'București', N'B', 'RO', SYSUTCDATETIME(), 1);
            SELECT @Id;
            """, new { Code = code, Name = name, FiscalCode = fiscalCode });

    // Utilizatorii non-sistem sunt angajati (CK_User_Kind).
    private async Task<int> NewUser(SqlConnection connection, string userName, string displayName) =>
        await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.Employee (CompanyId, EmployeeNo, FirstName, LastName, IsActive, CreatedBy)
            VALUES (@CompanyId, @UserName, @DisplayName, N'Test', 1, 1);
            DECLARE @EmployeeId int = SCOPE_IDENTITY();
            INSERT INTO core.[User] (SubjectId, UserName, DisplayName, IsActive, IsSystem, IsEmployee, EmployeeId, CreatedBy)
            VALUES (NEWID(), @UserName, @DisplayName, 1, 0, 1, @EmployeeId, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { CompanyId, UserName = userName, DisplayName = displayName });
}

/// <summary>Trimiterea cererilor prin pipeline-ul comun (licenta, permisiuni, validare, tranzactie, audit), ca in Erp.Host, cu ANAF inlocuit de handler-ul de test.</summary>
public abstract class IntegrationsTestBase(IntegrationsDatabase database)
{
    protected IntegrationsDatabase Database { get; } = database;

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    protected StubAnafHandler Anaf { get; } = new();

    protected HashSet<string> Permissions { get; } = new(StringComparer.Ordinal)
    {
        IntegrationsPermissions.ConnectionView, IntegrationsPermissions.ConnectionManage, IntegrationsPermissions.MessageView,
        IntegrationsPermissions.MessageRetry, IntegrationsPermissions.ValidatorUse,
    };

    /// <summary>Inelul de chei al „instalarii” de test, comun tuturor furnizorilor de servicii (secretele criptate se citesc inapoi).</summary>
    protected static readonly Microsoft.AspNetCore.DataProtection.IDataProtectionProvider Protection =
        new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider();

    protected async Task<T> Send<T>(IRequest<T> request, int? userId = null, int? companyId = null)
    {
        await using var provider = Services(userId, companyId);
        using var scope = provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ISender>().Send(request, Ct);
    }

    protected Task<T> Query<T>(string sql, object? parameters = null) => QueryAsync<T>(sql, parameters);

    private async Task<T> QueryAsync<T>(string sql, object? parameters)
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        return await connection.QuerySingleAsync<T>(sql, parameters);
    }

    protected async Task<IReadOnlyList<T>> QueryList<T>(string sql, object? parameters = null)
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        return [.. await connection.QueryAsync<T>(sql, parameters)];
    }

    protected async Task Execute(string sql, object? parameters = null)
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        await connection.ExecuteAsync(sql, parameters);
    }

    /// <summary>Furnizorul de servicii al Worker-ului: contextul de sistem pe scope, ca la joburile Hangfire.</summary>
    protected ServiceProvider WorkerServices()
    {
        var services = Common();
        services.AddScoped<SystemEventContext>();
        services.AddScoped<ICurrentContext>(sp => sp.GetRequiredService<SystemEventContext>());
        services.AddScoped<ISystemContextScope>(sp => sp.GetRequiredService<SystemEventContext>());
        return services.BuildServiceProvider();
    }

    protected virtual ServiceProvider Services(int? userId, int? companyId)
    {
        var services = Common();
        var context = new FakeContext { UserId = userId ?? Database.AdminId, CompanyId = companyId ?? Database.CompanyId };
        context.Permissions.UnionWith(Permissions);
        services.AddSingleton<ICurrentContext>(context);
        return services.BuildServiceProvider();
    }

    private ServiceCollection Common()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddErpMediator(IntegrationsApplication.Assembly);
        services.AddCoreInfrastructure(Database.ConnectionString, new LicenseOptions(Development: true));
        services.AddSingleton(new AnafHttpHandler(Anaf));
        services.AddIntegrationsInfrastructure(AnafOptions.Default);
        services.AddSingleton(Protection);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<ILicenseInfo>(new FakeLicense());
        return services;
    }
}
