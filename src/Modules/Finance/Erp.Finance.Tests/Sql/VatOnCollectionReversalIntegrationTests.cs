using Dapper;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Application.Settlement;
using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Domain.Settlement;
using Erp.Testing.Sql;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// Stornarea si ajustarea facturilor cu TVA la incasare (C2 4.2; Codul fiscal art. 282 alin. (10); R130): stornarea inverseaza nota facturii, nu pe a
/// TVA-ului devenit exigibil. Baza proprie: documentele lasa diferente pe 4428 pe care concordanta din alte clase nu le asteapta.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class VatOnCollectionReversalIntegrationTests(FinanceDatabase database) : FinanceTestBase(database), IClassFixture<FinanceDatabase>
{
    private static readonly DateOnly Day = new(2026, 10, 5);
    private static long sequence = 995_000;

    [Fact]
    [Trait("Criteriu", "02.02-C2-4.2")]
    public async Task The_full_reversal_of_a_partly_collected_invoice_reverses_the_invoice_entry_not_the_entry_of_the_vat_made_due()
    {
        await CenterForIncomeAndExpense();
        var customer = await Partner("Client stornare TVI");
        var sale = Interlocked.Increment(ref sequence);
        var invoice = new FacturaEmisa(sale, customer, $"FV-{sale}", Day, Day, "RON", 1m, 121m, 121m, 21m, 21m, true, false, null, false,
            [new InvoiceDueDate(Day.AddDays(30), 121m)], null, null, EInvoiceStatus.Accepted, null) { CompanyId = Database.CompanyId };
        var item = await Register(invoice);
        Assert.True((await InTransaction(sp => sp.GetRequiredService<PostingService>().PostAsync(PostingAdapters.SalesInvoice(invoice), Ct))).Posted);
        await Pay(customer, PartnerRole.Customer, 60.5m, item);
        Assert.Equal(1, await PostExigible(sale));

        // Nota TVA-ului devenit exigibil e ultima a facturii; stornarea integrala trebuie sa inverseze totusi nota facturii.
        var reversalId = Interlocked.Increment(ref sequence);
        var reversal = new FacturaEmisa(reversalId, customer, $"FV-{reversalId}", Day.AddDays(2), Day.AddDays(2), "RON", 1m, -121m, -121m, -21m, -21m, true, true,
            sale, false, [new InvoiceDueDate(Day.AddDays(2), -121m)], null, null, EInvoiceStatus.Accepted, null) { CompanyId = Database.CompanyId };
        Assert.True((await InTransaction(sp => sp.GetRequiredService<PostingService>().PostAsync(PostingAdapters.SalesInvoice(reversal), Ct))).Posted);

        Assert.Equal([("FacturaEmisa", (byte)3, true), ("TvaLaIncasareExigibil", (byte)2, false)], await QueryList<(string, byte, bool)>("""
            SELECT s.EventType, e.Status, CAST(CASE WHEN EXISTS (SELECT 1 FROM fin.JournalEntry AS r WHERE r.ReversalOfId = e.Id) THEN 1 ELSE 0 END AS bit)
            FROM fin.JournalEntry AS e JOIN fin.JournalEntrySource AS s ON s.EntryId = e.Id
            WHERE e.CompanyId = @CompanyId AND e.SourceDocumentType = @Type AND e.SourceDocumentId = @sale AND e.SourceKind = 1
            ORDER BY e.Id
            """, new { Database.CompanyId, Type = FacturaEmisa.DocumentType, sale }));
    }

    /// <summary>Evenimentele TvaLaIncasareExigibil scrise in outbox de decontare, contate cum le conteaza Worker-ul.</summary>
    private async Task<int> PostExigible(params long[] documents)
    {
        var events = (await QueryList<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE '%TvaLaIncasareExigibil' ORDER BY Id"))
            .Select(json => System.Text.Json.JsonSerializer.Deserialize<TvaLaIncasareExigibil>(json, System.Text.Json.JsonSerializerOptions.Web)!)
            .Where(e => documents.Contains(e.SourceDocumentId)).ToList();
        foreach (var evt in events)
        {
            var request = PostingAdapters.VatOnCollection(evt) with { CompanyId = Database.CompanyId };
            Assert.True((await InTransaction(sp => sp.GetRequiredService<PostingService>().PostAsync(request, Ct))).Posted);
        }

        return events.Count;
    }

    private Task<long> Register(FacturaEmisa invoice) => InTransaction(sp => sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync(invoice, Ct));

    private Task Pay(int partner, PartnerRole role, decimal amount, long item) => InTransaction(sp => sp.GetRequiredService<ISettlementService>().RegisterPaymentAsync(
        new PaymentSettlementRequest(Database.CompanyId, partner, role, "Finance.CashDocument", Interlocked.Increment(ref sequence), "", $"CH-{sequence}", Day.AddDays(1), "RON", 1m,
            amount, amount, false, [new SettlementTarget(item, null)], false), Ct));

    private async Task CenterForIncomeAndExpense()
    {
        var center = await Query<int>("""
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, IsActive, CreatedBy) VALUES (@CompanyId, 'COST_CENTER', @Code, N'General', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Database.CompanyId, Code = Unique("TV") });
        await using var connection = new SqlConnection(Database.ConnectionString);
        await connection.ExecuteAsync("""
            DELETE FROM fin.CompanySetting WHERE CompanyId = @CompanyId AND Code = @Code;
            INSERT INTO fin.CompanySetting (CompanyId, Code, Value, ModifiedBy) VALUES (@CompanyId, @Code, @Value, 1);
            """, new { Database.CompanyId, Code = PostingService.DefaultCostCenterSetting, Value = center.ToString(System.Globalization.CultureInfo.InvariantCulture) });
    }

    private Task<int> Partner(string name) => Query<int>("""
        INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
        VALUES (@Code, @name, 1, @Fiscal, 1, 1, 1, N'Str. Mare 1', N'Cluj-Napoca', N'CJ', 'RO', 1, 1);
        SELECT CAST(SCOPE_IDENTITY() AS int);
        """, new { Code = Unique("TS-"), name, Fiscal = Unique("RO8") });
}
