using Dapper;
using Erp.Core.Application;
using Erp.Core.Application.Abstractions;
using Erp.Core.Application.Organization;
using Erp.Core.Contracts;
using Erp.Core.Infrastructure;
using Erp.Core.Infrastructure.Licensing;
using MediatR;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Core.Tests.Sql;

/// <summary>Inlocuitorii aprobatorilor (02.01, 3.4; A2) pe baza ERP_IT_NOTIF_*: gestionarea (propriile / ale altora), suprapunerea, perioada si functia core.fn_ActingUsers.</summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ApproverSubstituteIntegrationTests(NotificationDatabase database) : IClassFixture<NotificationDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    private readonly FakeLicense license = new() { ValidUntil = new DateOnly(2099, 12, 31) };

    private async Task<T> Send<T>(int userId, IRequest<T> request, bool manage = false)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddErpMediator(typeof(ApproverSubstituteIntegrationTests).Assembly);
        services.AddCoreInfrastructure(database.ConnectionString, new LicenseOptions(Development: true));
        services.AddSingleton(database.DataProtection);
        services.AddSingleton<ILicenseInfo>(license);
        var context = new FakeContext { UserId = userId, CompanyId = database.CompanyId };
        context.Permissions.Add(CorePermissions.ApproverSubstituteManageOwn);
        if (manage)
        {
            context.Permissions.Add(CorePermissions.ApproverSubstituteManage);
        }

        services.AddSingleton<ICurrentContext>(context);
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ISender>().Send(request, Ct);
    }

    private async Task Clean()
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        await connection.ExecuteAsync("DELETE FROM core.ApproverSubstitute");
    }

    private async Task<List<(int UserId, bool IsSubstitute)>> Acting(int userId, DateOnly day)
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        return (await connection.QueryAsync<(int, bool)>("SELECT UserId, IsSubstitute FROM core.fn_ActingUsers(@CompanyId, @userId, @day)",
            new { database.CompanyId, userId, day = day.ToDateTime(TimeOnly.MinValue) })).ToList();
    }

    private static SaveApproverSubstitute New(int user, int substitute, int fromDays, int toDays) =>
        new(null, user, substitute, Today.AddDays(fromDays), Today.AddDays(toDays), "Concediu", null);

    [Fact]
    [Trait("Criteriu", "02.01-3.4")]
    public async Task Everyone_manages_their_own_substitutes_and_only_Manage_reaches_other_users()
    {
        await Clean();
        var id = await Send(database.Ana, New(database.Ana, database.Bogdan, -1, 5));
        var own = Assert.Single(await Send(database.Ana, new ListApproverSubstitutes()));
        Assert.Equal((id, database.Bogdan, true), (own.Id, own.SubstituteUserId, own.IsCurrent));

        // Alt utilizator fara Manage nu vede, nu creeaza si nu sterge inlocuirile Anei.
        Assert.Equal(ErpErrorKind.Forbidden, (await Assert.ThrowsAsync<ErpException>(() => Send(database.Bogdan, new ListApproverSubstitutes(database.Ana)))).Kind);
        Assert.Equal(ErpErrorKind.Forbidden, (await Assert.ThrowsAsync<ErpException>(() => Send(database.Bogdan, New(database.Ana, database.Carmen, 10, 12)))).Kind);
        Assert.Equal(ErpErrorKind.Forbidden, (await Assert.ThrowsAsync<ErpException>(() => Send(database.Bogdan, new DeleteApproverSubstitute(id)))).Kind);

        // Cu Manage vede lista tuturor si poate sterge.
        Assert.Contains(await Send(database.Admin, new ListApproverSubstitutes(All: true), manage: true), s => s.Id == id);
        Assert.True(await Send(database.Admin, new DeleteApproverSubstitute(id), manage: true));
        Assert.Empty(await Send(database.Ana, new ListApproverSubstitutes()));
        Assert.Equal("CORE_APPROVER_SUBSTITUTE_NOT_FOUND", (await Assert.ThrowsAsync<ErpException>(() => Send(database.Ana, new DeleteApproverSubstitute(id)))).Code);
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.4")]
    public async Task Periods_of_the_same_pair_cannot_overlap_and_the_data_must_be_valid_and_current()
    {
        await Clean();
        var id = await Send(database.Ana, New(database.Ana, database.Bogdan, 1, 10));
        var overlap = await Assert.ThrowsAsync<ErpException>(() => Send(database.Ana, New(database.Ana, database.Bogdan, 10, 15)));
        Assert.Equal("CORE_APPROVER_SUBSTITUTE_OVERLAP", overlap.Code);
        await Send(database.Ana, New(database.Ana, database.Bogdan, 11, 15));
        await Send(database.Ana, New(database.Ana, database.Admin, 1, 10));

        // Nu se inlocuieste pe sine, perioada nu se inverseaza, inlocuitorul trebuie sa fie utilizator activ al firmei.
        await Assert.ThrowsAsync<ErpValidationException>(() => Send(database.Ana, New(database.Ana, database.Ana, 1, 2)));
        await Assert.ThrowsAsync<ErpValidationException>(() => Send(database.Ana, New(database.Ana, database.Bogdan, 30, 29)));
        Assert.Equal("CORE_APPROVER_SUBSTITUTE_INVALID", (await Assert.ThrowsAsync<ErpException>(() => Send(database.Ana, New(database.Ana, database.Inactive, 40, 41)))).Code);

        // Modificarea cere versiunea curenta.
        var current = (await Send(database.Ana, new ListApproverSubstitutes())).Single(s => s.Id == id);
        Assert.False(current.IsCurrent);
        await Send(database.Ana, new SaveApproverSubstitute(id, database.Ana, database.Bogdan, current.ValidFrom, current.ValidTo.AddDays(-1), "Scurtat", current.RowVersion));
        var stale = await Assert.ThrowsAsync<ErpException>(() => Send(database.Ana,
            new SaveApproverSubstitute(id, database.Ana, database.Bogdan, current.ValidFrom, current.ValidTo, "Vechi", current.RowVersion)));
        Assert.Equal("CORE_APPROVER_SUBSTITUTE_STALE", stale.Code);
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.4")]
    public async Task The_acting_identities_cover_self_and_active_principals_in_period_without_chaining()
    {
        await Clean();
        // Bogdan o inlocuieste pe Ana (azi), Admin pe Bogdan (azi): Admin nu devine si Ana (fara inlantuire). Ana il inlocuieste pe Admin, dar numai de maine.
        await Send(database.Ana, New(database.Ana, database.Bogdan, -2, 2));
        await Send(database.Bogdan, New(database.Bogdan, database.Admin, -2, 2));
        await Send(database.Admin, New(database.Admin, database.Ana, 1, 5));

        Assert.Equal([(database.Bogdan, false), (database.Ana, true)], await Acting(database.Bogdan, Today));
        Assert.Equal([(database.Admin, false), (database.Bogdan, true)], await Acting(database.Admin, Today));
        Assert.Contains((database.Admin, true), await Acting(database.Ana, Today.AddDays(1)));
        Assert.DoesNotContain((database.Admin, true), await Acting(database.Ana, Today));
        Assert.Equal([(database.Bogdan, false)], await Acting(database.Bogdan, Today.AddDays(3)));

        // Un aprobator dezactivat ramane inlocuit pana la sfarsitul perioadei (UtilizatorDezactivat muta documentele lui la inlocuitor).
        await using var connection = new SqlConnection(database.ConnectionString);
        await connection.ExecuteAsync("UPDATE core.[User] SET IsActive = 0 WHERE Id = @Id", new { Id = database.Ana });
        try
        {
            Assert.Equal([(database.Bogdan, false), (database.Ana, true)], await Acting(database.Bogdan, Today));
        }
        finally
        {
            await connection.ExecuteAsync("UPDATE core.[User] SET IsActive = 1 WHERE Id = @Id", new { Id = database.Ana });
        }
    }
}
