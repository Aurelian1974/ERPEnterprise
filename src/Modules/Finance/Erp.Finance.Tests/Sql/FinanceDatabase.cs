using System.Xml.Linq;
using Dapper;
using Erp.Core.Application;
using Erp.Core.Contracts;
using Erp.Core.Infrastructure;
using Erp.Core.Infrastructure.Licensing;
using Erp.Finance.Application;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Infrastructure;
using Erp.Finance.Infrastructure.Events;
using MediatR;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

[assembly: AssemblyFixture(typeof(Erp.Finance.Tests.Sql.SqlServerFixture))]

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// Containerul SQL comun (Erp.Testing.Sql), ca fixture de asamblare: clasele de teste nu mai impart o colectie, deci ruleaza in paralel
/// (fiecare are baza ei), cate permite --max-threads. Containerul porneste la prima baza ceruta, nu la testele unitare.
/// </summary>
public sealed class SqlServerFixture : SqlServerTestServer, IAsyncDisposable
{
    public ValueTask DisposeAsync() => StopAsync();
}

/// <summary>
/// Baza ERP_IT_FINANCE, creata ca la client (bootstrap, migratiile, programabilitatea si seed-ul tuturor modulelor), cu datele demo ale
/// machetelor: Exemplu Distributie SRL cu sediul si punctul de lucru Cluj, contul BCR in lei, administratorul si casiera Elena Dumitru.
/// </summary>
public sealed class FinanceDatabase(SqlServerFixture sql) : IAsyncLifetime
{
    public string ConnectionString { get; private set; } = string.Empty;

    public int AdminId { get; private set; }

    public int CashierId { get; private set; }

    public int AccountantId { get; private set; }

    public int CompanyId { get; private set; }

    public int OtherCompanyId { get; private set; }

    public int HeadOfficeId { get; private set; }

    public int ClujId { get; private set; }

    public int BcrRonId { get; private set; }

    /// <summary>Un client persoana juridica (plafoanele PJ).</summary>
    public int LegalPartnerId { get; private set; }

    /// <summary>Firma testelor de plafon, cu plafoanele proprii: IncasarePJ 2.000 lei din 15.11.2026, IncasarePF 100 lei avertizare din 20.11.2026.</summary>
    public int LimitCompanyId { get; private set; }

    /// <summary>Firma importului de solduri initiale (F3-A13), ca cele 50.000 de partide sa nu intre in testele pe firma principala.</summary>
    public int ImportCompanyId { get; private set; }

    /// <summary>Firma testelor de reevaluare valutara (F4), care lucreaza pe toata firma.</summary>
    public int FxCompanyId { get; private set; }

    /// <summary>Firma testului F4-A14 (plata cu data intr-o luna reevaluata).</summary>
    public int FxRetroCompanyId { get; private set; }

    /// <summary>Firma testelor de trezorerie in valuta (F4-A6, A10).</summary>
    public int FxBankCompanyId { get; private set; }

    /// <summary>Firma testului setarilor si rapoartelor multivaluta (F4 cf-08, f4-02, f4-03).</summary>
    public int FxSettingsCompanyId { get; private set; }

    /// <summary>Firma testelor de propuneri de plata (F5), care lucreaza pe toate datoriile firmei.</summary>
    public int PlanningCompanyId { get; private set; }

    /// <summary>Firma testelor de prognoza de cash-flow (F5), care lucreaza pe toate conturile si partidele firmei.</summary>
    public int CashFlowCompanyId { get; private set; }

    public int LimitBranchId { get; private set; }

    private string databaseName = string.Empty;

