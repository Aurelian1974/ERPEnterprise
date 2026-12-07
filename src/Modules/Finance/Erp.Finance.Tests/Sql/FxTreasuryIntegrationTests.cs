using Erp.Core.Contracts;
using Erp.Finance.Application;
using Erp.Finance.Application.Bank;
using Erp.Finance.Application.Fx;
using Erp.Finance.Tests.Bank;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Finance.Tests.Sql;

/// <summary>Conturile de trezorerie in valuta (02.02, F4 3.4, 3.5, 4.3): schimbul valutar intre conturi proprii si reevaluarea soldului.</summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class FxTreasuryIntegrationTests : BankTestBase, IClassFixture<FinanceDatabase>
{
    public FxTreasuryIntegrationTests(FinanceDatabase database) : base(database)
    {
        Permissions.UnionWith([FinancePermissions.BankView, FinancePermissions.BankStatementImport, FinancePermissions.BankStatementReconcile,
            FinancePermissions.BankStatementValidate, FinancePermissions.BankStatementUnvalidate, FinancePermissions.FxView, FinancePermissions.FxRevalue]);
    }

    [Fact]
    [Trait("Criteriu", "02.02-F4-A6")]
    [Trait("Criteriu", "02.02-F4-A10")]
    public async Task A_currency_exchange_at_the_bank_rate_realizes_the_difference_to_bnr_and_the_revalued_account_is_worth_balance_times_rate()
    {
        var company = Database.FxBankCompanyId;
        var (day, monthEnd) = (new DateOnly(2023, 10, 2), new DateOnly(2023, 10, 31));
        // Luni 02.10.2023 se foloseste cursul publicat vineri (4,97), nu cel de luni; reevaluarea foloseste cursul din 31.10, inclusiv.
        foreach (var (date, rate) in new[] { (day.AddDays(-4), 4.96m), (day.AddDays(-3), 4.97m), (day, 4.99m), (monthEnd, 5.00m) })
        {
            await Query<int>("""
                MERGE core.ExchangeRate AS t USING (SELECT 'EUR' AS CurrencyCode, @Day AS RateDate) AS s ON t.CurrencyCode = s.CurrencyCode AND t.RateDate = s.RateDate
                WHEN MATCHED THEN UPDATE SET Rate = @Rate
                WHEN NOT MATCHED THEN INSERT (CurrencyCode, RateDate, Rate, Multiplier, Source, CreatedBy) VALUES ('EUR', @Day, @Rate, 1, 'BNR', 1);
                SELECT @@ROWCOUNT
                """, new { Day = date.ToDateTime(TimeOnly.MinValue), Rate = rate });
        }

        var (ron, ronIban) = await NewBank("RON", company);
        var (eur, eurIban) = await NewBank("EUR", company);
        var ronLine = await SingleLine(ron, ronIban, "RON", 10_000m, new TestEntry(day, -5020m, Unique("SV"), null, null, "Cumparare EUR"), company);
        var eurLine = await SingleLine(eur, eurIban, "EUR", 0m, new TestEntry(day, 1000m, Unique("SV"), null, null, "Cumparare EUR"), company);
        var exchange = await OperationType("BANK-SCHIMB-VALUTAR");
        var ronExplained = await Send(new ExplainBankStatementLine(ronLine.Id, [Part(exchange, "-5020", eur)], ronLine.RowVersion), companyId: company);
        var eurExplained = await Send(new ExplainBankStatementLine(eurLine.Id, [Part(exchange, "1000", ron)], eurLine.RowVersion), companyId: company);

        // A6: 5.020 lei platiti pentru 1.000 EUR la BNR 4,97 (4.970): pierdere realizata 50, la validarea celei de-a doua linii.
        await Send(new ValidateBankStatementLines([new BankLineVersion(ronLine.Id, ronExplained.RowVersion)]), companyId: company);
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fin.FxDifference WHERE CompanyId = @Company AND Source = 2", new { Company = company }));
        await Send(new ValidateBankStatementLines([new BankLineVersion(eurLine.Id, eurExplained.RowVersion)]), companyId: company);
        Assert.Equal((-50m, "665", 5020m, 4970m), await Query<(decimal, string, decimal, decimal)>(
            "SELECT DifferenceRon, GlAccountCode, CarryingAmountRon, SettlementAmountRon FROM fin.FxDifference WHERE CompanyId = @Company AND Source = 2",
            new { Company = company }));
        // 1.17: evenimentul poarta contrapartida (581, virament intern), ca nota sa regularizeze contul.
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE CompanyId = @Company AND EventType LIKE '%DiferentaCursInregistrata' AND Payload LIKE @Like",
            new { Company = company, Like = "%\"source\":2,%\"counterGlAccountCode\":\"581\"%" }));

        // A10: contul in euro valoreaza 4.970 lei; dupa reevaluarea lunii la 5,00 valoreaza exact 1.000 × 5,00.
        var before = Assert.Single(await Send(new GetTreasuryFxValues(monthEnd, eur), companyId: company));
        Assert.Equal(("1000.00", "4970.00"), (before.Balance, before.CarryingAmountRon));
        var runId = await Send(new GenerateFxRevaluation(2023, 10), companyId: company);
        var run = await Send(new GetFxRevaluation(runId), companyId: company);
        var line = Assert.Single(run.Lines, l => l.ElementKind == 2);
        Assert.Equal(("1000.00", "4970.00", "5000.00", "30.00"), (line.ForeignAmount, line.CarryingAmountRon, line.RevaluedAmountRon, line.DifferenceRon));

        // RAMAS 2.7: cele trei rapoarte (f4-01…f4-03) se descarca prin motorul comun, cu valorile ecranelor.
        var revaluationCsv = await Send(new ExportFxRevaluation(runId, ReportFormat.Csv), companyId: company);
        Assert.Contains("Cont de trezorerie;;BANCA-", Csv(revaluationCsv), StringComparison.Ordinal);
        Assert.Contains(";EUR;1000.00;5;4970.00;5000.00;30.00;765;5124", Csv(revaluationCsv), StringComparison.Ordinal);
        Assert.Contains("Total monedă (câștig 30.00, pierdere 0.00)", Csv(revaluationCsv), StringComparison.Ordinal);
        Assert.StartsWith("Reevaluare_", revaluationCsv.FileName, StringComparison.Ordinal);
        var differencesCsv = Csv(await Send(new ExportFxDifferences(ReportFormat.Csv, day, monthEnd), companyId: company));
        Assert.Contains("Schimb valutar", differencesCsv, StringComparison.Ordinal);
        Assert.Contains(";EUR;1000.00;5020.00;4970.00;-50.00;665;", differencesCsv, StringComparison.Ordinal);
        var exposureCsv = Csv(await Send(new ExportFxExposure(ReportFormat.Csv, monthEnd), companyId: company));
        Assert.Contains("Poziție netă", exposureCsv, StringComparison.Ordinal);
        var excel = await Send(new ExportFxExposure(ReportFormat.Excel, monthEnd), companyId: company);
        Assert.EndsWith(".xlsx", excel.FileName, StringComparison.Ordinal);
        Assert.True(excel.Content.Length > 0);
        await Send(new ValidateFxRevaluation(runId, run.RowVersion), companyId: company);
        var after = Assert.Single(await Send(new GetTreasuryFxValues(monthEnd, eur), companyId: company));
        Assert.Equal(("5000.00", "0.00"), (after.CarryingAmountRon, after.UnrealizedRon));

        // Desfacerea validarii unei linii inverseaza diferenta de schimb.
        await Send(new UnvalidateBankStatementLine(eurLine.Id, "Test", (await Send(new GetBankStatementLine(eurLine.Id), companyId: company)).RowVersion),
            companyId: company);
        Assert.Equal(0m, await Query<decimal>("SELECT SUM(DifferenceRon) FROM fin.FxDifference WHERE CompanyId = @Company AND Source = 2", new { Company = company }));
    }

    [Fact]
    [Trait("Criteriu", "02.02-F4-3.4")]
    public async Task An_outflow_from_a_currency_account_realizes_the_difference_at_the_weighted_average_only_when_the_option_is_on()
    {
        var company = Database.FxBankCompanyId;
        var (buy, spend) = (new DateOnly(2023, 11, 6), new DateOnly(2023, 11, 13));
        foreach (var (date, rate) in new[] { (buy.AddDays(-3), 4.90m), (spend.AddDays(-3), 4.97m) })
        {
            await Query<int>("""
                MERGE core.ExchangeRate AS t USING (SELECT 'EUR' AS CurrencyCode, @Day AS RateDate) AS s ON t.CurrencyCode = s.CurrencyCode AND t.RateDate = s.RateDate
                WHEN MATCHED THEN UPDATE SET Rate = @Rate
                WHEN NOT MATCHED THEN INSERT (CurrencyCode, RateDate, Rate, Multiplier, Source, CreatedBy) VALUES ('EUR', @Day, @Rate, 1, 'BNR', 1);
                SELECT @@ROWCOUNT
                """, new { Day = date.ToDateTime(TimeOnly.MinValue), Rate = rate });
        }

        var (eur, eurIban) = await NewBank("EUR", company);
        await SingleLine(eur, eurIban, "EUR", 0m, new TestEntry(buy, 1000m, Unique("IN"), null, null, "Incasare EUR"), company);
        var outflow = await SingleLine(eur, eurIban, "EUR", 1000m, new TestEntry(spend, -400m, Unique("OUT"), null, null, "Comision"), company);
        var fee = await OperationType("BANK-COMISION");
        var explained = await Send(new ExplainBankStatementLine(outflow.Id, [new BankLinePartInput(fee, "-400", null, null, null, null, null, null, null, null, null)], outflow.RowVersion),
            companyId: company);
        async Task Option(string value) => await InTransaction(sp => sp.GetRequiredService<IFinanceSettings>().SaveAsync(company, "Fin.Fx.RealizeOnTreasuryOutflow", value,
            Database.AdminId, Ct).ContinueWith(_ => 0, TaskScheduler.Default), company);

        await Option("true");
        try
        {
            await Send(new ValidateBankStatementLines([new BankLineVersion(outflow.Id, explained.RowVersion)]), companyId: company);
            // 1.000 EUR la 4,90 = 4.900; 400 EUR ies la valoarea medie 1.960, iar la cursul zilei (4,97) valoreaza 1.988: castig realizat 28.
            Assert.Equal((28m, "765", 1960m, 1988m), await Query<(decimal, string, decimal, decimal)>(
                "SELECT DifferenceRon, GlAccountCode, CarryingAmountRon, SettlementAmountRon FROM fin.FxDifference WHERE CompanyId = @Company AND Source = 3 AND IsReversal = 0 AND CurrencyCode = 'EUR' AND BankStatementLinePartId IN (SELECT Id FROM fin.BankStatementLinePart WHERE BankStatementLineId = @Line)",
                new { Company = company, Line = outflow.Id }));
            var after = Assert.Single(await Send(new GetTreasuryFxValues(spend, eur), companyId: company));
            Assert.Equal(("600.00", "2940.00"), (after.Balance, after.CarryingAmountRon));

            await Send(new UnvalidateBankStatementLine(outflow.Id, "Test", (await Send(new GetBankStatementLine(outflow.Id), companyId: company)).RowVersion), companyId: company);
            Assert.Equal(0m, await Query<decimal>("SELECT SUM(x.DifferenceRon) FROM fin.FxDifference AS x JOIN fin.BankStatementLinePart AS p ON p.Id = x.BankStatementLinePartId WHERE x.Source = 3 AND p.BankStatementLineId = @Line",
                new { Line = outflow.Id }));

            // Oprita, nu se scrie nicio diferenta de iesire: totul se regularizeaza la reevaluarea lunara.
            await Option("false");
            var again = await Send(new GetBankStatementLine(outflow.Id), companyId: company);
            await Send(new ValidateBankStatementLines([new BankLineVersion(outflow.Id, again.RowVersion)]), companyId: company);
            Assert.Equal(2, await Query<int>("SELECT COUNT(*) FROM fin.FxDifference AS x JOIN fin.BankStatementLinePart AS p ON p.Id = x.BankStatementLinePartId WHERE x.Source = 3 AND p.BankStatementLineId = @Line",
                new { Line = outflow.Id }));
        }
        finally
        {
            await Option("false");
        }
    }

    private static BankLinePartInput Part(int operationType, string amount, int counterAccount) =>
        new(operationType, amount, null, null, null, null, counterAccount, null, null, null, null);

    private async Task<BankStatementLineDto> SingleLine(int account, string iban, string currency, decimal opening, TestEntry entry, int company)
    {
        var imported = Assert.Single((await Import(account, StatementFiles.Camt053(iban, currency, opening, [entry], "1"), companyId: company)).Statements);
        return Assert.Single((await Send(new GetBankStatement(imported.BankStatementId), companyId: company)).Lines);
    }

    private static string Csv(ExportedFile file) => System.Text.Encoding.UTF8.GetString(file.Content);
}
