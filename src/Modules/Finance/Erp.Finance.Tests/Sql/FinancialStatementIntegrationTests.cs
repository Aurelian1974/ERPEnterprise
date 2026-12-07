using System.Xml.Linq;
using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Application.Accounts;
using Erp.Finance.Application.Periods;
using Erp.Finance.Application.Reporting;
using Microsoft.Data.SqlClient;

namespace Erp.Finance.Tests.Sql;

/// <summary>Situatiile financiare (02.02, C5 3.6, 4.2, C5.2b): formularele categoriei, echilibrul, corelatiile, categoria confirmata, F30 manual, XML-ul, depunerea.</summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class FinancialStatementIntegrationTests : FinanceTestBase, IClassFixture<FinanceDatabase>
{
    public FinancialStatementIntegrationTests(FinanceDatabase database) : base(database) =>
        Permissions.UnionWith([FinancePermissions.AccountView, FinancePermissions.JournalEntryView, FinancePermissions.ManualEntryCreate,
            FinancePermissions.ManualEntryValidate, FinancePermissions.ManualEntryControlledAccounts, FinancePermissions.FiscalYearClose,
            FinancePermissions.ReportStatements, FinancePermissions.ReportStatementsSubmit]);

    [Fact]
    [Trait("Criteriu", "02.02-C5-A5")]
    public async Task The_statements_tie_the_profit_and_loss_to_a_balanced_balance_sheet_and_are_generated_only_on_a_closed_year()
    {
        await Send(new CreateFiscalYear(2026));
        var a = (await Send(new GetGlAccounts())).ToDictionary(x => x.Code, x => x.Id);
        var journal = (await Send(new GetJournals())).Single(j => j.Code == "DV").Id;
        var center = await CostCenter();
        var day = new DateOnly(2026, 3, 10);
        await Entry(journal, day, [new(a["5121"], 1, "10000"), new(a["1012"], 2, "10000")]);
        await Entry(journal, day, [new(a["5121"], 1, "5000"), new(a["707"], 2, "5000", CostCenterId: center)]);
        await Entry(journal, day, [new(a["628"], 1, "2000", CostCenterId: center), new(a["5121"], 2, "2000")]);
        await Entry(journal, day, [new(a["691"], 1, "480", CostCenterId: center), new(a["4411"], 2, "480")]);

        // C5-A5 (pe datele testului): rezultatul net din F20 = rezultatul exercitiului din F10, iar bilantul e echilibrat. Microentitatea primeste
        // formularele S1005 (F10 prescurtat, F20 prescurtat, F40) si corelatiile variantei, toate respectate.
        await Send(new CalculateFinancialStatements(2026));
        var s = (await Send(new GetFinancialStatements(2026)))!;
        var rows = s.Lines.ToDictionary(l => l.RowCode, l => l.CurrentYear);
        Assert.Equal(("5000.00", "2520.00", "2520.00"), (rows["F20.01"], rows["F20.08"], rows["F10.43"]));
        Assert.Equal(("13000.00", "13000.00", "480.00", "12520.00"), (rows["F10.C1"], rows["F10.C2"], rows["F10.13"], rows["F10.49"]));
        Assert.Equal(((byte)1, false, "UU", 0), (s.EntityCategory, s.CategoryConfirmed, s.Variant, s.FailedChecks));
        Assert.True(s.IsBalanced);
        Assert.Contains(s.Lines, l => l.FormCode == "F40" && l.RowCode == "F40.21.5");
        Assert.Equal(7, s.Checks.Count);
        Assert.All(s.Checks, c => Assert.True(c.Passed, c.Code));

        // Decizia 5: fisierul doar pe anul inchis (51976) si cu categoria confirmata (51982).
        var open = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new GenerateFinancialStatements(2026, 1, s.RowVersion)));
        Assert.Equal("FIN_STATEMENTS_YEAR_NOT_CLOSED", open.Code);
        await using (var connection = new SqlConnection(Database.ConnectionString))
        {
            await connection.ExecuteAsync("UPDATE fin.FiscalYear SET Status = 2 WHERE CompanyId = @Company AND Year = 2026", new { Company = Database.CompanyId });
        }

        var unconfirmed = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new GenerateFinancialStatements(2026, 1, s.RowVersion)));
        Assert.Equal("FIN_STATEMENTS_CATEGORY_NOT_CONFIRMED", unconfirmed.Code);
        await Send(new ConfirmEntityCategory(2026, 1, 1, s.RowVersion));

        // Datele informative fara sursa contabila (F30), manual cu motiv; elementele de rezultat se completeaza automat.
        var automatic = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new SetStatementManualValue(2026, 1, "F30_0011", "1", "Profit")));
        Assert.Equal(CoreErrorCodes.Validation, automatic.Code);
        await Send(new SetStatementManualValue(2026, 1, "F30_0171", "3", "Numărul mediu de salariați din pontaj"));
        s = (await Send(new GetFinancialStatements(2026)))!;
        Assert.Equal((true, "F30_0171", "3.00"), (s.CategoryConfirmed, s.ManualValues.Single().ElementCode, s.ManualValues.Single().Amount));

        // C5-A6 (structura; validatorul ANAF ramane cu Integrari): fisierul S1005 cu F10, F20 si F30.
        var version = await Send(new GenerateFinancialStatements(2026, 1, s.RowVersion));
        var file = await Send(new DownloadFinancialStatements(2026, 1));
        Assert.StartsWith("S1005_", file.FileName, StringComparison.Ordinal);
        var root = XDocument.Load(new MemoryStream(file.Content)).Root!;
        string? Attr(string form, string name) => (string?)root.Elements().Single(e => e.Name.LocalName == form).Attribute(name);
        Assert.Equal(("Bilant1005", "2520", "2520", "2520", "3"),
            (root.Name.LocalName, Attr("F10", "F10_0432"), Attr("F20", "F20_0082"), Attr("F30", "F30_0012"), Attr("F30", "F30_0171")));

        // Depunerea, dupa care situatiile nu se mai recalculeaza (51978); C3 primeste propunerea de blocare a anului prin SituatiiFinanciareDepuse.
        await Send(new SubmitFinancialStatements(2026, 1, version, "INT-2027-0001"));
        Assert.Equal((byte)4, (await Send(new GetFinancialStatements(2026)))!.Status);
        var submitted = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new CalculateFinancialStatements(2026)));
        Assert.Equal("FIN_STATEMENTS_ALREADY_SUBMITTED", submitted.Code);
        var manualAfter = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new SetStatementManualValue(2026, 1, "F30_0171", null, null)));
        Assert.Equal("FIN_STATEMENTS_ALREADY_SUBMITTED", manualAfter.Code);
    }

    private async Task Entry(int journal, DateOnly day, JournalLineInput[] lines)
    {
        var draft = await Send(new SaveManualEntry(null, journal, day, "Test situații", null, lines));
        await Send(new ValidateManualEntry(draft.Id, (await Send(new GetJournalEntry(draft.Id))).RowVersion));
    }

    private async Task<int> CostCenter()
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        return await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, IsActive, CreatedBy) VALUES (@Company, 'COST_CENTER', @Code, N'Sediu', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Company = Database.CompanyId, Code = Unique("SF") });
    }
}
