using Erp.Core.Contracts;
using Erp.Finance.Application;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Application.Declarations;
using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Contracts.Settlement;
using Erp.Integrations.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// Facturile din SPV langa comparatia P300 (C4 3.4, decizia 5; 02.14 4.6, I5): factura primita in SPV si neinregistrata apare, cea inregistrata
/// (alt format al numarului si CIF-ul cu RO) nu; factura emisa a perioadei fara mesaj T apare, cea trimisa nu.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class TaxSpvInvoicesIntegrationTests : FinanceTestBase, IClassFixture<FinanceDatabase>
{
    private static long sequence = 988_000;

    private readonly FakeSpv spv = new();

    public TaxSpvInvoicesIntegrationTests(FinanceDatabase database) : base(database) =>
        Permissions.UnionWith([FinancePermissions.TaxView, FinancePermissions.TaxPrepare, FinancePermissions.PeriodView, FinancePermissions.FiscalYearClose]);

    protected override void Configure(IServiceCollection services) => services.AddSingleton<IEInvoiceSpvQueries>(spv);

    [Fact]
    [Trait("Criteriu", "02.14-I5-A1")]
    public async Task Received_spv_invoices_not_registered_and_issued_invoices_without_spv_answer_explain_the_p300_differences()
    {
        var (customer, supplier, supplierCode) = await Setup();
        var day = new DateOnly(2026, 10, 12);
        var purchase = Purchase(supplier, "FF 2026/0045", 1210m, 210m, day);
        Assert.True((await Post(PostingAdapters.SupplierInvoice(purchase))).Posted);
        var sent = Sale(customer, 605m, 105m, day);
        var missing = Sale(customer, 242m, 42m, day.AddDays(3));
        Assert.True((await Post(PostingAdapters.SalesInvoice(sent))).Posted);
        Assert.True((await Post(PostingAdapters.SalesInvoice(missing))).Posted);
        var id = await Send(new CalculateTaxReturn("D300", new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31)));

        // Fara facturi in SPV pentru perioada (modul neinstalat sau firma fara serviciu): listele raman goale.
        var empty = await Send(new GetTaxReturnSpvInvoices(id));
        Assert.Equal((0, 0, 0, 0), (empty.ReceivedCount, empty.SentCount, empty.ReceivedNotRegistered.Count, empty.IssuedNotInSpv.Count));

        // In SPV: factura inregistrata (numarul scris altfel, CIF-ul cu RO), una neinregistrata a aceluiasi furnizor si factura emisa trimisa.
        spv.Received =
        [
            Spv(1, SpvDirection.Received, "RO" + supplierCode, "FF2026-0045", day, 1000m, 210m),
            Spv(2, SpvDirection.Received, supplierCode, "FF 2026/0046", day.AddDays(5), 500m, 105m),
        ];
        spv.Sent = [Spv(3, SpvDirection.Sent, "12345678", sent.Number, day, 500m, 105m)];
        var result = await Send(new GetTaxReturnSpvInvoices(id));
        Assert.Equal((2, 1), (result.ReceivedCount, result.SentCount));
        var unregistered = Assert.Single(result.ReceivedNotRegistered);
        Assert.Equal(("FF 2026/0046", 2L, "605.00", "105.00"), (unregistered.InvoiceNumber, unregistered.MessageId, unregistered.TotalAmount, unregistered.VatAmount));
        var issued = Assert.Single(result.IssuedNotInSpv);
        Assert.Equal((missing.Number, "200.00", "42.00"), (issued.DocumentNumber, issued.BaseRon, issued.VatRon));
        Assert.Equal(new DateOnly(2026, 10, 1), spv.From);
        Assert.Equal(new DateOnly(2026, 10, 31), spv.To);
    }

    private async Task<(int Customer, int Supplier, string SupplierCode)> Setup()
    {
        await Send(new Application.Periods.CreateFiscalYear(2026));
        var center = await Query<int>("""
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, IsActive, CreatedBy) VALUES (@Company, 'COST_CENTER', @Code, N'SPV', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Company = Database.CompanyId, Code = Unique("SP") });
        await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM fin.CompanySetting WHERE CompanyId = @Company AND Code = @Code)
                INSERT INTO fin.CompanySetting (CompanyId, Code, Value, ModifiedBy) VALUES (@Company, @Code, @Value, 1);
            SELECT 0;
            """,
            new { Company = Database.CompanyId, Code = PostingService.DefaultCostCenterSetting, Value = center.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        var customer = await Partner(Unique("RO7"));
        var supplierCode = Unique("9");
        return (customer, await Partner(supplierCode), supplierCode);
    }

    private Task<int> Partner(string fiscalCode) => Query<int>("""
        INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
        VALUES (@Code, N'Partener SPV SRL', 1, @Fiscal, 1, 1, 1, N'Str. Lungă 9', N'Cluj-Napoca', N'CJ', 'RO', 1, 1);
        SELECT CAST(SCOPE_IDENTITY() AS int);
        """, new { Code = Unique("SPV-"), Fiscal = fiscalCode });

    private Task<PostingOutcome> Post(PostingRequest request) => InTransaction(sp => sp.GetRequiredService<PostingService>().PostAsync(request, Ct));

    private FacturaEmisa Sale(int partner, decimal total, decimal vat, DateOnly date)
    {
        var id = Interlocked.Increment(ref sequence);
        return new FacturaEmisa(id, partner, $"FVS-{id}", date, date, "RON", 1m, total, total, vat, vat, false, false, null, false,
            [new InvoiceDueDate(date.AddDays(30), total)], null, null, EInvoiceStatus.Accepted, null) { CompanyId = Database.CompanyId };
    }

    private FacturaFurnizorValidata Purchase(int partner, string number, decimal total, decimal vat, DateOnly date) =>
        new(Interlocked.Increment(ref sequence), partner, number, date, date, "RON", 1m, total, total, vat, vat, false, false, null, false,
            [new InvoiceDueDate(date.AddDays(30), total)], null, null, EInvoiceStatus.ReceivedFromSpv, null) { CompanyId = Database.CompanyId };

    private static SpvInvoiceDto Spv(long message, SpvDirection direction, string partner, string number, DateOnly date, decimal net, decimal vat) =>
        new(message, 9_000 + message, 5_000 + message, direction, partner, "Partener SPV SRL", number, date, "RON", net, vat, net + vat, false);

    /// <summary>Lista SPV de test, pe sens; retine perioada ceruta.</summary>
    private sealed class FakeSpv : IEInvoiceSpvQueries
    {
        public IReadOnlyList<SpvInvoiceDto> Received { get; set; } = [];

        public IReadOnlyList<SpvInvoiceDto> Sent { get; set; } = [];

        public DateOnly From { get; private set; }

        public DateOnly To { get; private set; }

        public Task<IReadOnlyList<SpvInvoiceDto>> ListAsync(int companyId, DateOnly from, DateOnly to, SpvDirection direction, CancellationToken ct)
        {
            (From, To) = (from, to);
            return Task.FromResult(direction == SpvDirection.Received ? Received : Sent);
        }
    }
}
