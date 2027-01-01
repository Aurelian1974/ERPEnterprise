using Erp.Core.Contracts;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Catalog;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Application.Returns;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Factura furnizorului scrisă în ecran (02.04 A5 4.2, 4.6; R315): liniile cu UM-ul lor (R308), sumele arătate înainte de salvare, centrul de cost, gestiunea în care intră marfa
/// (FF-REC) și dreptul la lista centrelor de cost.
/// </summary>
[Trait("Category", "Integration")]
[Trait("Criteriu", "02.04-A5-4.2")]
public sealed class ManualInvoiceIntegrationTests(PurchasingDatabase database) : InvoiceAccountingTestBase(database), IClassFixture<PurchasingDatabase>
{
    private static InvoiceHeaderInput Header(int? warehouse = null, decimal? controlTotal = null) =>
        new(Unique("MAN "), Today, null, null, null, null, controlTotal, null, null, null, null, WarehouseId: warehouse);

    private static SupplierInvoiceLineInput Line(int variant, int? uom, decimal qty, decimal price, decimal? discount = null, int? costCenter = null, long? id = null) =>
        new(id, variant, uom, qty, price, discount, null, null, null, costCenter, null, null);

    private async Task<SupplierInvoiceDetail> Saved(SaveSupplierInvoice invoice) => await Send(new GetSupplierInvoice((await Send(invoice)).Id));

    private Task<int> InvoicesOf(int supplier) => Query<int>("SELECT COUNT(*) FROM purch.SupplierInvoice WHERE PartnerId = @supplier", new { supplier });

    /// <summary>Aceeași variantă pe două linii noi: fiecare cu unitatea și factorul ei (R308).</summary>
    [Fact]
    public async Task The_same_article_in_two_units_keeps_the_unit_and_the_factor_of_each_line()
    {
        var supplier = await NewSupplier();
        var (variant, piece) = await NewStockItem();
        var box = await BoxOf12(variant, piece);

        var invoice = await Saved(new SaveSupplierInvoice(null, null, supplier, null, Header(), [Line(variant, piece, 5m, 2m), Line(variant, box, 3m, 24m)], null, null));

        Assert.Equal("FF-MAN", invoice.Header.TransactionCode);
        Assert.Equal([(piece, 1m, 5m, 10m), (box, 12m, 36m, 72m)], invoice.Lines.Select(l => (l.UomId, l.UomFactor, l.QtyBase, l.NetAmount)));
    }

    /// <summary>Sumele arătate înainte de salvare sunt cele salvate: reducerea, linia cu minus, TVA-ul scris de furnizor și, la furnizorul din UE, taxarea inversă.</summary>
    [Theory]
    [InlineData("RO")]
    [InlineData("DE")]
    public async Task The_preview_shows_the_amounts_that_are_saved(string country)
    {
        var supplier = await NewSupplier();
        if (country != "RO")
        {
            await Execute("UPDATE core.Partner SET CountryCode = @country, CountyCode = NULL, FiscalCode = @code WHERE Id = @supplier",
                new { country, code = "DE" + Random.Shared.Next(100_000_000, 999_999_999), supplier });
        }

        var (goods, uom) = await NewStockItem();
        var (service, serviceUom) = await ServiceItem();
        List<SupplierInvoiceLineInput> lines = [Line(goods, uom, 3m, 9.99m, 5m), Line(service, serviceUom, 1m, 100.55m), Line(goods, uom, -1m, 9.99m)];

        var calculated = await Send(new PreviewSupplierInvoice(null, supplier, null, Today, lines, null));
        // Furnizorul a rotunjit TVA-ul cu un ban altfel.
        var rate = calculated.Vat[0];
        List<InvoiceVatInput>? vat = country == "RO" ? [new InvoiceVatInput(rate.VatRateId, rate.VatOperationType, rate.VatCalculated + 0.01m)] : null;
        var preview = await Send(new PreviewSupplierInvoice(null, supplier, null, Today, lines, vat));
        Assert.Equal(0, await InvoicesOf(supplier));

        var invoice = await Saved(new SaveSupplierInvoice(null, null, supplier, null, Header(), lines, vat, null));
        Assert.Equal(invoice.Lines.Select(l => l.NetAmount), preview.Lines.Select(l => l.NetAmount));
        Assert.Equal(invoice.Vat.Select(v => (v.VatRateId, v.VatPercent, v.VatOperationType, v.BaseAmount, v.VatCalculated, v.VatAmount)).Order(),
            preview.Vat.Select(v => (v.VatRateId, v.VatPercent, v.VatOperationType, v.BaseAmount, v.VatCalculated, v.VatAmount)).Order());
        Assert.Equal((invoice.Header.CurrencyCode, invoice.Header.NetAmount, invoice.Header.VatAmount, invoice.Header.TotalAmount),
            (preview.CurrencyCode, preview.NetAmount, preview.VatAmount, preview.TotalAmount));
        Assert.Equal(country == "RO", preview.VatAmount == rate.VatCalculated + 0.01m);
        Assert.Equal(country != "RO", preview.VatAmount == 0m && preview.Vat.Sum(v => v.VatAmount) > 0m);
        Assert.All(preview.Vat, v => Assert.Equal(country != "RO", v.IsReverseCharge));

        // Ciorna salvată, previzualizată din nou cu liniile ei, dă tot sumele ei.
        var again = await Send(new PreviewSupplierInvoice(invoice.Header.Id, supplier, null, Today,
            [.. invoice.Lines.Select(l => Line(l.ItemVariantId, l.UomId, l.Qty, l.UnitPrice, id: l.Id))], vat));
        Assert.Equal((preview.NetAmount, preview.VatAmount, preview.TotalAmount), (again.NetAmount, again.VatAmount, again.TotalAmount));
    }

