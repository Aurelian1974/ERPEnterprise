using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application;
using Erp.Finance.Application.Periods;
using Erp.Finance.Application.Reporting;
using Erp.Finance.Application.Settlement;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Domain.Settlement;
using Microsoft.Extensions.DependencyInjection;
using Erp.Finance.Contracts.Periods;
using Microsoft.Data.SqlClient;

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// Soldurile initiale la punerea in functiune (02.02, C3 3.7, decizia 7): balanta dezechilibrata refuzata, furnizorii diferiti de partide refuzati,
/// pornirea in aprilie cu soldurile initiale si rulajele cumulate in balanta, lunile de dinainte inchise ca importate, anularea.
/// </summary>
[Trait("Category", "Integration")]
public sealed class OpeningBalanceImportIntegrationTests : BankTestBase, IClassFixture<FinanceDatabase>
{
    private static readonly DateOnly April = new(2026, 4, 1);

    public OpeningBalanceImportIntegrationTests(FinanceDatabase database) : base(database) =>
        Permissions.UnionWith([FinancePermissions.OpeningBalanceImport, FinancePermissions.PeriodView, FinancePermissions.FiscalYearClose,
            FinancePermissions.ReportTrialBalance]);

    [Fact]
    [Trait("Criteriu", "02.02-F3-4.9")]
    public async Task The_open_item_import_report_compares_each_role_with_the_starting_trial_balance()
    {
        await Send(new CreateFiscalYear(2026));
        var supplier = await Scalar("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
            VALUES (@Code, N'Furnizor Comparat SRL', 1, N'55667799', 0, 1, 1, N'Str. Mare 2', N'Cluj-Napoca', N'CJ', 'RO', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Code = Unique("FC-") });
        var code = await Text("SELECT Code FROM core.Partner WHERE Id = @Id", new { Id = supplier });

        // Balanta de pornire: 401 are 595 lei credit la furnizor; fisierul de partide aduce doar 500.
        await Send(new ImportOpeningBalances(April, "balanta.xlsx", [Row(1, "628", td: "595", cd: "595"), Row(2, "401", tc: "595", cc: "595", partner: supplier)]));
        async Task<OpeningImportDto> Upload(string number, string open)
        {
            var file = await InTransaction(sp => Task.FromResult(sp.GetRequiredService<ISpreadsheetFiles>().Write(OpeningSheet.SheetName, OpeningSheet.Columns,
                [[code, "Furnizor", "Factură", number, "2026-03-20", "2026-04-20", "RON", null, open, open, "Nu", null]], OpeningSheet.Lists)));
            return await Send(new UploadOpeningBalances("partide.xlsx", Convert.ToBase64String(file)));
        }

        var first = (await Upload("FF-1", "500")).Checks.Single(c => c.Role == PartnerRole.Supplier);
        Assert.Equal((April, "-500.00", "-595.00", "95.00", false), (first.StartDate, first.ImportedRon, first.BalanceRon, first.DifferenceRon, first.Matches));

        // Dupa import, al doilea fisier cu restul de 95 aduce totalul (partidele existente + fisierul) la soldul balantei.
        var job = await Upload("FF-1", "500");
        while (!(await Send(new ImportOpeningOpenItems(job.JobId))).Done)
        {
        }

        var second = (await Upload("FF-2", "95")).Checks.Single(c => c.Role == PartnerRole.Supplier);
        Assert.Equal(("-595.00", "0.00", true), (second.ImportedRon, second.DifferenceRon, second.Matches));
        // Partida preluata ar schimba concordanta verificata de celelalte teste ale clasei, dupa ordinea rularii.
        Assert.Equal(1, await Scalar("DELETE FROM fin.OpenItem WHERE PartnerId = @Id; SELECT @@ROWCOUNT;", new { Id = supplier }));
    }