    public async ValueTask InitializeAsync()
    {
        // Licenta QuestPDF e stare de proces: fiecare clasa o are, in orice ordine ar rula.
        Erp.Pdf.PdfSetup.Configure(null);
        // O baza per clasa de teste (fixture de clasa), ca testele claselor sa nu se vada intre ele.
        databaseName = "ERP_IT_FIN_" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        ConnectionString = await sql.CreateErpDatabaseAsync(databaseName, CancellationToken.None);
        await using var connection = new SqlConnection(ConnectionString);
        CompanyId = await NewCompany(connection, "EXDIST", "Exemplu Distribuție SRL", "18547290");
        AdminId = await NewUser(connection, "administrator", "Administrator", "ADMIN", null);
        CashierId = await NewUser(connection, "elena.dumitru", "Elena Dumitru", "CASIER", CompanyId);
        AccountantId = await NewUser(connection, "ion.popescu", "Ion Popescu", "CONTABIL_SEF", CompanyId);
        OtherCompanyId = await NewCompany(connection, "EXPROD", "Exemplu Producție SRL", "14399840");
        HeadOfficeId = await NewBranch(connection, CompanyId, "SEDIU", "Sediu București", "București", "B");
        ClujId = await NewBranch(connection, CompanyId, "PL-CLUJ", "PL Cluj", "Cluj-Napoca", "CJ");
        LimitCompanyId = await NewCompany(connection, "EXLIM", "Exemplu Plafoane SRL", "33445566");
        ImportCompanyId = await NewCompany(connection, "EXIMP", "Exemplu Import SRL", "27183729");
        FxCompanyId = await NewCompany(connection, "EXFX", "Exemplu Valută SRL", "31415926");
        FxRetroCompanyId = await NewCompany(connection, "EXFXR", "Exemplu Valută Retro SRL", "27182818");
        FxBankCompanyId = await NewCompany(connection, "EXFXB", "Exemplu Valută Bancă SRL", "16180339");
        FxSettingsCompanyId = await NewCompany(connection, "EXFXS", "Exemplu Valută Setări SRL", "14142135");
        PlanningCompanyId = await NewCompany(connection, "EXPLAN", "Exemplu Planificare SRL", "17320508");
        CashFlowCompanyId = await NewCompany(connection, "EXCF", "Exemplu Cash-Flow SRL", "22360679");
        LimitBranchId = await NewBranch(connection, LimitCompanyId, "SEDIU", "Sediu Iași", "Iași", "IS");
        // Seriile sunt pe 2026, anul datelor fixe din teste, cu reinnoire anuala: documentele cu data zilei curente isi primesc seria
        // anului lor la prima validare (core.usp_NumberSeries_Next), in orice an urmator (R187).
        foreach (var company in new[] { CompanyId, LimitCompanyId, PlanningCompanyId, CashFlowCompanyId })
        {
            await connection.ExecuteAsync("""
                INSERT INTO core.NumberSeries (CompanyId, BranchId, DocumentTypeId, Prefix, [Year], NextNumber, Padding, IsFiscal, IsDefault, FirstNumber,
                    AutoRollover, CreatedBy)
                SELECT @CompanyId, NULL, t.Id, v.Prefix, 2026, 1, 6, v.IsFiscal, 1, 1, 1, 1
                FROM (VALUES (N'Finance.Receipt', N'CH', 1), (N'Finance.CashIn', N'DI', 0), (N'Finance.Payment', N'DP', 0), (N'Finance.ExpenseReport', N'DC', 0), (N'Finance.PaymentOrder', N'OP', 0), (N'Finance.Compensation', N'PVC', 0), (N'Finance.BalanceConfirmation', N'CS', 0), (N'Finance.PenaltyCalculation', N'PEN', 0)) AS v (Code, Prefix, IsFiscal)
                JOIN core.DocumentType AS t ON t.Code = v.Code;
                """, new { CompanyId = company });
        }

        await connection.ExecuteAsync("""
            INSERT INTO fin.CashLimitRule (CompanyId, Category, CurrencyCode, Amount, Action, ValidFrom, CreatedBy)
            VALUES (@CompanyId, 'IncasarePJ', 'RON', 2000, 1, '20261115', 1), (@CompanyId, 'IncasarePF', 'RON', 100, 2, '20261120', 1);
            """, new { CompanyId = LimitCompanyId });
        LegalPartnerId = await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode,
                IsActive, CreatedBy)
            VALUES (N'AGRONORD', N'Agro Nord Distribuție SRL', 1, N'14399840', 1, 0, 1, N'Str. Gării 21', N'Suceava', N'SV', 'RO', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """);
        BcrRonId = await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.CompanyBankAccount (CompanyId, Iban, BankName, Currency, IsDefault, IsActive, CreatedBy)
            VALUES (@CompanyId, 'RO49RNCB0082004530120001', N'BCR', 'RON', 1, 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { CompanyId });
    }

    public ValueTask DisposeAsync() => databaseName.Length == 0 ? ValueTask.CompletedTask : new(sql.DropTestDatabaseAsync(databaseName));

    /// <summary>Administratorul integrat (utilizator de sistem) sau un angajat al firmei cu cont de utilizator (CK_User_Kind).</summary>
    private static Task<int> NewUser(SqlConnection connection, string userName, string displayName, string role, int? employeeCompanyId) =>
        connection.ExecuteScalarAsync<int>("""
            DECLARE @EmployeeId int = NULL;
            IF @CompanyId IS NOT NULL
            BEGIN
                INSERT INTO core.Employee (CompanyId, EmployeeNo, FirstName, LastName, IsActive, CreatedBy)
                VALUES (@CompanyId, @UserName, LEFT(@DisplayName, CHARINDEX(N' ', @DisplayName) - 1),
                        SUBSTRING(@DisplayName, CHARINDEX(N' ', @DisplayName) + 1, 100), 1, 1);
                SET @EmployeeId = SCOPE_IDENTITY();
            END;
            INSERT INTO core.[User] (SubjectId, UserName, DisplayName, IsActive, IsSystem, IsEmployee, EmployeeId, CreatedBy)
            VALUES (NEWID(), @UserName, @DisplayName, 1, CASE WHEN @EmployeeId IS NULL THEN 1 ELSE 0 END,
                    CASE WHEN @EmployeeId IS NULL THEN 0 ELSE 1 END, @EmployeeId, 1);
            DECLARE @Id int = SCOPE_IDENTITY();
            INSERT INTO core.UserRoleAssignment (UserId, RoleId, CompanyId, CreatedBy)
            SELECT @Id, r.Id, NULL, 1 FROM core.Role AS r WHERE r.Code = @Role;
            SELECT @Id;
            """, new { UserName = userName, DisplayName = displayName, Role = role, CompanyId = employeeCompanyId });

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

    private static Task<int> NewBranch(SqlConnection connection, int companyId, string code, string name, string city, string county) =>
        connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.Branch (CompanyId, Code, Name, Address, City, CountyCode, CountryCode, CreatedBy)
            VALUES (@CompanyId, @Code, @Name, N'Str. Exemplu 2', @City, @County, 'RO', 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { CompanyId = companyId, Code = code, Name = name, City = city, County = county });
}

/// <summary>Trimiterea cererilor prin pipeline-ul comun (licenta, permisiuni, validare, tranzactie, audit), ca in Erp.Host.</summary>
public abstract class FinanceTestBase(FinanceDatabase database)
{
    protected FinanceDatabase Database { get; } = database;

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Permisiunile Finantelor date utilizatorului de test; testele le pot restrange.</summary>
    protected HashSet<string> Permissions { get; } = new(StringComparer.Ordinal)
    {
        FinancePermissions.TreasuryAccountView, FinancePermissions.TreasuryAccountManage,
    };

    protected async Task<T> Send<T>(IRequest<T> request, int? userId = null, int? companyId = null)
    {
        await using var provider = Services(userId, companyId);
        using var scope = provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ISender>().Send(request, Ct);
    }

    /// <summary>Ruleaza un serviciu intern (ISettlementService, consumatori) in tranzactia proprie, ca apelantul lui real (F1, F2, Worker).</summary>
    protected async Task<T> InTransaction<T>(Func<IServiceProvider, Task<T>> work, int? companyId = null)
    {
        await using var provider = Services(null, companyId);
        await using var scope = provider.CreateAsyncScope();
        var unit = scope.ServiceProvider.GetRequiredService<Erp.Core.Application.Abstractions.IUnitOfWork>();
        await unit.BeginAsync(Ct);
        var result = await work(scope.ServiceProvider);
        await unit.CommitAsync(Ct);
        return result;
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

    /// <summary>
    /// Cum ajunge la o tabela instructiunea procedurii care contine <paramref name="statement"/>: indexul, daca il cauta (nu il parcurge) si daca e impus.
    /// Se citeste numai planul, procedura nu se executa: o parcurgere cu UPDLOCK blocheaza si randurile altora, dar serverul o alege numai uneori.
    /// </summary>
    protected async Task<IReadOnlyList<(string Index, bool Seek, bool Forced)>> PlannedAccess(string batch, string statement, string table)
    {
        // Conexiune proprie, in afara rezervei comune: SHOWPLAN ramane pornit pe ea.
        await using var connection = new SqlConnection(new SqlConnectionStringBuilder(Database.ConnectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync(Ct);
        await connection.ExecuteAsync("SET SHOWPLAN_XML ON;");
        var plan = XDocument.Parse(await connection.QuerySingleAsync<string>(batch));
        XNamespace ns = "http://schemas.microsoft.com/sqlserver/2004/07/showplan";
        var planned = Assert.Single(plan.Descendants(ns + "StmtSimple"),
            s => ((string?)s.Attribute("StatementText"))?.Contains(statement, StringComparison.Ordinal) == true);
        return [.. planned.Descendants(ns + "IndexScan").Where(s => (string?)s.Element(ns + "Object")?.Attribute("Table") == $"[{table}]")
            .Select(s => ((string)s.Element(ns + "Object")!.Attribute("Index")!, s.Element(ns + "SeekPredicates") is not null, (bool?)s.Attribute("ForceSeek") == true))];
    }

    /// <summary>Zilele din perioade contabile inchise (CORE_PERIOD_CLOSED), pentru testele pe pipeline.</summary>
    protected HashSet<DateOnly> ClosedDays { get; } = [];

    /// <summary>Uneste un partener in altul: core.usp_Partner_Merge (conturi bancare, dezactivare, MergedIntoId), apoi consumatorul Finantelor (fara el cu <paramref name="consume"/> fals: Worker-ul inca nu a mutat ciornele).</summary>
    protected Task MergePartners(int kept, int merged, int? companyId = null, bool consume = true) => InTransaction(async sp =>
    {
        var session = sp.GetRequiredService<IDbSession>();
        await session.Connection.ExecuteAsync("core.usp_Partner_Merge", new { KeepId = kept, RemoveId = merged, UserId = 1 }, session.Transaction,
            commandType: System.Data.CommandType.StoredProcedure);
        if (consume)
        {
            await Consume(sp, kept, merged, companyId);
        }

        return 0;
    }, companyId);

    /// <summary>Numai consumatorul Finantelor, dupa MergePartners cu consume fals.</summary>
    protected Task ConsumePartnerMerge(int kept, int merged, int? companyId = null) => InTransaction(async sp =>
    {
        await Consume(sp, kept, merged, companyId);
        return 0;
    }, companyId);

    private Task Consume(IServiceProvider sp, int kept, int merged, int? companyId) => ActivatorUtilities.CreateInstance<MergePartnerFinance>(sp)
        .HandleAsync(new PartenerUnificat(kept, merged) { CompanyId = companyId ?? Database.CompanyId, MergedBy = 1 }, Ct);

    /// <summary>Un partener nou, client si furnizor, cu cod si cod fiscal proprii; persoana juridica din Romania, daca nu se cere altfel.</summary>
    protected async Task<int> NewPartner(string country = "RO", byte type = 1, string name = "Partener Test SRL", string codePrefix = "PT-",
        string address = "Str. Mare 1", string city = "Cluj-Napoca", string county = "CJ")
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        return await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
            VALUES (@Code, @Name, @Type, @FiscalCode, 1, 1, 1, @Address, @City, CASE WHEN @Country = 'RO' THEN @County END, @Country, 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Code = Unique(codePrefix), Name = name, Type = type, Country = country, Address = address, City = city, County = county,
            FiscalCode = Random.Shared.Next(10_000_000, 99_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture) });
    }

    /// <summary>Un centru de cost nou, implicit pe conturile de venituri si cheltuieli ale firmei (contarea lor il cere).</summary>
    protected async Task CenterForIncomeAndExpense()
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        await connection.ExecuteAsync("""
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, IsActive, CreatedBy) VALUES (@CompanyId, 'COST_CENTER', @Center, N'General', 1, 1);
            DECLARE @Value nvarchar(20) = CAST(SCOPE_IDENTITY() AS nvarchar(20));
            DELETE FROM fin.CompanySetting WHERE CompanyId = @CompanyId AND Code = @Code;
            INSERT INTO fin.CompanySetting (CompanyId, Code, Value, ModifiedBy) VALUES (@CompanyId, @Code, @Value, 1);
            """, new { Database.CompanyId, Center = Unique("CC"), Code = PostingService.DefaultCostCenterSetting });
    }

    /// <summary>Cursul BNR al euro pentru o zi (pus sau inlocuit), cu multiplicatorul 1.</summary>
    protected Task Rate(DateOnly date, decimal rate) => TestExchangeRate.SetAsync(Database.ConnectionString, "EUR", date, rate);

    protected static string Unique(string prefix) => prefix + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

    /// <summary>Contul ales pe linie pentru alte incasari / plati (tipuri fara cont corespondent, cerut la validare).</summary>
    protected static string? DiverseAccount(string operation) => operation switch { "INC-DIVERSE" => "7588", "PLATA-DIVERSE" => "628", _ => null };

    /// <summary>Containerul de servicii al testului, cu inregistrari in plus (de exemplu contextul de sistem al joburilor din Worker).</summary>
    protected ServiceProvider CreateServices(Action<IServiceCollection> extra)
    {
        ArgumentNullException.ThrowIfNull(extra);
        var services = Services(null, null, extra);
        return services;
    }

    private ServiceProvider Services(int? userId, int? companyId, Action<IServiceCollection>? extra = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddErpMediator(FinanceApplication.Assembly);
        services.AddCoreInfrastructure(Database.ConnectionString, new LicenseOptions(Development: true));
        services.AddFinanceInfrastructure(Database.ConnectionString);
        services.AddSingleton<Application.Treasury.IPersonIdProtector>(new Api.PersonIdProtector(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider()));
        services.AddSingleton<ILicenseInfo>(new FakeLicense());
        services.AddSingleton<IPeriodLock>(new FakePeriodLock(ClosedDays));
        var context = new FakeContext { UserId = userId ?? Database.AdminId, CompanyId = companyId ?? Database.CompanyId };
        context.Permissions.UnionWith(Permissions);
        services.AddSingleton<ICurrentContext>(context);
        Configure(services);
        extra?.Invoke(services);
        return services.BuildServiceProvider();
    }

    /// <summary>Inregistrarile proprii ale clasei de test (de exemplu un port extern de test), adaugate dupa cele ale modulului.</summary>
    protected virtual void Configure(IServiceCollection services)
    {
    }
}
