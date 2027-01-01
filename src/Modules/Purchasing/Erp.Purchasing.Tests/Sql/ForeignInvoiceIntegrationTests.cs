using System.Text.Json;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Settlement;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Facturile furnizorilor din afara României pe SQL Server real (02.04 A6 4.1, 4.1.1; pasul A6.2): achiziția intracomunitară cu VIES (A6-A6) și exigibilitatea,
/// factura de import fără TVA, cu datele de comerț exterior propuse pentru DVI (A6-A13, partea facturii).
/// </summary>
[Trait("Category", "Integration")]
public sealed class ForeignInvoiceIntegrationTests(PurchasingDatabase database) : ReceiptTestBase(database), IClassFixture<PurchasingDatabase>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private async Task<int> ForeignSupplier(string country, string fiscalCode, string currency, string? incoterm = null, string? transport = null)
    {
        var code = Unique("FX");
        var id = await Query<int>("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountryCode, IsActive, CreatedBy)
            VALUES (@Code, @Code, 1, @FiscalCode, 0, 1, 1, N'Industriestr. 4', N'Stuttgart', @Country, 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Code = code, FiscalCode = fiscalCode + code[2..], Country = country });
        await Execute("""
            INSERT INTO purch.SupplierTerms (CompanyId, PartnerId, CurrencyCode, LeadTimeDays, OrderEmail, ConfirmationRequired, AutoEmailSupplier, Incoterm, IncotermPlace,
                TransportModeCode, TransactionNatureCode, CreatedBy)
            VALUES (@CompanyId, @Id, @Currency, 0, N'orders@supplier.test', 0, 1, @Incoterm, N'Stuttgart', @Transport, '11', 1);
            """, new { Database.CompanyId, Id = id, Currency = currency, Incoterm = incoterm, Transport = transport });
        return id;
    }

    /// <summary>Cursul BNR folosit la data dată (publicat în ziua lucrătoare dinainte).</summary>
    private async Task Rate(string currency, DateOnly date, decimal rate)
    {
        for (var day = date.AddDays(-3); day <= date; day = day.AddDays(1))
        {
            await Execute("""
                IF NOT EXISTS (SELECT 1 FROM core.ExchangeRate WHERE CurrencyCode = @currency AND RateDate = @date)
                    INSERT INTO core.ExchangeRate (CurrencyCode, RateDate, Rate, Multiplier, Source, CreatedBy) VALUES (@currency, @date, @rate, 1, 'BNR', 1);
                """, new { currency, date = day.ToDateTime(TimeOnly.MinValue), rate });
        }
    }

    /// <summary>Factura fără comandă nu cere aprobare în aceste teste (A5 4.5 are testele ei).</summary>
    private Task NoApproval() =>
        Execute("UPDATE purch.PurchaseSettings SET InvoiceApprovalWithoutOrderAboveRon = 100000000 WHERE CompanyId = @CompanyId", new { Database.CompanyId });

    private static InvoiceHeaderInput Header(string number, DateOnly date) => new(number, date, null, null, 0, null, null, null, null, null, null);

    private static SupplierInvoiceLineInput NewLine((int Item, int Uom) item, decimal qty, decimal price) =>
        new(null, item.Item, item.Uom, qty, price, null, null, null, null, null, null, null);

    private static SupplierInvoiceLineInput Kept(SupplierInvoiceLineDto line, decimal? qty = null) =>
        new(line.Id, line.ItemVariantId, line.UomId, qty ?? line.Qty, line.UnitPrice, null, null, null, null, null, null, null);

    /// <summary>Ciorna salvată din nou, ca din formular: cu furnizorul, data și liniile date; restul rămâne.</summary>
    private async Task<InvoiceTradeDto?> Modify(long id, int? supplier = null, DateOnly? date = null, Func<IReadOnlyList<SupplierInvoiceLineDto>, SupplierInvoiceLineInput[]>? lines = null)
    {
        var invoice = await Send(new GetSupplierInvoice(id));
        var h = invoice.Header;
        await Send(new SaveSupplierInvoice(id, null, supplier ?? h.PartnerId, h.CurrencyCode, Header(h.SupplierDocNo, date ?? h.DocumentDate),
            lines?.Invoke(invoice.Lines) ?? [.. invoice.Lines.Select(l => Kept(l))], null, h.RowVersion));
        return await Send(new GetSupplierInvoiceTrade(id));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A6-A5")]
    public void Exigibility_is_the_invoice_date_up_to_the_15th_of_the_next_month_and_that_15th_afterwards()
    {
        Assert.Equal(new DateOnly(2026, 11, 20), IntraEuVatRules.ExigibilityDate(new DateOnly(2026, 11, 20), new DateOnly(2026, 11, 20)));
        Assert.Equal(new DateOnly(2026, 12, 15), IntraEuVatRules.ExigibilityDate(new DateOnly(2026, 12, 18), new DateOnly(2026, 11, 20)));
        Assert.Equal(new DateOnly(2026, 12, 15), IntraEuVatRules.ExigibilityDate(new DateOnly(2026, 12, 15), new DateOnly(2026, 11, 20)));
        Assert.Equal(new DateOnly(2027, 1, 15), IntraEuVatRules.ExigibilityDate(new DateOnly(2027, 2, 2), new DateOnly(2026, 12, 31)));
        Assert.Equal(("EL", "094014201"), IntraEuVatRules.ViesNumber("GR", "EL 094 014 201"));
        Assert.Equal(("DE", "287412659"), IntraEuVatRules.ViesNumber("DE", "DE287412659"));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A6-A6")]
    public async Task An_invalid_vies_number_keeps_the_reverse_charge_only_with_the_right_and_a_reason_and_the_check_is_saved()
    {
        var date = new DateOnly(2026, 11, 20);
        await Rate("EUR", date, 5.0910m);
        await NoApproval();
        var supplier = await ForeignSupplier("DE", "DE", "EUR", "FCA", "3");
        var (item, uom) = await NewStockItem();
        Vies.Valid = false;
        var saved = await Send(new SaveSupplierInvoice(null, null, supplier, "EUR", Header(Unique("WT-26-"), date),
            [new SupplierInvoiceLineInput(null, item, uom, 1500m, 9.50m, null, null, null, null, null, null, null)], null, null));

        var invoice = await Send(new GetSupplierInvoice(saved.Id));
        var line = invoice.Lines.Single();
        Assert.Equal("A-IC-B", line.VatOperationType);
        Assert.True(invoice.Header.IsReverseCharge);
        Assert.Equal(14250m, invoice.Header.TotalAmount);           // TVA-ul autolichidat nu se datorează furnizorului
        var trade = (await Send(new GetSupplierInvoiceTrade(saved.Id)))!;
        Assert.Equal(("FCA", "3", "11", "DE"), (trade.Incoterm, trade.TransportModeCode, trade.TransactionNatureCode, trade.DispatchCountryCode));
        Assert.Equal(date, trade.VatExigibilityDate);
        Assert.Equal((false, RomaniaTime.Today(TimeProvider.System), "DE"), (trade.ViesCheck!.IsValid, trade.ViesCheck.RequestDate, trade.ViesCheck.CountryCode));
        Assert.Single(await Send(new ListViesChecks(supplier)));

        // Fără motiv aprobat, validarea e refuzată (53660); motivul cere dreptul Purch.Invoice.EditVat.
        Assert.Equal(InvoiceTradeErrorCodes.ViesInvalid, (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ValidateSupplierInvoice(saved.Id)))).Code);
        Permissions.Remove(PurchasingPermissions.InvoiceEditVat);
        await Assert.ThrowsAnyAsync<ErpException>(() => Send(new KeepInvoiceReverseCharge(saved.Id, "Cod în curs de reînregistrare, confirmat de furnizor")));
        Permissions.Add(PurchasingPermissions.InvoiceEditVat);
        await Send(new KeepInvoiceReverseCharge(saved.Id, "Cod în curs de reînregistrare, confirmat de furnizor"));
        var validated = await Send(new ValidateSupplierInvoice(saved.Id));
        Assert.Contains(validated.Warnings, w => w.Contains("VIES", StringComparison.Ordinal));

        // Nota: 408 = 401 valoarea, 4426 = 4427 TVA-ul autolichidat la cota românească.
        var payload = await Query<string>("SELECT TOP (1) Payload FROM core.Outbox WHERE EventType LIKE N'%.FacturaFurnizorValidata' AND Payload LIKE @id ORDER BY Id DESC",
            new { id = $"%\"invoiceId\":{saved.Id},%" });
        var evt = JsonSerializer.Deserialize<FacturaFurnizorValidata>(payload, Json)!;
        Assert.Contains("ReverseCharge", evt.Accounting!.Flags);
        Assert.Equal(line.VatAmountRon, evt.Accounting.Components.Where(c => c.Component == "Vat").Sum(c => c.AmountRon));
        Assert.All(evt.Accounting.Components.Where(c => c.Component == "Vat"), c => Assert.Equal("A-IC-B", c.OperationTypeCode));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A6-A13")]
    public async Task An_import_invoice_has_no_vat_and_proposes_the_trade_data_for_the_customs_declaration()
    {
        var date = new DateOnly(2026, 11, 20);
        await Rate("USD", date, 4.4085m);
        await NoApproval();
        var supplier = await ForeignSupplier("CN", "CN", "USD", "CIF", "1");
        var (item, uom) = await NewStockItem();
        await Execute("""
            UPDATE i SET CnCode = '39191080', NetWeightKg = 0.05 FROM core.Item AS i JOIN core.ItemVariant AS v ON v.ItemId = i.Id WHERE v.Id = @item
            """, new { item });
        var saved = await Send(new SaveSupplierInvoice(null, null, supplier, "USD", Header(Unique("NP-2611-"), date),
            [new SupplierInvoiceLineInput(null, item, uom, 24000m, 0.42m, null, null, null, null, null, null, null)], null, null));

        var invoice = await Send(new GetSupplierInvoice(saved.Id));
        Assert.Equal(("A-IMP", 0m), (invoice.Lines.Single().VatOperationType, invoice.Header.VatAmount));
        Assert.Equal((10080m, 44437.68m), (invoice.Header.TotalAmount, invoice.Header.TotalAmountRon));
        var trade = (await Send(new GetSupplierInvoiceTrade(saved.Id)))!;
        Assert.Equal(("CIF", "1", "CN"), (trade.Incoterm, trade.TransportModeCode, trade.DispatchCountryCode));
        Assert.Null(trade.ViesCheck);
        Assert.Null(trade.VatExigibilityDate);
        var tradeLine = trade.Lines.Single();
        Assert.Equal(("CN", "39191080", 1200m), (tradeLine.OriginCountryCode, tradeLine.CnCode, tradeLine.NetMassKg));

        // Corectarea pe ciornă: containerul și țara de origine.
        await Send(new SaveSupplierInvoiceTrade(saved.Id, new InvoiceTradeSave("CIF", "Constanța", "1", "11", "MSKU 7310442", "CN", date,
            [new InvoiceLineTradeInput(tradeLine.LineId, "TR", "3919 10 80", 1200m, null)])));
        var corrected = (await Send(new GetSupplierInvoiceTrade(saved.Id)))!;
        Assert.Equal(("MSKU 7310442", "TR", "39191080"), (corrected.ContainerOrVehicleNo, corrected.Lines.Single().OriginCountryCode, corrected.Lines.Single().CnCode));
        Assert.Equal("CORE_INVALID_REFERENCE", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new SaveSupplierInvoiceTrade(saved.Id,
            new InvoiceTradeSave("ZZZ", null, null, null, null, null, null, []))))).Code);

        // Contarea: 408 = 401 la cursul facturii, fără TVA; nu e taxare inversă (nu intră în D390).
        await Send(new ValidateSupplierInvoice(saved.Id));
        var payload = await Query<string>("SELECT TOP (1) Payload FROM core.Outbox WHERE EventType LIKE N'%.FacturaFurnizorValidata' AND Payload LIKE @id ORDER BY Id DESC",
            new { id = $"%\"invoiceId\":{saved.Id},%" });
        var evt = JsonSerializer.Deserialize<FacturaFurnizorValidata>(payload, Json)!;
        Assert.DoesNotContain("ReverseCharge", evt.Accounting!.Flags);
        Assert.Equal(44437.68m, evt.Accounting.Components.Single(c => c.Component == "GoodsReceived").AmountRon);
        Assert.DoesNotContain(evt.Accounting.Components, c => c.Component.StartsWith("Vat", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Criteriu", "R315")]
    public async Task The_vies_check_and_the_terms_of_a_draft_are_those_of_its_supplier()
    {
        var date = new DateOnly(2026, 11, 20);
        await Rate("EUR", date, 5.0910m);
        await NoApproval();
        var first = await ForeignSupplier("DE", "DE", "EUR", "FCA", "3");
        var second = await ForeignSupplier("FR", "FR", "EUR", "DAP", "1");
        var plain = await NewStockItem();
        var turkish = await NewStockItem();
        await Execute("INSERT INTO core.ItemTradeInfo (ItemId, CountryOfOriginCode, ModifiedBy) SELECT ItemId, 'TR', 1 FROM core.ItemVariant WHERE Id = @Item", new { Item = turkish.VariantId });
        Vies.Valid = false;
        var saved = await Send(new SaveSupplierInvoice(null, null, first, "EUR", Header(Unique("WT-26-"), date), [NewLine(plain, 10m, 9.5m), NewLine(turkish, 5m, 2m)], null, null));
        await Send(new KeepInvoiceReverseCharge(saved.Id, "Cod în curs de reînregistrare, confirmat de furnizor"));
        var trade = (await Send(new GetSupplierInvoiceTrade(saved.Id)))!;
        await Send(new SaveSupplierInvoiceTrade(saved.Id, new InvoiceTradeSave(trade.Incoterm, trade.IncotermPlace, trade.TransportModeCode, trade.TransactionNatureCode, "B 12 XYZ",
            trade.DispatchCountryCode, trade.SupplyDate, [])));

        // Același furnizor: verificarea și motivul rămân, fără altă întrebare la VIES.
        var calls = Vies.Calls;
        trade = (await Modify(saved.Id, lines: old => [Kept(old[0], 12m), Kept(old[1])]))!;
        Assert.Equal((calls, first, false), (Vies.Calls, trade.ViesCheck!.PartnerId, string.IsNullOrEmpty(trade.ReverseChargeReason)));

        // Alt furnizor: verificarea lui, condițiile și țara lui; motivul aprobat pentru celălalt nu mai ține.
        trade = (await Modify(saved.Id, second))!;
        Assert.Equal((second, (bool?)false, (string?)null), (trade.ViesCheck!.PartnerId, trade.ViesCheck.IsValid, trade.ReverseChargeReason));
        Assert.Equal(("DAP", "1", "FR", "B 12 XYZ"), (trade.Incoterm, trade.TransportModeCode, trade.DispatchCountryCode, trade.ContainerOrVehicleNo));
        Assert.Equal(["FR", "TR"], trade.Lines.Select(l => l.OriginCountryCode));
        Assert.Equal(InvoiceTradeErrorCodes.ViesInvalid, (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ValidateSupplierInvoice(saved.Id)))).Code);

        // Furnizorul din România nu are date de comerț exterior; înapoi la cel din UE, datele și verificarea se fac din nou.
        var domestic = await NewSupplier();
        Assert.Null(await Modify(saved.Id, domestic));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM purch.SupplierInvoiceLineTrade WHERE InvoiceId = @Id", new { saved.Id }));
        Vies.Valid = true;
        trade = (await Modify(saved.Id, first))!;
        Assert.Equal((first, (bool?)true, "FCA", "DE"), (trade.ViesCheck!.PartnerId, trade.ViesCheck.IsValid, trade.Incoterm, trade.Lines[0].OriginCountryCode));
        Assert.DoesNotContain((await Send(new ValidateSupplierInvoice(saved.Id))).Warnings, w => w.Contains("VIES", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Criteriu", "R315")]
    public async Task The_supply_date_of_a_draft_follows_the_invoice_date_unless_it_was_corrected()
    {
        var (november, december) = (new DateOnly(2026, 11, 20), new DateOnly(2026, 12, 18));
        await Rate("EUR", november, 5.0910m);
        await Rate("EUR", december, 5.0950m);
        var supplier = await ForeignSupplier("DE", "DE", "EUR");
        var saved = await Send(new SaveSupplierInvoice(null, null, supplier, "EUR", Header(Unique("WT-26-"), november), [NewLine(await NewStockItem(), 10m, 9.5m)], null, null));
        var trade = (await Modify(saved.Id, date: december))!;
        Assert.Equal((december, december), (trade.SupplyDate, trade.VatExigibilityDate));

        // Livrarea corectată de utilizator rămâne: factura e emisă după 15 ale lunii următoare, deci TVA-ul e exigibil pe 15.
        await Send(new SaveSupplierInvoiceTrade(saved.Id, new InvoiceTradeSave(null, null, null, null, null, "DE", november, [])));
        trade = (await Modify(saved.Id, date: december.AddDays(-1)))!;
        Assert.Equal((november, new DateOnly(2026, 12, 15)), (trade.SupplyDate, trade.VatExigibilityDate));
    }

    [Fact]
    [Trait("Criteriu", "R315")]
    public async Task The_supply_date_of_a_draft_from_a_receipt_stays_the_receipt_date()
    {
        await Rate("EUR", Today, 5.0910m);
        await Rate("EUR", Today.AddDays(-1), 5.0910m);
        var supplier = await ForeignSupplier("DE", "DE", "EUR");
        var (item, uom) = await NewStockItem();
        var receipt = await Send(new SaveGoodsReceipt(null, await TransactionId("NIR-MAN"), supplier, null, await NewWarehouse(), Today, null, SupplierDocKind.DeliveryNote,
            Unique("AV "), Today, null, [new GoodsReceiptLineInput(null, item, uom, 10m, null, 9.5m, null, null, null, null, false, null, null, null)], null));
        await Send(new ValidateGoodsReceipt(receipt.Id));
        var line = (await Send(new GetGoodsReceipt(receipt.Id))).Lines.Single();
        var saved = await Send(new GenerateSupplierInvoice(await TransactionId("FF-NIR"),
            [new GenerationPick(PurchaseDocumentTypes.GoodsReceipt, receipt.Id, line.Id, 10m, null, null)], Header(Unique("WT-26-"), Today)));
        Assert.Equal(Today, (await Send(new GetSupplierInvoiceTrade(saved.Id)))!.SupplyDate);
        var trade = (await Modify(saved.Id, date: Today.AddDays(-1)))!;
        Assert.Equal((Today.AddDays(-1), Today), (trade.DocumentDate, trade.SupplyDate));
    }

    [Fact]
    [Trait("Criteriu", "R315")]
    public async Task The_trade_data_of_a_line_go_with_it_and_follow_its_quantity()
    {
        var date = new DateOnly(2026, 11, 20);
        await Rate("USD", date, 4.4085m);
        var supplier = await ForeignSupplier("CN", "CN", "USD");
        var item = await NewStockItem();
        await Execute("UPDATE i SET CnCode = '85171300', NetWeightKg = 0.05 FROM core.Item AS i JOIN core.ItemVariant AS v ON v.ItemId = i.Id WHERE v.Id = @Item", new { Item = item.VariantId });
        var saved = await Send(new SaveSupplierInvoice(null, null, supplier, "USD", Header(Unique("NP-"), date), [NewLine(item, 10m, 1m), NewLine(item, 20m, 1m)], null, null));
        var trade = (await Send(new GetSupplierInvoiceTrade(saved.Id)))!;
        Assert.Equal([("CN", 0.5m, 10m), ("CN", 1m, 20m)], Data(trade));
        await Send(new SaveSupplierInvoiceTrade(saved.Id, new InvoiceTradeSave(null, null, null, null, null, "CN", date,
            [new InvoiceLineTradeInput(trade.Lines[1].LineId, "TR", "85171300", 1.2m, 20m)])));

        // Liniile schimbate între ele: fiecare cu datele ei, și cele corectate.
        Assert.Equal([("TR", 1.2m, 20m), ("CN", 0.5m, 10m)], Data((await Modify(saved.Id, lines: old => [Kept(old[1]), Kept(old[0])]))!));

        // Linia corectată trece pe locul 2, cu altă cantitate; pe locul ei stă o linie nouă cu același articol, propusă din nou.
        Assert.Equal([("CN", 0.15m, 3m), ("TR", 12m, 200m)], Data((await Modify(saved.Id, lines: old => [NewLine(item, 3m, 1m), Kept(old[0], 200m)]))!));

        // Prima linie scoasă: cea rămasă nu ia masa ei.
        Assert.Equal([("TR", 12m, 200m)], Data((await Modify(saved.Id, lines: old => [Kept(old[1])]))!));

        // Linia înlocuită cu una nouă, pe același loc și cu același articol: datele se propun din nou.
        trade = (await Modify(saved.Id, lines: _ => [NewLine(item, 4m, 1m)]))!;
        Assert.Equal([("CN", 0.2m, 4m)], Data(trade));

        // Masa care n-ar mai încăpea în coloană rămâne necompletată; ciorna se salvează.
        const decimal huge = 1_000_000_000_000m;
        await Send(new SaveSupplierInvoiceTrade(saved.Id, new InvoiceTradeSave(null, null, null, null, null, "CN", date,
            [new InvoiceLineTradeInput(trade.Lines[0].LineId, "CN", "85171300", huge, huge)])));
        Assert.Equal([("CN", null, null)], Data((await Modify(saved.Id, lines: old => [Kept(old[0], 4000m)]))!));

        static (string?, decimal?, decimal?)[] Data(InvoiceTradeDto trade) => [.. trade.Lines.Select(l => (l.OriginCountryCode, l.NetMassKg, l.SupplementaryQty))];
    }

    /// <summary>Procedura nu atinge factura altei firme (SP-25): refuză cu 53017, iar datele de comerț exterior rămân cum erau.</summary>
    [Fact]
    [Trait("Criteriu", "R315")]
    public async Task The_trade_data_follow_only_an_invoice_of_the_company()
    {
        var date = new DateOnly(2026, 11, 20);
        await Rate("USD", date, 4.4085m);
        var supplier = await ForeignSupplier("CN", "CN", "USD");
        var saved = await Send(new SaveSupplierInvoice(null, null, supplier, "USD", Header(Unique("NP-"), date), [NewLine(await NewStockItem(), 10m, 1m)], null, null));
        var before = JsonSerializer.Serialize(await Send(new GetSupplierInvoiceTrade(saved.Id)), Json);

        // Alt furnizor, altă dată și nicio linie păstrată: la factura firmei ar șterge datele liniei și ar lua din nou condițiile furnizorului.
        Task Follow(int company) => Execute("""
            EXEC purch.usp_SupplierInvoiceTrade_Follow @CompanyId = @company, @InvoiceId = @Id, @OldPartnerId = 0, @OldDocumentDate = '2026-11-19', @Lines = N'[]', @UserId = 1;
            """, new { company, saved.Id });
        Assert.Equal(53017, (await Assert.ThrowsAsync<SqlException>(() => Follow(Database.OtherCompanyId))).Number);
        Assert.Equal(before, JsonSerializer.Serialize(await Send(new GetSupplierInvoiceTrade(saved.Id)), Json));
        await Follow(Database.CompanyId);
        Assert.Null(Assert.Single((await Send(new GetSupplierInvoiceTrade(saved.Id)))!.Lines).OriginCountryCode);
    }
}
