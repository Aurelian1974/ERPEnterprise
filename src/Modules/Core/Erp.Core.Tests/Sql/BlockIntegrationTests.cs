using Dapper;
using Erp.Core.Application;
using Erp.Core.Application.Partners;
using Erp.Core.Contracts;
using Microsoft.Data.SqlClient;

namespace Erp.Core.Tests.Sql;

/// <summary>Blocarea partiala a partenerului si limitele de credit vechi pe SQL Server real (02.01, 3.6 punctul 6).</summary>
public sealed partial class PartnerIntegrationTests
{
    [Fact]
    [Trait("Criteriu", "02.01-3.6")]
    public async Task Partner_blocked_for_payments_can_still_be_sold_to()
    {
        var partner = await Send(CityPartner("Alba Iulia", "AB"));
        Assert.Equal(0, (await Send(new GetPartnerBlock(partner.Id))).BlockedFor);

        var noReason = await Assert.ThrowsAsync<ErpValidationException>(() => Send(new SetPartnerBlock(partner.Id, BlockFlags.Payments, " ", null)));
        Assert.Contains("reason", noReason.Errors.Keys);

        var blocked = await Send(new SetPartnerBlock(partner.Id, BlockFlags.Payments, "Litigiu în instanță", null));
        var state = await Send(new GetPartnerBlock(partner.Id));
        Assert.Equal((BlockFlags.Payments, "Litigiu în instanță"), (state.BlockedFor, state.Reason));
        Assert.NotNull(state.BlockedAt);
        var stale = await Assert.ThrowsAsync<ErpException>(() => Send(new SetPartnerBlock(partner.Id, 0, null, new byte[8])));
        Assert.Equal(CoreErrorCodes.ConcurrencyConflict, stale.Code);

        // Numai pentru scopul blocat și numai partenerul blocat; cel unit în el are blocarea lui, oricât de lung e lanțul.
        var free = (await Send(CityPartner("Alba Iulia", "AB"))).Id;
        var merged = (await Send(CityPartner("Alba Iulia", "AB"))).Id;
        var chained = (await Send(CityPartner("Alba Iulia", "AB"))).Id;
        await Sql("UPDATE core.Partner SET MergedIntoId = @kept, IsActive = 0 WHERE Id = @merged; UPDATE core.Partner SET MergedIntoId = @merged, IsActive = 0 WHERE Id = @chained;",
            new { kept = partner.Id, merged, chained });
        Task<IReadOnlyDictionary<int, string>> Blocked(BlockPurpose purpose) => Use<IMasterDataBlockCheck, IReadOnlyDictionary<int, string>>(c =>
            c.GetBlockedPartnersAsync([partner.Id, free, merged, chained, partner.Id], purpose, Ct));
        var payments = await Blocked(BlockPurpose.Payments);
        Assert.Equal(new[] { partner.Id, merged, chained }.Order(), payments.Keys.Order());
        Assert.All(payments.Values, r => Assert.Equal("Litigiu în instanță (blocat pentru plăți pe fișa partenerului)", r));
        // Lista cu numele (R153): aceiași parteneri, în ordinea numelui, nu în ordinea cererii.
        await Sql("UPDATE core.Partner SET Name = CASE Id WHEN @kept THEN N'C' WHEN @merged THEN N'A' ELSE N'B' END WHERE Id IN (@kept, @merged, @chained);",
            new { kept = partner.Id, merged, chained });
        var named = await Use<IMasterDataBlockCheck, IReadOnlyList<BlockedPartnerInfo>>(c => c.ListBlockedPartnersAsync([partner.Id, free, merged, chained], BlockPurpose.Payments, Ct));
        Assert.Equal([(merged, "A"), (chained, "B"), (partner.Id, "C")], named.Select(b => (b.PartnerId, b.Name)));
        Assert.All(named, b => Assert.Equal(payments[b.PartnerId], b.Reason));
        Assert.Empty(await Blocked(BlockPurpose.Sales));
        Assert.Empty(await Blocked(BlockPurpose.Purchases));
        Assert.Empty(await Use<IMasterDataBlockCheck, IReadOnlyDictionary<int, string>>(c => c.GetBlockedPartnersAsync([], BlockPurpose.Payments, Ct)));
        Assert.Contains((await Send(new SearchPartners(Blocked: true, PageSize: 200))).Items, p => p.Id == partner.Id && p.BlockedFor == BlockFlags.Payments);

        await Send(new SetPartnerBlock(partner.Id, 0, "ignorat", blocked.RowVersion));
        var cleared = await Send(new GetPartnerBlock(partner.Id));
        Assert.Equal((0, (string?)null, (DateTime?)null), (cleared.BlockedFor, cleared.Reason, cleared.BlockedAt));
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.6")]
    public async Task Former_credit_limits_stay_readable_once_per_kept_partner_and_only_for_the_company()
    {
        var kept = (await Send(CityPartner("Alba Iulia", "AB"))).Id;
        var merged = (await Send(CityPartner("Alba Iulia", "AB"))).Id;
        var chained = (await Send(CityPartner("Alba Iulia", "AB"))).Id;
        var unlimited = (await Send(CityPartner("Alba Iulia", "AB"))).Id;
        await Sql("""
            INSERT INTO core.PartnerCredit (PartnerId, CompanyId, CreditLimit, OverLimitAction, ModifiedAt, ModifiedBy)
            VALUES (@merged, @company, 900, 2, '2026-12-02', 1), (@chained, @company, 700, 1, '2026-12-01', 1), (@unlimited, @company, NULL, 1, '2026-12-01', 1);
            UPDATE core.Partner SET MergedIntoId = @kept, IsActive = 0 WHERE Id = @merged;
            UPDATE core.Partner SET MergedIntoId = @merged, IsActive = 0 WHERE Id = @chained;
            UPDATE core.Partner SET IsCustomer = 1 WHERE Id IN (@kept, @merged, @chained, @unlimited);
            """, new { kept, merged, chained, unlimited, company = database.CompanyId });

        async Task<IReadOnlyList<FormerCreditLimit>> Former(int companyId) =>
            [.. (await Use<IFormerCreditLimits, IReadOnlyList<FormerCreditLimit>>(f => f.ListAsync(companyId, Ct)))
                .Where(l => new[] { kept, merged, chained, unlimited }.Contains(l.PartnerId))];

        // Fără limită proprie: cea mai recentă dintre limitele partenerilor uniți în el.
        var former = Assert.Single(await Former(database.CompanyId));
        Assert.Equal((kept, 900m, true), (former.PartnerId, former.CreditLimit, former.BlocksOverLimit));

        // Limita proprie trece înaintea celor unite, oricât de veche.
        await Sql("INSERT INTO core.PartnerCredit (PartnerId, CompanyId, CreditLimit, OverLimitAction, ModifiedAt, ModifiedBy) "
            + "VALUES (@kept, @company, 1000, 1, '2026-11-01', 1)", new { kept, company = database.CompanyId });
        former = Assert.Single(await Former(database.CompanyId));
        Assert.Equal((kept, 1000m, false), (former.PartnerId, former.CreditLimit, former.BlocksOverLimit));
        Assert.Empty(await Former(database.CompanyId + 1000));
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.6")]
    public async Task The_upgrade_takes_the_credit_limit_permission_out_of_roles_and_user_overrides()
    {
        // Starea de dinainte de migrare: permisiunea dată unui rol și, individual, unui utilizator.
        await Sql("""
            INSERT INTO core.Permission (Code, ModuleCode, Description, CreatedBy) VALUES (N'Core.Partner.ManageCredit', N'Core', N'Veche', 1);
            DECLARE @Id int = SCOPE_IDENTITY();
            INSERT INTO core.RolePermission (RoleId, PermissionId) SELECT TOP (1) Id, @Id FROM core.Role ORDER BY Id;
            INSERT INTO core.UserPermissionOverride (UserId, PermissionId, CompanyId, Effect, Reason, CreatedBy) VALUES (@AdminId, @Id, NULL, 'G', N'Veche', 1);
            """, new { database.AdminId });

        var script = await System.IO.File.ReadAllTextAsync(Path.Combine(TestPaths.RepositoryRoot(), "src", "Modules", "Core", "Erp.Core.Infrastructure", "Database", "Migrations",
            "2026.12.278_Remove_PartnerCreditLimit.sql"), Ct);
        var batch = script.ReplaceLineEndings("\n").Split("\nGO\n").Single(s => s.Contains("DELETE", StringComparison.Ordinal));
        await Sql(batch, new { });

        await using var connection = new SqlConnection(database.ConnectionString);
        Assert.Equal(0, await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.Permission WHERE Code = N'Core.Partner.ManageCredit'"));
    }

    private async Task Sql(string sql, object parameters)
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        await connection.ExecuteAsync(sql, parameters);
    }
}
