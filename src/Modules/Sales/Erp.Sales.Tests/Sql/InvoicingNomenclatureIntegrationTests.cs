using Erp.Core.Contracts;
using Erp.Sales.Application.Customers;
using Erp.Sales.Application.Settings;
using Erp.Sales.Contracts;

namespace Erp.Sales.Tests.Sql;

/// <summary>
/// Vanzari V5.5 pe baza reala: regulile de aplicare e-Factura (cele livrate se pot doar dezactiva, regula firmei e vizibila doar in firma ei) si sabloanele
/// de scadente (transele, cele livrate doar de citit, alegerea pe conditiile clientului doar dintre sabloanele vizibile firmei).
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class InvoicingNomenclatureIntegrationTests(SalesDatabase database) : SalesTestBase(database), IClassFixture<SalesDatabase>
{
    private static string Unique(string prefix) => prefix + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAsync<ErpException>(action)).Code;

    [Fact]
    [Trait("Criteriu", "02.03-V5-A10")]
    public async Task System_rules_can_only_be_toggled_and_a_company_rule_stays_in_its_company()
    {
        var rules = await Send(new GetEInvoiceScopeRules());
        var pf = rules.Single(r => r.IsSystem && r.Code == "RO-PF");
        Assert.Equal((2, 1, new DateOnly(2025, 1, 1)), (pf.PartnerScope, pf.Mode, pf.ValidFrom));
        Assert.Equal(4, rules.Count(r => r.IsSystem));

        Assert.Equal("SALES_EINV_RULE_SYSTEM", await Error(() => Send(new SaveEInvoiceScopeRule(pf.Id, pf.Code, "Alt nume", pf.PartnerScope, pf.Mode, pf.ValidFrom,
            pf.ValidTo, pf.LegalBasis, pf.IsActive, pf.RowVersion))));

        var off = await Send(new SaveEInvoiceScopeRule(pf.Id, pf.Code, pf.Name, pf.PartnerScope, pf.Mode, pf.ValidFrom, pf.ValidTo, pf.LegalBasis, false, pf.RowVersion));
        Assert.False((await Send(new GetEInvoiceScopeRules())).Single(r => r.Id == pf.Id).IsActive);
        await Send(new SaveEInvoiceScopeRule(pf.Id, pf.Code, pf.Name, pf.PartnerScope, pf.Mode, pf.ValidFrom, pf.ValidTo, pf.LegalBasis, true, off.RowVersion));

        var code = Unique("UE-");
        var own = await Send(new SaveEInvoiceScopeRule(null, code, "UE trimise din 2027", 3, 1, new DateOnly(2027, 1, 1), null, "Decizie internă", true, null));
        Assert.Equal("SALES_EINV_RULE_DUPLICATE", await Error(() =>
            Send(new SaveEInvoiceScopeRule(null, code.ToLowerInvariant(), "Dublura", 3, 1, new DateOnly(2027, 1, 1), null, null, true, null))));
        Assert.Equal("SALES_CONCURRENCY_CONFLICT", await Error(() =>
            Send(new SaveEInvoiceScopeRule(own.Id, code, "Alt nume", 3, 1, new DateOnly(2027, 1, 1), null, null, true, off.RowVersion))));

        var other = await NewCompany();
        Assert.DoesNotContain(await Send(new GetEInvoiceScopeRules(), companyId: other), r => r.Id == own.Id);
        Assert.Contains(await Send(new GetEInvoiceScopeRules()), r => r.Id == own.Id && !r.IsSystem);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V5-A1")]
    public async Task Company_templates_split_100_percent_and_only_visible_templates_go_on_customer_terms()
    {
        var templates = await Send(new GetPaymentScheduleTemplates());
        var system = templates.Single(t => t.IsSystem && t.Code == "0-30");
        Assert.Equal([(30m, (short)0), (70m, (short)30)], system.Lines.Select(l => (l.Pct, l.DaysAfter)));
        Assert.Equal("SALES_PAYMENT_TEMPLATE_SYSTEM", await Error(() =>
            Send(new SavePaymentScheduleTemplate(system.Id, system.Code, "Alt nume", true, system.Lines, system.RowVersion))));

        var code = Unique("T-");
        var saved = await Send(new SavePaymentScheduleTemplate(null, code, "20 / 30 / 50", true,
            [new(20m, 0), new(30m, 15), new(50m, 45)], null));
        var own = (await Send(new GetPaymentScheduleTemplates())).Single(t => t.Id == saved.Id);
        Assert.Equal([0, 15, 45], own.Lines.Select(l => (int)l.DaysAfter));
        Assert.Equal(0, own.CustomerCount);

        await Send(new SavePaymentScheduleTemplate(saved.Id, code, "Două tranșe", true, [new(40m, 10), new(60m, 40)], own.RowVersion));
        Assert.Equal([40m, 60m], (await Send(new GetPaymentScheduleTemplates())).Single(t => t.Id == saved.Id).Lines.Select(l => l.Pct));

        // Pe conditiile clientului: sablonul firmei se poate alege, al altei firme nu (52571).
        var partner = await Database.CreatePartner(Unique("Client sablon "));
        var group = await Query<int>("SELECT Id FROM sales.CustomerGroup WHERE CodeKey = N'HORECA'");
        await Send(Terms(partner, group, saved.Id, null));
        var terms = await Send(new GetCustomerTerms(partner));
        Assert.Equal(saved.Id, terms.PaymentScheduleTemplateId);
        Assert.Equal(1, (await Send(new GetPaymentScheduleTemplates())).Single(t => t.Id == saved.Id).CustomerCount);

        var other = await NewCompany();
        var foreign = await Send(new SavePaymentScheduleTemplate(null, Unique("X-"), "Altă firmă", true, [new(100m, 30)], null), companyId: other);
        Assert.DoesNotContain(await Send(new GetPaymentScheduleTemplates()), t => t.Id == foreign.Id);
        Assert.Equal("SALES_PAYMENT_TEMPLATE_NOT_FOUND", await Error(() => Send(Terms(partner, group, foreign.Id, terms.RowVersion))));
    }

    private static SaveCustomerTerms Terms(int partner, int group, int? template, byte[]? rowVersion) =>
        new(partner, group, null, "RON", 30, null, null, CreditCheckMode.None, null, false, null, null, null, null, null, InvoiceGrouping.PerDeliveryNote, false, false,
            false, true, true, 5, null, null, null, null, null, null, null, null, null, null, null, null, false, null, null, rowVersion, null, template);
}
