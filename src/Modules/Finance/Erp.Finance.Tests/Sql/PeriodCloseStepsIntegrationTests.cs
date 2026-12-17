using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Application.Accounts;
using Erp.Finance.Application.Periods;
using Erp.Finance.Contracts.Periods;
using Erp.Finance.Infrastructure.Periods;
using Erp.Finance.Application.Settlement;
using Erp.Finance.Contracts.Settlement;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// Restul listei de verificari la inchiderea lunii (02.02, C3 3.2–3.4; Fin 1.25): pasii proprii ai clientului si confirmarea lor, inchiderea
/// operativa automata, pasii BANK_STATEMENTS si FX_REVALUATION si concordantele bancilor, avansurilor 542 si TVA neexigibile 4428.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class PeriodCloseStepsIntegrationTests : BankTestBase, IClassFixture<FinanceDatabase>
{
    public PeriodCloseStepsIntegrationTests(FinanceDatabase database) : base(database) =>
        Permissions.UnionWith([FinancePermissions.AccountView, FinancePermissions.JournalEntryView, FinancePermissions.ManualEntryCreate,
            FinancePermissions.ManualEntryValidate, FinancePermissions.ManualEntryControlledAccounts, FinancePermissions.PeriodView,
            FinancePermissions.PeriodSoftClose, FinancePermissions.PeriodClose, FinancePermissions.PeriodManageChecklist, FinancePermissions.FiscalYearClose]);

    [Fact]
    [Trait("Criteriu", "02.02-C3-3.3")]
    [Trait("Criteriu", "02.02-C3-3.2")]
    public async Task Client_steps_block_until_confirmed_and_the_month_is_soft_closed_automatically()
    {
        await EnsureYear();

        // Pasul propriu nou; codul nu se repeta, iar pasii blocanti livrati nu se opresc (cei de avertisment da).
        var checklist = await Send(new SaveCloseStep("INVENTAR_CASA", "Inventarul casei la sfârșit de lună", "Proces-verbal atașat", 200, true, null));
        var own = checklist.Steps.Single(s => s.Code == "INVENTAR_CASA");
        Assert.Equal((false, true, (CloseCheckSeverity?)null), (own.IsSystem, own.CanDeactivate, own.Severity));
        Assert.Equal("FIN_CLOSE_STEP_EXISTS", (await Assert.ThrowsAsync<ErpException>(() =>
            Send(new SaveCloseStep("INVENTAR_CASA", "Altul", null, 210, true, null)))).Code);
        var queue = checklist.Steps.Single(s => s.Code == "POSTING_QUEUE");
        Assert.False(queue.CanDeactivate);
        Assert.Equal("FIN_CLOSE_STEP_REQUIRED", (await Assert.ThrowsAsync<ErpException>(() =>
            Send(new SaveCloseStep(queue.Code, queue.Name, null, queue.SortOrder, false, queue.RowVersion)))).Code);
        var abnormal = checklist.Steps.Single(s => s.Code == "ABNORMAL_BALANCES");
        Assert.True(abnormal.CanDeactivate);
        checklist = await Send(new SaveCloseStep(abnormal.Code, abnormal.Name, null, abnormal.SortOrder, false, abnormal.RowVersion));
        abnormal = checklist.Steps.Single(s => s.Code == "ABNORMAL_BALANCES");
        Assert.False(abnormal.IsActive);
        await Send(new SaveCloseStep(abnormal.Code, abnormal.Name, null, abnormal.SortOrder, true, abnormal.RowVersion));

        // Inchiderea operativa automata din ziua 5 a lunii urmatoare: pe 4 februarie nimic, pe 5 ianuarie trece in Inchisa operativ.
        Assert.Null((await Send(new GetCloseChecklist())).AutoSoftCloseDay);
        Assert.Equal(5, (await Send(new SaveAutoSoftCloseDay(5))).AutoSoftCloseDay);
        await using (var provider = CreateServices(s => s.AddSingleton<ISystemContextScope, NoSystemContext>()))
        {
            var job = ActivatorUtilities.CreateInstance<AutoSoftCloseJob>(provider);
            Assert.Equal(0, await job.RunAsync(new DateOnly(2026, 2, 4), Ct));
            Assert.Equal(1, await job.RunAsync(new DateOnly(2026, 2, 5), Ct));
        }

        var january = Period(await Send(new GetAccountingPeriods()), 1);
        Assert.Equal(PeriodState.SoftClosed, january.Status);

        // Pasul propriu blocheaza pana e confirmat pe luna; confirmarea se poate anula; doar pasii proprii activi se confirma.
        var run = await Send(new RunPeriodClose(january.Id));
        var step = run.Steps.Single(s => s.StepCode == "INVENTAR_CASA");
        Assert.Equal((CloseCheckOutcome.Failed, false), (step.Outcome, run.CanClose));
        Assert.Equal("Proces-verbal atașat", Assert.Single(step.Issues).Message);
        Assert.Equal("FIN_CLOSE_STEP_NOT_FOUND", (await Assert.ThrowsAsync<ErpException>(() =>
            Send(new ConfirmCloseStep(january.Id, "POSTING_QUEUE", true, null)))).Code);
        Assert.True(await Send(new ConfirmCloseStep(january.Id, "INVENTAR_CASA", true, "PV 12/31.01")));
        run = await Send(new RunPeriodClose(january.Id));
        step = run.Steps.Single(s => s.StepCode == "INVENTAR_CASA");
        Assert.Equal(CloseCheckOutcome.Ok, step.Outcome);
        Assert.Contains("PV 12/31.01", step.Summary, StringComparison.Ordinal);
        await Send(new ConfirmCloseStep(january.Id, "INVENTAR_CASA", false, null));
        Assert.Equal(CloseCheckOutcome.Failed, (await Send(new RunPeriodClose(january.Id))).Steps.Single(s => s.StepCode == "INVENTAR_CASA").Outcome);

        // Pasul propriu oprit nu mai apare in lista.
        own = (await Send(new GetCloseChecklist())).Steps.Single(s => s.Code == "INVENTAR_CASA");
        await Send(new SaveCloseStep(own.Code, own.Name, own.Description, own.SortOrder, false, own.RowVersion));
        Assert.DoesNotContain((await Send(new RunPeriodClose(january.Id))).Steps, s => s.StepCode == "INVENTAR_CASA");
    }

    [Fact]
    [Trait("Criteriu", "02.02-C3-3.4")]
    public async Task Banks_advances_and_pending_vat_are_reconciled_and_statements_and_revaluation_are_checked()
    {
        await EnsureYear();
        var march = Period(await Send(new GetAccountingPeriods()), 3);
        var marchEnd = new DateOnly(2026, 3, 31);
        var a = (await Send(new GetGlAccounts())).ToDictionary(x => x.Code, x => x.Id);
        var journal = (await Send(new GetJournals())).Single(j => j.Code == "DV").Id;

        // Banca: extrasul se opreste la 15.03 (pasul esueaza), soldul lui 1.000 fata de contul fara note (diferenta).
        var (bank, _) = await NewBank();
        await Execute("UPDATE fin.TreasuryAccount SET GlAccountCode = N'5121' WHERE Id = @Id AND GlAccountCode IS NULL", new { Id = bank });
        var bankCode = await Query<string>("SELECT GlAccountCode FROM fin.TreasuryAccount WHERE Id = @Id", new { Id = bank });
        var statement = await Scalar("""
            INSERT INTO fin.BankStatement (CompanyId, TreasuryAccountId, StatementNo, StatementDate, PeriodFrom, PeriodTo, CurrencyCode, OpeningBalance, ClosingBalance,
                Source, CreatedBy)
            VALUES (@Company, @Bank, N'E-03', '2026-03-15', '2026-03-01', '2026-03-15', 'RON', 0, 1000, 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Company = Database.CompanyId, Bank = bank });
        var bankStep = (await Send(new RunPeriodClose(march.Id))).Steps.Single(s => s.StepCode == "BANK_STATEMENTS");
        Assert.Equal((CloseCheckOutcome.Failed, true), (bankStep.Outcome, bankStep.AllowOverride));
        Assert.Contains("15.03.2026", Assert.Single(bankStep.Issues).Message, StringComparison.Ordinal);
        var bankRow = (await Send(new GetReconciliation(marchEnd))).Single(r => r.Area == 6 && r.KeyId == bank);
        Assert.Equal(("0.00", "1000.00", "-1000.00"), (bankRow.Ledger, bankRow.Subledger, bankRow.Difference));

        await Execute("UPDATE fin.BankStatement SET PeriodTo = '2026-03-31', StatementDate = '2026-03-31' WHERE Id = @Id", new { Id = statement });
        await Entry(journal, new DateOnly(2026, 3, 10), [new(AccountId(a, bankCode), 1, "1000"), new(a["462"], 2, "1000")]);
        Assert.DoesNotContain(await Send(new GetReconciliation(marchEnd)), r => r.Area == 6 && r.KeyId == bank);

        // Avansul pe angajat (542) si TVA neexigibila pe partener (4428), puse cu note manuale, fara documentele evidentei: diferente.
        var employee = await Scalar("""
            INSERT INTO core.Employee (CompanyId, EmployeeNo, FirstName, LastName, IsActive, CreatedBy) VALUES (@Company, @No, N'Ion', N'Avansat', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Company = Database.CompanyId, No = Unique("M") });
        var partner = await Scalar("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
            VALUES (@Code, N'Client TVA la încasare', 1, @FiscalCode, 1, 1, 1, N'Str. Mare 1', N'Cluj-Napoca', N'CJ', 'RO', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Code = Unique("RP-"), FiscalCode = Random.Shared.Next(10_000_000, 99_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture) });
        await Entry(journal, new DateOnly(2026, 3, 12), [new(a["542"], 1, "500", EmployeeId: employee), new(a["462"], 2, "500")]);
        await Entry(journal, new DateOnly(2026, 3, 12), [new(a["4428"], 1, "190", PartnerId: partner), new(a["462"], 2, "190")]);
        var rows = await Send(new GetReconciliation(marchEnd));
        var advance = rows.Single(r => r.Area == 7 && r.KeyId == employee);
        Assert.Equal(("500.00", "0.00", "Avansat Ion"), (advance.Ledger, advance.Subledger, advance.KeyName));
        var vat = rows.Single(r => r.Area == 8 && r.KeyId == partner);
        Assert.Equal(("190.00", "0.00"), (vat.Ledger, vat.Subledger));
        var reconciliation = (await Send(new RunPeriodClose(march.Id))).Steps.Single(s => s.StepCode == "RECONCILIATION");
        Assert.Contains(reconciliation.Issues, i => i.Message.StartsWith("Avansuri spre decontare", StringComparison.Ordinal));
        Assert.Contains(reconciliation.Issues, i => i.Message.StartsWith("TVA neexigibilă", StringComparison.Ordinal));

        // R123 (N5.6, SP-24): factura contata pe furnizorul unit si plata pe cel pastrat dau un sold 401 debitor fals numai pana la unire.
        async Task<int> Supplier(string name) => await Scalar("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
            VALUES (@Code, @Name, 1, @FiscalCode, 0, 1, 1, N'Str. Mare 1', N'Cluj-Napoca', N'CJ', 'RO', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Code = Unique("RP-"), Name = name, FiscalCode = Unique("R") });
        var (keptSupplier, mergedSupplier) = (await Supplier("Furnizor păstrat la închidere"), await Supplier("Furnizor unit la închidere"));
        await Entry(journal, new DateOnly(2026, 3, 14), [new(a["462"], 1, "800"), new(a["401"], 2, "800", PartnerId: mergedSupplier)]);
        await Entry(journal, new DateOnly(2026, 3, 15), [new(a["401"], 1, "800", PartnerId: keptSupplier), new(a["462"], 2, "800")]);
        async Task<bool> Abnormal() => (await Send(new RunPeriodClose(march.Id))).Steps.Single(s => s.StepCode == "ABNORMAL_BALANCES").Issues
            .Any(i => i.Message.Contains("la închidere", StringComparison.Ordinal));
        Assert.True(await Abnormal());
        await MergePartners(keptSupplier, mergedSupplier);
        Assert.False(await Abnormal());

        // TVA-ul neexigibil (zona 8) la fel: 4428 e pe partenerul pastrat (190, mai sus), iar partida cu TVA la incasare pe cel unit.
        var mergedVat = await Supplier("Furnizor unit cu TVA la încasare");
        var vatDay = new DateOnly(2026, 3, 12);
        await InTransaction(sp => sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync(new FacturaFurnizorValidata(970_001, mergedVat, "FF TVI 1", vatDay, vatDay, "RON", 1m,
            1190m, 1190m, 190m, 190m, true, false, null, false, [new InvoiceDueDate(vatDay.AddDays(30), 1190m)], null, null, EInvoiceStatus.ReceivedFromSpv, null)
            { CompanyId = Database.CompanyId }, Ct));
        async Task<IEnumerable<(int, string)>> PendingVat() => (await Send(new GetReconciliation(marchEnd))).Where(r => r.Area == 8).Select(r => (r.KeyId, r.Difference))
            .OrderBy(r => r.KeyId);
        Assert.Equal([(partner, "190.00"), (mergedVat, "-190.00")], await PendingVat());
        await MergePartners(partner, mergedVat);
        Assert.Empty(await PendingVat());

        // Reevaluarea: un sold in valuta pe 5124 cere reevaluarea validata a lunii; cu rularea validata pasul trece.
        await Execute("UPDATE fin.GlAccount SET CurrencyMode = 1 WHERE Id = @Id", new { Id = a["5124"] });
        await Entry(journal, new DateOnly(2026, 3, 5), [new(a["5124"], 1, "4975", "EUR", "1000"), new(a["462"], 2, "4975")]);
        var fx = (await Send(new RunPeriodClose(march.Id))).Steps.Single(s => s.StepCode == "FX_REVALUATION");
        Assert.Equal(CloseCheckOutcome.Failed, fx.Outcome);
        await Execute("""
            INSERT INTO fin.FxRevaluationRun (CompanyId, PeriodYear, PeriodMonth, RevaluationDate, RateDate, Number, Status, IncludesAdvances, GeneratedAt, CreatedBy)
            VALUES (@Company, 2026, 3, '2026-03-31', '2026-03-31', N'RV-03', 2, 0, SYSUTCDATETIME(), 1);
            """, new { Company = Database.CompanyId });
        Assert.Equal(CloseCheckOutcome.Ok, (await Send(new RunPeriodClose(march.Id))).Steps.Single(s => s.StepCode == "FX_REVALUATION").Outcome);
        Assert.Equal(CloseCheckOutcome.Ok, (await Send(new RunPeriodClose(march.Id))).Steps.Single(s => s.StepCode == "BANK_STATEMENTS").Outcome);
    }

    private static AccountingPeriodDto Period(IReadOnlyList<FiscalYearDto> years, int month) => years.Single(y => y.Year == 2026).Periods.Single(p => p.PeriodNo == month);

    private static int AccountId(Dictionary<string, int> accounts, string code) => accounts[code];

    private async Task EnsureYear()
    {
        if (!(await Send(new GetAccountingPeriods())).Any(y => y.Year == 2026))
        {
            await Send(new CreateFiscalYear(2026));
        }
    }

    private async Task Entry(int journal, DateOnly day, JournalLineInput[] lines)
    {
        var draft = await Send(new SaveManualEntry(null, journal, day, "Test concordanțe", null, lines));
        await Send(new ValidateManualEntry(draft.Id, (await Send(new GetJournalEntry(draft.Id))).RowVersion));
    }

    private async Task Execute(string sql, object? parameters = null)
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        await connection.ExecuteAsync(sql, parameters);
    }

    private async Task<int> Scalar(string sql, object parameters)
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        return await connection.ExecuteScalarAsync<int>(sql, parameters);
    }

    /// <summary>Contextul de sistem al jobului: in test, contextul firmei de test ramane cel fix.</summary>
    private sealed class NoSystemContext : ISystemContextScope
    {
        public void Enter(int companyId, Guid? correlationId = null)
        {
        }
    }
}
