using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application;
using Erp.Finance.Application.Periods;
using Erp.Finance.Contracts.Periods;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// Machetele c3-02 si c3-05 (02.02, C3; Fin 1.28): raportul de inchidere a lunii din ultima rulare a listei, balanta de deschidere citita din
/// sablonul Excel (partenerul dupa cod sau cod fiscal, virgula zecimala, randurile gresite refuzate) si datele pasilor anului.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class CloseReportsIntegrationTests : FinanceTestBase, IClassFixture<FinanceDatabase>
{
    private static readonly DateOnly April = new(2026, 4, 1);

    public CloseReportsIntegrationTests(FinanceDatabase database) : base(database) =>
        Permissions.UnionWith([FinancePermissions.OpeningBalanceImport, FinancePermissions.PeriodView, FinancePermissions.PeriodSoftClose,
            FinancePermissions.FiscalYearClose]);

    [Fact]
    public async Task The_close_report_the_excel_opening_balance_and_the_year_step_dates_come_from_the_stored_data()
    {
        Erp.Pdf.PdfSetup.Configure(null);
        await Send(new CreateFiscalYear(2026));
        var supplier = await Scalar("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
            VALUES (@Code, N'Furnizor Excel SRL', 1, @Fiscal, 0, 1, 1, N'Str. Mare 1', N'Cluj-Napoca', N'CJ', 'RO', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Code = Unique("FX-"), Fiscal = "RO" + Random.Shared.Next(10_000_000, 99_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture) });
        var fiscal = await Query<string>("SELECT FiscalCode FROM core.Partner WHERE Id = @Id", new { Id = supplier });

        // Raportul de inchidere: fara rulare e refuzat; dupa rulare, PDF-ul si Excel-ul au pasii lunii.
        var april = (await Send(new GetAccountingPeriods())).Single(y => y.Year == 2026).Periods.Single(p => p.PeriodNo == 4);
        var none = await Assert.ThrowsAsync<ErpException>(() => Send(new ExportCloseRun(april.Id, ReportFormat.Pdf)));
        Assert.Equal("FIN_CLOSE_RUN_NOT_FOUND", none.Code);
        await Send(new RunPeriodClose(april.Id));
        var pdf = await Send(new ExportCloseRun(april.Id, ReportFormat.Pdf));
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf.Content, 0, 4));
        var csv = System.Text.Encoding.UTF8.GetString((await Send(new ExportCloseRun(april.Id, ReportFormat.Csv))).Content);
        Assert.Contains("Luna anterioară e închisă", csv, StringComparison.Ordinal);

        // Balanta de deschidere din Excel: partenerul dupa codul fiscal, virgula zecimala; un partener necunoscut refuza fisierul cu randul lui.
        string[] Line(string account, string partner, string od, string oc, string td, string tc, string cd, string cc) => [account, partner, "", "", od, oc, td, tc, cd, cc];
        var bad = await File([Line("5121", "", "100", "0", "0", "0", "100", "0"), Line("401", "NU-EXISTA", "0", "100", "0", "0", "0", "100")]);
        var refused = await Assert.ThrowsAsync<ErpValidationException>(() => Send(new ImportOpeningBalancesFromExcel(April, "balanta.xlsx", bad)));
        Assert.Contains("Rândul 3", refused.Errors["file"][0], StringComparison.Ordinal);
        var good = await File([Line("5121", "", "1000,50", "", "", "", "1000,50", ""), Line("401", fiscal!, "", "1000,50", "", "", "", "1000,50")]);
        var id = await Send(new ImportOpeningBalancesFromExcel(April, "balanta.xlsx", good));
        var draft = (await Send(new GetOpeningBalances()))!;
        Assert.Equal((id, (byte)1, "balanta.xlsx"), (draft.Id, draft.Status, draft.FileName));
        Assert.Contains(draft.Rows, r => r is { AccountCode: "401", OpeningCredit: "1000.50" } && r.PartnerId == supplier);
        Assert.Contains(draft.Rows, r => r is { AccountCode: "5121", OpeningDebit: "1000.50", ClosingDebit: "1000.50" });

        // Pasii anului: nimic facut inca; dupa inchiderea anului s-ar completa data (verificata in testele inchiderii anului).
        var steps = await Send(new GetYearCloseSteps(2026));
        Assert.Equal(new YearCloseStepsDto(null, null, null, null, null, null), steps);
        var missing = await Assert.ThrowsAsync<ErpException>(() => Send(new GetYearCloseSteps(1999)));
        Assert.Equal("FIN_FISCAL_YEAR_NOT_FOUND", missing.Code);
    }

    private Task<string> File(IReadOnlyList<string[]> rows) =>
        InTransaction(sp => Task.FromResult(Convert.ToBase64String(sp.GetRequiredService<ISpreadsheetFiles>().Write(OpeningBalanceSheet.SheetName,
            OpeningBalanceSheet.Columns, [.. rows.Select(r => (IReadOnlyList<string?>)r)], []))));

    private async Task<int> Scalar(string sql, object parameters)
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        return await connection.ExecuteScalarAsync<int>(sql, parameters);
    }
}
