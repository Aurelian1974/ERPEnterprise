using Erp.Core.Contracts;
using Erp.Inventory.Application.Items;
using Erp.Inventory.Contracts;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Application.Needs;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Quotations;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Blocarea la achiziție de pe fișa partenerului (Nucleu, comună firmelor; R98, hotărât 17.12.2026) pe SQL Server real: documentele noi ale furnizorului se refuză în
/// aceleași locuri ca la blocarea din condițiile firmei; recepția mărfii sosite și nota de credit rămân permise.
/// </summary>
[Trait("Category", "Integration")]
[Trait("Criteriu", "02.01-3.6")]
public sealed class PartnerBlockIntegrationTests(PurchasingDatabase database) : ReceiptTestBase(database), IClassFixture<PurchasingDatabase>
{
    private const byte Purchases = 2;

    private Task Block(int partner, byte blockedFor) => Execute("""
        DELETE FROM core.PartnerBlock WHERE PartnerId = @partner;
        INSERT INTO core.PartnerBlock (PartnerId, BlockedFor, Reason, BlockedAt, ModifiedAt, ModifiedBy)
        VALUES (@partner, @blockedFor, N'Calitate slabă', SYSUTCDATETIME(), SYSUTCDATETIME(), 1);
        """, new { partner, blockedFor });

    private static async Task AssertBlocked(Func<Task> action)
    {
        var refused = await Assert.ThrowsAnyAsync<ErpException>(action);
        Assert.Equal("PURCH_SUPPLIER_BLOCKED", refused.Code);
        Assert.Contains("Calitate slabă (blocat pentru achiziție pe fișa partenerului)", refused.Message, StringComparison.Ordinal);
    }

    private static InvoiceHeaderInput Header(string number) => new(number, Today, null, null, 4, null, null, null, null, null, null);

    private Task<PurchaseOrderSaved> Draft(int supplier, int warehouse, OrderLineInput line, int? userId = null) =>
        Send(new SavePurchaseOrder(null, supplier, Today, null, warehouse, null, null, null, null, null, null, null, null, null, null, null, null, [line], null), userId);

    [Fact]
    public async Task Orders_and_supplier_notes_are_refused_while_the_goods_already_ordered_can_be_received()
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (variant, uom) = await NewStockItem();
        var sent = await SentOrder(supplier, warehouse, OrderLine(variant, uom, 10m, 2m));
        var draft = await Draft(supplier, warehouse, OrderLine(variant, uom, 1m, 2m), Database.BuyerId);
        var approved = await Draft(supplier, warehouse, OrderLine(variant, uom, 1m, 2m), Database.BuyerId);
        // Fără trimitere automată, comanda aprobată așteaptă trimiterea.
        await Execute("UPDATE purch.SupplierTerms SET AutoEmailSupplier = 0 WHERE PartnerId = @supplier", new { supplier });
        await Send(new SubmitPurchaseOrder(approved.Id), Database.BuyerId);
        await Send(new DecidePurchaseApproval("PurchaseOrder", approved.Id, ApprovalDecision.Approved, null), Database.ChiefBuyerId);
        Assert.Equal(PurchaseOrderStatus.Approved, (await Send(new GetPurchaseOrder(approved.Id))).Header.Status);

        // Blocarea la vânzare și la plăți nu privește achiziția.
        await Block(supplier, 5);
        await Draft(supplier, warehouse, OrderLine(variant, uom, 1m, 2m));

        await Block(supplier, Purchases);
        await AssertBlocked(() => Draft(supplier, warehouse, OrderLine(variant, uom, 1m, 2m)));
        await AssertBlocked(() => Send(new SubmitPurchaseOrder(draft.Id), Database.BuyerId));
        await AssertBlocked(() => Send(new SendPurchaseOrder(approved.Id), Database.BuyerId));
        await AssertBlocked(async () => await Send(new GenerateSupplierDeliveryNote(await TransactionId("AV-CF"), [OrderPick(sent.Header.Id, sent.Lines[0].Id, 10m)], Unique("IC "), Today,
            null, null, null, null, null, null, null)));
        await AssertBlocked(() => Send(new SaveSupplierDeliveryNote(null, null, supplier, null, warehouse, Unique("IC "), Today, null, null, null, null, null, null,
            [new DeliveryNoteLineInput(variant, uom, 5m, null, null, null, null)], null)));

