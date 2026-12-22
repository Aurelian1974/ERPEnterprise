using Erp.Core.Contracts;
using Erp.Finance.Application;
using Erp.Finance.Application.Bank;
using Erp.Finance.Application.Fx;
using Erp.Finance.Tests.Bank;
using Erp.Testing.Sql;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Finance.Tests.Sql;

/// <summary>Conturile de trezorerie in valuta (02.02, F4 3.4, 3.5, 4.3): schimbul valutar intre conturi proprii si reevaluarea soldului.</summary>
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
        Task Option(string value) => RealizeOnOutflow(company, value);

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

    [Fact]
    [Trait("Regula", "NET-14")]
    [Trait("Criteriu", "02.02-F4-A6")]
    public async Task A_currency_sale_values_the_outgoing_currency_as_a_rounded_magnitude_on_a_directional_rounding_mode()
    {
        // Firma proprie, ca diferentele de schimb sa nu intre in numaratorile pe firma ale testului A6.
        var company = Database.FxSettingsCompanyId;
        var day = new DateOnly(2023, 12, 4);
        await Rate(day.AddDays(-3), 4.90m);

        // Se vand 10,25 EUR pentru 50,00 lei; la cursul BNR 4,90 valoreaza 50,225 lei, jumatate de ban.
        var (ron, ronIban) = await NewBank("RON", company);
        var (eur, eurIban) = await NewBank("EUR", company);
        var ronLine = await SingleLine(ron, ronIban, "RON", 0m, new TestEntry(day, 50m, Unique("SV"), null, null, "Vanzare EUR"), company);
        var eurLine = await SingleLine(eur, eurIban, "EUR", 100m, new TestEntry(day, -10.25m, Unique("SV"), null, null, "Vanzare EUR"), company);
        var exchange = await OperationType("BANK-SCHIMB-VALUTAR");
        var ronExplained = await Send(new ExplainBankStatementLine(ronLine.Id, [Part(exchange, "50", eur)], ronLine.RowVersion), companyId: company);
        var eurExplained = await Send(new ExplainBankStatementLine(eurLine.Id, [Part(exchange, "-10.25", ron)], eurLine.RowVersion), companyId: company);
        Task<(decimal, string, decimal, decimal)> Difference() => Query<(decimal, string, decimal, decimal)>("""
            SELECT x.DifferenceRon, x.GlAccountCode, x.CarryingAmountRon, x.SettlementAmountRon
            FROM fin.FxDifference AS x
            WHERE x.CompanyId = @Company AND x.Source = 2 AND x.IsReversal = 0 AND NOT EXISTS (SELECT 1 FROM fin.FxDifference AS r WHERE r.ReversalOfId = x.Id)
            """, new { Company = company });

        // Modul implicit (jumatatea departe de zero): ies 50,23 lei, intra 50,00: pierdere 0,23.
        await Send(new ValidateBankStatementLines([new BankLineVersion(ronLine.Id, ronExplained.RowVersion)]), companyId: company);
        await Send(new ValidateBankStatementLines([new BankLineVersion(eurLine.Id, eurExplained.RowVersion)]), companyId: company);
        Assert.Equal((-0.23m, "665", 50.23m, 50.00m), await Difference());

        await Send(new UnvalidateBankStatementLine(eurLine.Id, "Test", (await Send(new GetBankStatementLine(eurLine.Id), companyId: company)).RowVersion),
            companyId: company);
        await CompanyRoundingMode.SetAsync(Database.ConnectionString, company, MidpointRounding.ToNegativeInfinity);
        try
        {
            // Modul 3 (in jos): marimea 50,225 coboara la 50,22 si semnul iesirii se pune dupa; rotunjirea cu semn ar da -50,23 si aceeasi pierdere de 0,23.
            await Send(new ValidateBankStatementLines([new BankLineVersion(eurLine.Id, (await Send(new GetBankStatementLine(eurLine.Id), companyId: company)).RowVersion)]),
                companyId: company);
            Assert.Equal((-0.22m, "665", 50.22m, 50.00m), await Difference());
        }
        finally
        {
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, company, MidpointRounding.AwayFromZero);
        }
    }

    [Fact]
    [Trait("Regula", "NET-14")]
    [Trait("Criteriu", "02.02-F4-3.4")]
    public async Task An_outflow_from_a_currency_account_is_valued_with_the_rounding_mode_of_the_company()
    {
        var company = Database.FxSettingsCompanyId;
        var (buy, spend) = (new DateOnly(2023, 12, 4), new DateOnly(2023, 12, 11));
        await Rate(buy.AddDays(-3), 4.90m);
        await Rate(spend.AddDays(-3), 4.94m);

        // Intr-un cont intra 10,25 EUR la 4,90 (50,225 lei) si ies toti, la cursul zilei 4,94 (50,635 lei), amandoua la jumatate de ban. Iesind tot
        // soldul, valoarea contabila a iesirii e chiar valoarea contului dinaintea liniei, deci banul liniei de iesire (rotunjita ca marime sau cu semn)
        // ajunge in diferenta. Cate un cont pe mod, ca valoarea contului sa nu depinda de desfacerea unei validari (R186).
        var fee = await OperationType("BANK-COMISION");
        async Task<((decimal, string, decimal, decimal) Difference, (string, string) Account)> Spent()
        {
            var (eur, eurIban) = await NewBank("EUR", company);
            await SingleLine(eur, eurIban, "EUR", 0m, new TestEntry(buy, 10.25m, Unique("IN"), null, null, "Incasare EUR"), company);
            var outflow = await SingleLine(eur, eurIban, "EUR", 10.25m, new TestEntry(spend, -10.25m, Unique("OUT"), null, null, "Comision"), company);
            var explained = await Send(new ExplainBankStatementLine(outflow.Id,
                [new BankLinePartInput(fee, "-10.25", null, null, null, null, null, null, null, null, null)], outflow.RowVersion), companyId: company);
            await Send(new ValidateBankStatementLines([new BankLineVersion(outflow.Id, explained.RowVersion)]), companyId: company);
            var difference = await Query<(decimal, string, decimal, decimal)>("""
                SELECT x.DifferenceRon, x.GlAccountCode, x.CarryingAmountRon, x.SettlementAmountRon
                FROM fin.FxDifference AS x JOIN fin.BankStatementLinePart AS p ON p.Id = x.BankStatementLinePartId
                WHERE p.BankStatementLineId = @Line AND x.Source = 3
                """, new { Line = outflow.Id });
            var value = Assert.Single(await Send(new GetTreasuryFxValues(spend, eur), companyId: company));
            return (difference, (value.Balance, value.CarryingAmountRon));
        }

        Task Option(string value) => RealizeOnOutflow(company, value);

        await Option("true");
        try
        {
            // Modul implicit: iesirea valoreaza 50,23 lei contabil si 50,64 lei la cursul zilei (castig 0,41); contul gol nu mai are valoare.
            Assert.Equal(((0.41m, "765", 50.23m, 50.64m), ("0.00", "0.00")), await Spent());

            // Modul 3 (in jos): 50,22 si 50,63. Linia de iesire e -50,63 ca marime rotunjita, in valoarea contului (fin.usp_TreasuryFx_Values) si la
            // refacerea valorii dinaintea liniei (fin.usp_FxOutflow_Record); rotunjita cu semn (-50,64) intr-una din ele, valoarea contabila a iesirii
            // ar fi 50,21, respectiv 50,23, si castigul 0,42, respectiv 0,40.
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, company, MidpointRounding.ToNegativeInfinity);
            Assert.Equal(((0.41m, "765", 50.22m, 50.63m), ("0.00", "0.00")), await Spent());
        }
        finally
        {
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, company, MidpointRounding.AwayFromZero);
            await Option("false");
        }
    }

    /// <summary>Optiunea Fin.Fx.RealizeOnTreasuryOutflow a firmei (F4 3.4): diferenta realizata la iesirea din contul in valuta.</summary>
    private Task<int> RealizeOnOutflow(int company, string value) => InTransaction(async sp =>
    {
        await sp.GetRequiredService<IFinanceSettings>().SaveAsync(company, "Fin.Fx.RealizeOnTreasuryOutflow", value, Database.AdminId, Ct);
        return 0;
    }, company);

    private Task<int> Rate(DateOnly date, decimal rate) => Query<int>("""
        MERGE core.ExchangeRate AS t USING (SELECT 'EUR' AS CurrencyCode, @Day AS RateDate) AS s ON t.CurrencyCode = s.CurrencyCode AND t.RateDate = s.RateDate
        WHEN MATCHED THEN UPDATE SET Rate = @Rate, Multiplier = 1
        WHEN NOT MATCHED THEN INSERT (CurrencyCode, RateDate, Rate, Multiplier, Source, CreatedBy) VALUES ('EUR', @Day, @Rate, 1, 'BNR', 1);
        SELECT @@ROWCOUNT
        """, new { Day = date.ToDateTime(TimeOnly.MinValue), Rate = rate });

    private static BankLinePartInput Part(int operationType, string amount, int counterAccount) =>
        new(operationType, amount, null, null, null, null, counterAccount, null, null, null, null);

    private async Task<BankStatementLineDto> SingleLine(int account, string iban, string currency, decimal opening, TestEntry entry, int company)
    {
        var imported = Assert.Single((await Import(account, StatementFiles.Camt053(iban, currency, opening, [entry], "1"), companyId: company)).Statements);
        return Assert.Single((await Send(new GetBankStatement(imported.BankStatementId), companyId: company)).Lines);
    }

    private static string Csv(ExportedFile file) => System.Text.Encoding.UTF8.GetString(file.Content);
}
