using System.Xml.Linq;
using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application;
using Erp.Finance.Application.Bank;
using Erp.Finance.Application.Settlement;
using Erp.Finance.Application.Treasury;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Contracts.Treasury;
using Erp.Finance.Domain.Bank;
using Erp.Finance.Domain.Treasury;
using Erp.Finance.Tests.Bank;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// Legarea platilor din casa si banca de decontari (02.02, F1 4.1 pasul 5, F2 4.2 / 4.4, F3 4.2): chitanta, OP-ul si linia de extras sting
/// facturile indicate (SettlementRef „OI:id”) in tranzactia lor, stornarea le redeschide, iar avansurile raman nealocate.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SettlementTreasuryIntegrationTests : BankTestBase, IClassFixture<FinanceDatabase>
{
    private static long invoiceSequence = DateTime.UtcNow.Ticks % 1_000_000_000 + 500_000_000;

    public SettlementTreasuryIntegrationTests(FinanceDatabase database) : base(database)
    {
        Permissions.UnionWith([FinancePermissions.CashView, FinancePermissions.CashCreate, FinancePermissions.CashValidate, FinancePermissions.CashReverse,
            FinancePermissions.BankView, FinancePermissions.BankStatementImport, FinancePermissions.BankStatementReconcile,
            FinancePermissions.BankStatementValidate, FinancePermissions.BankStatementUnvalidate, FinancePermissions.PaymentOrderCreate,
            FinancePermissions.PaymentOrderValidate, FinancePermissions.PaymentOrderReverse, FinancePermissions.PartnerBalanceView]);
    }

    private async Task<(int Partner, int BankAccount, string Iban)> NewPartner()
    {
        var iban = StatementFiles.RomanianIban("BTRL", $"{Random.Shared.NextInt64(1_000_000_000_000_000, 9_999_999_999_999_999)}");
        var partner = await base.NewPartner(name: "Partener Plăți SRL", codePrefix: "PP-", address: "Str. Mică 2", city: "Sibiu", county: "SB");
        await using var connection = new SqlConnection(Database.ConnectionString);
        var account = await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.PartnerBankAccount (PartnerId, Iban, BankName, Currency, IsDefault, IsActive, CreatedBy)
            VALUES (@Partner, @Iban, N'Banca Transilvania', 'RON', 1, 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Partner = partner, Iban = iban });
        return (partner, account, iban);
    }

    private Task<long> Sale(int partner, decimal total) =>
        InTransaction(sp => sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync(new FacturaEmisa(Interlocked.Increment(ref invoiceSequence), partner,
            $"FV-{invoiceSequence}", Day, Day, "RON", 1m, total, total, 0, 0, false, false, null, false, [new InvoiceDueDate(Day.AddDays(15), total)], null, null,
            EInvoiceStatus.Accepted, null), Ct));

    private Task<long> Purchase(int partner, decimal total, EInvoiceStatus status = EInvoiceStatus.ReceivedFromSpv, string? supplierDocNo = null, int? company = null) =>
        InTransaction(sp => sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync(new FacturaFurnizorValidata(Interlocked.Increment(ref invoiceSequence),
            partner, $"FF-{invoiceSequence}", Day, Day, "RON", 1m, total, total, 0, 0, false, false, null, false, [new InvoiceDueDate(Day.AddDays(30), total)],
            null, null, status, null) { SupplierDocNo = supplierDocNo, CompanyId = company ?? Database.CompanyId }, Ct), company);

    private Task<decimal> Open(long id) => Query<decimal>("SELECT OpenAmount FROM fin.OpenItem WHERE Id = @Id", new { Id = id });

    private async Task<int> NewCash() =>
        (await Send(new SaveTreasuryAccount(null, TreasuryAccountKind.Cash, Unique("CASA-"), "Casa decontări", Database.HeadOfficeId, "RON", null, null,
            Database.CashierId, null, null, null, null, CashCloseMode.OnDemand, null, true, [new TreasuryCashierInput(Database.CashierId, true, null, null)], null)))
        .Id;

    [Fact]
    [Trait("Criteriu", "02.02-F3-A3")]
    public async Task A_cash_receipt_settles_the_indicated_invoice_and_its_reversal_reopens_it()
    {
        var (partner, _, _) = await NewPartner();
        var invoice = await Sale(partner, 300m);
        var cash = await NewCash();
        var draft = await Send(new SaveCashDocument(null, cash, CashDocumentKind.Receipt, Day, partner, null, null, null, null, null,
            [new CashLineInput(await OperationType("INC-CLIENT"), "300", null, TreasurySettlement.Reference([invoice]), null, null, null)], null), Database.CashierId);
        var validated = await Send(new ValidateCashDocument(draft.Id, draft.RowVersion), Database.CashierId);
        Assert.Equal(0m, await Open(invoice));

        await Send(new ReverseCashDocument(draft.Id, validated.RowVersion), Database.CashierId);
        Assert.Equal(300m, await Open(invoice));
        Assert.Equal(0m, Assert.Single(await Send(new GetPartnerBalance(partner, PartnerRole.Customer, Day.AddDays(60)))).Balance - 300m);
    }

    [Fact]
    public async Task A_customer_advance_stays_unallocated_until_an_invoice_consumes_it()
    {
        var (partner, _, _) = await NewPartner();
        var older = await Sale(partner, 100m);
        var cash = await NewCash();
        var draft = await Send(new SaveCashDocument(null, cash, CashDocumentKind.Receipt, Day, partner, null, null, null, null, null,
            [new CashLineInput(await OperationType("INC-AVANS-CLIENT"), "250", null, null, null, null, null)], null), Database.CashierId);
        await Send(new ValidateCashDocument(draft.Id, draft.RowVersion), Database.CashierId);
        Assert.Equal(100m, await Open(older)); // avansul nu stinge factura veche

        var newer = await Sale(partner, 400m);
        Assert.Equal(150m, await Open(newer)); // factura noua consuma avansul (FIFO, 4.1 pasul 3)
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-A8")]
    public async Task A_payment_order_settles_the_supplier_invoice_with_the_spv_warning_and_its_reversal_reopens_it()
    {
        var (account, _) = await NewBank();
        var (supplier, bankAccount, _) = await NewPartner();
        var invoice = await Purchase(supplier, 800m, EInvoiceStatus.NotReceivedFromSpv);
        var draft = await Send(new SavePaymentOrder(null, account, Day, Day, false, PaymentPurpose.Suppliers, supplier, null, bankAccount, null, null, null, null,
            null, null, [new PaymentOrderLineInput(await OperationType("PLATA-FURNIZOR"), "800", TreasurySettlement.Reference([invoice]), null, null)], null));

        var warning = await Assert.ThrowsAsync<ErpException>(() => Send(new ValidatePaymentOrder(draft.Id, draft.RowVersion)));
        Assert.Equal("FIN_OPEN_ITEM_NOT_IN_SPV_UNCONFIRMED", warning.Code);
        Assert.Equal(-800m, await Open(invoice)); // tranzactia OP-ului s-a anulat cu totul
        var validated = await Send(new ValidatePaymentOrder(draft.Id, draft.RowVersion, ConfirmWarnings: true));
        Assert.Equal(0m, await Open(invoice));
        // Confirmarea intra in audit, cu factura si avertizarea ei (F2 3.6 regula 4, F3 4.2).
        await ConfirmationIsAudited("Fin.PaymentOrder.Validate", draft.Id, invoice);

        await Send(new ReversePaymentOrder(draft.Id, validated.RowVersion));
        Assert.Equal(-800m, await Open(invoice));
    }

    private async Task ConfirmationIsAudited(string action, int id, long? invoice)
    {
        var changes = await Query<string>("SELECT TOP (1) Changes FROM core.AuditEntry WHERE Action = @Action AND EntityId = @Id ORDER BY Id DESC",
            new { Action = action, Id = id });
        Assert.Contains("confirmedInvoices", changes, StringComparison.OrdinalIgnoreCase);
        if (invoice is not { } confirmed)
        {
            Assert.DoesNotContain("UNCONFIRMED", changes, StringComparison.Ordinal);
            return;
        }

        Assert.Contains("FIN_OPEN_ITEM_NOT_IN_SPV_UNCONFIRMED", changes, StringComparison.Ordinal);
        Assert.Contains(await Query<string>("SELECT DocumentNo FROM fin.OpenItem WHERE Id = @Id", new { Id = confirmed }), changes, StringComparison.Ordinal);
    }

    /// <summary>
    /// R245: avertizarea confirmata la „OP nou” si la un document de casa intra si ea in audit; acordul trimis pentru o factura fara avertizari nu scrie una.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.02-F3-4.2")]
    public async Task A_warning_confirmed_on_a_new_order_or_a_cash_payment_is_audited_and_only_when_there_was_one()
    {
        var (account, iban) = await NewBank();
        var supplier = await NewPartner();
        var type = await OperationType("PLATA-FURNIZOR");
        var missing = await Purchase(supplier.Partner, 100m, EInvoiceStatus.NotReceivedFromSpv);
        var received = await Purchase(supplier.Partner, 100m);
        var imported = Assert.Single((await Import(account, StatementFiles.Camt053(iban, "RON", 9_000m,
            [new TestEntry(Day, -100m, Unique("CNF"), "Furnizor Test SRL", supplier.Iban, "Plata din internet banking")], "1"))).Statements);
        var line = (await Send(new GetBankStatement(imported.BankStatementId))).Lines.Single();
        var order = new CreatePaymentOrderFromStatementLine(line.Id, line.RowVersion, PaymentPurpose.Suppliers, supplier.Partner, null, supplier.BankAccount, null, null,
            [new PaymentOrderLineInput(type, "100", TreasurySettlement.Reference([missing]), null, null)]);
        Assert.Equal("FIN_OPEN_ITEM_NOT_IN_SPV_UNCONFIRMED", (await Assert.ThrowsAsync<ErpException>(() => Send(order))).Code);
        var created = await Send(order with { ConfirmWarnings = true });
        await ConfirmationIsAudited("Fin.PaymentOrder.CreateFromStatementLine", created.Id, missing);

        var cash = await NewCash();
        var funds = await CashDraft("INC-CLIENT", CashDocumentKind.Receipt, (await NewPartner()).Partner, "500", null);
        await Send(new ValidateCashDocument(funds.Id, funds.RowVersion, true), Database.CashierId);
        var missingToo = await Purchase(supplier.Partner, 100m, EInvoiceStatus.NotReceivedFromSpv);
        foreach (var (invoice, warned) in new[] { (missingToo, (long?)missingToo), (received, null) })
        {
            var paid = await CashDraft("PLATA-FURNIZOR", CashDocumentKind.CashOut, supplier.Partner, "100", TreasurySettlement.Reference([invoice]));
            await Send(new ValidateCashDocument(paid.Id, paid.RowVersion, true), Database.CashierId);
            await ConfirmationIsAudited("Fin.Cash.Validate", paid.Id, warned);
        }

        async Task<FinanceSaved> CashDraft(string operation, CashDocumentKind kind, int partner, string amount, string? reference) =>
            await Send(new SaveCashDocument(null, cash, kind, Day, partner, null, null, null, null, null,
                [new CashLineInput(await OperationType(operation), amount, null, reference, null, null, null)], null), Database.CashierId);
    }

    [Fact]
    public async Task A_bank_receipt_settles_the_invoice_and_unvalidating_then_revalidating_the_line_keeps_one_settlement()
    {
        var (partner, _, partnerIban) = await NewPartner();
        var invoice = await Sale(partner, 1200m);
        var (account, iban) = await NewBank();
        var imported = Assert.Single((await Import(account, StatementFiles.Camt053(iban, "RON", 0m,
            [new TestEntry(Day, 1200m, Unique("IN"), "Partener Plăți SRL", partnerIban, "plata factura")], "1"))).Statements);
        var line = Assert.Single((await Send(new GetBankStatement(imported.BankStatementId))).Lines);

        var explained = await Send(new ExplainBankStatementLine(line.Id, [new BankLinePartInput(await OperationType("INC-CLIENT"), "1200", partner, null,
            TreasurySettlement.Reference([invoice]), null, null, null, null, null, null)], line.RowVersion));
        var validated = Assert.Single(await Send(new ValidateBankStatementLines([new BankLineVersion(line.Id, explained.RowVersion)])));
        Assert.True(validated.Validated);
        Assert.Equal(0m, await Open(invoice));

        var undone = await Send(new UnvalidateBankStatementLine(line.Id, "Linie validată greșit", validated.RowVersion!));
        Assert.Equal(1200m, await Open(invoice));

        var again = Assert.Single(await Send(new ValidateBankStatementLines([new BankLineVersion(line.Id, undone.RowVersion)])));
        Assert.True(again.Validated);
        Assert.Equal(0m, await Open(invoice));
        Assert.Equal(0m, await Query<decimal>("SELECT SUM(OpenAmount) FROM fin.OpenItem WHERE SourceDocumentType = 'Finance.BankStatementLine' AND SourceDocumentId = @Id",
            new { line.Id }));
        Assert.Equal(1200m, -await Query<decimal>(
            "SELECT SUM(Amount) FROM fin.OpenItem WHERE SourceDocumentType = 'Finance.BankStatementLine' AND SourceDocumentId = @Id", new { line.Id }));
    }

    [Fact]
    public async Task Payment_orders_are_created_per_supplier_from_due_invoices_and_settle_them_when_validated()
    {
        var (account, _) = await NewBank();
        var (supplier, _, _) = await NewPartner();
        var first = await Purchase(supplier, 120m);
        var second = await Purchase(supplier, 80.50m);
        var (other, _, _) = await NewPartner();
        var third = await Purchase(other, 40m);

        var created = await Send(new CreatePaymentOrdersFromInvoices(account, [first, second, third]));
        Assert.Equal(2, created.Count);
        var order = await Send(new GetPaymentOrder(created[0]));
        Assert.Equal(("200.50", 2, $"OI:{first}"), (order.Amount, order.Lines.Count, order.Lines[0].SettlementRef));

        await Send(new ValidatePaymentOrder(order.Id, order.RowVersion));
        Assert.Equal((0m, 0m), (await Open(first), await Open(second)));

        // O factura blocata sau deja platita e refuzata, cu numele ei.
        var blocked = await Purchase(other, 10m);
        var version = await Query<byte[]>("SELECT RowVersion FROM fin.OpenItem WHERE Id = @Id", new { Id = blocked });
        Permissions.Add(FinancePermissions.OpenItemBlockPayment);
        await Send(new SetOpenItemPaymentBlock(blocked, true, version));
        var refused = await Assert.ThrowsAsync<ErpValidationException>(() => Send(new CreatePaymentOrdersFromInvoices(account, [blocked, first])));
        Assert.Contains("blocată la plată", refused.Errors["openItemIds"][0]);
        Assert.Contains("nu este o datorie deschisă", refused.Errors["openItemIds"][0]);
    }

    private async Task<SavePaymentOrder> OrderFor(int account, (int Partner, int BankAccount, string Iban) supplier, string amount, params long[] invoices) =>
        new(null, account, Day, Day, false, PaymentPurpose.Suppliers, supplier.Partner, null, supplier.BankAccount, null, null, null, null, null, null,
            [new PaymentOrderLineInput(await OperationType("PLATA-FURNIZOR"), amount, TreasurySettlement.Reference(invoices), null, null)], null);

    private async Task<string> InvoiceOnDraft(SavePaymentOrder order)
    {
        var refused = await Assert.ThrowsAsync<ErpException>(() => Send(order));
        Assert.Equal((ErpErrorKind.Conflict, "FIN_PAYMENT_ORDER_INVOICE_ON_DRAFT"), (refused.Kind, refused.Code));
        return refused.Message;
    }

    /// <summary>R245: doua ordine in ciorna pot imparti restul unei facturi, dar nu il pot depasi; Scadentarul nu o mai da deloc cat e pe o ciorna.</summary>
    [Fact]
    [Trait("Criteriu", "02.02-F2-3.6")]
    public async Task An_invoice_on_a_draft_order_enters_another_one_only_within_its_remaining_amount()
    {
        var (account, _) = await NewBank();
        var supplier = await NewPartner();
        var invoice = await Purchase(supplier.Partner, 100m);
        var number = await Query<string>("SELECT DocumentNo FROM fin.OpenItem WHERE Id = @Id", new { Id = invoice });
        async Task<bool> OnDraft() => Assert.Single(await Send(new GetDueItems(PartnerRole.Supplier, Day.AddDays(30))), i => i.OpenItemId == invoice).IsOnDraftOrder;
        Assert.False(await OnDraft());

        var part = await Send(await OrderFor(account, supplier, "60", invoice));
        Assert.True(await OnDraft());
        var rest = await Send(await OrderFor(account, supplier, "40", invoice));
        Assert.Contains($"Factura {number} este deja pe alt ordin de plată în ciornă", await InvoiceOnDraft(await OrderFor(account, supplier, "0.01", invoice)),
            StringComparison.Ordinal);
        Assert.Equal(2, await Query<int>("SELECT COUNT(*) FROM fin.PaymentOrder WHERE PartnerId = @Partner", new { supplier.Partner }));

        // Ordinul propriu nu se numara impotriva lui: aceeasi suma se salveaza din nou, una mai mare nu.
        await InvoiceOnDraft(await OrderFor(account, supplier, "40.01", invoice) with { Id = rest.Id, RowVersion = rest.RowVersion });
        rest = await Send(await OrderFor(account, supplier, "40", invoice) with { Id = rest.Id, RowVersion = rest.RowVersion });

        var fromInvoices = await Assert.ThrowsAsync<ErpValidationException>(() => Send(new CreatePaymentOrdersFromInvoices(account, [invoice])));
        Assert.Contains("este deja pe un ordin de plată în ciornă", Assert.Single(fromInvoices.Errors["openItemIds"]), StringComparison.Ordinal);

        // Dupa validare, plata e scazuta din rest si nu mai conteaza ca ciorna; dupa stergere, factura e iar libera.
        await Send(new ValidatePaymentOrder(rest.Id, rest.RowVersion));
        await InvoiceOnDraft(await OrderFor(account, supplier, "0.01", invoice));
        await Send(new DeletePaymentOrder(part.Id, part.RowVersion));
        Assert.False(await OnDraft());
        var created = Assert.Single(await Send(new CreatePaymentOrdersFromInvoices(account, [invoice])));
        Assert.Equal("60.00", (await Send(new GetPaymentOrder(created))).Amount);
    }

    /// <summary>R245: suma unei linii cu mai multe facturi le acopera pe rand, iar un ordin in alta moneda conteaza cu tot restul facturii.</summary>
    [Fact]
    [Trait("Criteriu", "02.02-F2-3.6")]
    public async Task A_line_with_several_invoices_covers_them_in_order_and_an_order_in_another_currency_covers_the_whole_rest()
    {
        var (account, _) = await NewBank();
        var supplier = await NewPartner();
        var (first, second, third) = (await Purchase(supplier.Partner, 100m), await Purchase(supplier.Partner, 100m), await Purchase(supplier.Partner, 100m));

        await Send(await OrderFor(account, supplier, "150", first, second, third));
        await InvoiceOnDraft(await OrderFor(account, supplier, "1", first));
        await InvoiceOnDraft(await OrderFor(account, supplier, "50.01", second));
        await Send(await OrderFor(account, supplier, "50", second));
        await Send(await OrderFor(account, supplier, "100", third));

        var (euro, _) = await NewBank("EUR");
        var foreign = await Purchase(supplier.Partner, 1_000m);
        await Send(await OrderFor(euro, supplier, "1", foreign));
        await InvoiceOnDraft(await OrderFor(account, supplier, "1", foreign));
    }

    /// <summary>R245: din doua ordine salvate deodata pentru aceeasi factura, al doilea asteapta sfarsitul primului si e refuzat.</summary>
    [Fact]
    [Trait("Criteriu", "02.02-F2-3.6")]
    public async Task Two_orders_saved_at_the_same_time_cannot_both_take_the_same_invoice()
    {
        var (account, _) = await NewBank();
        var supplier = await NewPartner();
        var invoice = await Purchase(supplier.Partner, 100m);
        var type = await OperationType("PLATA-FURNIZOR");
        var draft = new PaymentOrderDraft(null, account, Day, Day, false, PaymentOrderOrigin.PaymentOrders, PaymentPurpose.Suppliers, supplier.Partner, null,
            supplier.BankAccount, null, null, null, null, false, null, null, null, [new PaymentOrderLineRecord(1, type, TreasurySettlement.Reference([invoice]), 100m, null, null)], null);
        var free = await Purchase(supplier.Partner, 100m);
        await Send(await OrderFor(account, supplier, "60", free));
        var saved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = InTransaction(async sp =>
        {
            await sp.GetRequiredService<IPaymentOrderStore>().SaveAsync(Database.CompanyId, draft, 1, Ct);
            saved.SetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
            return true;
        });
        await saved.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);

        var second = InvoiceOnDraft(await OrderFor(account, supplier, "100", invoice));
        await Task.Delay(TimeSpan.FromSeconds(1), Ct);
        Assert.False(second.IsCompleted);
        // Blocarea tine numai facturile ordinului: altul, pentru o factura aflata deja pe o ciorna, nu asteapta.
        await Send(await OrderFor(account, supplier, "40", free)).WaitAsync(TimeSpan.FromSeconds(20), Ct);
        release.SetResult();
        await first;
        await second;
        Assert.Equal(3, await Query<int>("SELECT COUNT(*) FROM fin.PaymentOrder WHERE PartnerId = @Partner", new { supplier.Partner }));
    }

    /// <summary>
    /// R245: facturile ordinului se blocheaza cautate una cate una dupa cheie, oricate partide are tabela. Testul de mai sus prinde parcurgerea tabelei numai
    /// cand serverul alege planul acela; aici se citeste chiar planul procedurii, fara sa se execute.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.02-F2-3.6")]
    public async Task Saving_an_order_locks_its_invoices_by_key_and_never_scans_the_open_items()
    {
        // Conexiune proprie, in afara rezervei comune: SHOWPLAN ramane pornit pe ea.
        await using var connection = new SqlConnection(new SqlConnectionStringBuilder(Database.ConnectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync(Ct);
        await connection.ExecuteAsync("SET SHOWPLAN_XML ON;");
        var plan = XDocument.Parse(await connection.QuerySingleAsync<string>("""
            DECLARE @Lines fin.PaymentOrderLineList;
            EXEC fin.usp_PaymentOrder_Save @CompanyId = 1, @TreasuryAccountId = 1, @DocumentDate = '20260101', @RequestedExecutionDate = '20260101', @IsUrgent = 0,
                @Origin = 1, @Purpose = 1, @AllowFreeIban = 0, @Lines = @Lines, @UserId = 1;
            """));
        XNamespace ns = "http://schemas.microsoft.com/sqlserver/2004/07/showplan";

        var locking = Assert.Single(plan.Descendants(ns + "StmtSimple"),
            s => ((string?)s.Attribute("StatementText"))?.Contains("INSERT INTO @Invoices", StringComparison.Ordinal) == true);
        var access = Assert.Single(locking.Descendants(ns + "IndexScan"), s => (string?)s.Element(ns + "Object")?.Attribute("Table") == "[OpenItem]");
        Assert.Equal("[PK_OpenItem]", (string?)access.Element(ns + "Object")!.Attribute("Index"));
        Assert.True((bool?)access.Attribute("ForceSeek"));
        Assert.NotNull(access.Element(ns + "SeekPredicates"));
    }

    /// <summary>
    /// R245: si „OP nou” din extras refuza factura aflata pe un ordin in ciorna; dupa stergerea lui, plata stinge factura aleasa. O referinta scrisa altfel decat
    /// „OI:id” ar fi stinsa la validare fara sa se vada pe ciorna, deci nu se primeste.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.02-F2-3.6")]
    public async Task A_new_order_from_a_statement_line_refuses_an_invoice_that_is_on_a_draft_order()
    {
        var (account, iban) = await NewBank();
        var supplier = await NewPartner();
        // Cea nealeasa e inregistrata prima: alocarea automata, fara referinta, ar stinge-o pe ea.
        var older = await Purchase(supplier.Partner, 100m);
        var invoice = await Purchase(supplier.Partner, 100m, supplierDocNo: "TR 77");
        var draft = await Send(await OrderFor(account, supplier, "100", invoice));
        var imported = Assert.Single((await Import(account, StatementFiles.Camt053(iban, "RON", 9_000m,
            [new TestEntry(Day, -100m, Unique("NOP"), "Furnizor Test SRL", supplier.Iban, "Plata din internet banking")], "1"))).Statements);
        var line = (await Send(new GetBankStatement(imported.BankStatementId))).Lines.Single();
        var type = await OperationType("PLATA-FURNIZOR");
        CreatePaymentOrderFromStatementLine NewOrder(string reference) => new(line.Id, line.RowVersion, PaymentPurpose.Suppliers, supplier.Partner, null,
            supplier.BankAccount, null, null, [new PaymentOrderLineInput(type, "100", reference, null, null)]);

        var refused = await Assert.ThrowsAsync<ErpException>(() => Send(NewOrder(TreasurySettlement.Reference([invoice]))));
        Assert.Equal("FIN_PAYMENT_ORDER_INVOICE_ON_DRAFT", refused.Code);
        foreach (var reference in new[] { $"Factura OI:{invoice}", $"OI:{invoice} OI:{older}", $"OI:{invoice},OI:{invoice}" })
        {
            await Assert.ThrowsAsync<ErpValidationException>(() => Send(NewOrder(reference)));
        }

        await Send(new DeletePaymentOrder(draft.Id, draft.RowVersion));
        var created = await Send(NewOrder(TreasurySettlement.Reference([invoice])));
        Assert.Equal("Plata fact. TR 77", await Remittance(created.Id));
        Assert.Equal((0m, -100m), await Query<(decimal, decimal)>(
            "SELECT (SELECT OpenAmount FROM fin.OpenItem WHERE Id = @A), (SELECT OpenAmount FROM fin.OpenItem WHERE Id = @B)", new { A = invoice, B = older }));
    }

    private Task<string?> Remittance(int order) => Query<string?>("SELECT RemittanceInfo FROM fin.PaymentOrder WHERE Id = @Id", new { Id = order });

    /// <summary>
    /// R245: partida tine si numarul scris de furnizor, dupa care se recunoaste factura in extras, iar detaliile platii spun numerele facturilor, nu
    /// referintele lor interne: al furnizorului, daca se stie, altfel al inregistrarii. Textul liber ramane cum e scris, iar cel completat de utilizator la fel.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.02-F2-3.6")]
    public async Task The_supplier_number_reaches_the_open_item_and_the_payment_details_name_the_invoices()
    {
        var (account, _) = await NewBank();
        var supplier = await NewPartner();
        var known = await Purchase(supplier.Partner, 100m, supplierDocNo: "TR 77");
        var unknown = await Purchase(supplier.Partner, 50m);
        var items = await Send(new GetOpenItems(supplier.Partner, PartnerRole.Supplier));
        Assert.Equal(["TR 77", null], new[] { known, unknown }.Select(id => items.Single(i => i.OpenItemId == id).SupplierDocNo));
        var internalNo = items.Single(i => i.OpenItemId == unknown).DocumentNo;

        var both = await OrderFor(account, supplier, "10", known, unknown);
        var order = await Send(both);
        Assert.Equal($"Plata fact. TR 77, {internalNo}", await Remittance(order.Id));
        // Si linia ordinului arata omului numerele, nu referintele interne.
        Assert.Equal($"TR 77, {internalNo}", Assert.Single((await Send(new GetPaymentOrder(order.Id))).Lines).InvoiceText);
        Assert.Equal("Avans contract", await Remittance((await Send(both with { RemittanceInfo = "Avans contract" })).Id));
        var typed = both with { Lines = [both.Lines[0] with { SettlementRef = "PF 12" }] };
        var free = await Send(typed);
        Assert.Equal("Plata fact. PF 12", await Remittance(free.Id));
        Assert.Equal("PF 12", Assert.Single((await Send(new GetPaymentOrder(free.Id))).Lines).InvoiceText);
        // Refuzul numeste factura cu ambele numere: cel scris de furnizor, dupa care se cauta in extras, si cel intern.
        var draft = await Assert.ThrowsAsync<ErpException>(async () => await Send(await OrderFor(account, supplier, "100", known)));
        Assert.Contains($"Factura TR 77 ({items.Single(i => i.OpenItemId == known).DocumentNo}) este deja pe alt ordin", draft.Message, StringComparison.Ordinal);

        var other = await Purchase(supplier.Partner, 30m, supplierDocNo: "TR 78");
        var fromInvoices = Assert.Single(await Send(new CreatePaymentOrdersFromInvoices(account, [other])));
        Assert.Equal("Plata fact. TR 78", await Remittance(fromInvoices));
    }

    /// <summary>
    /// R251: ordinul de plata, documentul de casa si partea liniei de extras isi arata facturile cu numarul lor, si dupa ce s-au stins; o partida a altei firme
    /// ramane cum e scrisa (SP-25), iar textul liber la fel.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.02-F2-3.6")]
    public async Task Every_payment_document_names_its_invoices_by_number_but_never_those_of_another_company()
    {
        var (account, iban) = await NewBank();
        var supplier = await NewPartner();
        var (known, unknown) = (await Purchase(supplier.Partner, 100m, supplierDocNo: "TR 77"), await Purchase(supplier.Partner, 50m));
        var abroad = await Purchase(supplier.Partner, 40m, supplierDocNo: "TR 99", company: Database.OtherCompanyId);
        var internalNo = await Query<string>("SELECT DocumentNo FROM fin.OpenItem WHERE Id = @Id", new { Id = unknown });
        var expected = new (string Reference, string Text)[]
        {
            (TreasurySettlement.Reference([known, unknown]), $"TR 77, {internalNo}"), (TreasurySettlement.Reference([abroad]), $"OI:{abroad}"), ("PF 12,PF 13", "PF 12,PF 13"),
        };

        var pay = await OrderFor(account, supplier, "10", known);
        var (cash, cashPayment) = (await NewCash(), await OperationType("PLATA-FURNIZOR"));
        var imported = Assert.Single((await Import(account, StatementFiles.Camt053(iban, "RON", 0m,
            [new TestEntry(Day, 100m, Unique("NUM"), "Partener Plăți SRL", supplier.Iban, "restituire")], "1"))).Statements);
        var line = Assert.Single((await Send(new GetBankStatement(imported.BankStatementId))).Lines);
        var (receipt, version) = (await OperationType("INC-CLIENT"), line.RowVersion);
        foreach (var (reference, text) in expected)
        {
            var order = await Send(pay with { Lines = [pay.Lines[0] with { SettlementRef = reference }] });
            Assert.Equal((reference, text), Named((await Send(new GetPaymentOrder(order.Id))).Lines, l => (l.SettlementRef, l.InvoiceText)));

            var paid = await Send(new SaveCashDocument(null, cash, CashDocumentKind.CashOut, Day, supplier.Partner, null, null, null, null, null,
                [new CashLineInput(cashPayment, "10", null, reference, null, null, null)], null), Database.CashierId);
            Assert.Equal((reference, text), Named((await Send(new GetCashDocument(paid.Id), Database.CashierId)).Lines, l => (l.SettlementRef, l.InvoiceText)));

            version = (await Send(new ExplainBankStatementLine(line.Id, [new BankLinePartInput(receipt, "100", supplier.Partner, null, reference, null, null, null, null,
                null, null)], version))).RowVersion;
            Assert.Equal((reference, text), Named((await Send(new GetBankStatementLine(line.Id))).Parts, p => (p.SettlementRef, p.InvoiceText)));
        }

        static (string?, string?) Named<T>(IReadOnlyList<T> lines, Func<T, (string?, string?)> names) => names(Assert.Single(lines));

        // O referinta amestecata nu se mai poate salva (3.6 regula 8), dar poate exista dinainte: partea scrisa de mana se pastreaza, si cand seamana cu un Id.
        Task<string?> Text(string? reference, int? company = null) => Query<string?>("SELECT InvoiceText FROM fin.fn_OpenItem_RefText(@Company, @Reference)",
            new { Company = company ?? Database.CompanyId, Reference = reference });
        Assert.Equal($"TR 77, FA-{unknown}", await Text($"OI:{known},FA-{unknown}"));
        Assert.Equal($"FA-{unknown},PF 12", await Text($"FA-{unknown},PF 12"));
        Assert.Equal($"OI:{known}", await Text($"OI:{known}", Database.OtherCompanyId));
        Assert.Null(await Text(null));
    }
}
