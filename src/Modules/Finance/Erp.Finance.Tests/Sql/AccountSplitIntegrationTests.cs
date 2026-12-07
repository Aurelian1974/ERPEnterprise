using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Application.Accounts;
using Microsoft.Data.SqlClient;

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// „Imparte contul” (C1 3.4, C1-A4): soldul unui cont cu rulaj trece pe analitice noi printr-o nota de reclasificare datata la inceputul lor;
/// pana atunci contul ramane postabil, iar notele dinainte de data impartirii nu se modifica.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
[Trait("Criteriu", "C1-A4")]
public sealed class AccountSplitIntegrationTests : FinanceTestBase, IClassFixture<FinanceDatabase>
{
    private static readonly DateOnly SplitDate = new(2026, 10, 1);

    public AccountSplitIntegrationTests(FinanceDatabase database) : base(database) =>
        Permissions.UnionWith([FinancePermissions.AccountView, FinancePermissions.AccountManage, FinancePermissions.JournalEntryView,
            FinancePermissions.ManualEntryCreate, FinancePermissions.ManualEntryValidate]);

    [Fact]
    public async Task The_balance_moves_to_the_analytics_by_percent_and_dimension_and_earlier_entries_stay_untouched()
    {
        var accounts = (await Send(new GetGlAccounts())).ToDictionary(a => a.Code, a => a.Id);
        var journal = (await Send(new GetJournals())).Single(j => j.Code == "DV").Id;
        var parent = accounts["628"];
        var (first, second) = (await CostCenter(), await CostCenter());

        await Post(journal, new DateOnly(2026, 8, 10), parent, accounts["462"], "1000", first);
        await Post(journal, new DateOnly(2026, 9, 5), parent, accounts["462"], "500", second);

        // Analiticele intra in vigoare la 01.10; pana atunci contul ramane postabil, iar dupa ei nu mai e.
        var a = await Analytic(parent, "A", SplitDate);
        var b = await Analytic(parent, "B", SplitDate);
        await Post(journal, new DateOnly(2026, 9, 20), parent, accounts["462"], "200", first);

        // Tinte gresite sau procente care nu fac 100 sunt refuzate.
        await Assert.ThrowsAnyAsync<Exception>(() => Send(new SplitAccount(parent, SplitDate, journal, [new(a, "60"), new(b, "30")])));
        Assert.Equal("FIN_SPLIT_TARGET", (await Assert.ThrowsAsync<ErpException>(() =>
            Send(new SplitAccount(parent, SplitDate, journal, [new(accounts["462"], "100")])))).Code);
        Assert.Equal("FIN_SPLIT_TARGET", (await Assert.ThrowsAsync<ErpException>(() =>
            Send(new SplitAccount(parent, new DateOnly(2026, 9, 1), journal, [new(a, "100")])))).Code);

        var result = await Send(new SplitAccount(parent, SplitDate, journal, [new(a, "60"), new(b, "40")]));
        Assert.Equal(8, result.LineCount);
        Assert.Equal("1700.00", result.MovedRon);
        await Send(new ValidateManualEntry(result.EntryId, result.RowVersion));

        // Sold: contul vechi la zero, analiticele impart 1700 dupa procente (pe fiecare centru de cost: 1200 si 500).
        Assert.Equal(0m, await Balance(parent, null));
        Assert.Equal(1020m, await Balance(a, null));
        Assert.Equal(680m, await Balance(b, null));
        Assert.Equal(720m, await Balance(a, first));
        Assert.Equal(300m, await Balance(a, second));

        // Notele de pana la 01.10 raman neschimbate: contul vechi arata 1700 la 30.09.
        await using (var connection = new SqlConnection(Database.ConnectionString))
        {
            Assert.Equal(1700m, await connection.ExecuteScalarAsync<decimal>("""
                SELECT ISNULL(SUM(l.DebitRon - l.CreditRon), 0) FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
                WHERE e.CompanyId = @Company AND l.AccountId = @Account AND e.Status >= 2 AND e.AccountingDate < '2026-10-01'
                """, new { Company = Database.CompanyId, Account = parent }));
        }

        // De la 01.10 contul vechi nu mai primeste note, iar a doua impartire nu mai gaseste sold.
        var late = await Send(new SaveManualEntry(null, journal, new DateOnly(2026, 10, 2), "Prea târziu", null,
            [new(parent, 1, "10", CostCenterId: first), new(accounts["462"], 2, "10")]));
        await Assert.ThrowsAnyAsync<Exception>(() => Send(new ValidateManualEntry(late.Id, late.RowVersion)));
        Assert.Equal("FIN_SPLIT_NO_BALANCE", (await Assert.ThrowsAsync<ErpException>(() =>
            Send(new SplitAccount(parent, SplitDate, journal, [new(a, "100")])))).Code);
    }

    private async Task Post(int journal, DateOnly day, int debit, int credit, string amount, int center)
    {
        var saved = await Send(new SaveManualEntry(null, journal, day, "Cheltuială", null, [new(debit, 1, amount, CostCenterId: center), new(credit, 2, amount)]));
        await Send(new ValidateManualEntry(saved.Id, saved.RowVersion));
    }

    private async Task<int> Analytic(int parentId, string suffix, DateOnly validFrom)
    {
        var parent = await Send(new GetGlAccount(parentId));
        return (await Send(new SaveGlAccount(null, parentId, $"{parent.Code}.{suffix}", $"Analitic {suffix}", false, 0, null, 0, ValidFrom: validFrom))).Id;
    }

    private async Task<decimal> Balance(int accountId, int? center)
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        return await connection.ExecuteScalarAsync<decimal>("""
            SELECT ISNULL(SUM(l.DebitRon - l.CreditRon), 0) FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
            WHERE e.CompanyId = @Company AND l.AccountId = @Account AND e.Status >= 2 AND (@Center IS NULL OR l.CostCenterId = @Center)
            """, new { Company = Database.CompanyId, Account = accountId, Center = center });
    }

    private async Task<int> CostCenter()
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        return await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, IsActive, CreatedBy) VALUES (@Company, 'COST_CENTER', @Code, N'Centru', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Company = Database.CompanyId, Code = Unique("CC") });
    }
}
