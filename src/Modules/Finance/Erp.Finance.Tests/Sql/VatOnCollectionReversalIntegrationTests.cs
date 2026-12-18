using Dapper;
using Erp.Finance.Application;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Application.Periods;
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
/// TVA-ului devenit exigibil; nota de credit scade intai TVA-ul neexigibil, iar ce il depaseste devine exigibil negativ la data ei. Baza proprie.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class VatOnCollectionReversalIntegrationTests : FinanceTestBase, IClassFixture<FinanceDatabase>
{
    private static readonly DateOnly Day = new(2026, 10, 5);
    private static long sequence = 995_000;

    public VatOnCollectionReversalIntegrationTests(FinanceDatabase database) : base(database) =>
        Permissions.UnionWith([FinancePermissions.FiscalYearClose, FinancePermissions.AccountView, FinancePermissions.PeriodView]);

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

    [Fact]
    [Trait("Criteriu", "02.02-F3-3.7")]
    public async Task A_price_reduction_lowers_the_pending_vat_so_the_closing_collection_makes_due_only_what_is_left_as_in_the_norms_example()
    {
        // Normele Codului fiscal, pct. 32 alin. (5): factura 5.000 + 1.000 TVA, incasare 2.000, reducere de 10% (-500 - 100 TVA), apoi restul de 3.400.
        await CenterForIncomeAndExpense();
        var customer = await Partner("Client exemplul din norme");
        var sale = await Sale(customer, 6000m, 1000m, false, null);
        await Pay(customer, PartnerRole.Customer, 2000m, sale.Item);
        var credit = await Sale(customer, -600m, -100m, true, sale.Id, partial: true);
        await Pay(customer, PartnerRole.Customer, 3400m, sale.Item);
        await PostExigible(sale.Id, credit.Id);

        Assert.Equal([(sale.Item, 1666.67m, 333.33m), (sale.Item, 2833.33m, 566.67m)], await VatCash(sale.Item, credit.Item));
        Assert.Equal((0m, 900m), (await Balance("4428", customer), await DueVat(sale.Id, credit.Id)));
        Assert.DoesNotContain(await PendingVat(), r => r.KeyId == customer);
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-3.7")]
    public async Task The_full_reversal_of_a_partly_collected_invoice_makes_the_collected_vat_negative_at_the_reversal_date()
    {
        await CenterForIncomeAndExpense();
        var customer = await Partner("Client stornare încasată");
        var sale = await Sale(customer, 121m, 21m, false, null);
        await Pay(customer, PartnerRole.Customer, 60.5m, sale.Item);
        await PostExigible(sale.Id);
        var reversal = await Sale(customer, -121m, -21m, true, sale.Id);
        await PostExigible(reversal.Id);

        Assert.Equal([(sale.Item, 50m, 10.5m), (reversal.Item, -50m, -10.5m)], await VatCash(sale.Item, reversal.Item));
        Assert.Equal(Day.AddDays(2), await Query<DateOnly>("SELECT ExigibilityDate FROM fin.VatCashEntry WHERE OpenItemId = @Id", new { Id = reversal.Item }));
        Assert.Equal((0m, 0m), (await Balance("4428", customer), await DueVat(sale.Id, reversal.Id)));
        Assert.DoesNotContain(await PendingVat(), r => r.KeyId == customer);
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-3.7")]
    public async Task A_credit_note_on_a_fully_paid_supplier_invoice_reduces_the_deducted_vat_at_its_date()
    {
        await CenterForIncomeAndExpense();
        var supplier = await Partner("Furnizor plătit integral");
        var purchase = await Purchase(supplier, 242m, 42m, false, null);
        await Pay(supplier, PartnerRole.Supplier, 242m, purchase.Item);
        var credit = await Purchase(supplier, -121m, -21m, true, purchase.Id, partial: true);
        await PostExigible(purchase.Id, credit.Id);

        Assert.Equal([(purchase.Item, 200m, 42m), (credit.Item, -100m, -21m)], await VatCash(purchase.Item, credit.Item));
        Assert.Equal((0m, 21m), (await Balance("4428", supplier), await DueVat(purchase.Id, credit.Id)));
        Assert.DoesNotContain(await PendingVat(), r => r.KeyId == supplier);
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

    /// <summary>Factura de vanzare cu TVA la incasare, ca partida si nota; nota de credit partiala se conteaza din componentele ei, cea integrala storneaza nota facturii.</summary>
    private async Task<(long Id, long Item)> Sale(int customer, decimal total, decimal vat, bool credit, long? original, bool partial = false)
    {
        var id = Interlocked.Increment(ref sequence);
        var date = credit ? Day.AddDays(2) : Day;
        var invoice = new FacturaEmisa(id, customer, $"FV-{id}", date, date, "RON", 1m, total, total, vat, vat, true, credit, original, false,
            [new InvoiceDueDate(date.AddDays(30), total)], null, null, EInvoiceStatus.Accepted, null) { CompanyId = Database.CompanyId };
        var item = await Register(invoice);
        var posted = invoice with { IsReversal = credit && !partial, ReversedInvoiceId = credit && !partial ? original : null };
        Assert.True((await InTransaction(sp => sp.GetRequiredService<PostingService>().PostAsync(PostingAdapters.SalesInvoice(posted), Ct))).Posted);
        return (id, item);
    }

    private async Task<(long Id, long Item)> Purchase(int supplier, decimal total, decimal vat, bool credit, long? original, bool partial = false)
    {
        var id = Interlocked.Increment(ref sequence);
        var date = credit ? Day.AddDays(2) : Day;
        var invoice = new FacturaFurnizorValidata(id, supplier, $"FF-{id}", date, date, "RON", 1m, total, total, vat, vat, true, credit, original, false,
            [new InvoiceDueDate(date.AddDays(30), total)], null, null, EInvoiceStatus.ReceivedFromSpv, null) { CompanyId = Database.CompanyId };
        var item = await InTransaction(sp => sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync(invoice, Ct));
        var posted = invoice with { IsReversal = credit && !partial, ReversedInvoiceId = credit && !partial ? original : null };
        Assert.True((await InTransaction(sp => sp.GetRequiredService<PostingService>().PostAsync(PostingAdapters.SupplierInvoice(posted), Ct))).Posted);
        return (id, item);
    }

    private Task<IReadOnlyList<(long, decimal, decimal)>> VatCash(long item, long credit) => QueryList<(long, decimal, decimal)>(
        "SELECT OpenItemId, BaseAmountRon, VatAmountRon FROM fin.VatCashEntry WHERE OpenItemId IN (@item, @credit) ORDER BY Id", new { item, credit });

    /// <summary>TVA-ul devenit exigibil al documentelor, din registrul de TVA (randurile copil, cele care intra in D300).</summary>
    private Task<decimal> DueVat(long document, long credit) => Query<decimal>("""
        SELECT ISNULL(SUM(VatRon), 0) FROM fin.VatEntry
        WHERE CompanyId = @CompanyId AND SourceDocumentId IN (@document, @credit) AND ParentVatEntryId IS NOT NULL AND ExigibilityDate IS NOT NULL
        """, new { Database.CompanyId, document, credit });

    /// <summary>Soldul contului (debit minus credit) pe partener, din notele automate.</summary>
    private Task<decimal> Balance(string account, int partner) => Query<decimal>("""
        SELECT ISNULL(SUM(l.DebitRon - l.CreditRon), 0) FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId JOIN fin.GlAccount AS a ON a.Id = l.AccountId
        WHERE e.CompanyId = @CompanyId AND a.Code = @account AND e.SourceKind IN (1, 6) AND l.PartnerId = @partner
        """, new { Database.CompanyId, account, partner });

    private async Task<IReadOnlyList<(int KeyId, string Ledger, string Subledger)>> PendingVat() =>
        (await Send(new GetReconciliation(new DateOnly(2026, 10, 31)))).Where(r => r.Area == 8).Select(r => (r.KeyId, r.Ledger, r.Subledger)).ToList();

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
