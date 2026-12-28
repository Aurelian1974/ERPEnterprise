using System.Globalization;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.Finance.Application;
using Erp.Finance.Application.Fx;

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// Rapoartele valutare cu mai multe randuri decat o pagina (R257, SP-10): totalurile sunt pe toate randurile, ecranul primeste prima pagina si numarul lor, iar
/// exportul le are pe toate, o singura data si in ordinea listei. Randurile se scriu direct in tabele: conteaza cate sunt, nu cum au ajuns acolo.
/// </summary>
[Trait("Category", "Integration")]
[Trait("Regula", "SP-10")]
public sealed class FxReportPagesIntegrationTests : BankTestBase, IClassFixture<FinanceDatabase>
{
    /// <summary>Doua pagini pline si un rand.</summary>
    private const int Count = (2 * KeysetPages.Size) + 1;

    private const string Numbers = """
        WITH N AS (SELECT TOP (@Count) CAST(ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS int) AS n FROM sys.all_columns AS a CROSS JOIN sys.all_columns AS b)

        """;

    public FxReportPagesIntegrationTests(FinanceDatabase database) : base(database) => Permissions.Add(FinancePermissions.FxView);

    [Fact]
    public async Task The_difference_totals_cover_every_row_and_the_export_has_them_all()
    {
        var company = Database.FxBankCompanyId;
        var day = new DateOnly(2022, 5, 20);
        var (partner, other) = (await NewPartner(name: "Partener Pagini SRL"), await NewPartner(name: "Partener Singur SRL"));
        var run = await Run(company, 2022, 4);
        // Suma in valuta poarta numarul randului; castig 1,01 la randurile pare, pierdere 0,50 la cele impare; fiecare al zecelea e corectia unei reevaluari.
        await Query<int>(Numbers + """
            INSERT INTO fin.FxDifference (CompanyId, DifferenceDate, Source, PartnerId, Role, CurrencyCode, ForeignAmount, CarryingAmountRon, SettlementAmountRon,
                DifferenceRon, GlAccountCode, RevaluationRunId, CreatedBy)
            SELECT @company, DATEADD(DAY, -(n % 3), @day), 1, @partner, 1, 'EUR', n, 100, 100, CASE WHEN n % 2 = 0 THEN 1.01 ELSE -0.50 END,
                CASE WHEN n % 2 = 0 THEN N'765' ELSE N'665' END, CASE WHEN n % 10 = 0 THEN @run END, 1
            FROM N ORDER BY n;
            INSERT INTO fin.FxDifference (CompanyId, DifferenceDate, Source, PartnerId, Role, CurrencyCode, ForeignAmount, CarryingAmountRon, SettlementAmountRon,
                DifferenceRon, GlAccountCode, CreatedBy)
            VALUES (@company, DATEADD(DAY, -30, @day), 4, @other, 2, 'USD', 5000, 100, 100, 7, N'768', 1);
            SELECT 1;
            """, new { company, day = day.ToDateTime(TimeOnly.MinValue), partner, other, run, Count });
        var newestFirst = Enumerable.Range(1, Count).OrderBy(n => n % 3).ThenByDescending(n => n).ToList();

        var shown = await Send(new GetFxDifferences(day.AddDays(-2), day), companyId: company);
        Assert.Equal(("1010.00", "500.50", "509.50", "202.00", Count), (shown.GainRon, shown.LossRon, shown.NetRon, shown.CorrectionsRon, shown.Total));
        Assert.Equal([("665", "-500.50"), ("765", "1010.00")], shown.Accounts.Select(a => (a.GlAccountCode, a.DifferenceRon)));
        Assert.Equal(newestFirst.Take(KeysetPages.Screen), shown.Items.Select(i => Number(i.ForeignAmount)));

        // Filtrele se aplica la fel listei si totalurilor.
        foreach (var filter in new GetFxDifferences[]
                 {
                     new(day.AddDays(-40), day, PartnerId: other), new(day.AddDays(-40), day, Source: 4), new(day.AddDays(-40), day, CurrencyCode: "usd"),
                     new(day.AddDays(-40), day, Search: "Singur"), new(day.AddDays(-30), day.AddDays(-30)),
                 })
        {
            var one = await Send(filter, companyId: company);
            Assert.Equal((5000, "7.00", "0.00", 1), (Number(Assert.Single(one.Items).ForeignAmount), one.GainRon, one.LossRon, one.Total));
        }

        var file = Csv(await Send(new ExportFxDifferences(ReportFormat.Csv, day.AddDays(-2), day), companyId: company));
        Assert.Equal(newestFirst, file.Where(l => l.Length > 6 && l[2] == "Partener Pagini SRL").Select(l => Number(l[6])));

        var foreign = await Send(new GetFxDifferences(day.AddDays(-40), day), companyId: Database.OtherCompanyId);
        Assert.Equal((0, 0, "0.00"), (foreign.Items.Count, foreign.Total, foreign.NetRon));
    }

