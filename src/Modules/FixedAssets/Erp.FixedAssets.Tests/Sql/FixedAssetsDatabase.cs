using Dapper;
using Erp.Core.Application;
using Erp.Core.Contracts;
using Erp.Core.Infrastructure;
using Erp.Core.Infrastructure.Licensing;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Infrastructure;
using MediatR;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

[assembly: AssemblyFixture(typeof(Erp.FixedAssets.Tests.Sql.SqlServerFixture))]

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Containerul SQL comun (Erp.Testing.Sql), ca fixture de asamblare: clasele de teste nu mai impart o colectie, deci ruleaza in paralel
/// (fiecare are baza ei), cate permite --max-threads. Containerul porneste la prima baza ceruta, nu la testele unitare.
/// </summary>
public sealed class SqlServerFixture : SqlServerTestServer, IAsyncDisposable
{
    public ValueTask DisposeAsync() => StopAsync();
}

/// <summary>
/// Baza ERP_IT_FA_*, creata ca la client (bootstrap, migratiile, programabilitatea si seed-ul tuturor modulelor), cu doua firme si administratorul
/// Sorina Munteanu (rolul ADMIN in prima firma). Firmele se creeaza dupa seed, deci modulul se activeaza pe ele ca la FirmaModificata.
/// </summary>
public sealed class FixedAssetsDatabase(SqlServerFixture sql) : IAsyncLifetime
{
    public string ConnectionString { get; private set; } = string.Empty;

    public int AdminId { get; private set; }

    public int CompanyId { get; private set; }

    public int OtherCompanyId { get; private set; }

    private string databaseName = string.Empty;

    public async ValueTask InitializeAsync()
    {
        // Licenta QuestPDF e stare de proces: fiecare clasa o are, in orice ordine ar rula (formularele si rapoartele PDF).
        Erp.Pdf.PdfSetup.Configure(null);
        databaseName = "ERP_IT_FA_" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        ConnectionString = await sql.CreateErpDatabaseAsync(databaseName, CancellationToken.None);
        await using var connection = new SqlConnection(ConnectionString);
        CompanyId = await NewCompany(connection, "EXDIST", "Exemplu Distribuție SRL", "18547290");
        OtherCompanyId = await NewCompany(connection, "EXPROD", "Exemplu Producție SRL", "14399840");
        AdminId = await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.Employee (CompanyId, EmployeeNo, FirstName, LastName, IsActive, CreatedBy)
            VALUES (@CompanyId, N'sorina.munteanu', N'Sorina', N'Munteanu', 1, 1);
            DECLARE @EmployeeId int = SCOPE_IDENTITY();
            INSERT INTO core.[User] (SubjectId, UserName, DisplayName, IsActive, IsSystem, IsEmployee, EmployeeId, CreatedBy)
            VALUES (NEWID(), N'sorina.munteanu', N'Sorina Munteanu', 1, 0, 1, @EmployeeId, 1);
            DECLARE @UserId int = CAST(SCOPE_IDENTITY() AS int);
            INSERT INTO core.UserRoleAssignment (UserId, RoleId, CompanyId, CreatedBy)
            SELECT @UserId, Id, @CompanyId, 1 FROM core.Role WHERE Code = N'ADMIN';
            SELECT @UserId;
            """, new { CompanyId });
        foreach (var company in new[] { CompanyId, OtherCompanyId })
        {
            await connection.ExecuteAsync("fa.usp_FixedAssetCompany_Ensure", new { CompanyId = company, UserId = 1 },
                commandType: System.Data.CommandType.StoredProcedure);
            // Initializarea creeaza seriile pe anul curent; testele valideaza si documente din 2026 ori din anul trecut (R187).
            await TestNumberSeries.CoverEarlierYearsAsync(ConnectionString, company);
        }
    }

    public ValueTask DisposeAsync() => databaseName.Length == 0 ? ValueTask.CompletedTask : new(sql.DropTestDatabaseAsync(databaseName));

    private static Task<int> NewCompany(SqlConnection connection, string code, string name, string fiscalCode) =>
        connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.Company (Code, Name, FiscalCode, VatPayer, VatOnCollection, TradeRegisterNo, Address, City, CountyCode, CountryCode,
                DefaultPrecisionPolicyId, IncludeInConsolidation, IsActive, CreatedBy)
            SELECT @Code, @Name, @FiscalCode, 1, 0, N'J40/1234/2015', N'Str. Exemplu 1', N'București', N'B', 'RO', Id, 1, 1, 1
            FROM core.PrecisionPolicy WHERE Code = N'STANDARD';
            DECLARE @Id int = SCOPE_IDENTITY();
            -- Datele firmei pentru documente (02.01, core.CompanyVersion), ca la salvarea firmei din ecran.
            INSERT INTO core.CompanyVersion (CompanyId, ValidFrom, Name, VatPayer, VatOnCollection, TradeRegisterNo, Address, City, CountyCode, CountryCode,
                ModifiedAt, ModifiedBy)
            VALUES (@Id, '2020-01-01', @Name, 1, 0, N'J40/1234/2015', N'Str. Exemplu 1', N'București', N'B', 'RO', SYSUTCDATETIME(), 1);
            SELECT @Id;
            """, new { Code = code, Name = name, FiscalCode = fiscalCode });
}

