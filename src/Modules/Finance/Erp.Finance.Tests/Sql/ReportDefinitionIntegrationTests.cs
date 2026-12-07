using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Application.Accounts;
using Erp.Finance.Application.Periods;
using Erp.Finance.Application.Reporting;
using Microsoft.Data.SqlClient;

namespace Erp.Finance.Tests.Sql;

/// <summary>Rapoartele definite (02.02, C5 3.5, decizia 4): validarea formulelor la salvare si calculul peste balanta, cu filtru de dimensiune.</summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ReportDefinitionIntegrationTests : FinanceTestBase, IClassFixture<FinanceDatabase>
{
    public ReportDefinitionIntegrationTests(FinanceDatabase database) : base(database) =>
        Permissions.UnionWith([FinancePermissions.AccountView, FinancePermissions.JournalEntryView, FinancePermissions.ManualEntryCreate,
            FinancePermissions.ManualEntryValidate, FinancePermissions.ManualEntryControlledAccounts, FinancePermissions.FiscalYearClose,
            FinancePermissions.ReportTrialBalance, FinancePermissions.ReportDefine]);

    [Fact]
    [Trait("Criteriu", "02.02-C5-A8")]
    public async Task A_client_report_is_validated_on_save_and_computed_from_the_balance()
    {
        await Send(new CreateFiscalYear(2026));
        var a = (await Send(new GetGlAccounts())).ToDictionary(x => x.Code, x => x.Id);
        var journal = (await Send(new GetJournals())).Single(j => j.Code == "DV").Id;
        var code = Unique("LOG");
        var center = await CostCenter(code);
        var other = await CostCenter(Unique("ADM"));
        var day = new DateOnly(2026, 1, 15);
        await Entry(journal, day, [new(a["5121"], 1, "1000"), new(a["707"], 2, "1000", CostCenterId: center)]);
        await Entry(journal, day, [new(a["628"], 1, "300", CostCenterId: center), new(a["628"], 1, "100", CostCenterId: other), new(a["5121"], 2, "400")]);

        // C5-A8: referinta circulara si cont inexistent, refuzate la salvare.
        var circular = await Assert.ThrowsAnyAsync<ErpException>(() => Send(Report("CIRC", [Row("A", "[B]"), Row("B", "[A] + 1")])));
        Assert.Equal("FIN_REPORT_FORMULA_INVALID", circular.Code);
        var missing = await Assert.ThrowsAnyAsync<ErpException>(() => Send(Report("MISS", [Row("A", "RD(999)")])));
        Assert.Equal("FIN_REPORT_FORMULA_INVALID", missing.Code);

        var id = await Send(Report("MARJA", [Row("V", "RC(701..708)"), Row("C", "RD(6)"), Row("M", "[V] - [C]"), Row("L", $"RD(628 | CC={code})"),
            Row("B", "SD(5121)"), new ReportRowDto("T", "Titlu", null, false, 0)]));
        var result = await Send(new RunReport(id, new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31)));
        var values = result.Rows.ToDictionary(r => r.RowCode, r => r.Current);
        Assert.Equal(("1000.00", "400.00", "600.00", "300.00", "600.00", (string?)null), (values["V"], values["C"], values["M"], values["L"], values["B"], values["T"]));
        Assert.Contains(await Send(new GetReportDefinitions()), d => d.Id == id && d.Kind == 2);
    }

    [Fact]
    [Trait("Criteriu", "02.02-C5-A8")]
    public async Task Configured_columns_split_the_report_by_month_dimension_and_company_and_a_cell_drills_down_to_accounts()
    {
        // 2027: anul de proba al coloanelor, separat de testul de mai sus.
        await Send(new CreateFiscalYear(2027));
        var a = (await Send(new GetGlAccounts())).ToDictionary(x => x.Code, x => x.Id);
        var journal = (await Send(new GetJournals())).Single(j => j.Code == "DV").Id;
        var code = Unique("COL");
        var center = await CostCenter(code);
        await Entry(journal, new DateOnly(2027, 1, 10), [new(a["5121"], 1, "1000"), new(a["707"], 2, "1000", CostCenterId: center)]);
        await Entry(journal, new DateOnly(2027, 1, 12), [new(a["628"], 1, "250", CostCenterId: center), new(a["5121"], 2, "250")]);
        await Entry(journal, new DateOnly(2027, 2, 8), [new(a["5121"], 1, "500"), new(a["707"], 2, "500", CostCenterId: await CostCenter(Unique("ALT")))]);

        // Coloanele: lunile 1 si 2, perioada aleasa, comparatia, centrul de cost si firma.
        var invalid = await Assert.ThrowsAnyAsync<ErpException>(() => Send(Report("BAD", [Row("V", "RC(707)")]) with
        {
            Columns = [new ReportColumnDto("M13", "Luna 13", 3, 13)],
        }));
        Assert.Equal(CoreErrorCodes.Validation, invalid.Code);
        var id = await Send(Report("COLS", [Row("V", "RC(707)"), Row("C", "RD(628)"), Row("M", "[V] - [C]")]) with
        {
            Columns =
            [
                new ReportColumnDto("IAN", "Ianuarie", 3, 1), new ReportColumnDto("FEB", "Februarie", 3, 2), new ReportColumnDto("CUR", "Ian–feb", 1),
                new ReportColumnDto("PREV", "Anul trecut", 2), new ReportColumnDto("CC", "Centrul", 4, DimensionKind: "CC", DimensionCode: code),
                new ReportColumnDto("FIRMA", "Firma", 5, CompanyId: Database.CompanyId),
            ],
        });
        Assert.Equal(6, (await Send(new GetReportDefinition(id))).Columns!.Count);
        var result = await Send(new RunReport(id, new DateOnly(2027, 1, 1), new DateOnly(2027, 2, 28)));
        var margin = result.Rows.Single(r => r.RowCode == "M");
        // Comparatia (anul precedent) depinde de celalalt test al clasei; se verifica doar ca e coloana Previous.
        Assert.Equal(["750.00", "500.00", "1250.00", "750.00", "1250.00"], margin.Values!.Where((_, i) => i != 3).ToArray());
        Assert.Equal(("1250.00", margin.Values![3]), (margin.Current, margin.Previous));
        Assert.Equal((new DateOnly(2026, 1, 1), new DateOnly(2026, 2, 28)), (result.Columns![3].From, result.Columns[3].To));
        Assert.Equal((new DateOnly(2027, 2, 1), new DateOnly(2027, 2, 28)), (result.Columns![1].From, result.Columns[1].To));

        // Detalierea celulei pana la conturi: marja pe centrul de cost vine din 707 (RC) si 628 (RD).
        var cell = await Send(new GetReportCellAccounts(id, "M", "CC", new DateOnly(2027, 1, 1), new DateOnly(2027, 2, 28)));
        Assert.Equal([("628", "RD", "250.00"), ("707", "RC", "1000.00")], cell.Select(c => (c.AccountCode, c.Measure, c.Amount)).ToArray());
        await Assert.ThrowsAnyAsync<ErpException>(() => Send(new GetReportCellAccounts(id, "M", "NU", new DateOnly(2027, 1, 1), new DateOnly(2027, 2, 28))));

        // Exportul cu aceleasi coloane.
        var file = await Send(new ExportReport(id, new DateOnly(2027, 1, 1), new DateOnly(2027, 2, 28), ReportFormat.Excel));
        Assert.True(file.Content.Length > 0);
    }

    private static ReportRowDto Row(string code, string formula) => new(code, $"Rândul {code}", formula, false, 0);

    private static SaveReportDefinition Report(string code, ReportRowDto[] rows) => new(null, null, code, $"Raport {code}", null, rows);

    private async Task Entry(int journal, DateOnly day, JournalLineInput[] lines)
    {
        var draft = await Send(new SaveManualEntry(null, journal, day, "Test raport", null, lines));
        await Send(new ValidateManualEntry(draft.Id, (await Send(new GetJournalEntry(draft.Id))).RowVersion));
    }

    private async Task<int> CostCenter(string code)
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        return await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, IsActive, CreatedBy) VALUES (@Company, 'COST_CENTER', @Code, @Code, 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Company = Database.CompanyId, Code = code });
    }
}
