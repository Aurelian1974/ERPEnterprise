using ClosedXML.Excel;
using Erp.Core.Contracts;
using Erp.Purchasing.Application.Needs;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Prices;
using Erp.Purchasing.Application.Quotations;
using Erp.Purchasing.Application.Requests;
using Erp.Purchasing.Application.Settings;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Cererile de oferta, ofertele, compararea si atribuirea pe SQL Server real (02.04 A2.3): furnizorul neinvitat si versiunile (A2-A11), pretul comparabil si
/// motivul atribuirii (A2-A12), Excelul de raspuns semnat (A2-A13), CF-OF cu consumul indirect pe necesar (A2-A14).
/// </summary>
[Trait("Category", "Integration")]
public sealed class QuotationIntegrationTests(PurchasingDatabase database) : ReceiptTestBase(database), IClassFixture<PurchasingDatabase>
{
    private async Task Rate(string currency, decimal rate)
    {
        for (var day = Today.AddDays(-4); day <= Today; day = day.AddDays(1))
        {
            await Execute("""
                IF NOT EXISTS (SELECT 1 FROM core.ExchangeRate WHERE CurrencyCode = @currency AND RateDate = @date)
                    INSERT INTO core.ExchangeRate (CurrencyCode, RateDate, Rate, Multiplier, Source, CreatedBy) VALUES (@currency, @date, @rate, 1, 'BNR', 1);
                ELSE
                    UPDATE core.ExchangeRate SET Rate = @rate WHERE CurrencyCode = @currency AND RateDate = @date;
                """, new { currency, date = day.ToDateTime(TimeOnly.MinValue), rate });
        }
    }

    private Task Preferred(int supplier, int variant, int uom) => Execute("""
        INSERT INTO purch.SupplierItem (CompanyId, PartnerId, ItemVariantId, SupplierCode, PurchaseUomId, IsPreferred, CreatedBy)
        VALUES (@CompanyId, @supplier, @variant, @code, @uom, 1, 1);
        """, new { Database.CompanyId, supplier, variant, uom, code = Unique("SC") });

    private static QuotationLineInput Line(RfqLineDto line, decimal price) => new(line.Id, line.ItemVariantId, null, null, line.Qty, 0m, price, 0m, null, false, null);

    private SaveSupplierQuotation Quote(int partner, RfqDetail rfq, string currency, decimal freight, params decimal[] prices) =>
        new(null, partner, rfq.Header.Id, Unique("REF"), Today, Today.AddDays(30), currency, 30, 3, null, null, freight, null, null,
            [.. rfq.Lines.Select((l, i) => Line(l, prices[i]))]);