        // Revizia comenzii trimise: creșterea se refuză, micșorarea trece (A3 4.9).
        RevisePurchaseOrder Revision(PurchaseOrderDetail o, decimal qty) => new(o.Header.Id, "Altă cantitate", null, null, null, null, null, null, null, null, null,
            [OrderLine(variant, uom, qty, 2m) with { LineNumber = o.Lines[0].LineNumber }], o.Header.RowVersion);
        await AssertBlocked(() => Send(Revision(sent, 11m), Database.BuyerId));
        await Send(Revision(sent, 8m), Database.BuyerId);

        // Marfa comandată înainte de blocare se recepționează (A4 5.2).
        var receipt = await Send(new GenerateGoodsReceipt(await PalletTransaction(), [OrderPick(sent.Header.Id, sent.Lines[0].Id, 8m)], null, null));
        await SaveCounted(await Send(new GetGoodsReceipt(receipt.Single().Id)), 8m);
        await Send(new ValidateGoodsReceipt(receipt.Single().Id));
        Assert.Equal(GoodsReceiptStatus.Validated, (await Send(new GetGoodsReceipt(receipt.Single().Id))).Header.Status);
    }

    /// <summary>Blochează furnizorul la achiziție: pe fișa partenerului sau în condițiile firmei.</summary>
    private Task BlockPurchases(int supplier, bool onPartnerCard) => onPartnerCard
        ? Block(supplier, Purchases)
        : Execute("UPDATE purch.SupplierTerms SET IsBlocked = 1, BlockReason = N'Litigiu' WHERE PartnerId = @supplier", new { supplier });

    private static async Task AssertRefusedAsBlocked(Func<Task> action) =>
        Assert.Equal("PURCH_SUPPLIER_BLOCKED", (await Assert.ThrowsAnyAsync<ErpException>(action)).Code);

    /// <summary>R154 (hotărât 24.12.2026): NIR-ul nou fără document sursă e refuzat, ca să nu ocolească blocarea; ciorna de dinainte se salvează și se validează.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Criteriu", "R154")]
    public async Task A_new_receipt_without_a_source_is_refused_but_the_existing_draft_goes_on(bool onPartnerCard)
    {
        var (warehouse, supplier) = (await NewWarehouse(), await NewSupplier());
        var (variant, uom) = await NewStockItem();
        async Task<long> Save(long? id, decimal qty, byte[]? version = null) => (await Send(new SaveGoodsReceipt(id, await TransactionId("NIR-MAN"), supplier, null, warehouse, Today, null,
            SupplierDocKind.DeliveryNote, "AV 1", Today, null, [new GoodsReceiptLineInput(null, variant, uom, qty, 0m, 4.5m, null, null, null, null, false, null, null, null)], version))).Id;

        // Blocarea la vânzare și la plăți nu privește recepția.
        await Block(supplier, 5);
        var draft = await Save(null, 8m);
        await BlockPurchases(supplier, onPartnerCard);

        await AssertRefusedAsBlocked(() => Save(null, 1m));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM purch.GoodsReceipt WHERE PartnerId = @supplier", new { supplier }));

        await Save(draft, 6m, (await Send(new GetGoodsReceipt(draft))).Header.RowVersion);
        await Send(new ValidateGoodsReceipt(draft));
        Assert.Equal(GoodsReceiptStatus.Validated, (await Send(new GetGoodsReceipt(draft))).Header.Status);
    }

    /// <summary>
    /// R154 (hotărât 24.12.2026): comanda și revizia unui furnizor blocat între timp nu se aprobă, cu trimitere manuală (1) sau automată (2); refuzul nu lasă nicio
    /// aprobare și niciun email. Returnarea și respingerea trec.
    /// </summary>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    [Trait("Criteriu", "R154")]
    public async Task Orders_and_revisions_of_a_supplier_blocked_meanwhile_are_not_approved(bool onPartnerCard, int sendMode)
    {
        var (warehouse, supplier) = (await NewWarehouse(), await NewSupplier());
        var (variant, uom) = await NewStockItem();
        async Task<long> Pending()
        {
            var id = (await Draft(supplier, warehouse, OrderLine(variant, uom, 1m, 2m), Database.BuyerId)).Id;
            await Send(new SubmitPurchaseOrder(id), Database.BuyerId);
            return id;
        }

        Task Decide(long id, ApprovalDecision decision) =>
            Send(new DecidePurchaseApproval("PurchaseOrder", id, decision, decision == ApprovalDecision.Approved ? null : "Furnizor blocat"), Database.ChiefBuyerId);
        async Task<PurchaseOrderStatus> Status(long id) => (await Send(new GetPurchaseOrder(id))).Header.Status;
        Task<int> Count(string table, string column, long id) => Query<int>($"SELECT COUNT(*) FROM {table} WHERE {column} = @id", new { id });

        var sent = await SentOrder(supplier, warehouse, OrderLine(variant, uom, 10m, 2m));
        var revised = await Send(new RevisePurchaseOrder(sent.Header.Id, "Mai multă marfă", null, null, null, null, null, null, null, null, null,
            [OrderLine(variant, uom, 20m, 2m) with { LineNumber = sent.Lines[0].LineNumber }], sent.Header.RowVersion), Database.BuyerId);
        Assert.True(revised.NeedsApproval);
        var (returned, rejected) = (await Pending(), await Pending());

        // Blocarea la vânzare și la plăți, ca și blocarea din altă firmă, nu opresc aprobarea.
        var allowed = await Pending();
        await Block(supplier, 5);
        await Execute("INSERT INTO purch.SupplierTerms (CompanyId, PartnerId, CurrencyCode, IsBlocked, BlockReason, CreatedBy) VALUES (@OtherCompanyId, @supplier, 'RON', 1, N'Altă firmă', 1)",
            new { Database.OtherCompanyId, supplier });
        await Decide(allowed, ApprovalDecision.Approved);
        Assert.Equal(PurchaseOrderStatus.Approved, await Status(allowed));
        var (approvals, mails) = (await Count("purch.PurchaseApproval", "DocumentId", sent.Header.Id), await Count("core.EmailMessage", "EntityId", sent.Header.Id));

        await Execute("UPDATE purch.PurchaseSettings SET OrderSendMode = @sendMode WHERE CompanyId = @CompanyId", new { sendMode, Database.CompanyId });
        try
        {
            await BlockPurchases(supplier, onPartnerCard);
            foreach (var id in new[] { returned, sent.Header.Id })
            {
                await AssertRefusedAsBlocked(() => Decide(id, ApprovalDecision.Approved));
                Assert.Equal(PurchaseOrderStatus.PendingApproval, await Status(id));
            }

            Assert.Equal(0, await Count("purch.PurchaseApproval", "DocumentId", returned));
            Assert.Equal((approvals, mails), (await Count("purch.PurchaseApproval", "DocumentId", sent.Header.Id), await Count("core.EmailMessage", "EntityId", sent.Header.Id)));

            await Decide(returned, ApprovalDecision.Returned);
            Assert.Equal(PurchaseOrderStatus.Draft, await Status(returned));
            await Decide(rejected, ApprovalDecision.Rejected);
            Assert.Equal(PurchaseOrderStatus.Cancelled, await Status(rejected));
            // Revizia returnată: comanda revine la versiunea trimisă.
            await Decide(sent.Header.Id, ApprovalDecision.Returned);
            Assert.Equal((sent.Header.Status, 10m), (await Status(sent.Header.Id), (await Send(new GetPurchaseOrder(sent.Header.Id))).Lines[0].Qty));
        }
        finally
        {
            await Execute("UPDATE purch.PurchaseSettings SET OrderSendMode = 1 WHERE CompanyId = @CompanyId", new { Database.CompanyId });
        }
    }

    [Fact]
    [Trait("Criteriu", "R153")]
    public async Task An_invoice_draft_is_not_validated_but_a_credit_note_is_whichever_block_is_active()
    {
        var supplier = await NewSupplier();
        var (item, uom) = await NewStockItem();
        await Execute("UPDATE i SET IsStockable = 0, ItemType = 6 FROM core.Item AS i JOIN core.ItemVariant AS v ON v.ItemId = i.Id WHERE v.Id = @item", new { item });
        async Task<long> Save(string transaction, decimal price) => (await Send(new SaveSupplierInvoice(null, await TransactionId(transaction), supplier, "RON", Header(Unique("F ")),
            [new SupplierInvoiceLineInput(null, item, uom, 1m, price, null, null, null, null, null, null, "Serviciu")], null, null))).Id;
        var invoice = await Save("FF-MAN", 500m);

        await Block(supplier, Purchases);
        await AssertBlocked(() => Send(new ValidateSupplierInvoice(invoice)));
        Assert.StartsWith("FS", (await Send(new ValidateSupplierInvoice(await Save("FS-MAN", 50m)))).Number, StringComparison.Ordinal);

        await Execute("DELETE FROM core.PartnerBlock WHERE PartnerId = @supplier; UPDATE purch.SupplierTerms SET IsBlocked = 1, BlockReason = N'Firmă' WHERE PartnerId = @supplier;",
            new { supplier });
        var inCompany = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ValidateSupplierInvoice(invoice)));
        Assert.Equal(("PURCH_SUPPLIER_BLOCKED", "Furnizorul este blocat: Firmă (blocat în firmă)."), (inCompany.Code, inCompany.Message));
        await Execute("UPDATE purch.SupplierTerms SET BlockReason = NULL WHERE PartnerId = @supplier", new { supplier });
        var noReason = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ValidateSupplierInvoice(invoice)));
        Assert.Equal(("PURCH_SUPPLIER_BLOCKED", "Furnizorul este blocat în firmă."), (noReason.Code, noReason.Message));
        Assert.StartsWith("FS", (await Send(new ValidateSupplierInvoice(await Save("FS-MAN", 40m)))).Number, StringComparison.Ordinal);

        await Execute("UPDATE purch.SupplierTerms SET IsBlocked = 0, BlockReason = NULL WHERE PartnerId = @supplier", new { supplier });
        Assert.NotNull((await Send(new ValidateSupplierInvoice(invoice))).Number);
    }

    private Task<bool> SourcesValidated(long invoiceId, int? companyId = null) =>
        Query<bool>("EXEC purch.usp_SupplierInvoice_SourcesValidated @CompanyId = @C, @InvoiceId = @I", new { C = companyId ?? Database.CompanyId, I = invoiceId });

    /// <summary>
    /// R148 (hotărât 23.12.2026), criteriile 3 și 4: de la furnizorul blocat (în firmă sau pe fișa partenerului, 53010 pentru amândouă, R153), factura cu toate liniile dintr-un NIR
    /// validat se validează; factura fără sursă și cea amestecată rămân refuzate cu același cod; NIR-ul stornat între timp nu dă excepția. R203 (hotărât 23.12.2026):
    /// comanda nu e document de livrare, deci factura din comanda trimisă (FF-CF) și factura cu recepție (FF-REC) sunt refuzate ca factura fără sursă, oricare ar fi
    /// starea comenzii. Regularizarea avansului contează numai cât avansul e validat (pe procedura de citire și cap-coadă), iar sursa altei firme nu contează (SP-25).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Criteriu", "R148")]
    [Trait("Criteriu", "R203")]
    public async Task A_blocked_supplier_is_invoiced_only_from_a_validated_receipt(bool onPartnerCard)
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (variant, uom) = await NewStockItem();
        var (service, serviceUom) = await NewStockItem();
        await Execute("UPDATE i SET IsStockable = 0, ItemType = 6 FROM core.Item AS i JOIN core.ItemVariant AS v ON v.ItemId = i.Id WHERE v.Id = @service", new { service });

        // Înainte de blocare: NIR-ul validat al unei comenzi, o a doua comandă trimisă (nerecepționată) și ciornele facturilor.
        var received = await SentOrder(supplier, warehouse, OrderLine(variant, uom, 12m, 2m));
        var receipt = await Send(new GenerateGoodsReceipt(await PalletTransaction(), [OrderPick(received.Header.Id, received.Lines[0].Id, 12m)], null, null));
        var receiptId = receipt.Single().Id;
        await SaveCounted(await Send(new GetGoodsReceipt(receiptId)), 12m);
        await Send(new ValidateGoodsReceipt(receiptId));
        var receiptLine = (await Send(new GetGoodsReceipt(receiptId))).Lines.Single().Id;
        var ordered = await SentOrder(supplier, warehouse, OrderLine(variant, uom, 6m, 2m));

        async Task<long> FromReceipt(decimal qty) => (await Send(new GenerateSupplierInvoice(await TransactionId("FF-NIR"),
            [new GenerationPick(PurchaseDocumentTypes.GoodsReceipt, receiptId, receiptLine, qty, null, null)], Header(Unique("F "))))).Id;
        var fromReceipt = await FromReceipt(4m);
        var afterReversal = await FromReceipt(3m);
        var mixed = await FromReceipt(2m);
        await Execute("""
            INSERT INTO purch.SupplierInvoiceLine (InvoiceId, LineNumber, LineKind, ItemVariantId, UomId, UomFactor, Qty, QtyBase, UnitPrice, NetAmount, NetAmountRon, VatRateId,
                VatOperationType, VatAmount, VatAmountRon)
            SELECT InvoiceId, LineNumber + 1, 2, @service, @serviceUom, 1, 1, 1, 10, 10, 10, VatRateId, VatOperationType, 2.10, 2.10
            FROM purch.SupplierInvoiceLine WHERE InvoiceId = @mixed;
            """, new { mixed, service, serviceUom });
        var fromOrder = (await Send(new GenerateSupplierInvoice(await TransactionId("FF-CF"), [OrderPick(ordered.Header.Id, ordered.Lines[0].Id, 6m)], Header(Unique("F "))))).Id;
        var manual = (await Send(new SaveSupplierInvoice(null, await TransactionId("FF-MAN"), supplier, "RON", Header(Unique("F ")),
            [new SupplierInvoiceLineInput(null, service, serviceUom, 1m, 500m, null, null, null, null, null, null, "Serviciu")], null, null))).Id;
        // Factura cu recepție (FF-REC) are liniile din comandă: NIR-ul ei se naște abia la validare, deci nu e document anterior validat (R203 f).
        var toReceive = await SentOrder(supplier, warehouse, OrderLine(variant, uom, 5m, 2m));
        var withReceipt = (await Send(new GenerateSupplierInvoice(await TransactionId("FF-REC"), [OrderPick(toReceive.Header.Id, toReceive.Lines[0].Id, 5m)],
            Header(Unique("F ")) with { WarehouseId = warehouse }))).Id;
        Assert.False(await SourcesValidated(withReceipt));

        Assert.True(await SourcesValidated(fromReceipt));
        // Linia din comandă nu e sursă validată, oricare ar fi starea comenzii: trimisă (6), confirmată (3) sau închisă (4) (R203).
        Assert.False(await SourcesValidated(fromOrder));
        await Execute("UPDATE purch.PurchaseOrder SET [Status] = 6 WHERE Id = @Id", new { ordered.Header.Id });
        Assert.False(await SourcesValidated(fromOrder));
        await Execute("UPDATE purch.PurchaseOrder SET [Status] = 3 WHERE Id = @Id", new { ordered.Header.Id });
        Assert.False(await SourcesValidated(fromOrder));
        await Execute("UPDATE purch.PurchaseOrder SET [Status] = 4 WHERE Id = @Id", new { ordered.Header.Id });
        Assert.False(await SourcesValidated(fromOrder));
        await Execute("UPDATE purch.PurchaseOrder SET [Status] = @Status WHERE Id = @Id", new { ordered.Header.Id, Status = (byte)ordered.Header.Status });
        Assert.False(await SourcesValidated(mixed));
        Assert.False(await SourcesValidated(manual));
        // Factura altei firme și factura inexistentă nu au surse validate (SP-25).
        Assert.False(await SourcesValidated(fromReceipt, Database.OtherCompanyId));
        Assert.False(await SourcesValidated(long.MaxValue));
        // Nici NIR-ul validat al altei firme nu e sursă validată (SP-25).
        await Execute("UPDATE purch.GoodsReceipt SET CompanyId = @Other WHERE Id = @receiptId", new { receiptId, Other = Database.OtherCompanyId });
        Assert.False(await SourcesValidated(fromReceipt));
        await Execute("UPDATE purch.GoodsReceipt SET CompanyId = @CompanyId WHERE Id = @receiptId", new { receiptId, Database.CompanyId });
        Assert.True(await SourcesValidated(fromReceipt));

        // Regularizarea avansului (linie fără tip de sursă, cu AdvanceInvoiceId): avansul validat (3) e document validat; stornat intern (4), anulat (9) sau al
        // altei firme, nu.
        var advance = (await Send(new SaveSupplierInvoice(null, await TransactionId("FF-MAN"), supplier, "RON", Header(Unique("F ")),
            [new SupplierInvoiceLineInput(null, service, serviceUom, 1m, 100m, null, null, null, null, null, null, "Avans")], null, null))).Id;
        await Send(new ValidateSupplierInvoice(advance));
        var settled = await FromReceipt(1m);
        await Execute("""
            INSERT INTO purch.SupplierInvoiceLine (InvoiceId, LineNumber, LineKind, ItemVariantId, UomId, UomFactor, Qty, QtyBase, UnitPrice, NetAmount, NetAmountRon, VatRateId,
                VatOperationType, VatAmount, VatAmountRon, AdvanceInvoiceId)
            SELECT InvoiceId, LineNumber + 1, 4, @service, @serviceUom, 1, -1, -1, 100, -100, -100, VatRateId, VatOperationType, -21, -21, @advance
            FROM purch.SupplierInvoiceLine WHERE InvoiceId = @settled;
            """, new { settled, service, serviceUom, advance });
        Task Advance(byte status, int companyId) =>
            Execute("UPDATE purch.SupplierInvoice SET [Status] = @status, CompanyId = @companyId WHERE Id = @advance", new { status, companyId, advance });
        Assert.True(await SourcesValidated(settled));
        await Advance(4, Database.CompanyId);
        Assert.False(await SourcesValidated(settled));
        await Advance(9, Database.CompanyId);
        Assert.False(await SourcesValidated(settled));
        await Advance(3, Database.OtherCompanyId);
        Assert.False(await SourcesValidated(settled));
        await Advance(3, Database.CompanyId);
        Assert.True(await SourcesValidated(settled));

        if (onPartnerCard)
        {
            await Block(supplier, Purchases);
        }
        else
        {
            await Execute("UPDATE purch.SupplierTerms SET IsBlocked = 1, BlockReason = N'Firmă' WHERE PartnerId = @supplier", new { supplier });
        }

        async Task AssertRefused(long invoice) => Assert.Equal("PURCH_SUPPLIER_BLOCKED", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ValidateSupplierInvoice(invoice)))).Code);

        // Fără sursă și amestecată: refuzate cu același cod ca înainte. La fel factura din comanda trimisă: comanda nu e document de livrare (R203).
        await AssertRefused(manual);
        await AssertRefused(mixed);
        await AssertRefused(fromOrder);
        await AssertRefused(withReceipt);

        // Cap-coadă (R203 f): factura din NIR cu regularizarea avansului se validează cât avansul e validat; cu avansul stornat intern (4) e refuzată.
        await Advance(4, Database.CompanyId);
        await AssertRefused(settled);
        await Advance(3, Database.CompanyId);
        Assert.StartsWith("FF", (await Send(new ValidateSupplierInvoice(settled))).Number, StringComparison.Ordinal);

        // Criteriul 4: NIR-ul stornat (4) nu mai e document validat în momentul validării.
        await Execute("UPDATE purch.GoodsReceipt SET [Status] = 4 WHERE Id = @receiptId", new { receiptId });
        Assert.False(await SourcesValidated(afterReversal));
        await AssertRefused(afterReversal);
        await Execute("UPDATE purch.GoodsReceipt SET [Status] = 3 WHERE Id = @receiptId", new { receiptId });

        // Criteriul 3: toate liniile din NIR-ul validat.
        Assert.StartsWith("FF", (await Send(new ValidateSupplierInvoice(fromReceipt))).Number, StringComparison.Ordinal);
        Assert.StartsWith("FF", (await Send(new ValidateSupplierInvoice(afterReversal))).Number, StringComparison.Ordinal);

        // Furnizorul fără rol sau inactiv rămâne refuzat, cu toate sursele validate (excepția privește numai blocarea).
        var inactive = await FromReceipt(1m);
        await Execute("UPDATE core.Partner SET IsSupplier = 0, IsCustomer = 1 WHERE Id = @supplier", new { supplier });
        Assert.Equal(InvoiceErrorCodes.SupplierInvalid, (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ValidateSupplierInvoice(inactive)))).Code);
        await Execute("UPDATE core.Partner SET IsSupplier = 1, IsCustomer = 0 WHERE Id = @supplier", new { supplier });
        await Execute("UPDATE core.Partner SET IsActive = 0 WHERE Id = @supplier", new { supplier });
        Assert.Equal(InvoiceErrorCodes.SupplierInvalid, (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ValidateSupplierInvoice(inactive)))).Code);
    }

    /// <summary>R153: refuzul cererii de ofertă numește toți furnizorii blocați, în ordinea numelui, la salvare și la trimitere, pentru fiecare fel de blocare.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Criteriu", "R153")]
    public async Task A_request_for_quotation_names_every_blocked_supplier(bool onPartnerCard)
    {
        var warehouse = await NewWarehouse();
        var (second, free, first) = (await NewSupplier(), await NewSupplier(), await NewSupplier());
        var (variant, uom) = await NewStockItem();
        var (firstName, secondName) = ($"{Unique("Alfa ")} 5%", $"{Unique("Beta 50% ")}");
        await Execute("UPDATE core.Partner SET Name = CASE Id WHEN @first THEN @firstName ELSE @secondName END WHERE Id IN (@first, @second)",
            new { first, second, firstName, secondName });
        Task<long> Rfq() => Send(new SaveRfq(null, null, warehouse, null, null, null, null, null, [new(variant, null, uom, 1m, null, null, 10m)],
            [new(second, "b@furnizor.test", "ro"), new(free, "c@furnizor.test", "ro"), new(first, "a@furnizor.test", "ro")], null));
        var draft = await Rfq();

        string expected;
        if (onPartnerCard)
        {
            await Block(first, Purchases);
            await Block(second, Purchases);
            const string Reason = "Calitate slabă (blocat pentru achiziție pe fișa partenerului)";
            expected = $"Furnizori invitați blocați: {firstName}: {Reason}; {secondName}: {Reason}.";
        }
        else
        {
            // Motivul e facultativ în condițiile firmei; „%” din nume și motiv ajunge neschimbat (THROW îl citește ca format).
            const string Reason = "Marja 20%, discount 15% neacordat, final 7%";
            await Execute("UPDATE purch.SupplierTerms SET IsBlocked = 1, BlockReason = CASE PartnerId WHEN @first THEN @Reason END WHERE PartnerId IN (@first, @second)",
                new { first, second, Reason });
            expected = $"Furnizori invitați blocați: {firstName}: {Reason} (blocat în firmă); {secondName} (blocat în firmă).";
        }

        foreach (var action in new Func<Task>[] { () => Rfq(), () => Send(new SendRfq(draft)) })
        {
            var refused = await Assert.ThrowsAnyAsync<ErpException>(action);
            Assert.Equal(("PURCH_SUPPLIER_BLOCKED", expected), (refused.Code, refused.Message));
        }
    }

    /// <summary>R153: lista mai lungă decât mesajul THROW (2047 de caractere, cu „%” dublat) se termină cu „…”, fără să despartă un „%” dublat.</summary>
    [Theory]
    [InlineData('x', 2046)]
    [InlineData('%', 1023)]
    [Trait("Criteriu", "R153")]
    public async Task A_long_list_of_blocked_suppliers_shows_that_it_was_cut(char filler, int kept)
    {
        var warehouse = await NewWarehouse();
        var (variant, uom) = await NewStockItem();
        var reason = new string(filler, 300);
        var suppliers = new List<(int Id, string Name)>();
        foreach (var letter in "ABCDEFG")
        {
            var (id, name) = (await NewSupplier(), Unique($"{letter} "));
            await Execute("UPDATE core.Partner SET Name = @name WHERE Id = @id; UPDATE purch.SupplierTerms SET IsBlocked = 1, BlockReason = @reason WHERE PartnerId = @id;",
                new { id, name, reason });
            suppliers.Add((id, name));
        }

        var full = $"Furnizori invitați blocați: {string.Join("; ", suppliers.Select(s => $"{s.Name}: {reason} (blocat în firmă)"))}.";
        var refused = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new SaveRfq(null, null, warehouse, null, null, null, null, null,
            [new(variant, null, uom, 1m, null, null, 10m)], [.. suppliers.Select(s => new RfqSupplierInput(s.Id, null, "ro"))], null)));
        Assert.Equal(("PURCH_SUPPLIER_BLOCKED", full[..kept] + "…"), (refused.Code, refused.Message));
    }

    [Fact]
    public async Task A_request_for_quotation_refuses_the_supplier_and_the_need_no_longer_proposes_it()
    {
        var warehouse = await NewWarehouse();
        var (blocked, other) = (await NewSupplier(), await NewSupplier());
        var (variant, uom) = await NewStockItem();
        RfqLineInput[] lines = [new(variant, null, uom, 1m, null, null, 10m)];
        Task<long> Rfq(params RfqSupplierInput[] suppliers) => Send(new SaveRfq(null, null, warehouse, null, null, null, null, null, lines, suppliers, null));
        var invited = await Rfq(new RfqSupplierInput(blocked, "a@furnizor.test", "ro"), new RfqSupplierInput(other, "b@furnizor.test", "ro"));
        var alreadySent = await Rfq(new RfqSupplierInput(blocked, "a@furnizor.test", "ro"));
        await Send(new SendRfq(alreadySent));

        var item = await Query<int>("SELECT ItemId FROM core.ItemVariant WHERE Id = @variant", new { variant });
        await Send(new SaveItemStockSettings(item, null, ValuationMethod.Fifo, TrackingMode.None, "10", "20", ReplenishmentMethod.MinMax, false,
            await Query<byte[]?>("SELECT RowVersion FROM inv.ItemStockSettings WHERE ItemId = @item", new { item })));
        await Execute("INSERT INTO purch.SupplierItem (CompanyId, PartnerId, ItemVariantId, SupplierCode, PurchaseUomId, OrderMultiple, IsPreferred, CreatedBy) VALUES (@CompanyId, @blocked, @variant, N'SC', @uom, 1, 1, 1)",
            new { Database.CompanyId, blocked, variant, uom });
        async Task<int?> Proposed() => (await Send(new GetPurchaseNeed(await Send(new CalculatePurchaseNeed([warehouse]))))).Lines.Single(l => l.ItemVariantId == variant).PartnerId;
        Assert.Equal(blocked, await Proposed());

        await Block(blocked, Purchases);
        Assert.Null(await Proposed());
        await AssertBlocked(() => Rfq(new RfqSupplierInput(blocked, null, "ro")));
        await AssertBlocked(() => Send(new SendRfq(invited)));
        Assert.Equal([(blocked, true), (other, false)], (await Send(new GetRfq(invited))).Suppliers.Select(s => (s.PartnerId, s.IsBlocked)).OrderBy(s => s.PartnerId));
        await AssertBlocked(async () => await Send(new InviteRfqSupplier(await Rfq(), blocked, null, null)));

        // Cererea primită înainte de blocare nu oprește invitarea altui furnizor.
        await Send(new InviteRfqSupplier(alreadySent, other, "b@furnizor.test", null));
        await Send(new SendRfq(alreadySent));
    }
}
