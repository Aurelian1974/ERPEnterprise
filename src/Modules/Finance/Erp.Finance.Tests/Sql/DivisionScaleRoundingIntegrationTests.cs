using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application;
using Erp.Finance.Application.Bank;
using Erp.Finance.Application.Fx;
using Erp.Finance.Application.Settlement;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Domain.Settlement;
using Erp.Finance.Tests.Bank;
using Erp.Testing.Sql;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// Impartirile care ajung la core.fn_RoundMagnitude (NET-14, R112, G98). O expresie decimal(19,2) x decimal(19,2) / decimal(19,2) are tipul
/// decimal(38,6): SQL Server taie catul la 6 zecimale, deci o valoare aflata cu mai putin de o milionime peste un ban intreg ajungea la functie
/// ca ban intreg si modul „in sus” (4) nu o mai urca. Procedurile aduc deimpartitul la decimal(15,2) x decimal(14,2), deci catul e decimal(38,10)
/// si ajunge intreg la parametrul @Value decimal(28,10). Fiecare test verifica modul implicit (1) si un al doilea mod, cu datele pregatite pe modul
/// implicit si modul schimbat chiar inaintea apelului; la procedurile care scriu, pe doua documente identice.
/// Clasa are baza ei, deci schimbarea politicii si cursurile nu ating alte teste.
/// </summary>
[Trait("Category", "Integration")]
public sealed class DivisionScaleRoundingIntegrationTests(FinanceDatabase database) : BankTestBase(database), IClassFixture<FinanceDatabase>
{
    private static long sequence = 7_950_000;