    /// <summary>Completeaza Excelul de raspuns ca furnizorul: moneda, minimul de comanda si preturile pe linii.</summary>
    private static byte[] Fill(byte[] content, string currency, decimal minOrder, params decimal[] prices)
    {
        using var workbook = new XLWorkbook(new MemoryStream(content));
        var ws = workbook.Worksheet(1);
        ws.Cell(6, 2).Value = "AV-2611-01";
        ws.Cell(9, 2).Value = currency;
        ws.Cell(10, 2).Value = 30;
        ws.Cell(11, 2).Value = 7;
        ws.Cell(12, 2).Value = "DAP";
        ws.Cell(15, 2).Value = minOrder;
        for (var i = 0; i < prices.Length; i++)
        {
            ws.Cell(19 + i, 10).Value = prices[i];
        }

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private static byte[] Tamper(byte[] content)
    {
        using var workbook = new XLWorkbook(new MemoryStream(content));
        var cell = workbook.Worksheet("_erp").Cell(1, 1);
        var token = cell.GetString();
        cell.Value = token[..^4] + (token[^4] == 'A' ? "BBBB" : "AAAA");
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    [Fact]
    [Trait("Criteriu", "02.04-A2-A11")]
    [Trait("Criteriu", "02.04-A2-A12")]
    [Trait("Criteriu", "02.04-A2-A13")]
    [Trait("Criteriu", "02.04-A2-A14")]
    public async Task Need_lines_go_through_the_rfq_quotations_and_the_award_into_orders_that_close_the_need()
    {
        await Rate("EUR", 5.0910m);
        await Send(new SavePurchaseApprovalRules(RequestDocumentTypes.Approval, []));
        var warehouse = await NewWarehouse();
        var (ambalaje, packPro, vest, plastic, stranger) = (await NewSupplier(), await NewSupplier(), await NewSupplier(), await NewSupplier(), await NewSupplier());
        var (folie, uom) = await NewStockItem();
        var (ett, _) = await NewStockItem();
        var (banda, _) = await NewStockItem();
        foreach (var v in new[] { folie, ett, banda })
        {
            await Preferred(ambalaje, v, uom);
        }

        // Referatul aprobat → necesarul validat cu cele trei linii pe „Cerere de oferta” → CO-NC.
        var request = await Send(new SavePurchaseRequest(null, null, null, null, warehouse, Today.AddDays(20), 1, null, [
            new PurchaseRequestLineInput(folie, null, null, null, 480m, 38.50m, null, null, null, null, null, null),
            new PurchaseRequestLineInput(ett, null, null, null, 720m, 18.20m, null, null, null, null, null, null),
            new PurchaseRequestLineInput(banda, null, null, null, 960m, 4.10m, null, null, null, null, null, null)], null));
        await Send(new SubmitPurchaseRequest(request.Id));
        var needId = await Send(new CalculatePurchaseNeed([warehouse], IncludeMinimum: false, IncludeMrp: false));
        foreach (var l in (await Send(new GetPurchaseNeed(needId))).Lines)
        {
            await Send(new SavePurchaseNeedLine(l.Id, null, l.QtyBase, null, null, null, null, null, NeedAction.RequestQuotation, null));
        }

        await Send(new ValidatePurchaseNeed(needId));
        var rfqId = Assert.Single(await Send(new GenerateRfqFromNeed(needId)));
        var draft = await Send(new GetRfq(rfqId));
        Assert.Equal(3, draft.Lines.Count(l => l.NeedLineId is not null));

        // Furnizorii invitati, trimiterea cu numarul CO si Excelul de raspuns ca atasament.
        await Send(new SaveRfq(rfqId, Today.AddDays(5), warehouse, Today.AddDays(20), null, null, "Livrare în depozit", "ro",
            [.. draft.Lines.Select(l => new RfqLineInput(l.ItemVariantId, null, l.UomId, l.Qty, l.NeededBy, null, l.EstimatedUnitPriceRon))],
            [new(ambalaje, null, "ro"), new(packPro, null, "ro"), new(vest, "oferte@vest.test", "en"), new(plastic, null, "ro")], draft.Header.RowVersion));
        var sent = await Send(new SendRfq(rfqId));
        Assert.StartsWith("CO", sent.Number, StringComparison.Ordinal);
        Assert.Equal((4, 4), (sent.SentSuppliers, sent.Emailed));

        // Fiecare furnizor primește PDF-ul cererii și Excelul de răspuns (A2 3.4 „Trimiterea”); PDF-ul se poate descărca și din fișă.
        Assert.Equal(4, await Query<int>("""
            SELECT COUNT(*) FROM core.Attachment WHERE EntityType = 'Purchasing.RequestForQuotation' AND EntityId = @rfqId AND ContentType = 'application/pdf'
            """, new { rfqId }));
        Assert.Equal(4, await Query<int>("""
            SELECT COUNT(*) FROM core.Attachment WHERE EntityType = 'Purchasing.RequestForQuotation' AND EntityId = @rfqId AND FileName LIKE N'%.xlsx'
            """, new { rfqId }));
        var pdf = await Send(new GetRfqPdf(rfqId, vest));
        Assert.EndsWith(".pdf", pdf.FileName, StringComparison.Ordinal);
        Assert.Equal("%PDF"u8.ToArray(), pdf.Content[..4]);
        var rfq = await Send(new GetRfq(rfqId));
        Assert.All(rfq.Lines, l => Assert.NotNull(l.NeedLineId));

        // A2-A11: furnizorul neinvitat (53111); a doua oferta activa fara inlocuire (53112); cu inlocuire, prima trece in „Inlocuita”.
        Assert.Equal(QuotationErrorCodes.SupplierNotInvited,
            (await Assert.ThrowsAnyAsync<ErpException>(() => Send(Quote(stranger, rfq, "RON", 0m, 38m, 18m, 4m)))).Code);
        var first = await Send(Quote(ambalaje, rfq, "RON", 0m, 39.00m, 18.20m, 4.10m));
        Assert.Equal(QuotationErrorCodes.Duplicate, (await Assert.ThrowsAnyAsync<ErpException>(() => Send(Quote(ambalaje, rfq, "RON", 0m, 38.50m, 18.20m, 4.10m)))).Code);
        var second = await Send(Quote(ambalaje, rfq, "RON", 0m, 38.50m, 18.20m, 4.10m) with { ReplaceActive = true });
        Assert.Equal(((short)2, first.Id), (second.Version, second.ReplacedId!.Value));
        Assert.Equal(QuotationStatus.Replaced, (await Send(new GetSupplierQuotation(first.Id))).Header.Status);
        await Send(Quote(packPro, rfq, "RON", 250m, 36.90m, 17.40m, 4.35m) with { LeadTimeDays = 5, PaymentTermDays = 45 });
        await Send(new DeclineRfq(rfqId, plastic, "Nu avem capacitate în decembrie"));

        // A2-A13: Excelul de raspuns al lui Ambalaje Vest se leaga de cererea si furnizorul corecte; semnatura alterata e refuzata.
        var file = await Send(new GetRfqResponseFile(rfqId, vest));
        var filled = Fill(file.Content, "EUR", 1000m, 7.60m, 3.80m, 0.79m);
        Assert.Equal(QuotationErrorCodes.ResponseFileInvalid, (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ImportSupplierQuotation(Tamper(filled))))).Code);
        var imported = await Send(new GetSupplierQuotation((await Send(new ImportSupplierQuotation(filled))).Id));
        Assert.Equal((vest, rfqId, "EUR", 1000m, (byte)2), (imported.Header.PartnerId, imported.Header.RfqId!.Value, imported.Header.CurrencyCode,
            imported.Header.MinOrderAmount!.Value, imported.Header.Source));
        Assert.Equal(new[] { 7.60m, 3.80m, 0.79m }, imported.Lines.OrderBy(l => l.LineNumber).Select(l => l.UnitPrice));
        var suppliers = (await Send(new GetRfq(rfqId))).Suppliers;
        Assert.Equal(RfqSupplierStatus.Declined, suppliers.Single(s => s.PartnerId == plastic).Status);
        Assert.All(suppliers.Where(s => s.PartnerId != plastic), s => Assert.Equal(RfqSupplierStatus.Responded, s.Status));

        // A2-A12: pretul comparabil cu transportul PackPro repartizat pe cele doua linii atribuite lui; BANDA48 la Furnizor Ambalaje cere motiv.
        var comparison = await Send(new GetQuotationComparison(rfqId));
        var quoteLines = (await QueryList<(long Id, long RfqLineId, int PartnerId)>("""
            SELECT l.Id, l.RfqLineId, q.PartnerId FROM purch.SupplierQuotationLine AS l JOIN purch.SupplierQuotation AS q ON q.Id = l.QuotationId
            WHERE q.RfqId = @rfqId AND q.[Status] = 3
            """, new { rfqId })).ToList();
        long Pick(int partner, int lineNo) => quoteLines.Single(q => q.PartnerId == partner && q.RfqLineId == rfq.Lines[lineNo].Id).Id;
        AwardInput[] award = [new(rfq.Lines[0].Id, Pick(packPro, 0), 480m), new(rfq.Lines[1].Id, Pick(packPro, 1), 720m), new(rfq.Lines[2].Id, Pick(ambalaje, 2), 960m)];
        comparison = await Send(new GetQuotationComparison(rfqId, award));
        decimal Price(int lineNo, int partner) =>
            Math.Round(comparison.Lines[lineNo].Candidates.Single(c => c.QuotationLineId == Pick(partner, lineNo)).ComparablePriceRon, 2);
        Assert.Equal((37.21m, 38.69m, 4.02m), (Price(0, packPro), Price(0, vest), Price(2, vest)));
        Assert.Equal(Pick(vest, 2), comparison.Lines[2].BestQuotationLineId);
        Assert.Equal(QuotationErrorCodes.ReasonRequired, (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new SaveRfqAward(rfqId, award)))).Code);
        award[2] = award[2] with { Reason = "960 × 0,79 EUR e sub valoarea minimă de comandă a Ambalaje Vest" };
        var saved = await Send(new SaveRfqAward(rfqId, award, ThankRejectedSuppliers: true));
        Assert.Equal((34426.00m, 35520.00m), (saved.AwardedValueRon, saved.IncumbentValueRon!.Value));
        // La redeschiderea compararii, motivul scris vine inapoi numai pe linia lui.
        Assert.Equal([null, null, award[2].Reason], (await Send(new GetQuotationComparison(rfqId))).Lines
            .Select((l, i) => l.Candidates.Single(c => c.QuotationLineId == award[i].QuotationLineId).AwardReason));
        Assert.Equal(new[] { true, true, false }, await QueryList<bool>("SELECT IsBest FROM purch.RfqAward WHERE RfqId = @rfqId ORDER BY RfqLineId", new { rfqId }));
        Assert.Equal(RfqStatus.Awarded, (await Send(new GetRfq(rfqId))).Header.Status);
        Assert.Equal(QuotationStatus.Rejected, (await Send(new GetSupplierQuotation(imported.Header.Id))).Header.Status);

        // Lista de prețuri din oferta acceptată (4.5 pasul 4): ciornă în moneda ofertei, cu liniile acceptate; oferta respinsă nu dă listă.
        Assert.Equal(QuotationErrorCodes.NotAccepted, (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new CreatePriceListFromQuotation(imported.Header.Id, Unique("LV"), "Vest")))).Code);
        var packQuote = await Query<long>("SELECT Id FROM purch.SupplierQuotation WHERE PartnerId = @packPro AND [Status] = 5", new { packPro });
        var list = await Send(new GetSupplierPriceList((await Send(new CreatePriceListFromQuotation(packQuote, Unique("LP"), "PackPro din ofertă"))).Id));
        Assert.Equal((packPro, "RON", (int?)packQuote, (byte)1, Today), (list.Header.PartnerId, list.Header.CurrencyCode, list.Header.SourceQuotationId, list.Header.Status,
            list.Header.ValidFrom));
        // Salvarea ciornei păstrează legătura cu oferta (R243); mutată la alt furnizor, lista nu mai e din oferta aceea.
        PriceLineInput[] kept = [.. list.Lines.Select(l => new PriceLineInput(l.ItemVariantId, l.UomId, l.MinQty, l.UnitPrice, l.DiscountPct, l.ValidFrom, l.ValidTo))];
        var edit = new SaveSupplierPriceList(list.Header.Id, packPro, list.Header.Code, "Alt nume", "RON", false, Today, null, null, null, kept, list.Header.RowVersion);
        var edited = await Send(edit);
        Assert.Equal(((int?)packQuote, "Alt nume"), await Query<(int?, string)>("SELECT SourceQuotationId, Name FROM purch.SupplierPriceList WHERE Id = @Id", new { list.Header.Id }));
        var moved = await Send(edit with { PartnerId = ambalaje, RowVersion = edited.RowVersion });
        Assert.Null((await Send(new GetSupplierPriceList(moved.Id))).Header.SourceQuotationId);
        var foreign = edit with { Id = null, PartnerId = ambalaje, Code = Unique("LX"), SourceQuotationId = (int)packQuote, RowVersion = null };
        Assert.Equal("PURCH_INVALID_REFERENCE", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(foreign))).Code);
        var otherCompany = edit with { Id = null, Code = Unique("LY"), SourceQuotationId = (int)packQuote, RowVersion = null };
        Assert.Equal("PURCH_INVALID_REFERENCE", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(otherCompany, companyId: Database.OtherCompanyId))).Code);
        Assert.Equal(new[] { (folie, 36.90m), (ett, 17.40m) }, list.Lines.OrderBy(l => l.UnitPrice == 36.90m ? 0 : 1).Select(l => (l.ItemVariantId, l.UnitPrice)));

        // Emailul de multumire: doar furnizorul a carui oferta a fost respinsa (Vest, in engleza); cei atribuiti si cel care a refuzat nu primesc nimic.
        Assert.Equal(["oferte@vest.test"], await QueryList<string>(
            "SELECT ToAddress FROM core.EmailMessage WHERE EntityType = 'Purchasing.RequestForQuotation' AND EntityId = @rfqId AND Body LIKE N'%Thank you for the quotation%'", new { rfqId }));

        // Articolul de transport al firmei: transportul ofertei PackPro (250,00) devine linie separata pe comanda (A3-A1).
        var (transport, _) = await NewStockItem();
        await Execute("UPDATE i SET IsStockable = 0, ItemType = 6 FROM core.Item AS i JOIN core.ItemVariant AS v ON v.ItemId = i.Id WHERE v.Id = @transport", new { transport });
        await Send(new GetPurchaseSettings());
        await Execute("UPDATE purch.PurchaseSettings SET FreightItemVariantId = @transport WHERE CompanyId = @CompanyId", new { transport, Database.CompanyId });

        // A2-A14: CF-OF, cate o comanda pe oferta acceptata; ORDER pe liniile de oferta si, indirect, pe liniile de necesar, care se inchide.
        var orders = await Send(new GenerateOrdersFromAward(rfqId));
        Assert.Equal(2, orders.OrderIds.Count);
        var details = new List<PurchaseOrderDetail>();
        foreach (var id in orders.OrderIds)
        {
            details.Add(await Send(new GetPurchaseOrder(id)));
        }

        var pack = details.Single(o => o.Header.PartnerId == packPro);
        Assert.Equal(new[] { (folie, 480m, 36.90m), (ett, 720m, 17.40m), (transport, 1m, 250m) }, pack.Lines.Select(l => (l.ItemVariantId, l.QtyBase, l.UnitPrice)));

        // Aprobatorul vede pe comanda instantaneul atribuirii (decizia 12): PackPro cel mai bun pe ambele linii, Furnizor Ambalaje ales cu motiv.
        var packAward = await Send(new GetPurchaseOrderAward(pack.Header.Id));
        Assert.Equal(2, packAward.Count);
        Assert.All(packAward, r => Assert.True(r.IsBest));
        var ambalajeAward = Assert.Single(await Send(new GetPurchaseOrderAward(details.Single(o => o.Header.PartnerId == ambalaje).Header.Id)));
        Assert.False(ambalajeAward.IsBest);
        Assert.False(string.IsNullOrWhiteSpace(ambalajeAward.Reason));
        Assert.Equal((banda, 960m), (details.Single(o => o.Header.PartnerId == ambalaje).Lines.Single().ItemVariantId, details.Single(o => o.Header.PartnerId == ambalaje).Lines.Single().QtyBase));
        Assert.Equal(2160m, await Query<decimal>("""
            SELECT SUM(Qty) FROM core.DocumentLink WHERE SourceDocumentType = 'Purchasing.PurchaseNeed' AND SourceDocumentId = @needId AND ConsumptionGroup = 'ORDER' AND State IN (1, 2)
            """, new { needId }));
        Assert.Equal((byte)4, (await Send(new GetPurchaseNeed(needId))).Header.Status);
        Assert.Equal(RfqStatus.Closed, (await Send(new GetRfq(rfqId))).Header.Status);

        // 53118: atribuirea nu se mai reface dupa ce s-a generat o comanda din ea.
        Assert.Equal(QuotationErrorCodes.AwardLocked, (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new SaveRfqAward(rfqId, award)))).Code);

        // SP-25: pentru alta firma, aceeasi cerere se comporta ca inexistenta.
        Assert.True(await Query<bool>("EXEC purch.usp_Rfq_HasOrders @CompanyId = @company, @RfqId = @rfqId", new { company = Database.CompanyId, rfqId }));
        Assert.False(await Query<bool>("EXEC purch.usp_Rfq_HasOrders @CompanyId = @company, @RfqId = @rfqId", new { company = Database.CompanyId + 1000, rfqId }));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A2-3.4")]
    public async Task Cancelling_a_sent_rfq_emails_the_invited_suppliers_only_when_asked_and_only_once_it_was_sent()
    {
        var warehouse = await NewWarehouse();
        var (supplier, declined) = (await NewSupplier(), await NewSupplier());
        var (_, uom) = await NewStockItem();
        RfqLineInput[] lines = [new(null, "Raft metalic", uom, 1m, null, null, 900m)];
        var drafted = await Send(new SaveRfq(null, null, warehouse, null, null, null, null, null, lines, [], null));
        Assert.Equal(1, await Send(new CancelRfq(drafted, "Nu mai e necesar", NotifySuppliers: true)));
        Assert.Empty(await QueryList<string>("SELECT ToAddress FROM core.EmailMessage WHERE EntityType = 'Purchasing.RequestForQuotation' AND EntityId = @drafted", new { drafted }));

        var rfqId = await Send(new SaveRfq(null, null, warehouse, null, null, null, null, null, lines, [], null));
        await Send(new InviteRfqSupplier(rfqId, supplier, "cerere@furnizor.test", "ro"));
        await Send(new InviteRfqSupplier(rfqId, declined, "refuz@furnizor.test", "en"));
        await Send(new SendRfq(rfqId));
        await Send(new DeclineRfq(rfqId, declined, "Nu avem stoc"));
        await Send(new CancelRfq(rfqId, "Achiziția s-a amânat", NotifySuppliers: true));
        Assert.Equal(["cerere@furnizor.test"], await QueryList<string>(
            "SELECT ToAddress FROM core.EmailMessage WHERE EntityType = 'Purchasing.RequestForQuotation' AND EntityId = @rfqId AND Subject LIKE N'%anulată%'", new { rfqId }));

        var silent = await Send(new SaveRfq(null, null, warehouse, null, null, null, null, null, lines, [], null));
        await Send(new InviteRfqSupplier(silent, supplier, "tacut@furnizor.test", "ro"));
        await Send(new SendRfq(silent));
        await Send(new CancelRfq(silent, "Fără email"));
        Assert.Empty(await QueryList<string>("SELECT ToAddress FROM core.EmailMessage WHERE EntityType = 'Purchasing.RequestForQuotation' AND EntityId = @silent AND Subject LIKE N'%anulată%'", new { silent }));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A2-A12")]
    public async Task A_manual_rfq_checks_its_due_date_and_suppliers_an_expired_quotation_needs_an_extension_and_an_uncoded_line_blocks_the_order()
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (_, uom) = await NewStockItem();
        RfqLineInput[] lines = [new(null, "Transpalet manual 2,5 t", uom, 1m, null, "Furci 1150 mm", 4800m)];

        Assert.Equal(QuotationErrorCodes.DueDateInvalid, (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new SaveRfq(null, Today.AddDays(-1), warehouse, null, null, null, null, null, lines, [], null)))).Code);
        var rfqId = await Send(new SaveRfq(null, null, warehouse, null, null, null, null, null, lines, [], null));
        Assert.Equal(QuotationErrorCodes.RfqNoSuppliers, (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new SendRfq(rfqId)))).Code);
        Assert.Equal(1, await Send(new InviteRfqSupplier(rfqId, supplier, null, null)));
        await Send(new SendRfq(rfqId));
        var rfq = await Send(new GetRfq(rfqId));
        Assert.Equal("CO-MAN", rfq.Header.TransactionCode);

        // Oferta expirata: acceptarea e refuzata (53113) pana la prelungirea confirmata de furnizor.
        var quote = await Send(new SaveSupplierQuotation(null, supplier, rfqId, "T-1", Today.AddDays(-10), Today.AddDays(-1), "RON", null, null, null, null, 0m, null, null,
            [new(rfq.Lines[0].Id, null, null, null, 1m, 0m, 4650m, 0m, 10, false, null)]));
        var line = (await Send(new GetSupplierQuotation(quote.Id))).Lines.Single();
        AwardInput[] award = [new(rfq.Lines[0].Id, line.Id, 1m)];
        Assert.Equal(QuotationErrorCodes.Expired, (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new SaveRfqAward(rfqId, award)))).Code);
        await Send(new ExtendSupplierQuotation(quote.Id, Today.AddDays(14), "Prelungire confirmată pe email"));

        // O singura oferta la o cerere sub prag: e cea mai buna, fara motiv. Linia necodificata blocheaza comanda (53116).
        var saved = await Send(new SaveRfqAward(rfqId, award));
        Assert.True(saved.Lines.Single().Candidates.Single().IsBest);
        Assert.Equal(QuotationErrorCodes.QtyExceeded, (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new SaveRfqAward(rfqId, [award[0] with { Qty = 2m }])))).Code);

        // Regula 8: limita e cererea plus toleranța efectivă a CF-OF (A1 3.2: permisă, implicit 0; decizia 11): cu 50% trece 1,5, nu și 1,6.
        await Execute("UPDATE core.TransactionType SET OverTolerancePct = 50 WHERE CompanyId IS NULL AND Code = N'CF-OF'");
        try
        {
            Assert.Equal(QuotationErrorCodes.QtyExceeded, (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new SaveRfqAward(rfqId, [award[0] with { Qty = 1.6m }])))).Code);
            Assert.Equal(1.5m, (await Send(new SaveRfqAward(rfqId, [award[0] with { Qty = 1.5m }]))).Lines.Single().Candidates.Single().AwardedQty);
            await Send(new SaveRfqAward(rfqId, award));
        }
        finally
        {
            await Execute("UPDATE core.TransactionType SET OverTolerancePct = 0 WHERE CompanyId IS NULL AND Code = N'CF-OF'");
        }

        Assert.Equal(QuotationErrorCodes.LineUncoded, (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new GenerateOrdersFromAward(rfqId)))).Code);
    }
}
