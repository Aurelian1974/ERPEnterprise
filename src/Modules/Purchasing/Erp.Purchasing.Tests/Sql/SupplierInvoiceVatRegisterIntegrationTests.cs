using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Application.Periods;
using Erp.Finance.Application.Settlement;
using Erp.Finance.Contracts.Periods;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Infrastructure.Events;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// TVA-ul facturii de furnizor de la Achiziții până la închiderea lunii (R209; 02.04 A5 4.7, 02.02 C4 3.1-3.4): jurnalul de cumpărări are baza, TVA-ul și TVA-ul dedus ale
/// fiecărui fel de linie, iar pasul VAT_CLOSING (4427 și 4426 față de D300) nu găsește nicio diferență. Firma și luna sunt ale clasei, deci fiecare test verifică
/// și ce au lăsat celelalte.
/// </summary>
[Trait("Category", "Integration")]
[Trait("Criteriu", "02.02-C4-A2")]
public sealed class SupplierInvoiceVatRegisterIntegrationTests : InvoiceAccountingTestBase, IClassFixture<PurchasingDatabase>
{
    public SupplierInvoiceVatRegisterIntegrationTests(PurchasingDatabase database) : base(database) =>
        Permissions.UnionWith([PurchasingPermissions.InvoiceDecideDifferences, PurchasingPermissions.InvoiceReverse]);

    private sealed record JournalRow(string Type, decimal Base, decimal Vat, decimal? Deductible, bool OnCollection);

    /// <summary>Rândurile facturii din registrul de TVA (nu și cele devenite exigibile la plată), după tipul de operațiune.</summary>
    private Task<IReadOnlyList<JournalRow>> Journal(long invoiceId) => QueryList<JournalRow>("""
        SELECT CAST(OperationTypeCode AS varchar(20)) AS Type, BaseRon AS Base, VatRon AS Vat, DeductibleVatRon AS Deductible, IsVatOnCollection AS OnCollection
        FROM fin.VatEntry WHERE SourceDocumentType = @type AND SourceDocumentId = @invoiceId AND ParentVatEntryId IS NULL ORDER BY OperationTypeCode;
        """, new { type = FacturaFurnizorValidata.DocumentType, invoiceId });

    /// <summary>Baza, TVA-ul și TVA-ul dedus devenite exigibile la plățile facturii (rândurile copil), adunate.</summary>
    private Task<(decimal Base, decimal Vat, decimal Deductible)> Exigible(long invoiceId) => Query<(decimal, decimal, decimal)>("""
        SELECT ISNULL(SUM(BaseRon), 0), ISNULL(SUM(VatRon), 0), ISNULL(SUM(DeductibleVatRon), 0)
        FROM fin.VatEntry WHERE SourceDocumentType = @type AND SourceDocumentId = @invoiceId AND ParentVatEntryId IS NOT NULL;
        """, new { type = FacturaFurnizorValidata.DocumentType, invoiceId });

    private sealed record ExigibleRow(string Type, decimal Base, decimal Vat, decimal Deductible);

    /// <summary>Ce a devenit exigibil din documentele date (factura și notele ei), adunat pe tip de operațiune; tipurile rămase la 0 lipsesc.</summary>
    private Task<IReadOnlyList<ExigibleRow>> ExigibleByType(params long[] documents) => QueryList<ExigibleRow>("""
        SELECT CAST(OperationTypeCode AS varchar(20)) AS Type, SUM(BaseRon) AS Base, SUM(VatRon) AS Vat, SUM(DeductibleVatRon) AS Deductible
        FROM fin.VatEntry WHERE SourceDocumentType = @type AND SourceDocumentId IN @documents AND ParentVatEntryId IS NOT NULL
        GROUP BY OperationTypeCode HAVING SUM(BaseRon) <> 0 OR SUM(VatRon) <> 0 OR SUM(DeductibleVatRon) <> 0 ORDER BY OperationTypeCode;
        """, new { type = FacturaFurnizorValidata.DocumentType, documents });

    private Task<int> ReducedRate() => Query<int>("SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] = 11 AND ValidTo IS NULL ORDER BY Id");

