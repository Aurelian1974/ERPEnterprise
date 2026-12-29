using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Application.Periods;
using Erp.Finance.Application.Settlement;
using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Contracts.Treasury;
using Erp.Finance.Domain.Accounting;
using Erp.Finance.Domain.Settlement;
using Erp.Testing.Sql;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// Stornarea si ajustarea facturilor cu TVA la incasare (C2 4.2; Codul fiscal art. 282 alin. (10); R130): stornarea inverseaza nota facturii, nu pe a
/// TVA-ului devenit exigibil; nota de credit scade intai TVA-ul neexigibil, iar ce il depaseste devine exigibil negativ la data ei. Baza proprie.
/// </summary>
[Trait("Category", "Integration")]
public sealed class VatOnCollectionReversalIntegrationTests : FinanceTestBase, IClassFixture<FinanceDatabase>
{
    private static readonly DateOnly Day = new(2026, 10, 5);
    private static readonly DateOnly October = new(2026, 10, 31);
    private static readonly DateOnly November = new(2026, 11, 30);
    private static long sequence = 995_000;

    public VatOnCollectionReversalIntegrationTests(FinanceDatabase database) : base(database) =>
        Permissions.UnionWith([FinancePermissions.FiscalYearClose, FinancePermissions.AccountView, FinancePermissions.PeriodView,
            FinancePermissions.PartnerBalanceView]);