    [Fact]
    public async Task The_revaluation_sheet_shows_the_largest_differences_and_the_export_has_every_line()
    {
        var company = Database.FxBankCompanyId;
        var (account, _) = await NewBank("EUR", company);
        var run = await Run(company, 2022, 6);
        // Diferentele se repeta de cate trei ori, ca pagina sa se rupa intre linii cu aceeasi diferenta; semnul alterneaza.
        await Query<int>(Numbers + """
            INSERT INTO fin.FxRevaluationLine (RunId, ElementKind, TreasuryAccountId, CurrencyCode, ForeignAmount, Rate, CarryingAmountRon, RevaluedAmountRon, DifferenceRon,
                GlAccountCode, CreatedBy)
            SELECT @run, 2, @account, 'EUR', n, 5, 100, 100, (n % 700 + 1) * CASE WHEN n % 2 = 0 THEN 1.00 ELSE -1.00 END, N'765', 1 FROM N ORDER BY n;
            SELECT 1;
            """, new { run, account, Count });
        static int Size(int n) => (n % 700) + 1;
        var largestFirst = Enumerable.Range(1, Count).OrderByDescending(Size).ThenBy(n => n).ToList();

        var sheet = await Send(new GetFxRevaluation(run), companyId: company);
        Assert.Equal((Count, KeysetPages.Screen), (sheet.LineCount, sheet.Lines.Count));
        Assert.Equal(largestFirst.Take(KeysetPages.Screen), sheet.Lines.Select(l => Number(l.ForeignAmount)));
        var total = Assert.Single(sheet.Currencies);
        Assert.Equal((Count, (decimal)largestFirst.Where(n => n % 2 == 0).Sum(Size), (decimal)largestFirst.Where(n => n % 2 != 0).Sum(Size)),
            (total.Lines, decimal.Parse(total.GainRon, CultureInfo.InvariantCulture), decimal.Parse(total.LossRon, CultureInfo.InvariantCulture)));

        var file = Csv(await Send(new ExportFxRevaluation(run, ReportFormat.Csv), companyId: company));
        Assert.Equal(largestFirst, file.Where(l => l[0] == "Cont de trezorerie").Select(l => Number(l[4])));

        var refused = await Assert.ThrowsAsync<ErpException>(() => Send(new GetFxRevaluation(run), companyId: Database.OtherCompanyId));
        Assert.Equal("FIN_FX_RUN_NOT_FOUND", refused.Code);
        // Fisa se opreste la antet; procedura liniilor isi verifica singura firma (SP-25).
        const string lines = "EXEC fin.usp_FxRevaluation_Lines @CompanyId = @company, @RunId = @run, @Take = 2";
        Assert.Equal(2, (await QueryList<dynamic>(lines, new { company, run })).Count);
        Assert.Empty(await QueryList<dynamic>(lines, new { company = Database.OtherCompanyId, run }));
    }

    private async Task<int> Run(int company, int year, int month)
    {
        var end = new DateOnly(year, month, 1).AddMonths(1).AddDays(-1).ToDateTime(TimeOnly.MinValue);
        return await Query<int>("""
            INSERT INTO fin.FxRevaluationRun (CompanyId, PeriodYear, PeriodMonth, RevaluationDate, RateDate, Number, IncludesAdvances, GeneratedAt, CreatedBy)
            VALUES (@company, @year, @month, @end, @end, @number, 0, SYSUTCDATETIME(), 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { company, year, month, end, number = Unique("RV") });
    }

    private static int Number(string amount) => (int)decimal.Parse(amount, CultureInfo.InvariantCulture);

    private static List<string[]> Csv(ExportedFile file) =>
        [.. System.Text.Encoding.UTF8.GetString(file.Content).Split('\n').Select(l => l.TrimEnd('\r').Split(';'))];
}
