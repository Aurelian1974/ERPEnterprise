using Dapper;
using Erp.Finance.Application;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Application.Accounts;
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
/// Concordanta TVA-ului neexigibil (C3 3.4, zona 8; R125) pe documente contate automat: 4428 al facturilor cu TVA la incasare e pe partener si egal cu
/// partidele, iar TVA-ul avizelor si al receptiilor nefacturate, tinut pe acelasi cont, nu da diferente. Baza proprie, ca zona sa aiba numai documentele testului.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class VatOnCollectionReconciliationIntegrationTests : FinanceTestBase, IClassFixture<FinanceDatabase>
{
    private static readonly DateOnly Day = new(2026, 10, 5);
    private static readonly DateOnly AsOf = new(2026, 10, 31);
    private static long sequence = 990_000;

    public VatOnCollectionReconciliationIntegrationTests(FinanceDatabase database) : base(database) =>
        Permissions.UnionWith([FinancePermissions.FiscalYearClose, FinancePermissions.AccountView, FinancePermissions.JournalEntryView, FinancePermissions.ManualEntryCreate,
            FinancePermissions.ManualEntryValidate, FinancePermissions.ManualEntryControlledAccounts, FinancePermissions.PeriodView]);

    [Fact]
    [Trait("Criteriu", "02.02-C3-3.4")]
    public async Task Pending_vat_of_posted_invoices_matches_the_open_items_by_partner_and_ignores_uninvoiced_deliveries_and_receipts()
    {
        await CenterForIncomeAndExpense();
        var (customer, supplier) = (await Partner("Client TVI"), await Partner("Furnizor TVI"));

        // TVA-ul avizului si al receptiei nefacturate: pe 4428, fara partener, la o firma care poate nici nu are TVA la incasare.
        await Post("LivrareEfectuata", "Sales.DeliveryNote", customer, [], C("Net", 100m), C("Vat", 21m));
        await Post("ReceptieNIRValidata", "Purchasing.GoodsReceipt", supplier, [], C("Vat", 42m));
        Assert.Equal(-21m + 42m, await Balance(null));
        Assert.Empty(await PendingVat());

        // Factura din aviz si cea din receptie, cu TVA la incasare: TVA-ul documentului de dinainte iese de pe 4428 fara partener si intra pe cel al partenerului.
        var sale = Interlocked.Increment(ref sequence);
        var saleItem = await Register(new FacturaEmisa(sale, customer, $"FV-{sale}", Day, Day, "RON", 1m, 121m, 121m, 21m, 21m, true, false, null, false,
            [new InvoiceDueDate(Day.AddDays(30), 121m)], null, null, EInvoiceStatus.Accepted, null) { CompanyId = Database.CompanyId });
        Assert.Equal([(customer, "0.00", "-21.00")], await PendingVat());
        await PostInvoice("FacturaEmisa", FacturaEmisa.DocumentType, sale, customer, C("Total", 121m), C("DeliveredNet", 100m), C("DeliveredVat", 21m),
            C("Vat", 21m));
        var purchase = Interlocked.Increment(ref sequence);
        var purchaseItem = await Register(new FacturaFurnizorValidata(purchase, supplier, $"FF-{purchase}", Day, Day, "RON", 1m, 252m, 252m, 52m, 52m, true, false, null, false,
            [new InvoiceDueDate(Day.AddDays(30), 252m)], null, null, EInvoiceStatus.ReceivedFromSpv, null) { CompanyId = Database.CompanyId });
        await PostInvoice("FacturaFurnizorValidata", FacturaFurnizorValidata.DocumentType, purchase, supplier, C("Total", 252m), C("GoodsReceived", 242m),
            C("VatReceived", 42m), C("Vat", 10m));
        Assert.Equal((-21m, 52m, 0m), (await Balance(customer), await Balance(supplier), await Balance(null)));
        Assert.Empty(await PendingVat());

        // Incasarea si plata partiala, cu evenimentele scrise de decontare: partea exigibila iese de pe partener.
        await Pay(customer, PartnerRole.Customer, 60.5m, saleItem);
        await Pay(supplier, PartnerRole.Supplier, 126m, purchaseItem);
        Assert.Equal(2, await PostExigible(sale, purchase));
        Assert.Equal((-10.5m, 26m, 0m), (await Balance(customer), await Balance(supplier), await Balance(null)));
        Assert.Empty(await PendingVat());

        // Notele contate inainte, cu modele fara partener: concordanta le ia partenerul de pe partida; TVA-ul avizului din nota facturii ramane pe dinafara.
        await Execute("UPDATE l SET PartnerId = NULL FROM fin.JournalLine AS l JOIN fin.GlAccount AS a ON a.Id = l.AccountId WHERE a.Code = N'4428' AND l.PartnerId = @customer",
            new { customer });
        Assert.Equal(0m, await Balance(customer));
        Assert.Empty(await PendingVat());

        // Stornarea „in negru” a notei vechi a TVA-ului exigibil are partile inversate, dar acelasi partener: diferenta ramane pe client, nu pe un rand fara nume.
        var exigibleNote = await Query<long>("""
            SELECT e.Id FROM fin.JournalEntry AS e JOIN fin.PostingModelVariant AS v ON v.Id = e.PostingModelVariantId JOIN fin.PostingModel AS m ON m.Id = v.ModelId
            WHERE m.EventType = 'TvaLaIncasareExigibil' AND e.SourceDocumentId = @sale
            """, new { sale });
        await Execute("EXEC fin.usp_JournalEntry_Reverse @CompanyId, @Id, @Day, N'Test', 1, 1, 1", new { Database.CompanyId, Id = exigibleNote, Day = Day.ToDateTime(default) });
        Assert.Equal([(customer, "-21.00", "-10.50")], await PendingVat());
        var invoiceNote = await Query<long>("SELECT e.Id FROM fin.JournalEntry AS e WHERE e.SourceDocumentType = @Type AND e.SourceDocumentId = @sale AND e.Status = 2 AND e.SourceKind = 1",
            new { Type = FacturaEmisa.DocumentType, sale });
        await Execute("EXEC fin.usp_JournalEntry_Reverse @CompanyId, @Id, @Day, N'Test', 1, 1, 1", new { Database.CompanyId, Id = invoiceNote, Day = Day.ToDateTime(default) });
        Assert.Equal([(customer, "0.00", "-10.50")], await PendingVat());
    }

    [Fact]
    [Trait("Criteriu", "02.02-C3-3.4")]
    public async Task A_credit_note_lowers_the_pending_vat_and_a_manual_entry_without_partner_stays_visible()
    {
        await CenterForIncomeAndExpense();
        var customer = await Partner("Client cu notă de credit");
        foreach (var (total, vat, reversal) in new[] { (1210m, 210m, false), (-121m, -21m, true) })
        {
            var id = Interlocked.Increment(ref sequence);
            var invoice = new FacturaEmisa(id, customer, $"FV-{id}", Day, Day, "RON", 1m, total, total, vat, vat, true, reversal, null, false,
                [new InvoiceDueDate(Day.AddDays(30), total)], null, null, EInvoiceStatus.Accepted, null) { CompanyId = Database.CompanyId };
            await Register(invoice);
            Assert.True((await InTransaction(sp => sp.GetRequiredService<PostingService>().PostAsync(PostingAdapters.SalesInvoice(invoice), Ct))).Posted);
        }

        Assert.Equal(-189m, await Balance(customer));
        Assert.DoesNotContain(await PendingVat(), r => r.KeyId == customer);

        var a = (await Send(new GetGlAccounts())).ToDictionary(x => x.Code, x => x.Id);
        var journal = (await Send(new GetJournals())).Single(j => j.Code == "DV").Id;
        var draft = await Send(new SaveManualEntry(null, journal, Day, "4428 fără partener", null, [new(a["4428"], 1, "7"), new(a["462"], 2, "7")]));
        await Send(new ValidateManualEntry(draft.Id, (await Send(new GetJournalEntry(draft.Id))).RowVersion));
        Assert.Contains((0, "7.00", "0.00"), await PendingVat());
        await Execute("EXEC fin.usp_JournalEntry_Reverse @CompanyId, @Id, @Day, N'Test', 0, 0, 1", new { Database.CompanyId, Id = draft.Id, Day = Day.ToDateTime(default) });
        Assert.DoesNotContain(await PendingVat(), r => r.KeyId == 0);
    }

    [Fact]
    [Trait("Criteriu", "02.02-C3-A9")]
    public async Task The_year_close_carries_the_pending_vat_of_old_entries_to_the_partner_of_their_open_item()
    {
        // Anul 2025 e numai al acestui test; soldurile lui trec in 2026, anul celorlalte.
        await CenterForIncomeAndExpense();
        var (customer, supplier) = (await Partner("Client an vechi"), await Partner("Furnizor an vechi"));
        var day = new DateOnly(2025, 11, 5);
        await Send(new CreateFiscalYear(2025));
        await Send(new CreateFiscalYear(2026));
        var (sale, purchase) = (Interlocked.Increment(ref sequence), Interlocked.Increment(ref sequence));
        var saleItem = await Register(new FacturaEmisa(sale, customer, $"FV-{sale}", day, day, "RON", 1m, 121m, 121m, 21m, 21m, true, false, null, false,
            [new InvoiceDueDate(day.AddDays(30), 121m)], null, null, EInvoiceStatus.Accepted, null) { CompanyId = Database.CompanyId });
        await Register(new FacturaFurnizorValidata(purchase, supplier, $"FF-{purchase}", day, day, "RON", 1m, 605m, 605m, 105m, 105m, true, false, null, false,
            [new InvoiceDueDate(day.AddDays(30), 605m)], null, null, EInvoiceStatus.ReceivedFromSpv, null) { CompanyId = Database.CompanyId });
        await PostInvoice("LivrareEfectuata", "Sales.DeliveryNote", Interlocked.Increment(ref sequence), customer, [], [C("Net", 200m), C("Vat", 42m)], day);
        await PostInvoice("FacturaEmisa", FacturaEmisa.DocumentType, sale, customer, ["VatOnCollection"], [C("Total", 121m), C("Net", 100m), C("Vat", 21m)], day);
        await PostInvoice("FacturaFurnizorValidata", FacturaFurnizorValidata.DocumentType, purchase, supplier, ["VatOnCollection"],
            [C("Total", 605m), C("GoodsReceived", 500m), C("Vat", 105m)], day);
        // Notele vechi, fara partener pe 4428; veniturile se inchid in 121, iar lunile se marcheaza inchise fara lista de verificari, care nu e obiectul testului.
        await Execute("""
            UPDATE l SET PartnerId = NULL FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId JOIN fin.GlAccount AS a ON a.Id = l.AccountId
            WHERE a.Code = N'4428' AND e.SourceDocumentId IN (@sale, @purchase);
            DECLARE @Year int = (SELECT Id FROM fin.FiscalYear WHERE CompanyId = @CompanyId AND [Year] = 2025);
            DECLARE @December int = (SELECT Id FROM fin.AccountingPeriod WHERE FiscalYearId = @Year AND PeriodNo = 12);
            EXEC fin.usp_ClosingEntry_Generate @CompanyId = @CompanyId, @PeriodId = @December, @Kind = 2, @UserId = 1;
            UPDATE fin.AccountingPeriod SET Status = 3 WHERE FiscalYearId = @Year;
            """, new { Database.CompanyId, sale, purchase });
        await Send(new CloseFiscalYear(2025));

        Assert.Equal([(null, -42m), (customer, -21m), (supplier, 105m)], await QueryList<(int?, decimal)>("""
            SELECT l.PartnerId, l.DebitRon - l.CreditRon FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId JOIN fin.GlAccount AS a ON a.Id = l.AccountId
            WHERE e.CompanyId = @CompanyId AND e.AccountingDate = '2026-01-01' AND e.SourceKind = 5 AND a.Code = N'4428' ORDER BY l.PartnerId
            """, new { Database.CompanyId }));
        Assert.DoesNotContain(await PendingVat(), r => r.KeyId == customer || r.KeyId == supplier);

        // Incasarea din anul urmator, contata, scade soldul reportat al clientului.
        await Pay(customer, PartnerRole.Customer, 60.5m, saleItem);
        Assert.Contains((customer, "-21.00", "-10.50"), await PendingVat());
        Assert.Equal(1, await PostExigible(sale));
        Assert.DoesNotContain(await PendingVat(), r => r.KeyId == customer);
    }

    [Fact]
    public async Task The_migration_puts_the_partner_on_the_installed_models_but_not_on_the_lines_changed_by_the_client()
    {
        const string lines = """
            FROM fin.PostingModelLine AS l JOIN fin.PostingModelVariant AS v ON v.Id = l.VariantId JOIN fin.PostingModel AS m ON m.Id = v.ModelId
            WHERE l.AccountKey = 'VatPending' AND l.Component = 'Vat' AND m.EventType IN ('FacturaEmisa', 'FacturaFurnizorValidata', 'TvaLaIncasareExigibil')
            """;
        var script = await File.ReadAllTextAsync(Path.Combine(TestPaths.RepositoryRoot(), "src", "Modules", "Finance", "Erp.Finance.Infrastructure", "Database", "Migrations",
            "2026.12.272_PostingModel_VatOnCollection_Partner.sql"), Ct);
        await using var connection = new SqlConnection(Database.ConnectionString);
        await connection.OpenAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        // Ca la o firma instalata inainte: liniile livrate cu 0, una schimbata de client (centrul de cost).
        await connection.ExecuteAsync("UPDATE l SET CopyDimensions = CASE WHEN m.EventType = 'FacturaEmisa' THEN 4 ELSE 0 END " + lines, transaction: transaction);
        await connection.ExecuteAsync(script, transaction: transaction);
        Assert.Equal([("FacturaEmisa", 4), ("FacturaFurnizorValidata", 1), ("TvaLaIncasareExigibil", 1), ("TvaLaIncasareExigibil", 1)],
            await connection.QueryAsync<(string, int)>("SELECT m.EventType, CAST(l.CopyDimensions AS int) " + lines + " ORDER BY m.EventType", transaction: transaction));
        Assert.Equal(0, await connection.ExecuteScalarAsync<int>("""
            SELECT COUNT(*) FROM fin.PostingModelLine AS l JOIN fin.PostingModelVariant AS v ON v.Id = l.VariantId JOIN fin.PostingModel AS m ON m.Id = v.ModelId
            WHERE m.EventType IN ('LivrareEfectuata', 'ReceptieNIRValidata') AND l.AccountKey = 'VatPending' AND l.CopyDimensions <> 0
            """, transaction: transaction));
    }

    private async Task<IReadOnlyList<(int KeyId, string Ledger, string Subledger)>> PendingVat() => (await Send(new GetReconciliation(AsOf))).Where(r => r.Area == 8)
        .Select(r => (r.KeyId, r.Ledger, r.Subledger)).ToList();

    /// <summary>Soldul 4428 (debit minus credit) al partenerului sau al liniilor fara partener din notele automate.</summary>
    private Task<decimal> Balance(int? partner) => Query<decimal>("""
        SELECT ISNULL(SUM(l.DebitRon - l.CreditRon), 0) FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId JOIN fin.GlAccount AS a ON a.Id = l.AccountId
        WHERE e.CompanyId = @CompanyId AND a.Code = N'4428' AND e.SourceKind = 1 AND e.AccountingDate >= '2026-01-01'
          AND (l.PartnerId = @partner OR (@partner IS NULL AND l.PartnerId IS NULL))
        """, new { Database.CompanyId, partner });

    private Task Post(string eventType, string documentType, int partner, string[] flags, params AccountingComponent[] components) =>
        PostInvoice(eventType, documentType, Interlocked.Increment(ref sequence), partner, flags, components);

    private Task PostInvoice(string eventType, string documentType, long id, int partner, params AccountingComponent[] components) =>
        PostInvoice(eventType, documentType, id, partner, ["VatOnCollection"], components);

    private static AccountingComponent C(string name, decimal amount) => new(name, amount, amount);

    private async Task PostInvoice(string eventType, string documentType, long id, int partner, string[] flags, AccountingComponent[] components, DateOnly? day = null)
    {
        var payload = new AccountingPayload(documentType, $"{id}", day ?? Day, day ?? Day, "RON", 1m, flags, components) { DocumentId = id, PartnerId = partner };
        var posted = await InTransaction(sp => sp.GetRequiredService<PostingService>().PostAsync(new PostingRequest(Guid.NewGuid(), eventType, Database.CompanyId, payload), Ct));
        Assert.True(posted.Posted, posted.Details);
    }

    /// <summary>Evenimentele TvaLaIncasareExigibil scrise in outbox de decontare, contate cum le conteaza Worker-ul.</summary>
    private async Task<int> PostExigible(params long[] documents)
    {
        var events = (await QueryList<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE '%TvaLaIncasareExigibil' ORDER BY Id"))
            .Select(json => System.Text.Json.JsonSerializer.Deserialize<TvaLaIncasareExigibil>(json, System.Text.Json.JsonSerializerOptions.Web)!)
            .Where(e => documents.Contains(e.SourceDocumentId)).ToList();
        foreach (var evt in events)
        {
            Assert.NotNull(evt.PartnerId);
            var request = PostingAdapters.VatOnCollection(evt) with { CompanyId = Database.CompanyId };
            Assert.True((await InTransaction(sp => sp.GetRequiredService<PostingService>().PostAsync(request, Ct))).Posted);
        }

        return events.Count;
    }

    private Task<long> Register(FacturaEmisa invoice) => InTransaction(sp => sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync(invoice, Ct));

    private Task<long> Register(FacturaFurnizorValidata invoice) => InTransaction(sp => sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync(invoice, Ct));

    private Task Pay(int partner, PartnerRole role, decimal amount, long item) => InTransaction(sp => sp.GetRequiredService<ISettlementService>().RegisterPaymentAsync(
        new PaymentSettlementRequest(Database.CompanyId, partner, role, "Finance.CashDocument", Interlocked.Increment(ref sequence), "", $"CH-{sequence}", Day.AddDays(1), "RON", 1m,
            amount, amount, false, [new SettlementTarget(item, null)], false), Ct));

    private async Task CenterForIncomeAndExpense()
    {
        var center = await Query<int>("""
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, IsActive, CreatedBy) VALUES (@CompanyId, 'COST_CENTER', @Code, N'General', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Database.CompanyId, Code = Unique("TV") });
        await Execute("""
            DELETE FROM fin.CompanySetting WHERE CompanyId = @CompanyId AND Code = @Code;
            INSERT INTO fin.CompanySetting (CompanyId, Code, Value, ModifiedBy) VALUES (@CompanyId, @Code, @Value, 1);
            """, new { Database.CompanyId, Code = PostingService.DefaultCostCenterSetting, Value = center.ToString(System.Globalization.CultureInfo.InvariantCulture) });
    }

    private Task<int> Partner(string name) => Query<int>("""
        INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
        VALUES (@Code, @name, 1, @Fiscal, 1, 1, 1, N'Str. Mare 1', N'Cluj-Napoca', N'CJ', 'RO', 1, 1);
        SELECT CAST(SCOPE_IDENTITY() AS int);
        """, new { Code = Unique("TV-"), name, Fiscal = Unique("RO9") });

    private async Task Execute(string sql, object parameters)
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        await connection.ExecuteAsync(sql, parameters);
    }
}
