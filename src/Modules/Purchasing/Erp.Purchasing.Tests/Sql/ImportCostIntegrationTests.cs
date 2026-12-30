using System.Text.Json;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Settlement;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Import;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Application.Settings;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Importul pe SQL Server real, cu Stocurile (02.04 A6.3): DVI-ul Ningbo cu taxele propuse și contarea (A6-A1, A6-A12, A6-A10, A6-A13 partea DVI), NIR-ul de import cu
/// costul complet din patru componente și diferența de curs (A6-A2), repartizarea după greutate și consumul liniilor de cost (A6-A3, A6-A4).
/// </summary>
[Trait("Category", "Integration")]
public sealed class ImportCostIntegrationTests(PurchasingDatabase database) : ReceiptTestBase(database), IClassFixture<PurchasingDatabase>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly DateOnly InvoiceDate = new(2026, 11, 20);
    private static readonly DateOnly DviDate = new(2026, 11, 24);

    private Task NoApproval() =>
        Execute("UPDATE purch.PurchaseSettings SET InvoiceApprovalWithoutOrderAboveRon = 100000000 WHERE CompanyId = @CompanyId", new { Database.CompanyId });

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

    private async Task<int> Supplier(string country, string currency)
    {
        var code = Unique("NB");
        return await Query<int>("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountryCode, IsActive, CreatedBy)
            VALUES (@Code, @Code, 1, @Code, 0, 1, 1, N'Port Rd 1', N'Ningbo', @Country, 1, 1);
            DECLARE @Id int = SCOPE_IDENTITY();
            INSERT INTO purch.SupplierTerms (CompanyId, PartnerId, CurrencyCode, LeadTimeDays, OrderEmail, ConfirmationRequired, AutoEmailSupplier, Incoterm, TransportModeCode, CreatedBy)
            VALUES (@CompanyId, @Id, @Currency, 0, N'sales@supplier.test', 0, 1, 'CIF', '1', 1);
            SELECT @Id;
            """, new { Code = code, Country = country, Currency = currency, Database.CompanyId });
    }

    /// <summary>Articolul stocabil cu codul NC8, masa și cota TVA 21%.</summary>
    private async Task<(int Variant, int Uom)> TradeItem(string? cn, decimal weightKg)
    {
        var (variant, uom) = await NewStockItem();
        await Execute("""
            UPDATE i SET CnCode = @cn, NetWeightKg = @weightKg, GrossWeightKg = @weightKg,
                DefaultVatRateId = (SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] = 21 AND ValidTo IS NULL ORDER BY Id)
            FROM core.Item AS i JOIN core.ItemVariant AS v ON v.ItemId = i.Id WHERE v.Id = @variant
            """, new { cn, weightKg, variant });
        return (variant, uom);
    }

    private async Task<SupplierInvoiceDetail> ValidatedInvoice(int supplier, string currency, DateOnly date, params SupplierInvoiceLineInput[] lines)
    {
        var saved = await Send(new SaveSupplierInvoice(null, null, supplier, currency, new InvoiceHeaderInput(Unique("NP-"), date, null, null, 0, null, null, null, null, null, null),
            lines, null, null));
        await Send(new ValidateSupplierInvoice(saved.Id));
        return await Send(new GetSupplierInvoice(saved.Id));
    }

    /// <summary>O factură de serviciu de cost (transport, comision) de la un furnizor român, cu linia de tip cost de achiziție.</summary>
    private async Task<SupplierInvoiceDetail> AuxiliaryInvoice(decimal amount, bool validate = true)
    {
        var supplier = await NewSupplier();
        var (service, uom) = await NewStockItem();
        await Execute("UPDATE i SET IsStockable = 0, ItemType = 6 FROM core.Item AS i JOIN core.ItemVariant AS v ON v.ItemId = i.Id WHERE v.Id = @service", new { service });
        var saved = await Send(new SaveSupplierInvoice(null, null, supplier, "RON",
            new InvoiceHeaderInput(Unique("TL "), InvoiceDate, null, null, 4, null, null, null, null, null, null),
            [new SupplierInvoiceLineInput(null, service, uom, 1m, amount, null, null, null, null, null, null, null)], null, null));
        var line = Assert.Single((await Send(new GetSupplierInvoice(saved.Id))).Lines);
        Assert.Equal(InvoiceLineKind.LandedCost, await Send(new SetSupplierInvoiceLineKind(saved.Id, line.Id, InvoiceLineKind.LandedCost)));
        if (validate)
        {
            await Send(new ValidateSupplierInvoice(saved.Id));
        }

        return await Send(new GetSupplierInvoice(saved.Id));
    }

    private async Task<T> Payload<T>(string eventType, string idField, long id) =>
        JsonSerializer.Deserialize<T>(await Query<string>($"SELECT TOP (1) Payload FROM core.Outbox WHERE EventType LIKE N'%.{eventType}' AND Payload LIKE @id ORDER BY Id DESC",
            new { id = $"%\"{idField}\":{id},%" }), Json)!;

    [Fact]
    public async Task Customs_duties_reinvoiced_by_the_broker_move_the_debt_from_customs_to_the_broker_without_vat()
    {
        await NoApproval();
        var broker = await NewSupplier();
        var (fee, uom) = await NewStockItem();
        await Execute("UPDATE i SET IsStockable = 0, ItemType = 6 FROM core.Item AS i JOIN core.ItemVariant AS v ON v.ItemId = i.Id WHERE v.Id = @fee", new { fee });
        var zero = await Query<int>("SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] = 0 AND ValidFrom <= @InvoiceDate ORDER BY ValidFrom DESC",
            new { InvoiceDate = InvoiceDate.ToDateTime(TimeOnly.MinValue) });
        var standard = await Query<int>("SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] > 0 AND ValidFrom <= @InvoiceDate ORDER BY [Percent] DESC, ValidFrom DESC",
            new { InvoiceDate = InvoiceDate.ToDateTime(TimeOnly.MinValue) });
        var header = new InvoiceHeaderInput(Unique("VE-"), InvoiceDate, null, null, 4, null, null, null, null, null, null);
        var saved = await Send(new SaveSupplierInvoice(null, null, broker, "RON", header, [
            new SupplierInvoiceLineInput(null, fee, uom, 1m, 2890.74m, null, zero, null, null, null, null, null),
            new SupplierInvoiceLineInput(null, fee, uom, 1m, 650m, null, standard, null, null, null, null, null)], null, null));
        var lines = (await Send(new GetSupplierInvoice(saved.Id))).Lines.OrderBy(l => l.LineNumber).ToList();
        var taxes = lines[0];
        var commission = lines[1];

        // Linia cu TVA nu se poate marca refacturată, marfa nu se schimbă, iar cea fără TVA devine „taxe vamale refacturate”.
        Assert.Equal(ImportErrorCodes.LineKindInvalid, (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new SetSupplierInvoiceLineKind(saved.Id, commission.Id, InvoiceLineKind.CustomsReinvoice)))).Code);
        Assert.Equal(ImportErrorCodes.LineKindInvalid, (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new SetSupplierInvoiceLineKind(saved.Id, taxes.Id, InvoiceLineKind.Goods)))).Code);
        await Send(new SetSupplierInvoiceLineKind(saved.Id, taxes.Id, InvoiceLineKind.CustomsReinvoice));
        Assert.Equal(InvoiceLineKind.CustomsReinvoice, (await Send(new GetSupplierInvoice(saved.Id))).Lines.Single(l => l.Id == taxes.Id).LineKind);

        // Contarea: 446 = 401 pentru taxe (componenta CustomsReinvoiced, fără TVA), comisionul rămâne serviciu cu TVA.
        await Send(new ValidateSupplierInvoice(saved.Id));
        var evt = await Payload<FacturaFurnizorValidata>("FacturaFurnizorValidata", "invoiceId", saved.Id);
        var reinvoiced = evt.Accounting!.Components.Single(c => c.Component == "CustomsReinvoiced");
        Assert.Equal((2890.74m, taxes.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)), (reinvoiced.AmountRon, reinvoiced.SourceLineRef));
        Assert.DoesNotContain(evt.Accounting.Components, c => c.Component == "Vat" && c.SourceLineRef == reinvoiced.SourceLineRef);
        Assert.Equal(3, await Query<int>("""
            SELECT COUNT(*) FROM fin.PostingModelLine AS l JOIN fin.PostingModelVariant AS v ON v.Id = l.VariantId JOIN fin.PostingModel AS m ON m.Id = v.ModelId
            JOIN fin.GlAccount AS a ON a.Id = l.DefaultAccountId
            WHERE m.EventType = 'FacturaFurnizorValidata' AND l.Component = 'CustomsReinvoiced' AND l.Side = 1 AND l.AccountKey = 'CustomsDuty' AND a.Code = N'446'
            """));

        // Pe factura validată felul liniei nu se mai schimbă.
        Assert.Equal("PURCH_INVOICE_NOT_EDITABLE", (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new SetSupplierInvoiceLineKind(saved.Id, taxes.Id, InvoiceLineKind.Service)))).Code);
    }

    [Fact]
    public async Task The_line_kind_is_proposed_from_the_item_marking_and_only_services_can_be_marked()
    {
        // Decizia din 08.12.2026 (A5 regula 3, A6 4.3): marcajul articolului propune felul liniei; taxele refacturate doar pe linia fără TVA, altfel serviciu.
        Permissions.Add(PurchasingPermissions.SettingsManage);
        var supplier = await NewSupplier();
        var (fee, uom) = await NewStockItem();
        var (goods, _) = await NewStockItem();
        await Execute("UPDATE i SET IsStockable = 0, ItemType = 6 FROM core.Item AS i JOIN core.ItemVariant AS v ON v.ItemId = i.Id WHERE v.Id = @fee", new { fee });
        var feeItem = await Query<int>("SELECT ItemId FROM core.ItemVariant WHERE Id = @fee", new { fee });
        var goodsItem = await Query<int>("SELECT ItemId FROM core.ItemVariant WHERE Id = @goods", new { goods });

        Assert.Equal("PURCH_INVALID_DATA", (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new SaveItemPurchaseSettings(goodsItem, InvoiceLineKind.LandedCost, null)))).Code);
        Assert.Null((await Send(new GetItemPurchaseSettings(feeItem))).InvoiceLineKind);
        var marked = await Send(new SaveItemPurchaseSettings(feeItem, InvoiceLineKind.LandedCost, null));
        Assert.Equal(InvoiceLineKind.LandedCost, marked.InvoiceLineKind);
        Assert.Equal("PURCH_CONCURRENCY_CONFLICT", (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new SaveItemPurchaseSettings(feeItem, InvoiceLineKind.CustomsReinvoice, null)))).Code);

        var zero = await Query<int>("SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] = 0 AND ValidFrom <= @InvoiceDate ORDER BY ValidFrom DESC",
            new { InvoiceDate = InvoiceDate.ToDateTime(TimeOnly.MinValue) });
        async Task<List<InvoiceLineKind>> Kinds()
        {
            var saved = await Send(new SaveSupplierInvoice(null, null, supplier, "RON", new InvoiceHeaderInput(Unique("MK-"), InvoiceDate, null, null, 4, null, null, null, null, null, null), [
                new SupplierInvoiceLineInput(null, fee, uom, 1m, 100m, null, zero, null, null, null, null, null),
                new SupplierInvoiceLineInput(null, fee, uom, 1m, 200m, null, null, null, null, null, null, null)], null, null));
            return [.. (await Send(new GetSupplierInvoice(saved.Id))).Lines.OrderBy(l => l.LineNumber).Select(l => l.LineKind)];
        }

        Assert.Equal([InvoiceLineKind.LandedCost, InvoiceLineKind.LandedCost], await Kinds());
        var reinvoice = await Send(new SaveItemPurchaseSettings(feeItem, InvoiceLineKind.CustomsReinvoice, marked.RowVersion));
        Assert.Equal([InvoiceLineKind.CustomsReinvoice, InvoiceLineKind.Service], await Kinds());
        Assert.Null((await Send(new SaveItemPurchaseSettings(feeItem, null, reinvoice.RowVersion))).InvoiceLineKind);
        Assert.Equal([InvoiceLineKind.Service, InvoiceLineKind.Service], await Kinds());
    }

    [Fact]
    [Trait("Criteriu", "02.04-A6-A12")]
    public void Duty_proposals_follow_origin_preference_proof_and_add_antidumping()
    {
        DutyRate R(string? country, string pref, byte measure, decimal rate, string? proof = null) =>
            new(1, "39191080", country, null, [], pref, measure, rate, proof, new DateOnly(2026, 1, 1), null);
        var rates = new[] { R(null, "100", 1, 6.5m), R("TR", "300", 1, 0m, "A.TR"), R("CN", "100", 2, 10m) };

        Assert.Equal(6.5m, ImportCostRules.Propose(rates, "39191080", "CN", "100", false, DviDate).DutyRatePct);
        Assert.Equal(10m, ImportCostRules.Propose(rates, "39191080", "CN", "100", false, DviDate).AdditionalRatePct);
        Assert.Equal(0m, ImportCostRules.Propose(rates, "3919108000", "TR", "300", true, DviDate).DutyRatePct);
        Assert.Equal(6.5m, ImportCostRules.Propose(rates, "39191080", "TR", "300", false, DviDate).DutyRatePct);   // fara dovada: erga omnes
        Assert.Null(ImportCostRules.Propose(rates, "84713000", "CN", "100", false, DviDate).DutyRatePct);
        Assert.Equal([1600m, 800m], ImportCostRules.Split(2400m, [600m, 300m], TestPrecision.Default));
        Assert.Equal([1640.29m, 759.71m], ImportCostRules.Split(2400m, [14250m, 6600m], TestPrecision.Default));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A7-A6")]
    public async Task A_customs_duty_different_from_the_proposal_is_written_in_the_exception_log_at_validation()
    {
        await NoApproval();
        await Rate("USD", InvoiceDate, 4.4085m);
        var supplier = await Supplier("CN", "USD");
        var (band, uom) = await TradeItem("39191080", 0.05m);
        await Send(new SaveCustomsDutyRate(null, "39191080", null, null, "100", 1, 6.5m, null, new DateOnly(2026, 1, 1), null));
        var invoice = await ValidatedInvoice(supplier, "USD", InvoiceDate, new SupplierInvoiceLineInput(null, band, uom, 24000m, 0.42m, null, null, null, null, null, null, null));
        var generated = await Send(new GenerateCustomsDeclaration(invoice.Header.Id, "26ROCT1900I0047899", DviDate, 4.4120m, ImportVatPaymentMode.DeferralCertificate));
        var dvi = await Send(new GetCustomsDeclaration(generated.Id));
        var (h, line) = (dvi.Header, Assert.Single(dvi.Lines));

        // Vama a stabilit 100 lei în plus față de propunerea de 6,5%: validarea avertizează și scrie excepția, cu diferența în lei.
        await Send(new SaveCustomsDeclaration(h.Id, h.Mrn, h.DeclarationDate, "ROCT1900", null, h.DispatchCountryCode, h.OriginCountryCode, null, null, null,
            h.CustomsExchangeRate, null, h.VatPaymentMode, null, [new CustomsLineInput(line.Id, line.NcCode, line.OriginCountryCode, null, null, null, line.NetMassKg,
                line.SupplementaryQty, line.InvoiceValueCurrency, line.CustomsValueRon, line.DutyRatePct, line.DutyRon + 100m, null, null, 0m, 0m, line.VatRatePct, null,
                [.. dvi.Sources.Select(s => s.InvoiceLineId)])], h.RowVersion));
        var validated = await Send(new ValidateCustomsDeclaration(h.Id));
        Assert.Contains(validated.Warnings, w => w.Contains("diferă de cea propusă", StringComparison.Ordinal));
        var logged = Assert.Single(await QueryList<(string Code, long? DocLineId, decimal? AmountRon)>(
            "SELECT ExceptionCode, DocLineId, AmountRon FROM purch.ExceptionLog WHERE DocType = 'Purchasing.ImportCustomsDeclaration' AND DocId = @Id", new { h.Id }));
        var saved = Assert.Single((await Send(new GetCustomsDeclaration(h.Id))).Lines);   // salvarea rescrie liniile
        Assert.Equal((PurchaseExceptionCodes.CustomsDutyDifferent, (long?)saved.Id, (decimal?)100m), logged);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A6-A1")]
    [Trait("Criteriu", "02.04-A6-A2")]
    [Trait("Criteriu", "02.04-A6-A10")]
    [Trait("Criteriu", "02.04-A6-A13")]
    public async Task The_customs_declaration_and_the_import_receipt_build_the_full_cost_and_close_408()
    {
        await NoApproval();
        await Rate("USD", InvoiceDate, 4.4085m);
        var supplier = await Supplier("CN", "USD");
        var (band, uom) = await TradeItem("39191080", 0.05m);
        await Send(new SaveCustomsDutyRate(null, "39191080", null, null, "100", 1, 6.5m, null, new DateOnly(2026, 1, 1), null));
        var invoice = await ValidatedInvoice(supplier, "USD", InvoiceDate, new SupplierInvoiceLineInput(null, band, uom, 24000m, 0.42m, null, null, null, null, null, null, null));
        Assert.Equal((44437.68m, 0m), (invoice.Header.TotalAmountRon, invoice.Header.VatAmountRon));

        // DVI-ul generat preia codul NC8 și țara de origine de pe linia facturii; taxa propusă 6,5% e egală cu cea din DVI.
        var mrn = await Assert.ThrowsAsync<ErpValidationException>(() =>
            Send(new GenerateCustomsDeclaration(invoice.Header.Id, "26ROCT", DviDate, 4.4120m, ImportVatPaymentMode.DeferralCertificate)));
        Assert.Contains("mrn", mrn.Errors.Keys);
        var generated = await Send(new GenerateCustomsDeclaration(invoice.Header.Id, "26ROCT1900I0047812", DviDate, 4.4120m, ImportVatPaymentMode.DeferralCertificate));
        var dvi = await Send(new GetCustomsDeclaration(generated.Id));
        var line = Assert.Single(dvi.Lines);
        Assert.Equal(("39191080", "CN", "CN"), (line.NcCode, line.OriginCountryCode, dvi.Header.DispatchCountryCode));
        Assert.Equal((44472.96m, 2890.74m, 2890.74m, 47363.70m, 9946.38m), (line.CustomsValueRon, line.ProposedDutyRon, line.DutyRon, line.VatBaseRon, line.VatRon));
        // Legăturile din Nucleu (DVI-FF, grupul CUSTOMS): linia facturii e consumată integral de linia DVI-ului, în ciornă până la validare.
        const string links = "SELECT State, SourceDocumentId, DestLineId, Qty FROM core.DocumentLink WHERE DestDocumentType = 'Purchasing.ImportCustomsDeclaration' "
            + "AND DestDocumentId = @Id AND ConsumptionGroup = 'CUSTOMS' AND SourceDocumentType = 'Purchasing.SupplierInvoice'";
        var invoiceQty = await Query<decimal>("SELECT SUM(QtyBase) FROM purch.SupplierInvoiceLine WHERE InvoiceId = @Id", new { Id = invoice.Header.Id });
        var draftLink = Assert.Single(await QueryList<(byte State, long SourceDocumentId, long? DestLineId, decimal? Qty)>(links, new { generated.Id }));
        Assert.Equal(((byte)1, invoice.Header.Id, (long?)line.Id, (decimal?)invoiceQty), draftLink);
        Assert.Equal(ImportErrorCodes.LineAlreadyDeclared, (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new GenerateCustomsDeclaration(invoice.Header.Id, "26ROCT1900I0047813", DviDate, 4.4120m, ImportVatPaymentMode.PaidAtCustoms)))).Code);

        // Un cod TARIC cu primele 8 cifre invalide e refuzat (53663); un cod diferit de al articolului dă doar avertizare.
        var h = dvi.Header;
        CustomsLineInput Input(string nc) => new(line.Id, nc, line.OriginCountryCode, null, null, null, line.NetMassKg, line.SupplementaryQty, line.InvoiceValueCurrency,
            line.CustomsValueRon, line.DutyRatePct, line.DutyRon, null, null, 0m, 0m, line.VatRatePct, null, [.. dvi.Sources.Select(s => s.InvoiceLineId)]);
        SaveCustomsDeclaration Save(string nc, byte[] version) => new(h.Id, h.Mrn, h.DeclarationDate, "ROCT1900", null, h.DispatchCountryCode, h.OriginCountryCode, null, null,
            null, h.CustomsExchangeRate, null, h.VatPaymentMode, null, [Input(nc)], version);
        var invalid = await Send(Save("3919109900", h.RowVersion));
        Assert.Equal(ImportErrorCodes.CustomsCnInvalid, (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ValidateCustomsDeclaration(h.Id)))).Code);
        var other = await Send(Save("3919101900", invalid.RowVersion));
        var validated = await Send(new ValidateCustomsDeclaration(h.Id));
        Assert.Contains(validated.Warnings, w => w.Contains("diferă de codul articolului", StringComparison.Ordinal));
        Assert.StartsWith("DVI", validated.Number, StringComparison.Ordinal);
        var activeLink = Assert.Single(await QueryList<(byte State, long SourceDocumentId, long? DestLineId, decimal? Qty)>(links, new { generated.Id }));
        Assert.Equal((byte)2, activeLink.State);

        // Contarea: 4426 = 4427 9.946,38 (certificat de amânare) și 408 = 446 2.890,74.
        var evt = await Payload<DVIValidat>("DVIValidat", "declarationId", h.Id);
        Assert.Equal(9946.38m, evt.Accounting!.Components.Single(c => c.Component == "CustomsVatDeferred").AmountRon);
        Assert.Equal(2890.74m, evt.Accounting.Components.Single(c => c.Component == "CustomsDuty").AmountRon);

        // NIR-ul de import: marfa la cursul vamal, taxa din DVI, comisionul vamal și transportul intern.
        var brokerage = await AuxiliaryInvoice(650m);
        var freight = await AuxiliaryInvoice(3100m);
        var warehouse = await NewWarehouse();
        var receipt = (await Send(new GenerateGoodsReceipt(await TransactionId("NIR-IMP"),
            [new GenerationPick(PurchaseDocumentTypes.SupplierInvoice, invoice.Header.Id, invoice.Lines[0].Id, 24000m, null, null)], DviDate.AddDays(3), warehouse))).Single();
        var draft = await Send(new GetGoodsReceipt(receipt.Id));
        await SaveCounted(draft, 24000m);
        var costs = await Send(new ApplyImportCosts(receipt.Id, h.Id, [new LandedCostPick(brokerage.Lines[0].Id, LandedCostComponent.CustomsBrokerage),
            new LandedCostPick(freight.Lines[0].Id, LandedCostComponent.FreightDomestic)]));
        Assert.Equal(4, costs.Count);
        Assert.Equal(51113.70m, costs.Sum(c => c.AmountRon));
        var nir = await Send(new ValidateGoodsReceipt(receipt.Id));
        // Linia de cost consumată de NIR-ul de import nu mai intră într-un CA (53655).
        Assert.Equal(ImportErrorCodes.LandedCostConsumed, (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new AllocateLandedCost(brokerage.Header.Id,
            [brokerage.Lines[0].Id], [receipt.Id], LandedCostComponent.CustomsBrokerage, null, null, null)))).Code);
        var validatedReceipt = await Send(new GetGoodsReceipt(receipt.Id));
        Assert.Equal(2.1297m, decimal.Round(validatedReceipt.Lines.Single().UnitCostRon, 4));
        var receiptEvent = await Payload<ReceptieNIRValidata>("ReceptieNIRValidata", "receiptId", receipt.Id);
        Assert.Equal(35.28m, receiptEvent.Accounting!.Components.Single(c => c.Component == "ImportFxGain").AmountRon);

        // Stornarea DVI-ului consumat de un NIR validat e refuzată (53661).
        Assert.Equal(ImportErrorCodes.CustomsReversalHasReceipt, (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ReverseCustomsDeclaration(h.Id)))).Code);
        Assert.NotNull(nir.Number);

        // Factura stornată intern după NIR-ul de import (A5 4.11, R218): marfa redevine nefacturată la valoarea facturii, fără TVA pe 4428 (cel din DVI rămâne),
        // iar factura nouă din același NIR închide 408.
        Permissions.Add(PurchasingPermissions.InvoiceReverse);
        await Send(new ReverseSupplierInvoice(invoice.Header.Id, "Factură greșită"));
        var notInvoiced = Assert.Single(await Send(new GetReceivedNotInvoiced(Today)), r => r.PartnerId == supplier);
        Assert.Equal((receipt.Id, 44437.68m, 0m), (notInvoiced.DocumentId, notInvoiced.NetAmountRon, notInvoiced.VatAmountRon));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%.TvaReceptieNefacturata' "
            + "AND CAST(JSON_VALUE(Payload, '$.receiptId') AS bigint) = @Id", new { receipt.Id }));
        var again = await Send(new GenerateSupplierInvoice(await TransactionId("FF-NIR"),
            [new GenerationPick(PurchaseDocumentTypes.GoodsReceipt, receipt.Id, validatedReceipt.Lines.Single().Id, 24000m, null, null)],
            new InvoiceHeaderInput(Unique("RE-"), InvoiceDate, null, null, 0, null, null, null, null, null, null)));
        await Send(new ValidateSupplierInvoice(again.Id));
        var closing = await Payload<FacturaFurnizorValidata>("FacturaFurnizorValidata", "invoiceId", again.Id);
        Assert.Equal(44437.68m, closing.Accounting!.Components.Single(c => c.Component == "GoodsReceived").AmountRon);
        Assert.DoesNotContain(await Send(new GetReceivedNotInvoiced(Today)), r => r.PartnerId == supplier);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A6-A3")]
    [Trait("Criteriu", "02.04-A6-A4")]
    public async Task A_late_transport_invoice_is_allocated_by_weight_and_a_cost_line_is_allocated_only_once()
    {
        await NoApproval();
        var supplier = await NewSupplier();
        var warehouse = await NewWarehouse();
        var (filter10, uom10) = await TradeItem("84212100", 0.40m);
        var (filter20, uom20) = await TradeItem("84212100", 0.60m);
        var order = await SentOrder(supplier, warehouse, OrderLine(filter10, uom10, 1500m, 48.3645m), OrderLine(filter20, uom20, 500m, 67.18m));
        var generated = await Send(new GenerateGoodsReceipt(await PalletTransaction(),
            [OrderPick(order.Header.Id, order.Lines[0].Id, 1500m), OrderPick(order.Header.Id, order.Lines[1].Id, 500m)], null, null));
        var draft = await Send(new GetGoodsReceipt(generated.Single().Id));
        await SaveCounted(draft, 1500m, null, CountedLine(draft.Lines[1], 500m));
        await Send(new ValidateGoodsReceipt(draft.Header.Id));

        var transport = await AuxiliaryInvoice(2400m);
        var allocation = await Send(new AllocateLandedCost(transport.Header.Id, [transport.Lines[0].Id], [draft.Header.Id], LandedCostComponent.FreightExternal,
            null, null, null));
        Assert.Equal(AllocationBasis.Weight, allocation.Basis);
        Assert.Equal([1600m, 800m], allocation.Targets.OrderBy(t => t.ReceiptLineId).Select(t => t.AmountRon));
        Assert.Equal(ImportErrorCodes.LandedCostConsumed, (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new AllocateLandedCost(transport.Header.Id,
            [transport.Lines[0].Id], [draft.Header.Id], LandedCostComponent.FreightExternal, null, null, null)))).Code);
        var costs = await Send(new GetReceiptLineCosts(draft.Header.Id));
        Assert.Equal(2400m, costs.Where(c => c.Component == LandedCostComponent.FreightExternal).Sum(c => c.AmountRon));

        // Baza „greutate” cu o linie fără greutate e refuzată (53657).
        var other = await AuxiliaryInvoice(100m);
        await Execute("UPDATE i SET NetWeightKg = NULL, GrossWeightKg = NULL FROM core.Item AS i JOIN core.ItemVariant AS v ON v.ItemId = i.Id WHERE v.Id = @filter20",
            new { filter20 });
        Assert.Equal(ImportErrorCodes.LandedCostNoBasis, (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new AllocateLandedCost(other.Header.Id,
            [other.Lines[0].Id], [draft.Header.Id], LandedCostComponent.FreightExternal, AllocationBasis.Weight, null, null)))).Code);
        Assert.Equal(ImportErrorCodes.LandedCostSumMismatch, (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new AllocateLandedCost(other.Header.Id,
            [other.Lines[0].Id], [draft.Header.Id], LandedCostComponent.Other, null, [new ManualLandedAmount(draft.Lines[0].Id, 60m)], null)))).Code);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A6-A7")]
    public async Task Intrastat_values_add_the_freight_paid_by_the_buyer_to_the_invoiced_value()
    {
        await NoApproval();
        await Rate("EUR", Today, 5.0910m);
        var code = Unique("WT");
        var supplier = await Query<int>("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountryCode, IsActive, CreatedBy)
            VALUES (@Code, @Code, 1, @Code, 0, 1, 1, N'Industriestr. 4', N'Stuttgart', 'DE', 1, 1);
            DECLARE @Id int = SCOPE_IDENTITY();
            INSERT INTO purch.SupplierTerms (CompanyId, PartnerId, CurrencyCode, LeadTimeDays, OrderEmail, ConfirmationRequired, AutoEmailSupplier, Incoterm,
                IncotermPlace, TransportModeCode, TransactionNatureCode, CreatedBy)
            VALUES (@CompanyId, @Id, 'EUR', 0, N'orders@wasser.test', 0, 1, 'FCA', N'Stuttgart', '3', '11', 1);
            SELECT @Id;
            """, new { Code = code, Database.CompanyId });
        var warehouse = await NewWarehouse();
        var (filter10, uom10) = await TradeItem("84212100", 0.40m);
        var (filter20, uom20) = await TradeItem("84212100", 0.60m);
        var order = await SentOrder(supplier, warehouse, OrderLine(filter10, uom10, 1500m, 9.50m), OrderLine(filter20, uom20, 500m, 13.20m));
        var generated = await Send(new GenerateGoodsReceipt(await PalletTransaction(),
            [OrderPick(order.Header.Id, order.Lines[0].Id, 1500m), OrderPick(order.Header.Id, order.Lines[1].Id, 500m)], null, null));
        var draft = await Send(new GetGoodsReceipt(generated.Single().Id));
        await SaveCounted(draft, 1500m, null, CountedLine(draft.Lines[1], 500m));
        await Send(new ValidateGoodsReceipt(draft.Header.Id));

        var transport = await AuxiliaryInvoice(2400m);
        await Send(new AllocateLandedCost(transport.Header.Id, [transport.Lines[0].Id], [draft.Header.Id], LandedCostComponent.FreightExternal, null, null, null));

        var values = await WithService<IImportCostReader, IReadOnlyList<IntrastatPurchaseValueDto>>(r => r.GetIntrastatValuesAsync(Database.CompanyId, Today, Ct));
        var mine = values.Where(v => draft.Lines.Any(l => l.Id == v.ReceiptLineId)).ToList();
        Assert.Equal(2, mine.Count);
        Assert.Equal(106147.35m, mine.Sum(v => v.InvoicedValueRon));
        Assert.Equal(108547.35m, mine.Sum(v => v.StatisticalValueRon));       // FCA: transportul principal îl plătește cumpărătorul
        Assert.All(mine, v => Assert.Equal(("FCA", "3", "11", "DE"), (v.Incoterm, v.TransportModeCode, v.TransactionNatureCode, v.OriginCountryCode)));
        Assert.Equal(2, (await WithService<IImportCostReader, IReadOnlyList<ReceiptLineCostDto>>(r => r.GetReceiptLineCostsAsync(Database.CompanyId, draft.Header.Id, Ct))).Count);
    }

    /// <summary>Un NIR validat dintr-o comandă nouă, pe gestiunea dată.</summary>
    private async Task<GoodsReceiptDetail> ValidatedReceipt(int supplier, int warehouse)
    {
        var (variant, uom) = await NewStockItem();
        var order = await SentOrder(supplier, warehouse, OrderLine(variant, uom, 10m, 2m));
        var generated = await Send(new GenerateGoodsReceipt(await PalletTransaction(), [OrderPick(order.Header.Id, order.Lines[0].Id, 10m)], null, null));
        await SaveCounted(await Send(new GetGoodsReceipt(generated.Single().Id)), 10m, null);
        await Send(new ValidateGoodsReceipt(generated.Single().Id));
        return await Send(new GetGoodsReceipt(generated.Single().Id));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A6-A3")]
    public async Task Cost_invoices_are_searched_on_the_server_among_all_validated_invoices_with_cost_lines()
    {
        await NoApproval();
        var old = await AuxiliaryInvoice(100m);
        await Execute("UPDATE purch.SupplierInvoice SET DocumentDate = '2020-01-15' WHERE Id = @Id", new { old.Header.Id });
        var recent = await AuxiliaryInvoice(200m);
        var goodsSupplier = await NewSupplier();
        var (variant, uom) = await NewStockItem();
        var goods = await ValidatedInvoice(goodsSupplier, "RON", InvoiceDate, new SupplierInvoiceLineInput(null, variant, uom, 1m, 10m, null, null, null, null, null, null, null));

        // Factura veche nu mai depinde de locul ei în listă: se găsește după număr (fără majuscule exacte), document (fără spații) sau furnizor.
        var first = await Send(new SearchCostInvoices(Take: 1));
        Assert.DoesNotContain(first.Rows, r => r.Id == old.Header.Id);
        Assert.True(first.Total >= 2);
        var name = await Query<string>("SELECT Name FROM core.Partner WHERE Id = @PartnerId", new { old.Header.PartnerId });
        foreach (var text in new[] { old.Header.Number!.ToLowerInvariant(), old.Header.SupplierDocNo.Replace(" ", "", StringComparison.Ordinal).ToLowerInvariant(), name })
        {
            var found = await Send(new SearchCostInvoices(text));
            Assert.Equal((1, old.Header.Id), (found.Total, Assert.Single(found.Rows).Id));
        }

        Assert.Equal(new DateOnly(2020, 1, 15), (await Send(new SearchCostInvoices(old.Header.Number))).Rows[0].DocumentDate);

        // Paginile nu se suprapun și acoperă totul; factura fără linii de cost nu apare.
        var all = (await Send(new SearchCostInvoices(Take: 100))).Rows.Select(r => r.Id).ToList();
        Assert.DoesNotContain(goods.Header.Id, all);
        Assert.Contains(recent.Header.Id, all);
        Assert.Equal(all[1], Assert.Single((await Send(new SearchCostInvoices(Skip: 1, Take: 1))).Rows).Id);

        // Caracterele speciale ale căutării se caută literal, iar forma cererii e verificată.
        Assert.Empty((await Send(new SearchCostInvoices("%"))).Rows);
        Assert.All((await Send(new SearchCostInvoices("-"))).Rows, r => Assert.Contains("-", r.Number, StringComparison.Ordinal));
        await Assert.ThrowsAsync<ErpValidationException>(() => Send(new SearchCostInvoices(Take: 101)));
        await Assert.ThrowsAsync<ErpValidationException>(() => Send(new SearchCostReceipts(new string('x', 101))));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A6-A2")]
    public async Task Only_validated_customs_declarations_can_be_chosen()
    {
        await NoApproval();
        await Rate("USD", InvoiceDate, 4.4085m);
        var supplier = await Supplier("CN", "USD");
        var (band, uom) = await TradeItem("39191080", 0.05m);
        async Task<long> Declaration(string mrn)
        {
            var invoice = await ValidatedInvoice(supplier, "USD", InvoiceDate, new SupplierInvoiceLineInput(null, band, uom, 10m, 1m, null, null, null, null, null, null, null));
            return (await Send(new GenerateCustomsDeclaration(invoice.Header.Id, mrn, DviDate, 4.4120m, ImportVatPaymentMode.DeferralCertificate))).Id;
        }

        var validated = await Declaration("26ROCT1900R0970001");
        await Declaration("26ROCT1900R0970002");
        await Send(new ValidateCustomsDeclaration(validated));
        var found = await Send(new SearchCostDeclarations("26roct1900r097"));
        Assert.Equal((1, validated), (found.Total, Assert.Single(found.Rows).Id));
        Assert.Equal((DviDate, "26ROCT1900R0970001"), (found.Rows[0].DeclarationDate, found.Rows[0].Mrn));
        Assert.Equal(validated, Assert.Single((await Send(new SearchCostDeclarations(found.Rows[0].Number))).Rows).Id);

        // DVI-ul stornat și cel de stornare nu mai pot aduce costuri.
        await Send(new ReverseCustomsDeclaration(validated));
        Assert.Empty((await Send(new SearchCostDeclarations("26roct1900r097"))).Rows);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A6-A3")]
    public async Task Receipts_offered_for_a_cost_are_the_ones_the_allocation_accepts_from_the_user_warehouses()
    {
        await NoApproval();
        var supplier = await NewSupplier();
        var name = await Query<string>("SELECT Name FROM core.Partner WHERE Id = @supplier", new { supplier });
        var (warehouse, hidden) = (await NewWarehouse(), await NewWarehouse());
        var good = await ValidatedReceipt(supplier, warehouse);
        var reversed = await ValidatedReceipt(supplier, warehouse);
        var other = await ValidatedReceipt(supplier, hidden);
        var reversal = (await Send(new ReverseGoodsReceipt(reversed.Header.Id, null, null, "Gestiune greșită"))).ReversalId;

        // NIR-ul stornat și cel de stornare nu apar; repartizarea le-ar refuza.
        var offered = await Send(new SearchCostReceipts(name));
        Assert.Equal(2, offered.Total);
        Assert.Equal([other.Header.Id, good.Header.Id], offered.Rows.Select(r => r.Id));
        var transport = await AuxiliaryInvoice(50m);
        foreach (var refused in new[] { reversed.Header.Id, reversal })
        {
            Assert.Equal(ImportErrorCodes.LandedCostTargetInvalid, (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new AllocateLandedCost(transport.Header.Id,
                [transport.Lines[0].Id], [refused], LandedCostComponent.Other, null, null, null)))).Code);
        }

        Assert.Equal(good.Header.Id, Assert.Single((await Send(new SearchCostReceipts(good.Header.Number!.ToLowerInvariant()))).Rows).Id);
        Assert.Equal(good.Header.Id, Assert.Single((await Send(new SearchCostReceipts(name, 1, 1))).Rows).Id);

        // Gestiunea nepermisă iese din pagini și din total, inclusiv după dezactivarea celeilalte (A4 8).
        DeniedDimensionValues.Add(await Query<int>("SELECT DimensionValueId FROM inv.Warehouse WHERE Id = @hidden", new { hidden }));
        await Execute("UPDATE inv.Warehouse SET IsActive = 0 WHERE Id = @warehouse", new { warehouse });
        var mine = await Send(new SearchCostReceipts(name));
        Assert.Equal((1, good.Header.Id), (mine.Total, Assert.Single(mine.Rows).Id));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A6-A3")]
    public async Task Costs_of_a_receipt_outside_the_user_warehouses_or_company_are_hidden_and_refused()
    {
        await NoApproval();
        var supplier = await NewSupplier();
        var (warehouse, hidden) = (await NewWarehouse(), await NewWarehouse());
        var (good, other) = (await ValidatedReceipt(supplier, warehouse), await ValidatedReceipt(supplier, hidden));
        var transport = await AuxiliaryInvoice(50m);
        var both = await Send(new AllocateLandedCost(transport.Header.Id, [transport.Lines[0].Id], [good.Header.Id, other.Header.Id], LandedCostComponent.Other, null, null, null));
        Assert.Equal(50m, both.Targets.Sum(t => t.AmountRon));
        Assert.NotEmpty(await Send(new GetReceiptLineCosts(other.Header.Id)));

        // O ciornă în gestiunea care devine nepermisă: costurile ei nu se mai pot scrie.
        var (variant, uom) = await NewStockItem();
        var order = await SentOrder(supplier, hidden, OrderLine(variant, uom, 10m, 2m));
        var draft = (await Send(new GenerateGoodsReceipt(await PalletTransaction(), [OrderPick(order.Header.Id, order.Lines[0].Id, 10m)], null, null))).Single().Id;
        var late = await AuxiliaryInvoice(70m);
        LandedCostPick[] picks = [new(late.Lines[0].Id, LandedCostComponent.Other)];
        const string written = "SELECT COUNT(*) FROM purch.LandedCostConsumption WHERE SourceLineId = @line";

        // A4 8: un NIR dintr-o gestiune nepermisă răspunde exact ca unul inexistent, la citire și la scriere.
        DeniedDimensionValues.Add(await Query<int>("SELECT DimensionValueId FROM inv.Warehouse WHERE Id = @hidden", new { hidden }));
        const long missing = long.MaxValue;
        foreach (var (hiddenId, draftId) in new[] { (other.Header.Id, draft), (missing, missing) })
        {
            Assert.Equal("PURCH_NOT_FOUND", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new GetReceiptLineCosts(hiddenId)))).Code);
            Assert.Equal("PURCH_NOT_FOUND", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ApplyImportCosts(draftId, null, picks)))).Code);
            Assert.Equal(ImportErrorCodes.LandedCostTargetInvalid, (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new AllocateLandedCost(late.Header.Id, [late.Lines[0].Id],
                [good.Header.Id, hiddenId], LandedCostComponent.Other, null, null, null)))).Code);
        }

        Assert.Equal(0, await Query<int>(written, new { line = late.Lines[0].Id }));
        // Repartizarea care atinge și gestiunea nepermisă se ascunde întreagă; NIR-ul permis se citește mai departe.
        Assert.Equal("PURCH_NOT_FOUND", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new GetLandedCostAllocation(both.Id)))).Code);
        Assert.NotEmpty(await Send(new GetReceiptLineCosts(good.Header.Id)));

        // SP-25: cititorul oferit altor module nu dă costurile NIR-ului altei firme.
        Assert.NotEmpty(await WithService<IImportCostReader, IReadOnlyList<ReceiptLineCostDto>>(r => r.GetReceiptLineCostsAsync(Database.CompanyId, good.Header.Id, Ct)));
        Assert.Empty(await WithService<IImportCostReader, IReadOnlyList<ReceiptLineCostDto>>(r => r.GetReceiptLineCostsAsync(Database.CompanyId + 1000, good.Header.Id, Ct)));
        Assert.Empty(await WithService<ILandedCostStore, IReadOnlyList<(long, int)>>(s => s.GetReceiptWarehousesAsync(Database.CompanyId + 1000, [good.Header.Id], Ct)));

        // Cu dreptul înapoi, aceleași cereri trec.
        DeniedDimensionValues.Clear();
        Assert.Equal(both.Id, (await Send(new GetLandedCostAllocation(both.Id))).Id);
        Assert.Equal(70m, (await Send(new AllocateLandedCost(late.Header.Id, [late.Lines[0].Id], [good.Header.Id, other.Header.Id], LandedCostComponent.Other, null, null,
            null))).Targets.Sum(t => t.AmountRon));
        Assert.Equal(1, await Query<int>(written, new { line = late.Lines[0].Id }));
    }

    /// <summary>O ciornă de NIR de import numărată, din factura de marfă a furnizorului: costurile de import se aplică pe liniile venite din factură.</summary>
    private async Task<long> CountedImportDraft(int supplier, int warehouse)
    {
        var (variant, uom) = await NewStockItem();
        var invoice = await ValidatedInvoice(supplier, "RON", InvoiceDate, new SupplierInvoiceLineInput(null, variant, uom, 10m, 2m, null, null, null, null, null, null, null));
        var draft = (await Send(new GenerateGoodsReceipt(await TransactionId("NIR-IMP"),
            [new GenerationPick(PurchaseDocumentTypes.SupplierInvoice, invoice.Header.Id, invoice.Lines[0].Id, 10m, null, null)], InvoiceDate.AddDays(3), warehouse))).Single().Id;
        await SaveCounted(await Send(new GetGoodsReceipt(draft)), 10m);
        return draft;
    }

    [Fact]
    [Trait("Criteriu", "R144")]
    public async Task Cost_lines_of_an_invoice_come_with_the_document_that_consumed_them()
    {
        await NoApproval();
        var supplier = await NewSupplier();
        var warehouse = await NewWarehouse();
        var target = await ValidatedReceipt(supplier, warehouse);

        // Linia liberă: numai liniile de cost de achiziție ale unei facturi validate, cu valoarea în lei și fără document consumator.
        var late = await AuxiliaryInvoice(120.5m);
        var lateLine = late.Lines[0];
        Assert.Equal(new CostInvoiceLine(lateLine.Id, lateLine.LineNumber, lateLine.VariantName, 120.5m, null, null, null, null),
            Assert.Single(await Send(new ListCostInvoiceLines(late.Header.Id))));
        var (variant, uom) = await NewStockItem();
        var goods = await ValidatedInvoice(supplier, "RON", InvoiceDate, new SupplierInvoiceLineInput(null, variant, uom, 1m, 10m, null, null, null, null, null, null, null));
        Assert.Empty(await Send(new ListCostInvoiceLines(goods.Header.Id)));
        Assert.Empty(await Send(new ListCostInvoiceLines((await AuxiliaryInvoice(10m, validate: false)).Header.Id)));

        // Linia consumată de un CA: repartizarea nu are număr, deci vine cu identificatorul și data ei.
        var hiddenWarehouse = await NewWarehouse();
        var elsewhere = await ValidatedReceipt(supplier, hiddenWarehouse);
        var allocation = await Send(new AllocateLandedCost(late.Header.Id, [lateLine.Id], [target.Header.Id, elsewhere.Header.Id], LandedCostComponent.Other, null, null, null));
        Assert.Equal((CostLineConsumerKind.LandedCost, allocation.Id, null, allocation.AllocationDate), Consumer(await Line(late.Header.Id)));

        // Linia consumată de un NIR în ciornă: fără număr, cu data NIR-ului.
        var freight = await AuxiliaryInvoice(70m);
        LandedCostPick[] picks = [new(freight.Lines[0].Id, LandedCostComponent.FreightDomestic)];
        var draft = await CountedImportDraft(supplier, warehouse);
        await Send(new ApplyImportCosts(draft, null, picks));
        var draftDate = (await Send(new GetGoodsReceipt(draft))).Header.ReceiptDate;
        Assert.Equal((CostLineConsumerKind.Receipt, draft, null, draftDate), Consumer(await Line(freight.Header.Id)));

        // A4 8: documentul pe care utilizatorul nu l-ar putea deschide nu se numește; linia rămâne marcată, cu felul documentului. CA-ul se ascunde când un singur NIR
        // țintă e într-o gestiune nepermisă (ca la GetLandedCostAllocation), NIR-ul când gestiunea lui e nepermisă.
        (CostLineConsumerKind?, long?, string?, DateOnly?) unnamedAllocation = (CostLineConsumerKind.LandedCost, null, null, null);
        (CostLineConsumerKind?, long?, string?, DateOnly?) unnamedReceipt = (CostLineConsumerKind.Receipt, null, null, null);
        DeniedDimensionValues.Add(await Query<int>("SELECT DimensionValueId FROM inv.Warehouse WHERE Id = @hiddenWarehouse", new { hiddenWarehouse }));
        Assert.Equal(unnamedAllocation, Consumer(await Line(late.Header.Id)));
        Assert.Equal("PURCH_NOT_FOUND", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new GetLandedCostAllocation(allocation.Id)))).Code);
        Assert.Equal(draft, (await Line(freight.Header.Id)).ConsumerId);
        DeniedDimensionValues.Clear();
        DeniedDimensionValues.Add(await Query<int>("SELECT DimensionValueId FROM inv.Warehouse WHERE Id = @warehouse", new { warehouse }));
        Assert.Equal(unnamedReceipt, Consumer(await Line(freight.Header.Id)));
        Assert.Equal(unnamedAllocation, Consumer(await Line(late.Header.Id)));
        DeniedDimensionValues.Clear();

        // Interogarea cere numai dreptul pe facturi: fără Purch.Receipt.View niciun document nu se numește.
        Permissions.Remove(PurchasingPermissions.ReceiptView);
        Assert.Equal(unnamedReceipt, Consumer(await Line(freight.Header.Id)));
        Assert.Equal(unnamedAllocation, Consumer(await Line(late.Header.Id)));
        Permissions.Add(PurchasingPermissions.ReceiptView);
        Assert.Equal(allocation.Id, (await Line(late.Header.Id)).ConsumerId);

        // SP-25: a doua firmă (reală) nu primește liniile facturii.
        Assert.Empty(await Send(new ListCostInvoiceLines(freight.Header.Id), companyId: Database.OtherCompanyId));
        Assert.Empty(await WithService<ICostSourceReader, IReadOnlyList<CostInvoiceLineData>>(r => r.InvoiceLinesAsync(Database.OtherCompanyId, freight.Header.Id, Ct)));

        // SP-25, documentul consumator: prin cod, consumul unei linii nu poate arăta spre NIR-ul sau CA-ul altei firme (aplicarea și repartizarea citesc factura și NIR-urile
        // pe firma curentă), deci testul mută direct în bază NIR-ul în ciornă și CA-ul la a doua firmă, cât ține verificarea. Procedura nu mai dă atunci nimic din document.
        const string move = "UPDATE purch.GoodsReceipt SET CompanyId = @company WHERE Id = @draft; UPDATE purch.LandedCostAllocation SET CompanyId = @company WHERE Id = @allocation;";
        await Execute(move, new { company = Database.OtherCompanyId, draft, allocation = allocation.Id });
        try
        {
            foreach (var (invoiceId, kind) in new[] { (freight.Header.Id, CostLineConsumerKind.Receipt), (late.Header.Id, CostLineConsumerKind.LandedCost) })
            {
                var foreign = Assert.Single(await WithService<ICostSourceReader, IReadOnlyList<CostInvoiceLineData>>(r => r.InvoiceLinesAsync(Database.CompanyId, invoiceId, Ct)));
                Assert.Equal(((CostLineConsumerKind?)kind, null, null, null), Consumer(foreign.Line));
                Assert.Null(foreign.ConsumerWarehouseId);
                Assert.Equal(((CostLineConsumerKind?)kind, null, null, null), Consumer(await Line(invoiceId)));
            }
        }
        finally
        {
            await Execute(move, new { company = Database.CompanyId, draft, allocation = allocation.Id });
        }

        // Anularea ciornei eliberează linia.
        await Send(new CancelGoodsReceipt(draft));
        Assert.Null((await Line(freight.Header.Id)).ConsumerKind);

        // Linia eliberată intră pe alt NIR; după validare vine cu numărul lui (purch.usp_GoodsReceipt_Validate îl scrie odată cu starea).
        var second = await CountedImportDraft(supplier, warehouse);
        await Send(new ApplyImportCosts(second, null, picks));
        var number = (await Send(new ValidateGoodsReceipt(second))).Number;
        Assert.NotNull(number);
        Assert.Equal((CostLineConsumerKind.Receipt, second, number), ((await Line(freight.Header.Id)).ConsumerKind, (await Line(freight.Header.Id)).ConsumerId,
            (await Line(freight.Header.Id)).ConsumerNumber));

        // NIR-ul stornat își păstrează numărul și consumul (purch.usp_GoodsReceipt_Reverse nu le atinge): linia rămâne repartizată pe el, cu numărul lui.
        Assert.True((await Send(new ReverseGoodsReceipt(second, null, null, "Recepție greșită"))).FullyReversed);
        Assert.Equal(GoodsReceiptStatus.Reversed, (await Send(new GetGoodsReceipt(second))).Header.Status);
        Assert.Equal((CostLineConsumerKind.Receipt, second, number), ((await Line(freight.Header.Id)).ConsumerKind, (await Line(freight.Header.Id)).ConsumerId,
            (await Line(freight.Header.Id)).ConsumerNumber));
    }

    [Fact]
    [Trait("Criteriu", "R146")]
    public async Task The_same_cost_line_picked_twice_is_refused_as_an_invalid_line_and_writes_nothing()
    {
        await NoApproval();
        var supplier = await NewSupplier();
        var warehouse = await NewWarehouse();
        var freight = await AuxiliaryInvoice(70m);
        var draft = await CountedImportDraft(supplier, warehouse);
        var pick = new LandedCostPick(freight.Lines[0].Id, LandedCostComponent.FreightDomestic);

        // Lista de linii ajunge la procedură fără dubluri (core.BigIdList), deci cererea cu aceeași linie de două ori e refuzată ca linie nevalidă, nu cade neprevăzut.
        var refused = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ApplyImportCosts(draft, null, [pick, pick])));
        Assert.Equal("PURCH_INVALID_REFERENCE", refused.Code);
        Assert.Contains("linie de cost", refused.Message, StringComparison.Ordinal);
        Assert.Empty(await WithService<IImportCostReader, IReadOnlyList<ReceiptLineCostDto>>(r => r.GetReceiptLineCostsAsync(Database.CompanyId, draft, Ct)));
        Assert.Equal(((CostLineConsumerKind?)null, (long?)null, (string?)null, (DateOnly?)null), Consumer(await Line(freight.Header.Id)));

        // Aceeași linie, o singură dată, se aplică.
        Assert.NotEmpty(await Send(new ApplyImportCosts(draft, null, [pick])));
        Assert.Equal((CostLineConsumerKind.Receipt, (long?)draft), (Consumer(await Line(freight.Header.Id)).Kind, Consumer(await Line(freight.Header.Id)).Id));
    }

    private async Task<CostInvoiceLine> Line(long invoiceId) => Assert.Single(await Send(new ListCostInvoiceLines(invoiceId)));

    private static (CostLineConsumerKind? Kind, long? Id, string? Number, DateOnly? Date) Consumer(CostInvoiceLine line) =>
        (line.ConsumerKind, line.ConsumerId, line.ConsumerNumber, line.ConsumerDate);

    [Fact]
    public async Task Cost_documents_of_a_merged_supplier_are_found_under_the_kept_supplier()
    {
        await NoApproval();
        await Rate("USD", InvoiceDate, 4.4085m);
        var (kept, merged) = (await Supplier("CN", "USD"), await Supplier("CN", "USD"));
        var receipt = await ValidatedReceipt(merged, await NewWarehouse());
        var (band, uom) = await TradeItem("39191080", 0.05m);
        var import = await ValidatedInvoice(merged, "USD", InvoiceDate, new SupplierInvoiceLineInput(null, band, uom, 10m, 1m, null, null, null, null, null, null, null));
        var declaration = await Send(new GenerateCustomsDeclaration(import.Header.Id, "26ROCT1900R0980001", DviDate, 4.4120m, ImportVatPaymentMode.DeferralCertificate));
        await Send(new ValidateCustomsDeclaration(declaration.Id));
        var transport = await AuxiliaryInvoice(70m);
        await Execute("UPDATE core.Partner SET IsActive = 0, MergedIntoId = @kept WHERE Id IN (@merged, @carrier)", new { kept, merged, carrier = transport.Header.PartnerId });

        var name = await Query<string>("SELECT Name FROM core.Partner WHERE Id = @kept", new { kept });
        var invoice = Assert.Single((await Send(new SearchCostInvoices(name))).Rows);
        Assert.Equal((transport.Header.Id, name), (invoice.Id, invoice.PartnerName));
        var dvi = Assert.Single((await Send(new SearchCostDeclarations(name))).Rows);
        Assert.Equal((declaration.Id, name), (dvi.Id, dvi.PartnerName));
        var offered = Assert.Single((await Send(new SearchCostReceipts(name))).Rows);
        Assert.Equal((receipt.Header.Id, name), (offered.Id, offered.PartnerName));
    }

    [Fact]
    public async Task Cost_allocation_and_import_costs_check_the_form_before_the_business_rules()
    {
        Assert.Equal(["invoiceId", "invoiceLineIds", "receiptIds"], (await Assert.ThrowsAsync<ErpValidationException>(() =>
            Send(new AllocateLandedCost(0, [], [], LandedCostComponent.FreightExternal, null, null, null)))).Errors.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("component", Assert.Single((await Assert.ThrowsAsync<ErpValidationException>(() =>
            Send(new AllocateLandedCost(1, [1], [1], LandedCostComponent.GoodsValue, null, null, null)))).Errors).Key);
        Assert.Equal("costLines", Assert.Single((await Assert.ThrowsAsync<ErpValidationException>(() => Send(new ApplyImportCosts(1, null, [])))).Errors).Key);
        await Assert.ThrowsAsync<ErpValidationException>(() => Send(new ApplyImportCosts(1, null, [new LandedCostPick(1, LandedCostComponent.GoodsValue)])));
    }
}