    [Fact]
    [Trait("Criteriu", "02.02-C2-4.2")]
    public async Task The_full_reversal_of_a_partly_collected_invoice_reverses_the_invoice_entry_not_the_entry_of_the_vat_made_due()
    {
        await CenterForIncomeAndExpense();
        var customer = await NewPartner(name: "Client stornare TVI");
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

    /// <summary>La client, ca la furnizor (R209): încasarea contată înaintea facturii ei așteaptă, altfel partea exigibilă nu mai ajunge niciodată în registru.</summary>
    [Fact]
    [Trait("Criteriu", "02.02-C4-A3")]
    public async Task The_vat_made_due_by_a_collection_waits_for_the_sales_invoice_still_in_the_queue()
    {
        await CenterForIncomeAndExpense();
        var customer = await NewPartner(name: "Client cu factura în coadă");
        var sale = Interlocked.Increment(ref sequence);
        var invoice = new FacturaEmisa(sale, customer, $"FV-{sale}", Day, Day, "RON", 1m, 121m, 121m, 21m, 21m, true, false, null, false,
            [new InvoiceDueDate(Day.AddDays(30), 121m)], null, null, EInvoiceStatus.Accepted, null) { CompanyId = Database.CompanyId };
        var item = await Register(invoice);
        await PendingVatAccount(active: false);
        try
        {
            Assert.False((await InTransaction(sp => sp.GetRequiredService<PostingService>().PostAsync(PostingAdapters.SalesInvoice(invoice), Ct))).Posted);
        }
        finally
        {
            await PendingVatAccount(active: true);
        }

        await Pay(customer, PartnerRole.Customer, 60.5m, item);

        var evt = Assert.Single((await QueryList<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE '%TvaLaIncasareExigibil' ORDER BY Id"))
            .Select(json => System.Text.Json.JsonSerializer.Deserialize<TvaLaIncasareExigibil>(json, System.Text.Json.JsonSerializerOptions.Web)!), e => e.SourceDocumentId == sale);
        var exigible = PostingAdapters.VatOnCollection(evt) with { CompanyId = Database.CompanyId };
        var waiting = await InTransaction(sp => sp.GetRequiredService<PostingService>().PostAsync(exigible, Ct));
        Assert.False(waiting.Posted);
        Assert.StartsWith($"Documentul FV-{sale} (factura sau nota ei de credit) nu este contat încă", waiting.Details, StringComparison.Ordinal);

        Assert.True((await InTransaction(sp => sp.GetRequiredService<PostingService>().PostAsync(PostingAdapters.SalesInvoice(invoice), Ct))).Posted);
        Assert.True((await InTransaction(sp => sp.GetRequiredService<PostingService>().PostAsync(exigible, Ct))).Posted);
        Assert.Equal((50m, 10.5m), await Query<(decimal, decimal)>(
            "SELECT SUM(BaseRon), SUM(VatRon) FROM fin.VatEntry WHERE SourceDocumentType = @type AND SourceDocumentId = @sale AND ParentVatEntryId IS NOT NULL",
            new { type = FacturaEmisa.DocumentType, sale }));
    }

    /// <summary>
    /// Stornarea integrală care așteaptă în coadă (lună închisă) nu oprește TVA-ul exigibil al facturii ei, altfel s-ar aștepta una pe alta; îl oprește numai pe al ei, cu
    /// „eroare neașteptată”, ca reîncercarea automată să nu sară peste el, cum face la luna închisă.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.02-C4-A3")]
    public async Task A_reversal_waiting_in_the_queue_holds_back_only_its_own_vat_made_due()
    {
        await CenterForIncomeAndExpense();
        var customer = await NewPartner(name: "Client cu stornarea în coadă");
        var sale = await Sale(customer, 121m, 21m, false, null);
        await Pay(customer, PartnerRole.Customer, 60.5m, sale.Item);
        var id = Interlocked.Increment(ref sequence);
        var reversal = new FacturaEmisa(id, customer, $"FV-{id}", Day.AddDays(2), Day.AddDays(2), "RON", 1m, -121m, -121m, -21m, -21m, true, true, sale.Id, false,
            [new InvoiceDueDate(Day.AddDays(2), -121m)], null, null, EInvoiceStatus.Accepted, null) { CompanyId = Database.CompanyId };
        await Register(reversal);
        Assert.True(await InTransaction(sp => sp.GetRequiredService<IPostingStore>().QueueAsync(PostingAdapters.SalesInvoice(reversal), PostingFailureReason.ClosedPeriod,
            "Data stornării e într-o lună închisă.", null, Ct)));

        Assert.Equal(1, await PostExigible(sale.Id));
        var evt = Assert.Single((await QueryList<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE '%TvaLaIncasareExigibil' ORDER BY Id"))
            .Select(json => System.Text.Json.JsonSerializer.Deserialize<TvaLaIncasareExigibil>(json, System.Text.Json.JsonSerializerOptions.Web)!), e => e.SourceDocumentId == id);
        var outcome = await InTransaction(sp => sp.GetRequiredService<PostingService>().PostAsync(PostingAdapters.VatOnCollection(evt) with { CompanyId = Database.CompanyId }, Ct));
        Assert.Equal((false, PostingFailureReason.Unexpected), (outcome.Posted, outcome.Reason!.Value));
        Assert.StartsWith($"Documentul FV-{id} ", outcome.Details, StringComparison.Ordinal);
    }

    /// <summary>
    /// Soldul inițial al unui partener are ca document partenerul, deci numărul lui poate fi egal cu al unei facturi necontate a altcuiva: TVA-ul lui exigibil nu
    /// așteaptă după ea.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.02-C4-A3")]
    public async Task An_opening_balance_does_not_wait_for_an_unposted_invoice_with_the_same_number_as_its_partner()
    {
        var supplier = await NewPartner(name: "Furnizor cu sold inițial");
        var other = await NewPartner(name: "Furnizor cu factura necontată");
        FacturaFurnizorValidata Unposted(long id) => new(id, other, $"FF-{id}", Day, Day, "RON", 1m, 121m, 121m, 21m, 21m, true, false, null, false,
            [new InvoiceDueDate(Day.AddDays(30), 121m)], null, null, EInvoiceStatus.Accepted, null) { CompanyId = Database.CompanyId };
        await InTransaction(async sp =>
        {
            await sp.GetRequiredService<ISettlementStore>().CreateItemAsync(new OpenItemRecord(Database.CompanyId, supplier, PartnerRole.Supplier, OpenItemKind.OpeningBalance,
                "Finance", "Finance.OpeningBalance", supplier, "1", "SI-1", Day, Day, Day, "RON", 1m, -121m, -121m, -21m, -21m, true, null, EInvoiceStatus.NotApplicable, null,
                null, null, null, []), 1, Ct);
            await sp.GetRequiredService<IOutbox>().EnqueueAsync(Unposted(supplier), Ct);
            return 0;
        });
        Task<PendingInvoice?> Pending(string type) =>
            InTransaction(sp => sp.GetRequiredService<IPostingStore>().PendingInvoiceAsync(Database.CompanyId, type, supplier, Ct));
        try
        {
            Assert.Null(await Pending("Finance.OpeningBalance"));

            // Aceeași factură, cu partida ei, se așteaptă: evenimentul e chiar în tranzit.
            await InTransaction(sp => sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync(Unposted(supplier), Ct));
            Assert.Equal(new PendingInvoice($"FF-{supplier}", PostingFailureReason.Unexpected), await Pending(FacturaFurnizorValidata.DocumentType));
        }
        finally
        {
            // Altfel ar opri închiderea lunii în celelalte teste ale clasei.
            await Query<int>("UPDATE core.Outbox SET ProcessedAt = SYSUTCDATETIME() WHERE EventType LIKE '%.FacturaFurnizorValidata' AND JSON_VALUE(Payload, '$.number') = @number; SELECT 0;",
                new { number = $"FF-{supplier}" });
        }
    }

    /// <summary>
    /// La client, încasarea care nu mai face exigibil TVA (nota de credit l-a epuizat) aduce totuși în registru baza ei și nu rămâne în coadă. Opreliștile notei
    /// rămân: în luna închisă așteaptă redeschiderea, iar două reîncercări ale aceluiași rând aduc baza o singură dată.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.02-C4-A3")]
    public async Task A_collection_that_makes_no_vat_due_still_brings_its_base_to_the_register_and_leaves_the_queue()
    {
        await CenterForIncomeAndExpense();
        var customer = await NewPartner(name: "Client cu TVA-ul epuizat de notă");
        // 200 + 32, încasat 79,75 (68,75 + 11), nota 100 + 21, apoi restul de 31,25, fără TVA.
        var sale = await Sale(customer, 232m, 32m, false, null);
        await Pay(customer, PartnerRole.Customer, 79.75m, sale.Item);
        Assert.Equal(1, await PostExigible(sale.Id));
        await Sale(customer, -121m, -21m, true, sale.Id, partial: true);
        await Pay(customer, PartnerRole.Customer, 31.25m, sale.Item);

        var evt = (await QueryList<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE '%TvaLaIncasareExigibil' ORDER BY Id"))
            .Select(json => System.Text.Json.JsonSerializer.Deserialize<TvaLaIncasareExigibil>(json, System.Text.Json.JsonSerializerOptions.Web)!).Last(e => e.SourceDocumentId == sale.Id);
        Assert.Equal((31.25m, 0m), (evt.BaseAmountRon, evt.VatAmountRon));
        Task<(decimal, decimal)> Exigible() => Query<(decimal, decimal)>(
            "SELECT SUM(BaseRon), SUM(VatRon) FROM fin.VatEntry WHERE SourceDocumentType = @type AND SourceDocumentId = @Id AND ParentVatEntryId IS NOT NULL",
            new { type = FacturaEmisa.DocumentType, sale.Id });
        await Months(closed: true);
        try
        {
            var late = await InTransaction(sp => sp.GetRequiredService<PostingService>().PostAsync(PostingAdapters.VatOnCollection(evt) with { CompanyId = Database.CompanyId }, Ct));
            Assert.Equal((null, PostingFailureReason.ClosedPeriod), (late.EntryId, late.Reason));
        }
        finally
        {
            await Months(closed: false);
        }

        Assert.Equal((68.75m, 11m), await Exigible());

        var waiting = Assert.Single(await InTransaction(sp => sp.GetRequiredService<IPostingStore>().DueAsync(new QueueFilter(Database.CompanyId), Ct)), q => q.EventId == evt.EventId);
        var retried = await InTransaction(sp => sp.GetRequiredService<PostingService>().RetryAsync(waiting, Ct));
        Assert.Equal((null, null, "Niciun TVA devenit exigibil, deci nu are notă contabilă."), (retried.EntryId, retried.Reason, retried.Details));
        Assert.Equal((100m, 11m), await Exigible());
        var again = await InTransaction(sp => sp.GetRequiredService<PostingService>().RetryAsync(waiting, Ct));
        Assert.Equal((null, null), (again.EntryId, again.Reason));
        Assert.Equal((100m, 11m), await Exigible());
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fin.PostingQueue WHERE Status = 1 AND SourceDocumentId = @Id", new { sale.Id }));
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-3.7")]
    public async Task A_price_reduction_lowers_the_pending_vat_so_the_closing_collection_makes_due_only_what_is_left_as_in_the_norms_example()
    {
        // Normele Codului fiscal, pct. 32 alin. (5): factura 5.000 + 1.000 TVA, incasare 2.000, reducere de 10% (-500 - 100 TVA), apoi restul de 3.400.
        await CenterForIncomeAndExpense();
        var customer = await NewPartner(name: "Client exemplul din norme");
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
        var customer = await NewPartner(name: "Client stornare încasată");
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
        var supplier = await NewPartner(name: "Furnizor plătit integral");
        var purchase = await Purchase(supplier, 242m, 42m, false, null);
        await Pay(supplier, PartnerRole.Supplier, 242m, purchase.Item);
        var credit = await Purchase(supplier, -121m, -21m, true, purchase.Id, partial: true);
        await PostExigible(purchase.Id, credit.Id);

        Assert.Equal([(purchase.Item, 200m, 42m), (credit.Item, -100m, -21m)], await VatCash(purchase.Item, credit.Item));
        Assert.Equal((0m, 21m), (await Balance("4428", supplier), await DueVat(purchase.Id, credit.Id)));
        Assert.DoesNotContain(await PendingVat(), r => r.KeyId == supplier);
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-3.7")]
    public async Task A_supplier_invoice_with_half_deductible_vat_makes_due_only_the_deductible_vat_over_the_payments()
    {
        await CenterForIncomeAndExpense();
        var supplier = await NewPartner(name: "Furnizor cu TVA nedeductibil");
        var before = await PendingDeductible();
        var purchase = await Purchase(supplier, 242m, 42m, false, null, deductible: 21m);
        await Pay(supplier, PartnerRole.Supplier, 121m, purchase.Item);
        Assert.Equal((10.5m, 10.5m), (await PendingOnItem(supplier, purchase.Item), await PendingDeductible() - before));
        await Pay(supplier, PartnerRole.Supplier, 121m, purchase.Item);
        await PostExigible(purchase.Id);

        Assert.Equal([(purchase.Item, 100m, 10.5m), (purchase.Item, 100m, 10.5m)], await VatCash(purchase.Item, 0));
        Assert.Equal((0m, 21m), (await Balance("4428", supplier), await DueVat(purchase.Id, 0)));
        Assert.DoesNotContain(await PendingVat(), r => r.KeyId == supplier);
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-3.7")]
    public async Task A_credit_note_on_a_half_paid_invoice_with_half_deductible_vat_reverses_only_the_deductible_vat_made_due()
    {
        await CenterForIncomeAndExpense();
        var supplier = await NewPartner(name: "Furnizor nedeductibil creditat");
        var purchase = await Purchase(supplier, 242m, 42m, false, null, deductible: 21m);
        await Pay(supplier, PartnerRole.Supplier, 121m, purchase.Item);
        var credit = await Purchase(supplier, -242m, -42m, true, purchase.Id, partial: true, deductible: -21m);
        await PostExigible(purchase.Id, credit.Id);

        Assert.Equal([(purchase.Item, 100m, 10.5m), (credit.Item, -100m, -10.5m)], await VatCash(purchase.Item, credit.Item));
        Assert.Equal((0m, 0m), (await Balance("4428", supplier), await DueVat(purchase.Id, credit.Id)));
        Assert.DoesNotContain(await PendingVat(), r => r.KeyId == supplier);
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-3.7")]
    public async Task A_full_credit_note_on_an_unpaid_invoice_with_half_deductible_vat_takes_only_the_deductible_vat_off_the_pending_vat()
    {
        await CenterForIncomeAndExpense();
        var supplier = await NewPartner(name: "Furnizor nedeductibil neplătit");
        var purchase = await Purchase(supplier, 242m, 42m, false, null, deductible: 21m);
        var credit = await Purchase(supplier, -242m, -42m, true, purchase.Id, partial: true, deductible: -21m);
        await PostExigible(purchase.Id, credit.Id);

        Assert.Empty(await VatCash(purchase.Item, credit.Item));
        Assert.Equal((0m, 0m), (await Balance("4428", supplier), await DueVat(purchase.Id, credit.Id)));
        Assert.DoesNotContain(await PendingVat(), r => r.KeyId == supplier);
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-3.7")]
    public async Task A_final_invoice_whose_settled_advance_exceeds_the_deductible_vat_of_its_lines_makes_negative_vat_due()
    {
        // Serviciu 100 + 21 TVA, deductibil 50% (10,50 pe 4428), si regularizarea unui avans de -80 - 16,80 TVA: factura de 24,20 lei, cu TVA 4,20 lei,
        // pune pe 4428 suma de -6,30 lei, care devine exigibila (negativ) la plata.
        await CenterForIncomeAndExpense();
        var supplier = await NewPartner(name: "Furnizor cu avans regularizat");
        var purchase = await Purchase(supplier, 24.2m, 4.2m, false, null, deductible: -6.3m,
            components: [new("Total", 24.2m, 24.2m), new("Net", 110.5m, 110.5m), new("Advance", -80m, -80m), new("Vat", -6.3m, -6.3m)]);
        await Pay(supplier, PartnerRole.Supplier, 24.2m, purchase.Item);
        await PostExigible(purchase.Id);

        Assert.Equal([(purchase.Item, 20m, -6.3m)], await VatCash(purchase.Item, 0));
        Assert.Equal((0m, -6.3m), (await Balance("4428", supplier), await DueVat(purchase.Id, 0)));
        Assert.DoesNotContain(await PendingVat(), r => r.KeyId == supplier);
    }

    [Theory]
    [Trait("Criteriu", "02.02-F3-3.7")]
    [InlineData(24.2, 20, 6.3)]
    [InlineData(12.1, 10, 3.15)]
    public async Task The_reversal_of_a_final_invoice_with_negative_vat_on_collection_cancels_the_negative_vat_made_due(decimal paid, decimal dueBase,
        decimal dueVat)
    {
        // Factura finala de 24,20 lei, cu -6,30 lei pe 4428 (ca mai sus), platita integral sau pe jumatate, apoi stornata integral: nota anuleaza
        // si TVA-ul devenit exigibil negativ, deci exigibilul net e 0.
        await CenterForIncomeAndExpense();
        var supplier = await NewPartner(name: $"Furnizor stornat {paid}");
        var purchase = await Purchase(supplier, 24.2m, 4.2m, false, null, deductible: -6.3m,
            components: [new("Total", 24.2m, 24.2m), new("Net", 110.5m, 110.5m), new("Advance", -80m, -80m), new("Vat", -6.3m, -6.3m)]);
        await Pay(supplier, PartnerRole.Supplier, paid, purchase.Item);
        var credit = await Purchase(supplier, -24.2m, -4.2m, true, purchase.Id, deductible: 6.3m);
        await PostExigible(purchase.Id, credit.Id);

        Assert.Equal([(purchase.Item, dueBase, -dueVat), (credit.Item, -dueBase, dueVat)], await VatCash(purchase.Item, credit.Item));
        Assert.Equal((0m, 0m), (await Balance("4428", supplier), await DueVat(purchase.Id, credit.Id)));
        Assert.DoesNotContain(await PendingVat(), r => r.KeyId == supplier);
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-3.7")]
    public async Task The_base_of_an_invoice_whose_vat_has_the_opposite_sign_of_its_total_is_the_total_less_the_vat()
    {
        // R165. Linii 200 + 18 TVA si avans regularizat -100 - 21 TVA: total 97, TVA -3, baza 100 (nu 94 = |97| - |-3|), la client si la furnizor.
        await CenterForIncomeAndExpense();
        var partner = await NewPartner(name: "Partener cu TVA de semn opus");
        var sale = await Sale(partner, 97m, -3m, false, null);
        await Pay(partner, PartnerRole.Customer, 97m, sale.Item);
        var purchase = await Purchase(partner, 97m, -3m, false, null);
        await Pay(partner, PartnerRole.Supplier, 97m, purchase.Item);

        Assert.Equal([(sale.Item, 100m, -3m), (purchase.Item, 100m, -3m)], await VatCash(sale.Item, purchase.Item));
        // Baza ajunge cu acelasi semn si in registrul de TVA (randurile exigibile, cele din D300).
        await PostExigible(sale.Id, purchase.Id);
        Assert.Equal([(100m, -3m), (100m, -3m)], await DueRows(sale.Id, purchase.Id));
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-3.7")]
    public async Task A_partial_collection_takes_the_share_of_the_base_of_an_invoice_whose_vat_has_the_opposite_sign()
    {
        // R165. Factura de 97 lei cu TVA -3 (baza 100), incasata in doua transe de 48,50: prima ia proportia (48,50 × 100 / 97 = 50 si
        // 48,50 × -3 / 97 = -1,50; pe |97| - |-3| baza iesea 47), a doua restul. La client si la furnizor.
        await CenterForIncomeAndExpense();
        var partner = await NewPartner(name: "Partener cu încasări parțiale");
        var sale = await Sale(partner, 97m, -3m, false, null);
        await Pay(partner, PartnerRole.Customer, 48.5m, sale.Item);
        await Pay(partner, PartnerRole.Customer, 48.5m, sale.Item);
        var purchase = await Purchase(partner, 97m, -3m, false, null);
        await Pay(partner, PartnerRole.Supplier, 48.5m, purchase.Item);
        await Pay(partner, PartnerRole.Supplier, 48.5m, purchase.Item);

        Assert.Equal([(sale.Item, 50m, -1.5m), (sale.Item, 50m, -1.5m), (purchase.Item, 50m, -1.5m), (purchase.Item, 50m, -1.5m)],
            await VatCash(sale.Item, purchase.Item));
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-3.7")]
    public async Task A_negative_base_keeps_its_sign_over_the_partial_collections()
    {
        // R165. Linii 100 + 21 TVA si avans -105 - 11,55 TVA: total 4,45, TVA 9,45, baza -5, cu semnul ei (asa iesea si pe |4,45| - |9,45|;
        // testul apara semnul de o formula care l-ar pierde). Incasarea de 2 lei ia proportia (2 × -5 / 4,45 = -2,25 si
        // 2 × 9,45 / 4,45 = 4,25), iar cea care inchide factura, restul.
        await CenterForIncomeAndExpense();
        var customer = await NewPartner(name: "Client cu baza negativă");
        var sale = await Sale(customer, 4.45m, 9.45m, false, null);
        await Pay(customer, PartnerRole.Customer, 2m, sale.Item);
        await Pay(customer, PartnerRole.Customer, 2.45m, sale.Item);

        Assert.Equal([(sale.Item, -2.25m, 4.25m), (sale.Item, -2.75m, 5.2m)], await VatCash(sale.Item, 0));
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-3.7")]
    public async Task The_credit_notes_of_an_invoice_whose_vat_has_the_opposite_sign_take_their_base_with_its_sign()
    {
        // R165. Factura de 97 lei cu TVA -3 (baza 100). Neincasata, o nota partiala de -48,50 cu TVA +1,50 scade baza cu 50: incasarea care o inchide
        // face exigibil restul (50 si -1,50; inainte baza iesea 47). Incasata integral si apoi stornata, nota anuleaza baza de 100 (inainte 94).
        await CenterForIncomeAndExpense();
        var customer = await NewPartner(name: "Client cu note pe TVA de semn opus");
        var unpaid = await Sale(customer, 97m, -3m, false, null);
        var partial = await Sale(customer, -48.5m, 1.5m, true, unpaid.Id, partial: true);
        await Pay(customer, PartnerRole.Customer, 48.5m, unpaid.Item);
        Assert.Equal([(unpaid.Item, 50m, -1.5m)], await VatCash(unpaid.Item, partial.Item));

        var paid = await Sale(customer, 97m, -3m, false, null);
        await Pay(customer, PartnerRole.Customer, 97m, paid.Item);
        var reversal = await Sale(customer, -97m, 3m, true, paid.Id);
        Assert.Equal([(paid.Item, 100m, -3m), (reversal.Item, -100m, 3m)], await VatCash(paid.Item, reversal.Item));

        // La furnizor, aceeasi nota partiala: partida are sumele cu semn schimbat, baza scazuta ramane 50.
        var supplier = await NewPartner(name: "Furnizor cu notă pe TVA de semn opus");
        var purchase = await Purchase(supplier, 97m, -3m, false, null);
        var credit = await Purchase(supplier, -48.5m, 1.5m, true, purchase.Id, partial: true);
        await Pay(supplier, PartnerRole.Supplier, 48.5m, purchase.Item);
        Assert.Equal([(purchase.Item, 50m, -1.5m)], await VatCash(purchase.Item, credit.Item));
    }

    [Fact]
    [Trait("Criteriu", "02.02-C3-3.4")]
    public async Task A_credit_note_booked_in_the_next_month_lowers_the_pending_vat_only_from_its_accounting_date()
    {
        // R162. Factura din octombrie, neplatita (TVA 42 pe 4428), si nota ei de credit cu data documentului tot in octombrie, dar inregistrata in noiembrie.
        await CenterForIncomeAndExpense();
        var supplier = await NewPartner(name: "Furnizor cu notă înregistrată mai târziu");
        var october = await PendingDeductible(October);
        var november = await PendingDeductible(November);
        var purchase = await Purchase(supplier, 242m, 42m, false, null);
        await Purchase(supplier, -121m, -21m, true, purchase.Id, partial: true, booked: new DateOnly(2026, 11, 3));

        Assert.Equal((42m, 21m), (await PendingDeductible(October) - october, await PendingDeductible(November) - november));
        Assert.Empty(await Differences(supplier, October));
        Assert.Empty(await Differences(supplier, November));
    }

    [Fact]
    [Trait("Criteriu", "02.02-C3-3.4")]
    public async Task Invoices_booked_in_the_next_month_are_no_difference_of_the_month_of_their_documents()
    {
        // R162. Doua facturi din octombrie, inregistrate in noiembrie, prima platita in octombrie: la 31.10 in contabilitate sunt numai plata si TVA-ul ei exigibil.
        await CenterForIncomeAndExpense();
        var supplier = await NewPartner(name: "Furnizor cu factură înregistrată mai târziu");
        var purchase = await Purchase(supplier, 242m, 42m, false, null, booked: new DateOnly(2026, 11, 3));
        await Pay(supplier, PartnerRole.Supplier, 242m, purchase.Item);
        await PostPayment(supplier, 242m);
        await PostExigible(purchase.Id);
        await Purchase(supplier, 121m, 21m, false, null, booked: new DateOnly(2026, 11, 4));

        Assert.Empty(await Differences(supplier, October));
        Assert.Empty(await Differences(supplier, November));
    }

    /// <summary>
    /// R162, in valuta: diferenta de curs a alocarii se conteaza la data platii, inaintea datei contabile a facturii; evidenta operativa o ia si ea, cat timp
    /// alocarea nu se numara. Castig si pierdere, la client si la furnizor.
    /// </summary>
    [Theory]
    [InlineData(PartnerRole.Supplier, "4.9")]
    [InlineData(PartnerRole.Supplier, "5.1")]
    [InlineData(PartnerRole.Customer, "4.9")]
    [InlineData(PartnerRole.Customer, "5.1")]
    [Trait("Criteriu", "02.02-C3-3.4")]
    public async Task A_currency_invoice_booked_in_the_month_after_its_payment_is_no_difference_although_the_exchange_difference_is_posted(PartnerRole role, string paidAt)
    {
        await CenterForIncomeAndExpense();
        var rate = decimal.Parse(paidAt, System.Globalization.CultureInfo.InvariantCulture);
        var partner = await NewPartner(name: "Partener în valută");
        var id = Interlocked.Increment(ref sequence);
        var booked = new DateOnly(2026, 11, 3);
        long item;
        PostingRequest entry;
        if (role == PartnerRole.Customer)
        {
            var invoice = new FacturaEmisa(id, partner, $"FV-{id}", Day, booked, "EUR", 5m, 100m, 500m, 0m, 0m, false, false, null, false, [new InvoiceDueDate(Day.AddDays(30), 100m)], null, null,
                EInvoiceStatus.Accepted, null) { CompanyId = Database.CompanyId };
            (item, entry) = (await Register(invoice), PostingAdapters.SalesInvoice(invoice));
        }
        else
        {
            var invoice = new FacturaFurnizorValidata(id, partner, $"FF-{id}", Day, booked, "EUR", 5m, 100m, 500m, 0m, 0m, false, false, null, false, [new InvoiceDueDate(Day.AddDays(30), 100m)], null,
                null, EInvoiceStatus.ReceivedFromSpv, null) { CompanyId = Database.CompanyId }.WithVat();
            (item, entry) = (await InTransaction(sp => sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync(invoice, Ct)), PostingAdapters.SupplierInvoice(invoice));
        }

        Assert.True((await InTransaction(sp => sp.GetRequiredService<PostingService>().PostAsync(entry, Ct))).Posted);
        await Pay(partner, role, 100m, item, "EUR", rate);
        await PostPayment(partner, 100m, role, "EUR", rate);
        Assert.Equal(role == PartnerRole.Customer ? 100m * (rate - 5m) : 100m * (5m - rate), await PostExchangeDifference(partner, false));
        Assert.Empty(await Differences(partner, October, (byte)role));
        Assert.Empty(await Differences(partner, November, (byte)role));

        // Alocarea desfacuta tot in octombrie: diferenta si stornarea ei se anuleaza, in cont si in evidenta operativa.
        Permissions.UnionWith([FinancePermissions.AllocationUndo, FinancePermissions.AllocationManage]);
        await Send(new UndoAllocation(await Query<long>("SELECT Id FROM fin.Allocation WHERE @item IN (DebitOpenItemId, CreditOpenItemId)", new { item }), "Test"));
        await Query<int>("""
            UPDATE x SET DifferenceDate = '2026-10-20' FROM fin.FxDifference AS x WHERE x.IsReversal = 1 AND x.PartnerId = @partner;
            UPDATE fin.Allocation SET UndoneAt = '2026-10-20T09:00:00' WHERE @item IN (DebitOpenItemId, CreditOpenItemId); SELECT 0;
            """, new { partner, item });
        await PostExchangeDifference(partner, true, new DateOnly(2026, 10, 20));
        Assert.Empty(await Differences(partner, October, (byte)role));
        Assert.Empty(await Differences(partner, November, (byte)role));
    }

    /// <summary>Diferenta de curs a partenerului (sau stornarea ei), din outbox, contata cum o conteaza Worker-ul; intoarce diferenta.</summary>
    private async Task<decimal> PostExchangeDifference(int partner, bool reversal, DateOnly? date = null)
    {
        var evt = Assert.Single((await QueryList<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE '%DiferentaCursInregistrata' ORDER BY Id"))
            .Select(json => System.Text.Json.JsonSerializer.Deserialize<DiferentaCursInregistrata>(json, System.Text.Json.JsonSerializerOptions.Web)!),
            e => e.PartnerId == partner && e.IsReversal == reversal);
        var request = PostingAdapters.FxDifference(evt with { DifferenceDate = date ?? evt.DifferenceDate })! with { CompanyId = Database.CompanyId };
        Assert.True((await InTransaction(sp => sp.GetRequiredService<PostingService>().PostAsync(request, Ct))).Posted);
        return evt.DifferenceRon;
    }

    /// <summary>Lunile anului lui <c>Day</c>, toate închise sau toate deschise.</summary>
    private async Task Months(bool closed)
    {
        if (await Query<int>("SELECT COUNT(*) FROM fin.FiscalYear WHERE CompanyId = @CompanyId AND [Year] = @Year", new { Database.CompanyId, Day.Year }) == 0)
        {
            await Send(new CreateFiscalYear(Day.Year));
        }

        await Query<int>("UPDATE fin.AccountingPeriod SET Status = @status WHERE CompanyId = @CompanyId AND YEAR(StartDate) = @Year; SELECT 0;",
            new { status = closed ? 3 : 1, Database.CompanyId, Day.Year });
    }

    /// <summary>Contul 4428: dezactivat, contarea facturii cu TVA la încasare rămâne în coadă.</summary>
    private Task<int> PendingVatAccount(bool active) => Query<int>(
        "UPDATE a SET IsActive = @active FROM fin.GlAccount AS a JOIN fin.ChartOfAccounts AS c ON c.Id = a.ChartId WHERE c.Kind = 1 AND a.Code = '4428'; SELECT 0;", new { active });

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

    /// <summary>TVA-ul deductibil neexigibil al firmei, din soldurile partenerilor.</summary>
    private async Task<decimal> PendingDeductible(DateOnly? asOf = null) => decimal.Parse((await Send(new GetPartnerBalances(asOf))).Totals.VatNonExigibleDeductibleRon,
        System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>TVA-ul neexigibil al partidei din lista partidelor deschise ale furnizorului.</summary>
    private async Task<decimal> PendingOnItem(int supplier, long item) => decimal.Parse(
        (await Send(new GetOpenItems(supplier, PartnerRole.Supplier))).Single(o => o.OpenItemId == item).VatNonExigibleRon, System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// Factura de furnizor cu TVA la incasare; cu deductible, numai acel TVA trece pe 4428, iar restul pe cheltuiala, ca la Achizitii (A5 4.7), iar
    /// evenimentul il trimite in VatOnCollectionAmountRon.
    /// </summary>
    private async Task<(long Id, long Item)> Purchase(int supplier, decimal total, decimal vat, bool credit, long? original, bool partial = false,
        decimal? deductible = null, IReadOnlyList<AccountingComponent>? components = null, DateOnly? booked = null)
    {
        var id = Interlocked.Increment(ref sequence);
        var date = credit ? Day.AddDays(2) : Day;
        var invoice = new FacturaFurnizorValidata(id, supplier, $"FF-{id}", date, booked ?? date, "RON", 1m, total, total, vat, vat, true, credit, original, false,
            [new InvoiceDueDate(date.AddDays(30), total)], null, null, EInvoiceStatus.ReceivedFromSpv, null)
        {
            CompanyId = Database.CompanyId, VatOnCollectionAmountRon = deductible,
        };
        var item = await InTransaction(sp => sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync(invoice, Ct));
        var posted = invoice with { IsReversal = credit && !partial, ReversedInvoiceId = credit && !partial ? original : null };
        var request = PostingAdapters.SupplierInvoice(posted);
        if (components is not null)
        {
            request = request with { Payload = request.Payload with { Components = [.. components.Select(c => c with { PartnerId = supplier })] } };
        }
        else if (deductible is { } part)
        {
            request = request with
            {
                Payload = request.Payload with
                {
                    Components = [.. request.Payload.Components.Select(c => c.Component switch
                    {
                        "Net" => c with { Amount = c.Amount + vat - part, AmountRon = c.AmountRon + vat - part },
                        "Vat" => c with { Amount = part, AmountRon = part },
                        _ => c,
                    })],
                },
            };
        }

        Assert.True((await InTransaction(sp => sp.GetRequiredService<PostingService>().PostAsync(request.WithVat(vat), Ct))).Posted);
        return (id, item);
    }

    private Task<IReadOnlyList<(long, decimal, decimal)>> VatCash(long item, long credit) => QueryList<(long, decimal, decimal)>(
        "SELECT OpenItemId, BaseAmountRon, VatAmountRon FROM fin.VatCashEntry WHERE OpenItemId IN (@item, @credit) ORDER BY Id", new { item, credit });

    /// <summary>TVA-ul devenit exigibil al documentelor, din registrul de TVA (randurile copil, cele care intra in D300); la furnizor, TVA-ul dedus (R209).</summary>
    private Task<decimal> DueVat(long document, long credit) => Query<decimal>("""
        SELECT ISNULL(SUM(ISNULL(DeductibleVatRon, VatRon)), 0) FROM fin.VatEntry
        WHERE CompanyId = @CompanyId AND SourceDocumentId IN (@document, @credit) AND ParentVatEntryId IS NOT NULL AND ExigibilityDate IS NOT NULL
        """, new { Database.CompanyId, document, credit });

    /// <summary>Baza si TVA-ul randurilor exigibile ale documentelor din registrul de TVA, adunate pe document, in ordinea documentelor.</summary>
    private Task<IReadOnlyList<(decimal, decimal)>> DueRows(long first, long second) => QueryList<(decimal, decimal)>("""
        SELECT SUM(BaseRon), SUM(VatRon) FROM fin.VatEntry
        WHERE CompanyId = @CompanyId AND SourceDocumentId IN (@first, @second) AND ParentVatEntryId IS NOT NULL AND ExigibilityDate IS NOT NULL
        GROUP BY SourceDocumentId ORDER BY SourceDocumentId
        """, new { Database.CompanyId, first, second });

    /// <summary>Soldul contului (debit minus credit) pe partener, din notele automate.</summary>
    private Task<decimal> Balance(string account, int partner) => Query<decimal>("""
        SELECT ISNULL(SUM(l.DebitRon - l.CreditRon), 0) FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId JOIN fin.GlAccount AS a ON a.Id = l.AccountId
        WHERE e.CompanyId = @CompanyId AND a.Code = @account AND e.SourceKind IN (1, 6) AND l.PartnerId = @partner
        """, new { Database.CompanyId, account, partner });

    private async Task<IReadOnlyList<(int KeyId, string Ledger, string Subledger)>> PendingVat() =>
        (await Send(new GetReconciliation(new DateOnly(2026, 10, 31)))).Where(r => r.Area == 8).Select(r => (r.KeyId, r.Ledger, r.Subledger)).ToList();

    /// <summary>Diferentele partenerului intre conturi si evidenta operativa la data (furnizori, sau zona ceruta, si TVA neexigibil).</summary>
    private async Task<IReadOnlyList<(byte Area, string Ledger, string Subledger)>> Differences(int partner, DateOnly asOf, byte area = 2) =>
        [.. (await Send(new GetReconciliation(asOf))).Where(r => r.KeyId == partner && (r.Area == area || r.Area == 8)).Select(r => (r.Area, r.Ledger, r.Subledger))];

    /// <summary>Nota ultimei plati (sau incasari) inregistrate cu <see cref="Pay"/> (contul 401 sau 4111 fata de casa).</summary>
    private async Task PostPayment(int partner, decimal amount, PartnerRole role = PartnerRole.Supplier, string currency = "RON", decimal rate = 1m)
    {
        var account = await Query<int>("""
            INSERT INTO fin.TreasuryAccount (CompanyId, Code, Name, Kind, CurrencyCode, GlAccountCode, CreatedBy) VALUES (@CompanyId, @Code, N'Casa plăți', 2, @currency, @Gl, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Database.CompanyId, Code = Unique("CP"), currency, Gl = currency == "RON" ? "5311" : "5314" });
        TreasuryMovementLine[] lines = [new(1, role == PartnerRole.Customer ? "INC-CLIENT" : "PLATA-FURNIZOR", amount, amount * rate, null, null)];
        var request = role == PartnerRole.Customer
            ? PostingAdapters.Receipt(new IncasareInregistrata(account, TreasuryAccountKind.Cash, "Finance.CashDocument", (int)sequence, $"CH-{sequence}", Day.AddDays(1), partner, null, currency,
                rate, amount, amount * rate, lines) { CompanyId = Database.CompanyId })
            : PostingAdapters.Payment(new PlataInregistrata(account, TreasuryAccountKind.Cash, "Finance.CashDocument", (int)sequence, $"CH-{sequence}", Day.AddDays(1), partner, null, currency,
                rate, amount, amount * rate, lines) { CompanyId = Database.CompanyId });
        Assert.True((await InTransaction(sp => sp.GetRequiredService<PostingService>().PostAsync(request, Ct))).Posted);
    }

    private Task<long> Register(FacturaEmisa invoice) => InTransaction(sp => sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync(invoice, Ct));

    private Task Pay(int partner, PartnerRole role, decimal amount, long item, string currency = "RON", decimal rate = 1m) => InTransaction(sp => sp.GetRequiredService<ISettlementService>().RegisterPaymentAsync(
        new PaymentSettlementRequest(Database.CompanyId, partner, role, "Finance.CashDocument", Interlocked.Increment(ref sequence), "", $"CH-{sequence}", Day.AddDays(1), currency,
            rate, amount, amount * rate, false, [new SettlementTarget(item, null)], false), Ct));
}
