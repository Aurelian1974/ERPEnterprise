using Erp.Core.Contracts;
using Erp.Finance.Application.Treasury;
using Erp.Finance.Contracts.Treasury;
using Erp.Finance.Domain.Treasury;

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// Conturile de trezorerie pe SQL Server real (02.02, F1 3.1, 3.2, 8; macheta f1-01), pe baza case sensitive creata pe un server case
/// insensitive (F1-A16): cod unic pe firma, referinte ale firmei, casieri, concurenta, catalogul livrat.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class TreasuryAccountIntegrationTests(FinanceDatabase database) : FinanceTestBase(database), IClassFixture<FinanceDatabase>
{
    private SaveTreasuryAccount Cash(string code, int? branchId = null, IReadOnlyList<TreasuryCashierInput>? cashiers = null) =>
        new(null, TreasuryAccountKind.Cash, code, "Casa " + code, branchId ?? Database.HeadOfficeId, "RON", null, null, Database.CashierId, null, null,
            null, "40000", CashCloseMode.AutomaticAtMidnight, new DateOnly(2026, 1, 1), true, cashiers, null);

    [Fact]
    [Trait("Criteriu", "02.02-F1-3.1")]
    public async Task A_cash_account_belongs_to_the_company_a_branch_or_a_location()
    {
        // Firma fara punct de lucru: casa se creeaza direct pe firma (corectat pe 30.11.2026).
        var company = await Send(Cash(Unique("CASA-F-")) with { BranchId = null });
        var onCompany = await Send(new GetTreasuryAccount(company.Id));
        Assert.Equal<(int?, int?)>((null, null), (onCompany.BranchId, onCompany.LocationId));

        // Cu locatie, punctul de lucru al casei este cel al locatiei, nu cel trimis.
        var location = await Query<int>("""
            INSERT INTO core.Location (CompanyId, BranchId, Code, Name, LocationType, CreatedBy)
            VALUES (@CompanyId, @BranchId, @Code, N'Magazin Cluj', 3, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Database.CompanyId, BranchId = Database.ClujId, Code = Unique("MAG-") });
        var saved = await Send(Cash(Unique("CASA-L-")) with { LocationId = location });
        var onLocation = await Send(new GetTreasuryAccount(saved.Id));
        Assert.Equal<(int?, int?)>((Database.ClujId, location), (onLocation.BranchId, onLocation.LocationId));
        var page = await Send(new GetTreasuryAccounts(onLocation.Code));
        Assert.Equal("Magazin Cluj", Assert.Single(page.Accounts).LocationName);
        Assert.Contains(page.Lookups.Locations, l => l.Id == location && l.BranchId == Database.ClujId);

        // Locatia altei firme e refuzata.
        var foreign = await Assert.ThrowsAsync<ErpException>(() => Send(Cash(Unique("CASA-X-")) with { BranchId = null, LocationId = location },
            companyId: Database.OtherCompanyId));
        Assert.Contains("Locația", foreign.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Criteriu", "02.02-F1-A16")]
    public async Task A_cash_account_gets_the_proposed_gl_account_its_cashiers_and_a_company_unique_code()
    {
        var code = Unique("CASA-");
        var saved = await Send(Cash(code, cashiers: [new TreasuryCashierInput(Database.CashierId, true, null, null)]));

        var detail = await Send(new GetTreasuryAccount(saved.Id));
        Assert.Equal(("5311", CashCloseMode.AutomaticAtMidnight, "40000.00", Database.CashierId), (detail.GlAccountCode, detail.CloseMode,
            detail.MaxClosingBalance, detail.ResponsibleUserId));
        Assert.Equal("Elena Dumitru", Assert.Single(detail.Cashiers).DisplayName);

        var duplicate = await Assert.ThrowsAsync<ErpException>(() => Send(Cash(code.ToLowerInvariant())));
        Assert.Equal("FIN_DUPLICATE_CODE", duplicate.Code);
        // Acelasi cod in alta firma e permis (codul e unic pe firma).
        var other = await Send(Cash(code) with { BranchId = null, Kind = TreasuryAccountKind.Transit }, companyId: Database.OtherCompanyId);
        Assert.True(other.Id > 0);

        var page = await Send(new GetTreasuryAccounts(code));
        var row = Assert.Single(page.Accounts);
        Assert.Equal((TreasuryAccountKind.Cash, "Sediu București", 1), (row.Kind, row.BranchName, row.CashierCount));
        Assert.Contains(page.Lookups.Branches, b => b.Id == Database.ClujId);
        Assert.Contains(page.Lookups.BankAccounts, b => b.Id == Database.BcrRonId && b.CurrencyCode == "RON");
        Assert.Contains("RON", page.Lookups.Currencies);
        // Casierii se aleg si dintre conturile de sistem (administratorul instalarii), nu numai dintre angajati.
        Assert.Contains(page.Lookups.Users, u => u.Id == Database.AdminId);
        Assert.Contains(page.Lookups.Users, u => u.Id == Database.CashierId);
        Assert.DoesNotContain(page.Lookups.Users, u => u.Id == 1);
    }

    [Fact]
    [Trait("Criteriu", "02.02-F1-3.1")]
    public async Task Bank_accounts_need_the_companys_bank_account_in_the_same_currency()
    {
        var withoutIban = await Assert.ThrowsAsync<ErpValidationException>(() => Send(new SaveTreasuryAccount(null, TreasuryAccountKind.Bank,
            Unique("BCR-"), "BCR lei", null, "RON", null, null, null, null, null, null, null, CashCloseMode.OnDemand, null, true, null, null)));
        Assert.Contains("companyBankAccountId", withoutIban.Errors.Keys);

        var wrongCurrency = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveTreasuryAccount(null, TreasuryAccountKind.Bank, Unique("BCR-"),
            "BCR euro", null, "EUR", Database.BcrRonId, null, null, null, null, null, null, CashCloseMode.OnDemand, null, true, null, null)));
        Assert.Equal("FIN_INVALID_REFERENCE", wrongCurrency.Code);

        var bank = await Send(new SaveTreasuryAccount(null, TreasuryAccountKind.Bank, Unique("BCR-"), "BCR lei", null, "RON", Database.BcrRonId,
            null, Database.CashierId, null, null, null, "1", CashCloseMode.AutomaticAtMidnight, null, true,
            [new TreasuryCashierInput(Database.CashierId, true, null, null)], null));
        var detail = await Send(new GetTreasuryAccount(bank.Id));
        // Campurile de casa nu se pastreaza pe banca.
        Assert.Equal(("5121", (int?)null, (string?)null, CashCloseMode.OnDemand, 0), (detail.GlAccountCode, detail.ResponsibleUserId,
            detail.MaxClosingBalance, detail.CloseMode, detail.Cashiers.Count));
    }

    [Fact]
    [Trait("Criteriu", "02.02-F1-3.1")]
    public async Task A_system_account_can_be_cashier_and_responsible_but_the_technical_account_cannot()
    {
        // Administratorul instalarii e cont de sistem (IsSystem = 1): poate fi casier si gestionar; contul tehnic „system” (Id = 1) nu.
        var saved = await Send(Cash(Unique("CASA-"), Database.ClujId, [new TreasuryCashierInput(Database.AdminId, true, null, null)])
            with { ResponsibleUserId = Database.AdminId });
        var detail = await Send(new GetTreasuryAccount(saved.Id));
        Assert.Equal(Database.AdminId, Assert.Single(detail.Cashiers).UserId);
        Assert.Equal(Database.AdminId, detail.ResponsibleUserId);

        var technical = await Assert.ThrowsAsync<ErpException>(() => Send(Cash(Unique("CASA-"), Database.ClujId, [new TreasuryCashierInput(1, true, null, null)])));
        Assert.Equal("FIN_INVALID_REFERENCE", technical.Code);
    }

    [Fact]
    [Trait("Criteriu", "02.02-F1-3.1")]
    public async Task The_cashier_list_replaces_the_assignments_and_a_stale_version_is_refused()
    {
        var saved = await Send(Cash(Unique("CASA-"), Database.ClujId, [new TreasuryCashierInput(Database.CashierId, true, null, null)]));
        var detail = await Send(new GetTreasuryAccount(saved.Id));

        var updated = await Send(Cash(detail.Code, Database.ClujId, [new TreasuryCashierInput(Database.AccountantId, false, new DateOnly(2026, 11, 1), null)])
            with { Id = saved.Id, Name = "Casa PL Cluj", RowVersion = detail.RowVersion });
        var after = await Send(new GetTreasuryAccount(saved.Id));
        Assert.Equal("Casa PL Cluj", after.Name);
        var cashier = Assert.Single(after.Cashiers);
        Assert.Equal((Database.AccountantId, false, new DateOnly(2026, 11, 1)), (cashier.UserId, cashier.CanValidate, cashier.ValidFrom));

        var stale = await Assert.ThrowsAsync<ErpException>(() => Send(Cash(detail.Code, Database.ClujId) with { Id = saved.Id, RowVersion = detail.RowVersion }));
        Assert.Equal("FIN_CONCURRENCY_CONFLICT", stale.Code);
        var kindChange = await Assert.ThrowsAsync<ErpException>(() => Send(Cash(detail.Code, Database.ClujId)
            with { Id = saved.Id, Kind = TreasuryAccountKind.Transit, RowVersion = updated.RowVersion }));
        Assert.Equal("FIN_INVALID_REFERENCE", kindChange.Code);

        // Contul altei firme nu se vede si nu se modifica din firma curenta.
        var notFound = await Assert.ThrowsAsync<ErpException>(() => Send(new GetTreasuryAccount(saved.Id), companyId: Database.OtherCompanyId));
        Assert.Equal(ErpErrorKind.NotFound, notFound.Kind);
        var foreignTransit = await Assert.ThrowsAsync<ErpException>(() => Send(Cash(detail.Code) with { Id = saved.Id, BranchId = null,
            Kind = TreasuryAccountKind.Transit, RowVersion = updated.RowVersion }, companyId: Database.OtherCompanyId));
        Assert.Equal("FIN_TREASURY_ACCOUNT_NOT_FOUND", foreignTransit.Code);
    }

    [Fact]
    [Trait("Criteriu", "02.02-F1-8")]
    public async Task Saving_requires_the_manage_permission_and_is_audited()
    {
        Permissions.Remove(Application.FinancePermissions.TreasuryAccountManage);
        var forbidden = await Assert.ThrowsAsync<ErpException>(() => Send(Cash(Unique("CASA-"))));
        Assert.Equal(ErpErrorKind.Forbidden, forbidden.Kind);

        Permissions.Add(Application.FinancePermissions.TreasuryAccountManage);
        var saved = await Send(Cash(Unique("CASA-")));
        Assert.Equal(1, await Query<int>("""
            SELECT COUNT(*) FROM core.AuditEntry WHERE Action = N'Fin.TreasuryAccount.Save' AND EntityType = N'Fin.TreasuryAccount' AND EntityId = @Id
            """, new { saved.Id }));
    }

    [Fact]
    [Trait("Criteriu", "02.02-F1-3.2")]
    public async Task The_shipped_catalog_has_the_cash_operation_types_permissions_and_roles()
    {
        Assert.Equal(13, await Query<int>("SELECT COUNT(*) FROM fin.TreasuryOperationType WHERE IsSystem = 1 AND AppliesToCash = 1"));
        Assert.Equal(2, await Query<byte>("SELECT Direction FROM fin.TreasuryOperationType WHERE Code = N'PLATA-AVANS-DECONTARE'"));
        // 15 permisiuni F1 + 16 F2 (F2 8) + 15 F3 (F3 8) + 5 F4 (F4 8) + 8 F5 (F5 8) + 6 C1 (C1 8) + 9 C3 (C3 8) + 12 C2 (C2 8) + 1 C5a (C5 8) + 4 C4 (C4 8).
        Assert.Equal(97, await Query<int>("SELECT COUNT(*) FROM core.Permission WHERE ModuleCode = N'Fin'"));
        Assert.Equal(0, await Query<int>("""
            SELECT COUNT(*) FROM core.RolePermission AS rp JOIN core.Permission AS p ON p.Id = rp.PermissionId WHERE p.Code = N'Fin.PaymentOrder.FreeIban'
            """));
        Assert.Equal(15, await Query<int>("""
            SELECT COUNT(*) FROM core.RolePermission AS rp JOIN core.Role AS r ON r.Id = rp.RoleId JOIN core.Permission AS p ON p.Id = rp.PermissionId
            WHERE r.Code = N'DIRECTOR_FINANCIAR' AND p.ModuleCode = N'Fin'
            """));
        // Deblocarea anului e doar in rolul dedicat „Deblocare an” (C3 8, decizia 6).
        Assert.Equal(["DEBLOCARE_AN"], (await QueryList<string>("""
            SELECT r.Code FROM core.RolePermission AS rp JOIN core.Role AS r ON r.Id = rp.RoleId JOIN core.Permission AS p ON p.Id = rp.PermissionId
            WHERE p.Code = N'Fin.FiscalYear.Unlock'
            """)).ToArray());
        Assert.Equal(10, await Query<int>("""
            SELECT COUNT(*) FROM core.RolePermission AS rp JOIN core.Role AS r ON r.Id = rp.RoleId JOIN core.Permission AS p ON p.Id = rp.PermissionId
            WHERE r.Code = N'CONTABIL_DECONTARI' AND p.ModuleCode = N'Fin'
            """));
        Assert.Equal(4, await Query<int>("""
            SELECT COUNT(*) FROM core.RolePermission AS rp JOIN core.Role AS r ON r.Id = rp.RoleId JOIN core.Permission AS p ON p.Id = rp.PermissionId
            WHERE r.Code = N'CASIER' AND p.ModuleCode = N'Fin'
            """));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.DocumentType WHERE Code = N'Finance.CashIn'"));
    }
}
