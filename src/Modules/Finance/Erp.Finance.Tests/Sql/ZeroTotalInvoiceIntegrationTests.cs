using Dapper;
using Erp.Core.Contracts;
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
/// scriu ca la orice factura. Cu TVA la incasare diferit de 0 e refuzata, fiindca fara incasare TVA-ul nu are cand sa devina exigibil (R207).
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
        var partner = await Partner($"Avans integral {customer} {vatOnCollection}");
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
        var partner = await Partner($"Total zero cu TVA {customer}");
        var id = Interlocked.Increment(ref sequence);
        AccountingComponent[] components =
        [
            new("Total", 0m, 0m) { PartnerId = partner }, new("Net", 100m, 100m) { VatRateCode = "S21" },
            new("Advance", -109.01m, -109.01m) { PartnerId = partner, VatRateCode = "S11" },
            new("Vat", 21m, 21m) { VatRateCode = "S21" }, new("Vat", -11.99m, -11.99m) { VatRateCode = "S11" },
        ];

        Assert.Equal(0, await Register(customer, id, partner, 9.01m, false));
        Assert.True(await Post(customer, id, partner, 9.01m, false, components));

        Assert.Equal(0, await OpenItems(customer, id));
        Assert.Equal((1, 0m), await Entry(customer, id));
        Assert.Equal((2, -9.01m, 9.01m), await VatRows(customer, id));
    }

    // Clientul: TVA-ul facturii. Furnizorul, cum il trimit Achizitiile: TVA-ul trecut pe 4428 (VatOnCollectionAmountRon), fie egal cu al facturii,
    // fie diferit de el (linie cu TVA 21 deductibil 50% si avans cu -21 deductibil integral: TVA-ul facturii 0, pe 4428 -10,50).
    [Theory]
    [Trait("Criteriu", "02.02-F3-4.1")]
    [InlineData(true, 9.01, null)]
    [InlineData(false, 9.01, 9.01)]
    [InlineData(false, 0, -10.5)]
    public async Task A_zero_total_invoice_with_vat_on_collection_left_over_is_refused_with_the_reason(bool customer, double vat, double? onCollection)
    {
        var partner = await Partner($"Total zero cu TVA la încasare {customer} {vat}");
        var id = Interlocked.Increment(ref sequence);

        var refused = await Assert.ThrowsAsync<ErpException>(() => Register(customer, id, partner, (decimal)vat, true, (decimal?)onCollection));

        Assert.Equal("FIN_INVALID_REFERENCE", refused.Code);
        Assert.Contains("TVA la încasare", refused.Message, StringComparison.Ordinal);
        Assert.Equal(0, await OpenItems(customer, id));
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-4.1")]
    public async Task A_zero_total_supplier_invoice_whose_vat_is_entirely_non_deductible_has_no_open_item_and_is_not_refused()
    {
        // TVA-ul facturii 9,01, integral nedeductibil: pe 4428 nu trece nimic, deci nu ramane TVA care sa astepte o plata.
        var partner = await Partner("Total zero cu TVA nedeductibil");
        var id = Interlocked.Increment(ref sequence);

        Assert.Equal(0, await Register(false, id, partner, 9.01m, true, 0m));
        Assert.Equal(0, await OpenItems(false, id));
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-4.7")]
    public async Task A_zero_total_penalty_invoice_is_refused_so_its_calculation_is_not_left_uninvoiced_in_silence()
    {
        var partner = await Partner("Penalități cu total zero");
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
        request = request with { Payload = request.Payload with { Components = [.. components] } };
        return (await InTransaction(sp => sp.GetRequiredService<PostingService>().PostAsync(request, Ct))).Posted;
    }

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

    private Task<(int, decimal, decimal)> VatRows(bool customer, long id) => Query<(int, decimal, decimal)>("""
        SELECT COUNT(*), ISNULL(SUM(BaseRon), 0), ISNULL(SUM(VatRon), 0) FROM fin.VatEntry
        WHERE CompanyId = @CompanyId AND SourceDocumentType = @Type AND SourceDocumentId = @id
        """, new { Database.CompanyId, Type = Type(customer), id });

    private async Task CenterForIncomeAndExpense()
    {
        var center = await Query<int>("""
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, IsActive, CreatedBy) VALUES (@CompanyId, 'COST_CENTER', @Code, N'General', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Database.CompanyId, Code = Unique("ZT") });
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
        """, new { Code = Unique("ZT-"), name, Fiscal = Unique("RO7") });
}
