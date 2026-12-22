using Erp.Core.Contracts;
using Erp.Finance.Application;
using Erp.Finance.Application.Settlement;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Domain.Settlement;
using Erp.Testing.Sql;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// Compensarea in valuta pe un mod de rotunjire cu directie (NET-14, R112): fin.usp_Compensation_Validate rotunjeste marimea valorii in lei a
/// partidei tehnice si pune semnul dupa (core.fn_RoundMagnitude), deci cele doua partide tehnice ale unui PV sunt una oglinda celeilalte.
/// </summary>
[Trait("Category", "Integration")]
public sealed class CompensationRoundingIntegrationTests(FinanceDatabase database) : FinanceTestBase(database), IClassFixture<FinanceDatabase>
{
    private static readonly DateOnly Day = new(2026, 10, 1);
    private static long invoiceSequence = 7_800_000;

    [Fact]
    [Trait("Regula", "NET-14")]
    [Trait("Criteriu", "02.02-F3-A9")]
    public async Task The_technical_items_of_a_currency_compensation_mirror_each_other_on_a_directional_rounding_mode()
    {
        Permissions.UnionWith([FinancePermissions.CompensationCreate, FinancePermissions.CompensationValidate]);

        // O creanta si o datorie de 10,25 EUR la 4,90 (50,225 lei, jumatate de ban) ale aceluiasi partener, compensate intre ele.
        async Task<IReadOnlyList<(decimal Amount, decimal AmountRon)>> Compensated(decimal ron)
        {
            var partner = await NewPartner();
            var sequence = Interlocked.Increment(ref invoiceSequence);
            var sale = await InTransaction(sp => sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync(new FacturaEmisa(sequence, partner, $"FV-{sequence}", Day, Day,
                "EUR", 4.90m, 10.25m, ron, 0, 0, false, false, null, false, [new InvoiceDueDate(Day.AddDays(30), 10.25m)], null, null, EInvoiceStatus.Accepted, null), Ct));
            sequence = Interlocked.Increment(ref invoiceSequence);
            var purchase = await InTransaction(sp => sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync(new FacturaFurnizorValidata(sequence, partner,
                $"FF-{sequence}", Day, Day, "EUR", 4.90m, 10.25m, ron, 0, 0, false, false, null, false, [new InvoiceDueDate(Day.AddDays(30), 10.25m)], null, null,
                EInvoiceStatus.ReceivedFromSpv, null), Ct));
            var draft = await Send(new SaveCompensation(null, Day.AddDays(5), CompensationKind.SamePartner, null, "EUR", null,
                [new CompensationLineInput(sale, "10.25"), new CompensationLineInput(purchase, "-10.25")], null));
            await Send(new ValidateCompensation(draft.Id, draft.RowVersion));
            return await QueryList<(decimal, decimal)>("""
                SELECT Amount, AmountRon FROM fin.OpenItem WHERE SourceDocumentType = 'Finance.Compensation' AND SourceDocumentId = @Id ORDER BY Amount
                """, new { draft.Id });
        }

        // Modul implicit (jumatatea departe de zero): -50,23 si 50,23.
        Assert.Equal([(-10.25m, -50.23m), (10.25m, 50.23m)], await Compensated(50.23m));

        await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.ToNegativeInfinity);
        try
        {
            // Modul 3 (in jos): marimea coboara la 50,22 si semnul se pune dupa; rotunjirea cu semn ar da -50,23 langa 50,22.
            Assert.Equal([(-10.25m, -50.22m), (10.25m, 50.22m)], await Compensated(50.22m));
        }
        finally
        {
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.AwayFromZero);
        }
    }
}