/// <summary>Trimiterea cererilor prin pipeline-ul comun (licenta, permisiuni, validare, tranzactie, audit), ca in Erp.Host.</summary>
public abstract class FixedAssetsTestBase(FixedAssetsDatabase database)
{
    protected FixedAssetsDatabase Database { get; } = database;

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Licenta testului; testele care trec prin Stocuri (materialele recuperate, M5.2) adauga modulul.</summary>
    protected FakeLicense License { get; } = new();

    protected HashSet<string> Permissions { get; } = new(StringComparer.Ordinal)
    {
        FixedAssetsPermissions.ConfigurationView, FixedAssetsPermissions.ConfigurationManage, FixedAssetsPermissions.ClassificationManage,
        FixedAssetsPermissions.NomenclatureManage, FixedAssetsPermissions.UsefulLifeOutOfRange, FixedAssetsPermissions.BookIfrs,
    };

    protected async Task<T> Send<T>(IRequest<T> request, int? userId = null, int? companyId = null)
    {
        await using var provider = Services(userId, companyId);
        using var scope = provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ISender>().Send(request, Ct);
    }

    protected async Task InTransaction(Func<IServiceProvider, Task> work, int? companyId = null)
    {
        await using var provider = Services(null, companyId);
        await using var scope = provider.CreateAsyncScope();
        var unit = scope.ServiceProvider.GetRequiredService<Erp.Core.Application.Abstractions.IUnitOfWork>();
        await unit.BeginAsync(Ct);
        await work(scope.ServiceProvider);
        await unit.CommitAsync(Ct);
    }

    /// <summary>
    /// Nota de credit validata a furnizorului pe o linie de factura (A5 4.11, R214), scrisa direct, ca si factura: bucati la pretul facturii (@reason NULL) sau, cu motivul 3,
    /// o reducere de pret (@qty 1, @price = reducerea). Intoarce Id-ul notei.
    /// </summary>
    protected const string CreditNoteSql = """
        DECLARE @Net decimal(19,2) = -@qty * @price, @Vat decimal(19,2) = ROUND(-@qty * @price * 0.21, 2);
        INSERT INTO purch.SupplierInvoice (CompanyId, DocKind, Number, TransactionTypeId, PartnerId, SupplierDocNo, DocumentDate, AccountingDate, CurrencyCode, ExchangeRate,
            [Status], NetAmount, VatAmount, TotalAmount, NetAmountRon, VatAmountRon, TotalAmountRon, ValidatedAt, ValidatedBy, ReversedInvoiceId, CreditReason, CreatedBy)
        SELECT CompanyId, 3, N'NC ' + @docNo, TransactionTypeId, PartnerId, @docNo, DocumentDate, AccountingDate, CurrencyCode, ExchangeRate,
               3, @Net, @Vat, @Net + @Vat, @Net, @Vat, @Net + @Vat, SYSUTCDATETIME(), 1, Id, @reason, 1
        FROM purch.SupplierInvoice WHERE Id = @invoiceId;
        DECLARE @Note bigint = SCOPE_IDENTITY();
        INSERT INTO purch.SupplierInvoiceLine (InvoiceId, LineNumber, LineKind, ItemVariantId, UomId, UomFactor, Qty, QtyBase, UnitPrice, DiscountPct, NetAmount, NetAmountRon,
            VatRateId, VatOperationType, DeductiblePct, VatAmount, VatAmountRon, ReceiptVatAmountRon, CostCenterId, NonStockAssetKind, SourceDocumentType, SourceDocumentId, SourceLineId)
        SELECT @Note, 1, LineKind, ItemVariantId, UomId, UomFactor, -@qty, -@qty, @price, 0, @Net, @Net,
               VatRateId, VatOperationType, DeductiblePct, @Vat, @Vat, 0, CostCenterId, NonStockAssetKind, 'Purchasing.SupplierInvoice', @invoiceId, Id
        FROM purch.SupplierInvoiceLine WHERE Id = @lineId;
        SELECT @Note;
        """;