    [Fact]
    [Trait("Criteriu", "02.02-C3-A11")]
    [Trait("Criteriu", "R222")]
    public async Task An_unbalanced_or_mismatching_import_is_refused_and_a_mid_year_start_carries_opening_balances_and_turnovers()
    {
        await Send(new CreateFiscalYear(2026));
        var supplier = await Scalar("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
            VALUES (@Code, N'Furnizor Preluat SRL', 1, N'55667788', 0, 1, 1, N'Str. Mare 1', N'Cluj-Napoca', N'CJ', 'RO', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Code = Unique("FP-") });

        // Dezechilibrata: 51914.
        var unbalanced = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ImportOpeningBalances(April, "balanta.xlsx",
            [Row(1, "5121", od: "100", cd: "100"), Row(2, "1012", oc: "90", cc: "90")])));
        Assert.Equal("FIN_OPENING_BALANCE_UNBALANCED", unbalanced.Code);

        // R222: contul scris gresit in fisier apare intreg in mesaj, si cu „%” (THROW il citeste ca format).
        var unknown = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ImportOpeningBalances(April, "balanta.xlsx", [Row(1, "628%", od: "1", cd: "1")])));
        Assert.Equal("Rândul 1: contul 628% nu există, are analitice sau e inactiv.", unknown.Message);

        // 401 pe furnizor fara partida preluata in F3: validarea e refuzata (51915) si nimic nu ramane scris.
        var mismatch = await Send(new ImportOpeningBalances(April, "balanta.xlsx", [Row(1, "628", td: "595", cd: "595"), Row(2, "401", tc: "595", cc: "595", partner: supplier)]));
        var refused = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ValidateOpeningBalances(mismatch)));
        Assert.Equal("FIN_OPENING_BALANCE_SUBLEDGER_MISMATCH", refused.Code);
        Assert.StartsWith("Furnizori · ", refused.Message, StringComparison.Ordinal);
        Assert.EndsWith(": soldul importat -595.00 RON, evidența preluată 0.00 RON.", refused.Message, StringComparison.Ordinal);

        // R132: diferenta din alta zona decat clientii si furnizorii e numita dupa zona ei (aici TVA-ul neexigibil, fara partida cu TVA la incasare), nu „Casa”.
        var pending = await Send(new ImportOpeningBalances(April, "balanta.xlsx", [Row(1, "628", td: "19", cd: "19"), Row(2, "4428", tc: "19", cc: "19", partner: supplier)]));
        var vat = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ValidateOpeningBalances(pending)));
        Assert.Equal("FIN_OPENING_BALANCE_SUBLEDGER_MISMATCH", vat.Code);
        Assert.StartsWith("TVA neexigibilă (4428) · ", vat.Message, StringComparison.Ordinal);

        // R166: contul bancar in valuta se compara in moneda lui, iar mesajul o spune la ambele sume.
        var (euroBank, _) = await NewBank("EUR");
        var bankCode = await Text("""
            UPDATE fin.TreasuryAccount SET GlAccountCode = N'5124' WHERE Id = @Id AND GlAccountCode IS NULL;
            UPDATE fin.GlAccount SET CurrencyMode = 1 WHERE Code = N'5124';
            SELECT GlAccountCode FROM fin.TreasuryAccount WHERE Id = @Id;
            """, new { Id = euroBank });
        var statement = await Scalar("""
            INSERT INTO fin.BankStatement (CompanyId, TreasuryAccountId, StatementNo, StatementDate, PeriodFrom, PeriodTo, CurrencyCode, OpeningBalance, ClosingBalance,
                Source, CreatedBy)
            VALUES (@Company, @Bank, N'E-03', '2026-03-31', '2026-03-01', '2026-03-31', 'EUR', 0, 90, 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Company = Database.CompanyId, Bank = euroBank });
        var euro = await Send(new ImportOpeningBalances(April, "balanta.xlsx",
            [new(1, bankCode, null, "EUR", "100", "500", "0", "0", "0", "500", "0"), Row(2, "1012", oc: "500", cc: "500")]));
        var inEuro = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ValidateOpeningBalances(euro)));
        Assert.StartsWith("Bănci · ", inEuro.Message, StringComparison.Ordinal);
        Assert.EndsWith(": soldul importat 100.00 EUR, evidența preluată 90.00 EUR.", inEuro.Message, StringComparison.Ordinal);
        await Scalar("DELETE FROM fin.BankStatement WHERE Id = @Id; SELECT 0;", new { Id = statement });
        Assert.Equal(0, await Scalar("SELECT COUNT(*) FROM fin.JournalEntry WHERE SourceDocumentType = 'Finance.OpeningBalanceImport'", new { }));

        // Pornirea in aprilie: soldurile initiale ale anului si rulajele ianuarie–martie intra in balanta lui aprilie; lunile de dinainte sunt importate.
        var id = await Send(new ImportOpeningBalances(April, "balanta.xlsx",
        [
            Row(1, "5121", od: "10000", td: "5000", tc: "3000", cd: "12000"), Row(2, "1012", oc: "10000", cc: "10000"),
            Row(3, "628", td: "2000", cd: "2000"), Row(4, "462", tc: "4000", cc: "4000"),
        ]));
        await Send(new ValidateOpeningBalances(id));
        var bank = (await Send(new RunTrialBalance(April, new DateOnly(2026, 4, 30)))).Rows.Single(r => r.AccountCode == "5121");
        Assert.Equal(("10000.00", "5000.00", "3000.00", "12000.00"), (bank.OpeningDebit, bank.PriorDebit, bank.PriorCredit, bank.ClosingDebit));
        var year = (await Send(new GetAccountingPeriods())).Single(y => y.Year == 2026);
        Assert.All(year.Periods.Where(p => p.PeriodNo < 4), p => Assert.Equal((PeriodState.Closed, true), (p.Status, p.IsImported)));
        Assert.Equal(PeriodState.Open, year.Periods.Single(p => p.PeriodNo == 4).Status);
        Assert.Equal((byte)2, (await Send(new GetOpeningBalances()))!.Status);

        // Anularea, cat timp aprilie nu are note: notele dispar, lunile se redeschid.
        await Send(new CancelOpeningBalances(id));
        Assert.Empty((await Send(new RunTrialBalance(April, new DateOnly(2026, 4, 30)))).Rows);
        Assert.All((await Send(new GetAccountingPeriods())).Single(y => y.Year == 2026).Periods, p => Assert.Equal(PeriodState.Open, p.Status));
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-A13")]
    public async Task Two_companies_import_the_same_partner_document_and_role_each_with_its_own_open_item()
    {
        // Partenerii sunt comuni firmelor (SP-25): aceeasi partida de sold initial, in doua firme, sunt doua partide (R127); reluarea nu dubleaza.
        var partner = await Scalar("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
            VALUES (@Code, N'Client Comun SRL', 1, @Fiscal, 1, 0, 1, N'Str. Mare 3', N'Cluj-Napoca', N'CJ', 'RO', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Code = Unique("CC-"), Fiscal = Unique("RO9") });
        var date = new DateOnly(2025, 12, 31);
        OpeningItemRow[] rows = [new(1, partner, PartnerRole.Customer, OpenItemKind.OpeningBalance, "SI-COMUN", "SI-COMUN", date, date, "RON", 1m, 700m, 700m, 0m, false)];
        // Nu in firma implicita: partida ar ramane in evidenta ei si ar schimba concordanta verificata de celelalte teste ale clasei, dupa ordinea rularii.
        Task<int> Import(int company) => InTransaction(sp => sp.GetRequiredService<Application.Settlement.IOpeningBalanceStore>().ImportAsync(company, rows, 1, Ct));

        Assert.Equal((1, 1, 0, 0), (await Import(Database.OtherCompanyId), await Import(Database.LimitCompanyId), await Import(Database.OtherCompanyId), await Import(Database.LimitCompanyId)));
        Assert.Equal(2, await Scalar("""
            SELECT COUNT(*) FROM fin.OpenItem WHERE SourceDocumentType = 'Finance.OpeningBalance' AND SourceDocumentId = @partner
              AND CompanyId IN (@A, @B) AND OpenAmount = 700
            """, new { partner, A = Database.OtherCompanyId, B = Database.LimitCompanyId }));
    }

    private static OpeningBalanceRowInput Row(int n, string code, string od = "0", string oc = "0", string td = "0", string tc = "0", string cd = "0", string cc = "0",
        int? partner = null) => new(n, code, partner, null, null, od, oc, td, tc, cd, cc);

    private async Task<string> Text(string sql, object parameters)
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        return await connection.ExecuteScalarAsync<string>(sql, parameters) ?? "";
    }

    private async Task<int> Scalar(string sql, object parameters)
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        return await connection.ExecuteScalarAsync<int>(sql, parameters);
    }
}
