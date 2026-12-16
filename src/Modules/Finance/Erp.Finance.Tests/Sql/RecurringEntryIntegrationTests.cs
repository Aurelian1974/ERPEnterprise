using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Application.Accounts;
using Erp.Finance.Infrastructure.Accounting;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Finance.Tests.Sql;

/// <summary>Notele recurente (02.02, C2 3.8): sablonul genereaza o ciorna pe fiecare perioada scadenta, o singura data, iar ultima zi a lunii ramane ultima zi.</summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class RecurringEntryIntegrationTests : FinanceTestBase, IClassFixture<FinanceDatabase>
{
    public RecurringEntryIntegrationTests(FinanceDatabase database) : base(database) =>
        Permissions.UnionWith([FinancePermissions.AccountView, FinancePermissions.JournalEntryView, FinancePermissions.ManualEntryCreate,
            FinancePermissions.ManualEntryValidate]);

    [Fact]
    public async Task A_monthly_template_creates_one_draft_per_due_month_at_month_end()
    {
        var accounts = (await Send(new GetGlAccounts())).ToDictionary(a => a.Code, a => a.Id);
        var journal = (await Send(new GetJournals())).Single(j => j.Code == "DV").Id;
        var center = await CostCenter();

        // Sablonul dezechilibrat e refuzat.
        await Assert.ThrowsAnyAsync<Exception>(() => Send(new SaveRecurringTemplate(null, "Chirie", journal, 1, new DateOnly(2026, 8, 31), null, null,
            [new(accounts["628"], 1, "1000", CostCenterId: center), new(accounts["462"], 2, "900")])));

        var id = await Send(new SaveRecurringTemplate(null, "Chirie depozit", journal, 1, new DateOnly(2026, 8, 31), new DateOnly(2026, 12, 31), "Chirie lunară",
            [new(accounts["628"], 1, "1000", CostCenterId: center), new(accounts["462"], 2, "1000")]));

        // Pana la 15.11: august, septembrie, octombrie (ultima zi a fiecarei luni); a doua rulare nu dubleaza.
        Assert.Equal(3, await Send(new GenerateRecurringEntries(new DateOnly(2026, 11, 15))));
        Assert.Equal(0, await Send(new GenerateRecurringEntries(new DateOnly(2026, 11, 15))));
        var dates = await Dates(id);
        Assert.Equal([new DateTime(2026, 8, 31), new DateTime(2026, 9, 30), new DateTime(2026, 10, 31)], dates);
        var template = Assert.Single(await Send(new GetRecurringTemplates()), t => t.Id == id);
        Assert.Equal(new DateOnly(2026, 11, 30), template.NextDate);

        // Ciorna se valideaza ca orice nota manuala.
        var last = await Send(new GetJournalEntry(template.LastEntryId!.Value));
        Assert.Equal(1, (int)last.Status);
        await Send(new ValidateManualEntry(last.Id, last.RowVersion));

        // Sablonul oprit nu mai genereaza; dupa data de sfarsit, nici cel pornit.
        await Send(new SetRecurringTemplateActive(id, false, template.RowVersion));
        Assert.Equal(0, await Send(new GenerateRecurringEntries(new DateOnly(2027, 3, 1))));
        template = Assert.Single(await Send(new GetRecurringTemplates()), t => t.Id == id);
        await Send(new SetRecurringTemplateActive(id, true, template.RowVersion));
        Assert.Equal(2, await Send(new GenerateRecurringEntries(new DateOnly(2027, 3, 1))));
    }

    [Fact]
    public async Task A_formula_line_takes_its_fraction_of_the_account_balance_and_a_zero_balance_creates_no_draft()
    {
        var accounts = (await Send(new GetGlAccounts())).ToDictionary(a => a.Code, a => a.Id);
        var journal = (await Send(new GetJournals())).Single(j => j.Code == "DV").Id;
        var center = await CostCenter();

        // Fractia mai mare ca 1 si suma fixa pe o linie din sold sunt refuzate.
        await Assert.ThrowsAnyAsync<Exception>(() => Send(new SaveRecurringTemplate(null, "Prea mult", journal, 1, new DateOnly(2026, 6, 30), null, null,
            [new(accounts["628"], 1, null, accounts["471"], 13, 12, CostCenterId: center), new(accounts["471"], 2, null, accounts["471"], 13, 12)])));
        await Assert.ThrowsAnyAsync<Exception>(() => Send(new SaveRecurringTemplate(null, "Fixa", journal, 1, new DateOnly(2026, 6, 30), null, null,
            [new(accounts["628"], 1, "10", accounts["471"], 1, 12, CostCenterId: center), new(accounts["471"], 2, "10")])));

        // 1/12 din soldul 471 la 30.06: cheltuiala lunara a unei cheltuieli inregistrate in avans.
        var saved = await Send(new SaveManualEntry(null, journal, new DateOnly(2026, 6, 10), "Chirie în avans", null,
            [new(accounts["471"], 1, "1200"), new(accounts["462"], 2, "1200")]));
        await Send(new ValidateManualEntry(saved.Id, saved.RowVersion));
        var balance = await Balance471(accounts["471"]);
        var expected = decimal.Round(balance / 12m, 2, MidpointRounding.AwayFromZero);

        var id = await Send(new SaveRecurringTemplate(null, "Chirie în avans", journal, 1, new DateOnly(2026, 6, 30), new DateOnly(2026, 6, 30), "1/12 din 471",
            [new(accounts["628"], 1, null, accounts["471"], 1, 12, CostCenterId: center), new(accounts["471"], 2, null, accounts["471"], 1, 12)]));
        Assert.Equal(1, await Send(new GenerateRecurringEntries(new DateOnly(2026, 7, 1))));

        var template = Assert.Single(await Send(new GetRecurringTemplates()), t => t.Id == id);
        var draft = await Send(new GetJournalEntry(template.LastEntryId!.Value));
        Assert.Equal(2, draft.Lines.Count);
        Assert.All(draft.Lines, l => Assert.Equal(expected, decimal.Parse(l.AmountRon, System.Globalization.CultureInfo.InvariantCulture)));

        // Soldul zero (contul fara miscari): nicio ciorna, dar perioada trece, iar ultima nota ramane.
        var emptyId = await Send(new SaveRecurringTemplate(null, "Gol", journal, 1, new DateOnly(2026, 6, 30), new DateOnly(2026, 6, 30), null,
            [new(accounts["628"], 1, null, accounts["4428"], 1, 12, CostCenterId: center), new(accounts["462"], 2, null, accounts["4428"], 1, 12)]));
        Assert.Equal(0, await Send(new GenerateRecurringEntries(new DateOnly(2026, 7, 1))));
        var empty = Assert.Single(await Send(new GetRecurringTemplates()), t => t.Id == emptyId);
        Assert.Equal(new DateOnly(2026, 7, 31), empty.NextDate);
        Assert.Null(empty.LastEntryId);
    }

    private async Task<decimal> Balance471(int accountId)
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        return await connection.ExecuteScalarAsync<decimal>("""
            SELECT ISNULL(SUM(l.DebitRon - l.CreditRon), 0) FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
            WHERE e.CompanyId = @Company AND l.AccountId = @Account AND e.Status >= 2 AND e.AccountingDate <= '2026-06-30'
            """, new { Company = Database.CompanyId, Account = accountId });
    }

    private async Task<List<DateTime>> Dates(int templateId, int? companyId = null)
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        return (await connection.QueryAsync<DateTime>(
            "SELECT AccountingDate FROM fin.JournalEntry WHERE CompanyId = @Company AND SourceDocumentNumber = @Ref ORDER BY AccountingDate",
            new { Company = companyId ?? Database.CompanyId, Ref = $"Șablon #{templateId}" })).ToList();
    }

    private async Task<int> CostCenter()
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        return await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, IsActive, CreatedBy) VALUES (@Company, 'COST_CENTER', @Code, N'Logistică', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Company = Database.CompanyId, Code = Unique("LG") });
    }

    [Fact]
    public async Task A_template_refuses_the_dimensions_and_the_employee_of_another_company()
    {
        var accounts = (await Send(new GetGlAccounts())).ToDictionary(a => a.Code, a => a.Id);
        var journal = (await Send(new GetJournals())).Single(j => j.Code == "DV").Id;
        Task<int> Dimension(int company, string type) => CompanyRows.DimensionAsync(Database.ConnectionString, company, type);
        SaveRecurringTemplate Template(RecurringLineInput line) =>
            new(null, "SP-25", journal, 1, new DateOnly(2099, 1, 31), null, null, [line, new(accounts["462"], 2, "100")]);

        // SP-25 (R115): altfel sablonul s-ar salva, iar ciorna lui ar fi refuzata abia in jobul de noapte.
        var (own, other) = (Database.CompanyId, Database.OtherCompanyId);
        var line = new RecurringLineInput(accounts["628"], 1, "100");
        RecurringLineInput[] foreign =
        [
            line with { CostCenterId = await Dimension(other, "COST_CENTER") }, line with { ProjectId = await Dimension(other, "PROJECT") },
            line with { WarehouseId = await Dimension(other, "WAREHOUSE") }, line with { SiteId = await Dimension(other, "SITE") },
            line with { EmployeeId = await CompanyRows.EmployeeAsync(Database.ConnectionString, other) },
        ];
        foreach (var refused in foreign)
        {
            Assert.Equal("FIN_INVALID_REFERENCE", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(Template(refused)))).Code);
        }

        await Send(Template(line with
        {
            CostCenterId = await Dimension(own, "COST_CENTER"), ProjectId = await Dimension(own, "PROJECT"), WarehouseId = await Dimension(own, "WAREHOUSE"),
            SiteId = await Dimension(own, "SITE"), EmployeeId = await CompanyRows.EmployeeAsync(Database.ConnectionString, own),
        }));
    }

    [Fact]
    public async Task The_nightly_job_goes_on_with_the_next_company_when_one_fails()
    {
        var accounts = (await Send(new GetGlAccounts())).ToDictionary(a => a.Code, a => a.Id);
        var journal = (await Send(new GetJournals())).Single(j => j.Code == "DV").Id;
        var due = new DateOnly(2026, 11, 30);
        SaveRecurringTemplate Template(string name) =>
            new(null, name, journal, 12, due, due, null, [new(accounts["628"], 1, "100"), new(accounts["462"], 2, "100")]);
        var broken = await Send(Template("Salvat înainte de verificare"));
        var good = await Send(Template("Firma următoare"), companyId: Database.OtherCompanyId);

        // Un sablon salvat inainte de R115, cu centrul de cost al altei firme, opreste numai firma lui; firmele se parcurg dupa Id.
        Assert.True(Database.CompanyId < Database.OtherCompanyId);
        var foreign = await CompanyRows.DimensionAsync(Database.ConnectionString, Database.OtherCompanyId, "COST_CENTER");
        await Query<int>("UPDATE fin.RecurringEntryTemplate SET Lines = JSON_MODIFY(Lines, '$[0].costCenterId', @foreign) WHERE Id = @broken; SELECT 1;", new { foreign, broken });
        await using var provider = CreateServices(s => s.AddSingleton<ISystemContextScope, EnterCompany>());
        var generated = await ActivatorUtilities.CreateInstance<RecurringEntryGeneration>(provider).RunAsync(Ct);
        // Baza e comuna clasei: sablonul stricat nu ramane activ pentru celelalte teste.
        await Query<int>("UPDATE fin.RecurringEntryTemplate SET IsActive = 0 WHERE Id = @broken; SELECT 1;", new { broken });
        Assert.Equal(1, generated);
        Assert.Empty(await Dates(broken));
        Assert.Single(await Dates(good, Database.OtherCompanyId));
    }

    /// <summary>Contextul de sistem al Worker-ului: firma curenta devine cea ceruta de job.</summary>
    private sealed class EnterCompany(ICurrentContext context) : ISystemContextScope
    {
        public void Enter(int companyId, Guid? correlationId = null) => ((FakeContext)context).CompanyId = companyId;
    }
}