    /// <summary>
    /// O reducere de pret validata pe linia facturii in timp ce porneste <paramref name="operation"/>: nota blocheaza factura (ca validarea ei din Achizitii) si se
    /// incheie abia dupa ce operatia ajunge sa o astepte.
    /// </summary>
    protected async Task RebateDuring(long invoiceId, long lineId, string docNo, decimal rebate, Func<Task> operation)
    {
        var running = Task.CompletedTask;
        await InTransaction(async sp =>
        {
            await sp.GetRequiredService<IDocumentLinkService>().LockSourcesAsync([("Purchasing.SupplierInvoice", invoiceId)], Ct);
            var session = sp.GetRequiredService<IDbSession>();
            await session.Connection.ExecuteAsync(CreditNoteSql, new { invoiceId, lineId, docNo, qty = 1m, price = rebate, reason = (byte)3 }, session.Transaction);
            running = Task.Run(operation, Ct);
            for (var turn = 0; turn < 600 && !running.IsCompleted && await session.Connection.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE blocking_session_id = @@SPID", transaction: session.Transaction) == 0; turn++)
            {
                await Task.Delay(50, Ct);
            }

            Assert.False(running.IsCompleted, "operatiunea nu a asteptat factura blocata de nota de credit");
        });
        await running;
    }

    protected async Task<T> Query<T>(string sql, object? parameters = null)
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

    protected virtual ServiceProvider Services(int? userId, int? companyId)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddErpMediator([FixedAssetsApplication.Assembly, .. ModuleAssemblies]);
        services.AddCoreInfrastructure(Database.ConnectionString, new LicenseOptions(Development: true));
        services.AddFixedAssetsInfrastructure();
        Erp.Finance.Infrastructure.FinanceInfrastructureRegistration.AddFinanceInfrastructure(services, Database.ConnectionString);
        // Achizitiile ca in Erp.Host: factura ca sursa (MFI-FF), liniile de imobilizare si reincadrarea lor (M2.4).
        Erp.Purchasing.Infrastructure.PurchasingInfrastructureRegistration.AddPurchasingInfrastructure(services);
        // Stocurile: bonul de consum ca sursa INC-BC si liniile lui de investitie (M2.5b).
        Erp.Inventory.Infrastructure.InventoryInfrastructureRegistration.AddInventoryInfrastructure(services);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<ILicenseInfo>(License);
        var context = new FakeContext { UserId = userId ?? Database.AdminId, CompanyId = companyId ?? Database.CompanyId };
        context.Permissions.UnionWith(Permissions);
        services.AddSingleton<ICurrentContext>(context);
        Configure(services);
        return services.BuildServiceProvider();
    }

    /// <summary>Assembly-urile de aplicatie ale altor module ale unui test (de exemplu Vanzarile pentru factura FV-MF).</summary>
    protected virtual System.Reflection.Assembly[] ModuleAssemblies => [];

    /// <summary>Inregistrarile proprii ale unui test, dupa cele comune.</summary>
    protected virtual void Configure(IServiceCollection services)
    {
    }
}
