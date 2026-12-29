using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application;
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
/// Factura cu total 0 (avansul regularizat integral, F3 4.1 si 4.10; R208): nu are partida deschisa, dar nota contabila si jurnalul de TVA se
/// scriu ca la orice factura. Cu TVA la incasare, TVA-ul ei e exigibil la data facturii (R207; jurnalul si 4428: VatOnCollectionByRateIntegrationTests).
/// Baza proprie.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ZeroTotalInvoiceIntegrationTests(FinanceDatabase database) : FinanceTestBase(database), IClassFixture<FinanceDatabase>
{
    private static readonly DateOnly Day = new(2026, 10, 5);
    private static long sequence = 985_000;

    [Theory]
    [Trait("Criteriu", "02.02-F3-4.1")]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task An_invoice_whose_advance_covers_it_entirely_has_no_open_item_but_is_posted(bool customer, bool vatOnCollection)
    {
        // Linie 100 + 21 si regularizarea avansului -100 - 21, la aceeasi cota: total 0, TVA 0; emitentul nu trimite componenta de TVA (e 0).
        await CenterForIncomeAndExpense();
        var partner = await NewPartner(name: $"Avans integral {customer} {vatOnCollection}");
        var id = Interlocked.Increment(ref sequence);
        AccountingComponent[] components =
        [
            new("Total", 0m, 0m) { PartnerId = partner }, new("Net", 100m, 100m) { VatRateCode = "S21" },
            new("Advance", -100m, -100m) { PartnerId = partner, VatRateCode = "S21" },
        ];

        Assert.Equal(0, await Register(customer, id, partner, 0m, vatOnCollection));
        Assert.True(await Post(customer, id, partner, 0m, vatOnCollection, components));

        Assert.Equal(0, await OpenItems(customer, id));
        Assert.Equal((1, 0m), await Entry(customer, id));
        // Baza si TVA-ul cotei sunt 0, deci registrul de TVA nu are rand; nici registrul TVA-ului la incasare.
        Assert.Equal((0, 0m, 0m), await VatRows(customer, id));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fin.VatCashEntry WHERE CompanyId = @CompanyId", new { Database.CompanyId }));
    }

    [Theory]
    [Trait("Criteriu", "02.02-F3-4.1")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_zero_total_invoice_with_vat_left_over_between_rates_is_posted_with_its_vat_when_the_vat_is_not_on_collection(bool customer)
    {
        // Linie 100 + 21 (21%) si avans -109,01 - 11,99 (11%): total 0, TVA 9,01. Fara TVA la incasare, TVA-ul e exigibil la factura.
        await CenterForIncomeAndExpense();
        var partner = await NewPartner(name: $"Total zero cu TVA {customer}");
        var id = Interlocked.Increment(ref sequence);
        AccountingComponent[] components =
        [
            new("Total", 0m, 0m) { PartnerId = partner }, new("Net", 100m, 100m) { VatRateCode = "S21" },
            new("Advance", -109.01m, -109.01m) { PartnerId = partner, VatRateCode = "R11" },
            new("Vat", 21m, 21m) { VatRateCode = "S21" }, new("Vat", -11.99m, -11.99m) { VatRateCode = "R11" },
        ];

        Assert.Equal(0, await Register(customer, id, partner, 9.01m, false));
        Assert.True(await Post(customer, id, partner, 9.01m, false, components));

        Assert.Equal(0, await OpenItems(customer, id));
        Assert.Equal((1, 0m), await Entry(customer, id));
        Assert.Equal((2, -9.01m, 9.01m), await VatRows(customer, id));
        Assert.Equal([(11m, -109.01m, -11.99m), (21m, 100m, 21m)], await VatRowsByRate(customer, id));
    }

    /// <summary>
    /// Factura cu total 0 contata inainte de R207 (TVA-ul pe 4428, randurile din registru amanate) nu se schimba la o recontare facuta din alt motiv:
    /// recontarea nu atinge registrul de TVA, deci nota si jurnalul ar ramane diferite.
    /// </summary>
    [Theory]
    [Trait("Criteriu", "02.02-C2-4.6")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_older_zero_total_invoice_with_vat_on_collection_is_left_unchanged_by_a_reposting(bool customer)
    {
        await CenterForIncomeAndExpense();
        var partner = await NewPartner(name: $"Total zero de dinainte {customer}");
        var id = Interlocked.Increment(ref sequence);
        AccountingComponent[] components =
        [
            new("Total", 0m, 0m) { PartnerId = partner }, new("Net", 100m, 100m) { VatRateCode = "S21" },
            new("Advance", -109.01m, -109.01m) { PartnerId = partner, VatRateCode = "R11" },
            new("Vat", 21m, 21m) { VatRateCode = "S21" }, new("Vat", -11.99m, -11.99m) { VatRateCode = "R11" },
        ];
        Assert.True(await Post(customer, id, partner, 9.01m, true, components));
        var entry = await Query<long>("SELECT Id FROM fin.JournalEntry WHERE CompanyId = @CompanyId AND SourceDocumentType = @Type AND SourceDocumentId = @id",
            new { Database.CompanyId, Type = Type(customer), id });

        // Nota si contractul ei, cum erau scrise inainte de R207.
        Assert.Equal((1, 2), await Query<(int, int)>("""
            DECLARE @Contracts int, @Lines int;
            UPDATE fin.JournalEntrySource SET Payload = JSON_MODIFY(Payload, 'append $.flags', 'VatOnCollection') WHERE EntryId = @entry;
            SET @Contracts = @@ROWCOUNT;
            UPDATE l SET AccountId = p.Id, PartnerId = @partner
            FROM fin.JournalLine AS l JOIN fin.GlAccount AS a ON a.Id = l.AccountId JOIN fin.GlAccount AS p ON p.CompanyId IS NULL AND p.Code = N'4428'
            WHERE l.EntryId = @entry AND a.Code IN (N'4426', N'4427');
            SET @Lines = @@ROWCOUNT;
            SELECT @Contracts, @Lines;
            """, new { entry, partner }));

        Permissions.Add(FinancePermissions.PostingRepost);
        Assert.DoesNotContain(await Send(new PreviewRepost(Day, Day)), c => c.EntryId == entry);
    }

    // Clientul: TVA-ul facturii. Furnizorul, cum il trimit Achizitiile: TVA-ul trecut pe 4428 (VatOnCollectionAmountRon), fie egal cu al facturii,
    // fie diferit de el (linie cu TVA 21 deductibil 50% si avans cu -21 deductibil integral: TVA-ul facturii 0, pe 4428 -10,50).
    [Theory]
    [Trait("Criteriu", "02.02-F3-4.1")]
    [InlineData(true, 9.01, null)]
    [InlineData(false, 9.01, 9.01)]
    [InlineData(false, 0, -10.5)]
    public async Task A_zero_total_invoice_with_vat_on_collection_left_over_has_no_open_item_and_is_not_refused(bool customer, double vat, double? onCollection)
    {
        var partner = await NewPartner(name: $"Total zero cu TVA la încasare {customer} {vat}");
        var id = Interlocked.Increment(ref sequence);

        Assert.Equal(0, await Register(customer, id, partner, (decimal)vat, true, (decimal?)onCollection));
        Assert.Equal(0, await OpenItems(customer, id));
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-4.1")]
    public async Task A_zero_total_supplier_invoice_whose_vat_is_entirely_non_deductible_has_no_open_item_and_is_not_refused()
    {
        // TVA-ul facturii 9,01, integral nedeductibil: pe 4428 nu trece nimic, deci nu ramane TVA care sa astepte o plata.
        var partner = await NewPartner(name: "Total zero cu TVA nedeductibil");
        var id = Interlocked.Increment(ref sequence);

        Assert.Equal(0, await Register(false, id, partner, 9.01m, true, 0m));
        Assert.Equal(0, await OpenItems(false, id));
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-4.7")]
    public async Task A_zero_total_penalty_invoice_is_refused_so_its_calculation_is_not_left_uninvoiced_in_silence()
    {
        var partner = await NewPartner(name: "Penalități cu total zero");
        var id = Interlocked.Increment(ref sequence);

        var refused = await Assert.ThrowsAsync<ErpException>(() => InTransaction(sp =>
            sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync(Sale(id, partner, 0m, false) with { PenaltyCalculationId = 1 }, Ct)));

        Assert.Equal("FIN_INVALID_REFERENCE", refused.Code);
        Assert.Contains("penalități", refused.Message, StringComparison.Ordinal);
    }

    private Task<long> Register(bool customer, long id, int partner, decimal vat, bool vatOnCollection, decimal? onCollection = null) => InTransaction(sp =>
    {
        var invoices = sp.GetRequiredService<InvoiceOpenItems>();
        return customer
            ? invoices.RegisterAsync(Sale(id, partner, vat, vatOnCollection), Ct)
            : invoices.RegisterAsync(Purchase(id, partner, vat, vatOnCollection) with { VatOnCollectionAmountRon = onCollection }, Ct);
    });

    /// <summary>Contarea facturii, cum o face consumatorul contabil, cu componentele trimise de modulul emitent.</summary>
    private async Task<bool> Post(bool customer, long id, int partner, decimal vat, bool vatOnCollection, IReadOnlyList<AccountingComponent> components)
    {
        var request = customer
            ? PostingAdapters.SalesInvoice(Sale(id, partner, vat, vatOnCollection))
            : PostingAdapters.SupplierInvoice(Purchase(id, partner, vat, vatOnCollection));
        request = request with { Payload = request.Payload with { Components = [.. components], InvoiceVatLines = customer ? null : VatByRate(components) } };
        return (await InTransaction(sp => sp.GetRequiredService<PostingService>().PostAsync(request, Ct))).Posted;
    }

    /// <summary>TVA-ul pe cote al facturii de furnizor (R209), din componentele testului: baza din linie si din avans, TVA-ul dedus integral.</summary>
    private static List<SupplierInvoiceVatLine> VatByRate(IReadOnlyList<AccountingComponent> components) =>
        [.. components.Where(c => c.VatRateCode is not null).GroupBy(c => c.VatRateCode!).Select(g => (Rate: g.Key, Base: g.Where(c => c.Component != "Vat").Sum(c => c.AmountRon),
                Vat: g.Where(c => c.Component == "Vat").Sum(c => c.AmountRon)))
            .Select(r => new SupplierInvoiceVatLine(r.Rate == "S21" ? "A-S21" : "A-S11", r.Rate, r.Rate == "S21" ? 21m : 11m, r.Base, r.Vat, r.Vat))];

    private FacturaEmisa Sale(long id, int partner, decimal vat, bool vatOnCollection) =>
        new(id, partner, $"FV-{id}", Day, Day, "RON", 1m, 0m, 0m, vat, vat, vatOnCollection, false, null, false, [], null, null, EInvoiceStatus.Accepted, null)
        {
            CompanyId = Database.CompanyId,
        };

    private FacturaFurnizorValidata Purchase(long id, int partner, decimal vat, bool vatOnCollection) =>
        new(id, partner, $"FF-{id}", Day, Day, "RON", 1m, 0m, 0m, vat, vat, vatOnCollection, false, null, false, [], null, null, EInvoiceStatus.ReceivedFromSpv, null)
        {
            CompanyId = Database.CompanyId,
        };

    private static string Type(bool customer) => customer ? FacturaEmisa.DocumentType : FacturaFurnizorValidata.DocumentType;

    private Task<int> OpenItems(bool customer, long id) => Query<int>(
        "SELECT COUNT(*) FROM fin.OpenItem WHERE CompanyId = @CompanyId AND SourceDocumentType = @Type AND SourceDocumentId = @id",
        new { Database.CompanyId, Type = Type(customer), id });

    /// <summary>Notele automate ale documentului si diferenta debit minus credit a randurilor lor (0 la o nota echilibrata).</summary>
    private Task<(int, decimal)> Entry(bool customer, long id) => Query<(int, decimal)>("""
        SELECT COUNT(DISTINCT e.Id), ISNULL(SUM(l.DebitRon - l.CreditRon), 0)
        FROM fin.JournalEntry AS e JOIN fin.JournalLine AS l ON l.EntryId = e.Id
        WHERE e.CompanyId = @CompanyId AND e.SourceDocumentType = @Type AND e.SourceDocumentId = @id AND e.SourceKind = 1
        """, new { Database.CompanyId, Type = Type(customer), id });

    /// <summary>Randurile documentului din jurnalul de TVA: procentul cotei, baza si TVA-ul, in ordinea cotei.</summary>
    private async Task<IReadOnlyList<(decimal, decimal, decimal)>> VatRowsByRate(bool customer, long id)
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        return [.. await connection.QueryAsync<(decimal, decimal, decimal)>("""
            SELECT VatRatePercent, BaseRon, VatRon FROM fin.VatEntry
            WHERE CompanyId = @CompanyId AND SourceDocumentType = @Type AND SourceDocumentId = @id ORDER BY VatRatePercent
            """, new { Database.CompanyId, Type = Type(customer), id })];
    }

    private Task<(int, decimal, decimal)> VatRows(bool customer, long id) => Query<(int, decimal, decimal)>("""
        SELECT COUNT(*), ISNULL(SUM(BaseRon), 0), ISNULL(SUM(VatRon), 0) FROM fin.VatEntry
        WHERE CompanyId = @CompanyId AND SourceDocumentType = @Type AND SourceDocumentId = @id
        """, new { Database.CompanyId, Type = Type(customer), id });
}
