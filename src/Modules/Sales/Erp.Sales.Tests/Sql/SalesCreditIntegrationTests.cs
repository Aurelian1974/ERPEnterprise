using Erp.Core.Contracts;
using Erp.Sales.Application;
using Erp.Sales.Application.Agents;
using Erp.Sales.Application.Credit;
using Erp.Sales.Application.Customers;
using Erp.Sales.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Sales.Tests.Sql;

/// <summary>Expunerea si verificarea creditului, deblocarile unice si vizibilitatea pe portofoliu, pe baza reala (02.03, V1.3).</summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class SalesCreditIntegrationTests(SalesDatabase database) : SalesTestBase(database), IClassFixture<SalesDatabase>
{
    private Task<int> GroupId(string code) => Query<int>("SELECT Id FROM sales.CustomerGroup WHERE CodeKey = @Code", new { Code = code });

    private Task<int> ReasonId(string code) => Query<int>("SELECT Id FROM sales.ReasonCode WHERE CodeKey = @Code", new { Code = code });

    private async Task<int> Customer(string name, decimal? limit, CreditCheckMode? mode = null, int? agentId = null)
    {
        var partner = await Database.CreatePartner(name);
        await Send(new SaveCustomerTerms(partner, await GroupId("HORECA"), null, "RON", 30, null, limit, mode, null, false, null, agentId, null, null, null,
            InvoiceGrouping.PerDeliveryNote, false, false, false, true, true, 5, null, null, null, null, null, null, null, null, null, null, null, null, false,
            null, null, null));
        return partner;
    }

    private async Task<CreditCheckResult> Check(int partnerId, CreditCheckPoint point, decimal amount, long documentId, bool consume = true)
    {
        CreditCheckResult result = null!;
        await InTransaction(async services => result = await services.GetRequiredService<ICreditCheck>().CheckAsync(Database.CompanyId,
            new CreditCheckRequest(partnerId, point, amount, false, SalesDocumentTypes.Order, documentId, consume), Ct));
        return result;
    }

    [Fact]
    [Trait("Criteriu", "02.03-V1-A8")]
    public async Task An_overdue_invoice_holds_the_order_until_a_one_time_release_for_the_document_is_consumed()
    {
        // Exemplul din V1 4.3: Cafe Unirii, limita 10.000 lei, sold 7.850 lei cu o factura restanta de 38 de zile; comanda CV 4433 de 1.232,10 lei.
        var cafe = await Customer("Cafe Unirii Credit SRL", 10000m);
        FakePartnerBalances.Set(Database.CompanyId, cafe, 7850m, 1240m, 38);
        var exposure = await Send(new GetCustomerExposure(cafe));
        Assert.Equal((7850m, 38, CreditCheckMode.Block, (short)30), (exposure.TotalRon, exposure.MaxOverdueDays, exposure.Mode, exposure.OverdueBlockDays));

        var held = await Check(cafe, CreditCheckPoint.OrderConfirm, 1232.10m, 4433);
        Assert.Equal((CreditCheckOutcome.Hold, "SALES_CREDIT_OVERDUE", 9082.10m), (held.Outcome, held.ErrorCode, held.Exposure.TotalRon));

        var releaseId = await Send(new GrantCreditRelease(cafe, 1232.10m, await ReasonId("PROMISIUNE"), "Promisiune scrisă de plată până pe 29.11",
            SalesDocumentTypes.Order, 4433, "CV 4433"), userId: Database.ChiefUserId);
        // Alt document nu foloseste deblocarea data pentru CV 4433.
        Assert.Equal(CreditCheckOutcome.Hold, (await Check(cafe, CreditCheckPoint.OrderConfirm, 500m, 4434, consume: false)).Outcome);
        var passed = await Check(cafe, CreditCheckPoint.OrderConfirm, 1232.10m, 4433);
        Assert.Equal((CreditCheckOutcome.Passed, (long?)releaseId), (passed.Outcome, passed.ReleaseId));
        Assert.Equal(CreditCheckOutcome.Hold, (await Check(cafe, CreditCheckPoint.Delivery, 1232.10m, 4433)).Outcome);

        var releases = await Send(new GetCreditReleases(cafe));
        Assert.Equal(CreditReleaseState.Consumed, releases.Single().State);
        var revoke = await Assert.ThrowsAsync<ErpException>(() => Send(new RevokeCreditRelease(releaseId, null)));
        Assert.Equal("SALES_CREDIT_RELEASE_INVALID", revoke.Code);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V1-A8")]
    public async Task The_mode_and_the_check_points_decide_and_a_blocked_customer_is_always_stopped()
    {
        var warned = await Customer("Client avertizat SRL", 1000m, CreditCheckMode.Warn);
        FakePartnerBalances.Set(Database.CompanyId, warned, 900m);
        var warning = await Check(warned, CreditCheckPoint.OrderConfirm, 200m, 1);
        Assert.Equal((CreditCheckOutcome.Warning, 1100m), (warning.Outcome, warning.Exposure.TotalRon));
        Assert.Contains("limita de credit", warning.Reasons.Single());

        // Dispozitia de livrare nu e bifata implicit (confirmare + livrare): nu se verifica.
        var limited = await Customer("Client limită SRL", 1000m);
        FakePartnerBalances.Set(Database.CompanyId, limited, 900m);
        Assert.Equal(CreditCheckOutcome.Passed, (await Check(limited, CreditCheckPoint.DeliveryOrder, 200m, 2)).Outcome);
        Assert.Equal(("SALES_CREDIT_LIMIT_EXCEEDED", CreditCheckOutcome.Hold), ((await Check(limited, CreditCheckPoint.Delivery, 200m, 2)).ErrorCode,
            (await Check(limited, CreditCheckPoint.Delivery, 200m, 2)).Outcome));

        var free = await Customer("Client blocat credit SRL", null, CreditCheckMode.None);
        var terms = await Send(new GetCustomerTerms(free));
        await Send(new SaveCustomerTerms(free, terms.CustomerGroupId!.Value, null, "RON", 30, null, null, CreditCheckMode.None, null, false, null, null, null, null,
            null, InvoiceGrouping.PerDeliveryNote, false, false, false, true, true, 5, null, null, null, null, null, null, null, null, null, null, null, null, true,
            "Insolvență", null, terms.RowVersion));
        Assert.Equal(("SALES_CUSTOMER_BLOCKED", CreditCheckOutcome.Hold), ((await Check(free, CreditCheckPoint.OrderConfirm, 1m, 3)).ErrorCode,
            (await Check(free, CreditCheckPoint.OrderConfirm, 1m, 3)).Outcome));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V1-A8")]
    public async Task A_release_needs_a_release_reason()
    {
        var partner = await Customer("Client motiv SRL", 100m);
        var wrongKind = await Assert.ThrowsAsync<ErpException>(async () => await Send(new GrantCreditRelease(partner, 50m, await ReasonId("PRET"), null)));
        Assert.Equal("SALES_REASON_REQUIRED", wrongKind.Code);
        Permissions.Remove(SalesPermissions.CreditRelease);
        var forbidden = await Assert.ThrowsAsync<ErpException>(async () => await Send(new GrantCreditRelease(partner, 50m, await ReasonId("GARANTIE"), null)));
        Assert.Equal(ErpErrorKind.Forbidden, forbidden.Kind);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V1-A13")]
    public async Task Agents_see_their_portfolio_team_leads_their_team_and_the_sales_chief_everything()
    {
        var leadUser = await Database.CreateUser("Lider echipă", "AGENT_VANZARI");
        var memberUser = await Database.CreateUser("Agent echipă", "AGENT_VANZARI");
        var lead = await Send(new SaveSalesAgent(null, "L" + Guid.NewGuid().ToString("N")[..6], "Lider", leadUser, null, null, AgentKind.Field, null, null, null,
            null, new DateOnly(2026, 1, 1), null, true, null));
        var member = await Send(new SaveSalesAgent(null, "M" + Guid.NewGuid().ToString("N")[..6], "Membru", memberUser, null, null, AgentKind.Field, lead.Id, null,
            null, null, new DateOnly(2026, 1, 1), null, true, null));
        var leadCustomer = await Customer("Client lider SRL", null, agentId: lead.Id);
        var memberCustomer = await Customer("Client membru SRL", null, agentId: member.Id);
        var otherCustomer = await Customer("Client altcineva SRL", null);

        var memberSees = (await Send(new GetCustomerTermsList(), userId: memberUser)).Select(c => c.PartnerId).ToList();
        Assert.Contains(memberCustomer, memberSees);
        Assert.DoesNotContain(leadCustomer, memberSees);
        Assert.DoesNotContain(otherCustomer, memberSees);

        var leadSees = (await Send(new GetCustomerTermsList(), userId: leadUser)).Select(c => c.PartnerId).ToList();
        Assert.Contains(memberCustomer, leadSees);
        Assert.Contains(leadCustomer, leadSees);
        Assert.DoesNotContain(otherCustomer, leadSees);

        var chiefSees = (await Send(new GetCustomerTermsList(), userId: Database.ChiefUserId)).Select(c => c.PartnerId).ToList();
        Assert.Contains(otherCustomer, chiefSees);

        // Soldul si expunerea unui client din afara portofoliului nu se vad (V1 3.7).
        var forbidden = await Assert.ThrowsAsync<ErpException>(() => Send(new GetCustomerExposure(otherCustomer), userId: memberUser));
        Assert.Equal(ErpErrorKind.Forbidden, forbidden.Kind);
        Assert.Equal(memberCustomer, (await Send(new GetCustomerExposure(memberCustomer), userId: memberUser)).PartnerId);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V1-A8")]
    public async Task Former_core_limits_are_listed_until_the_terms_have_a_limit_and_never_copied()
    {
        var agentUser = await Database.CreateUser("Agent limite vechi", "AGENT_VANZARI");
        var agent = await Send(new SaveSalesAgent(null, "V" + Guid.NewGuid().ToString("N")[..6], "Agent vechi", agentUser, null, null, AgentKind.Field, null, null, null,
            null, new DateOnly(2026, 1, 1), null, true, null));
        var noTerms = await Database.CreatePartner("Limită veche fără condiții SRL");
        var noLimit = await Customer("Limită veche condiții fără limită SRL", null, agentId: agent.Id);
        var done = await Customer("Limită veche trecută SRL", 500m);
        int[] mine = [noTerms, noLimit, done];
        foreach (var id in mine)
        {
            await Query<int>("INSERT INTO core.PartnerCredit (PartnerId, CompanyId, CreditLimit, OverLimitAction, ModifiedAt, ModifiedBy) "
                + "VALUES (@id, @CompanyId, 1500, 2, SYSUTCDATETIME(), 1); SELECT 1;", new { id, Database.CompanyId });
        }

        async Task<List<int>> Listed(int userId) => [.. (await Send(new GetFormerCreditLimits(), userId: userId)).Select(l => l.PartnerId).Where(mine.Contains).Order()];

        Assert.Equal(new[] { noTerms, noLimit }.Order(), await Listed(Database.ChiefUserId));
        // Agentul vede numai portofoliul lui (V1 3.7).
        Assert.Equal([noLimit], await Listed(agentUser));
        // Limita veche nu se aplică și nu se copiază: expunerea clientului rămâne fără limită.
        Assert.Null((await Send(new GetCustomerExposure(noLimit))).CreditLimitAmount);

        var terms = await Send(new GetCustomerTerms(noLimit));
        await Send(new SaveCustomerTerms(noLimit, terms.CustomerGroupId!.Value, null, "RON", 30, null, 1500m, null, null, false, null, agent.Id, null, null, null,
            InvoiceGrouping.PerDeliveryNote, false, false, false, true, true, 5, null, null, null, null, null, null, null, null, null, null, null, null, false,
            null, null, terms.RowVersion));
        Assert.Equal([noTerms], await Listed(Database.ChiefUserId));

        Permissions.Remove(SalesPermissions.CustomerTermsManage);
        var forbidden = await Assert.ThrowsAsync<ErpException>(() => Send(new GetFormerCreditLimits()));
        Assert.Equal(ErpErrorKind.Forbidden, forbidden.Kind);
    }

    [Fact]
    public async Task An_agent_refuses_the_employee_and_the_commission_scheme_of_another_company()
    {
        var user = await Database.CreateUser("Agent izolare", "AGENT_VANZARI");
        Task<int> Scheme(int company) => Query<int>("""
            INSERT INTO sales.CommissionScheme (CompanyId, Code, Name, Basis, RatePct, ValidFrom, CreatedBy)
            VALUES (@company, LEFT(CONVERT(nvarchar(36), NEWID()), 12), N'Schema test', 2, 5, '2026-01-01', 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { company });
        SaveSalesAgent Agent(int? employee, int? scheme) => new(null, "S" + Guid.NewGuid().ToString("N")[..6], "Agent SP-25", user, employee, null, AgentKind.Field, null,
            null, null, scheme, new DateOnly(2026, 1, 1), null, true, null);

        // SP-25 (R115).
        var employee = await CompanyRows.EmployeeAsync(Database.ConnectionString, Database.OtherCompanyId);
        var scheme = await Scheme(Database.OtherCompanyId);
        Assert.Equal("SALES_INVALID_REFERENCE", (await Assert.ThrowsAsync<ErpException>(() => Send(Agent(employee, null)))).Code);
        Assert.Equal("SALES_INVALID_REFERENCE", (await Assert.ThrowsAsync<ErpException>(() => Send(Agent(null, scheme)))).Code);

        await Send(Agent(await CompanyRows.EmployeeAsync(Database.ConnectionString, Database.CompanyId), await Scheme(Database.CompanyId)));
    }
}
