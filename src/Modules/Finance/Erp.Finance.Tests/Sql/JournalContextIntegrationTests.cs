using Dapper;
using Erp.Finance.Application;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Application.Accounts;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Domain.Accounting;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// Machetele c2-01, c2-02, c2-04 (02.02, C2 4.3–4.5): partenerul pe linia notei manuale, tab-urile fisei notei (document sursa, planuri
/// alternative, note legate), registrul-jurnal si contul rolului lipsa setat direct din coada „De contat”, cu reincercarea.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class JournalContextIntegrationTests : FinanceTestBase, IClassFixture<FinanceDatabase>
{
    private static readonly DateOnly Day = new(2026, 11, 13);
    private static long sequence = 800_000;

    public JournalContextIntegrationTests(FinanceDatabase database) : base(database) =>
        Permissions.UnionWith([FinancePermissions.AccountView, FinancePermissions.AccountManage, FinancePermissions.ChartManage, FinancePermissions.MappingManage,
            FinancePermissions.JournalEntryView, FinancePermissions.JournalEntryReverse, FinancePermissions.ManualEntryCreate, FinancePermissions.ManualEntryValidate,
            FinancePermissions.PostingRetry]);

    [Fact]
    [Trait("Criteriu", "02.02-C2-4.3")]
    [Trait("Criteriu", "02.02-C2-4.5")]
    public async Task Manual_entry_keeps_the_partner_and_the_entry_shows_its_alternative_mapping_related_entries_and_the_journal_register()
    {
        var ro = (await Send(new GetGlAccounts())).ToDictionary(x => x.Code, x => x.Id);
        var partner = await NewPartner();
        var center = await CostCenter();
        var chart = await Send(new SaveAltChart(null, Unique("CTX"), "Raportare", 1, "en", false, true, [Database.CompanyId], null));
        var services = (await Send(new SaveAltGlAccount(null, chart.Id, null, "6100", "Services"))).Id;
        await Send(new SaveMappingRule(null, chart.Id, 10, 1, ro["628"], null, null, null, null, 0, null, null, null, null, 0, null, null, null, 0,
            new DateOnly(2026, 1, 1), null, true, null, [new(services, "100")], null));
        var journal = (await Send(new GetJournals())).Single(j => j.Code == "DV").Id;

        // c2-02: partenerul pe linia notei manuale se pastreaza la salvare si validare.
        var draft = await Send(new SaveManualEntry(null, journal, Day, "Servicii", "FX 1", [new(ro["628"], 1, "300", CostCenterId: center), new(ro["462"], 2, "300", PartnerId: partner)]));
        await Send(new ValidateManualEntry(draft.Id, (await Send(new GetJournalEntry(draft.Id))).RowVersion));
        Assert.Equal(partner, (await Send(new GetJournalEntry(draft.Id))).Lines.Single(l => l.Side == 2).PartnerId);

        // c2-01: planurile alternative (628 → 6100, 462 nemapat), apoi nota stornata si stornarea ei, legate in ambele sensuri.
        var context = await Send(new GetJournalEntryContext(draft.Id));
        Assert.Null(context.Source);
        Assert.Contains(context.AltMappings, m => m is { SourceCode: "628", TargetCode: "6100", AmountRon: "300.00" });
        Assert.Contains(context.AltMappings, m => m is { SourceCode: "462", TargetCode: null });
        var reversal = await Send(new ReverseJournalEntry(draft.Id, Day, "Greșeală"));
        Assert.Contains((await Send(new GetJournalEntryContext(draft.Id))).Related, r => r.Id == reversal.Id && r.Relation == 3);
        Assert.Contains((await Send(new GetJournalEntryContext(reversal.Id))).Related, r => r.Id == draft.Id && r.Relation == 2);

        // c2-01: registrul-jurnal al lunii: liniile notelor validate, in ordine cronologica, in Excel.
        var register = await Send(new ExportJournalRegister(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30)));
        Assert.EndsWith(".xlsx", register.FileName, StringComparison.Ordinal);
        Assert.True(register.Content.Length > 0);
        var rows = await QueryList<(string AccountCode, byte Side, decimal AmountRon)>("""
            CREATE TABLE #r (AccountingDate date, JournalCode nvarchar(10), Number int, SourceDocumentType varchar(50), SourceDocumentNumber nvarchar(50),
                Description nvarchar(400), AccountCode nvarchar(20), AccountName nvarchar(200), Side tinyint, AmountRon decimal(19,2));
            INSERT INTO #r EXEC fin.usp_JournalRegister_Get @CompanyId = @Company, @From = '2026-11-01', @To = '2026-11-30';
            SELECT AccountCode, Side, AmountRon FROM #r;
            """, new { Company = Database.CompanyId });
        Assert.Equal(4, rows.Count(r => r.AmountRon is 300m or -300m));
        // Peste limita foii Excel, procedura refuza cu 51859 (FIN_JOURNAL_REGISTER_TOO_LARGE), inainte sa intoarca liniile.
        var tooMany = await Assert.ThrowsAsync<SqlException>(() => QueryList<int>(
            "EXEC fin.usp_JournalRegister_Get @CompanyId = @Company, @From = '2026-11-01', @To = '2026-11-30', @MaxLines = 1;",
            new { Company = Database.CompanyId }));
        Assert.Equal(51859, tooMany.Number);
    }

    [Fact]
    [Trait("Criteriu", "02.02-C2-A6")]
    public async Task A_missing_role_account_is_set_from_the_queue_and_the_retry_posts_the_waiting_documents()
    {
        var ro = (await Send(new GetGlAccounts())).ToDictionary(x => x.Code, x => x.Id);
        var center = await CostCenter();
        await Setting(PostingService.DefaultCostCenterSetting, center.ToString(System.Globalization.CultureInfo.InvariantCulture));
        // Fara contul rolului CustomerReceivable si fara contul implicit al modelului (baza proprie a clasei), factura emisa asteapta in coada
        // cu rolul lipsa.
        await using (var connection = new SqlConnection(Database.ConnectionString))
        {
            await connection.ExecuteAsync("""
                DELETE FROM fin.GlAccountRoleAssignment WHERE Role = 'CustomerReceivable';
                UPDATE fin.PostingModelLine SET DefaultAccountId = NULL WHERE AccountKey = 'PartnerReceivable';
                """);
        }

        var partner = await NewPartner();
        var sale = Sale(partner, 1190m, 190m);
        var queued = await Post(PostingAdapters.SalesInvoice(sale));
        Assert.Equal(PostingFailureReason.AccountNotFound, queued.Reason);
        var item = (await Send(new GetPostingQueue())).Single(i => i.EventId == sale.EventId);
        Assert.Equal("CustomerReceivable", item.MissingRole);

        // c2-04: „Salvează contul și reîncearcă”: rolul primeste 4111 pe firma, iar reincercarea conteaza factura.
        var roles = await Send(new SetGlAccountRole("CustomerReceivable", ro["4111"]));
        Assert.Contains(roles, r => r is { Role: "CustomerReceivable", CompanyId: not null, PartnerKind: null } && r.AccountId == ro["4111"]);
        var retried = await Send(new RetryPostingQueue(null, PostingFailureReason.AccountNotFound));
        Assert.True(retried.Posted >= 1);
        Assert.Equal((byte)2, await Query<byte>("SELECT Status FROM fin.PostingQueue WHERE EventId = @Id", new { Id = sale.EventId }));
    }

    private Task<PostingOutcome> Post(PostingRequest request) => InTransaction(sp => sp.GetRequiredService<PostingService>().PostAsync(request, Ct));

    private FacturaEmisa Sale(int partner, decimal total, decimal vat)
    {
        var id = Interlocked.Increment(ref sequence);
        return new FacturaEmisa(id, partner, $"FV-{id}", Day, Day, "RON", 1m, total, total, vat, vat, false, false, null, false,
            [new InvoiceDueDate(Day.AddDays(30), total)], null, null, EInvoiceStatus.Accepted, null) { CompanyId = Database.CompanyId };
    }

    private async Task Setting(string code, string value)
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        await connection.ExecuteAsync("""
            MERGE fin.CompanySetting AS t USING (SELECT @Company AS CompanyId, @Code AS Code) AS s ON t.CompanyId = s.CompanyId AND t.Code = s.Code
            WHEN MATCHED THEN UPDATE SET Value = @Value
            WHEN NOT MATCHED THEN INSERT (CompanyId, Code, Value, ModifiedBy) VALUES (@Company, @Code, @Value, 1);
            """, new { Company = Database.CompanyId, Code = code, Value = value });
    }

    private async Task<int> NewPartner()
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        return await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
            VALUES (@Code, N'Partener Fișă SRL', 1, @FiscalCode, 1, 1, 1, N'Str. Mare 1', N'Cluj-Napoca', N'CJ', 'RO', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Code = Unique("PF-"), FiscalCode = Random.Shared.Next(10_000_000, 99_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture) });
    }

    private async Task<int> CostCenter()
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        return await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, IsActive, CreatedBy) VALUES (@Company, 'COST_CENTER', @Code, N'Sediu', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Company = Database.CompanyId, Code = Unique("SD") });
    }
}
