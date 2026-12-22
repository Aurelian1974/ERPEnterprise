using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application;
using Erp.Finance.Application.Fx;
using Erp.Finance.Application.Settlement;
using Erp.Finance.Contracts.Settlement;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// Reevaluarea valutara pe un mod de rotunjire cu directie (NET-14, R112): fin.usp_FxRevaluation_Generate rotunjeste marimea si pune semnul dupa
/// (core.fn_RoundMagnitude), deci o datorie se reevalueaza in oglinda cu o creanta de aceeasi marime, iar validarea scrie aceleasi valori in partide.
/// </summary>
[Trait("Category", "Integration")]
public sealed class FxRevaluationRoundingIntegrationTests(FinanceDatabase database) : FinanceTestBase(database), IClassFixture<FinanceDatabase>
{
    private static long invoiceSequence = 7_700_000;

    [Fact]
    [Trait("Regula", "NET-14")]
    [Trait("Criteriu", "02.01-A10")]
    public async Task A_payable_is_revalued_as_the_mirror_of_a_receivable_on_a_directional_rounding_mode()
    {
        Permissions.UnionWith([FinancePermissions.FxView, FinancePermissions.FxRevalue]);
        var company = Database.FxCompanyId;
        await Query<int>("""
            MERGE core.ExchangeRate AS t USING (SELECT 'EUR' AS CurrencyCode, @Day AS RateDate) AS s ON t.CurrencyCode = s.CurrencyCode AND t.RateDate = s.RateDate
            WHEN MATCHED THEN UPDATE SET Rate = 4.90, Multiplier = 1
            WHEN NOT MATCHED THEN INSERT (CurrencyCode, RateDate, Rate, Multiplier, Source, CreatedBy) VALUES ('EUR', @Day, 4.90, 1, 'BNR', 1);
            SELECT @@ROWCOUNT
            """, new { Day = new DateOnly(2024, 1, 31).ToDateTime(TimeOnly.MinValue) });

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

    private async Task<int> NewPartner()
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        return await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
            VALUES (@Code, N'Partener Reevaluare SRL', 1, @FiscalCode, 1, 1, 1, N'Str. Mare 1', N'Cluj-Napoca', N'CJ', 'RO', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Code = Unique("PR-"), FiscalCode = Random.Shared.Next(10_000_000, 99_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture) });
    }
}