    /// <summary>
    /// Nota de credit (FS-FF) pe toată linia dată a facturii, la data dată (implicit azi), contată ca de Worker; cu <paramref name="postedFirst"/>, contată
    /// înainte să aibă partidă, cum face „Contează acum”.
    /// </summary>
    private async Task<long> CreditLine(int supplier, long invoiceId, short number, DateOnly? date = null, bool queued = false, bool postedFirst = false)
    {
        var line = (await Send(new GetSupplierInvoice(invoiceId))).Lines.Single(l => l.LineNumber == number);
        var note = await Send(new GenerateSupplierCreditNote(await TransactionId("FS-FF"),
            [new GenerationPick(PurchaseDocumentTypes.SupplierInvoice, invoiceId, line.Id, line.Qty, null, null)], HeaderOn(Unique("NC "), date ?? Today, await CostCenter())));
        await Send(new ValidateSupplierInvoice(note.Id));
        if (postedFirst)
        {
            await PostAccounting();
            Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM fin.JournalEntry WHERE SourceDocumentType = @type AND SourceDocumentId = @Id",
                new { type = FacturaFurnizorValidata.DocumentType, note.Id }));
            Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fin.OpenItem WHERE SourceDocumentType = @type AND SourceDocumentId = @Id",
                new { type = FacturaFurnizorValidata.DocumentType, note.Id }));
        }

        await Settle(supplier, queued);
        return note.Id;
    }

    private async Task<int> Paid(int supplier, long invoiceId, decimal amount)
    {
        var payment = await Pay(supplier, invoiceId, amount);
        await Settle(supplier);
        return payment;
    }

    private async Task Undo(int supplier, int payment)
    {
        await InTransaction(sp => sp.GetRequiredService<ISettlementService>().ReversePaymentAsync(Database.CompanyId, "Finance.CashDocument", payment, null, Today, Ct));
        await Settle(supplier);
    }

    /// <summary>Pasul VAT_CLOSING al lunii curente: soldurile 4427 și 4426 sunt exact TVA-ul colectat și cel dedus din D300.</summary>
    private async Task AssertVatClosingMatches()
    {
        var start = new DateOnly(Today.Year, Today.Month, 1);
        await InTransaction(async sp =>
        {
            // Anul existent se întoarce neschimbat.
            await sp.GetRequiredService<IAccountingPeriodStore>().CreateYearAsync(Database.CompanyId, Today.Year, new DateOnly(Today.Year, 1, 1),
                new DateOnly(Today.Year, 12, 31), 1, Database.AdminId, Ct);
            var check = sp.GetServices<IPeriodCloseCheck>().Single(c => c.Code == "VAT_CLOSING");
            var result = await check.RunAsync(Database.CompanyId, start, start.AddMonths(1).AddDays(-1), Ct);
            Assert.True(result.Outcome == CloseCheckOutcome.Ok, result.Summary + " " + string.Join(" | ", result.Issues.Select(i => i.Message)));
        });
    }

    private static SupplierInvoiceLineInput Line(int item, int uom, decimal net, string? type = null, decimal? deductible = null, int? vatRate = null, byte? asset = null) =>
        new(null, item, uom, 1m, net, null, vatRate, type, deductible, null, null, null, null, asset);

    /// <summary>O factură de servicii validată (FF-MAN) cu liniile date, contată ca de Worker.</summary>
    private async Task<long> Invoice(int supplier, params SupplierInvoiceLineInput[] lines)
    {
        var saved = await Send(new SaveSupplierInvoice(null, await TransactionId("FF-MAN"), supplier, "RON", HeaderOn(Unique("TV "), Today, await CostCenter()), lines, null, null));
        await Send(new ValidateSupplierInvoice(saved.Id));
        await Settle(supplier);
        return saved.Id;
    }

    private async Task<int> SupplierWithVatOnCollection()
    {
        var supplier = await NewSupplier();
        await Execute("UPDATE core.Partner SET VatOnCollection = 1 WHERE Id = @supplier", new { supplier });
        return supplier;
    }

    [Fact]
    public async Task Lines_with_different_deductibility_and_an_inactive_supplier_reach_the_register_with_the_vat_really_deducted()
    {
        var supplier = await NewSupplier();
        var (item, uom) = await ServiceItem();
        // Aceeași cotă, deduceri diferite: un singur rând, cu 21 + 10,50 lei deduși din 42.
        var invoice = await Invoice(supplier, Line(item, uom, 100m), Line(item, uom, 100m, deductible: 50m));
        Assert.Equal([new JournalRow("A-S21", 200m, 42m, 31.50m, false)], await Journal(invoice));
        Assert.Equal(31.50m, (await Balances(invoice))["4426"]);

        // Furnizorul inactiv: tot TVA-ul e pe cheltuială, dar baza și TVA-ul rămân în jurnal.
        var inactive = await NewSupplier();
        await Execute("UPDATE core.Partner SET AnafInactive = 1 WHERE Id = @inactive", new { inactive });
        var notDeducted = await Invoice(inactive, Line(item, uom, 100m));
        Assert.Equal([new JournalRow("A-NOD", 100m, 21m, 0m, false)], await Journal(notDeducted));
        Assert.DoesNotContain("4426", (await Balances(notDeducted)).Keys);
        // În D300 ajunge numai baza lor: rândul achizițiilor scutite nu are câmp de taxă.
        Assert.Equal(["BASE"], await QueryList<string>("""
            SELECT CAST(m.[Column] AS varchar(20)) FROM fin.TaxFormRowMapping AS m JOIN fin.TaxFormVersion AS f ON f.Id = m.FormVersionId
            WHERE f.FormCode = 'D300' AND f.ValidTo IS NULL AND m.OperationTypeCode = 'A-NOD'
            """));
        await AssertVatClosingMatches();
    }

    [Fact]
    public async Task An_advance_settled_down_to_a_zero_base_keeps_the_vat_of_each_line_and_corrects_the_deducted_vat()
    {
        var supplier = await NewSupplier();
        var (item, uom) = await ServiceItem();
        var order = await SentOrder(supplier, await NewWarehouse(), OrderLine(item, uom, 1m, 200m));
        var header = HeaderOn(Unique("AV "), Today, await CostCenter());
        var advance = await Send(new CreateAdvanceInvoice(order.Header.Id, item, 200m, null, header));
        await Send(new ValidateSupplierInvoice(advance.Id));

        // Factura finală: serviciul de 200, dedus 50%, minus avansul de 200 (dedus integral la primirea lui).
        header = header with { SupplierDocNo = Unique("FF ") };
        var final = await Send(new GenerateSupplierInvoice(await TransactionId("FF-CF"), [OrderPick(order.Header.Id, order.Lines[0].Id, 1m)], header));
        var draft = await Send(new GetSupplierInvoice(final.Id));
        await Send(new SaveSupplierInvoice(final.Id, null, supplier, null, header, [.. draft.Lines.Select(l => new SupplierInvoiceLineInput(l.Id, l.ItemVariantId, null, l.Qty,
            200m, null, null, null, l.LineKind == InvoiceLineKind.AdvanceSettlement ? null : 50m, null, null, null))], null, draft.Header.RowVersion));
        var saved = await Send(new GetSupplierInvoice(final.Id));
        Assert.Equal((0m, 0m), (saved.Header.NetAmountRon, saved.Header.VatAmountRon));
        // Fiecare linie are TVA-ul ei, deși baza cotei e 0.
        Assert.Equal([-42m, 42m], saved.Lines.Select(l => l.VatAmountRon).Order());
        await Send(new ValidateSupplierInvoice(final.Id));
        await Settle(supplier);

        Assert.Equal([new JournalRow("A-S21", 200m, 42m, 42m, false)], await Journal(advance.Id));
        Assert.Equal([new JournalRow("A-S21", 0m, 0m, -21m, false)], await Journal(final.Id));
        var balances = await Balances(advance.Id, final.Id);
        Assert.Equal((0m, 21m, 221m), (balances["4091"], balances["4426"], balances["628"]));
        // Factura finală corectează numai deducerea, deci în D394 se numără și se declară doar avansul.
        await using (var connection = new SqlConnection(Database.ConnectionString))
        {
            var partner = (await connection.QueryAsync("EXEC fin.usp_VatRegister_ByPartner @CompanyId = @CompanyId, @From = @from, @To = @to",
                new { Database.CompanyId, from = Today, to = Today })).Single(r => (int)r.PartnerId == supplier);
            Assert.Equal((1, 200m, 42m), ((int)partner.Documents, (decimal)partner.BaseRon, (decimal)partner.VatRon));
        }

        await AssertVatClosingMatches();
    }

    [Theory]
    [InlineData(null, 2.10, 1.05)]
    [InlineData(1.07, 2.12, 1.07)]
    public async Task With_lines_of_both_signs_the_rounding_difference_stays_on_the_line_with_the_largest_value(double? documentVat, double largestLineVat, double headerVat)
    {
        var supplier = await NewSupplier();
        var (item, uom) = await ServiceItem();
        var order = await SentOrder(supplier, await NewWarehouse(), OrderLine(item, uom, 1m, 10.03m));
        var header = HeaderOn(Unique("AV "), Today, await CostCenter());
        var advance = await Send(new CreateAdvanceInvoice(order.Header.Id, item, 5.01m, null, header));
        await Send(new ValidateSupplierInvoice(advance.Id));
        header = header with { SupplierDocNo = Unique("FF ") };
        var final = await Send(new GenerateSupplierInvoice(await TransactionId("FF-CF"), [OrderPick(order.Header.Id, order.Lines[0].Id, 1m)], header));
        if (documentVat is { } given)
        {
            // TVA-ul de pe documentul furnizorului, în toleranță, se împarte la fel.
            var draft = await Send(new GetSupplierInvoice(final.Id));
            await Send(new SaveSupplierInvoice(final.Id, null, supplier, null, header, [.. draft.Lines.Select(l => new SupplierInvoiceLineInput(l.Id, l.ItemVariantId, null,
                l.Qty, l.UnitPrice, null, null, null, null, null, null, null))], [new InvoiceVatInput(draft.Lines[0].VatRateId, null, (decimal)given)], draft.Header.RowVersion));
        }

        // 10,03 și −5,01 la 21%: 2,11 și −1,05 pe linii, 1,05 pe baza de 5,02 (sau 1,07 pe document); diferența e pe linia de 10,03.
        var saved = await Send(new GetSupplierInvoice(final.Id));
        Assert.Equal([(-5.01m, -1.05m), (10.03m, (decimal)largestLineVat)], saved.Lines.Select(l => (l.NetAmount, l.VatAmount)).Order());
        Assert.Equal((5.02m, (decimal)headerVat), (saved.Header.NetAmount, saved.Header.VatAmount));
        await Send(new ValidateSupplierInvoice(final.Id));
        await Settle(supplier);
        Assert.Equal([new JournalRow("A-S21", 5.02m, (decimal)headerVat, (decimal)headerVat, false)], await Journal(final.Id));
        await AssertVatClosingMatches();
    }

    [Fact]
    public async Task Goods_and_a_fixed_asset_received_before_the_invoice_enter_the_register_with_their_base()
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (goods, uom) = await NewStockItem();
        var received = await ReceiptFrom(await SentOrder(supplier, warehouse, OrderLine(goods, uom, 10m, 10m)), 10m);
        var goodsInvoice = await InvoiceFrom(received, 10m, null);
        // Marfa: TVA-ul e cel al NIR-ului (408 = 4428), nu o componentă Vat; rândul are totuși baza și TVA-ul facturii.
        Assert.Equal([new JournalRow("A-S21", 100m, 21m, 21m, false)], await Journal(goodsInvoice));

        // Mijlocul fix recepționat înaintea facturii, dedus 50%: valoarea e pe 231, nu în componentele de cheltuială.
        var (asset, assetUom) = await ServiceItem();
        var saved = await Send(new SaveGoodsReceipt(null, await TransactionId("NIR-MAN"), supplier, null, warehouse, Today, null, SupplierDocKind.DeliveryNote, Unique("AV "),
            Today, null, [new GoodsReceiptLineInput(null, asset, assetUom, 1m, null, 1000m, null, null, null, null, false, null, null, null, 1)], null));
        await Send(new ValidateGoodsReceipt(saved.Id));
        var assetReceipt = await Send(new GetGoodsReceipt(saved.Id));
        Assert.Equal((byte)1, assetReceipt.Lines[0].NonStockAssetKind);
        var assetInvoice = await InvoiceFrom(assetReceipt, 1m, 50m);
        Assert.Equal([new JournalRow("A-S21", 1000m, 210m, 105m, false)], await Journal(assetInvoice));
        Assert.Equal(105m, (await Balances(assetInvoice))["4426"]);
        await AssertVatClosingMatches();
    }

    /// <summary>Factura validată a liniei NIR-ului (FF-NIR), cu deductibilitatea dată, contată ca de Worker.</summary>
    private async Task<long> InvoiceFrom(GoodsReceiptDetail receipt, decimal qty, decimal? deductible)
    {
        var header = HeaderOn(Unique("FN "), Today, await CostCenter());
        var generated = await Send(new GenerateSupplierInvoice(await TransactionId("FF-NIR"),
            [new GenerationPick(PurchaseDocumentTypes.GoodsReceipt, receipt.Header.Id, receipt.Lines[0].Id, qty, null, null)], header));
        if (deductible is not null)
        {
            var draft = await Send(new GetSupplierInvoice(generated.Id));
            var line = draft.Lines.Single();
            await Send(new SaveSupplierInvoice(generated.Id, null, draft.Header.PartnerId, null, header, [new SupplierInvoiceLineInput(line.Id, line.ItemVariantId, null, line.Qty,
                line.UnitPrice, null, null, null, deductible, null, null, null)], null, draft.Header.RowVersion));
        }

        await Send(new ValidateSupplierInvoice(generated.Id));
        await Settle(receipt.Header.PartnerId);
        return generated.Id;
    }

    [Fact]
    public async Task Reverse_charge_is_declared_on_both_sides_and_stays_outside_the_vat_on_collection_system()
    {
        var (item, uom) = await ServiceItem();
        // Factura mixtă a unui furnizor cu TVA la încasare: numai rândul cu TVA datorat lui așteaptă plata.
        var supplier = await SupplierWithVatOnCollection();
        var mixed = await Invoice(supplier, Line(item, uom, 1000m), Line(item, uom, 500m, type: "A-AE"));
        Assert.Equal([new JournalRow("A-AE", 500m, 105m, 105m, false), new JournalRow("A-S21", 1000m, 210m, 210m, true)], await Journal(mixed));
        var balances = await Balances(mixed);
        Assert.Equal((-1710m, 210m, 105m, -105m), (balances["401"], balances["4428"], balances["4426"], balances["4427"]));
        await AssertVatClosingMatches();

        // Factura numai cu taxare inversă a aceluiași furnizor se autolichidează la data ei, fără 4428.
        var reverse = await Invoice(supplier, Line(item, uom, 1000m, type: "A-AE"));
        Assert.Equal([new JournalRow("A-AE", 1000m, 210m, 210m, false)], await Journal(reverse));
        balances = await Balances(reverse);
        Assert.Equal((-1000m, 210m, -210m, false), (balances["401"], balances["4426"], balances["4427"], balances.ContainsKey("4428")));
        await AssertVatClosingMatches();

        // Plata integrală a facturii mixte aduce pe 4426 numai TVA-ul amânat.
        await Pay(supplier, mixed, 1710m);
        await Settle(supplier);
        Assert.Equal((1000m, 210m, 210m), await Exigible(mixed));
        balances = await Balances(mixed);
        Assert.Equal((0m, 315m), (balances["4428"], balances["4426"]));
        await AssertVatClosingMatches();
    }

    [Fact]
    public async Task Vat_on_collection_with_different_deductibility_becomes_due_with_each_payment_and_comes_back_when_the_payment_is_undone()
    {
        var supplier = await SupplierWithVatOnCollection();
        var (item, uom) = await ServiceItem();
        var invoice = await Invoice(supplier, Line(item, uom, 100m), Line(item, uom, 100m, deductible: 50m));
        Assert.Equal([new JournalRow("A-S21", 200m, 42m, 31.50m, true)], await Journal(invoice));
        Assert.Equal(31.50m, (await Balances(invoice))["4428"]);
        await AssertVatClosingMatches();

        // Jumătate din factură plătită: jumătate din bază, din TVA și din TVA-ul dedus.
        await Pay(supplier, invoice, 121m);
        await Settle(supplier);
        Assert.Equal((100m, 21m, 15.75m), await Exigible(invoice));
        await AssertVatClosingMatches();

        var second = await Pay(supplier, invoice, 121m);
        await Settle(supplier);
        Assert.Equal((200m, 42m, 31.50m), await Exigible(invoice));
        var balances = await Balances(invoice);
        Assert.Equal((0m, 31.50m), (balances["4428"], balances["4426"]));
        await AssertVatClosingMatches();

        // Plata a doua desfăcută: rămâne exact ce era după prima.
        await InTransaction(sp => sp.GetRequiredService<ISettlementService>().ReversePaymentAsync(Database.CompanyId, "Finance.CashDocument", second, null, Today, Ct));
        await Settle(supplier);
        Assert.Equal((100m, 21m, 15.75m), await Exigible(invoice));
        balances = await Balances(invoice);
        Assert.Equal((15.75m, 15.75m), (balances["4428"], balances["4426"]));
        await AssertVatClosingMatches();
    }

    [Fact]
    public async Task Vat_on_collection_with_two_rates_makes_the_same_part_of_each_rate_due_and_the_last_payment_brings_exactly_the_invoice()
    {
        var supplier = await SupplierWithVatOnCollection();
        var (item, uom) = await ServiceItem();
        var invoice = await Invoice(supplier, Line(item, uom, 100m), Line(item, uom, 100m, vatRate: await ReducedRate()));
        Assert.Equal([new JournalRow("A-S11", 100m, 11m, 11m, true), new JournalRow("A-S21", 100m, 21m, 21m, true)], await Journal(invoice));

        // 1,16 din 232 lei: fiecare cotă își rotunjește partea ei, 0,06 + 0,11 (R207).
        await Paid(supplier, invoice, 1.16m);
        Assert.Equal([new ExigibleRow("A-S11", 0.50m, 0.06m, 0.06m), new ExigibleRow("A-S21", 0.50m, 0.11m, 0.11m)], await ExigibleByType(invoice));
        await AssertVatClosingMatches();

        // Până la 58 lei: un sfert din fiecare cotă, fără urma rotunjirii de dinainte.
        await Paid(supplier, invoice, 56.84m);
        ExigibleRow[] quarter = [new ExigibleRow("A-S11", 25m, 2.75m, 2.75m), new ExigibleRow("A-S21", 25m, 5.25m, 5.25m)];
        Assert.Equal(quarter, await ExigibleByType(invoice));

        var last = await Paid(supplier, invoice, 174m);
        Assert.Equal([new ExigibleRow("A-S11", 100m, 11m, 11m), new ExigibleRow("A-S21", 100m, 21m, 21m)], await ExigibleByType(invoice));
        await AssertVatClosingMatches();

        await Undo(supplier, last);
        Assert.Equal(quarter, await ExigibleByType(invoice));
        await AssertVatClosingMatches();
    }

    /// <summary>
    /// Nota de credit pe toată linia a doua (altă cotă sau altă deducere decât media facturii), înainte de plată sau între plăți: după ultima plată a devenit exigibil exact
    /// ce arată documentele, adică linia rămasă, 100 + 21; desfacerea ultimei plăți dă înapoi numai ce a făcut ea exigibil.
    /// </summary>
    [Theory]
    [InlineData(true, 0)]
    [InlineData(true, 116)]
    [InlineData(false, 0)]
    [InlineData(false, 58)]
    public async Task Vat_on_collection_after_a_credit_note_ends_with_exactly_the_documents(bool otherRate, int paidBefore)
    {
        var supplier = await SupplierWithVatOnCollection();
        var (item, uom) = await ServiceItem();
        var invoice = await Invoice(supplier, Line(item, uom, 100m), otherRate ? Line(item, uom, 100m, vatRate: await ReducedRate()) : Line(item, uom, 100m, deductible: 50m));
        if (paidBefore > 0)
        {
            await Paid(supplier, invoice, paidBefore);
        }

        var before = await ExigibleByType(invoice);
        var note = await CreditLine(supplier, invoice, 2);
        // Nota scade neexigibilul cotei ei; la jumătate plătită, celălalt sfert de 11% e deja exigibil, deci iese cu minus la nota ei (R207).
        var after = otherRate && paidBefore == 116 ? [new ExigibleRow("A-S21", 50m, 10.50m, 10.50m)] : before;
        Assert.Equal(after, await ExigibleByType(invoice, note));
        await AssertVatClosingMatches();

        var last = await Paid(supplier, invoice, 121m - paidBefore);
        Assert.Equal([new ExigibleRow("A-S21", 100m, 21m, 21m)], await ExigibleByType(invoice, note));
        var balances = await Balances(invoice, note);
        Assert.Equal((0m, 21m), (balances["4428"], balances["4426"]));
        await AssertVatClosingMatches();

        await Undo(supplier, last);
        Assert.Equal(after, await ExigibleByType(invoice, note));
        Assert.Equal(before, await ExigibleByType(invoice));
        await AssertVatClosingMatches();
    }

    /// <summary>Nota al cărei TVA depășește neexigibilul facturii: ea epuizează TVA-ul neexigibil, deci tot ea aduce registrul la documente; la fel plata reluată.</summary>
    [Fact]
    public async Task A_credit_note_over_the_vat_still_pending_brings_the_register_to_the_documents()
    {
        var supplier = await SupplierWithVatOnCollection();
        var (item, uom) = await ServiceItem();
        var invoice = await Invoice(supplier, Line(item, uom, 100m), Line(item, uom, 100m, vatRate: await ReducedRate()));
        var payment = await Paid(supplier, invoice, 174m);
        // Neexigibil: 32 − 24 = 8 lei; nota are 11, deci 3 lei exigibili cu minus.
        var note = await CreditLine(supplier, invoice, 2);
        ExigibleRow[] documents = [new ExigibleRow("A-S21", 100m, 21m, 21m)];
        Assert.Equal(documents, await ExigibleByType(invoice, note));
        var balances = await Balances(invoice, note);
        Assert.Equal((0m, 21m), (balances["4428"], balances["4426"]));
        await AssertVatClosingMatches();

        await Undo(supplier, payment);
        await AssertVatClosingMatches();
        await Paid(supplier, invoice, 174m);
        Assert.Equal(documents, await ExigibleByType(invoice, note));
        await AssertVatClosingMatches();
    }

    /// <summary>
    /// Nota cu TVA-ul exact cât neexigibilul rămas: nu face nimic exigibil, dar epuizează TVA-ul de amânat, deci aduce registrul la documente, la data plății, nu a
    /// notei, care e dinaintea ei. La fel și când e contată înainte să aibă partidă („Contează acum”). Plata desfăcută apoi și reluată ajunge la același rezultat.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_credit_note_with_exactly_the_vat_still_pending_brings_the_register_to_the_documents(bool postedBeforeItsOpenItem)
    {
        var supplier = await SupplierWithVatOnCollection();
        var (item, uom) = await ServiceItem();
        var invoice = await Invoice(supplier, Line(item, uom, 100m), Line(item, uom, 100m, vatRate: await ReducedRate()));
        // 152,25 din 232 lei: 21 de lei exigibili, 13,78 + 7,22 pe cote; rămân 11, cât are nota.
        var payment = await Paid(supplier, invoice, 152.25m);
        Assert.Equal([new ExigibleRow("A-S11", 65.63m, 7.22m, 7.22m), new ExigibleRow("A-S21", 65.63m, 13.78m, 13.78m)], await ExigibleByType(invoice));
        var note = await CreditLine(supplier, invoice, 2, Today.AddDays(-1), postedFirst: postedBeforeItsOpenItem);

        ExigibleRow[] documents = [new ExigibleRow("A-S21", 100m, 21m, 21m)];
        Assert.Equal(documents, await ExigibleByType(invoice, note));
        Assert.Equal([Today], await QueryList<DateOnly>("SELECT DISTINCT ExigibilityDate FROM fin.VatEntry WHERE SourceDocumentType = @type AND SourceDocumentId IN (@invoice, @note) AND ParentVatEntryId IS NOT NULL",
            new { type = FacturaFurnizorValidata.DocumentType, invoice, note }));
        var balances = await Balances(invoice, note);
        Assert.Equal((0m, 21m), (balances["4428"], balances["4426"]));
        await AssertVatClosingMatches();

        await Undo(supplier, payment);
        Assert.Empty(await ExigibleByType(invoice, note));
        await AssertVatClosingMatches();
        await Paid(supplier, invoice, 152.25m);
        Assert.Equal(documents, await ExigibleByType(invoice, note));
        await AssertVatClosingMatches();
    }

    /// <summary>
    /// Două linii de 21%, a doua dedusă pe jumătate. Nota pe prima epuizează TVA-ul dedus încă neexigibil, dar factura mai are de plată: ultima plată nu face
    /// exigibil TVA dedus, deci nu are notă contabilă și nici rând în „De contat”, dar aduce în registru restul bazei și al TVA-ului liniei rămase.
    /// </summary>
    [Fact]
    public async Task The_last_payment_after_a_credit_note_took_all_the_pending_vat_has_no_entry_and_does_not_stay_in_the_queue()
    {
        var supplier = await SupplierWithVatOnCollection();
        var (item, uom) = await ServiceItem();
        var invoice = await Invoice(supplier, Line(item, uom, 100m), Line(item, uom, 100m, deductible: 50m));
        await Paid(supplier, invoice, 80.67m);
        var note = await CreditLine(supplier, invoice, 1);
        Assert.Equal([new ExigibleRow("A-S21", 66.67m, 14m, 10.50m)], await ExigibleByType(invoice, note));

        // Settle cere și coada goală.
        await Paid(supplier, invoice, 40.33m);
        Assert.Equal([new ExigibleRow("A-S21", 100m, 21m, 10.50m)], await ExigibleByType(invoice, note));
        var balances = await Balances(invoice, note);
        Assert.Equal((0m, 10.50m), (balances["4428"], balances["4426"]));
        Assert.Equal(1, await Query<int>("""
            SELECT COUNT(*) FROM fin.JournalEntrySource AS s JOIN fin.JournalEntry AS e ON e.Id = s.EntryId
            WHERE s.EventType = 'TvaLaIncasareExigibil' AND e.SourceDocumentType = @type AND e.SourceDocumentId = @invoice
            """, new { type = FacturaFurnizorValidata.DocumentType, invoice }));
        await AssertVatClosingMatches();
    }

    /// <summary>
    /// Factura sau nota ei de credit rămasă în „De contat” (cont dezactivat) ori încă necontată: TVA-ul devenit exigibil la plată așteaptă și el, cu mesaj, fiindcă
    /// rândurile din registru apar abia la contarea ei. După rezolvare, reîncercarea cozii le contează pe amândouă, iar registrul are ce arată documentele.
    /// </summary>
    [Theory]
    [InlineData("note")]
    [InlineData("invoice")]
    [InlineData("transit")]
    public async Task The_vat_made_due_by_a_payment_waits_until_the_invoice_and_its_credit_notes_are_posted(string waiting)
    {
        var supplier = await SupplierWithVatOnCollection();
        var (item, uom) = await ServiceItem();
        SupplierInvoiceLineInput[] lines = [Line(item, uom, 100m), Line(item, uom, 100m, vatRate: await ReducedRate())];
        long invoice, note = 0;
        if (waiting == "note")
        {
            invoice = await Invoice(supplier, lines);
            note = await WithoutExpenseAccount(() => CreditLine(supplier, invoice, 2, queued: true));
        }
        else
        {
            invoice = (await Send(new SaveSupplierInvoice(null, await TransactionId("FF-MAN"), supplier, "RON", HeaderOn(Unique("TV "), Today, await CostCenter()), lines, null,
                null))).Id;
            await Send(new ValidateSupplierInvoice(invoice));
            if (waiting == "invoice")
            {
                await WithoutExpenseAccount(async () =>
                {
                    await Settle(supplier, queued: true);
                    return invoice;
                });
            }
            else
            {
                // Partida s-a creat, dar contarea a picat trecător și se reia mai târziu din outbox.
                var payload = await Query<string>("SELECT TOP (1) Payload FROM core.Outbox WHERE EventType LIKE N'%.FacturaFurnizorValidata' ORDER BY Id DESC");
                await InTransaction(sp => ActivatorUtilities.CreateInstance<RegisterInvoices>(sp).HandleAsync(JsonSerializer.Deserialize<FacturaFurnizorValidata>(payload, Json)!, Ct));
            }
        }

        await Pay(supplier, invoice, waiting == "note" ? 121m : 116m);
        await PostExigible(supplier);
        var details = Assert.Single(await QueryList<string>(
            "SELECT Details FROM fin.PostingQueue WHERE Status = 1 AND EventType = 'TvaLaIncasareExigibil' AND SourceDocumentId = @invoice", new { invoice }));
        var number = await Query<string>("SELECT Number FROM purch.SupplierInvoice WHERE Id = @id", new { id = waiting == "note" ? note : invoice });
        Assert.StartsWith($"Documentul {number} (factura sau nota ei de credit) nu este contat încă", details, StringComparison.Ordinal);
        Assert.Empty(await ExigibleByType(invoice, note));

        if (waiting == "transit")
        {
            await PostAccounting();
        }

        // Ca jobul de reîncercare: rândurile firmei, în ordinea datei contabile.
        await InTransaction(async sp =>
        {
            foreach (var row in await sp.GetRequiredService<IPostingStore>().DueAsync(new QueueFilter(Database.CompanyId), Ct))
            {
                await sp.GetRequiredService<PostingService>().RetryAsync(row, Ct);
            }
        });
        await Settle(supplier);
        ExigibleRow[] expected = waiting == "note" ? [new ExigibleRow("A-S21", 100m, 21m, 21m)]
            : [new ExigibleRow("A-S11", 50m, 5.50m, 5.50m), new ExigibleRow("A-S21", 50m, 10.50m, 10.50m)];
        Assert.Equal(expected, await ExigibleByType(invoice, note));
        await AssertVatClosingMatches();
    }

    /// <summary>Cu contul 628 al cheltuielilor cu servicii dezactivat, contarea facturii și a notei ei rămâne în coadă; contul se reactivează orice s-ar întâmpla.</summary>
    private async Task<long> WithoutExpenseAccount(Func<Task<long>> work)
    {
        const string sql = "UPDATE a SET IsActive = @active FROM fin.GlAccount AS a JOIN fin.ChartOfAccounts AS c ON c.Id = a.ChartId WHERE c.Kind = 1 AND a.Code = '628'";
        await Execute(sql, new { active = false });
        try
        {
            return await work();
        }
        finally
        {
            await Execute(sql, new { active = true });
        }
    }

    /// <summary>
    /// Două părți exigibile ale aceleiași facturi, scrise în același timp (plăți din ani diferiți, contate de Worker și reluate din coadă): a doua așteaptă și socotește ce a
    /// scris prima. Factura are o notă pe linia a doua, deci 8 lei și apoi restul de 13 fac exact linia rămasă.
    /// </summary>
    [Fact]
    public async Task Two_parts_of_the_same_invoice_written_at_the_same_time_wait_for_each_other()
    {
        var supplier = await SupplierWithVatOnCollection();
        var (item, uom) = await ServiceItem();
        var invoice = await Invoice(supplier, Line(item, uom, 100m), Line(item, uom, 100m, vatRate: await ReducedRate()));
        var note = await CreditLine(supplier, invoice, 2);
        var entry = await Query<long>("SELECT Id FROM fin.JournalEntry WHERE SourceDocumentType = @type AND SourceDocumentId = @invoice",
            new { type = FacturaFurnizorValidata.DocumentType, invoice });
        async Task Write(SqlConnection connection, System.Data.Common.DbTransaction transaction, decimal baseRon, decimal vatRon) => await connection.ExecuteAsync("""
            EXEC fin.usp_VatEntry_WriteExigible @CompanyId = @CompanyId, @EntryId = @entry, @SourceDocumentType = @type, @SourceDocumentId = @invoice,
                @ExigibilityDate = @date, @BaseRon = @baseRon, @VatRon = @vatRon;
            """, new { Database.CompanyId, entry, type = FacturaFurnizorValidata.DocumentType, invoice, date = Today.AddYears(-1), baseRon, vatRon }, transaction);

        await using var first = new SqlConnection(Database.ConnectionString);
        await first.OpenAsync(Ct);
        await using var firstTransaction = await first.BeginTransactionAsync(Ct);
        await Write(first, firstTransaction, 50m, 8m);
        var second = Task.Run(async () =>
        {
            await using var connection = new SqlConnection(Database.ConnectionString);
            await connection.OpenAsync(Ct);
            await using var transaction = await connection.BeginTransactionAsync(Ct);
            await Write(connection, transaction, 50m, 13m);
            await transaction.CommitAsync(Ct);
        }, Ct);
        for (var turn = 0; turn < 600 && !second.IsCompleted
            && await first.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM sys.dm_exec_requests WHERE blocking_session_id = @@SPID", transaction: firstTransaction) == 0; turn++)
        {
            await Task.Delay(50, Ct);
        }

        Assert.False(second.IsCompleted, "a doua scriere nu a așteptat rândurile facturii");
        await firstTransaction.CommitAsync(Ct);
        await second;
        Assert.Equal([new ExigibleRow("A-S21", 100m, 21m, 21m)], await ExigibleByType(invoice, note));
    }

    [Fact]
    public async Task A_rebate_without_an_invoice_and_an_internal_reversal_take_their_vat_out_of_the_register()
    {
        var supplier = await NewSupplier();
        var (item, uom) = await ServiceItem();
        var header = HeaderOn(Unique("FS "), Today, await CostCenter());
        var rebate = await Send(new SaveSupplierInvoice(null, await TransactionId("FS-MAN"), supplier, "RON", header, [Line(item, uom, 100m)], null, null));
        await Send(new ValidateSupplierInvoice(rebate.Id));
        await Settle(supplier);
        Assert.Equal([new JournalRow("A-S21", -100m, -21m, -21m, false)], await Journal(rebate.Id));
        await AssertVatClosingMatches();

        // Stornarea internă e oglinda facturii, cu tot cu TVA-ul dedus.
        var invoice = await Invoice(supplier, Line(item, uom, 100m, deductible: 50m));
        var reversal = await Send(new ReverseSupplierInvoice(invoice, "Greșeală de înregistrare"));
        await Settle(supplier);
        Assert.Equal([new JournalRow("A-S21", 100m, 21m, 10.50m, false)], await Journal(invoice));
        Assert.Equal([new JournalRow("A-S21", -100m, -21m, -10.50m, false)], await Journal(reversal.Id));
        Assert.All(await Balances(invoice, reversal.Id), kv => Assert.Equal(0m, kv.Value));
        await AssertVatClosingMatches();
    }
}
