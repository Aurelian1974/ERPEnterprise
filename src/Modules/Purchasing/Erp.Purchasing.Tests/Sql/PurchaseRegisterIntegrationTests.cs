using Erp.Core.Contracts;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Analysis;
using Erp.Purchasing.Application.Import;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Registrele de pe ecran pe SQL Server real (R141): „Facturi de furnizor” și „DVI” pe pagini, cu total și căutare, „Recepții de azi” cu NIR-urile în lucru, cele
/// validate azi pe monede și ultimele 10, plus furnizorul efectiv în procedurile <c>_List</c> ale rapoartelor. Documentele se scriu direct în tabele: procedurile
/// citite aici nu depind de cum au ajuns acolo, iar testul are nevoie de date, stări și monede alese.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PurchaseRegisterIntegrationTests(PurchasingDatabase database) : ReceiptTestBase(database), IClassFixture<PurchasingDatabase>
{
    private static readonly DateOnly Day = new(2026, 11, 20);

    private TimeProvider clock = TimeProvider.System;

    protected override TimeProvider Clock => clock;

    private Task<string> PartnerName(int id) => Query<string>("SELECT Name FROM core.Partner WHERE Id = @id", new { id });

    private Task Merge(int merged, int kept) => Execute("UPDATE core.Partner SET IsActive = 0, MergedIntoId = @kept WHERE Id = @merged", new { merged, kept });

    private async Task<long> Invoice(int supplier, DateOnly date, SupplierInvoiceStatus status, string docNo, byte? blockReason = null, int? companyId = null) =>
        await Query<long>("""
            INSERT INTO purch.SupplierInvoice (CompanyId, Number, TransactionTypeId, PartnerId, SupplierDocNo, DocumentDate, AccountingDate, CurrencyCode, [Status],
                PaymentBlockReason, TotalAmount, CreatedBy)
            VALUES (@CompanyId, CASE WHEN @Status IN (3, 4) THEN @Number END, @Tx, @supplier, @docNo, @date, @date, 'RON', @Status, @blockReason, 119, 1);
            SELECT CAST(SCOPE_IDENTITY() AS bigint);
            """, new
        {
            CompanyId = companyId ?? Database.CompanyId, Status = (byte)status, Number = Unique("ff-"), Tx = await TransactionId("FF-MAN"), supplier, docNo,
            date = date.ToDateTime(TimeOnly.MinValue), blockReason,
        });

    private async Task<long> Declaration(int supplier, DateOnly date, CustomsDeclarationStatus status, string mrn, int? companyId = null) =>
        await Query<long>("""
            INSERT INTO purch.ImportCustomsDeclaration (CompanyId, Number, TransactionTypeId, PartnerId, Mrn, DeclarationDate, CustomsCurrencyCode, CustomsExchangeRate,
                [Status], CustomsValueRon, CreatedBy)
            VALUES (@CompanyId, CASE WHEN @Status = 3 THEN @Number END, @Tx, @supplier, @mrn, @date, 'USD', 4.41, @Status, 1000, 1);
            SELECT CAST(SCOPE_IDENTITY() AS bigint);
            """, new
        {
            CompanyId = companyId ?? Database.CompanyId, Status = (byte)status, Number = Unique("dvi-"), Tx = await TransactionId("DVI-FF"), supplier, mrn,
            date = date.ToDateTime(TimeOnly.MinValue),
        });

    private async Task<long> Receipt(int supplier, int warehouse, GoodsReceiptStatus status, DateOnly date, string currency = "RON", decimal net = 0m, int? companyId = null) =>
        await Query<long>("""
            INSERT INTO purch.GoodsReceipt (CompanyId, Number, TransactionTypeId, PartnerId, WarehouseId, ReceiptDate, AccountingDate, CurrencyCode, [Status], NetAmount,
                NetAmountRon, VatAmountRon, CreatedBy)
            VALUES (@CompanyId, CASE WHEN @Status IN (3, 4) THEN @Number END, @Tx, @supplier, @warehouse, @date, @date, @currency, @Status, @net, @net, @net, 1);
            SELECT CAST(SCOPE_IDENTITY() AS bigint);
            """, new
        {
            CompanyId = companyId ?? Database.CompanyId, Status = (byte)status, Number = Unique("NIR-"), Tx = await TransactionId("NIR-CF"), supplier, warehouse,
            date = date.ToDateTime(TimeOnly.MinValue), currency, net,
        });

    /// <summary>Ascunde utilizatorului toate gestiunile firmei în afara celor date, ca NIR-urile celorlalte teste din clasă să nu intre în numărători.</summary>
    private async Task OnlyWarehouses(params int[] mine) =>
        DeniedDimensionValues.UnionWith(await QueryList<int>("SELECT DimensionValueId FROM inv.Warehouse WHERE CompanyId = @CompanyId AND Id NOT IN @mine",
            new { Database.CompanyId, mine }));

    [Fact]
    [Trait("Regula", "SP-10")]
    [Trait("Regula", "SP-25")]
    public async Task The_supplier_invoice_register_is_paged_filtered_and_searched_on_the_server()
    {
        var supplier = await NewSupplier();
        var name = await PartnerName(supplier);
        var draftOld = await Invoice(supplier, Day, SupplierInvoiceStatus.Draft, Unique("RA 10-"));
        var draft = await Invoice(supplier, Day.AddDays(1), SupplierInvoiceStatus.Draft, Unique("RA_"));
        var validated = await Invoice(supplier, Day.AddDays(2), SupplierInvoiceStatus.Validated, Unique("RB"));
        var blocked = await Invoice(supplier, Day.AddDays(3), SupplierInvoiceStatus.Validated, Unique("RC"), blockReason: 2);
        var approval = await Invoice(supplier, Day.AddDays(4), SupplierInvoiceStatus.InApproval, Unique("RD"));
        await Invoice(supplier, Day.AddDays(5), SupplierInvoiceStatus.Validated, Unique("RE"), blockReason: 1, companyId: Database.OtherCompanyId);

        // Paginile nu se suprapun, acoperă tot filtrul în ordinea „cele mai noi întâi” și poartă același total; factura altei firme nu intră.
        var pages = new[] { await Send(new SearchSupplierInvoices(Search: name, Take: 2)), await Send(new SearchSupplierInvoices(Search: name, Skip: 2, Take: 2)),
            await Send(new SearchSupplierInvoices(Search: name, Skip: 4, Take: 2)) };
        Assert.All(pages, p => Assert.Equal(5, p.Total));
        Assert.Equal([approval, blocked, validated, draft, draftOld], pages.SelectMany(p => p.Rows).Select(r => r.Id));
        Assert.Equal([2, 2, 1], pages.Select(p => p.Rows.Count));
        // Pagina de dincolo de capăt e goală, dar poartă totalul real (ecranul se poate întoarce la ultima pagină).
        var beyond = await Send(new SearchSupplierInvoices(Search: name, Skip: 6));
        Assert.Equal((0, 5), (beyond.Rows.Count, beyond.Total));

        // Starea și „blocate la plată” se aplică înaintea paginării.
        var onlyValidated = await Send(new SearchSupplierInvoices(SupplierInvoiceStatus.Validated, Search: name, Take: 1));
        Assert.Equal((2, blocked), (onlyValidated.Total, Assert.Single(onlyValidated.Rows).Id));
        var onlyBlocked = await Send(new SearchSupplierInvoices(BlockedOnly: true, Search: name));
        Assert.Equal((1, blocked, (byte?)2), (onlyBlocked.Total, Assert.Single(onlyBlocked.Rows).Id, onlyBlocked.Rows[0].PaymentBlockReason));
        Assert.Equal(0, (await Send(new SearchSupplierInvoices(SupplierInvoiceStatus.Draft, true, name))).Total);
        Assert.Contains((await Send(new SearchSupplierInvoices(BlockedOnly: true, Take: 100))).Rows, r => r.Id == blocked);

        // Căutarea: numărul nostru (fără majuscule exacte), numărul furnizorului (fără spații și separatori), numele furnizorului.
        var row = (await Send(new SearchSupplierInvoices(Search: name))).Rows.Single(r => r.Id == validated);
        var oldDoc = (await Send(new SearchSupplierInvoices(Search: name))).Rows.Single(r => r.Id == draftOld).SupplierDocNo;
        Assert.Equal(validated, Assert.Single((await Send(new SearchSupplierInvoices(Search: row.Number!.ToUpperInvariant()))).Rows).Id);
        Assert.Equal(draftOld, Assert.Single((await Send(new SearchSupplierInvoices(
            Search: oldDoc.Replace(" ", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal).ToLowerInvariant()))).Rows).Id);

        // Caracterele speciale ale lui LIKE se caută literal.
        Assert.Empty((await Send(new SearchSupplierInvoices(Search: "%"))).Rows);
        var underscore = await Send(new SearchSupplierInvoices(Search: "ra_"));
        Assert.Equal((1, draft), (underscore.Total, Assert.Single(underscore.Rows).Id));

        // Altă firmă vede numai factura ei.
        var other = await Send(new SearchSupplierInvoices(Search: name), companyId: Database.OtherCompanyId);
        Assert.Equal((1, SupplierInvoiceStatus.Validated), (other.Total, Assert.Single(other.Rows).Status));
        Assert.DoesNotContain(other.Rows, r => new[] { draftOld, draft, validated, blocked, approval }.Contains(r.Id));
    }

    [Fact]
    [Trait("Regula", "SP-24")]
    public async Task The_supplier_invoice_register_shows_and_searches_the_kept_supplier_after_a_merge()
    {
        var (kept, merged) = (await NewSupplier(), await NewSupplier());
        var (keptName, mergedName) = (await PartnerName(kept), await PartnerName(merged));
        var own = await Invoice(kept, Day, SupplierInvoiceStatus.Draft, Unique("MA"));
        var moved = await Invoice(merged, Day.AddDays(1), SupplierInvoiceStatus.Draft, Unique("MB"));
        Assert.Equal(moved, Assert.Single((await Send(new SearchSupplierInvoices(Search: mergedName))).Rows).Id);
        await Merge(merged, kept);

        var found = await Send(new SearchSupplierInvoices(Search: keptName));
        Assert.Equal(2, found.Total);
        Assert.Equal([moved, own], found.Rows.Select(r => r.Id));
        Assert.All(found.Rows, r => Assert.Equal((kept, keptName), (r.PartnerId, r.PartnerName)));
        Assert.Empty((await Send(new SearchSupplierInvoices(Search: mergedName))).Rows);
    }

    [Fact]
    [Trait("Regula", "SP-10")]
    [Trait("Regula", "SP-24")]
    [Trait("Regula", "SP-25")]
    public async Task The_customs_register_is_paged_and_searched_on_the_server_under_the_kept_supplier()
    {
        var (kept, merged) = (await NewSupplier(), await NewSupplier());
        var keptName = await PartnerName(kept);
        string Mrn() => "26RO" + Guid.NewGuid().ToString("N")[..14].ToUpperInvariant();
        var mrn = Mrn();
        var first = await Declaration(kept, Day, CustomsDeclarationStatus.Draft, mrn);
        var second = await Declaration(kept, Day.AddDays(1), CustomsDeclarationStatus.Validated, Mrn());
        var third = await Declaration(merged, Day.AddDays(2), CustomsDeclarationStatus.Validated, Mrn());
        await Declaration(kept, Day.AddDays(3), CustomsDeclarationStatus.Validated, Mrn(), Database.OtherCompanyId);
        await Merge(merged, kept);

        // Paginile nu se suprapun și poartă totalul căutării; DVI-ul furnizorului unit apare la cel păstrat, cel al altei firme nu apare.
        var pages = new[] { await Send(new SearchCustomsDeclarations(keptName, 0, 2)), await Send(new SearchCustomsDeclarations(keptName, 2, 2)) };
        Assert.All(pages, p => Assert.Equal(3, p.Total));
        Assert.Equal([third, second, first], pages.SelectMany(p => p.Rows).Select(r => r.Id));
        Assert.All(pages.SelectMany(p => p.Rows), r => Assert.Equal((kept, keptName), (r.PartnerId, r.PartnerName)));
        Assert.Equal((Day.AddDays(2), CustomsDeclarationStatus.Validated, 1000m), (pages[0].Rows[0].DeclarationDate, pages[0].Rows[0].Status, pages[0].Rows[0].CustomsValueRon));
        var beyond = await Send(new SearchCustomsDeclarations(keptName, 4, 2));
        Assert.Equal((0, 3), (beyond.Rows.Count, beyond.Total));

        // Căutarea: MRN (fără majuscule exacte, și numai o parte) și numărul nostru.
        var byMrn = await Send(new SearchCustomsDeclarations(mrn[4..].ToLowerInvariant()));
        Assert.Equal((1, first, mrn), (byMrn.Total, Assert.Single(byMrn.Rows).Id, byMrn.Rows[0].Mrn));
        var number = pages[0].Rows.Single(r => r.Id == second).Number!;
        Assert.Equal(second, Assert.Single((await Send(new SearchCustomsDeclarations(number.ToUpperInvariant()))).Rows).Id);
        Assert.Empty((await Send(new SearchCustomsDeclarations("_"))).Rows);
        // SP-09: MRN-ul e varchar; un caracter din afara ASCII în căutare nu dă eroare și nu găsește nimic după MRN.
        var nonAscii = await Send(new SearchCustomsDeclarations(mrn[4..10].ToLowerInvariant() + "ă"));
        Assert.Equal((0, 0), (nonAscii.Rows.Count, nonAscii.Total));
        Assert.Equal(0, (await Send(new SearchCustomsDeclarations("ț"))).Total);

        var other = await Send(new SearchCustomsDeclarations(keptName), companyId: Database.OtherCompanyId);
        Assert.Equal(1, other.Total);
        Assert.DoesNotContain(other.Rows, r => new[] { first, second, third }.Contains(r.Id));
    }

    [Fact]
    public async Task Register_queries_check_the_page_and_the_search_length()
    {
        foreach (var (skip, take) in new[] { (-1, 50), (0, 0), (0, 101) })
        {
            await Assert.ThrowsAsync<ErpValidationException>(() => Send(new SearchSupplierInvoices(Skip: skip, Take: take)));
            await Assert.ThrowsAsync<ErpValidationException>(() => Send(new SearchCustomsDeclarations(Skip: skip, Take: take)));
        }

        await Assert.ThrowsAsync<ErpValidationException>(() => Send(new SearchSupplierInvoices(Search: new string('x', 101))));
        await Assert.ThrowsAsync<ErpValidationException>(() => Send(new SearchCustomsDeclarations(new string('x', 101))));

        // Limitele însele trec.
        Assert.Empty((await Send(new SearchSupplierInvoices(Search: new string('x', 100), Take: 100))).Rows);
        Assert.Empty((await Send(new SearchCustomsDeclarations(new string('x', 100), 0, 1))).Rows);
    }

    [Fact]
    [Trait("Regula", "NET-29")]
    [Trait("Regula", "SP-24")]
    [Trait("Regula", "SP-25")]
    public async Task Receipts_of_today_come_from_the_server_for_the_user_warehouses_only()
    {
        var (kept, merged) = (await NewSupplier(), await NewSupplier());
        var keptName = await PartnerName(kept);
        var (mine, hidden) = (await NewWarehouse(), await NewWarehouse());
        await OnlyWarehouses(mine);

        // 00:30 în România, când ziua UTC e încă cea de ieri: NIR-urile „de azi” au ziua României, deci testul pică dacă „azi” s-ar lua din UTC (NET-29).
        var moment = new DateTimeOffset(2026, 11, 20, 22, 30, 0, TimeSpan.Zero);
        clock = new FixedClock(moment);
        var day = new DateOnly(2026, 11, 21);
        Assert.Equal((day, day.AddDays(-1)), (RomaniaTime.Today(clock), DateOnly.FromDateTime(moment.UtcDateTime)));

        var draft = await Receipt(kept, mine, GoodsReceiptStatus.Draft, day.AddDays(-1), net: 100m);
        var counting = await Receipt(merged, mine, GoodsReceiptStatus.Counting, day, net: 50m);
        await Receipt(kept, hidden, GoodsReceiptStatus.Draft, day, net: 10m);
        await Receipt(kept, mine, GoodsReceiptStatus.Cancelled, day, net: 10m);

        // Validate azi: două în lei și una în euro în gestiunea permisă; una în gestiunea nepermisă și una a altei firme (cu același Id de gestiune) rămân pe dinafară.
        var ron1 = await Receipt(kept, mine, GoodsReceiptStatus.Validated, day, net: 100.10m);
        var ron2 = await Receipt(merged, mine, GoodsReceiptStatus.Validated, day, net: 200.20m);
        var eur = await Receipt(kept, mine, GoodsReceiptStatus.Validated, day, "EUR", 50.05m);
        await Receipt(kept, hidden, GoodsReceiptStatus.Validated, day, net: 999m);
        await Receipt(kept, mine, GoodsReceiptStatus.Validated, day, net: 777m, companyId: Database.OtherCompanyId);

        // Mai vechi: nouă validate și una stornată, deci 13 validate sau stornate în gestiunea permisă, din care se văd ultimele 10.
        var older = new List<long>();
        for (var back = 1; back <= 9; back++)
        {
            older.Add(await Receipt(kept, mine, GoodsReceiptStatus.Validated, day.AddDays(-back), net: 1m));
        }

        var reversed = await Receipt(kept, mine, GoodsReceiptStatus.Reversed, day.AddDays(-1), net: 5m);
        await Merge(merged, kept);

        var today = await Send(new GetGoodsReceiptsToday());
        Assert.Equal((2, 1), (today.WorkingTotal, today.CountingTotal));
        Assert.Equal([counting, draft], today.Working.Select(r => r.Id));
        Assert.Equal([GoodsReceiptStatus.Counting, GoodsReceiptStatus.Draft], today.Working.Select(r => r.Status));
        Assert.Equal([50m, 100m], today.Working.Select(r => r.NetAmount));
        Assert.Equal(3, today.ValidatedCount);
        Assert.Equal([new ReceiptCurrencyTotal("EUR", 1, 50.05m), new ReceiptCurrencyTotal("RON", 2, 300.30m)], today.ValidatedTotals);

        // Ultimele 10, cele mai noi întâi: cele trei de azi (după Id descrescător), apoi cele de ieri (stornata e mai nouă ca Id) și tot așa înapoi.
        Assert.Equal([eur, ron2, ron1, reversed, older[0], older[1], older[2], older[3], older[4], older[5]], today.Recent.Select(r => r.Id));
        Assert.Equal(GoodsReceiptStatus.Reversed, today.Recent[3].Status);
        Assert.Equal(("EUR", 50.05m, 0m), (today.Recent[0].CurrencyCode, today.Recent[0].NetAmount, today.Recent[0].InvoicedPct));

        // Furnizorul unit apare cu cel păstrat, în toate seturile.
        Assert.All(today.Working.Concat(today.Recent), r => Assert.Equal((kept, keptName), (r.PartnerId, r.PartnerName)));

        // Recepția oarbă: fără dreptul de prețuri, NIR-ul „În numărare” nu-și arată valorile; ciorna și cele validate rămân.
        Permissions.Remove(PurchasingPermissions.PriceListView);
        var blind = await Send(new GetGoodsReceiptsToday());
        Assert.Equal([(counting, 0m, 0m, 0m), (draft, 100m, 100m, 100m)], blind.Working.Select(r => (r.Id, r.NetAmount, r.NetAmountRon, r.VatAmountRon)));
        Assert.Equal(today.ValidatedTotals, blind.ValidatedTotals);
        Assert.Equal(today.Recent.Select(r => r.NetAmount), blind.Recent.Select(r => r.NetAmount));

        // Cu gestiunea ascunsă permisă, NIR-urile ei intră în toate trei; fără nicio gestiune permisă, ecranul e gol.
        Permissions.Add(PurchasingPermissions.PriceListView);
        DeniedDimensionValues.Remove(await Query<int>("SELECT DimensionValueId FROM inv.Warehouse WHERE Id = @hidden", new { hidden }));
        var both = await Send(new GetGoodsReceiptsToday());
        Assert.Equal((3, 1, 4), (both.WorkingTotal, both.CountingTotal, both.ValidatedCount));
        Assert.Equal(1299.30m, both.ValidatedTotals.Single(t => t.CurrencyCode == "RON").NetAmount);
        Assert.Equal(4, both.Recent.Count(r => r.ReceiptDate == day));

        Assert.Equal(GoodsReceiptToday.Empty, await Send(new GetGoodsReceiptsToday(), companyId: Database.OtherCompanyId), TodayComparer.Instance);
    }

    [Fact]
    [Trait("Regula", "SP-10")]
    public async Task Receipts_in_work_are_capped_and_the_total_says_how_many_there_are()
    {
        var supplier = await NewSupplier();
        var warehouse = await NewWarehouse();
        await OnlyWarehouses(warehouse);
        await Execute("""
            INSERT INTO purch.GoodsReceipt (CompanyId, TransactionTypeId, PartnerId, WarehouseId, ReceiptDate, AccountingDate, CurrencyCode, [Status], CreatedBy)
            SELECT TOP (@Count) @CompanyId, @Tx, @supplier, @warehouse, @date, @date, 'RON', 1, 1 FROM sys.all_columns;
            INSERT INTO purch.GoodsReceipt (CompanyId, TransactionTypeId, PartnerId, WarehouseId, ReceiptDate, AccountingDate, CurrencyCode, [Status], CreatedBy)
            SELECT TOP (@Count + 1) @CompanyId, @Tx, @supplier, @warehouse, DATEADD(DAY, -1, @date), DATEADD(DAY, -1, @date), 'RON', 2, 1 FROM sys.all_columns;
            """, new { Count = GoodsReceiptToday.MaxWorking + 1, Database.CompanyId, Tx = await TransactionId("NIR-CF"), supplier, warehouse, date = Today.ToDateTime(TimeOnly.MinValue) });

        var today = await Send(new GetGoodsReceiptsToday());
        // 501 ciorne de azi și 502 NIR-uri în numărare de ieri: se aduc cele mai noi 500 (numai ciorne), iar totalul și cele în numărare se numără pe toate.
        Assert.Equal((GoodsReceiptToday.MaxWorking, (2 * GoodsReceiptToday.MaxWorking) + 3, GoodsReceiptToday.MaxWorking + 2),
            (today.Working.Count, today.WorkingTotal, today.CountingTotal));
        Assert.All(today.Working, r => Assert.Equal(GoodsReceiptStatus.Draft, r.Status));
        Assert.Equal((0, 0), (today.ValidatedCount, today.Recent.Count));
    }

    [Fact]
    [Trait("Regula", "SP-24")]
    public async Task Report_lists_show_the_kept_supplier_and_filter_by_the_merged_group()
    {
        var (kept, merged, stranger) = (await NewSupplier(), await NewSupplier(), await NewSupplier());
        var keptName = await PartnerName(kept);
        var warehouse = await NewWarehouse();
        var invoice = await Invoice(merged, Day, SupplierInvoiceStatus.Validated, Unique("LA"));
        var foreign = await Invoice(stranger, Day, SupplierInvoiceStatus.Validated, Unique("LB"));
        var declaration = await Declaration(merged, Day, CustomsDeclarationStatus.Validated, "26RO" + Guid.NewGuid().ToString("N")[..14].ToUpperInvariant());
        // Anulat: nu intră în numărătorile „Recepții de azi” ale celorlalte teste din clasă.
        var receipt = await Receipt(merged, warehouse, GoodsReceiptStatus.Cancelled, Day);
        var foreignReceipt = await Receipt(stranger, warehouse, GoodsReceiptStatus.Cancelled, Day);
        await Merge(merged, kept);

        // Filtrul pe furnizor cuprinde grupul unificat, din oricare membru al lui; furnizorul arătat e cel păstrat.
        foreach (var partner in new[] { kept, merged })
        {
            var invoices = await Send(new ListSupplierInvoices(PartnerId: partner));
            Assert.Equal((invoice, kept, keptName), (Assert.Single(invoices).Id, invoices[0].PartnerId, invoices[0].PartnerName));
            var receipts = await Send(new ListGoodsReceipts(PartnerId: partner));
            Assert.Equal((receipt, kept, keptName), (Assert.Single(receipts).Id, receipts[0].PartnerId, receipts[0].PartnerName));
        }

        Assert.Equal(foreign, Assert.Single(await Send(new ListSupplierInvoices(PartnerId: stranger))).Id);
        Assert.Equal(foreignReceipt, Assert.Single(await Send(new ListGoodsReceipts(PartnerId: stranger))).Id);
        var listed = (await Send(new ListCustomsDeclarations(Day, Day))).Single(r => r.Id == declaration);
        Assert.Equal((kept, keptName), (listed.PartnerId, listed.PartnerName));

        // Exportul raportului moștenește furnizorul păstrat din listă.
        var csv = System.Text.Encoding.UTF8.GetString((await Send(new ExportPurchaseReport("invoices", Day, Day, ReportFormat.Csv))).Content);
        Assert.Contains(keptName, csv, StringComparison.Ordinal);
        Assert.DoesNotContain(await PartnerName(merged), csv, StringComparison.Ordinal);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class TodayComparer : IEqualityComparer<GoodsReceiptToday>
    {
        public static TodayComparer Instance { get; } = new();

        public bool Equals(GoodsReceiptToday? x, GoodsReceiptToday? y) =>
            x is not null && y is not null && x.Working.SequenceEqual(y.Working) && x.WorkingTotal == y.WorkingTotal && x.CountingTotal == y.CountingTotal && x.ValidatedCount == y.ValidatedCount
            && x.ValidatedTotals.SequenceEqual(y.ValidatedTotals) && x.Recent.SequenceEqual(y.Recent);

        public int GetHashCode(GoodsReceiptToday obj) => obj.WorkingTotal;
    }
}