    [Fact]
    [Trait("Regula", "NET-14")]
    [Trait("Criteriu", "02.02-F4-A3")]
    public async Task The_reference_amount_left_on_an_indexed_invoice_reaches_the_rounding_with_the_decimals_after_the_sixth()
    {
        Permissions.UnionWith([FinancePermissions.FxView, FinancePermissions.FxRevalue]);
        var company = Database.FxBankCompanyId;
        var (day, monthEnd) = (new DateOnly(2025, 1, 10), new DateOnly(2025, 1, 31));
        await Rate(monthEnd, 4.90m);

        // Doua facturi identice de 300.000,00 lei indexate la 3,00 EUR, fiecare cu doua incasari nealocate (100.000,00 si 99.999,99 lei), pregatite pe
        // modul implicit. Dupa cele doua alocari raman 100.000,01 lei, iar restul de referinta e 3,00 x 100.000,01 / 300.000,00 = 1,0000001 EUR:
        // taiat la 6 zecimale ar fi 1,000000 (1,00 pe orice mod); intreg, modul 1 da 1,00, iar modul 4 (in sus, rest sub jumatate de ban) 1,01.
        // Dupa desfacerea primei alocari raman 200.000,01 lei: 3,00 x 200.000,01 / 300.000,00 = 2,0000001 EUR, deci 2,00, respectiv 2,01.
        // Expresia trimisa: ISNULL(TRY_CAST(IndexedAmount AS decimal(15,2)) * TRY_CAST(rest AS decimal(14,2)) / Amount [decimal(19,2)], ...) = decimal(38,10).
        async Task<(long Invoice, string Number, long First, long Second)> Prepared()
        {
            var partner = await NewPartner();
            var number = Interlocked.Increment(ref sequence);
            var invoice = await InTransaction(sp => sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync(new FacturaEmisa(number, partner, $"FV-{number}", day, day,
                "RON", 1m, 300_000m, 300_000m, 0, 0, false, false, null, false, [new InvoiceDueDate(day.AddDays(60), 300_000m)], null, null, EInvoiceStatus.Accepted,
                null) { CompanyId = company, IndexCurrencyCode = "EUR", IndexedAmount = 3m }, Ct), company);
            Assert.Equal(3m, await Left(invoice));
            return (invoice, $"FV-{number}", await Payment(company, partner, day, 100_000m), await Payment(company, partner, day, 99_999.99m));
        }

        async Task Verify((long Invoice, string Number, long First, long Second) x, decimal afterSecond, decimal afterUndo)
        {
            // fin.usp_Allocation_CreateBatch: restul de referinta dupa fiecare alocare.
            var first = await Allocate(company, x.Invoice, x.First, 100_000m, day);
            Assert.Equal(2m, await Left(x.Invoice));
            await Allocate(company, x.Invoice, x.Second, 99_999.99m, day);
            Assert.Equal(100_000.01m, await Query<decimal>("SELECT OpenAmount FROM fin.OpenItem WHERE Id = @Id", new { Id = x.Invoice }));
            Assert.Equal(afterSecond, await Left(x.Invoice));

            // fin.usp_FxExposure_Report: restul de referinta la data, recalculat.
            var exposure = await Proc("fin.usp_FxExposure_Report", new { CompanyId = company, AsOf = Date(day) });
            Assert.Equal(afterSecond, Assert.Single(exposure, r => (string)r["Description"] == x.Number)["Amount"]);

            // fin.usp_OpenItem_SetIndex: reindexarea partidei incasate partial.
            await Query<int>("UPDATE fin.OpenItem SET IndexedOpenAmount = -1 WHERE Id = @Id; SELECT @@ROWCOUNT", new { Id = x.Invoice });
            await Proc("fin.usp_OpenItem_SetIndex", new { CompanyId = company, Id = x.Invoice, IndexCurrencyCode = "EUR", IndexedAmount = 3m });
            Assert.Equal(afterSecond, await Left(x.Invoice));

            // fin.usp_FxRevaluation_Generate: suma de referinta a liniei de reevaluare (ciorna, regenerata la fiecare apel).
            var run = await Send(new GetFxRevaluation(await Send(new GenerateFxRevaluation(2025, 1), companyId: company)), companyId: company);
            Assert.Equal(TextAmount(afterSecond), Assert.Single(run.Lines, l => l.OpenItemId == x.Invoice).ForeignAmount);

            // fin.usp_Allocation_Undo: restul de referinta dupa desfacerea primei alocari.
            await InTransaction(sp => sp.GetRequiredService<ISettlementStore>().UndoAsync(company, [first], "Test", false, day, Database.AdminId, Ct), company);
            Assert.Equal(200_000.01m, await Query<decimal>("SELECT OpenAmount FROM fin.OpenItem WHERE Id = @Id", new { Id = x.Invoice }));
            Assert.Equal(afterUndo, await Left(x.Invoice));
        }

        var (standard, up) = (await Prepared(), await Prepared());
        await Verify(standard, 1.00m, 2.00m);

        await CompanyRoundingMode.SetAsync(Database.ConnectionString, company, MidpointRounding.ToPositiveInfinity);
        try
        {
            await Verify(up, 1.01m, 2.01m);
        }
        finally
        {
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, company, MidpointRounding.AwayFromZero);
        }
    }

    [Fact]
    [Trait("Regula", "NET-14")]
    [Trait("Criteriu", "02.02-F3-A9")]
    public async Task The_vat_on_collection_of_a_partial_payment_reaches_the_rounding_with_the_decimals_after_the_sixth()
    {
        var company = Database.CompanyId;
        var day = new DateOnly(2026, 10, 1);

        // Doua facturi identice de 300.000,00 lei cu TVA la incasare 3,00 lei, facute pe modul implicit. Din incasarea de 100.000,01 lei
        // (fin.usp_Allocation_CreateBatch): TVA-ul exigibil e 100.000,01 x 3,00 / 300.000,00 = 1,0000001 lei (taiat la 6 zecimale: 1,000000), iar
        // baza 100.000,01 x 299.997,00 / 300.000,00 = 99.999,0099999 lei. Modul 1: 1,00 si 99.999,01. Modul 4 (in sus): 1,01 si 99.999,01.
        // Baza e probata de a doua pereche de facturi, cu incasarea de 99.999,99 lei: baza 99.999,99 x 299.997,00 / 300.000,00 = 99.998,9900001 lei
        // (taiat la 6 zecimale: 99.998,990000, deci 99.998,99 pe orice mod) si TVA 99.999,99 x 3,00 / 300.000,00 = 0,9999999 lei.
        // Modul 1: 99.998,99 si 1,00. Modul 4 (in sus, rest sub jumatate de ban la baza): 99.999,00 si 1,00.
        // Expresia trimisa: ISNULL(TRY_CAST(suma AS decimal(15,2)) * TRY_CAST(TVA AS decimal(14,2)) / ABS(Amount) [decimal(19,2)], ...) = decimal(38,10).
        async Task<long> Invoice()
        {
            var partner = await NewPartner();
            var number = Interlocked.Increment(ref sequence);
            return await InTransaction(sp => sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync(new FacturaEmisa(number, partner, $"FV-{number}", day, day, "RON",
                1m, 300_000m, 300_000m, 3m, 3m, true, false, null, false, [new InvoiceDueDate(day.AddDays(30), 300_000m)], null, null, EInvoiceStatus.Accepted, null), Ct));
        }

        async Task<(decimal Base, decimal Vat)> Collected(long invoice, decimal amount)
        {
            var partner = await Query<int>("SELECT PartnerId FROM fin.OpenItem WHERE Id = @Id", new { Id = invoice });
            await InTransaction(sp => sp.GetRequiredService<ISettlementService>().RegisterPaymentAsync(new PaymentSettlementRequest(company, partner,
                PartnerRole.Customer, "Finance.CashDocument", Interlocked.Increment(ref sequence), "", $"CH-{sequence}", day.AddDays(4), "RON", 1m, amount,
                amount, false, [new SettlementTarget(invoice, null)], false), Ct));
            return await Query<(decimal, decimal)>("SELECT BaseAmountRon, VatAmountRon FROM fin.VatCashEntry WHERE OpenItemId = @Id", new { Id = invoice });
        }

        var (standard, up, standardBase, upBase) = (await Invoice(), await Invoice(), await Invoice(), await Invoice());
        Assert.Equal((99_999.01m, 1.00m), await Collected(standard, 100_000.01m));
        Assert.Equal((99_998.99m, 1.00m), await Collected(standardBase, 99_999.99m));

        await CompanyRoundingMode.SetAsync(Database.ConnectionString, company, MidpointRounding.ToPositiveInfinity);
        try
        {
            Assert.Equal((99_999.01m, 1.01m), await Collected(up, 100_000.01m));
            Assert.Equal((99_999.00m, 1.00m), await Collected(upBase, 99_999.99m));
        }
        finally
        {
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, company, MidpointRounding.AwayFromZero);
        }
    }

    [Fact]
    [Trait("Regula", "NET-14")]
    [Trait("Criteriu", "02.02-F4-A7")]
    public async Task The_shares_of_allocations_after_the_month_end_reach_the_rounding_with_the_decimals_after_the_sixth()
    {
        Permissions.UnionWith([FinancePermissions.FxView, FinancePermissions.FxRevalue]);
        var (date, monthEnd, payDay) = (new DateOnly(2024, 2, 10), new DateOnly(2024, 2, 29), new DateOnly(2024, 3, 5));
        await Rate(monthEnd, 4.80001m);
        await Rate(payDay.AddDays(-1), 4.90m);

        // Aceleasi documente in doua firme, toate facute pe modul implicit; modul se schimba numai inaintea validarii (fin.usp_FxRevaluation_Validate).
        // 1) O creanta de 300.000,00 EUR la 4,80, reevaluata la 4,80001: diferenta 3,00 lei. Incasarea din martie de 100.000,01 EUR ia din ea
        //    3,00 x 100.000,01 / 300.000,00 = 1,0000001 lei (taiat la 6 zecimale: 1,000000): 1,00 pe modul 1 si 1,01 pe modul 4, deci partidei i se
        //    aplica 2,00, respectiv 1,99.
        // 2) O factura de 299.999,99 lei indexata la 3,00 EUR. Incasarea de 4,90 lei la 4,90 stinge 1,00 EUR, adica 100.000,00 lei din factura
        //    (299.999,99 x 1,00 / 3,00 = 99.999,99667, rotunjit de aplicatie pe modul implicit), iar procedura masoara alocarea in valuta de referinta:
        //    100.000,00 x 3,00 / 299.999,99 = 1,0000000333 EUR (taiat la 6 zecimale: 1,000000): 1,00 pe modul 1 si 1,01 pe modul 4.
        // 3) O a doua creanta de 300.000,00 EUR, la fel reevaluata (diferenta 3,00 lei), incasata integral in martie in trei transe: 100.000,01,
        //    100.000,00 si 99.999,99 EUR. Partile cumulate sunt 3,00 x 100.000,01 / 300.000,00 = 1,0000001 si 3,00 x 200.000,01 / 300.000,00 =
        //    2,0000001 lei (taiate la 6 zecimale: 1,000000 si 2,000000). Modul 1: 1,00, apoi 2,00 - 1,00 = 1,00, iar ultima ia restul 3,00 - 2,00 = 1,00.
        //    Modul 4: 1,01, apoi 2,01 - 1,01 = 1,00, iar ultima 3,00 - 2,01 = 0,99. Cu partea alocarilor anterioare taiata la 6 zecimale, a doua
        //    transa ar lua 2,01 - 1,00 = 1,01, iar ultima 3,00 - 2,00 = 1,00.
        // Expresiile trimise: ISNULL(TRY_CAST(a AS decimal(15,2)) * TRY_CAST(b AS decimal(14,2)) / c [decimal(19,2)], ...) = decimal(38,10).
        async Task<(decimal Applied, (decimal Foreign, decimal Difference) Share, decimal IndexedForeign, string Closed)> Validated(int company,
            MidpointRounding mode)
        {
            var (first, second, third) = (await NewPartner(), await NewPartner(), await NewPartner());
            var number = Interlocked.Increment(ref sequence);
            var receivable = await InTransaction(sp => sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync(new FacturaEmisa(number, first, $"FV-{number}", date, date,
                "EUR", 4.80m, 300_000m, 1_440_000m, 0, 0, false, false, null, false, [new InvoiceDueDate(date.AddDays(60), 300_000m)], null, null, EInvoiceStatus.Accepted,
                null) { CompanyId = company }, Ct), company);
            number = Interlocked.Increment(ref sequence);
            var indexed = await InTransaction(sp => sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync(new FacturaEmisa(number, second, $"FV-{number}", date, date,
                "RON", 1m, 299_999.99m, 299_999.99m, 0, 0, false, false, null, false, [new InvoiceDueDate(date.AddDays(60), 299_999.99m)], null, null,
                EInvoiceStatus.Accepted, null) { CompanyId = company, IndexCurrencyCode = "EUR", IndexedAmount = 3m }, Ct), company);

            await InTransaction(sp => sp.GetRequiredService<ISettlementService>().RegisterPaymentAsync(new PaymentSettlementRequest(company, first, PartnerRole.Customer,
                "Finance.CashDocument", Interlocked.Increment(ref sequence), "", "FX-IN-1", payDay, "EUR", 4.85m, 100_000.01m, 485_000.05m, false,
                [new SettlementTarget(receivable, null)], false), Ct), company);
            await InTransaction(sp => sp.GetRequiredService<ISettlementService>().RegisterPaymentAsync(new PaymentSettlementRequest(company, second, PartnerRole.Customer,
                "Finance.CashDocument", Interlocked.Increment(ref sequence), "", "FX-IN-2", payDay, "RON", 1m, 4.90m, 4.90m, false,
                [new SettlementTarget(indexed, null)], false), Ct), company);
            Assert.Equal(100_000m, await Query<decimal>("SELECT DebitAmount FROM fin.Allocation WHERE DebitOpenItemId = @Id AND Status = 1", new { Id = indexed }));

            number = Interlocked.Increment(ref sequence);
            var closed = await InTransaction(sp => sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync(new FacturaEmisa(number, third, $"FV-{number}", date, date,
                "EUR", 4.80m, 300_000m, 1_440_000m, 0, 0, false, false, null, false, [new InvoiceDueDate(date.AddDays(60), 300_000m)], null, null, EInvoiceStatus.Accepted,
                null) { CompanyId = company }, Ct), company);
            foreach (var (part, ron) in new[] { (100_000.01m, 485_000.05m), (100_000.00m, 485_000.00m), (99_999.99m, 484_999.95m) })
            {
                await InTransaction(sp => sp.GetRequiredService<ISettlementService>().RegisterPaymentAsync(new PaymentSettlementRequest(company, third,
                    PartnerRole.Customer, "Finance.CashDocument", Interlocked.Increment(ref sequence), "", $"FX-IN-{sequence}", payDay, "EUR", 4.85m, part, ron, false,
                    [new SettlementTarget(closed, null)], false), Ct), company);
            }

            Assert.Equal(0m, await Query<decimal>("SELECT OpenAmount FROM fin.OpenItem WHERE Id = @Id", new { Id = closed }));

            var run = await Send(new GetFxRevaluation(await Send(new GenerateFxRevaluation(2024, 2), companyId: company)), companyId: company);
            var line = Assert.Single(run.Lines, l => l.OpenItemId == receivable);
            Assert.Equal(("300000.00", "1440000.00", "1440003.00", "3.00"), (line.ForeignAmount, line.CarryingAmountRon, line.RevaluedAmountRon, line.DifferenceRon));
            Assert.Equal("3.00", Assert.Single(run.Lines, l => l.OpenItemId == indexed).ForeignAmount);
            var closedLine = Assert.Single(run.Lines, l => l.OpenItemId == closed);
            Assert.Equal(("300000.00", "3.00"), (closedLine.ForeignAmount, closedLine.DifferenceRon));

            await CompanyRoundingMode.SetAsync(Database.ConnectionString, company, mode);
            try
            {
                await Send(new ValidateFxRevaluation(run.Id, run.RowVersion), companyId: company);
            }
            finally
            {
                await CompanyRoundingMode.SetAsync(Database.ConnectionString, company, MidpointRounding.AwayFromZero);
            }

            return (await Query<decimal>("SELECT AppliedDifferenceRon FROM fin.FxRevaluationLine WHERE RunId = @Run AND OpenItemId = @Id", new { Run = run.Id, Id = receivable }),
                await Query<(decimal, decimal)>("SELECT ForeignAmount, DifferenceRon FROM fin.FxDifference WHERE RevaluationRunId = @Run AND OpenItemId = @Id",
                    new { Run = run.Id, Id = receivable }),
                await Query<decimal>("SELECT ForeignAmount FROM fin.FxDifference WHERE RevaluationRunId = @Run AND OpenItemId = @Id", new { Run = run.Id, Id = indexed }),
                // Partile celor trei transe ale creantei inchise, in ordinea alocarilor.
                string.Join(" | ", (await QueryList<(decimal Foreign, decimal Difference)>(
                    "SELECT ForeignAmount, DifferenceRon FROM fin.FxDifference WHERE RevaluationRunId = @Run AND OpenItemId = @Id ORDER BY AllocationId",
                    new { Run = run.Id, Id = closed })).Select(x => FormattableString.Invariant($"{x.Foreign:0.00}: {x.Difference:0.00}"))));
        }

        Assert.Equal((2.00m, (100_000.01m, -1.00m), 1.00m, "100000.01: -1.00 | 100000.00: -1.00 | 99999.99: -1.00"),
            await Validated(Database.FxRetroCompanyId, MidpointRounding.AwayFromZero));
        Assert.Equal((1.99m, (100_000.01m, -1.01m), 1.01m, "100000.01: -1.01 | 100000.00: -1.00 | 99999.99: -0.99"),
            await Validated(Database.FxCompanyId, MidpointRounding.ToPositiveInfinity));
    }

    [Fact]
    [Trait("Regula", "NET-14")]
    [Trait("Criteriu", "02.02-F4-3.4")]
    public async Task An_outflow_from_a_currency_account_is_valued_at_the_rate_per_unit_with_eight_decimals()
    {
        var company = Database.FxSettingsCompanyId;
        var (buy, spend) = (new DateOnly(2025, 3, 3), new DateOnly(2025, 3, 10));
        await Rate(buy.AddDays(-3), 4.90m);
        // Cursul zilei e dat pentru 100 de unitati: 494,123456 / 100 = 4,94123456 lei pe unitate (8 zecimale; in decimal(19,6) ar fi 4,941235).
        await TestExchangeRate.SetAsync(Database.ConnectionString, "EUR", spend.AddDays(-3), 494.123456m, 100);

        // Intra 300.000,00 EUR la 4,90 (1.470.000,00 lei) si ies 100.000,00 EUR: valoarea contabila a iesirii e 490.000,00 lei, iar la cursul zilei
        // 100.000,00 x 4,94123456 = 494.123,456 lei: 494.123,46 pe modul 1 si 494.123,45 pe modul 3 (in jos, rest peste jumatate de ban); cu cursul
        // pe unitate scurtat la 6 zecimale ar fi 494.123,50 pe ambele. Expresia trimisa: CAST(suma AS decimal(19,2)) * CAST(curs AS decimal(18,8)) =
        // decimal(38,10). Cate un cont pe mod, pregatit pe modul implicit; modul se schimba inaintea validarii liniei de iesire.
        Assert.Equal((4_123.46m, "765", 490_000.00m, 494_123.46m), await Spent(company, buy, spend, 100_000m, MidpointRounding.AwayFromZero));
        Assert.Equal((4_123.45m, "765", 490_000.00m, 494_123.45m), await Spent(company, buy, spend, 100_000m, MidpointRounding.ToNegativeInfinity));
    }

    [Fact]
    [Trait("Regula", "NET-14")]
    [Trait("Criteriu", "02.02-F4-3.4")]
    public async Task The_carrying_value_of_an_outflow_reaches_the_rounding_with_the_decimals_after_the_sixth()
    {
        var company = Database.FxSettingsCompanyId;
        var (buy, spend) = (new DateOnly(2025, 5, 5), new DateOnly(2025, 5, 12));
        await Rate(buy.AddDays(-3), 0.00001m);
        await Rate(spend.AddDays(-3), 4.94m);

        // Intra 300.000,00 EUR la 0,00001 (3,00 lei) si ies 100.000,01 EUR: valoarea contabila a iesirii e 100.000,01 x 3,00 / 300.000,00 = 1,0000001 lei
        // (taiat la 6 zecimale: 1,000000): 1,00 pe modul 1 si 1,01 pe modul 4 (in sus). La cursul zilei: 100.000,01 x 4,94 = 494.000,0494, deci
        // 494.000,05 pe ambele moduri; castigul e 493.999,05, respectiv 493.999,04.
        // Expresia trimisa: ISNULL(TRY_CAST(-@PartAmount AS decimal(15,2)) * TRY_CAST(@CarryingBefore AS decimal(14,2)) / @BalanceBefore [decimal(19,2)], ...)
        // = decimal(38,10).
        Assert.Equal((493_999.05m, "765", 1.00m, 494_000.05m), await Spent(company, buy, spend, 100_000.01m, MidpointRounding.AwayFromZero));
        Assert.Equal((493_999.04m, "765", 1.01m, 494_000.05m), await Spent(company, buy, spend, 100_000.01m, MidpointRounding.ToPositiveInfinity));
    }

    /// <summary>
    /// Un cont nou in care intra 300.000,00 EUR si din care iese suma data, cu diferenta realizata la iesire (fin.usp_FxOutflow_Record). Extrasele si
    /// explicatia se fac pe modul implicit; modul cerut se pune chiar inaintea validarii liniei de iesire si se readuce dupa.
    /// </summary>
    private async Task<(decimal Difference, string Account, decimal Carrying, decimal Settlement)> Spent(int company, DateOnly buy, DateOnly spend, decimal amount,
        MidpointRounding mode)
    {
        Permissions.UnionWith([FinancePermissions.BankView, FinancePermissions.BankStatementImport, FinancePermissions.BankStatementReconcile,
            FinancePermissions.BankStatementValidate]);
        var fee = await OperationType("BANK-COMISION");
        var (eur, iban) = await NewBank("EUR", company);
        await SingleLine(eur, iban, 0m, new TestEntry(buy, 300_000m, Unique("IN"), null, null, "Incasare EUR"), company);
        var outflow = await SingleLine(eur, iban, 300_000m, new TestEntry(spend, -amount, Unique("OUT"), null, null, "Comision"), company);
        var explained = await Send(new ExplainBankStatementLine(outflow.Id,
            [new BankLinePartInput(fee, (-amount).ToString(System.Globalization.CultureInfo.InvariantCulture), null, null, null, null, null, null, null, null, null)],
            outflow.RowVersion), companyId: company);

        await Option(company, "true");
        await CompanyRoundingMode.SetAsync(Database.ConnectionString, company, mode);
        try
        {
            await Send(new ValidateBankStatementLines([new BankLineVersion(outflow.Id, explained.RowVersion)]), companyId: company);
        }
        finally
        {
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, company, MidpointRounding.AwayFromZero);
            await Option(company, "false");
        }

        return await Query<(decimal, string, decimal, decimal)>("""
            SELECT x.DifferenceRon, x.GlAccountCode, x.CarryingAmountRon, x.SettlementAmountRon
            FROM fin.FxDifference AS x JOIN fin.BankStatementLinePart AS p ON p.Id = x.BankStatementLinePartId
            WHERE p.BankStatementLineId = @Line AND x.Source = 3
            """, new { Line = outflow.Id });
    }

    /// <summary>Optiunea Fin.Fx.RealizeOnTreasuryOutflow a firmei (F4 3.4): diferenta realizata la iesirea din contul in valuta.</summary>
    private Task<int> Option(int company, string value) => InTransaction(async sp =>
    {
        await sp.GetRequiredService<IFinanceSettings>().SaveAsync(company, "Fin.Fx.RealizeOnTreasuryOutflow", value, Database.AdminId, Ct);
        return 0;
    }, company);

    private async Task<BankStatementLineDto> SingleLine(int account, string iban, decimal opening, TestEntry entry, int company)
    {
        var imported = Assert.Single((await Import(account, StatementFiles.Camt053(iban, "EUR", opening, [entry], "1"), companyId: company)).Statements);
        return Assert.Single((await Send(new GetBankStatement(imported.BankStatementId), companyId: company)).Lines);
    }

    private Task<decimal> Left(long id) => Query<decimal>("SELECT IndexedOpenAmount FROM fin.OpenItem WHERE Id = @Id", new { Id = id });

    /// <summary>O incasare in lei de la client, nealocata (partida de plata scrisa direct, fara alocarea automata a aplicatiei).</summary>
    private async Task<long> Payment(int company, int partner, DateOnly day, decimal amount)
    {
        var number = Interlocked.Increment(ref sequence);
        return (await InTransaction(sp => sp.GetRequiredService<ISettlementStore>().CreateItemAsync(new OpenItemRecord(company, partner, PartnerRole.Customer,
            OpenItemKind.Payment, "Finance", "Finance.CashDocument", number, "", $"CH-{number}", day, day, day, "RON", 1m, -amount, -amount, 0, 0, false, null,
            EInvoiceStatus.NotApplicable, null, null, null, null, []), Database.AdminId, Ct), company)).Id;
    }

    /// <summary>
    /// O alocare in lei intre factura si incasare, cu aceeasi suma pe ambele parti, scrisa de fin.usp_Allocation_CreateBatch. Prin aplicatie, plata unei
    /// facturi indexate stinge o suma de referinta deja rotunjita (FxCalculator.Plan), deci restul recalculat de procedura nu cade peste un ban intreg.
    /// </summary>
    private async Task<long> Allocate(int company, long invoice, long payment, decimal amount, DateOnly day)
    {
        await InTransaction(sp => sp.GetRequiredService<ISettlementStore>().AllocateAsync(company,
            [new PlannedAllocation(new AllocationRequest(invoice, payment, amount, day, AllocationSource.Manual), day,
                new FxPlanRow(invoice, payment, amount, amount, amount, amount, null, null, 0m, null))], Database.AdminId, Ct), company);
        return await Query<long>("SELECT Id FROM fin.Allocation WHERE DebitOpenItemId = @Invoice AND CreditOpenItemId = @Payment AND Status = 1",
            new { Invoice = invoice, Payment = payment });
    }

    private static string TextAmount(decimal value) => value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    private static DateTime Date(DateOnly day) => day.ToDateTime(TimeOnly.MinValue);

    /// <summary>Randurile primului set de rezultate al unei proceduri, pe nume de coloana.</summary>
    private async Task<IReadOnlyList<IDictionary<string, object>>> Proc(string name, object parameters)
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        return (await connection.QueryAsync(name, parameters, commandType: CommandType.StoredProcedure)).Select(r => (IDictionary<string, object>)r).ToList();
    }
}
