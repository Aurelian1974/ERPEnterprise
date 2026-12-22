using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application;
using Erp.Finance.Application.Bank;
using Erp.Finance.Application.Fx;
using Erp.Finance.Application.Settlement;
using Erp.Finance.Application.Treasury;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Contracts.Treasury;
using Erp.Finance.Domain.Settlement;
using Erp.Finance.Domain.Treasury;
using Erp.Finance.Tests.Bank;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// Reevaluarea valutara pe un mod de rotunjire cu directie (NET-14, R112): fin.usp_FxRevaluation_Generate rotunjeste marimea si pune semnul dupa
/// (core.fn_RoundMagnitude), deci o datorie se reevalueaza in oglinda cu o creanta de aceeasi marime, iar validarea scrie aceleasi valori in partide.
/// </summary>
[Trait("Category", "Integration")]
public sealed class FxRevaluationRoundingIntegrationTests(FinanceDatabase database) : BankTestBase(database), IClassFixture<FinanceDatabase>
{
    private static long invoiceSequence = 7_700_000;

    [Fact]
    [Trait("Regula", "NET-14")]
    [Trait("Criteriu", "02.01-A10")]
    public async Task A_payable_is_revalued_as_the_mirror_of_a_receivable_on_a_directional_rounding_mode()
    {
        Permissions.UnionWith([FinancePermissions.FxView, FinancePermissions.FxRevalue]);
        var company = Database.FxCompanyId;
        await Rate(new DateOnly(2024, 1, 31), 4.90m);

        // 10,25 EUR la 4,80 = 49,20 lei; la cursul de 4,90 al sfarsitului de luna: 50,225 lei, jumatate de ban.
        var partner = await NewPartner();
        var date = new DateOnly(2024, 1, 10);
        var sequence = Interlocked.Increment(ref invoiceSequence);
        var customer = await InTransaction(sp => sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync(new FacturaEmisa(sequence, partner, $"FV-{sequence}", date,
            date, "EUR", 4.80m, 10.25m, 49.20m, 0, 0, false, false, null, false, [new InvoiceDueDate(date.AddDays(60), 10.25m)], null, null, EInvoiceStatus.Accepted,
            null) { CompanyId = company }, Ct));
        sequence = Interlocked.Increment(ref invoiceSequence);
        var supplier = await InTransaction(sp => sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync(new FacturaFurnizorValidata(sequence, partner,
            $"FF-{sequence}", date, date, "EUR", 4.80m, 10.25m, 49.20m, 0, 0, false, false, null, false, [new InvoiceDueDate(date.AddDays(60), 10.25m)], null, null,
            EInvoiceStatus.ReceivedFromSpv, null) { CompanyId = company }, Ct));

        async Task<(FxRunDto Run, IReadOnlyList<(long Item, string Foreign, string Carrying, string Revalued, string Difference)> Lines)> Generated()
        {
            var run = await Send(new GetFxRevaluation(await Send(new GenerateFxRevaluation(2024, 1), companyId: company)), companyId: company);
            return (run, run.Lines.OrderBy(l => l.OpenItemId).Select(l => (l.OpenItemId!.Value, l.ForeignAmount, l.CarryingAmountRon, l.RevaluedAmountRon,
                l.DifferenceRon)).ToList());
        }

        // Modul implicit (jumatatea departe de zero): 50,23 si -50,23.
        var standard = await Generated();
        Assert.Equal([(customer, "10.25", "49.20", "50.23", "1.03"), (supplier, "-10.25", "-49.20", "-50.23", "-1.03")], standard.Lines);

        await CompanyRoundingMode.SetAsync(Database.ConnectionString, company, MidpointRounding.ToNegativeInfinity);
        try
        {
            // Modul 3 (in jos), ciorna regenerata: marimea 50,225 coboara la 50,22 si semnul datoriei se pune dupa; rotunjirea cu semn ar da -50,23.
            var down = await Generated();
            Assert.Equal(standard.Run.Id, down.Run.Id);
            Assert.Equal([(customer, "10.25", "49.20", "50.22", "1.02"), (supplier, "-10.25", "-49.20", "-50.22", "-1.02")], down.Lines);

            await Send(new ValidateFxRevaluation(down.Run.Id, down.Run.RowVersion), companyId: company);
            Assert.Equal((50.22m, 4.90m), await Query<(decimal, decimal)>("SELECT OpenAmountRon, CarryingRate FROM fin.OpenItem WHERE Id = @Id", new { Id = customer }));
            Assert.Equal((-50.22m, 4.90m), await Query<(decimal, decimal)>("SELECT OpenAmountRon, CarryingRate FROM fin.OpenItem WHERE Id = @Id", new { Id = supplier }));
        }
        finally
        {
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, company, MidpointRounding.AwayFromZero);
        }
    }

    [Fact]
    [Trait("Regula", "NET-14")]
    [Trait("Criteriu", "02.02-F4-A7")]
    public async Task Allocations_after_the_month_end_take_their_share_of_the_difference_with_the_rounding_mode_of_the_company()
    {
        Permissions.UnionWith([FinancePermissions.FxView, FinancePermissions.FxRevalue]);
        var company = Database.FxRetroCompanyId;
        await Rate(new DateOnly(2024, 2, 29), 4.81m);
        await Rate(new DateOnly(2024, 3, 4), 4.90m);
        var partner = await NewPartner();
        var (date, payDay) = (new DateOnly(2024, 2, 10), new DateOnly(2024, 3, 5));

        await CompanyRoundingMode.SetAsync(Database.ConnectionString, company, MidpointRounding.ToNegativeInfinity);
        try
        {
            // O datorie de 100 EUR la 4,80, reevaluata la 4,81: diferenta -1,00 leu. O factura de 20.000 lei indexata la 4.100 EUR.
            var sequence = Interlocked.Increment(ref invoiceSequence);
            var supplier = await InTransaction(sp => sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync(new FacturaFurnizorValidata(sequence, partner,
                $"FF-{sequence}", date, date, "EUR", 4.80m, 100m, 480m, 0, 0, false, false, null, false, [new InvoiceDueDate(date.AddDays(60), 100m)], null, null,
                EInvoiceStatus.ReceivedFromSpv, null) { CompanyId = company }, Ct));
            sequence = Interlocked.Increment(ref invoiceSequence);
            var indexed = await InTransaction(sp => sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync(new FacturaEmisa(sequence, partner, $"FV-{sequence}", date,
                date, "RON", 1m, 20_000m, 20_000m, 0, 0, false, false, null, false, [new InvoiceDueDate(date.AddDays(60), 20_000m)], null, null, EInvoiceStatus.Accepted,
                null) { CompanyId = company, IndexCurrencyCode = "EUR", IndexedAmount = 4_100m }, Ct));

            // Platile din martie, inregistrate inaintea reevaluarii lui februarie: 50,50 EUR din datorie si 1.005,53 lei din factura indexata.
            await InTransaction(sp => sp.GetRequiredService<ISettlementService>().RegisterPaymentAsync(new PaymentSettlementRequest(company, partner, PartnerRole.Supplier,
                "Finance.CashDocument", Interlocked.Increment(ref invoiceSequence), "", "FX-OUT", payDay, "EUR", 4.85m, 50.50m, 244.92m, false,
                [new SettlementTarget(supplier, null)], false), Ct), company);
            await InTransaction(sp => sp.GetRequiredService<ISettlementService>().RegisterPaymentAsync(new PaymentSettlementRequest(company, partner, PartnerRole.Customer,
                "Finance.CashDocument", Interlocked.Increment(ref invoiceSequence), "", "FX-IN", payDay, "RON", 1m, 1_005.53m, 1_005.53m, false,
                [new SettlementTarget(indexed, null)], false), Ct), company);

            var run = await Send(new GetFxRevaluation(await Send(new GenerateFxRevaluation(2024, 2), companyId: company)), companyId: company);
            var line = Assert.Single(run.Lines, l => l.OpenItemId == supplier);
            Assert.Equal(("-100.00", "-480.00", "-481.00", "-1.00"), (line.ForeignAmount, line.CarryingAmountRon, line.RevaluedAmountRon, line.DifferenceRon));
            await Send(new ValidateFxRevaluation(run.Id, run.RowVersion), companyId: company);

            // Partea platii din diferenta datoriei: -1,00 x 50,50 / 100 = -0,505, pe modul 3 -0,50 (marimea rotunjita, semnul dupa; cu semn ar fi -0,51),
            // deci partidei i se aplica -0,50, iar alocarea primeste corectia de 0,50.
            Assert.Equal(-0.50m, await Query<decimal>("SELECT AppliedDifferenceRon FROM fin.FxRevaluationLine WHERE RunId = @Run AND OpenItemId = @Id",
                new { Run = run.Id, Id = supplier }));
            Assert.Equal((50.50m, 0.50m), await Query<(decimal, decimal)>(
                "SELECT ForeignAmount, DifferenceRon FROM fin.FxDifference WHERE RevaluationRunId = @Run AND OpenItemId = @Id", new { Run = run.Id, Id = supplier }));

            // Incasarea facturii indexate, masurata in valuta de referinta. Aplicatia stinge o suma deja rotunjita (1.005,53 lei la 4,90 = 205,21 EUR,
            // adica 1.001,02 lei din factura), deci procedura nu primeste o jumatate de ban: 1.001,02 x 4.100 / 20.000 = 205,2091 EUR, pe modul 3
            // 205,20 (modul fix ar da 205,21).
            Assert.Equal(1_001.02m, await Query<decimal>("SELECT DebitAmount FROM fin.Allocation WHERE DebitOpenItemId = @Id AND Status = 1", new { Id = indexed }));
            Assert.Equal(205.20m, await Query<decimal>("SELECT ForeignAmount FROM fin.FxDifference WHERE RevaluationRunId = @Run AND OpenItemId = @Id",
                new { Run = run.Id, Id = indexed }));
        }
        finally
        {
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, company, MidpointRounding.AwayFromZero);
        }
    }

    [Fact]
    [Trait("Regula", "NET-14")]
    [Trait("Criteriu", "02.02-F4-A10")]
    public async Task An_overdrawn_currency_account_is_valued_and_revalued_as_a_rounded_magnitude_on_a_directional_rounding_mode()
    {
        Permissions.UnionWith([FinancePermissions.FxView, FinancePermissions.FxRevalue, FinancePermissions.BankView, FinancePermissions.BankStatementImport]);
        var company = Database.FxBankCompanyId;
        var (day, monthEnd) = (new DateOnly(2024, 4, 2), new DateOnly(2024, 4, 30));
        await Rate(day.AddDays(-1), 4.90m);
        await Rate(monthEnd, 4.94m);

        await CompanyRoundingMode.SetAsync(Database.ConnectionString, company, MidpointRounding.ToNegativeInfinity);
        try
        {
            // Contul porneste descoperit cu -10,25 EUR la 4,90 (-50,225 lei, pe modul 3 -50,22; cu semn ar fi -50,23) si primeste 1 EUR (4,90 lei).
            var (eur, iban) = await NewBank("EUR", company);
            await Import(eur, StatementFiles.Camt053(iban, "EUR", -10.25m, [new TestEntry(day, 1m, Unique("IN"))], "1"), companyId: company);

            // La sfarsitul lunii, -9,25 EUR la 4,94 = -45,695 lei: -45,69 ca marime rotunjita (cu semn ar fi -45,70).
            var value = Assert.Single(await Send(new GetTreasuryFxValues(monthEnd, eur), companyId: company));
            Assert.Equal(("-9.25", "-45.32", "-45.69", "-0.37"), (value.Balance, value.CarryingAmountRon, value.CurrentValueRon, value.UnrealizedRon));

            var run = await Send(new GetFxRevaluation(await Send(new GenerateFxRevaluation(2024, 4), companyId: company)), companyId: company);
            var line = Assert.Single(run.Lines, l => l.ElementKind == 2);
            Assert.Equal(("-9.25", "-45.32", "-45.69", "-0.37"), (line.ForeignAmount, line.CarryingAmountRon, line.RevaluedAmountRon, line.DifferenceRon));
        }
        finally
        {
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, company, MidpointRounding.AwayFromZero);
        }
    }

    [Fact]
    [Trait("Regula", "NET-14")]
    [Trait("Criteriu", "02.01-A10")]
    public async Task The_balance_in_lei_of_an_overdrawn_currency_cash_register_is_a_rounded_magnitude_on_a_directional_rounding_mode()
    {
        var day = new DateOnly(2024, 4, 30);
        await Rate(day, 4.94m);
        var cash = (await Send(new SaveTreasuryAccount(null, TreasuryAccountKind.Cash, Unique("CASA-"), "Casa valuta", Database.HeadOfficeId, "EUR", null, null,
            Database.CashierId, null, null, null, null, CashCloseMode.OnDemand, null, true, [new TreasuryCashierInput(Database.CashierId, true, null, null)], null))).Id;
        // Soldul negativ e pus direct in registrul zilei: interogarea altor module (F1 6) trebuie sa-l converteasca la fel ca restul trezoreriei.
        await Query<int>("""
            INSERT INTO fin.CashRegisterDay (TreasuryAccountId, [Day], OpeningBalance, CreatedBy) VALUES (@Id, @Day, -10.25, 1);
            SELECT @@ROWCOUNT
            """, new { Id = cash, Day = day.ToDateTime(TimeOnly.MinValue) });

        await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.ToNegativeInfinity);
        try
        {
            // -10,25 EUR la 4,94 = -50,635 lei: -50,63 ca marime rotunjita (cu semn ar fi -50,64).
            var balance = await InTransaction(sp => sp.GetRequiredService<ITreasuryAccountQueries>().GetBalanceAsync(Database.CompanyId, cash, day, Ct));
            Assert.Equal((-10.25m, -50.63m), (balance.Balance, balance.BalanceRon));
        }
        finally
        {
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.AwayFromZero);
        }
    }
}