    /// <summary>TVA-ul furnizorului peste toleranță se vede în previzualizare și se refuză la salvare (53406).</summary>
    [Fact]
    public async Task A_supplier_vat_over_the_tolerance_is_shown_and_refused_when_saving()
    {
        var supplier = await NewSupplier();
        var (service, uom) = await ServiceItem();
        List<SupplierInvoiceLineInput> lines = [Line(service, uom, 1m, 100m)];
        var calculated = (await Send(new PreviewSupplierInvoice(null, supplier, null, Today, lines, null))).Vat.Single();
        List<InvoiceVatInput> vat = [new InvoiceVatInput(calculated.VatRateId, null, calculated.VatCalculated + 50m)];

        var shown = (await Send(new PreviewSupplierInvoice(null, supplier, null, Today, lines, vat))).Vat.Single();
        Assert.Equal((calculated.VatCalculated, calculated.VatCalculated + 50m), (shown.VatCalculated, shown.VatAmount));
        var refused = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new SaveSupplierInvoice(null, null, supplier, null, Header(), lines, vat, null)));
        Assert.Equal(InvoiceErrorCodes.VatRoundingExceeded, refused.Code);
        Assert.Equal(0, await InvoicesOf(supplier));
    }

    /// <summary>O cotă de TVA care nu există e o eroare de date, cu mesaj, la previzualizare și la salvare.</summary>
    [Fact]
    public async Task An_unknown_vat_rate_is_refused_with_a_message()
    {
        var supplier = await NewSupplier();
        var (service, uom) = await ServiceItem();
        List<SupplierInvoiceLineInput> lines = [Line(service, uom, 1m, 100m) with { VatRateId = int.MaxValue }];

        foreach (var send in new Func<Task>[]
        {
            () => Send(new PreviewSupplierInvoice(null, supplier, null, Today, lines, null)),
            () => Send(new SaveSupplierInvoice(null, null, supplier, null, Header(), lines, null, null)),
        })
        {
            var refused = await Assert.ThrowsAnyAsync<ErpException>(send);
            Assert.Equal((ErpErrorKind.Validation, "PURCH_INVALID_REFERENCE"), (refused.Kind, refused.Code));
        }
    }

    /// <summary>Cantitatea și prețul încap, dar rezultatul lor nu: eroare pe linia ei, respectiv pe total, la previzualizare și la salvare, nu 500 (NET-10).</summary>
    [Fact]
    [Trait("Criteriu", "R315")]
    public async Task Amounts_that_do_not_fit_are_refused_with_a_message()
    {
        var supplier = await NewSupplier();
        var (service, uom) = await ServiceItem();
        foreach (var (key, lines) in new (string, SupplierInvoiceLineInput[])[]
        {
            ("lines[1].qty", [Line(service, uom, 1m, 100m), Line(service, uom, 5_941_234_567_890m, 1000m)]),
            ("lines", [Line(service, uom, 9_000_000m, 1_000_000m), Line(service, uom, 9_000_000m, 1_000_000m)]),
        })
        {
            foreach (var send in new Func<Task>[]
            {
                () => Send(new PreviewSupplierInvoice(null, supplier, null, Today, lines, null)),
                () => Send(new SaveSupplierInvoice(null, null, supplier, null, Header(), lines, null, null)),
            })
            {
                Assert.Equal([key], (await Assert.ThrowsAsync<ErpValidationException>(send)).Errors.Keys);
            }
        }

        Assert.Equal(0, await InvoicesOf(supplier));
    }

    /// <summary>Ciorna scrisă la un furnizor inactiv ANAF și trecută la altul: TVA-ul redevine deductibil; procentul pus de cineva pe linie rămâne.</summary>
    [Fact]
    [Trait("Criteriu", "R315")]
    public async Task The_vat_of_a_draft_is_deductible_again_once_its_supplier_is_not_the_inactive_one()
    {
        var (inactive, active) = (await NewSupplier(), await NewSupplier());
        await Execute("UPDATE core.Partner SET AnafInactive = 1 WHERE Id = @inactive", new { inactive });
        var (service, uom) = await ServiceItem();
        var draft = await Saved(new SaveSupplierInvoice(null, null, inactive, null, Header(), [Line(service, uom, 1m, 100m)], null, null));
        Assert.Equal(("A-NOD", 0m), (draft.Lines.Single().VatOperationType, draft.Lines.Single().DeductiblePct));

        async Task<SupplierInvoiceLineDto> Resaved(decimal? deductible)
        {
            draft = await Saved(new SaveSupplierInvoice(draft.Header.Id, null, active, null, Header(),
                [Line(service, uom, 1m, 100m, id: draft.Lines.Single().Id) with { DeductiblePct = deductible }], null, draft.Header.RowVersion));
            return draft.Lines.Single();
        }

        var moved = await Resaved(null);
        Assert.Equal(("A-S21", 100m), (moved.VatOperationType, moved.DeductiblePct));
        await Resaved(50m);
        Assert.Equal(50m, (await Resaved(null)).DeductiblePct);
    }

    /// <summary>Factura de energie scrisă de mână: centrul de cost ajunge pe linie și în contabilitate; 0 îl scoate, gol îl păstrează.</summary>
    [Fact]
    public async Task An_expense_invoice_is_posted_on_the_cost_center_of_its_line()
    {
        var supplier = await NewSupplier();
        var (service, uom) = await ServiceItem();
        var center = await CostCenter();
        var total = (await Send(new PreviewSupplierInvoice(null, supplier, null, Today, [Line(service, uom, 1m, 100m)], null))).TotalAmount;
        var invoice = await Saved(new SaveSupplierInvoice(null, null, supplier, null, Header(controlTotal: total), [Line(service, uom, 1m, 100m, costCenter: center)], null, null));
        var line = invoice.Lines.Single();
        Assert.Equal((center, await Query<string>("SELECT Code FROM core.DimensionValue WHERE Id = @center", new { center }), null), (line.CostCenterId, line.CostCenterCode, line.ProjectCode));

        async Task<int?> After(int? costCenter)
        {
            var h = (await Send(new GetSupplierInvoice(invoice.Header.Id))).Header;
            await Send(new SaveSupplierInvoice(h.Id, null, supplier, null, Header(controlTotal: total) with { SupplierDocNo = h.SupplierDocNo },
                [Line(service, uom, 1m, 100m, costCenter: costCenter, id: (await Send(new GetSupplierInvoice(h.Id))).Lines.Single().Id)], null, h.RowVersion));
            return (await Send(new GetSupplierInvoice(h.Id))).Lines.Single().CostCenterId;
        }

        Assert.Equal(center, await After(null));
        Assert.Null(await After(0));
        Assert.Equal(center, await After(center));

        await Send(new ValidateSupplierInvoice(invoice.Header.Id));
        await Settle(supplier);
        Assert.Equal(100m, await ExpenseOn(invoice.Header.Id, center));
    }

    private Task<decimal> ExpenseOn(long invoice, int center) => Query<decimal>("""
        SELECT ISNULL(SUM(l.DebitRon - l.CreditRon), 0)
        FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId JOIN fin.GlAccount AS a ON a.Id = l.AccountId
        WHERE e.SourceDocumentType = 'Purchasing.SupplierInvoice' AND e.SourceDocumentId = @invoice AND a.Code LIKE '6%' AND l.CostCenterId = @center;
        """, new { invoice, center });

    /// <summary>Linia trimisă cu 0 rămâne fără centru, iar la contare îl ia pe al antetului; cea netrimisă îl primește de la salvare.</summary>
    [Fact]
    [Trait("Criteriu", "R315")]
    public async Task A_line_without_a_cost_center_is_posted_on_the_one_of_the_invoice()
    {
        var supplier = await NewSupplier();
        var (service, uom) = await ServiceItem();
        var (header, own) = (await CostCenter(), await CostCenter());
        var invoice = await Saved(new SaveSupplierInvoice(null, null, supplier, null, Header() with { CostCenterId = header },
            [Line(service, uom, 1m, 100m, costCenter: 0), Line(service, uom, 1m, 40m, costCenter: own), Line(service, uom, 1m, 7m)], null, null));
        Assert.Equal([null, own, header], invoice.Lines.Select(l => l.CostCenterId));

        await Send(new ValidateSupplierInvoice(invoice.Header.Id));
        await Settle(supplier);
        Assert.Equal((107m, 40m), (await ExpenseOn(invoice.Header.Id, header), await ExpenseOn(invoice.Header.Id, own)));
    }

    /// <summary>Repartizarea pe sume a liniei nu se vede în formular și rămâne la salvare; când valoarea liniei se schimbă, salvarea o refuză, nu lasă sume care n-o mai acoperă.</summary>
    [Fact]
    [Trait("Criteriu", "R315")]
    public async Task A_line_split_by_amounts_keeps_them_and_refuses_another_value()
    {
        var supplier = await NewSupplier();
        var (service, uom) = await ServiceItem();
        var (first, second) = (await CostCenter(), await CostCenter());
        var invoice = await Saved(new SaveSupplierInvoice(null, null, supplier, null, Header(),
            [Line(service, uom, 1m, 100m) with { Splits = [new InvoiceSplitInput(first, null, null, 60m), new InvoiceSplitInput(second, null, null, 40m)] }], null, null));
        SaveSupplierInvoice Changed(decimal price) => new(invoice.Header.Id, null, supplier, null, Header() with { SupplierDocNo = invoice.Header.SupplierDocNo, Notes = "Din formular" },
            [Line(service, uom, 1m, price, id: invoice.Lines[0].Id)], null, invoice.Header.RowVersion);

        Assert.Equal(InvoiceErrorCodes.SplitInvalid, (await Assert.ThrowsAnyAsync<ErpException>(() => Send(Changed(90m)))).Code);
        invoice = await Saved(Changed(100m));
        Assert.Equal([(first, 60m), (second, 40m)], (invoice.Splits ?? []).Select(s => (s.CostCenterId!.Value, s.Amount!.Value)).Order());
    }

    /// <summary>Factura aprobată și modificată apoi nu se mai validează pe aprobarea veche (53409): se trimite și se aprobă din nou.</summary>
    [Fact]
    [Trait("Criteriu", "R315")]
    public async Task A_draft_changed_after_its_approval_needs_a_new_one()
    {
        var supplier = await NewSupplier();
        var (service, uom) = await ServiceItem();
        Permissions.Add(PurchasingPermissions.InvoiceDecideDifferences);
        async Task<SupplierInvoiceDetail> Save(SupplierInvoiceDetail? old, decimal price)
        {
            var total = (await Send(new PreviewSupplierInvoice(null, supplier, null, Today, [Line(service, uom, 1m, price)], null))).TotalAmount;
            var header = Header(controlTotal: total);
            return await Saved(new SaveSupplierInvoice(old?.Header.Id, null, supplier, null, old is null ? header : header with { SupplierDocNo = old.Header.SupplierDocNo },
                [Line(service, uom, 1m, price, id: old?.Lines.Single().Id)], null, old?.Header.RowVersion));
        }

        async Task<SupplierInvoiceDetail> Approved(long id)
        {
            await Send(new SubmitSupplierInvoice(id));
            await Send(new DecideSupplierInvoiceApproval(id, 1, null), Database.BuyerId);
            var invoice = await Send(new GetSupplierInvoice(id));
            Assert.Equal((SupplierInvoiceStatus.Draft, (byte)2), (invoice.Header.Status, invoice.Header.ApprovalStatus));
            return invoice;
        }

        var approved = await Approved((await Save(null, 6000m)).Header.Id);
        var changed = await Save(approved, 60_000m);
        Assert.Equal((60_000m, (byte)0), (changed.Header.NetAmount, changed.Header.ApprovalStatus));
        Assert.Equal(["false", "true"], await QueryList<string>("""
            SELECT JSON_VALUE(Changes, '$.approvalLost') FROM core.AuditEntry
            WHERE EntityType = N'Purch.SupplierInvoice' AND EntityId = @Id AND JSON_VALUE(Changes, '$.approvalLost') IS NOT NULL ORDER BY Id;
            """, new { changed.Header.Id }));
        var refused = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ValidateSupplierInvoice(changed.Header.Id)));
        Assert.Equal(InvoiceErrorCodes.ApprovalRequired, refused.Code);

        await Approved(changed.Header.Id);
        Assert.Null((await Send(new ValidateSupplierInvoice(changed.Header.Id))).PaymentBlockReason);
    }

    /// <summary>Cu gestiune, factura e cea cu recepție (FF-REC) și validarea aduce marfa în stoc; fără marfă nu se salvează nimic.</summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-A10")]
    public async Task An_invoice_with_a_warehouse_receives_its_goods_and_one_with_only_services_is_not_saved()
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (service, serviceUom) = await ServiceItem();
        var refused = await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new SaveSupplierInvoice(null, null, supplier, null, Header(warehouse), [Line(service, serviceUom, 1m, 100m)], null, null)));
        Assert.Equal(InvoiceErrorCodes.WithReceiptNoGoods, refused.Code);
        Assert.Equal(0, await InvoicesOf(supplier));

        var (goods, uom) = await NewStockItem();
        List<SupplierInvoiceLineInput> lines = [Line(goods, uom, 10m, 8m), Line(service, serviceUom, 1m, 20m)];
        var total = (await Send(new PreviewSupplierInvoice(null, supplier, null, Today, lines, null))).TotalAmount;
        var invoice = await Saved(new SaveSupplierInvoice(null, null, supplier, null, Header(warehouse, total), lines, null, null));
        Assert.Equal(("FF-REC", warehouse), (invoice.Header.TransactionCode, invoice.Header.WarehouseId));

        var validated = await Send(new ValidateSupplierInvoice(invoice.Header.Id));
        Assert.NotNull(validated.ReceiptId);
        Task<decimal> OnHand() => Query<decimal>("SELECT ISNULL(SUM(QtyOnHand), 0) FROM inv.Stock WHERE WarehouseId = @warehouse AND ItemVariantId = @goods", new { warehouse, goods });
        Assert.Equal(10m, await OnHand());

        // Stornată și scrisă din nou: marfa e deja în stoc pe NIR-ul rămas, deci nu mai intră o dată.
        Permissions.Add(PurchasingPermissions.InvoiceReverse);
        await Send(new ReverseSupplierInvoice(invoice.Header.Id, "Factură greșită"));
        var header = Header(warehouse, total) with { SupplierDocNo = invoice.Header.SupplierDocNo };
        var twice = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new SaveSupplierInvoice(null, null, supplier, null, header, lines, null, null)));
        Assert.Equal((InvoiceErrorCodes.WithReceiptReceived, 10m), (twice.Code, await OnHand()));
        Assert.Equal("FF-MAN", (await Saved(new SaveSupplierInvoice(null, null, supplier, null, header with { WarehouseId = null }, lines, null, null))).Header.TransactionCode);
    }

    /// <summary>
    /// Marfa venită pe un NIR cu aviz, încă nefacturat, nu mai intră o dată din factura scrisă de mână: același NIR pe care inbox-ul l-ar propune ca sursă, și când a rămas pe
    /// furnizorul unit cu altul. NIR-ul facturat sau mai vechi de 60 de zile nu oprește.
    /// </summary>
    [Fact]
    public async Task Goods_on_an_uninvoiced_receipt_are_not_received_again_by_a_hand_written_invoice()
    {
        var (warehouse, merged, kept) = (await NewWarehouse(), await NewSupplier(), await NewSupplier());
        var ((goods, uom), (other, otherUom)) = (await NewStockItem(), await NewStockItem());
        var receipt = (await Send(new SaveGoodsReceipt(null, await TransactionId("NIR-MAN"), merged, null, warehouse, Today, null, SupplierDocKind.DeliveryNote, Unique("AV "), Today, null,
            [new GoodsReceiptLineInput(null, goods, uom, 10m, 0m, 8m, null, null, null, null, false, null, null, null)], null))).Id;
        var number = (await Send(new ValidateGoodsReceipt(receipt))).Number;
        SaveSupplierInvoice New(int supplier, int variant, int unit) => new(null, null, supplier, null, Header(warehouse), [Line(variant, unit, 10m, 8m)], null, null);
        async Task Refuses(SaveSupplierInvoice invoice, string way = "scrieți factura fără gestiune")
        {
            var refused = await Assert.ThrowsAnyAsync<ErpException>(() => Send(invoice));
            Assert.Equal((ErpErrorKind.Conflict, InvoiceErrorCodes.WithReceiptReceived), (refused.Kind, refused.Code));
            Assert.Contains($"NIR-ul {number}", refused.Message, StringComparison.Ordinal);
            Assert.Contains(way, refused.Message, StringComparison.Ordinal);
        }

        await Refuses(New(merged, goods, uom));
        await Merge(kept, merged);
        await Refuses(New(kept, goods, uom));
        Assert.Equal((0, 0), (await InvoicesOf(merged), await InvoicesOf(kept)));
        Assert.Equal("FF-MAN", (await Saved(New(kept, goods, uom) with { Header = Header() })).Header.TransactionCode);

        // Ciorna cu altă marfă se salvează și se modifică; linia adăugată cu marfa de pe NIR e refuzată.
        var draft = await Saved(New(kept, other, otherUom));
        var line = Line(other, otherUom, 5m, 8m, id: draft.Lines[0].Id);
        SaveSupplierInvoice Changed(SupplierInvoiceDetail of, params SupplierInvoiceLineInput[] lines) => new(of.Header.Id, null, kept, null, Header(warehouse), lines, null, of.Header.RowVersion);
        await Refuses(Changed(draft, line, Line(goods, uom, 10m, 8m)), "anulați ciorna și scrieți factura din nou, fără gestiune");
        Assert.Equal(5m, Assert.Single((await Saved(Changed(draft, line))).Lines).Qty);

        // Ciorna altui furnizor, cu aceeași marfă, trecută la cel cu NIR-ul.
        var foreign = await Saved(New(await NewSupplier(), goods, uom));
        await Refuses(Changed(foreign, Line(goods, uom, 10m, 8m, id: foreign.Lines[0].Id)), "anulați ciorna");

        await Execute("UPDATE purch.GoodsReceipt SET ReceiptDate = @date WHERE Id = @receipt", new { date = Today.AddDays(-61), receipt });
        Assert.Equal("FF-REC", (await Saved(New(kept, goods, uom))).Header.TransactionCode);
        await Execute("UPDATE purch.GoodsReceipt SET ReceiptDate = @date WHERE Id = @receipt", new { date = Today.AddDays(-60), receipt });
        await Refuses(New(kept, goods, uom));

        // Factura făcută din NIR, și în ciornă, îi ia marfa.
        var source = (await Send(new GetGoodsReceipt(receipt))).Lines[0].Id;
        await Send(new GenerateSupplierInvoice(await TransactionId("FF-NIR"), [new GenerationPick(PurchaseDocumentTypes.GoodsReceipt, receipt, source, 10m, null, null)],
            HeaderOn(Unique("F "), Today, null)));
        Assert.Equal("FF-REC", (await Saved(New(kept, goods, uom))).Header.TransactionCode);
    }

    /// <summary>
    /// NIR-ul altei firme, cel încă în ciornă, cel stornat, cel returnat furnizorului și cel cu numai un rest din rotunjirea unității furnizorului (sub o miime) nu opresc
    /// factura cu gestiune.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "R315")]
    public async Task Only_goods_left_on_a_validated_receipt_of_the_company_stop_a_hand_written_invoice()
    {
        var (warehouse, supplier, company) = (await NewWarehouse(), await NewSupplier(), await NewCompany());
        var (goods, piece) = await NewStockItem();
        async Task<long> Receipt()
        {
            var id = (await Send(new SaveGoodsReceipt(null, await TransactionId("NIR-MAN"), supplier, null, warehouse, Today, null, SupplierDocKind.DeliveryNote, Unique("AV "), Today, null,
                [new GoodsReceiptLineInput(null, goods, piece, 100m, 0m, 8m, null, null, null, null, false, null, null, null)], null))).Id;
            await Send(new ValidateGoodsReceipt(id));
            return id;
        }

        async Task<string?> Refusal()
        {
            try
            {
                var saved = await Saved(new SaveSupplierInvoice(null, null, supplier, null, Header(warehouse), [Line(goods, piece, 1m, 8m)], null, null));
                Assert.Equal("FF-REC", saved.Header.TransactionCode);
                return null;
            }
            catch (ErpException refused)
            {
                return refused.Code;
            }
        }

        var receipt = await Receipt();
        Task Set(int owner, GoodsReceiptStatus status) =>
            Execute("UPDATE purch.GoodsReceipt SET CompanyId = @owner, [Status] = @status WHERE Id = @receipt", new { owner, status = (byte)status, receipt });
        await Set(company, GoodsReceiptStatus.Validated);
        Assert.Null(await Refusal());
        await Set(Database.CompanyId, GoodsReceiptStatus.Draft);
        Assert.Null(await Refusal());
        await Set(Database.CompanyId, GoodsReceiptStatus.Validated);
        Assert.Equal(InvoiceErrorCodes.WithReceiptReceived, await Refusal());

        Permissions.Add(PurchasingPermissions.ReceiptReverse);
        await Send(new ReverseGoodsReceipt(receipt, null, null, "Recepție greșită"));
        Assert.Null(await Refusal());

        // Marfa nefacturată, returnată: o parte mai e în stoc și oprește; returnată toată, nu mai e.
        Permissions.UnionWith([PurchasingPermissions.ReturnEdit, PurchasingPermissions.ReturnValidate]);
        receipt = await Receipt();
        async Task<long> ReceiptLine() => (await Send(new GetGoodsReceipt(receipt))).Lines[0].Id;
        async Task Return(decimal qty) => await Send(new ValidateSupplierReturn((await Send(new GenerateSupplierReturn(await TransactionId("RT-NIR"),
            [new GenerationPick(PurchaseDocumentTypes.GoodsReceipt, receipt, await ReceiptLine(), qty, null, null)], Today, null, "Marfă neconformă"))).Id));
        await Return(60m);
        Assert.Equal(InvoiceErrorCodes.WithReceiptReceived, await Refusal());
        await Return(40m);
        Assert.Null(await Refusal());

        // 100 de bucăți facturate ca 8,333 cutii de 12: rămân 0,004 bucăți, care nu sunt marfă; de la o miime în sus, restul oprește.
        receipt = await Receipt();
        var invoice = await Send(new GenerateSupplierInvoice(await TransactionId("FF-NIR"),
            [new GenerationPick(PurchaseDocumentTypes.GoodsReceipt, receipt, await ReceiptLine(), 99.996m, null, null)], HeaderOn(Unique("F "), Today, null)));
        Assert.Null(await Refusal());
        await Execute("UPDATE purch.SupplierInvoiceLine SET QtyBase = 99.9 WHERE InvoiceId = @Id", new { invoice.Id });
        Assert.Equal(InvoiceErrorCodes.WithReceiptReceived, await Refusal());

        // Restul rotunjirii pe aceeași linie cu un retur: 40 de bucăți păstrate, facturate ca 3,333 cutii de 12 (39,996); 39 facturate lasă o bucată.
        await Execute("UPDATE purch.SupplierInvoiceLine SET QtyBase = 39.996 WHERE InvoiceId = @Id", new { invoice.Id });
        Assert.Equal(InvoiceErrorCodes.WithReceiptReceived, await Refusal());
        await Return(60m);
        Assert.Null(await Refusal());
        await Execute("UPDATE purch.SupplierInvoiceLine SET QtyBase = 39 WHERE InvoiceId = @Id", new { invoice.Id });
        Assert.Equal(InvoiceErrorCodes.WithReceiptReceived, await Refusal());

        // La cantități mari (10.000), mai puțin de o miime, dar cel puțin o bucată, e marfă.
        await Execute("UPDATE purch.SupplierInvoiceLine SET QtyBase = 9940 WHERE InvoiceId = @Id; UPDATE purch.GoodsReceiptLine SET UomFactor = 100 WHERE ReceiptId = @receipt",
            new { invoice.Id, receipt });
        Assert.Null(await Refusal());
        await Execute("UPDATE purch.SupplierInvoiceLine SET QtyBase = 9939 WHERE InvoiceId = @Id", new { invoice.Id });
        Assert.Equal(InvoiceErrorCodes.WithReceiptReceived, await Refusal());
    }

    /// <summary>NIR-ul stornat numai pe o linie rămâne validat: marfa liniei stornate se scrie cu gestiune, cealaltă nu.</summary>
    [Fact]
    [Trait("Criteriu", "R315")]
    public async Task The_reversed_line_of_a_receipt_does_not_stop_a_hand_written_invoice()
    {
        var (warehouse, supplier) = (await NewWarehouse(), await NewSupplier());
        var ((kept, keptUom), (reversed, reversedUom)) = (await NewStockItem(), await NewStockItem());
        var receipt = (await Send(new SaveGoodsReceipt(null, await TransactionId("NIR-MAN"), supplier, null, warehouse, Today, null, SupplierDocKind.DeliveryNote, Unique("AV "), Today, null,
            [new GoodsReceiptLineInput(null, kept, keptUom, 10m, 0m, 8m, null, null, null, null, false, null, null, null),
             new GoodsReceiptLineInput(null, reversed, reversedUom, 10m, 0m, 8m, null, null, null, null, false, null, null, null)], null))).Id;
        await Send(new ValidateGoodsReceipt(receipt));
        Permissions.Add(PurchasingPermissions.ReceiptReverse);
        var lines = (await Send(new GetGoodsReceipt(receipt))).Lines;
        await Send(new ReverseGoodsReceipt(receipt, [lines.Single(l => l.ItemVariantId == reversed).Id], null, "Marfă greșită"));
        Assert.Equal((byte)GoodsReceiptStatus.Validated, await Query<byte>("SELECT [Status] FROM purch.GoodsReceipt WHERE Id = @receipt", new { receipt }));

        SaveSupplierInvoice New(int variant, int uom) => new(null, null, supplier, null, Header(warehouse), [Line(variant, uom, 10m, 8m)], null, null);
        Assert.Equal("FF-REC", (await Saved(New(reversed, reversedUom))).Header.TransactionCode);
        Assert.Equal(InvoiceErrorCodes.WithReceiptReceived, (await Assert.ThrowsAnyAsync<ErpException>(() => Send(New(kept, keptUom)))).Code);
    }

    /// <summary>Marfa de pe NIR-ul articolului unit cu cel de pe factură e aceeași marfă (SP-24), și când cele două au altă unitate de bază; refuzul arată linia facturii.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Criteriu", "R315")]
    public async Task Goods_received_on_an_item_merged_since_are_not_received_again(bool otherBaseUnit)
    {
        var (warehouse, supplier) = (await NewWarehouse(), await NewSupplier());
        var ((merged, mergedUom), (kept, keptUom), (other, otherUom)) = (await NewStockItem(), await NewStockItem(), await NewStockItem());
        var receipt = (await Send(new SaveGoodsReceipt(null, await TransactionId("NIR-MAN"), supplier, null, warehouse, Today, null, SupplierDocKind.DeliveryNote, Unique("AV "), Today, null,
            [new GoodsReceiptLineInput(null, merged, mergedUom, 10m, 0m, 8m, null, null, null, null, false, null, null, null)], null))).Id;
        var number = (await Send(new ValidateGoodsReceipt(receipt))).Number;
        if (otherBaseUnit)
        {
            await Execute("UPDATE i SET BaseUomId = (SELECT MIN(Id) FROM core.UnitOfMeasure WHERE Id <> @mergedUom) FROM core.Item AS i JOIN core.ItemVariant AS v ON v.ItemId = i.Id WHERE v.Id = @merged",
                new { mergedUom, merged });
        }

        async Task<SupplierInvoiceDetail> Save() =>
            await Saved(new SaveSupplierInvoice(null, null, supplier, null, Header(warehouse), [Line(other, otherUom, 1m, 8m), Line(kept, keptUom, 10m, 8m)], null, null));
        Assert.Equal("FF-REC", (await Save()).Header.TransactionCode);
        await MergeItems(kept, merged);

        var refused = await Assert.ThrowsAnyAsync<ErpException>(Save);
        Assert.Equal(InvoiceErrorCodes.WithReceiptReceived, refused.Code);
        Assert.Contains($"linia 2 este deja pe NIR-ul {number}", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>Lista centrelor de cost: pentru cine scrie facturi sau reguli; altcineva primește 403.</summary>
    [Fact]
    public async Task The_cost_centers_are_listed_for_who_edits_invoices_or_supplier_items()
    {
        var center = await CostCenter();
        Permissions.Remove(PurchasingPermissions.SupplierItemManage);
        Permissions.Add(PurchasingPermissions.InvoiceEdit);
        Assert.Contains(await Send(new GetCostTargets()), t => t.Id == center);

        Permissions.Remove(PurchasingPermissions.InvoiceEdit);
        var refused = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new GetCostTargets()));
        Assert.Equal((ErpErrorKind.Forbidden, "PURCH_COST_TARGETS_FORBIDDEN"), (refused.Kind, refused.Code));

        Permissions.Add(PurchasingPermissions.SupplierItemManage);
        Assert.Contains(await Send(new GetCostTargets()), t => t.Id == center);
    }
}
