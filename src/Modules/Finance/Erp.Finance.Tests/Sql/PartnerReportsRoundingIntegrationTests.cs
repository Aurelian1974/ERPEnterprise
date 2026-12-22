using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application;
using Erp.Finance.Application.Settlement;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Domain.Settlement;
using Erp.Testing.Sql;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// Rapoartele pe parteneri, restul de referinta al facturii indexate si TVA-ul la incasare pe un mod de rotunjire cu directie (NET-14, R112):
/// procedurile rotunjesc marimea si pun semnul dupa (core.fn_RoundMagnitude), deci restul in lei al unei datorii e oglinda celui al unei creante.
/// Clasa are baza ei, deci schimbarea politicii nu atinge alte teste.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PartnerReportsRoundingIntegrationTests(FinanceDatabase database) : FinanceTestBase(database), IClassFixture<FinanceDatabase>
{
    private static readonly DateOnly Day = new(2026, 10, 1);
    private static long sequence = 7_900_000;

    [Fact]
    [Trait("Regula", "NET-14")]
    [Trait("Criteriu", "02.01-A10")]
    public async Task The_open_amount_in_lei_of_a_payable_is_a_rounded_magnitude_in_the_partner_reports_on_a_directional_rounding_mode()
    {
        var partner = await NewPartner();
        var due = Day.AddDays(30);
        await Mode(MidpointRounding.ToNegativeInfinity);
        try
        {
            // O datorie de 10,25 EUR la 4,90: -50,225 lei. Pe modul 3 marimea coboara la 50,22 si semnul se pune dupa; cu semn ar fi -50,23.
            var number = Interlocked.Increment(ref sequence);
            var item = await InTransaction(sp => sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync(new FacturaFurnizorValidata(number, partner, $"FF-{number}",
                Day, Day, "EUR", 4.90m, 10.25m, 50.22m, 0, 0, false, false, null, false, [new InvoiceDueDate(due, 10.25m)], null, null, EInvoiceStatus.ReceivedFromSpv,
                null), Ct));

            // Fisa partenerilor (fin.usp_PartnerBalance_List).
            var balances = await Proc("fin.usp_PartnerBalance_List", new { Database.CompanyId, AsOf = Date(Day), Role = (byte)2 });
            Assert.Equal(-50.22m, Assert.Single(balances, r => (int)r["PartnerId"] == partner)["BalanceRon"]);

            // Scadentarul: partidele unei zile (suma in valoare absoluta) si totalul pe zile (fin.usp_DueSchedule_Items, fin.usp_DueSchedule_Report).
            var items = await Proc("fin.usp_DueSchedule_Items", new { Database.CompanyId, Role = (byte)2, Day = Date(due) });
            Assert.Equal(50.22m, Assert.Single(items, r => (long)r["OpenItemId"] == item)["OpenRon"]);
            var days = await Proc("fin.usp_DueSchedule_Report", new { Database.CompanyId, From = Date(due), To = Date(due) });
            Assert.Equal(50.22m, Assert.Single(days, r => r["DueDay"] is not null)["PayableRon"]);

            // Confirmarea de sold (fin.usp_BalanceConfirmation_Generate).
            await Proc("fin.usp_BalanceConfirmation_Generate", new { Database.CompanyId, Number = Unique("CS"), AsOf = Date(Day), Role = (byte)2, MinBalance = 0m,
                PartnerIds = $"[{partner}]", UserId = Database.AdminId });
            Assert.Equal(-50.22m, await Query<decimal>("SELECT OurBalance FROM fin.BalanceConfirmation WHERE CompanyId = @CompanyId AND PartnerId = @Partner",
                new { Database.CompanyId, Partner = partner }));

            // Reconcilierea cu contabilitatea (fin.usp_Reconciliation_Get): soldul din evidenta pe parteneri si, in explicatie, suma documentului
            // ramas in coada de contare.
            Assert.Equal(1, await Query<int>("""
                INSERT INTO fin.PostingQueue (EventId, EventType, CompanyId, SourceDocumentType, SourceDocumentId, AccountingDate, Reason, Payload)
                SELECT NEWID(), 'Test', o.CompanyId, o.SourceDocumentType, o.SourceDocumentId, o.DocumentDate, 1, N'{}' FROM fin.OpenItem AS o WHERE o.Id = @Id;
                SELECT @@ROWCOUNT
                """, new { Id = item }));
            await using var connection = new SqlConnection(Database.ConnectionString);
            await using var reconciliation = await connection.QueryMultipleAsync("fin.usp_Reconciliation_Get", new { Database.CompanyId, AsOf = Date(Day), Explain = true },
                commandType: CommandType.StoredProcedure);
            var rows = (await reconciliation.ReadAsync()).Select(r => (IDictionary<string, object>)r).ToList();
            var explained = (await reconciliation.ReadAsync()).Select(r => (IDictionary<string, object>)r).ToList();
            Assert.Equal(-50.22m, Assert.Single(rows, r => (byte)r["Area"] == 2 && (int)r["KeyId"] == partner)["Subledger"]);
            Assert.Equal(-50.22m, Assert.Single(explained, r => (int)r["KeyId"] == partner)["Amount"]);
        }
        finally
        {
            await Mode(MidpointRounding.AwayFromZero);
        }
    }

    [Fact]
    [Trait("Regula", "NET-14")]
    [Trait("Criteriu", "02.02-F4-A3")]
    public async Task The_reference_amount_left_on_an_indexed_payable_is_a_rounded_magnitude_on_a_directional_rounding_mode()
    {
        Permissions.UnionWith([FinancePermissions.AllocationUndo, FinancePermissions.AllocationManage]);
        var partner = await NewPartner();
        var payDay = Day.AddDays(4);
        await Rate(payDay.AddDays(-1), 4.90m);
        Task<decimal> Left(long id) => Query<decimal>("SELECT IndexedOpenAmount FROM fin.OpenItem WHERE Id = @Id", new { Id = id });
        Task Pay(long invoice, decimal amount) => InTransaction(sp => sp.GetRequiredService<ISettlementService>().RegisterPaymentAsync(new PaymentSettlementRequest(
            Database.CompanyId, partner, PartnerRole.Supplier, "Finance.CashDocument", Interlocked.Increment(ref sequence), "", $"OP-{sequence}", payDay, "RON", 1m, amount,
            amount, false, [new SettlementTarget(invoice, null)], false), Ct));

        // Aplicatia stinge din factura o suma deja rotunjita, deci restul de referinta recalculat de proceduri (suma de referinta x restul in lei /
        // suma in lei) cade langa un ban intreg, nu la jumatate: modul cu directie se vede cand valoarea e putin sub ban.
        // Pe modul implicit: 1.005,48 lei la 4,90 sting 205,20 EUR, adica 1.000,98 lei din 20.000; raman 18.999,02 lei si 3.894,7991 EUR, rotunjit 3.894,80.
        var number = Interlocked.Increment(ref sequence);
        var invoice = await InTransaction(sp => sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync(new FacturaFurnizorValidata(number, partner, $"FF-{number}",
            Day, Day, "RON", 1m, 20_000m, 20_000m, 0, 0, false, false, null, false, [new InvoiceDueDate(Day.AddDays(45), 20_000m)], null, null,
            EInvoiceStatus.ReceivedFromSpv, null) { IndexCurrencyCode = "EUR", IndexedAmount = 4_100m }, Ct));
        Assert.Equal(-4_100m, await Left(invoice));
        await Pay(invoice, 1_005.48m);
        Assert.Equal(-3_894.80m, await Left(invoice));

        await Mode(MidpointRounding.ToNegativeInfinity);
        try
        {
            // Modul 3 (in jos): marimea 3.894,7991 coboara la 3.894,79 si semnul datoriei se pune dupa; rotunjirea cu semn si modul fix ar da -3.894,80.
            // Raportul de expunere recalculeaza restul de referinta la data (fin.usp_FxExposure_Report).
            var exposure = await Proc("fin.usp_FxExposure_Report", new { Database.CompanyId, AsOf = Date(payDay) });
            Assert.Equal(-3_894.79m, Assert.Single(exposure, r => (string)r["Description"] == $"FF-{number}")["Amount"]);

            // Reindexarea unei partide platite partial (fin.usp_OpenItem_SetIndex).
            await Proc("fin.usp_OpenItem_SetIndex", new { Database.CompanyId, Id = invoice, IndexCurrencyCode = "EUR", IndexedAmount = 4_100m });
            Assert.Equal(-3_894.79m, await Left(invoice));

            // A doua plata (fin.usp_Allocation_CreateBatch): 2.450 lei la 4,90 sting 500 EUR, adica 2.439,03 lei din cei 18.999,02 ramasi
            // (18.999,02 x 500 / 3.894,79, in jos); raman 16.559,99 lei si 3.394,79795 EUR: -3.394,79 (cu semn sau pe modul fix -3.394,80).
            await Pay(invoice, 2_450m);
            Assert.Equal(-16_559.99m, await Query<decimal>("SELECT OpenAmount FROM fin.OpenItem WHERE Id = @Id", new { Id = invoice }));
            Assert.Equal(-3_394.79m, await Left(invoice));

            // Desfacerea ei readuce restul de dinainte, recalculat (fin.usp_Allocation_Undo): 3.894,7991, deci -3.894,79.
            await Query<int>("UPDATE fin.OpenItem SET IndexedOpenAmount = -1 WHERE Id = @Id; SELECT @@ROWCOUNT", new { Id = invoice });
            var second = await Query<long>("SELECT TOP (1) Id FROM fin.Allocation WHERE DebitOpenItemId = @Id OR CreditOpenItemId = @Id ORDER BY Id DESC", new { Id = invoice });
            await Send(new UndoAllocation(second, "Test"));
            Assert.Equal(-3_894.79m, await Left(invoice));
        }
        finally
        {
            await Mode(MidpointRounding.AwayFromZero);
        }
    }

    [Fact]
    [Trait("Regula", "NET-14")]
    [Trait("Criteriu", "02.02-F3-A9")]
    public async Task The_vat_on_collection_of_a_partial_payment_follows_the_rounding_mode_of_the_company()
    {
        var partner = await NewPartner();
        await Mode(MidpointRounding.ToNegativeInfinity);
        try
        {
            // Factura de 4.000 lei cu TVA la incasare 1.000 lei; din incasarea de 1.001,02 lei, TVA-ul exigibil e 250,255 si baza 750,765:
            // pe modul 3 250,25 si 750,76 (modul fix ar da 250,26 si 750,77).
            var number = Interlocked.Increment(ref sequence);
            var invoice = await InTransaction(sp => sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync(new FacturaEmisa(number, partner, $"FV-{number}", Day, Day, "RON",
                1m, 4_000m, 4_000m, 1_000m, 1_000m, true, false, null, false, [new InvoiceDueDate(Day.AddDays(30), 4_000m)], null, null, EInvoiceStatus.Accepted, null), Ct));
            await InTransaction(sp => sp.GetRequiredService<ISettlementService>().RegisterPaymentAsync(new PaymentSettlementRequest(Database.CompanyId, partner,
                PartnerRole.Customer, "Finance.CashDocument", Interlocked.Increment(ref sequence), "", $"CH-{sequence}", Day.AddDays(4), "RON", 1m, 1_001.02m, 1_001.02m, false,
                [new SettlementTarget(invoice, null)], false), Ct));
            Assert.Equal((750.76m, 250.25m), await Query<(decimal, decimal)>("SELECT BaseAmountRon, VatAmountRon FROM fin.VatCashEntry WHERE OpenItemId = @Id",
                new { Id = invoice }));
        }
        finally
        {
            await Mode(MidpointRounding.AwayFromZero);
        }
    }

    private Task Mode(MidpointRounding mode) => CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, mode);

    private static DateTime Date(DateOnly day) => day.ToDateTime(TimeOnly.MinValue);

    /// <summary>Randurile primului set de rezultate al unei proceduri, pe nume de coloana.</summary>
    private async Task<IReadOnlyList<IDictionary<string, object>>> Proc(string name, object parameters)
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        return (await connection.QueryAsync(name, parameters, commandType: CommandType.StoredProcedure)).Select(r => (IDictionary<string, object>)r).ToList();
    }
}
