using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Core.Infrastructure.Messaging;
using Erp.Finance.Application;
using Erp.Finance.Application.Fx;
using Erp.Finance.Application.Settlement;
using Erp.Finance.Application.Treasury;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Domain.Settlement;
using Erp.Finance.Infrastructure;
using Erp.Finance.Infrastructure.Events;
using Microsoft.Data.SqlClient;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// Decontarile cu partenerii (02.02, F3): facturile din evenimente devin partide, plata se aloca pe facturile indicate si FIFO, TVA-ul la
/// incasare da exact TVA-ul facturii, desfacerea, regula SPV, concurenta si soldul la o data.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SettlementIntegrationTests : FinanceTestBase, IClassFixture<FinanceDatabase>
{
    private static long invoiceSequence = DateTime.UtcNow.Ticks % 1_000_000_000;

    public SettlementIntegrationTests(FinanceDatabase database) : base(database)
    {
        Permissions.UnionWith([FinancePermissions.PartnerBalanceView, FinancePermissions.AllocationManage, FinancePermissions.AllocationUndo,
            FinancePermissions.OpenItemSetDispute, FinancePermissions.OpenItemBlockPayment, FinancePermissions.PartnerProfileManage]);
    }

    private static readonly DateOnly Day = new(2026, 10, 1);

    private static FacturaEmisa Sale(int partner, decimal total, DateOnly date, DateOnly due, decimal vat = 0, bool vatOnCollection = false,
        long? reversedId = null) =>
        new(Interlocked.Increment(ref invoiceSequence), partner, $"FV-{invoiceSequence}", date, date, "RON", 1m, total, total, vat, vat, vatOnCollection,
            reversedId is not null, reversedId, false, [new InvoiceDueDate(due, total)], null, null, EInvoiceStatus.Accepted, null);

    private static FacturaFurnizorValidata Purchase(int partner, decimal total, DateOnly date, EInvoiceStatus status = EInvoiceStatus.ReceivedFromSpv) =>
        new(Interlocked.Increment(ref invoiceSequence), partner, $"FF-{invoiceSequence}", date, date, "RON", 1m, total, total, 0, 0, false, false, null, false,
            [new InvoiceDueDate(date.AddDays(30), total)], null, null, status, null);

    private Task<long> Register(FacturaEmisa invoice) =>
        InTransaction(sp => sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync(invoice, Ct));

    private Task<long> Register(FacturaFurnizorValidata invoice) =>
        InTransaction(sp => sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync(invoice, Ct));

    private static long paymentSequence = DateTime.UtcNow.Ticks % 1_000_000_000;

    private Task<PaymentSettlementResult> Pay(int partner, PartnerRole role, decimal amount, DateOnly date, bool confirm = false, params SettlementTarget[] targets) =>
        InTransaction(sp => sp.GetRequiredService<ISettlementService>().RegisterPaymentAsync(new PaymentSettlementRequest(Database.CompanyId, partner, role,
            "Finance.CashDocument", Interlocked.Increment(ref paymentSequence), "", $"CH-{paymentSequence}", date, "RON", 1m, amount, amount, false, targets,
            confirm), Ct));

    private Task<(decimal Amount, decimal Open)> Item(long id) =>
        Query<(decimal, decimal)>("SELECT Amount, OpenAmount FROM fin.OpenItem WHERE Id = @Id", new { Id = id });

    /// <summary>Blocarea de pe fisa partenerului, scrisa direct (masca: 1 vanzare, 2 achizitie, 4 plati), cu motivul „Litigiu”.</summary>
    private async Task BlockOnCard(int partner, byte blockedFor)
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        await connection.ExecuteAsync("""
            DELETE FROM core.PartnerBlock WHERE PartnerId = @Id;
            INSERT INTO core.PartnerBlock (PartnerId, BlockedFor, Reason, BlockedAt, ModifiedAt, ModifiedBy)
            VALUES (@Id, @BlockedFor, N'Litigiu', SYSUTCDATETIME(), SYSUTCDATETIME(), 1);
            """, new { Id = partner, BlockedFor = blockedFor });
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-A2")]
    public async Task An_invoice_event_delivered_twice_creates_one_open_item()
    {
        var partner = await NewPartner();
        var invoice = Sale(partner, 1000m, Day, Day.AddDays(30));
        await using (var connection = new SqlConnection(Database.ConnectionString))
        {
            foreach (var evt in new[] { invoice, invoice with { EventId = Guid.NewGuid() } })
            {
                await connection.ExecuteAsync("""
                    INSERT INTO core.Outbox (EventId, EventType, EventVersion, CompanyId, CorrelationId, Payload, OccurredAt)
                    VALUES (@EventId, @EventType, 1, @Company, NEWID(), @Payload, SYSUTCDATETIME());
                    """, new { evt.EventId, EventType = typeof(FacturaEmisa).FullName, Company = Database.CompanyId,
                    Payload = JsonSerializer.Serialize(evt, new JsonSerializerOptions(JsonSerializerDefaults.Web)) });
            }
        }

        var services = new ServiceCollection().AddLogging().AddOutboxDispatcher(Database.ConnectionString);
        Erp.Core.Infrastructure.CoreInfrastructureRegistration.AddCoreInfrastructure(services, Database.ConnectionString,
            new Erp.Core.Infrastructure.Licensing.LicenseOptions(Development: true));
        services.AddFinanceInfrastructure(Database.ConnectionString);
        services.AddIntegrationEventHandler<FacturaEmisa, RegisterInvoices>();
        var dispatcher = services.BuildServiceProvider().GetRequiredService<OutboxDispatcher>();
        await dispatcher.RunOnceAsync(Ct);
        await dispatcher.RunOnceAsync(Ct);

        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM fin.OpenItem WHERE SourceDocumentType = 'Sales.Invoice' AND SourceDocumentId = @Id",
            new { Id = invoice.InvoiceId }));
        Assert.Equal((Database.CompanyId, 1000m, "4111"), await Query<(int, decimal, string)>(
            "SELECT CompanyId, OpenAmount, GlAccountCode FROM fin.OpenItem WHERE SourceDocumentType = 'Sales.Invoice' AND SourceDocumentId = @Id",
            new { Id = invoice.InvoiceId }));
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-A3")]
    public async Task A_receipt_settles_the_indicated_invoice_and_the_surplus_goes_fifo_or_stays_unallocated()
    {
        var partner = await NewPartner();
        var older = await Register(Sale(partner, 500m, Day, Day.AddDays(10)));
        var newer = await Register(Sale(partner, 1000m, Day.AddDays(5), Day.AddDays(40)));
        var payment = await Pay(partner, PartnerRole.Customer, 1200m, Day.AddDays(20), false, new SettlementTarget(newer, null));

        Assert.Equal((1200m, 0m), (payment.AllocatedAmount, payment.UnallocatedAmount));
        Assert.Equal((1000m, 0m), await Item(newer));
        Assert.Equal((500m, 300m), await Item(older));
        Assert.Contains(newer, payment.ClosedOpenItemIds);
        Assert.Equal((-1200m, 0m), await Item(payment.PaymentOpenItemId));

        // Mod 1 (doar factura indicata): surplusul ramane plata nealocata; o factura noua nu o mai consuma automat.
        var strict = await NewPartner();
        await Send(new SavePartnerFinanceProfile(strict, PartnerRole.Customer, AutoAllocationMode.IndicatedOnly, "0", 0, false, false, false,
            null, null, null));
        var invoice = await Register(Sale(strict, 100m, Day, Day.AddDays(10)));
        var paid = await Pay(strict, PartnerRole.Customer, 150m, Day.AddDays(1), false, new SettlementTarget(invoice, null));
        Assert.Equal((100m, 50m), (paid.AllocatedAmount, paid.UnallocatedAmount));
        Assert.Equal((-150m, -50m), await Item(paid.PaymentOpenItemId));

        // Avansul incasat inaintea facturii (mod 2): factura noua il consuma automat.
        var advance = await Pay(partner, PartnerRole.Customer, 700m, Day.AddDays(21));
        Assert.Equal(300m, advance.AllocatedAmount); // restul facturii vechi, FIFO
        var later = await Register(Sale(partner, 250m, Day.AddDays(25), Day.AddDays(55)));
        Assert.Equal((250m, 0m), await Item(later));
        Assert.Equal((-700m, -150m), await Item(advance.PaymentOpenItemId));

        var balance = Assert.Single(await Send(new GetPartnerBalance(partner, PartnerRole.Customer, Day.AddDays(30))));
        Assert.Equal((-150m, -150m), (balance.Balance, balance.UnallocatedPaymentsRon));
        Assert.Empty(await Send(new GetOpenItems(partner, PartnerRole.Supplier)));
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-A5")]
    public async Task The_open_amount_never_changes_sign_or_exceeds_the_item()
    {
        var partner = await NewPartner();
        var invoice = await Register(Sale(partner, 100m, Day, Day.AddDays(10)));
        var payment = await Pay(partner, PartnerRole.Customer, 300m, Day.AddDays(1), false, new SettlementTarget(invoice, null));
        var second = await Register(Sale(partner, 400m, Day.AddDays(2), Day.AddDays(12)));
        Assert.Equal((400m, 200m), await Item(second)); // restul de 200 al platii s-a dus FIFO pe factura noua

        var exceeds = await Assert.ThrowsAsync<ErpException>(() => Send(new AllocateManually(partner, PartnerRole.Customer,
            [new AllocationPairInput(second, payment.PaymentOpenItemId, "250")])));
        Assert.Equal("FIN_ALLOCATION_EXCEEDS_OPEN", exceeds.Code);
        var sides = await Assert.ThrowsAsync<ErpException>(() => Send(new AllocateManually(partner, PartnerRole.Customer,
            [new AllocationPairInput(payment.PaymentOpenItemId, second, "10")])));
        Assert.Equal("FIN_ALLOCATION_SIDES_INVALID", sides.Code);

        await using var connection = new SqlConnection(Database.ConnectionString);
        await Assert.ThrowsAsync<SqlException>(() => connection.ExecuteAsync("UPDATE fin.OpenItem SET OpenAmount = -10 WHERE Id = @Id", new { Id = second }));
        await Assert.ThrowsAsync<SqlException>(() => connection.ExecuteAsync("UPDATE fin.OpenItem SET OpenAmount = 500 WHERE Id = @Id", new { Id = second }));
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-A7")]
    [Trait("Criteriu", "02.02-F3-A6")]
    public async Task Vat_on_collection_paid_in_three_tranches_sums_to_the_invoice_vat_and_undo_reverses_it()
    {
        var partner = await NewPartner();
        var invoice = await Register(Sale(partner, 1190m, Day, Day.AddDays(30), vat: 190m, vatOnCollection: true));
        await Pay(partner, PartnerRole.Customer, 400m, Day.AddDays(1), false, new SettlementTarget(invoice, null));
        await Pay(partner, PartnerRole.Customer, 400m, Day.AddDays(2), false, new SettlementTarget(invoice, null));
        await Pay(partner, PartnerRole.Customer, 390m, Day.AddDays(3), false, new SettlementTarget(invoice, null));

        var entries = (await QueryAll<(decimal Base, decimal Vat)>(
            "SELECT BaseAmountRon, VatAmountRon FROM fin.VatCashEntry WHERE OpenItemId = @Id ORDER BY Id", new { Id = invoice })).ToList();
        Assert.Equal([63.87m, 63.87m, 62.26m], entries.Select(e => e.Vat));
        Assert.Equal((1000m, 190m), (entries.Sum(e => e.Base), entries.Sum(e => e.Vat)));
        Assert.Equal((byte)1, await Query<byte>("SELECT TOP 1 Side FROM fin.VatCashEntry WHERE OpenItemId = @Id", new { Id = invoice }));

        // Desfacerea ultimei alocari: restul revine, TVA-ul se inverseaza; intr-o perioada inchisa e refuzata.
        var last = await Query<long>("SELECT MAX(Id) FROM fin.Allocation WHERE DebitOpenItemId = @Id", new { Id = invoice });
        ClosedDays.Add(Day.AddDays(3));
        var closed = await Assert.ThrowsAsync<ErpException>(() => Send(new UndoAllocation(last, "Încasare greșită")));
        Assert.Equal(CoreErrorCodes.PeriodClosed, closed.Code);
        ClosedDays.Clear();

        await Send(new UndoAllocation(last, "Încasare greșită"));
        Assert.Equal((1190m, 390m), await Item(invoice));
        Assert.Equal(127.74m, await Query<decimal>("SELECT SUM(VatAmountRon) FROM fin.VatCashEntry WHERE OpenItemId = @Id", new { Id = invoice }));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM fin.VatCashEntry WHERE OpenItemId = @Id AND IsReversal = 1", new { Id = invoice }));
        var again = await Assert.ThrowsAsync<ErpException>(() => Send(new UndoAllocation(last, "a doua oară")));
        Assert.Equal("FIN_ALLOCATION_UNDO_NOT_ALLOWED", again.Code);

        // Plata redevine nealocata: alocarea manuala o pune inapoi si TVA-ul ramas se face exigibil.
        var payment = await Query<long>("SELECT CreditOpenItemId FROM fin.Allocation WHERE Id = @Id", new { Id = last });
        await Send(new AllocateManually(partner, PartnerRole.Customer, [new AllocationPairInput(invoice, payment, "390")]));
        Assert.Equal(190m, await Query<decimal>("SELECT SUM(VatAmountRon) FROM fin.VatCashEntry WHERE OpenItemId = @Id", new { Id = invoice }));
        Assert.Equal(1, await Query<int>("""
            SELECT COUNT(*) FROM core.Outbox
            WHERE EventType LIKE '%TvaLaIncasareExigibil' AND Payload LIKE @Item AND Payload LIKE '%"isReversal":true%' AND Payload LIKE '%"vatAmountRon":-62.26%'
            """, new { Item = $"%\"openItemId\":{invoice}[,}}]%" }));
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-A8")]
    public async Task Paying_a_supplier_invoice_missing_from_spv_needs_confirmation_or_is_blocked()
    {
        var supplier = await NewPartner();
        var invoice = await Register(Purchase(supplier, 500m, Day, EInvoiceStatus.NotReceivedFromSpv));
        var warning = await Assert.ThrowsAsync<ErpException>(() => Pay(supplier, PartnerRole.Supplier, 500m, Day.AddDays(1), false, new SettlementTarget(invoice, null)));
        Assert.Equal("FIN_OPEN_ITEM_NOT_IN_SPV_UNCONFIRMED", warning.Code);
        var confirmed = await Pay(supplier, PartnerRole.Supplier, 200m, Day.AddDays(1), true, new SettlementTarget(invoice, null));
        Assert.Equal(200m, confirmed.AllocatedAmount);
        Assert.Equal((-500m, -300m), await Item(invoice));

        // FIFO nu atinge factura neprimita in SPV: plata fara factura indicata ramane nealocata.
        var unallocated = await Pay(supplier, PartnerRole.Supplier, 100m, Day.AddDays(2));
        Assert.Equal(0m, unallocated.AllocatedAmount);

        // Furnizorul din afara Romaniei e scutit.
        var foreign = await NewPartner("DE", 2);
        var foreignInvoice = await Register(Purchase(foreign, 80m, Day, EInvoiceStatus.NotReceivedFromSpv));
        Assert.Equal(80m, (await Pay(foreign, PartnerRole.Supplier, 80m, Day.AddDays(1), false, new SettlementTarget(foreignInvoice, null))).AllocatedAmount);

        // R123 (N5.6, SP-24): scutirea e a furnizorului pastrat, in ambele sensuri.
        var (romanian, mergedIntoForeign) = (await NewPartner(), await NewPartner());
        var (german, mergedIntoRomanian) = (await NewPartner("DE", 2), await NewPartner("DE", 2));
        var nowExempt = await Register(Purchase(mergedIntoForeign, 60m, Day, EInvoiceStatus.NotReceivedFromSpv));
        var nowRequired = await Register(Purchase(mergedIntoRomanian, 70m, Day, EInvoiceStatus.NotReceivedFromSpv));
        await MergePartners(german, mergedIntoForeign);
        await MergePartners(romanian, mergedIntoRomanian);

        await using (var connection = new SqlConnection(Database.ConnectionString))
        {
            await connection.ExecuteAsync("INSERT INTO fin.CompanySetting (CompanyId, Code, Value, ModifiedBy) VALUES (@Company, 'Fin.Payment.RequireSpvInvoice', N'1', 1)",
                new { Company = Database.CompanyId });
        }

        try
        {
            var blocked = await Assert.ThrowsAsync<ErpException>(() => Pay(supplier, PartnerRole.Supplier, 100m, Day.AddDays(3), true, new SettlementTarget(invoice, null)));
            Assert.Equal("FIN_OPEN_ITEM_NOT_IN_SPV", blocked.Code);
            Assert.Equal(60m, (await Pay(german, PartnerRole.Supplier, 60m, Day.AddDays(3), false, new SettlementTarget(nowExempt, null))).AllocatedAmount);
            Assert.Equal("FIN_OPEN_ITEM_NOT_IN_SPV", (await Assert.ThrowsAsync<ErpException>(() => Pay(romanian, PartnerRole.Supplier, 70m, Day.AddDays(3), true,
                new SettlementTarget(nowRequired, null)))).Code);
        }
        finally
        {
            await using var connection = new SqlConnection(Database.ConnectionString);
            await connection.ExecuteAsync("DELETE FROM fin.CompanySetting WHERE CompanyId = @Company AND Code = 'Fin.Payment.RequireSpvInvoice'",
                new { Company = Database.CompanyId });
        }

        // Blocarea la plata a facturii (alt furnizor: plata nealocata de mai sus ar stinge factura noua prin FIFO).
        var blockedSupplier = await NewPartner();
        var other = await Register(Purchase(blockedSupplier, 90m, Day));
        var version = await Query<byte[]>("SELECT RowVersion FROM fin.OpenItem WHERE Id = @Id", new { Id = other });
        await Send(new SetOpenItemPaymentBlock(other, true, version));
        var block = await Assert.ThrowsAsync<ErpException>(() => Pay(blockedSupplier, PartnerRole.Supplier, 90m, Day.AddDays(4), true, new SettlementTarget(other, null)));
        Assert.Equal("FIN_OPEN_ITEM_BLOCKED_FOR_PAYMENT", block.Code);
    }

    /// <summary>R150: o plata existenta nu se aloca manual pe facturile unui furnizor blocat la plata (F3 4.2); nota de credit pe factura ramane permisa.</summary>
    [Fact]
    [Trait("Criteriu", "02.02-F3-4.3")]
    [Trait("Criteriu", "R150")]
    public async Task A_payment_is_not_allocated_manually_to_the_invoices_of_a_supplier_blocked_for_payment()
    {
        // Fara alocare automata, ca plata si facturile sa ramana deschise pana la alocarea manuala.
        var supplier = await NewPartner();
        var version = await Send(new SavePartnerFinanceProfile(supplier, PartnerRole.Supplier, AutoAllocationMode.None, "0", 0, false, false, false, null, null, null));
        var payment = (await Pay(supplier, PartnerRole.Supplier, 50m, Day)).PaymentOpenItemId;
        var invoice = await Register(Purchase(supplier, 90m, Day));
        var negative = await Register(Purchase(supplier, -30m, Day));
        Assert.Equal((50m, -90m, 30m), ((await Item(payment)).Open, (await Item(invoice)).Open, (await Item(negative)).Open));
        Task<AllocationsCreatedDto> Allocate(long debit, string amount) =>
            Send(new AllocateManually(supplier, PartnerRole.Supplier, [new AllocationPairInput(debit, invoice, amount)]));

        // Blocat in profilul firmei: plata nu se aloca, cu motivul din profil; factura negativa (nu e plata) se aloca.
        version = await Send(new SavePartnerFinanceProfile(supplier, PartnerRole.Supplier, AutoAllocationMode.None, "0", 0, false, false, true,
            "Litigiu comercial", null, version));
        var inCompany = await Assert.ThrowsAsync<ErpException>(() => Allocate(payment, "50"));
        Assert.Equal("FIN_OPEN_ITEM_BLOCKED_FOR_PAYMENT", inCompany.Code);
        Assert.Contains("Litigiu comercial", inCompany.Message, StringComparison.Ordinal);
        await Allocate(negative, "30");
        Assert.Equal((50m, -60m, 0m), ((await Item(payment)).Open, (await Item(invoice)).Open, (await Item(negative)).Open));

        // Deblocat in firma, blocat la plati pe fisa partenerului (masca 4): refuzat, cu motivul de pe fisa.
        await Send(new SavePartnerFinanceProfile(supplier, PartnerRole.Supplier, AutoAllocationMode.None, "0", 0, false, false, false, null, null, version));
        await BlockOnCard(supplier, 4);
        var onCard = await Assert.ThrowsAsync<ErpException>(() => Allocate(payment, "50"));
        Assert.Equal("FIN_OPEN_ITEM_BLOCKED_FOR_PAYMENT", onCard.Code);
        Assert.Contains("Litigiu (blocat pentru plăți pe fișa partenerului)", onCard.Message, StringComparison.Ordinal);
        Assert.Equal((50m, -60m), ((await Item(payment)).Open, (await Item(invoice)).Open));

        // Blocat numai la vanzare si achizitie (masca 3): platile nu sunt oprite, deci alocarea trece.
        await BlockOnCard(supplier, 3);
        await Allocate(payment, "50");
        Assert.Equal((0m, -10m), ((await Item(payment)).Open, (await Item(invoice)).Open));
    }

    /// <summary>
    /// R205: efectul comercial emis e instrument de plata, deci nu se emite si nu se aloca manual cat furnizorul e blocat la plata (F3 4.2);
    /// plata noua e refuzata cu motivul din profilul firmei, fara punct dublu.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.02-F3-4.2")]
    [Trait("Criteriu", "R205")]
    public async Task A_commercial_paper_is_not_issued_or_allocated_to_a_supplier_blocked_for_payment()
    {
        Permissions.Add(FinancePermissions.CommercialPaperManage);
        var supplier = await NewPartner();
        var version = await Send(new SavePartnerFinanceProfile(supplier, PartnerRole.Supplier, AutoAllocationMode.None, "0", 0, false, false, false, null, null, null));
        var invoice = await Register(Purchase(supplier, 90m, Day));
        Task<FinanceSaved> Paper(PaperDirection direction) => Send(new RegisterCommercialPaper(supplier, direction, PaperKind.PromissoryNote, Unique("BO"), "5500100",
            null, null, "40", "RON", Day, Day.AddDays(30), null, []));

        // Neblocat: efectul emis se inregistreaza si ramane deschis (partida de debit a furnizorului).
        var issued = await Paper(PaperDirection.Issued);
        var paperItem = await Query<long>("SELECT Id FROM fin.OpenItem WHERE SourceDocumentType = 'Finance.CommercialPaper' AND SourceDocumentId = @Id", new { issued.Id });
        Assert.Equal((40m, 40m), await Item(paperItem));
        Task<AllocationsCreatedDto> Allocate() =>
            Send(new AllocateManually(supplier, PartnerRole.Supplier, [new AllocationPairInput(paperItem, invoice, "40")]));

        // Blocat in profilul firmei (motiv terminat cu punct): efectul nou, alocarea efectului existent si plata noua sunt refuzate, cu motivul.
        version = await Send(new SavePartnerFinanceProfile(supplier, PartnerRole.Supplier, AutoAllocationMode.None, "0", 0, false, false, true,
            "Litigiu comercial.", null, version));
        foreach (var refused in new Func<Task>[] { () => Paper(PaperDirection.Issued), Allocate, () => Pay(supplier, PartnerRole.Supplier, 10m, Day) })
        {
            var error = await Assert.ThrowsAsync<ErpException>(refused);
            Assert.Equal("FIN_OPEN_ITEM_BLOCKED_FOR_PAYMENT", error.Code);
            Assert.Equal("Furnizorul este blocat la plată: Litigiu comercial.", error.Message);
        }

        Assert.Equal((40m, -90m), ((await Item(paperItem)).Open, (await Item(invoice)).Open));
        // PV-ul de compensare nu e plata: se valideaza si pentru furnizorul blocat (F3 4.4).
        Permissions.UnionWith([FinancePermissions.CompensationCreate, FinancePermissions.CompensationValidate]);
        var sale = await Register(Sale(supplier, 30m, Day, Day.AddDays(10)));
        var compensation = await Send(new SaveCompensation(null, Day.AddDays(5), CompensationKind.SamePartner, null, "RON", null,
            [new CompensationLineInput(sale, "30"), new CompensationLineInput(invoice, "-30")], null));
        await Send(new ValidateCompensation(compensation.Id, compensation.RowVersion));
        Assert.Equal((0m, -60m), ((await Item(sale)).Open, (await Item(invoice)).Open));
        // Efectul primit de la acelasi partener, ca client, nu e plata catre furnizor: trece.
        await Paper(PaperDirection.Received);

        // Deblocat in firma, blocat la plati pe fisa partenerului (masca 4): refuzat, cu motivul de pe fisa.
        await Send(new SavePartnerFinanceProfile(supplier, PartnerRole.Supplier, AutoAllocationMode.None, "0", 0, false, false, false, null, null, version));
        await BlockOnCard(supplier, 4);
        var onCard = await Assert.ThrowsAsync<ErpException>(() => Paper(PaperDirection.Issued));
        Assert.Equal("FIN_OPEN_ITEM_BLOCKED_FOR_PAYMENT", onCard.Code);
        Assert.Contains("Litigiu (blocat pentru plăți pe fișa partenerului)", onCard.Message, StringComparison.Ordinal);
        Assert.Equal("FIN_OPEN_ITEM_BLOCKED_FOR_PAYMENT", (await Assert.ThrowsAsync<ErpException>(Allocate)).Code);

        // Blocat numai la vanzare si achizitie (masca 3): platile nu sunt oprite, deci efectul se emite si se aloca.
        await BlockOnCard(supplier, 3);
        await Paper(PaperDirection.Issued);
        await Allocate();
        Assert.Equal((0m, -20m), ((await Item(paperItem)).Open, (await Item(invoice)).Open));
    }

    [Fact]
    [Trait("Criteriu", "02.01-N5.6")]
    public async Task A_payment_of_the_kept_partner_settles_the_invoice_of_the_merged_one_and_the_balance_is_on_the_effective_partner()
    {
        var kept = await NewPartner();
        var merged = await NewPartner();
        var chained = await NewPartner();
        var invoice = await Register(Sale(merged, 300m, Day, Day.AddDays(10)));
        var older = await Register(Sale(chained, 200m, Day, Day.AddDays(5)));
        // Lantul de unificari: chained -> merged -> kept.
        await Query<int>("""
            UPDATE core.Partner SET IsActive = 0, MergedIntoId = @Merged WHERE Id = @Chained;
            UPDATE core.Partner SET IsActive = 0, MergedIntoId = @Kept WHERE Id = @Merged;
            SELECT 1;
            """, new { Kept = kept, Merged = merged, Chained = chained });

        var before = Assert.Single(await Send(new GetPartnerBalance(kept, PartnerRole.Customer, Day.AddDays(1))));
        Assert.Equal(500m, before.Balance);
        var rows = (await Send(new GetPartnerBalances(Day.AddDays(1), PartnerRole.Customer, Search: await Query<string>("SELECT Code FROM core.Partner WHERE Id = @Id",
            new { Id = kept })))).Rows;
        Assert.Equal("500.00", Assert.Single(rows, r => r.PartnerId == kept).BalanceRon);

        // Incasarea pe pastrat inchide factura celui unit (indicata) si, FIFO, pe a celui unit prin lant.
        var paid = await Pay(kept, PartnerRole.Customer, 500m, Day.AddDays(2), false, new SettlementTarget(invoice, null));
        Assert.Equal((500m, 0m), (paid.AllocatedAmount, paid.UnallocatedAmount));
        Assert.Equal((300m, 0m), await Item(invoice));
        Assert.Equal((200m, 0m), await Item(older));
        Assert.Empty(await Send(new GetPartnerBalance(kept, PartnerRole.Customer, Day.AddDays(3))));
    }

    [Fact]
    [Trait("Criteriu", "02.01-N5.4")]
    public async Task Merging_partners_moves_the_missing_finance_profile_and_keeps_the_payment_block_of_the_merged_partner()
    {
        var kept = await NewPartner();
        var merged = await NewPartner();
        await Send(new SavePartnerFinanceProfile(kept, PartnerRole.Customer, AutoAllocationMode.IndicatedOnly, "0", 0, false, false, false, null, null, null));
        await Send(new SavePartnerFinanceProfile(merged, PartnerRole.Customer, AutoAllocationMode.None, "0", 0, false, false, true, "Litigiu deschis",
            null, null));
        await Send(new SavePartnerFinanceProfile(merged, PartnerRole.Supplier, AutoAllocationMode.None, "0", 0, false, false, false, null, null, null));
        // R99: in alta firma pastratul nu are profil, iar al celui unit trece cu blocarea lui.
        await Send(new SavePartnerFinanceProfile(merged, PartnerRole.Supplier, AutoAllocationMode.None, "0", 0, false, false, true, "Alta firma",
            null, null), companyId: Database.OtherCompanyId);

        for (var i = 0; i < 2; i++)
        {
            await InTransaction(async sp =>
            {
                await ActivatorUtilities.CreateInstance<MergePartnerFinance>(sp)
                    .HandleAsync(new PartenerUnificat(kept, merged) { CompanyId = Database.CompanyId, MergedBy = 1 }, Ct);
                return 0;
            });
        }

        // Blocarea trecuta pe pastrat nu mai ramane si pe cel unit (R159); setarile lui raman pe randul lui, pastratul le are pe ale sale.
        var profiles = await QueryList<(int PartnerId, byte Role, byte Mode, bool Blocked, string? Reason)>("""
            SELECT PartnerId, Role, AutoAllocationMode AS Mode, IsPaymentBlocked AS Blocked, BlockReason AS Reason
            FROM fin.PartnerFinanceProfile WHERE CompanyId = @CompanyId AND PartnerId IN (@Kept, @Merged) ORDER BY PartnerId, Role
            """, new { Database.CompanyId, Kept = kept, Merged = merged });
        Assert.Equal([(kept, (byte)1, (byte)1, true, "Litigiu deschis"), (kept, (byte)2, (byte)3, false, null), (merged, (byte)1, (byte)3, false, null)],
            profiles);
        Assert.Equal((kept, true, "Alta firma"), await Query<(int, bool, string)>(
            "SELECT PartnerId, IsPaymentBlocked, BlockReason FROM fin.PartnerFinanceProfile WHERE CompanyId = @OtherCompanyId AND PartnerId IN (@Kept, @Merged)",
            new { Database.OtherCompanyId, Kept = kept, Merged = merged }));
    }

    /// <summary>R151 (SQL-16c): unificarea cauta prin filtrul pe firme, deci randurile celorlalte firme trec si ele.</summary>
    [Fact]
    [Trait("Criteriu", "02.01-N5.4")]
    [Trait("Criteriu", "R151")]
    public async Task Merging_partners_moves_the_draft_cash_documents_and_payment_orders_of_every_company_and_leaves_the_validated_ones()
    {
        var (kept, merged) = (await NewPartner(), await NewPartner());
        foreach (var company in new[] { Database.CompanyId, Database.OtherCompanyId })
        {
            await Query<int>("""
                INSERT INTO fin.TreasuryAccount (CompanyId, Code, Name, Kind, CurrencyCode, GlAccountCode, CreatedBy)
                VALUES (@Company, @Code, N'Casa R151', 2, 'RON', '5311', 1);
                DECLARE @Account int = SCOPE_IDENTITY();
                INSERT INTO fin.CashDocument (CompanyId, TreasuryAccountId, Kind, DocumentDate, PartnerId, CurrencyCode, ExchangeRate, RateDate, TotalAmount,
                    TotalAmountRon, CreatedBy)
                VALUES (@Company, @Account, 1, @Day, @Partner, 'RON', 1, @Day, 10, 10, 1);
                INSERT INTO fin.PaymentOrder (CompanyId, TreasuryAccountId, Number, DocumentDate, RequestedExecutionDate, Origin, Purpose, PartnerId, BeneficiaryName,
                    BeneficiaryIban, CurrencyCode, Amount, Status, ValidatedBy, CreatedBy)
                VALUES (@Company, @Account, NULL, @Day, @Day, 1, 1, @Partner, N'Furnizor', 'RO49AAAA1B31007593840000', 'RON', 10, 1, NULL, 1),
                       (@Company, @Account, 151, @Day, @Day, 1, 1, @Partner, N'Furnizor', 'RO49AAAA1B31007593840000', 'RON', 10, 2, 1, 1);
                SELECT 1;
                """, new { Company = company, Code = Unique("CASA-"), Day, Partner = merged });
        }

        await MergePartners(kept, merged);

        foreach (var company in new[] { Database.CompanyId, Database.OtherCompanyId })
        {
            Assert.Equal(kept, await Query<int>("SELECT PartnerId FROM fin.CashDocument WHERE CompanyId = @company AND PartnerId IN (@kept, @merged)",
                new { company, kept, merged }));
            Assert.Equal([(kept, (byte)1), (merged, (byte)2)], await QueryList<(int, byte)>(
                "SELECT PartnerId, Status FROM fin.PaymentOrder WHERE CompanyId = @company AND PartnerId IN (@kept, @merged) ORDER BY Status", new { company, kept, merged }));
        }
    }

    /// <summary>R123 (N5.6, SP-24): listele si calculele pe partide dau o singura pozitie, pe partenerul pastrat, cu conditiile din profilul lui.</summary>
    [Fact]
    [Trait("Criteriu", "02.01-N5.6")]
    public async Task After_a_merge_confirmations_compensations_penalties_papers_and_imports_work_on_the_effective_partner()
    {
        Permissions.UnionWith([FinancePermissions.BalanceConfirmationManage, FinancePermissions.CompensationCreate, FinancePermissions.PenaltyCalculate,
            FinancePermissions.TreasuryConfigure, FinancePermissions.CommercialPaperManage]);
        Erp.Pdf.PdfSetup.Configure(null);
        await Send(new SaveReferenceRate(new DateOnly(2026, 1, 1), "6.75"));
        var (kept, merged) = (await NewPartner(), await NewPartner());
        await Query<int>("UPDATE core.Partner SET Name = N'Client Păstrat SRL', Email = N'pastrat@partener.ro' WHERE Id = @Id; SELECT 1", new { Id = kept });
        await Query<int>("UPDATE core.Partner SET Email = N'unit@partener.ro' WHERE Id = @Id; SELECT 1", new { Id = merged });
        var ofKept = await Register(Sale(kept, 100m, Day, Day.AddDays(5)));
        var ofMerged = await Register(Sale(merged, 400m, Day, Day.AddDays(5)));
        var payable = await Register(Purchase(merged, 250m, Day));
        // Confirmarea emisa inainte de unire ramane pe partenerul unit.
        var oldBatch = await Send(new GenerateBalanceConfirmations(Day.AddDays(1), PartnerRole.Customer, "0", [merged]));
        var series = Unique("CEC");
        await Send(new RegisterCommercialPaper(merged, PaperDirection.Received, PaperKind.Cheque, series, "1", null, null, "10", "RON", Day, Day.AddDays(60), null, []));
        await Query<int>("""
            INSERT INTO fin.OpenItem (CompanyId, PartnerId, Role, Kind, SourceModule, SourceDocumentType, SourceDocumentId, SourceLineKey, DocumentNo, DocumentDate,
                AccountingDate, DueDate, CurrencyCode, ExchangeRate, Amount, AmountRon, OpenAmount, OpenAmountRon, CarryingRate, ClosedAt, CreatedBy)
            VALUES (@Company, @Partner, 1, 1, 'Finance', 'Finance.OpeningBalance', @Partner, N'SI-R123', N'SI-R123', '2026-12-15', '2026-12-15', '2026-12-15', 'RON', 1,
                1, 1, 0, 0, 1, '2026-12-15', 1); SELECT 1;
            """, new { Company = Database.CompanyId, Partner = merged });
        await MergePartners(kept, merged);
        await Query<int>("UPDATE fin.PartnerFinanceProfile SET PenaltyRatePerDay = 1, CrossCurrencyRule = 3 WHERE CompanyId = @Company AND PartnerId = @Id AND Role = 1; SELECT 1",
            new { Company = Database.CompanyId, Id = kept });

        // Confirmarea de sold: una singura, cu totalul grupului (500 − CEC-ul de 10 nealocat), ceruta si numai prin cel unit; emailul e al pastratului.
        var confirmation = Assert.Single((await Send(new GetBalanceConfirmations(await Send(new GenerateBalanceConfirmations(Day.AddDays(1), PartnerRole.Customer, "0",
            [merged]))))).Items);
        Assert.Equal((kept, "Client Păstrat SRL", "490.00", "pastrat@partener.ro"), (confirmation.PartnerId, confirmation.PartnerName, confirmation.OurBalance,
            confirmation.Email));
        var old = Assert.Single((await Send(new GetBalanceConfirmations(oldBatch))).Items);
        Assert.Equal((merged, "pastrat@partener.ro"), (old.PartnerId, old.Email));

        // Compensarea: creantele si datoriile grupului, intr-un PV „acelasi partener”.
        var proposal = Assert.Single(await Send(new GetCompensationProposals()), p => p.PartnerId == kept || p.PartnerId == merged);
        Assert.Equal((kept, "Client Păstrat SRL", "250.00"), (proposal.PartnerId, proposal.PartnerName, proposal.Amount));
        Assert.True((await Send(new SaveCompensation(null, Day.AddDays(2), CompensationKind.SamePartner, null, "RON", null,
            [new CompensationLineInput(ofKept, "100"), new CompensationLineInput(ofMerged, "150"), new CompensationLineInput(payable, "-250")], null))).Id > 0);
        var stranger = await Register(Sale(await NewPartner(), 100m, Day, Day.AddDays(5)));
        Assert.Equal("FIN_ALLOCATION_PARTNER_MISMATCH", (await Assert.ThrowsAsync<ErpException>(() => Send(new SaveCompensation(null, Day.AddDays(2),
            CompensationKind.SamePartner, null, "RON", null, [new CompensationLineInput(stranger, "100"), new CompensationLineInput(payable, "-100")], null)))).Code);

        // Penalitatile: ambele facturi, pe pastrat, la rata din contractul lui (1%/zi, 10 zile).
        var penalties = await Send(new GetPenaltyCalculation((await Send(new CalculatePenalties(Day.AddDays(6), Day.AddDays(15), kept))).Id));
        Assert.Equal([(ofKept, kept, "10.00"), (ofMerged, kept, "40.00")], penalties.Lines.Select(l => (l.OpenItemId, l.PartnerId, l.PenaltyAmount)).OrderBy(l => l.OpenItemId));

        // Regula de curs incrucisat se citeste din profilul pastratului.
        var locked = await InTransaction(async sp =>
        {
            var session = sp.GetRequiredService<IDbSession>();
            using var grid = await session.Connection.QueryMultipleAsync("fin.usp_OpenItem_LockForAllocation", new { Database.CompanyId, Ids = $"[{ofMerged}]" },
                session.Transaction, commandType: System.Data.CommandType.StoredProcedure);
            return (byte?)(await grid.ReadSingleAsync()).CrossCurrencyRule;
        });
        Assert.Equal((byte)3, locked);

        // Acelasi instrument nu se inregistreaza a doua oara pe pastrat; partida initiala importata pe cel unit conteaza ca importata.
        Assert.Equal("FIN_COMMERCIAL_PAPER_DUPLICATE", (await Assert.ThrowsAsync<ErpException>(() => Send(new RegisterCommercialPaper(kept, PaperDirection.Received,
            PaperKind.Cheque, series, "1", null, null, "10", "RON", Day, Day.AddDays(60), null, [])))).Code);
        var codes = await QueryList<string>("SELECT Code FROM core.Partner WHERE Id IN (@Kept, @Merged) ORDER BY Id", new { Kept = kept, Merged = merged });
        (string, OpeningItemRow) Row(int number, string code, string document, decimal amount) => (code, new OpeningItemRow(number, 0, PartnerRole.Customer, OpenItemKind.OpeningBalance,
            document, document, new DateOnly(2026, 12, 15), new DateOnly(2026, 12, 15), "RON", 1m, amount, amount, 0m, false));
        var lookup = await InTransaction(sp => sp.GetRequiredService<IOpeningBalanceStore>().LookupAsync(Database.CompanyId,
            [Row(1, codes[0], "SI-R123", 1m), Row(2, codes[1], "SI-R123", 2m), Row(3, codes[1], "SI-NOU", 1m), Row(4, codes[0], "SI-R123", 2m)], Ct));
        Assert.Equal([(kept, kept, true), (merged, kept, true), (merged, kept, false), (kept, kept, false)],
            lookup.Rows.Values.OrderBy(r => r.RowNumber).Select(r => (r.PartnerId!.Value, r.EffectivePartnerId!.Value, r.AlreadyImported)));

        // O factura sosita dupa unire pe cel unit isi pastreaza partenerul, fara sa-i faca un profil nou (il are deja pe al pastratului).
        await Query<int>("DELETE FROM fin.PartnerFinanceProfile WHERE CompanyId = @Company AND PartnerId = @Id; SELECT 1", new { Company = Database.CompanyId, Id = merged });
        var late = await Register(Sale(merged, 70m, Day.AddDays(3), Day.AddDays(40)));
        Assert.Equal(merged, await Query<int>("SELECT PartnerId FROM fin.OpenItem WHERE Id = @Id", new { Id = late }));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fin.PartnerFinanceProfile WHERE PartnerId = @Id", new { Id = merged }));

        // Istoricul de plata al prognozei: incasarile celor doi sunt in istoricul pastratului, iar partida deschisa a celui unit se leaga de el.
        await Pay(kept, PartnerRole.Customer, 500m, Day.AddDays(8), false, new SettlementTarget(ofMerged, null), new SettlementTarget(ofKept, null));
        Assert.Equal([(kept, 2)], await QueryList<(int, int)>("""
            SET NOCOUNT ON;
            DECLARE @Out TABLE (Partners int);
            INSERT INTO @Out EXEC fin.usp_PartnerPaymentBehavior_Recalculate @CompanyId = @Company, @AsOf = @AsOf, @HistoryMonths = 12, @UserId = 1;
            SELECT PartnerId, SampleInvoices FROM fin.PartnerPaymentBehavior WHERE CompanyId = @Company AND PartnerId IN (@Kept, @Merged);
            """, new { Company = Database.CompanyId, AsOf = Day.AddDays(20).ToDateTime(TimeOnly.MinValue), Kept = kept, Merged = merged }));
        await using var connection = new SqlConnection(Database.ConnectionString);
        using var forecast = await connection.QueryMultipleAsync("fin.usp_CashFlow_ForecastInputs", new { Database.CompanyId,
            Start = Day.AddDays(20).ToDateTime(TimeOnly.MinValue), To = Day.AddDays(60).ToDateTime(TimeOnly.MinValue) },
            commandType: System.Data.CommandType.StoredProcedure);
        _ = await forecast.ReadAsync();
        Assert.Equal(kept, (int)Assert.Single(await forecast.ReadAsync(), i => (long)i.OpenItemId == late).PartnerId);
        for (var i = 0; i < 4; i++)
        {
            _ = await forecast.ReadAsync();
        }

        Assert.Contains(await forecast.ReadAsync(), h => (int?)h.PartnerId == kept);
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-A4")]
    public async Task Two_simultaneous_payments_cannot_settle_an_invoice_beyond_its_value()
    {
        var partner = await NewPartner();
        await Send(new SavePartnerFinanceProfile(partner, PartnerRole.Customer, AutoAllocationMode.IndicatedOnly, "0", 0, false, false, false,
            null, null, null));
        var invoice = await Register(Sale(partner, 1000m, Day, Day.AddDays(10)));

        var results = await Task.WhenAll(
            Pay(partner, PartnerRole.Customer, 800m, Day.AddDays(1), false, new SettlementTarget(invoice, null)),
            Pay(partner, PartnerRole.Customer, 800m, Day.AddDays(1), false, new SettlementTarget(invoice, null)));

        Assert.Equal(1000m, results.Sum(r => r.AllocatedAmount));
        Assert.Equal(600m, results.Sum(r => r.UnallocatedAmount));
        Assert.Equal((1000m, 0m), await Item(invoice));
        Assert.Equal(1000m, await Query<decimal>("SELECT SUM(DebitAmount) FROM fin.Allocation WHERE DebitOpenItemId = @Id AND Status = 1", new { Id = invoice }));
    }

    [Fact]
    public async Task A_credit_note_settles_the_reversed_invoice_and_a_reversed_payment_reopens_its_invoices()
    {
        var partner = await NewPartner();
        var original = Sale(partner, 600m, Day, Day.AddDays(30));
        var invoice = await Register(original);
        var credit = await Register(Sale(partner, -200m, Day.AddDays(1), Day.AddDays(1), reversedId: original.InvoiceId));
        Assert.Equal((600m, 400m), await Item(invoice));
        Assert.Equal((-200m, 0m), await Item(credit));
        Assert.Equal((byte)4, await Query<byte>("SELECT Source FROM fin.Allocation WHERE CreditOpenItemId = @Id", new { Id = credit }));

        var payment = await Pay(partner, PartnerRole.Customer, 400m, Day.AddDays(2), false, new SettlementTarget(invoice, null));
        Assert.Equal((600m, 0m), await Item(invoice));
        var source = await Query<long>("SELECT SourceDocumentId FROM fin.OpenItem WHERE Id = @Id", new { Id = payment.PaymentOpenItemId });

        await InTransaction(async sp =>
        {
            await sp.GetRequiredService<ISettlementService>().ReversePaymentAsync(Database.CompanyId, "Finance.CashDocument", source, null, Day.AddDays(5), Ct);
            return true;
        });
        Assert.Equal((600m, 400m), await Item(invoice));
        Assert.Equal((-400m, 0m), await Item(payment.PaymentOpenItemId));
        Assert.Equal(0m, await Query<decimal>("SELECT SUM(OpenAmount) FROM fin.OpenItem WHERE SourceDocumentType = 'Finance.CashDocument' AND SourceDocumentId = @Id",
            new { Id = source }));
        Assert.Equal(1, await Query<int>("""
            SELECT COUNT(*) FROM core.Outbox
            WHERE EventType LIKE '%FacturaAchitata' AND Payload LIKE @Document AND Payload LIKE '%"isReopened":true%'
            """, new { Document = $"%\"sourceDocumentId\":{original.InvoiceId}[,}}]%" }));

        // Soldul la o data trecuta refacut din alocari: inainte de plata, factura avea 400 rest.
        Assert.Equal(400m, Assert.Single(await Send(new GetPartnerBalance(partner, PartnerRole.Customer, Day.AddDays(1)))).Balance);
        // A doua stornare nu mai face nimic.
        await InTransaction(async sp =>
        {
            await sp.GetRequiredService<ISettlementService>().ReversePaymentAsync(Database.CompanyId, "Finance.CashDocument", source, null, Day.AddDays(6), Ct);
            return true;
        });
        Assert.Equal(2, await Query<int>("SELECT COUNT(*) FROM fin.OpenItem WHERE SourceDocumentType = 'Finance.CashDocument' AND SourceDocumentId = @Id",
            new { Id = source }));
    }

    /// <summary>Ce a scris in audit ultima comanda cu actiunea data.</summary>
    private Task<string> Audited(string action, long? id = null) => Query<string>("""
        SELECT TOP (1) Changes FROM core.AuditEntry WHERE Action = @Action AND (@Id IS NULL OR EntityId = CAST(@Id AS nvarchar(20))) ORDER BY Id DESC
        """, new { Action = action, Id = id });

    /// <summary>R245, nota R-UI-16: refuzul numeste factura cu numarul ei, nu cu identificatorul partidei; a altui partener ramane nenumita.</summary>
    [Fact]
    [Trait("Criteriu", "02.02-F3-4.2")]
    public async Task A_refused_invoice_is_named_by_its_number_and_never_by_the_open_item_id()
    {
        var partner = await NewPartner();
        var closed = await Register(Purchase(partner, 100m, Day));
        await Pay(partner, PartnerRole.Supplier, 100m, Day.AddDays(1), false, new SettlementTarget(closed, null));
        var credit = await Register(Purchase(partner, -40m, Day));
        var foreign = await Register(Purchase(await NewPartner(), 70m, Day));
        async Task<string> Refused(long target)
        {
            var refused = await Assert.ThrowsAsync<ErpValidationException>(() => Pay(partner, PartnerRole.Supplier, 10m, Day.AddDays(2), false, new SettlementTarget(target, null)));
            return Assert.Single(refused.Errors["targets"]);
        }

        foreach (var target in new[] { closed, credit })
        {
            var number = await Query<string>("SELECT DocumentNo FROM fin.OpenItem WHERE Id = @Id", new { Id = target });
            Assert.StartsWith($"Factura {number} nu mai are rest de plată", await Refused(target), StringComparison.Ordinal);
        }

        // Factura altui partener si cea a partenerului ca client, la o plata catre furnizor.
        var otherRole = await Register(Sale(partner, 60m, Day, Day.AddDays(10)));
        foreach (var target in new[] { foreign, otherRole })
        {
            Assert.Equal("O factură aleasă nu este între facturile partenerului pentru acest fel de plată. Alegeți din nou factura.", await Refused(target));
        }
    }

    /// <summary>R261: suma alocata din partidele mai multor documente, in moneda partidei, oricare ar fi valoarea in lei de dupa reevaluare.</summary>
    [Fact]
    [Trait("Criteriu", "02.03-V5-3.1")]
    public async Task The_allocated_amounts_of_several_documents_are_in_the_currency_of_the_item()
    {
        var company = Database.FxCompanyId;
        var partner = await NewPartner();
        FacturaEmisa Euro(decimal total) => Sale(partner, total, new DateOnly(2024, 5, 10), new DateOnly(2024, 6, 10)) with
        {
            CurrencyCode = "EUR", ExchangeRate = 4.90m, TotalAmountRon = total * 4.90m, CompanyId = company,
        };
        var (paid, unpaid) = (Euro(1000m), Euro(300m));
        var item = await Register(paid);
        await Register(unpaid);
        // Ca dupa reevaluarea lunii, la 5,00: 980 EUR sting 4.900 lei, cat toata factura la cursul ei.
        await Query<int>("UPDATE fin.OpenItem SET CarryingRate = 5.00, OpenAmountRon = 5000 WHERE Id = @item; SELECT @@ROWCOUNT;", new { item });
        await InTransaction(sp => sp.GetRequiredService<ISettlementService>().RegisterPaymentAsync(new PaymentSettlementRequest(company, partner, PartnerRole.Customer,
            "Finance.CashDocument", Interlocked.Increment(ref paymentSequence), "", "FX-R261", new DateOnly(2024, 6, 5), "EUR", 5.00m, 980m, 4900m, false,
            [new SettlementTarget(item, null)], false), Ct), company);

        long[] documents = [paid.InvoiceId, unpaid.InvoiceId, long.MaxValue];
        Task<IReadOnlyDictionary<long, decimal>> Allocated(int companyId, string type) => InTransaction(sp => sp.GetRequiredService<IOpenItemAllocationQuery>()
            .GetAllocatedAmountsAsync(companyId, type, documents, Ct), companyId);
        Assert.Equal([(paid.InvoiceId, 980m), (unpaid.InvoiceId, 0m)],
            (await Allocated(company, FacturaEmisa.DocumentType)).OrderByDescending(a => a.Value).Select(a => (a.Key, a.Value)));
        // Alta firma si alt tip de document, cu aceiasi identificatori: nimic.
        Assert.Empty(await Allocated(Database.CompanyId, FacturaEmisa.DocumentType));
        Assert.Empty(await Allocated(company, "Finance.OpeningBalance"));
    }

    /// <summary>R261: suma alocata se citeste la fiecare mesaj de incasare, deci partidele se cauta dupa tip si document, nu prin toate partidele tipului.</summary>
    [Fact]
    [Trait("Regula", "SP-09")]
    public async Task The_allocated_amounts_are_read_without_converting_the_document_type_of_the_items()
    {
        await InTransaction(async sp =>
        {
            var allocations = sp.GetRequiredService<IOpenItemAllocationQuery>();
            await allocations.GetAllocatedAmountAsync(Database.CompanyId, FacturaEmisa.DocumentType, 1, Ct);
            return await allocations.GetAllocatedAmountsAsync(Database.CompanyId, FacturaEmisa.DocumentType, [1, 2], Ct);
        });
        // Intai planurile bazei testului, dupa dbid, apoi textul si continutul lor: ale unei baze straine, stearsa atunci de alta clasa, nu se pot citi
        // (952, „is in transition”), iar conditia pe text din acelasi SELECT s-ar aplica pe planurile tuturor bazelor.
        var plans = await QueryList<(string Text, string Plan)>("""
            SET NOCOUNT ON;
            DECLARE @Own TABLE (Handle varbinary(64) NOT NULL PRIMARY KEY);
            INSERT INTO @Own (Handle)
            SELECT c.plan_handle
            FROM sys.dm_exec_cached_plans AS c CROSS APPLY sys.dm_exec_plan_attributes(c.plan_handle) AS a
            WHERE a.attribute = 'dbid' AND CONVERT(int, a.value) = DB_ID();
            SELECT t.text, CONVERT(nvarchar(max), p.query_plan)
            FROM @Own AS o CROSS APPLY sys.dm_exec_sql_text(o.Handle) AS t CROSS APPLY sys.dm_exec_query_plan(o.Handle) AS p
            WHERE t.text LIKE N'%ABS(%Amount) - ABS(%OpenAmount)%fin.OpenItem%@sourceDocumentType %' AND t.text NOT LIKE N'%dm_exec%';
            """);
        Assert.Equal(2, plans.Select(p => p.Text).Distinct().Count());
        Assert.All(plans, p => Assert.DoesNotContain("CONVERT_IMPLICIT(nvarchar", p.Plan, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_disputed_invoice_is_skipped_by_fifo_and_needs_confirmation_when_allocated_manually()
    {
        var partner = await NewPartner();
        var disputed = await Register(Sale(partner, 300m, Day, Day.AddDays(5)));
        var version = await Query<byte[]>("SELECT RowVersion FROM fin.OpenItem WHERE Id = @Id", new { Id = disputed });
        await Send(new SetOpenItemDispute(disputed, true, "Marfă neconformă", version));
        var payment = await Pay(partner, PartnerRole.Customer, 300m, Day.AddDays(1));
        Assert.Equal(0m, payment.AllocatedAmount);

        var unconfirmed = await Assert.ThrowsAsync<ErpException>(() => Send(new AllocateManually(partner, PartnerRole.Customer,
            [new AllocationPairInput(disputed, payment.PaymentOpenItemId, "300")])));
        Assert.Equal("FIN_OPEN_ITEM_DISPUTED_UNCONFIRMED", unconfirmed.Code);
        await Send(new AllocateManually(partner, PartnerRole.Customer, [new AllocationPairInput(disputed, payment.PaymentOpenItemId, "300")], true));
        Assert.Equal((300m, 0m), await Item(disputed));
        // Confirmarea intra in audit, cu factura si avertizarea ei (F3 4.2).
        var changes = await Audited("Fin.Allocation.Create");
        Assert.Contains("FIN_OPEN_ITEM_DISPUTED_UNCONFIRMED", changes, StringComparison.Ordinal);
        Assert.Contains(await Query<string>("SELECT DocumentNo FROM fin.OpenItem WHERE Id = @Id", new { Id = disputed }), changes, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_balance_list_shows_overdue_aging_and_unallocated_payments_and_the_sheet_lists_documents_and_allocations()
    {
        var partner = await NewPartner();
        var overdue = await Register(Sale(partner, 1000m, Day, Day.AddDays(10)));
        await Register(Sale(partner, 400m, Day.AddDays(30), Day.AddDays(60)));
        var payment = await Pay(partner, PartnerRole.Customer, 250m, Day.AddDays(35), false, new SettlementTarget(overdue, null));
        var advance = await Pay(partner, PartnerRole.Customer, 90m, Day.AddDays(36));
        Assert.Equal(90m, advance.AllocatedAmount); // FIFO pe restul facturii restante
        await Register(Purchase(partner, 300m, Day.AddDays(5)));

        var asOf = Day.AddDays(45); // prima factura e restanta de 35 de zile
        var list = await Send(new GetPartnerBalances(asOf, Search: (await Query<string>("SELECT Code FROM core.Partner WHERE Id = @Id", new { Id = partner }))));
        var customer = Assert.Single(list.Rows, r => r.PartnerId == partner && r.Role == PartnerRole.Customer);
        Assert.Equal(("1060.00", "660.00", "400.00", "660.00", 35, true), (customer.BalanceRon, customer.OverdueRon, customer.CurrentRon, customer.Days60Ron,
            customer.MaxOverdueDays, customer.HasOtherRole));
        Assert.Equal("-300.00", Assert.Single(list.Rows, r => r.PartnerId == partner && r.Role == PartnerRole.Supplier).BalanceRon);
        Assert.Contains((await Send(new GetPartnerBalances(asOf, PartnerRole.Customer, OnlyOverdue: true))).Rows, r => r.PartnerId == partner);
        Assert.DoesNotContain((await Send(new GetPartnerBalances(asOf, OnlyUnallocated: true))).Rows, r => r.PartnerId == partner);
        Assert.True(decimal.Parse(list.Totals.ReceivablesRon, System.Globalization.CultureInfo.InvariantCulture) >= 1060m);

        // La o data dinaintea platii, toata prima factura era restanta.
        var before = await Send(new GetPartnerBalances(Day.AddDays(20), PartnerRole.Customer));
        Assert.Equal("1000.00", Assert.Single(before.Rows, r => r.PartnerId == partner).OverdueRon);

        var documents = await Send(new GetOpenItems(partner, PartnerRole.Customer, OnlyOpen: false));
        Assert.Equal(4, documents.Count);
        Assert.Contains(documents, d => d.OpenItemId == payment.PaymentOpenItemId && d.ClosedAt == Day.AddDays(35));
        var allocations = await Send(new GetPartnerAllocations(partner));
        Assert.Equal(2, allocations.Count);
        Assert.All(allocations, a => Assert.Equal(overdue, a.DebitOpenItemId));
        Assert.Equal(("90.00", AllocationSource.AutomaticOnPayment), (allocations[0].Amount, allocations[0].Source));
    }

    [Fact]
    public async Task The_due_schedule_groups_receivables_and_payables_by_day_with_installments_and_overdue()
    {
        var partner = await NewPartner();
        var from = new DateOnly(2027, 3, 1);
        var installments = Sale(partner, 1000m, from.AddDays(-20), from.AddDays(2)) with
        {
            DueDates = [new InvoiceDueDate(from.AddDays(-5), 400m), new InvoiceDueDate(from.AddDays(2), 600m)],
        };
        var invoice = await Register(installments);
        var supplierInvoice = await Register(Purchase(partner, 300m, from.AddDays(-28))); // scadenta from + 2
        await Pay(partner, PartnerRole.Customer, 100m, from.AddDays(-1), false, new SettlementTarget(invoice, null));

        var schedule = await Send(new GetDueSchedule(from, from.AddDays(6)));
        var overdue = Assert.Single(schedule.Days, d => d.Day is null);
        Assert.True(overdue.ReceivableCount >= 1);
        var day = Assert.Single(schedule.Days, d => d.Day == from.AddDays(2));
        Assert.True(day.ReceivableCount >= 1 && day.PayableCount >= 1);

        var dayItems = await Send(new GetDueItems(PartnerRole.Customer, from.AddDays(2)));
        Assert.Equal("600.00", Assert.Single(dayItems, i => i.OpenItemId == invoice).OpenAmount);
        var late = await Send(new GetDueItems(PartnerRole.Customer, from, Overdue: true));
        Assert.Equal("300.00", Assert.Single(late, i => i.OpenItemId == invoice).OpenAmount); // prima rata, dupa plata de 100
        var payables = await Send(new GetDueItems(PartnerRole.Supplier, from.AddDays(2)));
        Assert.Equal(("300.00", false), (Assert.Single(payables, i => i.OpenItemId == supplierInvoice).OpenAmount, payables[0].IsBlockedForPayment));

        var export = await Send(new ExportDueSchedule(from, from.AddDays(6)));
        Assert.EndsWith(".xlsx", export.FileName);
        Assert.NotEmpty(export.Content);

        var tooLong = await Assert.ThrowsAsync<ErpValidationException>(() => Send(new GetDueSchedule(from, from.AddDays(200))));
        Assert.Contains("to", tooLong.Errors.Keys);
    }

    /// <summary>
    /// R254: o factura in trei rate, cu prima platita tarziu si a doua numai in parte. Restanta, vechimea, penalitatile si istoricul de plata se socotesc pe
    /// fiecare rata, nu pe toata factura de la prima scadenta.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.02-F3-A11")]
    public async Task Overdue_aging_penalties_and_payment_history_are_counted_per_instalment()
    {
        Permissions.UnionWith([FinancePermissions.PenaltyCalculate]);
        var partner = await NewPartner();
        var invoice = await Register(Sale(partner, 900m, Day, Day.AddDays(10)) with
        {
            DueDates = [new InvoiceDueDate(Day.AddDays(10), 300m), new InvoiceDueDate(Day.AddDays(20), 300m), new InvoiceDueDate(Day.AddDays(60), 300m)],
        });
        await Pay(partner, PartnerRole.Customer, 100m, Day.AddDays(15), false, new SettlementTarget(invoice, null));
        await Pay(partner, PartnerRole.Customer, 350m, Day.AddDays(25), false, new SettlementTarget(invoice, null));

        // La +30: 150 din rata a doua, de 10 zile; a treia e in termen. La +12, inainte de plati, numai prima rata e restanta.
        var balance = Assert.Single(await Send(new GetPartnerBalance(partner, PartnerRole.Customer, Day.AddDays(30))));
        Assert.Equal((450m, 450m, 150m, 10), (balance.Balance, balance.BalanceRon, balance.OverdueRon, balance.MaxOverdueDays));
        var early = Assert.Single(await Send(new GetPartnerBalance(partner, PartnerRole.Customer, Day.AddDays(12))));
        Assert.Equal((900m, 300m, 2), (early.BalanceRon, early.OverdueRon, early.MaxOverdueDays));
        var code = await Query<string>("SELECT Code FROM core.Partner WHERE Id = @Id", new { Id = partner });
        var aged = Assert.Single((await Send(new GetPartnerBalances(Day.AddDays(55), PartnerRole.Customer, Search: code))).Rows, r => r.PartnerId == partner);
        Assert.Equal(("450.00", "150.00", "300.00", "0.00", "150.00", "0.00", 35),
            (aged.BalanceRon, aged.OverdueRon, aged.CurrentRon, aged.Days30Ron, aged.Days60Ron, aged.Over60Ron, aged.MaxOverdueDays));

        // Fisa partenerului: intarzierea se numara de la rata a doua, prima e achitata.
        var row = Assert.Single(await Send(new GetOpenItems(partner, PartnerRole.Customer)), i => i.OpenItemId == invoice);
        Assert.Equal((Day.AddDays(10), Day.AddDays(20)), (row.DueDate, row.NextDueDate));

        // Penalitatile (1% pe zi): fiecare rata din ziua de dupa scadenta ei, cu platile care o sting; suma fixa de 40 EUR, o data pe factura.
        await Query<int>("UPDATE fin.PartnerFinanceProfile SET PenaltyRatePerDay = 1, ApplyFixedRecoveryCost = 1 WHERE CompanyId = @Company AND PartnerId = @Id AND Role = 1; SELECT 1",
            new { Company = Database.CompanyId, Id = partner });
        var id = (await Send(new CalculatePenalties(Day.AddDays(1), Day.AddDays(30), partner))).Id;
        var first = await Send(new GetPenaltyCalculation(id));
        Assert.Equal(
            [(Day.AddDays(10), Day.AddDays(11), 5, "300.00", "15.00"), (Day.AddDays(10), Day.AddDays(16), 10, "200.00", "20.00"),
                (Day.AddDays(20), Day.AddDays(21), 5, "300.00", "15.00"), (Day.AddDays(20), Day.AddDays(26), 5, "150.00", "7.50")],
            first.Lines.Where(l => l.Kind == PenaltyLineKind.Interval).Select(l => (l.DueDate, l.FromDate!.Value, l.Days, l.BaseAmount, l.PenaltyAmount)));
        Assert.Single(first.Lines, l => l.Kind == PenaltyLineKind.FixedRecoveryCost);

        // Zilele calculate nu se cer a doua oara; rata a treia intra numai dupa scadenta ei.
        async Task<List<(DateOnly, DateOnly, int, string)>> Next()
        {
            var next = await Send(new CalculatePenalties(Day.AddDays(1), Day.AddDays(62), partner));
            var lines = (await Send(new GetPenaltyCalculation(next.Id))).Lines.Select(l => (l.DueDate, l.FromDate!.Value, l.Days, l.PenaltyAmount)).ToList();
            await Query<int>("DELETE FROM fin.PenaltyCalculationLine WHERE CalculationId = @Id; DELETE FROM fin.PenaltyCalculation WHERE Id = @Id; SELECT 1", new { next.Id });
            return lines;
        }

        List<(DateOnly, DateOnly, int, string)> expected = [(Day.AddDays(20), Day.AddDays(31), 32, "48.00"), (Day.AddDays(60), Day.AddDays(61), 2, "6.00")];
        Assert.Equal(expected, await Next());

        // Fara liniile ratei a doua (scoase din ciorna), ea se calculeaza de la scadenta ei: zilele si sumele calculate pe prima rata nu o ating. Cu plafonul la
        // debit, fiecare rata are plafonul ei (10% pe zi: 150 + 555 taiat la 150).
        Task SetTerms(decimal rate, bool cap) => Query<int>("UPDATE fin.PartnerFinanceProfile SET PenaltyRatePerDay = @Rate, PenaltyCapAtPrincipal = @Cap "
            + "WHERE CompanyId = @Company AND PartnerId = @Id AND Role = 1; SELECT 1", new { Rate = rate, Cap = cap, Company = Database.CompanyId, Id = partner });
        await Query<int>("DELETE FROM fin.PenaltyCalculationLine WHERE CalculationId = @Id AND DueDate = @Second; SELECT 1", new { Id = id, Second = Day.AddDays(20) });
        await SetTerms(10m, true);
        Assert.Equal([(Day.AddDays(20), Day.AddDays(21), 5, "150.00"), (Day.AddDays(20), Day.AddDays(26), 37, "150.00"), (Day.AddDays(60), Day.AddDays(61), 2, "60.00")],
            await Next());
        await SetTerms(1m, false);

        // Un calcul dinainte de R254 a socotit toata factura de la prima scadenta: zilele lui raman calculate pentru toate ratele, si cand baza lui, micsorata de
        // plati, nu mai trece de valoarea primei rate (300 si 200 aici).
        await Query<int>("DELETE FROM fin.PenaltyCalculationLine WHERE CalculationId = @Id AND DueDate <> @First; "
            + "UPDATE fin.PenaltyCalculationLine SET IsInstalment = 0, ToDate = CASE WHEN Kind = 1 THEN @Through END WHERE CalculationId = @Id; SELECT 1",
            new { Id = id, First = Day.AddDays(10), Through = Day.AddDays(30) });
        Assert.Equal(expected, await Next());

        // Ce a cerut el scade si din plafonul facturii: 700 din 900 deja ceruti lasa 200 pentru toate ratele (a doua ar cere 480, a treia 60).
        await Query<int>("UPDATE fin.PenaltyCalculationLine SET PenaltyAmount = 350 WHERE CalculationId = @Id AND Kind = 1; SELECT 1", new { Id = id });
        await SetTerms(10m, true);
        Assert.Equal([(Day.AddDays(20), Day.AddDays(31), 32, "200.00")], await Next());

        // Istoricul: 100 la 5 zile, 200 la 15 zile (prima rata) si 150 la 5 zile (a doua).
        Assert.Equal((1, 450m, 9.44m), await Query<(int, decimal, decimal)>("""
            SET NOCOUNT ON;
            DECLARE @Out TABLE (Partners int);
            INSERT INTO @Out EXEC fin.usp_PartnerPaymentBehavior_Recalculate @CompanyId = @Company, @AsOf = @AsOf, @HistoryMonths = 12, @UserId = 1;
            SELECT SampleInvoices, SampleAmountRon, AvgDaysLate FROM fin.PartnerPaymentBehavior WHERE CompanyId = @Company AND PartnerId = @Id;
            """, new { Company = Database.CompanyId, AsOf = Day.AddDays(40).ToDateTime(TimeOnly.MinValue), Id = partner }));
    }

    /// <summary>R254: leii partilor unei alocari se impart fara eroare si cand suma nu incape in tipurile inguste ale impartirii.</summary>
    [Fact]
    public async Task The_payment_history_handles_amounts_beyond_the_narrow_division_types()
    {
        var partner = await NewPartner();
        var invoice = await Register(Sale(partner, 3_000_000_000_000m, Day, Day.AddDays(10)) with
        {
            DueDates = [new InvoiceDueDate(Day.AddDays(10), 1_500_000_000_000m), new InvoiceDueDate(Day.AddDays(20), 1_500_000_000_000m)],
        });
        await Pay(partner, PartnerRole.Customer, 3_000_000_000_000m, Day.AddDays(25), false, new SettlementTarget(invoice, null));
        Assert.Equal((3_000_000_000_000m, 10m), await Query<(decimal, decimal)>("""
            SET NOCOUNT ON;
            DECLARE @Out TABLE (Partners int);
            INSERT INTO @Out EXEC fin.usp_PartnerPaymentBehavior_Recalculate @CompanyId = @Company, @AsOf = @AsOf, @HistoryMonths = 12, @UserId = 1;
            SELECT SampleAmountRon, AvgDaysLate FROM fin.PartnerPaymentBehavior WHERE CompanyId = @Company AND PartnerId = @Id;
            """, new { Company = Database.CompanyId, AsOf = Day.AddDays(40).ToDateTime(TimeOnly.MinValue), Id = partner }));
    }

    /// <summary>R254: in expunerea valutara, factura in rate apare cu fiecare rata ramasa, la scadenta ei, iar leii randurilor dau exact valoarea contabila.</summary>
    [Fact]
    public async Task The_currency_exposure_lists_each_open_instalment_with_its_due_date()
    {
        var partner = await NewPartner();
        var sale = Sale(partner, 100.03m, Day, Day.AddDays(10)) with
        {
            CurrencyCode = "EUR", ExchangeRate = 4.9777m, TotalAmountRon = 497.92m,
            DueDates = [new InvoiceDueDate(Day.AddDays(10), 33.35m), new InvoiceDueDate(Day.AddDays(20), 33.34m), new InvoiceDueDate(Day.AddDays(30), 33.34m)],
        };
        var invoice = await Register(sale);
        var number = await Query<string>("SELECT DocumentNo FROM fin.OpenItem WHERE Id = @Id", new { Id = invoice });
        await using var connection = new SqlConnection(Database.ConnectionString);
        var rows = (await connection.QueryAsync<(byte Category, string Currency, string Name, string Description, DateOnly? DueDate, decimal Amount, decimal Ron)>(
            "fin.usp_FxExposure_Report", new { Database.CompanyId, AsOf = Day.ToDateTime(TimeOnly.MinValue) }, commandType: System.Data.CommandType.StoredProcedure))
            .Where(r => r.Description == number).OrderBy(r => r.DueDate).ToList();
        Assert.Equal([(Day.AddDays(10), 33.35m), (Day.AddDays(20), 33.34m), (Day.AddDays(30), 33.34m)], rows.Select(r => (r.DueDate!.Value, r.Amount)));
        Assert.Equal(497.92m, rows.Sum(r => r.Ron));
        Assert.All(rows, r => Assert.InRange(r.Ron, 165.95m, 166.01m));
    }

    [Fact]
    public async Task A_small_difference_is_written_off_under_the_threshold_with_vat_on_collection_and_needs_the_right_above_it()
    {
        Permissions.Add(FinancePermissions.WriteOffCreate);
        var partner = await NewPartner();
        var invoice = await Register(Sale(partner, 1190m, Day, Day.AddDays(30), vat: 190m, vatOnCollection: true));
        await Pay(partner, PartnerRole.Customer, 1186.50m, Day.AddDays(1), false, new SettlementTarget(invoice, null));
        Assert.Equal((1190m, 3.50m), await Item(invoice));

        var ids = await Send(new CreateWriteOffs([new WriteOffInput(invoice, null)], WriteOffReason.FeeWithheldByPartner, "Comision bancar reținut"));
        Assert.Equal((1190m, 0m), await Item(invoice));
        Assert.Equal(190m, await Query<decimal>("SELECT SUM(VatAmountRon) FROM fin.VatCashEntry WHERE OpenItemId = @Id", new { Id = invoice }));
        Assert.Equal((byte)6, await Query<byte>("SELECT Source FROM fin.Allocation WHERE WriteOffId = @Id", new { Id = Assert.Single(ids) }));
        Assert.Equal((-3.50m, 0m, (byte)9), await Query<(decimal, decimal, byte)>(
            "SELECT o.Amount, o.OpenAmount, o.Kind FROM fin.WriteOff AS w JOIN fin.OpenItem AS o ON o.Id = w.WriteOffOpenItemId WHERE w.Id = @Id", new { Id = ids[0] }));

        // Alocarea unei ajustari nu se desface direct.
        var allocation = await Query<long>("SELECT Id FROM fin.Allocation WHERE WriteOffId = @Id", new { Id = ids[0] });
        var undo = await Assert.ThrowsAsync<ErpException>(() => Send(new UndoAllocation(allocation, "greșit")));
        Assert.Equal("FIN_ALLOCATION_UNDO_NOT_ALLOWED", undo.Code);

        // Peste prag: refuzata fara permisiunea dedicata; cu ea, trece. O suma mai mare decat restul e refuzata.
        var big = await Register(Sale(partner, 50m, Day, Day.AddDays(30)));
        var above = await Assert.ThrowsAsync<ErpException>(() => Send(new CreateWriteOffs([new WriteOffInput(big, "20")], WriteOffReason.AcceptedDifference)));
        Assert.Equal("FIN_WRITEOFF_ABOVE_THRESHOLD", above.Code);
        var exceeds = await Assert.ThrowsAsync<ErpException>(() => Send(new CreateWriteOffs([new WriteOffInput(big, "60")], WriteOffReason.AcceptedDifference)));
        Assert.Equal("FIN_ALLOCATION_EXCEEDS_OPEN", exceeds.Code);
        Permissions.Add(FinancePermissions.WriteOffAboveThreshold);
        await Send(new CreateWriteOffs([new WriteOffInput(big, "20")], WriteOffReason.AcceptedDifference));
        Assert.Equal((50m, 30m), await Item(big));
        Assert.True(await Query<bool>("SELECT AboveThreshold FROM fin.WriteOff WHERE OpenItemId = @Id", new { Id = big }));
    }

    [Fact]
    public async Task Attachments_are_stored_with_their_hash_checked_by_type_and_kept_per_company()
    {
        var pdf = "%PDF-1.4\n1 0 obj\n"u8.ToArray();
        var id = await InTransaction(sp => sp.GetRequiredService<IAttachmentStore>().SaveAsync("Finance.Compensation", 4242, "PV semnat.pdf", "text/plain",
            new MemoryStream(pdf), Ct));
        var (info, content) = await InTransaction(async sp =>
        {
            var store = sp.GetRequiredService<IAttachmentStore>();
            await using var stream = await store.OpenAsync(id, Ct);
            using var copy = new MemoryStream();
            await stream.CopyToAsync(copy, Ct);
            return (await store.GetInfoAsync(id, Ct), copy.ToArray());
        });
        Assert.Equal(("PV semnat.pdf", "application/pdf", (long)pdf.Length), (info!.FileName, info.ContentType, info.Size));
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(pdf)), info.Sha256);
        Assert.Equal(pdf, content);
        Assert.Single(await InTransaction(sp => sp.GetRequiredService<IAttachmentStore>().ListAsync("Finance.Compensation", 4242, Ct)), a => a.Id == id);

        // Alta firma nu il vede; un executabil sau un PDF fals sunt refuzate.
        Assert.Null(await InTransaction(sp => sp.GetRequiredService<IAttachmentStore>().GetInfoAsync(id, Ct), Database.OtherCompanyId));
        var exe = await Assert.ThrowsAsync<ErpException>(() => InTransaction(sp => sp.GetRequiredService<IAttachmentStore>().SaveAsync("Finance.Compensation",
            4242, "pv.exe", "application/pdf", new MemoryStream(pdf), Ct)));
        Assert.Equal("CORE_ATTACHMENT_INVALID", exe.Code);
        var fake = await Assert.ThrowsAsync<ErpException>(() => InTransaction(sp => sp.GetRequiredService<IAttachmentStore>().SaveAsync("Finance.Compensation",
            4242, "pv.pdf", "application/pdf", new MemoryStream("MZ"u8.ToArray()), Ct)));
        Assert.Equal("CORE_ATTACHMENT_INVALID", fake.Code);
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-A9")]
    public async Task A_balanced_compensation_settles_both_sides_with_vat_on_collection_and_its_reversal_restores_the_balances()
    {
        Permissions.UnionWith([FinancePermissions.CompensationCreate, FinancePermissions.CompensationValidate]);
        Erp.Pdf.PdfSetup.Configure(null);
        var partner = await NewPartner();
        var sale = await Register(Sale(partner, 1190m, Day, Day.AddDays(10), vat: 190m, vatOnCollection: true));
        var sale2 = await Register(Sale(partner, 300m, Day.AddDays(1), Day.AddDays(20)));
        var purchase = await Register(Purchase(partner, 1000m, Day.AddDays(2)));

        Assert.Contains(await Send(new GetCompensationProposals()), p => p.PartnerId == partner && p.Amount == "1000.00");
        var proposed = await Send(new ProposeCompensation(partner, "RON"));
        Assert.Equal([(sale, "1000.00"), (purchase, "-1000.00")], proposed.Select(l => (l.OpenItemId, l.Amount)));

        // Neechilibrat: refuzat la validare.
        var unbalanced = await Send(new SaveCompensation(null, Day.AddDays(5), CompensationKind.SamePartner, null, "RON", null,
            [new CompensationLineInput(sale2, "300"), new CompensationLineInput(purchase, "-250")], null));
        var refused = await Assert.ThrowsAsync<ErpException>(() => Send(new ValidateCompensation(unbalanced.Id, unbalanced.RowVersion)));
        Assert.Equal("FIN_COMPENSATION_NOT_BALANCED", refused.Code);
        // Ciorna se modifica din ecran (1.9): o suma peste restul partidei e refuzata, corectia echilibreaza PV-ul, iar o versiune veche e refuzata.
        await Assert.ThrowsAsync<ErpException>(() => Send(new SaveCompensation(unbalanced.Id, Day.AddDays(5), CompensationKind.SamePartner, null, "RON", null,
            [new CompensationLineInput(sale2, "300"), new CompensationLineInput(purchase, "-1001")], unbalanced.RowVersion)));
        var corrected = await Send(new SaveCompensation(unbalanced.Id, Day.AddDays(5), CompensationKind.SamePartner, null, "RON", null,
            [new CompensationLineInput(sale2, "300"), new CompensationLineInput(purchase, "-300")], unbalanced.RowVersion));
        Assert.Equal(("300.00", 2), ((await Send(new GetCompensation(unbalanced.Id))).TotalAmount, (await Send(new GetCompensation(unbalanced.Id))).Lines.Count));
        await Assert.ThrowsAsync<ErpException>(() => Send(new SaveCompensation(unbalanced.Id, Day.AddDays(5), CompensationKind.SamePartner, null, "RON", null,
            [new CompensationLineInput(sale2, "100"), new CompensationLineInput(purchase, "-100")], unbalanced.RowVersion)));
        await Send(new DeleteCompensation(unbalanced.Id, corrected.RowVersion));

        var draft = await Send(new SaveCompensation(null, Day.AddDays(5), CompensationKind.SamePartner, null, "RON", "Compensare lunară", proposed, null));
        var pdf = await Send(new PrintCompensation(draft.Id));
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(pdf.Content, 0, 4));
        var validated = await Send(new ValidateCompensation(draft.Id, draft.RowVersion));
        var detail = await Send(new GetCompensation(draft.Id));
        Assert.Equal((CompensationStatus.Validated, "1000.00"), (detail.Status, detail.TotalAmount));
        Assert.NotNull(detail.Number);
        Assert.Equal((1190m, 190m), await Item(sale));
        Assert.Equal((-1000m, 0m), await Item(purchase));
        // TVA la incasare: compensarea conteaza ca incasare (1000 din 1190 → 159,66).
        Assert.Equal(159.66m, await Query<decimal>("SELECT SUM(VatAmountRon) FROM fin.VatCashEntry WHERE OpenItemId = @Id", new { Id = sale }));
        Assert.Equal(2, await Query<int>("SELECT COUNT(*) FROM fin.OpenItem WHERE SourceDocumentType = 'Finance.Compensation' AND SourceDocumentId = @Id AND OpenAmount = 0",
            new { draft.Id }));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE '%CompensareValidata' AND Payload LIKE @Like",
            new { Like = $"%\"compensationId\":{draft.Id}[,}}]%" }));

        // PV-ul semnat, scanat.
        var signed = await Send(new AttachCompensationScan(draft.Id, "pv semnat.pdf", "%PDF-1.4 scan"u8.ToArray()));
        Assert.Equal("pv semnat.pdf", (await Send(new GetCompensationScan(draft.Id))).FileName);
        Assert.DoesNotContain(await Send(new GetCompensations(WithoutSigned: true)), c => c.Id == draft.Id);

        // Stornarea readuce resturile si TVA-ul; partidele tehnice se sting intre ele.
        await Send(new ReverseCompensation(draft.Id, signed.RowVersion));
        Assert.Equal((1190m, 1190m), await Item(sale));
        Assert.Equal((-1000m, -1000m), await Item(purchase));
        Assert.Equal(0m, await Query<decimal>("SELECT SUM(VatAmountRon) FROM fin.VatCashEntry WHERE OpenItemId = @Id", new { Id = sale }));
        Assert.Equal(0m, await Query<decimal>("SELECT SUM(OpenAmount) FROM fin.OpenItem WHERE SourceDocumentType = 'Finance.Compensation' AND SourceDocumentId = @Id",
            new { draft.Id }));
        Assert.Equal(CompensationStatus.Reversed, (await Send(new GetCompensation(draft.Id))).Status);
        _ = validated;
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-A10")]
    public async Task A_refused_cheque_reopens_the_invoice_settled_on_receipt_and_an_endorsed_note_pays_a_supplier()
    {
        Permissions.Add(FinancePermissions.CommercialPaperManage);
        var customer = await NewPartner();
        var invoice = await Register(Sale(customer, 6450m, Day, Day.AddDays(10)));
        var series = Unique("BRD");
        var saved = await Send(new RegisterCommercialPaper(customer, PaperDirection.Received, PaperKind.Cheque, series, "1188306", "BRD", null, "6450", "RON",
            Day.AddDays(5), Day.AddDays(5), null, [invoice]));
        Assert.Equal((6450m, 0m), await Item(invoice));
        var duplicate = await Assert.ThrowsAsync<ErpException>(() => Send(new RegisterCommercialPaper(customer, PaperDirection.Received, PaperKind.Cheque, series,
            "1188306", null, null, "10", "RON", Day.AddDays(5), Day.AddDays(5), null, [])));
        Assert.Equal("FIN_COMMERCIAL_PAPER_DUPLICATE", duplicate.Code);

        var (account, _) = await NewBankAccount();
        var deposited = await Send(new ChangeCommercialPaperStatus(saved.Id, PaperStatus.Deposited, Day.AddDays(6), account, null, null, null, null, saved.RowVersion));
        var wrong = await Assert.ThrowsAsync<ErpException>(() => Send(new ChangeCommercialPaperStatus(saved.Id, PaperStatus.Endorsed, Day.AddDays(7), null, null,
            customer, null, null, deposited.RowVersion)));
        Assert.Equal("FIN_COMMERCIAL_PAPER_STATUS_INVALID", wrong.Code);

        await Send(new ChangeCommercialPaperStatus(saved.Id, PaperStatus.Refused, Day.AddDays(8), null, null, null, null, "Lipsă disponibil", deposited.RowVersion));
        Assert.Equal((6450m, 6450m), await Item(invoice));
        var detail = await Send(new GetCommercialPaper(saved.Id));
        Assert.Equal((PaperStatus.Refused, 3), (detail.Status, detail.Events.Count));
        Assert.Equal(0m, await Query<decimal>("SELECT SUM(OpenAmount) FROM fin.OpenItem WHERE SourceDocumentType = 'Finance.CommercialPaper' AND SourceDocumentId = @Id",
            new { saved.Id }));
        Assert.Equal(3, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE '%EfectComercialModificat' AND Payload LIKE @Like",
            new { Like = $"%\"commercialPaperId\":{saved.Id}[,}}]%" }));

        // Un bilet la ordin primit si girat catre un furnizor: stinge factura clientului la primire si factura furnizorului la gir.
        var invoice2 = await Register(Sale(customer, 1000m, Day, Day.AddDays(30)));
        var note = await Send(new RegisterCommercialPaper(customer, PaperDirection.Received, PaperKind.PromissoryNote, Unique("BT"), "4471203", "BT", null, "1000", "RON",
            Day.AddDays(1), Day.AddDays(40), null, [invoice2]));
        var supplier = await NewPartner();
        var supplierInvoice = await Register(Purchase(supplier, 1000m, Day));
        // Factura furnizorului e in litigiu: girul pe ea cere confirmarea, care intra in audit.
        await Send(new SetOpenItemDispute(supplierInvoice, true, "Marfă neconformă",
            await Query<byte[]>("SELECT RowVersion FROM fin.OpenItem WHERE Id = @Id", new { Id = supplierInvoice })));
        var endorsement = new ChangeCommercialPaperStatus(note.Id, PaperStatus.Endorsed, Day.AddDays(2), null, null, supplier, [supplierInvoice], null, note.RowVersion);
        Assert.Equal("FIN_OPEN_ITEM_DISPUTED_UNCONFIRMED", (await Assert.ThrowsAsync<ErpException>(() => Send(endorsement))).Code);
        await Send(endorsement with { ConfirmWarnings = true });
        Assert.Contains("FIN_OPEN_ITEM_DISPUTED_UNCONFIRMED", await Audited("Fin.CommercialPaper.ChangeStatus", note.Id), StringComparison.Ordinal);
        Assert.Equal((0m, 0m), ((await Item(invoice2)).Open, (await Item(supplierInvoice)).Open));
        Assert.Contains((await Send(new GetCommercialPapers(PaperDirection.Received))).Items, p => p.Id == note.Id && p.Status == PaperStatus.Endorsed);
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-A12")]
    public async Task A_balance_confirmation_lists_the_items_open_at_its_date_goes_out_by_email_and_records_a_contested_answer()
    {
        Permissions.Add(FinancePermissions.BalanceConfirmationManage);
        Erp.Pdf.PdfSetup.Configure(null);
        var partner = await NewPartner();
        var small = await NewPartner();
        var sale = await Register(Sale(partner, 1000m, Day, Day.AddDays(10)));
        var later = await Register(Sale(partner, 500m, Day.AddDays(10), Day.AddDays(20)));
        await Register(Sale(small, 40m, Day, Day.AddDays(10)));
        await Pay(partner, PartnerRole.Customer, 600m, Day.AddDays(5), targets: new SettlementTarget(sale, 600m));
        // O plata de dupa data confirmarii nu schimba partidele de la acea data.
        await Pay(partner, PartnerRole.Customer, 400m, Day.AddDays(12), targets: new SettlementTarget(sale, 400m));
        var asOf = Day.AddDays(7);

        // F3-A12: partidele refacute la data trecuta.
        var items = await InTransaction(sp => sp.GetRequiredService<IBalanceConfirmationStore>().OpenItemsAsOfAsync(Database.CompanyId, partner, PartnerRole.Customer,
            asOf, Ct));
        Assert.Equal([(sale, 400m)], items.Select(i => (i.OpenItemId, i.OpenAmount)));
        Assert.DoesNotContain(items, i => i.OpenItemId == later);

        // Lotul: pragul de 100 lei scoate partenerul mic; PDF-ul e generat.
        var batchId = await Send(new GenerateBalanceConfirmations(asOf, PartnerRole.Customer, "100", [partner, small]));
        var list = await Send(new GetBalanceConfirmations(batchId));
        var confirmation = Assert.Single(list.Items);
        Assert.Equal((partner, "400.00", ConfirmationStatus.Generated), (confirmation.PartnerId, confirmation.OurBalance, confirmation.Status));
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString((await Send(new GetBalanceConfirmationPdf(confirmation.Id))).Content, 0, 4));

        // Fara adresa nu pleaca; cu adresa, emailul intra in outbox cu PDF-ul atasat.
        var none = await Send(new SendBalanceConfirmations(batchId, false));
        Assert.Equal((0, 1), (none.Sent, none.WithoutEmail.Count));
        await Query<int>("UPDATE core.Partner SET Email = N'contabilitate@partener.ro' WHERE Id = @Id; SELECT @@ROWCOUNT", new { Id = partner });
        var sent = await Send(new SendBalanceConfirmations(batchId, false));
        Assert.Equal(1, sent.Sent);
        Assert.Equal(1, await Query<int>("""
            SELECT COUNT(*) FROM core.EmailMessage AS m JOIN core.EmailMessageAttachment AS a ON a.EmailMessageId = m.Id
            WHERE m.EntityType = 'Finance.BalanceConfirmation' AND m.EntityId = @Id AND m.ToAddress = N'contabilitate@partener.ro'
            """, new { confirmation.Id }));
        confirmation = Assert.Single((await Send(new GetBalanceConfirmations(batchId))).Items);
        Assert.Equal((ConfirmationStatus.Sent, "contabilitate@partener.ro"), (confirmation.Status, confirmation.SentTo));

        // Contestarea cere soldul partenerului si explicatia; diferenta se calculeaza.
        var invalid = await Assert.ThrowsAsync<ErpValidationException>(() => Send(new RecordBalanceConfirmationResponse(confirmation.Id, ConfirmationStatus.Contested,
            asOf.AddDays(20), null, null, false, null, null, confirmation.RowVersion)));
        Assert.Contains("partnerBalance", invalid.Errors.Keys);
        await Send(new RecordBalanceConfirmationResponse(confirmation.Id, ConfirmationStatus.Contested, asOf.AddDays(20), "300", "Plata din 06.10 lipsește la noi",
            false, "raspuns.pdf", "%PDF-1.4 raspuns"u8.ToArray(), confirmation.RowVersion));
        var answered = Assert.Single((await Send(new GetBalanceConfirmations(batchId))).Items);
        Assert.Equal((ConfirmationStatus.Contested, "300.00", "-100.00"), (answered.Status, answered.PartnerBalance, answered.Difference));
        Assert.Equal("raspuns.pdf", (await Send(new GetBalanceConfirmationResponseFile(confirmation.Id))).FileName);
        Assert.Equal((1, 1, 0), (list.Batches[0].Total, (await Send(new GetBalanceConfirmations(batchId))).Batches.Single(b => b.Id == batchId).Contested, 0));
        // Confirmarile cu raspuns nu se mai retrimit.
        Assert.Equal(0, (await Send(new SendBalanceConfirmations(batchId, true))).Sent);
    }

    private sealed class OnlyPartners(params int[] partners) : IPartnerVisibility
    {
        public Task<IReadOnlyCollection<int>?> VisibleCustomersAsync(int companyId, int userId, DateOnly onDate, CancellationToken ct) =>
            Task.FromResult<IReadOnlyCollection<int>?>(partners);
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-8")]
    public async Task A_sales_agent_sees_only_the_customer_balances_of_the_portfolio_and_no_company_wide_list()
    {
        Permissions.Add(FinancePermissions.PartnerBalanceView);
        var (mine, other) = (await NewPartner(), await NewPartner());
        await Register(Sale(mine, 300m, new DateOnly(2026, 11, 2), new DateOnly(2026, 11, 20)));
        await Register(Sale(other, 700m, new DateOnly(2026, 11, 2), new DateOnly(2026, 11, 20)));
        await Register(Purchase(mine, 50m, new DateOnly(2026, 11, 2)));

        await using var provider = CreateServices(s =>
        {
            s.RemoveAll<IPartnerVisibility>();
            s.AddScoped<IPartnerVisibility>(_ => new OnlyPartners(mine));
        });
        async Task<T> AsAgent<T>(IRequest<T> request)
        {
            using var scope = provider.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<ISender>().Send(request, Ct);
        }

        // Clientul din portofoliu: doar rolul de client (furnizorul aceluiasi partener nu apare).
        var balance = await AsAgent(new GetPartnerBalance(mine));
        Assert.All(balance, b => Assert.Equal(PartnerRole.Customer, b.Role));
        Assert.Equal("FIN_PARTNER_SCOPE_DENIED", (await Assert.ThrowsAsync<ErpException>(() => AsAgent(new GetPartnerBalance(other)))).Code);
        Assert.Equal("FIN_PARTNER_SCOPE_DENIED", (await Assert.ThrowsAsync<ErpException>(() => AsAgent(new GetOpenItems(mine, PartnerRole.Supplier)))).Code);

        // Lista soldurilor: doar clientii lui, inclusiv in totaluri; listele firmei (scadentarul) sunt refuzate.
        var list = await AsAgent(new GetPartnerBalances(BothRoles: true));
        Assert.Equal([(mine, PartnerRole.Customer)], list.Rows.Select(r => (r.PartnerId, r.Role)).Distinct());
        Assert.Equal("FIN_PARTNER_SCOPE_DENIED", (await Assert.ThrowsAsync<ErpException>(() => AsAgent(new GetDueSchedule()))).Code);

        // Fara restrictie (contabilul), aceeasi lista are si celalalt partener.
        Assert.Contains((await Send(new GetPartnerBalances())).Rows, r => r.PartnerId == other);

        // R123 (N5.6, SP-24): factura cu TVA la incasare a clientului unit in cel din portofoliu intra si in sold, si in TVA-ul neexigibil.
        var merged = await NewPartner();
        await Register(Sale(merged, 119m, new DateOnly(2026, 11, 2), new DateOnly(2026, 11, 20), vat: 19m, vatOnCollection: true));
        await MergePartners(mine, merged);
        list = await AsAgent(new GetPartnerBalances());
        Assert.Equal(("419.00", "19.00"), (Assert.Single(list.Rows).BalanceRon, list.Totals.VatNonExigibleCollectedRon));
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-A11")]
    public async Task Penalties_follow_the_contract_or_the_legal_rate_skip_disputed_items_and_approval_publishes_them()
    {
        Permissions.UnionWith([FinancePermissions.PenaltyCalculate, FinancePermissions.PenaltyApprove, FinancePermissions.TreasuryConfigure]);
        await Send(new SaveReferenceRate(new DateOnly(2026, 1, 1), "6.75"));
        await Send(new SaveReferenceRate(new DateOnly(2026, 7, 1), "6.5"));
        Assert.Contains(await Send(new GetReferenceRates()), r => r.ValidFrom == new DateOnly(2026, 7, 1) && r.Rate == "6.5" && r.LegalRate == "14.5");
        var (from, to) = (new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31));

        // Contract 0,10%/zi cu suma fixa de 40 EUR; 400 platiti pe 10.10: doua intervale cu baze diferite.
        var contract = await NewPartner();
        var invoice = await Register(Sale(contract, 1000m, new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30)));
        await Query<int>("""
            UPDATE fin.PartnerFinanceProfile SET PenaltyRatePerDay = 0.1, ApplyFixedRecoveryCost = 1 WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId AND Role = 1;
            SELECT @@ROWCOUNT
            """, new { Database.CompanyId, PartnerId = contract });
        await Pay(contract, PartnerRole.Customer, 400m, new DateOnly(2026, 10, 10), targets: new SettlementTarget(invoice, 400m));
        var draft = await Send(new CalculatePenalties(from, to, contract));
        var calculation = await Send(new GetPenaltyCalculation(draft.Id));
        Assert.Equal([(PenaltyLineKind.Interval, 10, "1000.00", "10.00", "RON"), (PenaltyLineKind.Interval, 21, "600.00", "12.60", "RON"),
            (PenaltyLineKind.FixedRecoveryCost, 0, "1000.00", "40.00", "EUR")],
            calculation.Lines.Select(l => (l.Kind, l.Days, l.BaseAmount, l.PenaltyAmount, l.CurrencyCode)));
        Assert.Equal([("RON", "22.60"), ("EUR", "40.00")], calculation.Totals.Select(t => (t.CurrencyCode, t.Total)));

        // Linia scoasa dispare; recalcularea o reface.
        var removed = await Send(new RemovePenaltyLines(draft.Id, [calculation.Lines[2].Id], calculation.RowVersion));
        Assert.Equal(2, (await Send(new GetPenaltyCalculation(draft.Id))).Lines.Count);
        var recalculated = await Send(new RecalculatePenalties(draft.Id, removed.RowVersion));
        Assert.Equal(3, (await Send(new GetPenaltyCalculation(draft.Id))).Lines.Count);

        await Send(new ApprovePenaltyCalculation(draft.Id, recalculated.RowVersion));
        Assert.Equal(PenaltyStatus.Approved, (await Send(new GetPenaltyCalculation(draft.Id))).Status);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE '%PenalitatiCalculate' AND Payload LIKE @Like",
            new { Like = $"%\"penaltyCalculationId\":{draft.Id}[,}}]%" }));

        // RAMAS 2.5: facturile de penalitati validate in Vanzari (una pe partener si moneda) sunt partide de tip 4; calculul trece in Facturat dupa ultima.
        var penaltyRon = await Register(Sale(contract, 22.60m, to, to.AddDays(15)) with { PenaltyCalculationId = draft.Id });
        Assert.Equal((byte)4, await Query<byte>("SELECT Kind FROM fin.OpenItem WHERE Id = @Id", new { Id = penaltyRon }));
        Assert.Equal(PenaltyStatus.Approved, (await Send(new GetPenaltyCalculation(draft.Id))).Status);
        await Register(Sale(contract, 200m, to, to.AddDays(15)) with { CurrencyCode = "EUR", ExchangeRate = 5m, TotalAmount = 40m, PenaltyCalculationId = draft.Id,
            DueDates = [new InvoiceDueDate(to.AddDays(15), 40m)] });
        Assert.Equal(PenaltyStatus.Invoiced, (await Send(new GetPenaltyCalculation(draft.Id))).Status);
        Assert.Equal(2, await Query<int>("SELECT COUNT(*) FROM fin.PenaltyCalculationInvoice WHERE CalculationId = @Id", new { draft.Id }));

        // Aceeasi perioada nu se mai penalizeaza o data; un calcul gol nu se aproba si se anuleaza.
        var again = await Send(new CalculatePenalties(from, to, contract));
        var empty = await Send(new GetPenaltyCalculation(again.Id));
        Assert.Empty(empty.Lines);
        Assert.Equal("FIN_PENALTY_EMPTY", (await Assert.ThrowsAsync<ErpException>(() => Send(new ApprovePenaltyCalculation(again.Id, empty.RowVersion)))).Code);
        await Send(new CancelPenaltyCalculation(again.Id, empty.RowVersion));
        var cancelled = await Send(new GetPenaltyCalculation(again.Id));
        Assert.Equal("FIN_PENALTY_NOT_DRAFT", (await Assert.ThrowsAsync<ErpException>(() => Send(new CancelPenaltyCalculation(again.Id, cancelled.RowVersion)))).Code);

        // Fara rata in contract: dobanda legala 6,50% + 8 = 14,50% pe an; factura in litigiu se exclude si se numara.
        var legal = await NewPartner();
        await Register(Sale(legal, 2000m, new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30)));
        var disputed = await Register(Sale(legal, 500m, new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30)));
        await Query<int>("UPDATE fin.OpenItem SET IsDisputed = 1 WHERE Id = @Id; SELECT @@ROWCOUNT", new { Id = disputed });
        var legalCalculation = await Send(new GetPenaltyCalculation((await Send(new CalculatePenalties(from, to, legal))).Id));
        var line = Assert.Single(legalCalculation.Lines);
        Assert.Equal((31, "14.5", "24.63", 1), (line.Days, line.AnnualRate, line.PenaltyAmount, legalCalculation.DisputedCount));
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-A13")]
    [Trait("Category", "Volume")]
    public async Task An_opening_balance_import_of_50000_invoices_has_no_duplicates_and_its_totals_per_role_match_the_file()
    {
        Permissions.Add(FinancePermissions.OpeningBalanceImport);
        var company = Database.ImportCompanyId;
        var prefix = Unique("SI");
        await using (var connection = new SqlConnection(Database.ConnectionString))
        {
            await connection.ExecuteAsync("""
                INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
                SELECT CONCAT(@Prefix, '-', n), CONCAT(N'Partener sold inițial ', n), 1, CAST(@Base + n AS nvarchar(20)), 1, 1, 1, N'Str. 1', N'Iași', N'IS', 'RO', 1, 1
                FROM (SELECT TOP (50) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS n FROM sys.all_objects) AS x
                """, new { Prefix = prefix, Base = Random.Shared.Next(10_000_000, 89_999_000) });
        }

        // 50.000 de randuri: facturi si plati nealocate, client si furnizor, cateva in EUR.
        var rows = new List<IReadOnlyList<string?>>();
        var expected = new Dictionary<PartnerRole, decimal> { [PartnerRole.Customer] = 0m, [PartnerRole.Supplier] = 0m };
        for (var i = 0; i < 50_000; i++)
        {
            var role = i % 3 == 0 ? PartnerRole.Supplier : PartnerRole.Customer;
            var payment = i % 10 == 0;
            var eur = i % 25 == 0;
            var amount = 100m + (i % 900) + 0.5m;
            var open = amount - (i % 7);
            var rate = eur ? 4.9750m : 1m;
            var debit = (role == PartnerRole.Customer) != payment;
            expected[role] += (debit ? 1 : -1) * Math.Round(open * rate, 2, MidpointRounding.AwayFromZero);
            var date = new DateOnly(2026, 6, 30).AddDays(-(i % 100));
            rows.Add([$"{prefix}-{i % 50 + 1}", role == PartnerRole.Customer ? "Client" : "Furnizor", payment ? "Plată nealocată" : "Factură", $"SI-{i}",
                date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                date.AddDays(30).ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture), eur ? "EUR" : "RON", eur ? "4,9750" : null,
                amount.ToString(System.Globalization.CultureInfo.InvariantCulture), open.ToString(System.Globalization.CultureInfo.InvariantCulture), "Nu", null]);
        }

        var file = await InTransaction(sp => Task.FromResult(sp.GetRequiredService<ISpreadsheetFiles>().Write(OpeningSheet.SheetName, OpeningSheet.Columns, rows,
            OpeningSheet.Lists)), company);
        var upload = await SendTo(company, new UploadOpeningBalances("sold initial.xlsx", Convert.ToBase64String(file)));
        Assert.Equal((50_000, 50_000, 0, 0), (upload.TotalRows, upload.ValidRows, upload.ErrorRows, upload.ExistingRows));
        Assert.Equal([("RON-Customer", expected[PartnerRole.Customer]), ("RON-Supplier", expected[PartnerRole.Supplier])],
            upload.Totals.GroupBy(t => t.Role).Select(g => ($"RON-{g.Key}", g.Sum(t => decimal.Parse(t.TotalRon, System.Globalization.CultureInfo.InvariantCulture)))));

        while (!(await SendTo(company, new ImportOpeningOpenItems(upload.JobId))).Done)
        {
        }

        Assert.Equal((ImportStatus.Imported, 50_000), ((await SendTo(company, new GetOpeningBalanceImport(upload.JobId))).Status, (await SendTo(company, new GetOpeningBalanceImport(upload.JobId))).ImportedRows));
        const string Totals = """
            SELECT o.Role, COUNT(*) AS Items, SUM(o.AmountRon) AS TotalRon, SUM(CASE WHEN o.OpenAmount = o.Amount THEN 0 ELSE 1 END) AS NotOpen
            FROM fin.OpenItem AS o JOIN core.Partner AS p ON p.Id = o.PartnerId
            WHERE o.SourceDocumentType = 'Finance.OpeningBalance' AND p.Code LIKE @Like AND o.CompanyId = @CompanyId
            GROUP BY o.Role ORDER BY o.Role
            """;
        var imported = (await QueryAll<(byte Role, int Items, decimal TotalRon, int NotOpen)>(Totals, new { Like = prefix + "-%", CompanyId = company })).ToList();
        Assert.Equal(50_000, imported.Sum(r => r.Items));
        Assert.Equal([((byte)1, expected[PartnerRole.Customer]), ((byte)2, expected[PartnerRole.Supplier])], imported.Select(r => (r.Role, r.TotalRon)));
        Assert.All(imported, r => Assert.Equal(0, r.NotOpen));

        // Reluarea aceluiasi fisier: toate randurile sunt deja importate, nimic nu se dubleaza.
        var again = await SendTo(company, new UploadOpeningBalances("sold initial.xlsx", Convert.ToBase64String(file)));
        Assert.Equal((0, 50_000), (again.ValidRows, again.ExistingRows));
        Assert.True((await SendTo(company, new ImportOpeningOpenItems(again.JobId))).Done);
        Assert.Equal(50_000, (await QueryAll<(byte Role, int Items, decimal TotalRon, int NotOpen)>(Totals, new { Like = prefix + "-%", CompanyId = company }))
            .Sum(r => r.Items));

        // Randurile gresite raman in raport si se descarca, cu coloana „Eroare”.
        var bad = await InTransaction(sp => Task.FromResult(sp.GetRequiredService<ISpreadsheetFiles>().Write(OpeningSheet.SheetName, OpeningSheet.Columns,
        [
            ["NU-EXISTA", "Client", "Factură", "X-1", "2026-06-30", null, "RON", null, "100", "50", "Nu", null],
            [$"{prefix}-1", "Client", "Factură", "X-2", "2026-06-30", null, "RON", null, "100", "150", "Nu", null],
            [$"{prefix}-1", "Furnizor", "Factură", "X-3", "30.06.2026", null, "EUR", null, "100", "100", "Da", "5"],
        ], OpeningSheet.Lists)), company);
        var checkedFile = await SendTo(company, new UploadOpeningBalances("gresit.xlsx", Convert.ToBase64String(bad)));
        Assert.Equal((3, 0, 3), (checkedFile.TotalRows, checkedFile.ValidRows, checkedFile.ErrorRows));
        Assert.Contains(checkedFile.Errors, e => e.Message.Contains("Partenerul nu există", StringComparison.Ordinal));
        Assert.Contains(checkedFile.Errors, e => e.Message.Contains("Restul nu poate depăși", StringComparison.Ordinal));
        Assert.Contains(checkedFile.Errors, e => e.Message.Contains("Cursul este obligatoriu", StringComparison.Ordinal));
        Assert.StartsWith("PK", System.Text.Encoding.ASCII.GetString((await SendTo(company, new DownloadOpeningBalanceErrors(checkedFile.JobId))).Content, 0, 2));
    }

    [Fact]
    [Trait("Criteriu", "02.02-F4-A4")]
    [Trait("Criteriu", "02.02-F4-A12")]
    [Trait("Criteriu", "02.02-F4-A15")]
    public async Task An_eur_invoice_paid_in_lei_uses_the_partner_cross_rate_rule_or_the_operator_rate_and_undoing_reverses_the_difference()
    {
        Permissions.Add(FinancePermissions.FxView);
        var partner = await NewPartner();
        var (invoiceDate, payDay) = (new DateOnly(2025, 2, 3), new DateOnly(2025, 2, 10));
        await Rate(payDay.AddDays(-1), 5.0m);
        var eur = Sale(partner, 1000m, invoiceDate, invoiceDate.AddDays(30)) with { CurrencyCode = "EUR", ExchangeRate = 4.95m, TotalAmountRon = 4950m };
        var invoice = await Register(eur);
        await Query<int>("""
            UPDATE fin.PartnerFinanceProfile SET CrossCurrencyRule = 2, CrossCurrencyMarkupPercent = 1 WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId AND Role = 1;
            SELECT @@ROWCOUNT
            """, new { Database.CompanyId, PartnerId = partner });

        // A4: 6.000 RON pe factura de 1.000 EUR, la BNR 5,00 + 1% = 5,05: se sting 1.000 EUR cu 5.050 RON, castig 100; restul de 950 RON ramane nealocat.
        var paid = await Pay(partner, PartnerRole.Customer, 6000m, payDay, false, new SettlementTarget(invoice, null));
        Assert.Equal((5050m, 950m), (paid.AllocatedAmount, paid.UnallocatedAmount));
        var allocation = await Query<(long Id, decimal DebitAmount, decimal CreditAmount, decimal CrossRate, byte CrossRateSource)>(
            "SELECT Id, DebitAmount, CreditAmount, CrossRate, CrossRateSource FROM fin.Allocation WHERE DebitOpenItemId = @Id AND Status = 1", new { Id = invoice });
        Assert.Equal((1000m, 5050m, 5.05m, (byte)2), (allocation.DebitAmount, allocation.CreditAmount, allocation.CrossRate, allocation.CrossRateSource));
        Assert.Equal((100m, "765", 4950m, 5050m), await Query<(decimal, string, decimal, decimal)>(
            "SELECT DifferenceRon, GlAccountCode, CarryingAmountRon, SettlementAmountRon FROM fin.FxDifference WHERE AllocationId = @Id", new { allocation.Id }));
        Assert.Equal((0m, 0m), await Query<(decimal, decimal)>("SELECT OpenAmount, OpenAmountRon FROM fin.OpenItem WHERE Id = @Id", new { Id = invoice }));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE '%DiferentaCursInregistrata' AND Payload LIKE @Like",
            new { Like = $"%\"allocationId\":{allocation.Id}[,}}]%" }));

        // A12: desfacerea scrie diferenta inversa si reface valorile contabile ale ambelor partide.
        Permissions.UnionWith([FinancePermissions.AllocationUndo, FinancePermissions.AllocationManage]);
        await Send(new UndoAllocation(allocation.Id, "Test"));
        Assert.Equal((-100m, true), await Query<(decimal, bool)>(
            "SELECT DifferenceRon, IsReversal FROM fin.FxDifference WHERE AllocationId = @Id AND ReversalOfId IS NOT NULL", new { allocation.Id }));
        Assert.Equal((1000m, 4950m), await Query<(decimal, decimal)>("SELECT OpenAmount, OpenAmountRon FROM fin.OpenItem WHERE Id = @Id", new { Id = invoice }));
        var payment = await Query<long>("SELECT CreditOpenItemId FROM fin.Allocation WHERE Id = @Id", new { allocation.Id });
        Assert.Equal((-6000m, -6000m), await Query<(decimal, decimal)>("SELECT OpenAmount, OpenAmountRon FROM fin.OpenItem WHERE Id = @Id", new { Id = payment }));

        // A15: cursul ales de operator cere dreptul dedicat, se memoreaza pe alocare si da diferenta.
        var pair = new AllocationPairInput(invoice, payment, "5100", "5.1");
        var refused = await Assert.ThrowsAsync<ErpException>(() => Send(new AllocateManually(partner, PartnerRole.Customer, [pair])));
        Assert.Equal("FIN_FX_MANUAL_RATE_FORBIDDEN", refused.Code);
        Permissions.Add(FinancePermissions.FxManualCrossRate);
        await Send(new AllocateManually(partner, PartnerRole.Customer, [pair]));
        Assert.Equal((5.1m, (byte)4, 150m), await Query<(decimal, byte, decimal)>("""
            SELECT a.CrossRate, a.CrossRateSource, x.DifferenceRon FROM fin.Allocation AS a JOIN fin.FxDifference AS x ON x.AllocationId = a.Id
            WHERE a.DebitOpenItemId = @Id AND a.Status = 1
            """, new { Id = invoice }));
    }

    [Fact]
    [Trait("Criteriu", "02.02-F4-A1")]
    [Trait("Criteriu", "02.02-F4-A7")]
    [Trait("Criteriu", "02.02-F4-A8")]
    [Trait("Criteriu", "02.02-F4-A9")]
    [Trait("Criteriu", "02.02-F4-5.2")]
    public async Task The_monthly_revaluation_uses_month_end_balances_corrects_later_payments_and_can_be_reversed_exactly()
    {
        Permissions.UnionWith([FinancePermissions.FxView, FinancePermissions.FxRevalue, FinancePermissions.FxReverseRevaluation]);
        var company = Database.FxCompanyId;
        foreach (var (day, rate) in new[] { (new DateOnly(2024, 1, 31), 4.97m), (new DateOnly(2024, 2, 29), 4.98m) })
        {
            await Rate(day, rate);
        }

        var partner = await NewPartner();
        var customer = await Register(Sale(partner, 1000m, new DateOnly(2024, 1, 10), new DateOnly(2024, 2, 10)) with
        {
            CurrencyCode = "EUR", ExchangeRate = 4.95m, TotalAmountRon = 4950m, CompanyId = company,
        });
        var supplier = await Register(Purchase(partner, 2000m, new DateOnly(2024, 1, 15)) with
        {
            CurrencyCode = "EUR", ExchangeRate = 4.95m, TotalAmountRon = 9900m, CompanyId = company,
        });
        var advance = await Register(Sale(partner, 500m, new DateOnly(2024, 1, 20), new DateOnly(2024, 1, 20)) with
        {
            CurrencyCode = "EUR", ExchangeRate = 4.95m, TotalAmountRon = 2475m, IsAdvanceInvoice = true, CompanyId = company,
        });

        // Incasarea din 10 februarie (1.000 EUR la 4,99), inregistrata inainte de reevaluarea lui ianuarie: castig realizat 40 fata de 4.950.
        await InTransaction(sp => sp.GetRequiredService<ISettlementService>().RegisterPaymentAsync(new PaymentSettlementRequest(company, partner,
            PartnerRole.Customer, "Finance.CashDocument", Interlocked.Increment(ref paymentSequence), "", "FX-IN", new DateOnly(2024, 2, 10), "EUR", 4.99m, 1000m,
            4990m, false, [new SettlementTarget(customer, null)], false), Ct), company);
        Assert.Equal(40m, await Query<decimal>("SELECT SUM(DifferenceRon) FROM fin.FxDifference WHERE OpenItemId = @Id", new { Id = customer }));

        // A7: rularea lui ianuarie, generata dupa plata, foloseste restul de la sfarsitul lunii; A8: avansul nu intra.
        var january = await SendTo(company, new GenerateFxRevaluation(2024, 1));
        var draft = await SendTo(company, new GetFxRevaluation(january));
        Assert.Equal([(customer, "1000.00", "4950.00", "4970.00", "20.00"), (supplier, "-2000.00", "-9900.00", "-9940.00", "-40.00")],
            draft.Lines.OrderBy(l => l.OpenItemId).Select(l => (l.OpenItemId!.Value, l.ForeignAmount, l.CarryingAmountRon, l.RevaluedAmountRon, l.DifferenceRon)));
        Assert.DoesNotContain(draft.Lines, l => l.OpenItemId == advance);

        // Validarea: datoria devine −9.940 la 4,97; partea facturii platite in februarie corecteaza diferenta realizata (40 − 20), total 40 = 4.990 − 4.950.
        var validated = await SendTo(company, new ValidateFxRevaluation(january, draft.RowVersion));
        Assert.Equal((-9940m, 4.97m), await Query<(decimal, decimal)>("SELECT OpenAmountRon, CarryingRate FROM fin.OpenItem WHERE Id = @Id", new { Id = supplier }));
        Assert.Equal(0m, await Query<decimal>("SELECT OpenAmountRon FROM fin.OpenItem WHERE Id = @Id", new { Id = customer }));
        Assert.Equal(20m, await Query<decimal>("SELECT SUM(DifferenceRon) FROM fin.FxDifference WHERE OpenItemId = @Id", new { Id = customer }));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE '%ReevaluareValutaraValidata' AND Payload LIKE @Like",
            new { Like = $"%\"runId\":{january}[,}}]%" }));

        // A9: a doua rulare validata pe aceeasi luna e refuzata; stornarea readuce exact valorile de dinainte.
        Assert.Equal("FIN_FX_RUN_ALREADY_VALIDATED", (await Assert.ThrowsAsync<ErpException>(() => SendTo(company, new GenerateFxRevaluation(2024, 1)))).Code);
        await SendTo(company, new ReverseFxRevaluation(january, validated.RowVersion));
        Assert.Equal((-9900m, 4.95m), await Query<(decimal, decimal)>("SELECT OpenAmountRon, CarryingRate FROM fin.OpenItem WHERE Id = @Id", new { Id = supplier }));
        Assert.Equal(40m, await Query<decimal>("SELECT SUM(DifferenceRon) FROM fin.FxDifference WHERE OpenItemId = @Id", new { Id = customer }));
        Assert.Equal(FxRunStatus.Reversed, (await SendTo(company, new GetFxRevaluation(january))).Status);

        // Dupa stornare se genereaza si se valideaza alta rulare; cu Fin.Fx.RevalueAdvances pornita, avansul intra in februarie.
        var again = await SendTo(company, new GenerateFxRevaluation(2024, 1));
        await SendTo(company, new ValidateFxRevaluation(again, (await SendTo(company, new GetFxRevaluation(again))).RowVersion));
        await InTransaction(sp => sp.GetRequiredService<Application.Bank.IFinanceSettings>().SaveAsync(company, "Fin.Fx.RevalueAdvances", "true", Database.AdminId, Ct)
            .ContinueWith(_ => 0, TaskScheduler.Default), company);
        var february = await SendTo(company, new GetFxRevaluation(await SendTo(company, new GenerateFxRevaluation(2024, 2))));
        Assert.Equal([(supplier, "-20.00"), (advance, "15.00")], february.Lines.OrderBy(l => l.OpenItemId).Select(l => (l.OpenItemId!.Value, l.DifferenceRon)));

        // F4 5.2: cursul nou al lunii marchează ciorna „de regenerat”; cursul altei luni și rularea validată nu; regenerarea stinge marcajul.
        async Task<bool> Stale() => (await SendTo(company, new GetFxRevaluations(2024))).Single(r => r.Id == february.Id).IsStale;
        Task NewRate(DateOnly day) => InTransaction(async sp =>
        {
            var evt = new CursValutarActualizat(day, "BNR", [new CursValutar("EUR", 4.98m, 1)]);
            await ActivatorUtilities.CreateInstance<MarkFxRevaluationStale>(sp).HandleAsync(evt, Ct);
            return 0;
        }, company);
        Assert.False(await Stale());
        await NewRate(new DateOnly(2024, 3, 1));
        await NewRate(new DateOnly(2024, 1, 31));
        Assert.False(await Stale());
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fin.FxRevaluationRun WHERE Id = @again AND NeedsRegeneration = 1", new { again }));
        // R99: cursurile sunt comune bazei, deci se marcheaza ciorna lunii din fiecare firma.
        var elsewhere = await Query<int>("""
            INSERT INTO fin.FxRevaluationRun (CompanyId, PeriodYear, PeriodMonth, RevaluationDate, RateDate, Number, Status, IncludesAdvances, GeneratedAt, CreatedBy)
            OUTPUT inserted.Id VALUES (@Other, 2024, 2, '2024-02-29', '2024-02-29', N'R99-FEB', 1, 0, SYSUTCDATETIME(), 1)
            """, new { Other = Database.OtherCompanyId });
        Task<bool> StaleElsewhere() => Query<bool>("SELECT NeedsRegeneration FROM fin.FxRevaluationRun WHERE Id = @elsewhere", new { elsewhere });
        Assert.False(await StaleElsewhere());
        await NewRate(new DateOnly(2024, 2, 28));
        await NewRate(new DateOnly(2024, 2, 28));
        Assert.True(await Stale());
        Assert.True(await StaleElsewhere());
        await Query<int>("DELETE FROM fin.FxRevaluationRun WHERE Id = @elsewhere; SELECT @@ROWCOUNT", new { elsewhere });
        Assert.Equal(february.Id, await SendTo(company, new GenerateFxRevaluation(2024, 2)));
        Assert.False(await Stale());
        await SendTo(company, new DeleteFxRevaluationDraft(february.Id, (await SendTo(company, new GetFxRevaluation(february.Id))).RowVersion));
    }

    [Fact]
    [Trait("Criteriu", "02.02-F4-A14")]
    public async Task A_payment_dated_in_an_already_revalued_month_realizes_against_the_value_before_revaluation_and_the_next_run_corrects_it()
    {
        Permissions.UnionWith([FinancePermissions.FxView, FinancePermissions.FxRevalue]);
        var company = Database.FxRetroCompanyId;
        foreach (var (day, rate) in new[] { (new DateOnly(2024, 1, 31), 4.97m), (new DateOnly(2024, 2, 29), 4.98m), (new DateOnly(2024, 3, 29), 4.99m) })
        {
            await Rate(day, rate);
        }

        var partner = await NewPartner();
        var invoice = await Register(Sale(partner, 1000m, new DateOnly(2024, 1, 10), new DateOnly(2024, 2, 10)) with
        {
            CurrencyCode = "EUR", ExchangeRate = 4.95m, TotalAmountRon = 4950m, CompanyId = company,
        });
        async Task<int> Revalue(int month)
        {
            var id = await SendTo(company, new GenerateFxRevaluation(2024, month));
            await SendTo(company, new ValidateFxRevaluation(id, (await SendTo(company, new GetFxRevaluation(id))).RowVersion));
            return id;
        }

        var january = await Revalue(1);
        var february = await Revalue(2);
        Assert.Equal(4980m, await Query<decimal>("SELECT OpenAmountRon FROM fin.OpenItem WHERE Id = @Id", new { Id = invoice }));

        // In martie se inregistreaza incasarea din 20 ianuarie (1.000 EUR la 4,96): diferenta realizata fata de valoarea de dinaintea reevaluarilor.
        await InTransaction(sp => sp.GetRequiredService<ISettlementService>().RegisterPaymentAsync(new PaymentSettlementRequest(company, partner,
            PartnerRole.Customer, "Finance.CashDocument", Interlocked.Increment(ref paymentSequence), "", "FX-RETRO", new DateOnly(2024, 1, 20), "EUR", 4.96m, 1000m,
            4960m, false, [new SettlementTarget(invoice, null)], false), Ct), company);
        Assert.Equal(10m, await Query<decimal>("SELECT SUM(DifferenceRon) FROM fin.FxDifference WHERE OpenItemId = @Id", new { Id = invoice }));
        Assert.Equal(0m, await Query<decimal>("SELECT OpenAmountRon FROM fin.OpenItem WHERE Id = @Id", new { Id = invoice }));
        Assert.Equal([(january, -20m), (february, -10m)], (await QueryAll<(int RunId, decimal DifferenceRon)>(
            "SELECT RunId, DifferenceRon FROM fin.FxRevaluationCorrection WHERE OpenItemId = @Id AND AppliedInRunId IS NULL ORDER BY RunId", new { Id = invoice })).ToList());

        // Rularea din martie contine liniile de corectie; dupa validare, totalul pe factura e cel al unei plati inregistrate la timp (4.960 − 4.950).
        var march = await SendTo(company, new GetFxRevaluation(await SendTo(company, new GenerateFxRevaluation(2024, 3))));
        Assert.Equal([(january, "-20.00"), (february, "-10.00")], march.Lines.Where(l => l.IsCorrection).OrderBy(l => l.CorrectedRunId)
            .Select(l => (l.CorrectedRunId!.Value, l.DifferenceRon)));
        await SendTo(company, new ValidateFxRevaluation(march.Id, march.RowVersion));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fin.FxRevaluationCorrection WHERE OpenItemId = @Id AND AppliedInRunId IS NULL", new { Id = invoice }));
        var total = await Query<decimal>("""
            SELECT (SELECT ISNULL(SUM(DifferenceRon), 0) FROM fin.FxDifference WHERE OpenItemId = @Id)
                 + (SELECT ISNULL(SUM(l.DifferenceRon), 0) FROM fin.FxRevaluationLine AS l JOIN fin.FxRevaluationRun AS r ON r.Id = l.RunId AND r.Status = 2
                    WHERE l.OpenItemId = @Id)
            """, new { Id = invoice });
        Assert.Equal(10m, total);
    }

    [Fact]
    [Trait("Criteriu", "02.02-F4-A5")]
    public async Task An_indexed_invoice_paid_at_a_higher_rate_realizes_the_difference_on_768_and_keeps_its_vat()
    {
        var partner = await NewPartner();
        var (invoiceDate, payDay) = (new DateOnly(2025, 3, 3), new DateOnly(2025, 3, 10));
        await Rate(payDay.AddDays(-1), 4.99m);

        // 4.950 RON = 1.000 EUR la 4,95, cu TVA la incasare 790,34; incasarea la 4,99: 4.990 RON stinge 1.000 EUR, diferenta 40 pe 768.
        var invoice = await Register(Sale(partner, 4950m, invoiceDate, invoiceDate.AddDays(15), vat: 790.34m, vatOnCollection: true) with
        {
            IndexCurrencyCode = "EUR", IndexedAmount = 1000m,
        });
        Assert.Equal(("EUR", 1000m, 1000m), await Query<(string, decimal, decimal)>(
            "SELECT IndexCurrencyCode, IndexedAmount, IndexedOpenAmount FROM fin.OpenItem WHERE Id = @Id", new { Id = invoice }));
        var paid = await Pay(partner, PartnerRole.Customer, 5000m, payDay, false, new SettlementTarget(invoice, null));
        Assert.Equal((4990m, 10m), (paid.AllocatedAmount, paid.UnallocatedAmount));
        Assert.Equal(((byte)4, 40m, "768", true, "EUR", 1000m), await Query<(byte, decimal, string, bool, string, decimal)>(
            "SELECT Source, DifferenceRon, GlAccountCode, IsIndexed, CurrencyCode, ForeignAmount FROM fin.FxDifference WHERE OpenItemId = @Id", new { Id = invoice }));
        Assert.Equal((0m, 0m, 0m), await Query<(decimal, decimal, decimal)>(
            "SELECT OpenAmount, OpenAmountRon, IndexedOpenAmount FROM fin.OpenItem WHERE Id = @Id", new { Id = invoice }));
        // TVA-ul ramane cel de pe factura: devine exigibil integral, nu pe suma platita.
        Assert.Equal(790.34m, await Query<decimal>("SELECT SUM(VatAmountRon) FROM fin.VatCashEntry WHERE OpenItemId = @Id", new { Id = invoice }));
    }

    [Fact]
    public async Task Fx_settings_can_block_allocations_in_a_revalued_month_and_the_reports_show_the_exposure_and_the_differences()
    {
        Permissions.UnionWith([FinancePermissions.FxView, FinancePermissions.FxRevalue, FinancePermissions.FxSettings]);
        var company = Database.FxSettingsCompanyId;
        foreach (var (day, rate) in new[] { (new DateOnly(2024, 1, 20), 4.96m), (new DateOnly(2024, 1, 31), 4.97m) })
        {
            await Rate(day, rate);
        }

        var defaults = await SendTo(company, new GetFxSettings());
        Assert.Equal((CrossRateRule.BnrOnPaymentDate, "1.00", false, false), (defaults.CrossCurrencyRule, defaults.CrossCurrencyMarkupPercent,
            defaults.RevalueAdvances, defaults.BlockAllocationsInRevaluedMonth));

        var partner = await NewPartner();
        var invoice = await Register(Sale(partner, 1000m, new DateOnly(2024, 1, 10), new DateOnly(2024, 2, 10)) with
        {
            CurrencyCode = "EUR", ExchangeRate = 4.95m, TotalAmountRon = 4950m, CompanyId = company,
        });
        var run = await SendTo(company, new GenerateFxRevaluation(2024, 1));
        await SendTo(company, new ValidateFxRevaluation(run, (await SendTo(company, new GetFxRevaluation(run))).RowVersion));

        // Pozitia valutara la 31.01: o creanta de 1.000 EUR la 4,97; impactul unei aprecieri de 1% e 49,70.
        var exposure = Assert.Single((await SendTo(company, new GetFxExposure(new DateOnly(2024, 1, 31)))).Currencies);
        Assert.Equal(("EUR", "1000.00", "1000.00", "4970.00", "49.70"), (exposure.CurrencyCode, exposure.Receivables, exposure.Net, exposure.NetRon,
            exposure.ImpactOnePercentRon));

        // Cu blocarea pornita, o incasare cu data in ianuarie (luna reevaluata) e refuzata; oprita, se accepta.
        await SendTo(company, new SaveFxSettings(CrossRateRule.BnrOnPaymentDatePlusMarkup, "2", false, true));
        Task<PaymentSettlementResult> PayIn() => InTransaction(sp => sp.GetRequiredService<ISettlementService>().RegisterPaymentAsync(new PaymentSettlementRequest(
            company, partner, PartnerRole.Customer, "Finance.CashDocument", Interlocked.Increment(ref paymentSequence), "", "FX-SET", new DateOnly(2024, 1, 20), "EUR",
            4.96m, 1000m, 4960m, false, [new SettlementTarget(invoice, null)], false), Ct), company);
        Assert.Equal("FIN_FX_MONTH_REVALUED", (await Assert.ThrowsAsync<ErpException>(PayIn)).Code);
        var saved = await SendTo(company, new GetFxSettings());
        Assert.Equal((CrossRateRule.BnrOnPaymentDatePlusMarkup, "2.00", true), (saved.CrossCurrencyRule, saved.CrossCurrencyMarkupPercent,
            saved.BlockAllocationsInRevaluedMonth));
        await SendTo(company, new SaveFxSettings(CrossRateRule.BnrOnPaymentDate, "1", false, false));
        await PayIn();

        // Diferentele de curs din ianuarie: incasarea fata de valoarea de dinaintea reevaluarii (4.960 − 4.950).
        var differences = await SendTo(company, new GetFxDifferences(new DateOnly(2024, 1, 1), new DateOnly(2024, 1, 31)));
        var row = Assert.Single(differences.Items);
        Assert.Equal(((byte)1, "10.00", "765", "1000.00"), (row.Source, row.DifferenceRon, row.GlAccountCode, row.ForeignAmount));
        Assert.Equal(("10.00", "0.00", "10.00"), (differences.GainRon, differences.LossRon, differences.NetRon));

        // R123 (N5.6, SP-24): dupa unire, diferentele se gasesc pe partenerul pastrat, iar pozitia valutara ii poarta numele.
        var kept = await NewPartner();
        await Query<int>("UPDATE core.Partner SET Name = N'Client Valutar Păstrat SRL' WHERE Id = @Id; SELECT 1", new { Id = kept });
        await MergePartners(kept, partner, company);
        row = Assert.Single((await SendTo(company, new GetFxDifferences(new DateOnly(2024, 1, 1), new DateOnly(2024, 1, 31), PartnerId: kept))).Items);
        Assert.Equal((kept, "Client Valutar Păstrat SRL"), (row.PartnerId, row.PartnerName));
        Assert.Contains("Client Valutar Păstrat SRL", await ExposureNames(company, new DateOnly(2024, 1, 15)));
    }

    private async Task<IReadOnlyList<string>> ExposureNames(int company, DateOnly asOf)
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        return [.. (await connection.QueryAsync("fin.usp_FxExposure_Report", new { CompanyId = company, AsOf = asOf.ToDateTime(TimeOnly.MinValue) },
            commandType: System.Data.CommandType.StoredProcedure)).Select(r => (string)r.Name)];
    }

    private Task<T> SendTo<T>(int company, MediatR.IRequest<T> request) => Send(request, companyId: company);

    private async Task<(int Id, string Iban)> NewBankAccount()
    {
        var iban = Bank.StatementFiles.RomanianIban("RNCB", $"9{Guid.NewGuid().ToString("N")[..15].ToUpperInvariant()}");
        await using var connection = new SqlConnection(Database.ConnectionString);
        var bankAccountId = await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.CompanyBankAccount (CompanyId, Iban, BankName, Currency, IsDefault, IsActive, CreatedBy)
            VALUES (@CompanyId, @Iban, N'BCR', 'RON', 0, 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { CompanyId = Database.CompanyId, Iban = iban });
        var saved = await Send(new SaveTreasuryAccount(null, Contracts.Treasury.TreasuryAccountKind.Bank, Unique("BANCA-"), "Cont efecte", null, "RON", bankAccountId,
            null, null, null, null, null, null, Erp.Finance.Domain.Treasury.CashCloseMode.OnDemand, null, true, [], null));
        return (saved.Id, iban);
    }

    private async Task<IEnumerable<T>> QueryAll<T>(string sql, object parameters)
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        return await connection.QueryAsync<T>(sql, parameters);
    }
}
