using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Application.Accounts;
using Erp.Finance.Application.Declarations;
using Erp.Finance.Application.Periods;
using Erp.Finance.Application.Reporting;
using Erp.Finance.Contracts.Periods;
using Microsoft.Data.SqlClient;

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// Inchiderea anului, pasii 1 si 6 (02.02, C3 3.6; Fin 1.27): decembrie nu se inchide pana nu e contat impozitul pe profit al anului (pasul
/// PROFIT_TAX), iar dupa inchiderea anului sablonul „Repartizarea profitului” scrie nota ciorna 1171 = 457, 1068, cu hotararea AGA atasata.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ProfitAppropriationIntegrationTests : FinanceTestBase, IClassFixture<FinanceDatabase>
{
    public ProfitAppropriationIntegrationTests(FinanceDatabase database) : base(database) =>
        Permissions.UnionWith([FinancePermissions.AccountView, FinancePermissions.JournalEntryView, FinancePermissions.ManualEntryCreate,
            FinancePermissions.ManualEntryValidate, FinancePermissions.ManualEntryControlledAccounts, FinancePermissions.PeriodView, FinancePermissions.PeriodSoftClose,
            FinancePermissions.PeriodClose, FinancePermissions.FiscalYearClose, FinancePermissions.ProfitTaxManage, FinancePermissions.TaxView,
            FinancePermissions.ReportTrialBalance]);

    [Fact]
    public async Task December_waits_for_the_profit_tax_and_the_agm_decision_drafts_the_appropriation_of_the_retained_profit()
    {
        await Send(new CreateFiscalYear(2026));
        await Send(new CreateFiscalYear(2027));
        var a = (await Send(new GetGlAccounts())).ToDictionary(x => x.Code, x => x.Id);
        var journal = (await Send(new GetJournals())).Single(j => j.Code == "DV").Id;
        var center = await Scalar("""
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, IsActive, CreatedBy) VALUES (@Company, 'COST_CENTER', @Code, N'Sediu', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Company = Database.CompanyId, Code = Unique("PA") });
        var partner = await Scalar("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
            VALUES (@Code, N'Asociat SRL', 1, N'11223344', 0, 1, 1, N'Str. Mare 1', N'Cluj-Napoca', N'CJ', 'RO', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Code = Unique("AS-") });
        await Entry(journal, new DateOnly(2026, 1, 1), [new(a["5121"], 1, "200000"), new(a["1012"], 2, "200000")]);
        await Entry(journal, new DateOnly(2026, 12, 10), [new(a["5121"], 1, "100000"), new(a["707"], 2, "100000", CostCenterId: center)]);
        await Entry(journal, new DateOnly(2026, 12, 15), [new(a["628"], 1, "40000", CostCenterId: center), new(a["5121"], 2, "40000")]);
        for (var month = 1; month <= 11; month++)
        {
            var p = await Period(month);
            await Send(new ClosePeriod(p.Id, p.RowVersion));
        }

        // Pasul 1: decembrie nu se inchide fara impozitul pe profit contat; dupa contare (16% din 60.000 = 9.600) se inchide.
        var december = await Period(12);
        await Send(new SoftClosePeriod(december.Id, december.RowVersion));
        december = await Period(12);
        var blocked = await Assert.ThrowsAsync<ErpException>(() => Send(new ClosePeriod(december.Id, december.RowVersion)));
        Assert.Equal("FIN_PERIOD_CLOSE_BLOCKED", blocked.Code);
        var run = await Send(new RunPeriodClose(december.Id));
        Assert.Contains(run.Steps, s => s is { StepCode: "PROFIT_TAX", Outcome: CloseCheckOutcome.Failed });
        await Send(new CalculateProfitTax(2026, 4));
        Assert.Equal("9600.00", (await Send(new GetProfitTax(2026, 4)))!.TaxDue);
        await Send(new PostProfitTax(2026, 4));
        december = await Period(12);
        await Send(new ClosePeriod(december.Id, december.RowVersion));

        // Pasul 6: repartizarea cere anul inchis.
        var decision = "%PDF-1.4 hotarare AGA"u8.ToArray();
        DraftProfitAppropriation Draft(params AppropriationLineInput[] lines) =>
            new(2026, journal, new DateOnly(2027, 4, 20), "3/2027", lines, "hotarare AGA.pdf", decision);
        var open = await Assert.ThrowsAsync<ErpException>(() => Send(Draft(new AppropriationLineInput(a["1068"], "1000"))));
        Assert.Equal("FIN_APPROPRIATION_YEAR_OPEN", open.Code);
        await Send(new CloseFiscalYear(2026));

        // Doar conturile 457, 106x, 1012; cel mult profitul ramas in 1171 (60.000 − 9.600 = 50.400).
        await Assert.ThrowsAsync<ErpValidationException>(() => Send(Draft(new AppropriationLineInput(a["5121"], "1000"))));
        var exceeds = await Assert.ThrowsAsync<ErpException>(() => Send(Draft(new AppropriationLineInput(a["457"], "50400.01", partner))));
        Assert.Equal("FIN_APPROPRIATION_EXCEEDS", exceeds.Code);

        var saved = await Send(Draft(new AppropriationLineInput(a["457"], "30000", partner), new AppropriationLineInput(a["1068"], "20400")));
        var entry = await Send(new GetJournalEntry(saved.EntryId));
        Assert.Equal(new DateOnly(2027, 4, 20), entry.AccountingDate);
        var list = Assert.Single(await Send(new GetProfitAppropriations(2026)));
        Assert.Equal((saved.Id, "50400.00", "3/2027", (byte)1, "hotarare AGA.pdf"), (list.Id, list.AmountRon, list.DecisionNumber, list.EntryStatus, list.AttachmentName));
        Assert.Equal(decision, (await Send(new GetProfitAppropriationDecision(2026, saved.Id))).Content);

        // O a doua hotarare nu mai are profit de repartizat cat timp prima e in ciorna; validata, 1171 ramane la zero.
        var again = await Assert.ThrowsAsync<ErpException>(() => Send(Draft(new AppropriationLineInput(a["1068"], "1"))));
        Assert.Equal("FIN_APPROPRIATION_EXCEEDS", again.Code);
        await Send(new ValidateManualEntry(saved.EntryId, entry.RowVersion));
        var april = (await Send(new RunTrialBalance(new DateOnly(2027, 1, 1), new DateOnly(2027, 4, 30)))).Rows.ToDictionary(r => r.AccountCode);
        Assert.Equal(("0.00", "0.00"), (april["1171"].ClosingDebit, april["1171"].ClosingCredit));
        Assert.Equal(("30000.00", "20400.00"), (april["457"].ClosingCredit, april["1068"].ClosingCredit));
    }

    private async Task<AccountingPeriodDto> Period(int month) =>
        (await Send(new GetAccountingPeriods())).Single(y => y.Year == 2026).Periods.Single(p => p.PeriodNo == month);

    private async Task Entry(int journal, DateOnly day, JournalLineInput[] lines)
    {
        var draft = await Send(new SaveManualEntry(null, journal, day, "Test repartizare", null, lines));
        await Send(new ValidateManualEntry(draft.Id, (await Send(new GetJournalEntry(draft.Id))).RowVersion));
    }

    private async Task<int> Scalar(string sql, object parameters)
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        return await connection.ExecuteScalarAsync<int>(sql, parameters);
    }
}
