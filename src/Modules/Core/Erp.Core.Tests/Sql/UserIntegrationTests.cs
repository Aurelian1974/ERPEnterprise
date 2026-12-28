using Dapper;
using Erp.Auth;
using Erp.Auth.Data;
using Erp.Core.Application;
using Erp.Core.Application.Employees;
using Erp.Core.Application.Users;
using Erp.Core.Contracts;
using Erp.Core.Infrastructure;
using Erp.Core.Infrastructure.Licensing;
using MediatR;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Core.Tests.Sql;

/// <summary>Baza ERP_IT_USERS: administratorul integrat (ADMIN la nivelul instalarii), o firma si un partener extern.</summary>
public sealed class UserDatabase(SqlServerFixture sql) : IAsyncLifetime
{
    public string ConnectionString { get; private set; } = string.Empty;

    public int AdminId { get; private set; }

    public int CompanyId { get; private set; }

    public int PartnerId { get; private set; }

    public int AdminRoleId { get; private set; }

    public int StandardRoleId { get; private set; }

    public async ValueTask InitializeAsync()
    {
        ConnectionString = await sql.CreateErpDatabaseAsync($"ERP_IT_USERS_{Guid.NewGuid():N}"[..21].ToUpperInvariant(), CancellationToken.None);
        await using var connection = new SqlConnection(ConnectionString);
        AdminId = await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.[User] (SubjectId, UserName, DisplayName, IsActive, IsSystem, CreatedBy)
            VALUES (NEWID(), N'administrator', N'Administrator', 1, 1, 1);
            DECLARE @Id int = SCOPE_IDENTITY();
            INSERT INTO core.UserRoleAssignment (UserId, RoleId, CompanyId, CreatedBy)
            SELECT @Id, r.Id, NULL, 1 FROM core.Role AS r WHERE r.Code = N'ADMIN';
            SELECT @Id;
            """);
        CompanyId = await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.Company (Code, Name, FiscalCode, VatPayer, VatOnCollection, TradeRegisterNo, Address, City, CountyCode, CountryCode,
                DefaultPrecisionPolicyId, IncludeInConsolidation, IsActive, CreatedBy)
            SELECT N'UFIRMA', N'Firma utilizatori', N'18547290', 1, 0, N'J40/1234/2015', N'Str. 1', N'București', N'B', 'RO', Id, 1, 1, 1
            FROM core.PrecisionPolicy WHERE Code = N'STANDARD';
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """);
        PartnerId = await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode,
                IsActive, CreatedBy)
            VALUES (N'AUDIT1', N'Cabinet Expert Audit SRL', 1, N'14399840', 0, 1, 1, N'Str. 2', N'Cluj-Napoca', N'CJ', 'RO', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """);
        AdminRoleId = await connection.ExecuteScalarAsync<int>("SELECT Id FROM core.Role WHERE Code = N'ADMIN'");
        StandardRoleId = await connection.ExecuteScalarAsync<int>("SELECT Id FROM core.Role WHERE Code = N'STANDARD'");
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>
/// Administrarea utilizatorilor pe SQL Server real (02.01, 3.4, 8 si 11): angajati legati de fisa, externi limitati in timp, roluri pe
/// firma, contul de autentificare (ids) creat si actualizat in aceeasi tranzactie, actiunile de securitate, ultimul administrator
/// (A22), licenta si jobul zilnic de dezactivare.
/// </summary>
[Trait("Category", "Integration")]
public sealed partial class UserIntegrationTests(UserDatabase database) : IClassFixture<UserDatabase>
{
    private readonly FakeLicense license = new();
    private readonly FakeBnrSource bnr = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<T> Send<T>(IRequest<T> request, int? userId = null, int? companyId = null)
    {
        using var provider = Services(userId, companyId);
        using var scope = provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ISender>().Send(request, Ct);
    }

    /// <summary>Un serviciu al Nucleului (de exemplu IItemCatalog), cu acelasi context ca Send.</summary>
    private async Task<T> Use<TService, T>(Func<TService, Task<T>> action) where TService : notnull
    {
        using var provider = Services(null, null);
        await using var scope = provider.CreateAsyncScope();
        var unit = scope.ServiceProvider.GetRequiredService<Erp.Core.Application.Abstractions.IUnitOfWork>();
        await unit.BeginAsync(Ct);
        var result = await action(scope.ServiceProvider.GetRequiredService<TService>());
        await unit.CommitAsync(Ct);
        return result;
    }

    /// <summary>La nivelul instalarii (X-Company-Id: 0): rolurile si drepturile pe toate firmele (revizia CFG-09).</summary>
    private Task<T> Install<T>(IRequest<T> request, int? userId = null) => Send(request, userId, 0);

    private ServiceProvider Services(int? userId, int? companyId)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddErpMediator(typeof(UserIntegrationTests).Assembly);
        services.AddCoreInfrastructure(database.ConnectionString, new LicenseOptions(Development: true));
        services.AddSingleton<ILicenseInfo>(license);
        services.AddSingleton<IPasswordHasher<UserAccount>>(new PasswordHasher<UserAccount>());
        services.AddScoped<IIdentityAccountAdmin, IdentityAccountAdmin>();
        services.AddSingleton<Erp.Core.Application.Partners.IPersonalDataProtector>(
            new Erp.Core.Api.PersonalDataProtector(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider()));
        var context = new FakeContext { UserId = userId ?? database.AdminId, CompanyId = companyId ?? database.CompanyId };
        context.Permissions.UnionWith([CorePermissions.UserManage, CorePermissions.RoleManage, CorePermissions.EmployeeView, CorePermissions.EmployeeManage,
            CorePermissions.ItemView, CorePermissions.ItemManage, CorePermissions.PartnerView, CorePermissions.PartnerManage,
            CorePermissions.ExchangeRateManageManual, CorePermissions.NomenclatureManage, CorePermissions.DimensionManage, CorePermissions.PrecisionManage,
            CorePermissions.AuditView, CorePermissions.CompanyView]);
        services.AddSingleton<ICurrentContext>(context);
        services.AddSingleton<Erp.Core.Application.Me.ICurrentUserProfile>(context);
        services.AddScoped<HandlerCalls>();
        services.AddSingleton<Erp.Core.Application.ExchangeRates.IBnrRatesSource>(bnr);
        return services.BuildServiceProvider();
    }

    private static string Unique(string prefix) => prefix + Guid.NewGuid().ToString("N")[..6];

    private async Task<int> NewEmployee(string firstName = "Maria", string lastName = "Ionescu", DateOnly? leaveDate = null)
    {
        var saved = await Send(new SaveEmployee(null, database.CompanyId, null, Unique("M"), firstName, lastName, "Vânzări", "Operator vânzări",
            $"{Unique("m")}@exemplu.ro", "0744 123 456", new DateOnly(2025, 2, 3), leaveDate, true, null));
        return saved.Id;
    }

    private SaveUser Employee(int employeeId, string? userName = null, IReadOnlyList<UserRoleInput>? roles = null) =>
        new(null, userName ?? Unique("maria."), 1, employeeId, null, null, null, null, null, null, null, null, null, null, "ro",
            database.CompanyId, true, null, roles);

    private SaveUser External(string? userName = null, string accessType = ExternalAccessTypes.Auditor, DateOnly? from = null, DateOnly? until = null) =>
        new(null, userName ?? Unique("elena."), 2, null, "Elena", "Constantin", $"{Unique("e")}@expertaudit.ro", "0722 987 654", accessType,
            database.PartnerId, database.AdminId, "Auditul situațiilor financiare 2026", from ?? Today, until ?? Today.AddDays(30), "ro", null, true,
            null);

    private static DateOnly Today => RomaniaTime.Today(TimeProvider.System);

    private async Task<T> Query<T>(string sql, object? parameters = null)
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        return await connection.QuerySingleAsync<T>(sql, parameters);
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.4")]
    public async Task An_exclusive_role_is_refused_next_to_any_other_role_in_either_order()
    {
        // „Deblocare an” (Fin 1.27) e un rol de sistem exclusiv; aici un rol propriu marcat la fel.
        var exclusive = await Install(new SaveRole(null, Unique("EXCL"), "Rol exclusiv", null, [], null));
        await Query<int>("UPDATE core.Role SET IsExclusive = 1 WHERE Id = @Id; SELECT 1;", new { exclusive.Id });
        var onCompany = (int roleId) => new UserRoleInput(roleId, database.CompanyId, null, null, null);

        // Utilizator nou: exclusiv singur, da; exclusiv plus alt rol, nu.
        var dedicated = await Send(Employee(await NewEmployee(), roles: [onCompany(exclusive.Id)]));
        var combined = await Assert.ThrowsAsync<ErpException>(async () =>
            await Send(Employee(await NewEmployee(), roles: [onCompany(exclusive.Id), onCompany(database.StandardRoleId)])));
        Assert.Equal("CORE_ROLE_EXCLUSIVE", combined.Code);

        // Ordinea nu conteaza: rolul obisnuit primul, cel exclusiv al doilea.
        var addExclusive = await Assert.ThrowsAsync<ErpException>(async () =>
            await Send(Employee(await NewEmployee(), roles: [onCompany(database.StandardRoleId), onCompany(exclusive.Id)])));
        Assert.Equal("CORE_ROLE_EXCLUSIVE", addExclusive.Code);
        Assert.NotEqual(0, dedicated.Id);
    }

    [Fact]
    public async Task Company_user_administrator_manages_only_users_and_roles_of_its_companies()
    {
        // Un administrator de utilizatori doar pe firma A (rol propriu cu Core.User.Manage) si o a doua firma, B.
        var permissionId = await Query<int>("SELECT Id FROM core.Permission WHERE Code = N'Core.User.Manage'");
        var role = await Install(new SaveRole(null, Unique("UADM"), "Administrator utilizatori firmă", null, [permissionId], null));
        var otherCompany = await Query<int>("""
            INSERT INTO core.Company (Code, Name, FiscalCode, VatPayer, VatOnCollection, TradeRegisterNo, Address, City, CountyCode, CountryCode,
                DefaultPrecisionPolicyId, IncludeInConsolidation, IsActive, CreatedBy)
            SELECT N'UFIRMB' + LEFT(CONVERT(nvarchar(36), NEWID()), 4), N'Altă firmă', CONVERT(nvarchar(20), ABS(CHECKSUM(NEWID())) % 90000000 + 10000000), 1, 0, N'J40/1234/2015',
                N'Str. 1', N'București', N'B', 'RO', Id, 1, 1, 1
            FROM core.PrecisionPolicy WHERE Code = N'STANDARD';
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """);
        var actor = await Send(Employee(await NewEmployee(), roles: [new UserRoleInput(role.Id, database.CompanyId, null, null, null)]));
        var onCompany = new UserRoleInput(database.StandardRoleId, database.CompanyId, null, null, null);

        async Task OutOfScope<T>(IRequest<T> request)
        {
            var error = await Assert.ThrowsAsync<ErpException>(() => Send(request, actor.Id));
            Assert.Equal("CORE_USER_OUT_OF_SCOPE", error.Code);
        }

        // Nu acorda roluri pe alta firma si nici rolul Administrator pe instalare (s-ar putea autentifica cu parola temporara a contului nou).
        await OutOfScope(Employee(await NewEmployee(), roles: [new UserRoleInput(database.StandardRoleId, otherCompany, null, null, null)]));
        await OutOfScope(Employee(await NewEmployee(), roles: [new UserRoleInput(database.AdminRoleId, null, null, null, null)]));
        // Nu preia contul administratorului instalarii.
        await OutOfScope(new ResetUserPassword(database.AdminId));
        await OutOfScope(new ResetUserTwoFactor(database.AdminId));

        // Pe firma lui, da.
        var colleague = await Send(Employee(await NewEmployee(), roles: [onCompany]), actor.Id);
        Assert.NotNull(colleague.TemporaryPassword);
        Assert.False(string.IsNullOrEmpty((await Send(new ResetUserPassword(colleague.Id), actor.Id)).TemporaryPassword));

        // Un coleg care primeste si un rol pe firma B iese din aria lui.
        var detail = await Send(new GetUser(colleague.Id));
        var widened = await Send(Employee(detail.EmployeeId!.Value, detail.UserName,
            [onCompany, new UserRoleInput(database.StandardRoleId, otherCompany, null, null, null)]) with { Id = colleague.Id, RowVersion = detail.RowVersion });
        await OutOfScope(new ResetUserPassword(colleague.Id));
        Assert.NotNull(widened);

        // Vede doar aria lui: nu pe administratorul instalarii si nici colegul cu rol pe B; listele fisei au doar firma A, fara instalare.
        var visible = await Send(new SearchUsers(PageSize: 200), actor.Id);
        Assert.DoesNotContain(visible.Items, u => u.Id == database.AdminId || u.Id == colleague.Id);
        Assert.Contains(visible.Items, u => u.Id == actor.Id);
        await OutOfScope(new GetUser(database.AdminId));
        await OutOfScope(new GetUserHistory(colleague.Id));
        Assert.Equal(actor.Id, (await Send(new GetUser(actor.Id), actor.Id)).Id);
        var lookups = await Send(new GetUserLookups(), actor.Id);
        Assert.Equal([database.CompanyId], lookups.Companies.Select(c => c.Id));
        Assert.False(lookups.CanAssignInstallation);
        Assert.True((await Send(new GetUserLookups())).CanAssignInstallation);
        Assert.Contains((await Send(new SearchUsers(PageSize: 200))).Items, u => u.Id == colleague.Id);
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.4")]
    public async Task Employee_manager_of_one_company_sees_and_saves_only_employees_of_that_company()
    {
        // Un utilizator cu Core.Employee.View / Manage doar pe firma A si o a doua firma, B, cu un angajat.
        var permissions = await Query<int>("SELECT Id FROM core.Permission WHERE Code = N'Core.Employee.View'");
        var manage = await Query<int>("SELECT Id FROM core.Permission WHERE Code = N'Core.Employee.Manage'");
        var role = await Install(new SaveRole(null, Unique("EADM"), "Personal firmă", null, [permissions, manage], null));
        var otherCompany = await Query<int>("""
            INSERT INTO core.Company (Code, Name, FiscalCode, VatPayer, VatOnCollection, TradeRegisterNo, Address, City, CountyCode, CountryCode,
                DefaultPrecisionPolicyId, IncludeInConsolidation, IsActive, CreatedBy)
            SELECT N'EFIRMB' + LEFT(CONVERT(nvarchar(36), NEWID()), 4), N'Altă firmă', CONVERT(nvarchar(20), ABS(CHECKSUM(NEWID())) % 90000000 + 10000000), 1, 0, N'J40/1234/2015',
                N'Str. 1', N'București', N'B', 'RO', Id, 1, 1, 1
            FROM core.PrecisionPolicy WHERE Code = N'STANDARD';
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """);
        var actor = await Send(Employee(await NewEmployee(), roles: [new UserRoleInput(role.Id, database.CompanyId, null, null, null)]));
        var onB = await Send(new SaveEmployee(null, otherCompany, null, Unique("B"), "Ion", "Popa", null, null, null, null, null, null, true, null));

        async Task OutOfScope<T>(IRequest<T> request, string code)
        {
            var error = await Assert.ThrowsAsync<ErpException>(() => Send(request, actor.Id));
            Assert.Equal(code, error.Code);
        }

        // Citirile: angajatul firmei B nu apare si nu se poate deschide; listele au doar firma A.
        var page = await Send(new SearchEmployees(PageSize: 200), actor.Id);
        Assert.DoesNotContain(page.Items, e => e.CompanyId == otherCompany);
        Assert.Contains((await Send(new SearchEmployees(PageSize: 200))).Items, e => e.Id == onB.Id);
        await OutOfScope(new GetEmployee(onB.Id), "CORE_ENTITY_NOT_FOUND");
        await OutOfScope(new GetEmployeeHistory(onB.Id), "CORE_ENTITY_NOT_FOUND");
        Assert.Equal([database.CompanyId], (await Send(new GetEmployeeLookups(), actor.Id)).Companies.Select(c => c.Id));

        // Salvarea: nu creeaza pe B si nu muta un angajat de pe A pe B.
        await OutOfScope(new SaveEmployee(null, otherCompany, null, Unique("B"), "Ana", "Pop", null, null, null, null, null, null, true, null),
            "CORE_COMPANY_OUT_OF_SCOPE");
        var mine = await Send(new SaveEmployee(null, database.CompanyId, null, Unique("A"), "Ana", "Pop", null, null, null, null, null, null, true, null),
            actor.Id);
        var detail = await Send(new GetEmployee(mine.Id), actor.Id);
        await OutOfScope(new SaveEmployee(mine.Id, otherCompany, null, detail.EmployeeNo, "Ana", "Pop", null, null, null, null, null, null, true,
            detail.RowVersion), "CORE_COMPANY_OUT_OF_SCOPE");

        // Emailul contului unui utilizator din afara ariei lui (rol si pe B) nu se schimba prin fisa angajatului.
        var linkedEmployee = await NewEmployee();
        await Send(Employee(linkedEmployee, roles: [new UserRoleInput(database.StandardRoleId, database.CompanyId, null, null, null),
            new UserRoleInput(database.StandardRoleId, otherCompany, null, null, null)]));
        var linked = await Send(new GetEmployee(linkedEmployee), actor.Id);
        await OutOfScope(new SaveEmployee(linked.Id, linked.CompanyId, null, linked.EmployeeNo, linked.FirstName, linked.LastName, null, null,
            $"{Unique("x")}@exemplu.ro", null, null, null, true, linked.RowVersion), "CORE_USER_OUT_OF_SCOPE");
        // Fara schimbarea emailului, fisa se salveaza.
        await Send(new SaveEmployee(linked.Id, linked.CompanyId, null, linked.EmployeeNo, linked.FirstName, linked.LastName, "Logistică", null,
            linked.WorkEmail, null, null, null, true, linked.RowVersion), actor.Id);
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.4")]
    public async Task Employee_user_takes_name_from_employee_gets_temporary_password_and_one_account_per_employee()
    {
        var employeeId = await NewEmployee("Maria", "Ionescu");
        var created = await Send(Employee(employeeId, "Maria.Ionescu.T1"));

        Assert.NotNull(created.TemporaryPassword);
        Assert.Equal(TemporaryPassword.Length, created.TemporaryPassword!.Length);
        var detail = await Send(new GetUser(created.Id));
        Assert.Equal(("maria.ionescu.t1", "Maria Ionescu", true, employeeId), (detail.UserName, detail.DisplayName, detail.IsEmployee, detail.EmployeeId));
        Assert.True(detail.HasAccount);
        Assert.True(detail.MustChangePassword);
        Assert.True(detail.TwoFactorRequired);

        // Parola temporara e cea salvata in ids (hash Identity), iar contul se poate autentifica.
        var hash = await Query<string>("SELECT PasswordHash FROM ids.UserAccount WHERE UserName = N'maria.ionescu.t1'");
        Assert.Equal(PasswordVerificationResult.Success,
            new PasswordHasher<UserAccount>().VerifyHashedPassword(new UserAccount(), hash, created.TemporaryPassword));
        Assert.True(await Query<bool>("SELECT CanSignIn FROM core.v_UserLoginStatus WHERE UserId = @Id", new { created.Id }));

        var linked = await Assert.ThrowsAsync<ErpException>(() => Send(Employee(employeeId)));
        Assert.Equal("CORE_EMPLOYEE_ALREADY_LINKED", linked.Code);

        var duplicate = await Assert.ThrowsAsync<ErpException>(async () => await Send(Employee(await NewEmployee(), "MARIA.IONESCU.T1")));
        Assert.Equal("CORE_USER_DUPLICATE_USERNAME", duplicate.Code);

        var page = await Send(new SearchUsers(Search: "maria ion", Kind: 1));
        Assert.Contains(page.Items, i => i.Id == created.Id && i.TwoFactorEnabled == false);
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.4")]
    public async Task External_user_needs_reason_sponsor_and_limited_validity_and_requires_two_factor()
    {
        var incomplete = await Assert.ThrowsAsync<ErpValidationException>(() => Send(External() with { AccessReason = null, SponsorUserId = null }));
        Assert.Contains("AccessReason", incomplete.Errors.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("SponsorUserId", incomplete.Errors.Keys, StringComparer.OrdinalIgnoreCase);

        var tooLong = await Assert.ThrowsAsync<ErpValidationException>(() => Send(External(until: Today.AddMonths(13))));
        Assert.Contains("validUntil", tooLong.Errors.Keys);

        var created = await Send(External());
        var detail = await Send(new GetUser(created.Id));
        Assert.Equal((false, ExternalAccessTypes.Auditor, database.PartnerId, database.AdminId, "Elena Constantin"),
            (detail.IsEmployee, detail.ExternalAccessType, detail.ExternalPartnerId, detail.SponsorUserId, detail.DisplayName));
        Assert.True(detail.TwoFactorRequired);

        var expiring = await Send(new SearchUsers(Filter: 2));
        Assert.Contains(expiring.Items, i => i.Id == created.Id);
        Assert.True(expiring.Counters.ExpiringCount >= 1);
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.4")]
    public async Task Technical_account_has_no_password_and_cannot_get_one()
    {
        var created = await Send(External(accessType: ExternalAccessTypes.Technical) with { Email = null });
        Assert.Null(created.TemporaryPassword);
        Assert.False(await Query<bool>("SELECT HasPassword FROM ids.v_UserAccountSecurity AS s JOIN core.[User] AS u ON u.SubjectId = s.SubjectId WHERE u.Id = @Id",
            new { created.Id }));

        var reset = await Assert.ThrowsAsync<ErpException>(() => Send(new ResetUserPassword(created.Id)));
        Assert.Equal("CORE_USER_TECHNICAL_ACCOUNT", reset.Code);
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.4")]
    public async Task Roles_are_per_company_installation_scope_only_for_admin_and_admin_requires_two_factor()
    {
        var created = await Send(Employee(await NewEmployee(), roles: [new UserRoleInput(database.StandardRoleId, database.CompanyId)]));
        var detail = await Send(new GetUser(created.Id));
        Assert.Equal((database.StandardRoleId, (int?)database.CompanyId), (Assert.Single(detail.Roles).RoleId, detail.Roles[0].CompanyId));
        Assert.True(detail.TwoFactorRequired);

        var invalid = await Assert.ThrowsAsync<ErpException>(() => Send(UpdateOf(detail) with { Roles = [new UserRoleInput(database.StandardRoleId, null)] }));
        Assert.Equal("CORE_ROLE_SCOPE_INVALID", invalid.Code);

        await Send(UpdateOf(detail) with { Roles = [new UserRoleInput(database.AdminRoleId, null), new UserRoleInput(database.StandardRoleId, database.CompanyId)] });
        detail = await Send(new GetUser(created.Id));
        Assert.Equal(2, detail.Roles.Count);
        Assert.True(detail.TwoFactorRequired);

        // Separarea drepturilor: utilizatorul nu-si schimba singur rolurile.
        var self = await Assert.ThrowsAsync<ErpException>(() => Send(UpdateOf(detail) with { Roles = [] }, userId: created.Id));
        Assert.Equal("CORE_USER_SELF_ROLES", self.Code);
    }

    [Fact]
    [Trait("Criteriu", "02.01-A22")]
    public async Task Last_active_installation_administrator_cannot_be_deactivated_or_lose_the_role()
    {
        var other = await Send(Employee(await NewEmployee()));
        var admin = await Send(new GetUser(database.AdminId));

        // Un utilizator fara rol pe instalare nu ajunge la administratorul instalarii (aria administratorului, ADM-02): refuzul vine inaintea
        // regulii „ultimul administrator” (pastrata in SQL ca a doua aparare). Inainte, ramura depindea de cati administratori lasasera
        // celelalte teste si picea in functie de ordine.
        var deactivate = await Assert.ThrowsAsync<ErpException>(() => Send(UpdateOf(admin) with { IsActive = false }, userId: other.Id));
        Assert.Equal("CORE_USER_OUT_OF_SCOPE", deactivate.Code);
        var removeRole = await Assert.ThrowsAsync<ErpException>(() => Send(UpdateOf(admin) with { Roles = [] }, userId: other.Id));
        Assert.Equal("CORE_USER_OUT_OF_SCOPE", removeRole.Code);

        var selfDeactivate = await Assert.ThrowsAsync<ErpValidationException>(() => Send(UpdateOf(admin) with { IsActive = false }));
        Assert.Contains("isActive", selfDeactivate.Errors.Keys);

        var system = await Assert.ThrowsAsync<ErpException>(() => Send(UpdateOf(admin) with { UserName = "admin2" }));
        Assert.Equal("CORE_SYSTEM_USER_PROTECTED", system.Code);
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.4")]
    public async Task Deactivation_closes_sessions_blocks_sign_in_and_publishes_the_event()
    {
        var created = await Send(Employee(await NewEmployee()));
        var subjectId = await Query<Guid>("SELECT SubjectId FROM core.[User] WHERE Id = @Id", new { created.Id });
        await CreateSession(subjectId);
        var stamp = await Query<string>("SELECT SecurityStamp FROM ids.UserAccount WHERE SubjectId = @subjectId", new { subjectId });

        var detail = await Send(new GetUser(created.Id));
        Assert.Equal(1, detail.ActiveSessions);
        Assert.Single(await Send(new GetUserSessions(created.Id)));

        await Send(UpdateOf(detail) with { IsActive = false });

        Assert.False(await Query<bool>("SELECT CanSignIn FROM core.v_UserLoginStatus WHERE UserId = @Id", new { created.Id }));
        Assert.Equal(0, await Query<int>("SELECT ActiveSessions FROM ids.v_UserAccountSecurity WHERE SubjectId = @subjectId", new { subjectId }));
        Assert.NotEqual(stamp, await Query<string>("SELECT SecurityStamp FROM ids.UserAccount WHERE SubjectId = @subjectId", new { subjectId }));
        Assert.Equal(1, await Query<int>("""
            SELECT COUNT(*) FROM core.Outbox
            WHERE EventType = N'Erp.Core.Contracts.UtilizatorDezactivat' AND JSON_VALUE(Payload, '$.userId') = @Id
            """, new { Id = created.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) }));
        Assert.Contains(await Send(new GetUserHistory(created.Id)), h => h.Action == "Core.User.Save");
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.4")]
    public async Task Security_actions_reset_password_unlock_reset_two_factor_and_revoke_sessions()
    {
        var created = await Send(Employee(await NewEmployee()));
        var subjectId = await Query<Guid>("SELECT SubjectId FROM core.[User] WHERE Id = @Id", new { created.Id });
        await using (var connection = new SqlConnection(database.ConnectionString))
        {
            await connection.ExecuteAsync("""
                UPDATE ids.UserAccount
                SET LockoutEndAt = DATEADD(MINUTE, 30, SYSUTCDATETIME()), AccessFailedCount = 5, TwoFactorEnabled = 1,
                    AuthenticatorKeyEncrypted = 0x01, MustChangePassword = 0
                WHERE SubjectId = @subjectId;
                """, new { subjectId });
        }

        await CreateSession(subjectId);
        var locked = await Send(new GetUser(created.Id));
        Assert.NotNull(locked.LockedUntil);

        Assert.True(await Send(new UnlockUser(created.Id)));
        Assert.Null((await Send(new GetUser(created.Id))).LockedUntil);
        Assert.Equal(1, (await Send(new GetUser(created.Id))).ActiveSessions);

        Assert.True(await Send(new ResetUserTwoFactor(created.Id)));
        var afterTwoFactor = await Send(new GetUser(created.Id));
        Assert.False(afterTwoFactor.TwoFactorEnabled);
        Assert.Equal(0, afterTwoFactor.ActiveSessions);

        var reset = await Send(new ResetUserPassword(created.Id));
        Assert.True((await Send(new GetUser(created.Id))).MustChangePassword);
        var hash = await Query<string>("SELECT PasswordHash FROM ids.UserAccount WHERE SubjectId = @subjectId", new { subjectId });
        Assert.Equal(PasswordVerificationResult.Success, new PasswordHasher<UserAccount>().VerifyHashedPassword(new UserAccount(), hash, reset.TemporaryPassword));

        var first = await CreateSession(subjectId);
        var second = await CreateSession(subjectId);
        Assert.True(await Send(new RevokeUserSessions(created.Id, first)));
        Assert.Equal(second, Assert.Single(await Send(new GetUserSessions(created.Id))).SessionId);
        Assert.True(await Send(new RevokeUserSessions(created.Id, null)));
        Assert.Empty(await Send(new GetUserSessions(created.Id)));

        var actions = (await Send(new GetUserHistory(created.Id))).Select(h => h.Action).ToList();
        Assert.Contains("Core.User.ResetPassword", actions);
        Assert.Contains("Core.User.Unlock", actions);
        Assert.Contains("Core.User.ResetTwoFactor", actions);
        Assert.Contains("Core.User.RevokeSessions", actions);
        Assert.DoesNotContain(await Query<string>("SELECT STRING_AGG(Changes, N'|') FROM core.AuditEntry WHERE EntityType = N'Core.User' AND EntityId = @Id",
            new { created.Id }), reset.TemporaryPassword, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.4")]
    public async Task License_limit_counts_active_non_system_users()
    {
        var active = await Query<int>("SELECT COUNT(*) FROM core.[User] WHERE IsActive = 1 AND IsSystem = 0");
        license.Limits["users"] = active;
        var refused = await Assert.ThrowsAsync<ErpException>(async () => await Send(Employee(await NewEmployee())));
        Assert.Equal("CORE_USER_LICENSE_LIMIT", refused.Code);

        license.Limits["users"] = active + 1;
        var created = await Send(Employee(await NewEmployee()));
        Assert.True(created.Id > 0);
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.4")]
    public async Task Employee_changes_flow_to_the_linked_user_and_leave_date_stops_access_then_the_job_deactivates()
    {
        var employeeId = await NewEmployee("Radu", "Dobre");
        var created = await Send(Employee(employeeId));
        var employee = await Send(new GetEmployee(employeeId));
        Assert.Equal(created.Id, employee.UserId);

        var newEmail = $"{Unique("radu")}@exemplu.ro";
        await Send(new SaveEmployee(employeeId, employee.CompanyId, null, employee.EmployeeNo, "Radu", "Dobrescu", employee.Department,
            employee.JobTitle, newEmail, employee.Phone, employee.HireDate, RomaniaTime.Today(TimeProvider.System), true, employee.RowVersion));

        var user = await Send(new GetUser(created.Id));
        Assert.Equal(("Radu Dobrescu", newEmail), (user.DisplayName, user.Email));
        Assert.Equal(newEmail, await Query<string>("SELECT a.Email FROM ids.UserAccount AS a JOIN core.[User] AS u ON u.SubjectId = a.SubjectId WHERE u.Id = @Id",
            new { created.Id }));
        Assert.False(await Query<bool>("SELECT CanSignIn FROM core.v_UserLoginStatus WHERE UserId = @Id", new { created.Id }));

        // Autorul e cel primit, nu unul scris in procedura: altul decat utilizatorul „system” (NET-23).
        var author = (await Send(Employee(await NewEmployee()))).Id;
        await using var connection = new SqlConnection(database.ConnectionString);
        var deactivated = (await connection.QueryAsync<(int Id, Guid SubjectId, string Reason)>("core.usp_User_DeactivateExpired",
            new { Today = Today.ToDateTime(TimeOnly.MinValue), CorrelationId = Guid.NewGuid(), UserId = author }, commandType: System.Data.CommandType.StoredProcedure)).ToList();
        Assert.Contains(deactivated, d => d.Id == created.Id && d.Reason == "EmployeeLeft");
        Assert.False(await Query<bool>("SELECT IsActive FROM core.[User] WHERE Id = @Id", new { created.Id }));
        Assert.Contains(await Send(new GetUserHistory(created.Id)), h => h.Action == "Core.User.DeactivateExpired");
        Assert.Equal(author, await Query<int>("SELECT ModifiedBy FROM core.[User] WHERE Id = @Id", new { created.Id }));
        Assert.Equal(author, await Query<int>(
            "SELECT UserId FROM core.AuditEntry WHERE EntityType = N'Core.User' AND EntityId = @Id AND Action = N'Core.User.DeactivateExpired'", new { created.Id }));
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.4")]
    public async Task Employee_number_is_unique_per_company_ignoring_case()
    {
        var number = Unique("MRC");
        await Send(new SaveEmployee(null, database.CompanyId, null, number, "Ion", "Popescu", null, null, null, null, null, null, true, null));
        var duplicate = await Assert.ThrowsAsync<ErpException>(() =>
            Send(new SaveEmployee(null, database.CompanyId, null, number.ToLowerInvariant(), "Ion", "Pop", null, null, null, null, null, null, true, null)));
        Assert.Equal("CORE_DUPLICATE_CODE", duplicate.Code);

        var found = await Send(new SearchEmployees(Search: "popescu ion"));
        Assert.Contains(found.Items, e => e.EmployeeNo == number);
    }

    [Fact]
    [Trait("Criteriu", "02.01-11.2")]
    public async Task Notification_preferences_are_saved_with_the_user_and_critical_types_stay_in_the_application()
    {
        var created = await Send(Employee(await NewEmployee()));
        var detail = await Send(new GetUser(created.Id));
        Assert.All(detail.NotificationPreferences, p => Assert.True(p.IsDefault));

        var critical = await Assert.ThrowsAsync<ErpValidationException>(() => Send(UpdateOf(detail) with
        {
            NotificationPreferences = [new NotificationPreferenceInput(NotificationTypes.AccountLocked, false, true, EmailModes.Immediate)],
        }));
        Assert.Contains($"notificationPreferences.{NotificationTypes.AccountLocked}", critical.Errors.Keys);

        await Send(UpdateOf(detail) with
        {
            NotificationPreferences = [new NotificationPreferenceInput(NotificationTypes.ImportCompleted, true, true, EmailModes.Immediate)],
        });
        detail = await Send(new GetUser(created.Id));
        var import = Assert.Single(detail.NotificationPreferences, p => p.Code == NotificationTypes.ImportCompleted);
        Assert.Equal((true, EmailModes.Immediate, false), (import.Email, import.EmailMode, import.IsDefault));

        // O salvare fara preferinte (null) le lasa neschimbate.
        await Send(UpdateOf(detail) with { Phone = null });
        Assert.False(Assert.Single((await Send(new GetUser(created.Id))).NotificationPreferences, p => p.Code == NotificationTypes.ImportCompleted).IsDefault);
        Assert.Contains(await Send(new GetUserLookups()).ContinueWith(t => t.Result.NotificationTypes), t => t.Code == NotificationTypes.OutboxFailed && t.Critical);
    }

    [Fact]
    [Trait("Criteriu", "02.01-8")]
    public async Task Roles_and_all_company_overrides_are_managed_only_at_installation_level()
    {
        // Cu Core.Role.Manage doar pe o firma: rolurile (comune tuturor firmelor) si exceptiile pe toate firmele sunt refuzate.
        var create = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveRole(null, Unique("FIRMA"), "Rol de firmă", null, [], null)));
        Assert.Equal(ErpErrorKind.Forbidden, create.Kind);
        var catalog = await Assert.ThrowsAsync<ErpException>(() => Send(new GetRoleMatrix()));
        Assert.Equal(ErpErrorKind.Forbidden, catalog.Kind);

        var user = await Send(Employee(await NewEmployee(), roles: []));
        var allCompanies = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveUserPermissionOverrides(user.Id, null, [])));
        Assert.Equal(ErpErrorKind.Forbidden, allCompanies.Kind);
        var otherCompany = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveUserPermissionOverrides(user.Id, database.CompanyId + 100_000, [])));
        Assert.Equal(ErpErrorKind.Forbidden, otherCompany.Kind);

        // Pe firma curenta, exceptiile si matricea firmei raman permise.
        await Send(new SaveUserPermissionOverrides(user.Id, database.CompanyId, []));
        Assert.NotEmpty((await Send(new GetRoleMatrix(database.CompanyId))).Roles);
    }

    [Fact]
    [Trait("Criteriu", "02.01-8")]
    public async Task Role_save_replaces_permissions_and_system_roles_are_protected()
    {
        var code = Unique("OPV");
        var saved = await Install(new SaveRole(null, code, "Operatori vânzări", null,
            [await PermissionId(CorePermissions.PartnerView), await PermissionId(CorePermissions.ItemView)], null));
        var role = (await Install(new GetRoleMatrix())).Roles.Single(r => r.Id == saved.Id);
        Assert.Equal(new[] { await PermissionId(CorePermissions.PartnerView), await PermissionId(CorePermissions.ItemView) }.Order(), role.PermissionIds);

        var updated = await Install(new SaveRole(saved.Id, code, "Operatori vânzări", "Facturare",
            [await PermissionId(CorePermissions.PartnerView), await PermissionId(CorePermissions.PartnerManage)], saved.RowVersion));
        role = (await Install(new GetRoleMatrix())).Roles.Single(r => r.Id == saved.Id);
        Assert.Equal(new[] { await PermissionId(CorePermissions.PartnerView), await PermissionId(CorePermissions.PartnerManage) }.Order(), role.PermissionIds);
        Assert.Equal("Facturare", role.Description);

        var stale = await Assert.ThrowsAsync<ErpException>(() => Install(new SaveRole(saved.Id, code, "Alt nume", null, [], saved.RowVersion)));
        Assert.Equal(CoreErrorCodes.ConcurrencyConflict, stale.Code);
        var duplicate = await Assert.ThrowsAsync<ErpException>(() => Install(new SaveRole(null, code.ToLowerInvariant(), "Dublură", null, [], null)));
        Assert.Equal("CORE_DUPLICATE_CODE", duplicate.Code);

        var matrix = await Install(new GetRoleMatrix());
        var admin = matrix.Roles.Single(r => r.Code == "ADMIN");
        Assert.True(admin.HasAllPermissions);
        var adminChange = await Assert.ThrowsAsync<ErpException>(() => Install(new SaveRole(admin.Id, "ADMIN", admin.Name, null, [], admin.RowVersion)));
        Assert.Equal("CORE_ROLE_PROTECTED", adminChange.Code);
        var standard = matrix.Roles.Single(r => r.Code == "STANDARD");
        var codeChange = await Assert.ThrowsAsync<ErpException>(() =>
            Install(new SaveRole(standard.Id, "STANDARD2", standard.Name, null, standard.PermissionIds, standard.RowVersion)));
        Assert.Equal("CORE_ROLE_PROTECTED", codeChange.Code);
        var systemDelete = await Assert.ThrowsAsync<ErpException>(() => Install(new DeleteRole(standard.Id, standard.RowVersion)));
        Assert.Equal("CORE_ROLE_PROTECTED", systemDelete.Code);

        var user = await Send(Employee(await NewEmployee(), roles: [new UserRoleInput(saved.Id, database.CompanyId)]));
        var inUse = await Assert.ThrowsAsync<ErpException>(() => Install(new DeleteRole(saved.Id, updated.RowVersion)));
        Assert.Equal("CORE_ENTITY_IN_USE", inUse.Code);
        Assert.Equal(1, (await Send(new GetRoleMatrix(database.CompanyId))).Roles.Single(r => r.Id == saved.Id).UserCount);

        await Send(UpdateOf(await Send(new GetUser(user.Id))) with { Roles = [] });
        Assert.True(await Install(new DeleteRole(saved.Id, updated.RowVersion)));
        Assert.DoesNotContain((await Install(new GetRoleMatrix())).Roles, r => r.Id == saved.Id);
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.4")]
    public async Task Permission_overrides_add_and_revoke_rights_on_top_of_roles_and_revocation_wins()
    {
        var role = await Install(new SaveRole(null, Unique("GEST"), "Gestionari", null,
            [await PermissionId(CorePermissions.PartnerView), await PermissionId(CorePermissions.ItemView)], null));
        var user = await Send(Employee(await NewEmployee(), roles: [new UserRoleInput(role.Id, database.CompanyId)]));
        Assert.Equal([CorePermissions.ItemView, CorePermissions.PartnerView], await Effective(user.Id));

        var noReason = await Assert.ThrowsAsync<ErpValidationException>(async () => await Send(new SaveUserPermissionOverrides(user.Id, database.CompanyId,
            [new PermissionOverrideInput(await PermissionId(CorePermissions.PartnerManage), "G", " ")])));
        Assert.Contains(noReason.Errors.Values.SelectMany(v => v), m => m.Contains("Motivul", StringComparison.Ordinal));

        // Pe firma: Parteneri › modificare adaugat, Articole › vizualizare revocat.
        await Send(new SaveUserPermissionOverrides(user.Id, database.CompanyId,
        [
            new PermissionOverrideInput(await PermissionId(CorePermissions.PartnerManage), "G", "Înlocuiește colega în concediu"),
            new PermissionOverrideInput(await PermissionId(CorePermissions.ItemView), "R", null),
        ]));
        Assert.Equal([CorePermissions.PartnerManage, CorePermissions.PartnerView], await Effective(user.Id));

        // Pe toate firmele: revocarea castiga si asupra rolului; un drept adaugat se aplica pe orice firma.
        await Install(new SaveUserPermissionOverrides(user.Id, null,
        [
            new PermissionOverrideInput(await PermissionId(CorePermissions.PartnerView), "R", "Fără acces la parteneri"),
            new PermissionOverrideInput(await PermissionId(CorePermissions.CompanyView), "G", "Vede datele firmei"),
        ]));
        Assert.Equal([CorePermissions.CompanyView, CorePermissions.PartnerManage], await Effective(user.Id));

        var matrix = await Send(new GetRoleMatrix(database.CompanyId));
        var mine = matrix.Overrides.Where(o => o.UserId == user.Id).ToList();
        Assert.Equal(4, mine.Count);
        Assert.Equal(2, mine.Count(o => o.CompanyId is null));
        Assert.Contains(matrix.Users, u => u.Id == user.Id && u.RoleIds.SequenceEqual([role.Id]));
        Assert.Equal(2, (await Install(new GetRoleMatrix())).Overrides.Count(o => o.UserId == user.Id));

        // Lista goala pe firma sterge doar exceptiile firmei; cele pentru toate firmele raman.
        await Send(new SaveUserPermissionOverrides(user.Id, database.CompanyId, []));
        Assert.Equal([CorePermissions.CompanyView, CorePermissions.ItemView], await Effective(user.Id));

        var self = await Assert.ThrowsAsync<ErpException>(() => Install(new SaveUserPermissionOverrides(user.Id, null, []), user.Id));
        Assert.Equal("CORE_USER_SELF_ROLES", self.Code);
        var admin = await Assert.ThrowsAsync<ErpException>(async () => await Install(new SaveUserPermissionOverrides(database.AdminId, null,
            [new PermissionOverrideInput(await PermissionId(CorePermissions.PartnerView), "R", null)]), user.Id));
        Assert.Equal("CORE_PERMISSION_OVERRIDE_INVALID", admin.Code);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.AuditEntry WHERE EntityType = N'Core.User' AND EntityId = @Id AND Action = N'Core.User.PermissionOverride' AND Changes LIKE N'%concediu%'",
            new { user.Id }));
    }

    private async Task<int> PermissionId(string code) => await Query<int>("SELECT Id FROM core.Permission WHERE Code = @code", new { code });

    /// <summary>Drepturile efective calculate la autentificare (core.usp_User_GetPermissions) pe firma de test, sortate.</summary>
    private async Task<string[]> Effective(int userId)
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        var subjectId = await connection.ExecuteScalarAsync<Guid>("SELECT SubjectId FROM core.[User] WHERE Id = @userId", new { userId });
        await using var grid = await connection.QueryMultipleAsync("core.usp_User_GetPermissions", new { SubjectId = subjectId, database.CompanyId },
            commandType: System.Data.CommandType.StoredProcedure);
        Assert.NotNull(await grid.ReadSingleOrDefaultAsync());
        // Notificarile proprii sunt implicite oricarui utilizator cu un rol pe firma (nu se acorda prin roluri): nu intra in comparatiile pe roluri si exceptii.
        return [.. (await grid.ReadAsync<string>()).Where(p => p != CorePermissions.NotificationManageOwn && p != CorePermissions.ReportViewManageOwn && p != CorePermissions.ApproverSubstituteManageOwn).Order(StringComparer.Ordinal)];
    }

    private static SaveUser UpdateOf(UserDetailDto d) =>
        new(d.Id, d.UserName, (byte)(d.IsSystem ? 3 : d.IsEmployee ? 1 : 2), d.EmployeeId, d.FirstName, d.LastName, d.Email, d.Phone, d.ExternalAccessType, d.ExternalPartnerId,
            d.SponsorUserId, d.AccessReason, d.ValidFrom, d.ValidUntil, d.Language, d.LastCompanyId, d.IsActive, d.RowVersion);

    private async Task<Guid> CreateSession(Guid subjectId)
    {
        var sessionId = Guid.NewGuid();
        await using var connection = new SqlConnection(database.ConnectionString);
        await connection.ExecuteAsync("""
            INSERT INTO ids.UserSession (SessionId, UserAccountId, IpAddress, UserAgent)
            SELECT @sessionId, Id, '10.0.0.1', N'Test' FROM ids.UserAccount WHERE SubjectId = @subjectId;
            """, new { sessionId, subjectId });
        return sessionId;
    }
}
