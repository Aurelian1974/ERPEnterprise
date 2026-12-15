using System.Text.Json;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Settlement;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Facturile furnizorilor din afara României pe SQL Server real (02.04 A6 4.1, 4.1.1; pasul A6.2): achiziția intracomunitară cu VIES (A6-A6) și exigibilitatea,
/// factura de import fără TVA, cu datele de comerț exterior propuse pentru DVI (A6-A13, partea facturii).
/// </summary>
[Collection(SqlServerCollection.Name)]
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
}
