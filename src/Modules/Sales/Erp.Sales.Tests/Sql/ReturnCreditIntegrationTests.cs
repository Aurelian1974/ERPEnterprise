using Dapper;
using Erp.Core.Contracts;
using Erp.Core.Infrastructure;
using Erp.Core.Infrastructure.Licensing;
using Erp.Core.Infrastructure.Messaging;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Infrastructure;
using Erp.Sales.Application;
using Erp.Sales.Application.Credits;
using Erp.Sales.Application.DeliveryNotes;
using Erp.Sales.Application.Invoices;
using Erp.Sales.Application.Orders;
using Erp.Sales.Application.Pricing;
using Erp.Sales.Application.Quotes;
using Erp.Sales.Application.Returns;
using Erp.Sales.Application.Settings;
using Erp.Sales.Contracts;
using Erp.Sales.Infrastructure.DeliveryNotes;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Sales.Tests.Sql;

/// <summary>
/// Returul de la client si notele de credit pe baza reala (02.03, V6.1): receptia in gestiunea de retur la costul livrarii, deciziile de calitate, nota de
/// credit din retur cu cota facturii initiale, storno integral cu refacturarea, limita creditarii, diferenta de pret pe 709, aprobarea notelor si returul
/// marfii nefacturate.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ReturnCreditIntegrationTests(SalesDatabase database) : SalesTestBase(database), IClassFixture<SalesDatabase>
{
    private static readonly DateOnly Today = SalesDays.Today(TimeProvider.System);

    private static string Unique(string prefix) => prefix + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAsync<ErpException>(action)).Code;

    protected override void Configure(IServiceCollection services)
    {
        services.AddSingleton<IStockLedger, FakeStockLedger>();
        services.AddSingleton<IViesClient, FakeVies>();
    }

    private async Task Ensure(bool qualityCheck = true)
    {
        FakeVies.Valid = true;
        await InTransaction(services => services.GetRequiredService<ISalesSettingsStore>().EnsureAsync(Database.CompanyId, 1, Ct));
        await Query<int>("""
            UPDATE sales.SalesSettings SET ReservationHorizonDays = 14, ReserveOnConfirm = 1, PromiseMode = 1, ReturnQualityCheck = @Q, AutoCreditOnReturn = 1
            WHERE CompanyId = @C; SELECT 1;
            """, new { C = Database.CompanyId, Q = qualityCheck });
    }

    private Task<int> Transaction(string code) =>
        Query<int>("SELECT TOP (1) Id FROM core.TransactionType WHERE Module = 'sales' AND Code = @Code AND (CompanyId = @C OR CompanyId IS NULL) ORDER BY CompanyId DESC",
            new { Code = code, C = Database.CompanyId });

    private Task<int> Reason(string code) => Query<int>("SELECT Id FROM sales.ReasonCode WHERE CodeKey = @Code", new { Code = code });

    private async Task<(int ListId, int Variant)> Catalog(decimal price)
    {
        var code = Unique("R");
        var itemId = await Query<int>("""
            DECLARE @Base int, @Set int;
            SELECT TOP (1) @Set = l.UomSetId, @Base = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
            INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
            VALUES (@Code, N'Articol ' + @Code, 1, @Set, @Base, (SELECT TOP (1) Id FROM core.VatRate WHERE Code = N'S21' ORDER BY ValidFrom DESC), 1, 1);
            DECLARE @ItemId int = SCOPE_IDENTITY();
            INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@ItemId, @Base, 1);
            SELECT @ItemId;
            """, new { Code = code });
        var list = await Send(new SavePriceList(null, Unique("RC"), "Lista retururilor", PriceListKind.Sales, "RON", false, null, 0m, null, null, false, Today,
            null, null, false, true, null));
        var variant = await Query<int>("INSERT INTO core.ItemVariant (ItemId, Code, Name, CreatedBy) VALUES (@ItemId, @Code, @Name, 1); SELECT CAST(SCOPE_IDENTITY() AS int);",
            new { ItemId = itemId, Code = code, Name = $"Ceai verde {code}" });
        await Send(new SavePriceListLine(null, list.Id, variant, null, 0m, price, null, Today, null, false, null, null));
        return (list.Id, variant);
    }

    /// <summary>
    /// Ambalajul SGR (articol de tip 7, cota O0, garantia in lista) si o bautura care il poarta (Item.DepositItemId), in aceeasi lista de preturi.
    /// </summary>
    private async Task<(int ListId, int Variant, int DepositVariant)> DepositCatalog(decimal price, decimal deposit)
    {
        var c = await Catalog(price);
        var code = Unique("SGR");
        var depositVariant = await Query<int>("""
            DECLARE @Base int, @Set int;
            SELECT TOP (1) @Set = l.UomSetId, @Base = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
            INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
            VALUES (@Code, N'Garanție SGR PET ' + @Code, 7, @Set, @Base, (SELECT TOP (1) Id FROM core.VatRate WHERE Code = N'O0' ORDER BY ValidFrom DESC), 1, 1);
            DECLARE @ItemId int = SCOPE_IDENTITY();
            INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@ItemId, @Base, 1);
            UPDATE core.Item SET DepositItemId = @ItemId WHERE Id = (SELECT ItemId FROM core.ItemVariant WHERE Id = @Variant);
            INSERT INTO core.ItemVariant (ItemId, Code, Name, CreatedBy) VALUES (@ItemId, @Code, N'Garanție SGR PET', 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Code = code, c.Variant });
        await Send(new SavePriceListLine(null, c.ListId, depositVariant, null, 0m, deposit, null, Today, null, false, null, null));
        return (c.ListId, c.Variant, depositVariant);
    }

    /// <summary>Un aviz validat de qty bucati la pretul dat, din gestiunea cu gestiune de retur; costul iesirii = cost.</summary>
    private async Task<(SalesDeliveryNoteDetail Note, int Partner, int ReturnWarehouse, int Variant)> Delivered(decimal qty, decimal price, decimal cost,
        (int ListId, int Variant)? catalog = null)
    {
        var partner = await Database.CreatePartner("Market Retur SRL");
        var (warehouse, returns) = FakeWarehouseLookup.AddWithReturn(Database.CompanyId);
        var c = catalog ?? await Catalog(price);
        FakeStockLedger.Costs[c.Variant] = cost;
        var saved = await Send(new SaveSalesOrder(Id: null, TransactionTypeId: null, DocDate: Today, PartnerId: partner, DeliveryPointId: null, SalesAgentId: null,
            SalesChannelId: null, CustomerOrderRef: Unique("PO-"), CustomerOrderDate: Today, CurrencyCode: "RON", PriceListId: c.ListId, PaymentTermDays: null,
            PaymentMethodId: null, ShippingMethodId: null, Incoterm: null, IncotermPlace: null, WarehouseId: warehouse, RequestedDate: null,
            AllowPartialDelivery: null, ReservationPriority: 3, AdvancePct: null, NoteToCustomer: null, NoteToWarehouse: null, InternalNote: null,
            Lines: [new SalesOrderLineInput(null, QuoteLineKind.Item, c.Variant, null, qty, null, null, 0m, null, null, null, null)], RowVersion: null));
        await Send(new ConfirmSalesOrder(saved.Id, saved.RowVersion));
        await Query<int>("UPDATE sales.SalesOrder SET CreditHold = 0, CreditHoldReason = NULL WHERE Id = @Id; SELECT 1;", new { saved.Id });
        var order = await Send(new GetSalesOrder(saved.Id));
        var note = await Send(new GenerateDeliveryNote(await Transaction("AV-CV"),
            [new GenerationPick(SalesDocumentTypes.Order, order.Header.Id, order.Lines[0].Id, qty, null, null)]));
        await Send(new ValidateDeliveryNote(note.Id, note.RowVersion));
        return (await Send(new GetDeliveryNote(note.Id)), partner, returns, c.Variant);
    }

    private async Task<SalesInvoiceDetail> Invoiced(SalesDeliveryNoteDetail note, decimal qty, int? userId = null)
    {
        var draft = await Send(new GenerateInvoice(await Transaction("FV-AV"),
            [new GenerationPick(SalesDocumentTypes.DeliveryNote, note.Header.Id, note.Lines[0].Id, qty, null, null)], null), userId);
        await Send(new ValidateInvoice(draft.Id, draft.RowVersion), userId);
        return await Send(new GetInvoice(draft.Id));
    }

    private async Task<SalesDocumentSaved> Return(SalesDeliveryNoteDetail note, int partner, decimal qty, string reason = "DETERIORAT",
        IReadOnlyList<ReturnLotInput>? lots = null) =>
        await Send(new SaveReturn(null, Today, partner, note.Header.Id, await Reason(reason), null, null, null, null, false, null, null,
            [new ReturnLineInput(note.Lines[0].Id, null, qty, Lots: lots)], null));

    /// <summary>Continutul evenimentului FacturaEmisa al unui document, dupa numar.</summary>
    private Task<string> Issued(string number) =>
        Query<string>("SELECT TOP (1) Payload FROM core.Outbox WHERE EventType LIKE N'%FacturaEmisa%' AND Payload LIKE '%' + @N + '%' ORDER BY Id DESC",
            new { N = number });

    [Fact]
    [Trait("Criteriu", "02.03-V6-A1")]
    [Trait("Criteriu", "02.03-V6-A2")]
    [Trait("Criteriu", "02.03-V6-A3")]
    [Trait("Criteriu", "02.03-V6-A12")]
    [Trait("Criteriu", "02.03-V1-A7")]
    public async Task A_return_enters_the_return_warehouse_at_the_delivery_cost_and_is_credited_at_the_vat_rate_of_the_invoice()
    {
        await Ensure();
        FakeStockLedger.Log.Clear();
        var (note, partner, returns, variant) = await Delivered(100m, 2.90m, 1.94m);
        var invoice = await Invoiced(note, 100m);

        // Lotul care nu e pe aviz e refuzat; peste cantitatea livrata la fel.
        Assert.Equal("SALES_RET_LOT_NOT_DELIVERED", await Error(() => Return(note, partner, 12m, lots: [new ReturnLotInput(987654321, null, 12m)])));
        Assert.Equal("SALES_RET_OVER_DELIVERED", await Error(() => Return(note, partner, 101m)));

        var saved = await Return(note, partner, 12m);
        var draft = await Send(new GetReturn(saved.Id));
        Assert.Equal((CustomerReturnStatus.Draft, returns, "RC-AV"), (draft.Header.Status, draft.Header.WarehouseId, draft.Header.TransactionCode));
        Assert.StartsWith("RC", draft.Header.Number);

        // Returul neprimit tine deja cantitatea anuntata: pe acelasi aviz mai incap 88, nu 89 (V1-A7).
        Assert.Equal("SALES_RET_OVER_DELIVERED", await Error(() => Return(note, partner, 89m)));

        var received = await Send(new ReceiveReturn(saved.Id, null, saved.RowVersion));
        Assert.Equal(CustomerReturnStatus.Received, received.Status);
        var entry = FakeStockLedger.Log.Single(p => p.SourceDocumentType == SalesDocumentTypes.CustomerReturn && p.SourceDocumentId == saved.Id);
        var movement = Assert.Single(entry.Lines);
        Assert.Equal((ReturnProcessing.ReturnMovement, returns, variant, 12m, 1.94m),
            (movement.MovementTypeCode, movement.WarehouseId, movement.ItemVariantId, movement.QtyBase, movement.InboundUnitCost));
        var detail = await Send(new GetReturn(saved.Id));
        Assert.Equal((12m, 12m, 23.28m), (detail.Lines[0].QtyReceived, detail.Lines[0].CreditQty, detail.Header.CostAmountRon));
        Assert.NotNull(detail.Lots[0].StockMovementId);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%ReturClientReceptionat%' AND Payload LIKE '%' + @N + '%'",
            new { N = detail.Header.Number }));

        // Nota de credit nu se face inainte de decizii; returul primit nu se mai modifica.
        Assert.Equal("SALES_RET_DISPOSITION_PENDING", await Error(() => Send(new CreateCreditFromReturn(saved.Id))));
        Assert.Equal("SALES_RET_LOCKED", await Error(() => Send(new ReceiveReturn(saved.Id, null, received.RowVersion))));

        // Casarea descarca gestiunea de retur; cu decizia luata, nota de credit se face singura (setarea firmei).
        var decided = await Send(new RecordReturnDisposition(saved.Id, [new ReturnDispositionInput(detail.Lines[0].Id, ReturnDisposition.Scrap, "Ambalaj rupt")],
            received.RowVersion));
        Assert.Equal(CustomerReturnStatus.Verified, decided.Status);
        var scrap = FakeStockLedger.Log.Single(p => p.SourceDocumentType == ReturnProcessing.DecisionDocumentType && p.SourceDocumentId == saved.Id).Lines.Single();
        Assert.Equal((ReturnProcessing.ScrapMovement, returns, -12m, (byte)1), (scrap.MovementTypeCode, scrap.WarehouseId, scrap.QtyBase, scrap.SourceRole));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%ReturClientDecizie%' AND Payload LIKE '%' + @N + '%'",
            new { N = detail.Header.Number }));

        // FS-RC: 12 × 2,90 = −34,80 + TVA −7,31 = −42,11, la cota de 21 % a facturii initiale; fara aprobare.
        var credit = await Send(new GetInvoice(decided.CreditNoteId!.Value));
        Assert.Equal((true, SalesCreditKind.Return, -34.80m, -7.31m, -42.11m), (credit.Header.IsReversal, credit.Header.CreditKind, credit.Header.NetAmount,
            credit.Header.VatAmount, credit.Header.TotalAmount));
        Assert.Equal((invoice.Lines[0].Id, invoice.Header.Id, 21m, -12m), (credit.Lines[0].OriginalInvoiceLineId, credit.Lines[0].OriginalInvoiceId,
            credit.Lines[0].VatPercent, credit.Lines[0].QtyBase));
        Assert.Null(credit.Header.ApprovalStatus);

        // O cota schimbata fata de factura initiala e refuzata la validare.
        await Query<int>("UPDATE sales.SalesInvoiceLine SET VatPercent = 11 WHERE InvoiceId = @Id; SELECT 1;", new { credit.Header.Id });
        Assert.Equal("SALES_CREDIT_VAT_CHANGED", await Error(() => Send(new ValidateInvoice(credit.Header.Id, credit.Header.RowVersion))));
        await Query<int>("UPDATE sales.SalesInvoiceLine SET VatPercent = 21 WHERE InvoiceId = @Id; SELECT 1;", new { credit.Header.Id });
        credit = await Send(new GetInvoice(credit.Header.Id));

        var state = await Send(new ValidateInvoice(credit.Header.Id, credit.Header.RowVersion));
        Assert.Equal(SalesInvoiceStatus.Validated, state.Status);
        Assert.Equal(CustomerReturnStatus.Closed, (await Send(new GetReturn(saved.Id))).Header.Status);
        var original = await Send(new GetInvoice(invoice.Header.Id));
        Assert.Equal((SalesInvoiceStatus.Validated, 42.11m), (original.Header.Status, -original.Header.CreditedAmount));
        Assert.Contains("\"isReversal\":true", await Issued(state.Number!));

        // Ce s-a creditat nu se mai crediteaza: storno integral al facturii e refuzat de limita liniei.
        Assert.Equal("SALES_CREDIT_OVER_INVOICED", await Error(() => Send(new CreateInvoiceReversal(invoice.Header.Id, 0, null,
            [new CreditLineInput(invoice.Lines[0].Id, 100m)]) with { ReasonId = credit.Header.ReasonId ?? 0 })));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V6-A11")]
    public async Task An_sgr_packaging_return_credits_the_deposit_without_vat_and_is_refused_over_the_packages_delivered()
    {
        await Ensure();
        var c = await DepositCatalog(2.90m, 0.50m);
        var (note, partner, _, _) = await Delivered(500m, 2.90m, 1.94m, (c.ListId, c.Variant));
        await Query<int>("UPDATE sales.PriceList SET PartnerId = @P WHERE Id = @L; SELECT 1;", new { P = partner, L = c.ListId });
        FakeStockLedger.Costs[c.DepositVariant] = 0.10m;
        var packaging = FakeWarehouseLookup.AddPackaging(Database.CompanyId);
        var reason = await Reason("DETERIORAT");
        Task<SalesDocumentSaved> Sgr(decimal qty, int warehouse) => Send(new SaveReturn(null, Today, partner, null, reason, null, null, null, null, false,
            warehouse, null, [new ReturnLineInput(null, c.DepositVariant, qty)], null, IsDeposit: true));

        // Ambalajele intra doar intr-o gestiune de ambalaje SGR; peste cele 500 livrate clientului in fereastra e refuzat (52740).
        Assert.Equal("SALES_INVALID_REFERENCE", await Error(() => Sgr(480m, note.Header.WarehouseId)));
        Assert.Equal("SALES_SGR_OVER_DELIVERED", await Error(() => Sgr(501m, packaging)));

        var saved = await Sgr(480m, packaging);
        var draft = await Send(new GetReturn(saved.Id));
        Assert.Equal((true, packaging, (long?)null, 0.50m), (draft.Header.IsDeposit, draft.Header.WarehouseId, draft.Header.DeliveryNoteId, draft.Lines[0].UnitPrice));

        // Ce s-a anuntat deja tine locul: inca 21 ar trece de cele 500 livrate.
        Assert.Equal("SALES_SGR_OVER_DELIVERED", await Error(() => Sgr(21m, packaging)));

        var received = await Send(new ReceiveReturn(saved.Id, null, saved.RowVersion));
        var detail = await Send(new GetReturn(saved.Id));
        Assert.Equal((480m, 480m), (detail.Lines[0].QtyReceived, detail.Lines[0].CreditQty));
        var decided = await Send(new RecordReturnDisposition(saved.Id, [new ReturnDispositionInput(detail.Lines[0].Id, ReturnDisposition.Restock)],
            received.RowVersion));
        Assert.DoesNotContain(FakeStockLedger.Log, p => p.SourceDocumentType == ReturnProcessing.DecisionDocumentType && p.SourceDocumentId == saved.Id);

        // FS-RC de garantie: 480 × 0,50 = −240,00 lei, categoria O, fara TVA, cu returul ca referinta.
        var credit = await Send(new GetInvoice(decided.CreditNoteId!.Value));
        Assert.Equal((SalesCreditKind.Deposit, -240.00m, 0m, -240.00m, saved.Id), (credit.Header.CreditKind, credit.Header.NetAmount, credit.Header.VatAmount,
            credit.Header.TotalAmount, credit.Header.CustomerReturnId));
        var line = Assert.Single(credit.Lines);
        Assert.Equal(("O", 0m, -480m, 0.50m), (line.VatCategoryCode, line.VatPercent, line.QtyBase, line.UnitPrice));
        Assert.Equal(SalesInvoiceStatus.Validated, (await Send(new ValidateInvoice(credit.Header.Id, credit.Header.RowVersion))).Status);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V6-A10")]
    public async Task A_return_past_the_policy_days_is_saved_as_an_exception_and_written_once_in_the_exception_log()
    {
        await Ensure(qualityCheck: false);
        var (note, partner, _, _) = await Delivered(10m, 10m, 6m);
        var policy = await Send(new SaveReturnPolicy(null, Unique("P30-"), "Retur 30 de zile", 30, false, 14, 0m, 1, false, true, null, null));
        await Query<int>("""
            INSERT INTO sales.CustomerTerms (CompanyId, PartnerId, CustomerGroupId, CurrencyCode, ReturnPolicyId, CreatedBy)
            SELECT @C, @P, (SELECT TOP (1) Id FROM sales.CustomerGroup ORDER BY Id), 'RON', @Policy, 1; SELECT 1;
            """, new { C = Database.CompanyId, P = partner, Policy = policy });
        await Query<int>("UPDATE sales.SalesDeliveryNote SET DocDate = DATEADD(DAY, -40, DocDate) WHERE Id = @Id; SELECT 1;", new { note.Header.Id });

        // Peste termen, cu dreptul de exceptie: returul se salveaza ca exceptie, cu avertisment, si intra o data in jurnal.
        var saved = await Return(note, partner, 2m, "GRESIT");
        Assert.Contains(saved.Warnings, w => w.Contains("30 zile", StringComparison.Ordinal));
        Assert.True((await Send(new GetReturn(saved.Id))).Header.PolicyOverride);
        var logged = await Query<(string, string)>("""
            SELECT Reason, Details FROM sales.ExceptionLog WHERE ExceptionCode = 'RETURN_POLICY_OVERRIDE' AND DocType = 'Sales.CustomerReturn' AND DocId = @Id
              AND PartnerId = @P
            """, new { saved.Id, P = partner });
        Assert.StartsWith("GRESIT – ", logged.Item1, StringComparison.Ordinal);
        Assert.Contains("\"OverDays\":true", logged.Item2, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V6-A9")]
    public async Task A_return_on_an_uninvoiced_note_lowers_what_is_left_to_invoice_and_makes_no_credit_note()
    {
        await Ensure(qualityCheck: false);
        FakeStockLedger.Log.Clear();
        var (note, partner, returns, _) = await Delivered(100m, 10m, 6m);
        var saved = await Return(note, partner, 10m, "GRESIT");

        // Fara verificare de calitate marfa se repune direct in gestiunea de livrare, iar returul se inchide fara nota de credit.
        var state = await Send(new ReceiveReturn(saved.Id, null, saved.RowVersion));
        Assert.Equal((CustomerReturnStatus.Closed, (long?)null), (state.Status, state.CreditNoteId));
        var moves = FakeStockLedger.Log.Where(p => p.SourceDocumentType is SalesDocumentTypes.CustomerReturn or ReturnProcessing.DecisionDocumentType
                && p.SourceDocumentId == saved.Id)
            .SelectMany(p => p.Lines).Select(l => (l.MovementTypeCode, l.WarehouseId, l.QtyBase, l.SourceRole)).ToList();
        // Rolurile sursei raman 1 (principal) si 2 (contrapartida), cum cere CK_StockMovement_SourceRole (S2 regula 6).
        Assert.Equal([(ReturnProcessing.ReturnMovement, returns, 10m, (byte)1), ("TRANSFER_OUT", returns, -10m, (byte)1),
            ("TRANSFER_IN", note.Header.WarehouseId, 10m, (byte)2)], moves);
        var detail = await Send(new GetReturn(saved.Id));
        Assert.Equal((0m, 10m, (long?)null), (detail.Lines[0].CreditQty, detail.Lines[0].UninvoicedQty, detail.Header.CreditNoteId));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM sales.SalesInvoice WHERE CustomerReturnId = @Id", new { saved.Id }));

        // Partea nefacturata se storneaza din 418: evenimentul poarta blocul de contare.
        Assert.Equal(1, await Query<int>("""
            SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%ReturClientReceptionat%' AND Payload LIKE '%' + @N + '%' AND Payload LIKE '%components%'
            """, new { N = detail.Header.Number }));

        // Din aviz au ramas 90 de facturat: 91 e refuzat, 90 inchide avizul.
        await Assert.ThrowsAsync<ErpException>(() => Invoiced(note, 91m));
        await Query<int>("DELETE FROM sales.SalesInvoice WHERE Status = 1 AND PartnerId = @P; SELECT 1;", new { P = partner });
        var invoice = await Invoiced(note, 90m);
        Assert.Equal(900m, invoice.Header.NetAmount);
        Assert.Equal(SalesDeliveryNoteStatus.Closed, (await Send(new GetDeliveryNote(note.Header.Id))).Header.Status);
    }

    /// <summary>Contarea prin Worker a tot ce asteapta, fara nicio problema la documentele clientului.</summary>
    private async Task Post(int partner)
    {
        await Dispatch();
        Assert.Equal("", string.Join("; ", await Problems(partner)));
    }

    /// <summary>Ce a ramas in „De contat” sau n-a trecut prin outbox, numai din documentele clientului: celelalte teste ale clasei au si ele evenimente.</summary>
    private async Task<IReadOnlyList<string>> Problems(int partner) => (await Query<string>("""
        SELECT ISNULL(STRING_AGG(CONCAT(x.EventType, N': ', x.Problem), N'|') WITHIN GROUP (ORDER BY x.EventId), N'')
        FROM (SELECT q.EventId, q.EventType, CONCAT(q.Reason, N' ', q.Details) AS Problem FROM fin.PostingQueue AS q WHERE q.Status = 1
              UNION ALL SELECT o.EventId, o.EventType, o.LastError FROM core.Outbox AS o WHERE o.Status <> 1) AS x
        JOIN core.Outbox AS o ON o.EventId = x.EventId AND JSON_VALUE(o.Payload, '$.partnerId') = CAST(@P AS nvarchar(20))
        """, new { P = partner })).Split('|', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Un tur al Worker-ului cu consumatorii contabili ai livrarii si ai facturii. Gestiunile inventate isi primesc intai valoarea de dimensiune, ceruta de note.</summary>
    private async Task Dispatch(bool withOpenItems = false)
    {
        await Query<int>("""
            SET IDENTITY_INSERT core.DimensionValue ON;
            INSERT INTO core.DimensionValue (Id, CompanyId, DimensionType, Code, Name, IsActive, CreatedBy)
            SELECT DISTINCT n.WarehouseId, n.CompanyId, 'WAREHOUSE', CONCAT(N'G', n.WarehouseId), N'Gestiune', 1, 1
            FROM sales.SalesDeliveryNote AS n WHERE NOT EXISTS (SELECT 1 FROM core.DimensionValue AS d WHERE d.Id = n.WarehouseId);
            SET IDENTITY_INSERT core.DimensionValue OFF;
            IF NOT EXISTS (SELECT 1 FROM fin.CompanySetting WHERE CompanyId = @C AND Code = @Setting)
            BEGIN
                INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, IsActive, CreatedBy) VALUES (@C, 'COST_CENTER', @Code, N'Vânzări', 1, 1);
                INSERT INTO fin.CompanySetting (CompanyId, Code, Value, ModifiedBy) VALUES (@C, @Setting, CAST(SCOPE_IDENTITY() AS nvarchar(20)), 1);
            END;
            SELECT 1;
            """, new { C = Database.CompanyId, Code = Unique("CC-"), Setting = Erp.Finance.Application.Accounting.PostingService.DefaultCostCenterSetting });
        var services = new ServiceCollection().AddLogging().AddOutboxDispatcher(Database.ConnectionString);
        services.AddCoreInfrastructure(Database.ConnectionString, new LicenseOptions(Development: true));
        services.AddFinanceInfrastructure(Database.ConnectionString);
        services.AddIntegrationEventHandler<LivrareEfectuata, PostDeliveryEvents>();
        services.AddIntegrationEventHandler<AvizStornat, PostDeliveryEvents>();
        services.AddIntegrationEventHandler<ReturClientReceptionat, PostDeliveryEvents>();
        services.AddIntegrationEventHandler<FacturaEmisa, Erp.Finance.Infrastructure.Events.PostEvents>();
        if (withOpenItems)
        {
            services.AddIntegrationEventHandler<FacturaEmisa, Erp.Finance.Infrastructure.Events.RegisterInvoices>();
        }

        await using var provider = services.BuildServiceProvider();
        var dispatcher = provider.GetRequiredService<OutboxDispatcher>();
        while ((await dispatcher.RunOnceAsync(Ct)).Fetched > 0)
        {
        }
    }

    /// <summary>Soldul pe 418 din notele documentelor clientului, adica valoarea livrata si inca nefacturata, si TVA-ul ei pe 4428.</summary>
    private async Task<(decimal ToInvoice, decimal PendingVat)> Uninvoiced(int partner) => await Query<(decimal, decimal)>("""
        SELECT ISNULL(SUM(CASE WHEN a.Code = N'418' THEN l.DebitRon - l.CreditRon ELSE 0 END), 0),
               ISNULL(SUM(CASE WHEN a.Code = N'4428' THEN l.CreditRon - l.DebitRon ELSE 0 END), 0)
        FROM fin.JournalEntry AS e JOIN fin.JournalLine AS l ON l.EntryId = e.Id JOIN fin.GlAccount AS a ON a.Id = l.AccountId
        WHERE e.Status IN (2, 3)
          AND ((e.SourceDocumentType = 'Sales.DeliveryNote' AND e.SourceDocumentId IN (SELECT Id FROM sales.SalesDeliveryNote WHERE PartnerId = @P))
            OR (e.SourceDocumentType = 'Sales.CustomerReturn' AND e.SourceDocumentId IN (SELECT Id FROM sales.CustomerReturn WHERE PartnerId = @P))
            OR (e.SourceDocumentType = 'Sales.Invoice' AND e.SourceDocumentId IN (SELECT Id FROM sales.SalesInvoice WHERE PartnerId = @P)))
        """, new { P = partner });

    private async Task Reverse(SalesDeliveryNoteDetail note, decimal qty) => await Send(new ReverseDeliveryNote(await Transaction("AV-STO"),
        [new GenerationPick(SalesDocumentTypes.DeliveryNote, note.Header.Id, note.Lines[0].Id, qty, null, null)],
        await Query<int>("SELECT TOP (1) Id FROM sales.ReasonCode WHERE Kind = 8 AND IsActive = 1 ORDER BY Id"), "Refuz la livrare"));

    [Fact]
    [Trait("Criteriu", "02.03-V4-A8")]
    [Trait("Criteriu", "02.03-V6-A9")]
    [Trait("Criteriu", "02.02-C2-4.2")]
    public async Task A_return_an_invoice_and_a_partial_reversal_take_each_only_its_own_part_out_of_the_amount_to_invoice()
    {
        await Ensure(qualityCheck: false);
        var (note, partner, _, _) = await Delivered(100m, 10m, 6m);
        await Post(partner);
        Assert.Equal((1210m, 210m), await Uninvoiced(partner));

        // Returul a 10 bucati nefacturate scade din 418 numai partea lui, o singura data (R266: consumatorul nu era inregistrat in Worker).
        var saved = await Return(note, partner, 10m, "GRESIT");
        await Send(new ReceiveReturn(saved.Id, null, saved.RowVersion));
        await Post(partner);
        await Post(partner);
        Assert.Equal((1089m, 189m), await Uninvoiced(partner));

        // Refuzul a 20 de bucati nu inverseaza toata nota avizului, iar factura inchide numai ce factureaza.
        await Reverse(note, 20m);
        await Post(partner);
        Assert.Equal((847m, 147m), await Uninvoiced(partner));
        await Invoiced(note, 50m);
        await Post(partner);
        Assert.Equal((242m, 42m), await Uninvoiced(partner));

        // Restul stornat goleste 418 si TVA-ul neexigibil: nimic scazut de doua ori.
        await Reverse(note, 20m);
        await Post(partner);
        Assert.Equal((0m, 0m), await Uninvoiced(partner));

        // Avizul stornat intreg dintr-o data inverseaza nota lui, cu conturile ei.
        var (whole, other, _, _) = await Delivered(5m, 10m, 6m);
        await Reverse(whole, 5m);
        await Post(other);
        Assert.Equal((0m, 0m), await Uninvoiced(other));
        Assert.Equal(1, await Query<int>("""
            SELECT COUNT(*) FROM fin.JournalEntry AS s JOIN fin.JournalEntry AS o ON o.Id = s.ReversalOfId
            WHERE o.SourceDocumentType = 'Sales.DeliveryNote' AND o.SourceDocumentId = @Id
            """, new { whole.Header.Id }));
    }

    /// <summary>
    /// 3 bucati la 3,3333 lei: 10,00 lei net si 2,10 TVA, din care nicio bucata nu iese exact. Fiecare parte ia diferenta dintre valorile rotunjite ale
    /// cantitatii iesite pana la ea si cu ea, deci 418 si 4428 se inchid la ban in orice ordine (proba: inainte ramanea 0,01).
    /// </summary>
    [Theory]
    [InlineData("return", "reverse", "invoice")]
    [InlineData("invoice", "return", "reverse")]
    [InlineData("reverse", "reverse", "invoice")]
    [InlineData("invoice", "invoice", "return")]
    [InlineData("return", "return", "return")]
    [Trait("Criteriu", "02.03-V4-A8")]
    [Trait("Criteriu", "02.03-V5-A1")]
    [Trait("Criteriu", "02.03-V6-A9")]
    public async Task Parts_that_do_not_divide_exactly_close_the_amount_to_invoice_to_the_cent(string first, string second, string third)
    {
        await Ensure(qualityCheck: false);
        var (note, partner, _, _) = await Delivered(3m, 3.3333m, 2m);
        await Post(partner);
        Assert.Equal((12.10m, 2.10m), await Uninvoiced(partner));

        foreach (var part in new[] { first, second, third })
        {
            switch (part)
            {
                case "return":
                    var saved = await Return(note, partner, 1m, "GRESIT");
                    await Send(new ReceiveReturn(saved.Id, null, saved.RowVersion));
                    break;
                case "reverse":
                    await Reverse(note, 1m);
                    break;
                default:
                    await Invoiced(note, 1m);
                    break;
            }

            await Post(partner);
        }

        Assert.Equal((0m, 0m), await Uninvoiced(partner));
    }

    /// <summary>
    /// Doua parti ale aceleiasi linii luate deodata: fiecare isi calculeaza valoarea din ce a iesit deja, deci a doua o asteapta pe prima si o vede. Seria de
    /// numere si avizul sunt tinute de alta tranzactie pana cand amandoua operatiile asteapta, ca suprapunerea sa fie sigura.
    /// </summary>
    [Theory]
    [InlineData("reverse", "reverse")]
    [InlineData("invoice", "invoice")]
    [InlineData("invoice", "reverse")]
    [InlineData("return", "invoice")]
    [InlineData("return", "reverse")]
    [Trait("Criteriu", "02.03-V4-A8")]
    [Trait("Criteriu", "02.03-V5-A1")]
    public async Task Two_parts_taken_at_the_same_time_leave_nothing_on_the_amount_to_invoice(string first, string second)
    {
        await Ensure(qualityCheck: false);
        var (note, partner, _, _) = await Delivered(3m, 3.3333m, 2m);

        // Ciornele se fac inainte; deodata se fac numai operatiile care scot valoarea din 418.
        async Task<Func<Task>> Prepare(string part)
        {
            if (part == "return")
            {
                var saved = await Return(note, partner, 1m, "GRESIT");
                return () => Send(new ReceiveReturn(saved.Id, null, saved.RowVersion));
            }

            if (part == "invoice")
            {
                var draft = await Send(new GenerateInvoice(await Transaction("FV-AV"),
                    [new GenerationPick(SalesDocumentTypes.DeliveryNote, note.Header.Id, note.Lines[0].Id, 1m, null, null)], null));
                return () => Send(new ValidateInvoice(draft.Id, draft.RowVersion));
            }

            return () => Reverse(note, 1m);
        }

        var operations = new[] { await Prepare(first), await Prepare(second) };
        await using var connection = new SqlConnection(Database.ConnectionString);
        await connection.OpenAsync(Ct);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(Ct);
        await connection.ExecuteAsync("""
            DECLARE @Series int = (SELECT COUNT(*) FROM core.NumberSeries WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @C);
            DECLARE @Note bigint = (SELECT Id FROM sales.SalesDeliveryNote WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id);
            """, new { C = Database.CompanyId, note.Header.Id }, transaction);
        var running = Task.WhenAll(operations.Select(o => Task.Run(o, Ct)));
        var waiting = 0;
        for (var turn = 0; turn < 600 && waiting < 2 && !running.IsCompleted; turn++)
        {
            await Task.Delay(50, Ct);
            waiting = await connection.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE database_id = DB_ID() AND blocking_session_id > 0", transaction: transaction);
        }

        Assert.Equal(2, waiting);
        await transaction.CommitAsync(Ct);
        await running;

        await Reverse(note, 1m);
        await Post(partner);
        Assert.Equal((0m, 0m), await Uninvoiced(partner));
    }

    /// <summary>Fara tranzactie blocarea s-ar elibera pe loc: procedura refuza apelul, chiar daca ajunge la ea alt cod decat IDeliveryNoteStore.LockAsync (SP-03).</summary>
    [Fact]
    [Trait("Criteriu", "02.03-V4-A8")]
    public async Task Locking_a_delivery_note_outside_a_transaction_is_refused()
    {
        async Task Lock(SqlConnection connection, SqlTransaction? transaction) => await connection.ExecuteAsync("sales.usp_DeliveryNote_Lock",
            new { Database.CompanyId, Ids = Erp.Data.Tvp.Ids(new long[] { 1 }, "core.BigIdList") }, transaction, commandType: System.Data.CommandType.StoredProcedure);
        await using var connection = new SqlConnection(Database.ConnectionString);
        await connection.OpenAsync(Ct);
        Assert.Equal(52368, (await Assert.ThrowsAsync<SqlException>(() => Lock(connection, null))).Number);

        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(Ct);
        await Lock(connection, transaction);
    }

    /// <summary>
    /// Pana la R266 stornarea unei parti inversa toata nota avizului. La un astfel de aviz partea returnata sau stornata acum a iesit deja din 418: evenimentul
    /// ajunge in „De contat”, cu motivul, nu se scade a doua oara.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.02-C2-4.2")]
    [Trait("Criteriu", "02.03-V6-A9")]
    public async Task A_part_of_a_note_whose_entry_was_already_reversed_in_full_waits_for_the_accountant()
    {
        await Ensure(qualityCheck: false);
        var (note, partner, _, _) = await Delivered(10m, 10m, 6m);
        await Reverse(note, 4m);
        Assert.Equal(1, await Query<int>("""
            UPDATE core.Outbox SET Payload = JSON_MODIFY(Payload, '$.accounting.reversedDocumentId', @Id)
            WHERE EventType = N'Erp.Sales.Contracts.AvizStornat' AND JSON_VALUE(Payload, '$.deliveryNoteId') = CAST(@Id AS nvarchar(20)); SELECT @@ROWCOUNT;
            """, new { note.Header.Id }));
        await Post(partner);
        Assert.Equal((0m, 0m), await Uninvoiced(partner));

        var saved = await Return(note, partner, 2m, "GRESIT");
        await Send(new ReceiveReturn(saved.Id, null, saved.RowVersion));
        await Reverse(note, 1m);
        await Dispatch();

        Assert.Equal((0m, 0m), await Uninvoiced(partner));
        var waiting = await Problems(partner);
        Assert.Equal(2, waiting.Count);
        Assert.All(waiting, p => Assert.StartsWith("AvizStornat: 7 Nota documentului din care scade acesta (avizul) e deja stornată întreagă", p, StringComparison.Ordinal));

        // Un aviz obisnuit nu e atins de regula: partea stornata iese din 418.
        var (other, buyer, _, _) = await Delivered(10m, 10m, 6m);
        await Post(buyer);
        await Reverse(other, 4m);
        await Post(buyer);
        Assert.Equal((72.60m, 12.60m), await Uninvoiced(buyer));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V6-A4")]
    public async Task A_full_reversal_reopens_the_delivery_note_and_the_new_invoice_has_the_same_values_and_the_reference()
    {
        await Ensure();
        var (note, _, _, _) = await Delivered(50m, 10m, 6m);
        var invoice = await Invoiced(note, 50m);
        Assert.Equal(SalesDeliveryNoteStatus.Closed, (await Send(new GetDeliveryNote(note.Header.Id))).Header.Status);

        var result = await Send(new ReverseAndReinvoice(invoice.Header.Id, await Reason("EROARE"), "Referința comenzii greșită"));
        var credit = await Send(new GetInvoice(result.CreditNoteId));
        Assert.Equal((SalesInvoiceStatus.Validated, SalesCreditKind.FullReversal, invoice.Header.Id, -500m, -105m),
            (credit.Header.Status, credit.Header.CreditKind, credit.Header.ReversedInvoiceId, credit.Header.NetAmount, credit.Header.VatAmount));
        Assert.Equal(SalesInvoiceStatus.Reversed, (await Send(new GetInvoice(invoice.Header.Id))).Header.Status);
        Assert.Equal(SalesDeliveryNoteStatus.Validated, (await Send(new GetDeliveryNote(note.Header.Id))).Header.Status);
        Assert.Contains($"\"reversedDocumentId\":{invoice.Header.Id}", await Issued(result.CreditNoteNumber!));

        // Factura noua: aceleasi valori, din acelasi aviz, cu referinta la cea inlocuita; validarea inchide din nou avizul.
        var fresh = await Send(new GetInvoice(result.NewInvoiceId));
        Assert.Equal((SalesInvoiceStatus.Draft, false, invoice.Header.Id, 500m, 105m, 605m), (fresh.Header.Status, fresh.Header.IsReversal,
            fresh.Header.ReplacesInvoiceId, fresh.Header.NetAmount, fresh.Header.VatAmount, fresh.Header.TotalAmount));
        Assert.Equal(note.Lines[0].Id, fresh.Lines[0].DeliveryNoteLineId);
        await Send(new ValidateInvoice(fresh.Header.Id, result.NewInvoiceRowVersion));
        Assert.Equal(SalesDeliveryNoteStatus.Closed, (await Send(new GetDeliveryNote(note.Header.Id))).Header.Status);

        // Factura stornata nu se mai storneaza si nu se mai refactureaza a doua oara din acelasi aviz.
        await Assert.ThrowsAsync<ErpException>(() => Send(new CreateInvoiceReversal(invoice.Header.Id, credit.Header.ReasonId!.Value, null)));
        await Assert.ThrowsAsync<ErpException>(() => Send(new ReinvoiceReversed(invoice.Header.Id)));
        // Nota de credit nu se editeaza ca o factura.
        var partial = await Send(new CreateInvoiceReversal(fresh.Header.Id, credit.Header.ReasonId!.Value, null, [new CreditLineInput(fresh.Lines[0].Id, 5m)]));
        var note2 = await Send(new GetInvoice(partial.Id));
        Assert.Equal((SalesCreditKind.PartialReversal, -50m), (note2.Header.CreditKind, note2.Header.NetAmount));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V6-A5")]
    public async Task Two_partial_credit_notes_cannot_exceed_the_invoice_line_even_when_raised_at_the_same_time()
    {
        await Ensure();
        var (note, _, _, _) = await Delivered(100m, 10m, 6m);
        var invoice = await Invoiced(note, 100m);
        var reason = await Reason("CANTGRESITA");
        CreateInvoiceReversal Partial(decimal qty) => new(invoice.Header.Id, reason, null, [new CreditLineInput(invoice.Lines[0].Id, qty)]);

        var first = await Send(Partial(60m));
        Assert.Equal(-600m, (await Send(new GetInvoice(first.Id))).Header.NetAmount);
        Assert.Equal("SALES_CREDIT_OVER_INVOICED", await Error(() => Send(Partial(60m))));

        // Concurenta: din doua note de cate 25 cerute odata pe restul de 40, trece una singura.
        var attempts = await Task.WhenAll(Enumerable.Range(0, 2).Select(async _ =>
        {
            try
            {
                await Send(Partial(25m));
                return true;
            }
            catch (ErpException)
            {
                return false;
            }
            catch (SqlException)
            {
                return false;
            }
        }));
        Assert.Equal(1, attempts.Count(ok => ok));
        Assert.Equal(-85m, await Query<decimal>("""
            SELECT SUM(l.QtyBase) FROM sales.SalesInvoiceLine AS l JOIN sales.SalesInvoice AS i ON i.Id = l.InvoiceId
            WHERE l.OriginalInvoiceLineId = @L AND i.Status IN (1, 3, 4)
            """, new { L = invoice.Lines[0].Id }));
    }

    /// <summary>R98 (hotărât 17.12.2026): blocarea la vânzare de pe fișa partenerului oprește documentele noi în orice firmă; returul și nota de credit rămân.
    /// Factura din avizul validat se validează (R148, hotărât 23.12.2026).</summary>
    [Fact]
    [Trait("Criteriu", "02.01-3.6")]
    public async Task A_customer_blocked_on_the_partner_card_gets_no_new_documents_but_returns_and_credit_notes_go_on()
    {
        await Ensure(qualityCheck: false);
        var c = await Catalog(2m);
        var (note, partner, _, variant) = await Delivered(100m, 2m, 1m, c);
        var invoice = await Invoiced(note, 60m);
        async Task<SalesDocumentSaved> Order() => await Send(new SaveSalesOrder(Id: null, TransactionTypeId: null, DocDate: Today, PartnerId: partner, DeliveryPointId: null,
            SalesAgentId: null, SalesChannelId: null, CustomerOrderRef: Unique("PO-"), CustomerOrderDate: Today, CurrencyCode: "RON", PriceListId: c.ListId,
            PaymentTermDays: null, PaymentMethodId: null, ShippingMethodId: null, Incoterm: null, IncotermPlace: null, WarehouseId: note.Header.WarehouseId,
            RequestedDate: null, AllowPartialDelivery: null, ReservationPriority: 3, AdvancePct: null, NoteToCustomer: null, NoteToWarehouse: null, InternalNote: null,
            Lines: [new SalesOrderLineInput(null, QuoteLineKind.Item, variant, null, 5m, null, null, 0m, null, null, null, null)], RowVersion: null));

        // Ciornele de dinainte de blocare: o comandă, avizul unei comenzi confirmate și factura restului livrat.
        var draftOrder = await Order();
        var toDeliver = await Order();
        await Send(new ConfirmSalesOrder(toDeliver.Id, toDeliver.RowVersion));
        await Query<int>("UPDATE sales.SalesOrder SET CreditHold = 0, CreditHoldReason = NULL WHERE Id = @Id; SELECT 1;", new { toDeliver.Id });
        var confirmed = await Send(new GetSalesOrder(toDeliver.Id));
        var draftNote = await Send(new GenerateDeliveryNote(await Transaction("AV-CV"),
            [new GenerationPick(SalesDocumentTypes.Order, confirmed.Header.Id, confirmed.Lines[0].Id, 5m, null, null)]));
        var draftInvoice = await Send(new GenerateInvoice(await Transaction("FV-AV"),
            [new GenerationPick(SalesDocumentTypes.DeliveryNote, note.Header.Id, note.Lines[0].Id, 40m, null, null)], null));

        // Numai blocarea la plăți nu privește vânzarea; cea la vânzare, da, cu motivul și locul ei.
        Task<int> Block(byte blockedFor) => Query<int>("""
            DELETE FROM core.PartnerBlock WHERE PartnerId = @partner;
            INSERT INTO core.PartnerBlock (PartnerId, BlockedFor, Reason, BlockedAt, ModifiedAt, ModifiedBy)
            VALUES (@partner, @blockedFor, N'Insolvență', SYSUTCDATETIME(), SYSUTCDATETIME(), 1); SELECT 1;
            """, new { partner, blockedFor });
        async Task<EffectiveCustomerTerms> Terms(int companyId)
        {
            EffectiveCustomerTerms terms = null!;
            await InTransaction(async services => terms = await services.GetRequiredService<ICustomerTermsProvider>().GetEffectiveAsync(companyId, partner, Ct));
            return terms;
        }

        await Block(6);
        Assert.False((await Terms(Database.CompanyId)).IsBlocked);
        await Block(1);
        Assert.True((await Terms(Database.CompanyId)).IsBlocked);
        Assert.True((await Terms(Database.OtherCompanyId)).IsBlocked);

        var refusals = new List<ErpException>
        {
            await Assert.ThrowsAsync<ErpException>(() => Send(new ConfirmSalesOrder(draftOrder.Id, draftOrder.RowVersion))),
            await Assert.ThrowsAsync<ErpException>(() => Send(new ValidateDeliveryNote(draftNote.Id, draftNote.RowVersion))),
        };
        Assert.All(refusals, e =>
        {
            Assert.Equal("SALES_CUSTOMER_BLOCKED", e.Code);
            Assert.Contains("Insolvență (blocat pentru vânzare pe fișa partenerului)", e.Message, StringComparison.Ordinal);
        });
        // Factura restului livrat are toate liniile din avizul validat: se validează și pentru clientul blocat (trasabilitate, hotărât la R148, 23.12.2026).
        Assert.Equal(SalesInvoiceStatus.Validated, (await Send(new ValidateInvoice(draftInvoice.Id, draftInvoice.RowVersion))).Status);
        Assert.Contains((await Order()).Warnings, w => w.Contains("Insolvență", StringComparison.Ordinal));
        var exposure = await Send(new Erp.Sales.Application.Credit.GetCustomerExposure(partner));
        Assert.True(exposure.IsBlocked);
        // Condițiile firmei rămân cu blocarea lor: salvarea lor nu preia blocarea de pe fișă.
        Assert.False((await Send(new Erp.Sales.Application.Customers.GetCustomerTerms(partner))).IsBlocked);

        // Returul și nota de credit a facturii validate merg mai departe.
        var returned = await Return(note, partner, 10m);
        Assert.NotEqual(CustomerReturnStatus.Draft, (await Send(new ReceiveReturn(returned.Id, null, returned.RowVersion))).Status);
        var credit = await Send(new CreatePriceDifferenceCredit(invoice.Header.Id, await Reason("PRETGRESIT"), null, [new PriceDifferenceInput(invoice.Lines[0].Id, 0.10m)]));
        Assert.Equal(SalesInvoiceStatus.Validated, (await Send(new ValidateInvoice(credit.Id, credit.RowVersion))).Status);

        // Deblocat, ciorna se confirmă.
        await Query<int>("DELETE FROM core.PartnerBlock WHERE PartnerId = @partner; SELECT 1;", new { partner });
        Assert.NotNull((await Send(new ConfirmSalesOrder(draftOrder.Id, draftOrder.RowVersion))).Number);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V6-A6")]
    public async Task A_price_difference_credits_the_value_without_quantity_and_is_posted_as_a_discount()
    {
        await Ensure();
        var (note, _, _, _) = await Delivered(600m, 1.50m, 1m);
        var invoice = await Invoiced(note, 600m);

        // Previzualizarea din formular da aceeasi valoare ca nota scrisa (R10).
        var preview = await Send(new PreviewPriceDifference(invoice.Header.Id, [new PriceDifferenceInput(invoice.Lines[0].Id, 0.10m)]));
        Assert.Equal(-60.00m, preview.NetAmount);

        var saved = await Send(new CreatePriceDifferenceCredit(invoice.Header.Id, await Reason("PRETGRESIT"), null,
            [new PriceDifferenceInput(invoice.Lines[0].Id, 0.10m)]));
        var credit = await Send(new GetInvoice(saved.Id));
        Assert.Equal((SalesCreditKind.PriceDifference, -60.00m, -12.60m), (credit.Header.CreditKind, credit.Header.NetAmount, credit.Header.VatAmount));
        Assert.Equal(invoice.Lines[0].Id, credit.Lines[0].OriginalInvoiceLineId);
        var state = await Send(new ValidateInvoice(saved.Id, saved.RowVersion));
        Assert.Contains("\"Discount\"", await Issued(state.Number!));

        // Cantitatea ramane de returnat sau de stornat: diferenta de pret consuma doar valoarea liniei.
        Assert.Equal(SalesInvoiceStatus.Validated, (await Send(new GetInvoice(invoice.Header.Id))).Header.Status);
        var partial = await Send(new CreateInvoiceReversal(invoice.Header.Id, await Reason("CANTGRESITA"), null, [new CreditLineInput(invoice.Lines[0].Id, 600m)]));
        Assert.Equal(-840m, (await Send(new GetInvoice(partial.Id))).Header.NetAmount);

        // O reducere pe valoare (FS-RED) pe aceeasi factura nu depaseste ce a ramas din ea.
        Assert.Equal("SALES_CREDIT_OVER_INVOICED", await Error(() => Send(new CreateValueCredit(invoice.Header.PartnerId, 100m, credit.Header.ReasonId!.Value,
            "Reducere comercială", [invoice.Header.Id]))));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [Trait("Criteriu", "02.02-F3-3.7")]
    public async Task A_value_credit_over_two_invoices_lowers_each_of_them_by_its_share(bool firstOnCollection, bool secondOnCollection)
    {
        // R215: doua facturi de 121 lei si o reducere de 80 + TVA, cate 48,40 din fiecare; cu TVA la incasare, neexigibilul scade tot pe factura lui (R160).
        await Ensure();
        var (note, partner, _, _) = await Delivered(20m, 10m, 6m);
        long[] invoices = [await HalfInvoiced(note, firstOnCollection), await HalfInvoiced(note, secondOnCollection)];

        var saved = await Send(new CreateValueCredit(partner, 80m, await Reason("PRETGRESIT"), "Reducere comercială", invoices));
        var credit = await Send(new GetInvoice(saved.Id));
        Assert.Equal((-80m, -16.80m, secondOnCollection), (credit.Header.NetAmount, credit.Header.VatAmount, credit.Header.VatOnCollection));
        await Send(new ValidateInvoice(saved.Id, saved.RowVersion));
        await Dispatch(withOpenItems: true);

        Assert.Empty(await Problems(partner));
        Assert.Equal([(invoices[0], "", 72.60m), (invoices[1], "", 72.60m), (saved.Id, $"{invoices[0]}", 0m), (saved.Id, $"{invoices[1]}", 0m)], await OpenItems(partner));
        Assert.Equal((firstOnCollection ? 12.60m : 0m) + (secondOnCollection ? 12.60m : 0m), await PendingVat(partner));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [Trait("Criteriu", "02.02-F3-3.7")]
    public async Task The_credit_note_of_a_return_over_two_invoices_has_vat_on_collection_if_one_of_them_has(bool firstOnCollection, bool secondOnCollection)
    {
        // Returul a 14 bucati din 20: 10 sunt pe prima factura (121 lei), 4 pe a doua (48,40 din 121).
        await Ensure(qualityCheck: false);
        var (note, partner, _, _) = await Delivered(20m, 10m, 6m);
        long[] invoices = [await HalfInvoiced(note, firstOnCollection), await HalfInvoiced(note, secondOnCollection)];
        var returned = await Return(note, partner, 14m, "GRESIT");
        await Send(new ReceiveReturn(returned.Id, null, returned.RowVersion));

        var credit = await Send(new GetInvoice((await Send(new GetReturn(returned.Id))).Header.CreditNoteId!.Value));
        Assert.Equal((SalesCreditKind.Return, -140m, -29.40m, firstOnCollection || secondOnCollection),
            (credit.Header.CreditKind, credit.Header.NetAmount, credit.Header.VatAmount, credit.Header.VatOnCollection));
        await Send(new ValidateInvoice(credit.Header.Id, credit.Header.RowVersion));
        await Dispatch(withOpenItems: true);

        Assert.Empty(await Problems(partner));
        Assert.Equal([(invoices[0], "", 0m), (invoices[1], "", 72.60m), (credit.Header.Id, $"{invoices[0]}", 0m), (credit.Header.Id, $"{invoices[1]}", 0m)],
            await OpenItems(partner));
        Assert.Equal(secondOnCollection ? 12.60m : 0m, await PendingVat(partner));
    }

    /// <summary>Factura validata a 10 bucati din aviz, cu sau fara TVA la incasare.</summary>
    private async Task<long> HalfInvoiced(SalesDeliveryNoteDetail note, bool onCollection)
    {
        var draft = await Send(new GenerateInvoice(await Transaction("FV-AV"),
            [new GenerationPick(SalesDocumentTypes.DeliveryNote, note.Header.Id, note.Lines[0].Id, 10m, null, null)], null));
        await Query<int>("UPDATE sales.SalesInvoice SET VatOnCollection = @onCollection WHERE Id = @Id; SELECT 1;", new { onCollection, draft.Id });
        await Send(new ValidateInvoice(draft.Id, (await Send(new GetInvoice(draft.Id))).Header.RowVersion));
        return draft.Id;
    }

    private Task<IReadOnlyList<(long, string, decimal)>> OpenItems(int partner) => QueryList<(long, string, decimal)>(
        "SELECT SourceDocumentId, SourceLineKey, OpenAmount FROM fin.OpenItem WHERE PartnerId = @partner ORDER BY SourceDocumentId, Id", new { partner });

    private Task<decimal> PendingVat(int partner) => Query<decimal>(
        "SELECT ISNULL(SUM(VatRon), 0) FROM fin.fn_OpenItemPendingVat(@C, '2099-12-31') WHERE PartnerId = @partner", new { C = Database.CompanyId, partner });

    [Fact]
    [Trait("Criteriu", "02.03-V6-A8")]
    public async Task A_credit_note_over_the_limit_of_its_author_needs_the_approval_of_someone_else()
    {
        await Ensure();
        var clerk = await Database.CreateUser("Operator facturare", "OPERATOR_FACTURARE");
        var (note, _, _, _) = await Delivered(1235m, 10m, 6m);
        var invoice = await Invoiced(note, 1235m);

        // 12.350,00 lei net (14.943,50 cu TVA) peste limita de 1.000 a operatorului: cere nivelul 1.
        var saved = await Send(new CreateInvoiceReversal(invoice.Header.Id, await Reason("EROARE"), null), clerk);
        var credit = await Send(new GetInvoice(saved.Id));
        Assert.Equal((-12350m, (SalesCreditApprovalStatus?)null), (credit.Header.NetAmount, credit.Header.ApprovalStatus));
        Assert.Equal("SALES_CREDIT_APPROVAL_REQUIRED", await Error(() => Send(new ValidateInvoice(saved.Id, saved.RowVersion), clerk)));

        var pending = await Send(new SubmitCreditForApproval(saved.Id, "Factură emisă pe clientul greșit", saved.RowVersion), clerk);
        Assert.Equal((SalesCreditApprovalStatus.Pending, (byte?)1), (pending.ApprovalStatus, pending.RequiredApprovalLevel));
        Assert.Contains((await Send(new GetInvoices(Approval: SalesCreditApprovalStatus.Pending))), r => r.Id == saved.Id);
        Assert.Equal("SALES_CREDIT_SELF_APPROVAL", await Error(() => Send(new DecideCreditApproval(saved.Id, true, null, pending.RowVersion), clerk)));
        var approved = await Send(new DecideCreditApproval(saved.Id, true, "De acord", pending.RowVersion), Database.ChiefUserId);
        Assert.Equal(SalesCreditApprovalStatus.Approved, approved.ApprovalStatus);

        var state = await Send(new ValidateInvoice(saved.Id, approved.RowVersion), clerk);
        Assert.Equal(SalesInvoiceStatus.Validated, state.Status);
        Assert.Equal(SalesInvoiceStatus.Reversed, (await Send(new GetInvoice(invoice.Header.Id))).Header.Status);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V6-A7")]
    public async Task A_rebate_settlement_is_calculated_once_for_an_ended_period_and_becomes_a_reduction_note()
    {
        await Ensure();
        var (note, partner, _, variant) = await Delivered(1000m, 20m, 12m);
        var invoice = await Invoiced(note, 1000m);
        var month = new DateOnly(Today.Year, Today.Month, 1);
        var (from, to) = (month.AddMonths(-1), month.AddDays(-1));

        // Acordul lunar: 2 % de la 10.000 lei, 3 % de la 15.000 lei, retroactiv, doar pe varianta facturata; codul e unic fara diferenta de majuscule.
        var code = Unique("RB-");
        SaveRebateAgreement Agreement(string c) => new(null, c, "Rabat lunar", partner, RebatePeriodKind.Month, RebateBasis.NetAmount, true, from, month.AddMonths(6),
            null, [new DiscountTargetDto(9, variant, false)], [new DiscountTier(10000m, 2m), new DiscountTier(15000m, 3m)], null);
        var saved = await Send(Agreement(code));
        Assert.Equal("SALES_CODE_DUPLICATE", await Error(() => Send(Agreement(code.ToLowerInvariant()))));
        Assert.Equal("SALES_REBATE_INVALID", await Error(() => Send(Agreement(Unique("RB-")) with { Targets = [new DiscountTargetDto(1, partner, false)] })));
        Assert.Equal("SALES_REBATE_INVALID", await Error(() => Send(new CalculateRebateSettlement(saved.Id, from, to))));
        await Send(new SetRebateAgreementStatus(saved.Id, RebateAgreementStatus.Active, saved.RowVersion));

        // Estimarea zilnica a perioadei curente: 20.000 lei facturati → 3 % = 600,00; rulata de doua ori ramane un rand.
        Assert.Equal(1, await Send(new AccrueRebates(Today)));
        await Send(new AccrueRebates(Today));
        var listed = Assert.Single(await Send(new GetRebateAgreements(partner)));
        Assert.Equal((20000m, 3m, 600.00m, (decimal?)null), (listed.Accrual!.Turnover, listed.Accrual.TierPct, listed.Accrual.RebateAmount, listed.Accrual.NextThreshold));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM sales.RebateAccrual WHERE AgreementId = @Id", new { saved.Id }));

        // Perioada curenta nu e incheiata (52730); o perioada care nu e a acordului e refuzata.
        var monthEnd = month.AddMonths(1).AddDays(-1);
        Assert.Equal("SALES_REBATE_PERIOD_OPEN", await Error(() => Send(new CalculateRebateSettlement(saved.Id, month, monthEnd))));
        Assert.Equal("SALES_REBATE_INVALID", await Error(() => Send(new CalculateRebateSettlement(saved.Id, from, to.AddDays(-1)))));

        // Factura mutata in luna incheiata, cu o nota de diferenta de pret de 2.000 lei: rulaj 18.000 → 3 % = 540,00 pe cota facturii.
        var difference = await Send(new CreatePriceDifferenceCredit(invoice.Header.Id, await Reason("PRETGRESIT"), null,
            [new PriceDifferenceInput(invoice.Lines[0].Id, 2.00m)]));
        await Send(new ValidateInvoice(difference.Id, difference.RowVersion));
        await Query<int>("UPDATE sales.SalesInvoice SET DocDate = @D WHERE Id IN (@A, @B); SELECT 1;", new { D = from.AddDays(10).ToDateTime(TimeOnly.MinValue), A = invoice.Header.Id, B = difference.Id });
        var settlement = await Send(new CalculateRebateSettlement(saved.Id, from, to));
        var s = await Send(new GetRebateSettlement(settlement.Id));
        Assert.Equal((18000m, 3m, 540.00m, 0m, 540.00m, RebateSettlementStatus.Calculated), (s.TurnoverNet, s.TierPct, s.RebateAmount, s.AlreadyGranted, s.ToGrant, s.Status));
        var vat = Assert.Single(s.Vat);
        Assert.Equal((21m, 18000.00m, 540.00m), (vat.VatPercent, vat.BaseAmount, vat.RebateAmount));
        Assert.Equal((113.40m, 653.40m, 100m), (vat.VatAmount, vat.TotalAmount, vat.SharePct));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%DecontRabatCalculat%' AND Payload LIKE @P",
            new { P = $"%\"settlementId\":{settlement.Id}%" }));

        // Al doilea decont pentru aceeasi perioada e refuzat (52731); jobul nu-l mai calculeaza.
        Assert.Equal("SALES_REBATE_ALREADY_SETTLED", await Error(() => Send(new CalculateRebateSettlement(saved.Id, from, to))));
        Assert.Equal(0, await Send(new CalculateRebateSettlements(month.AddDays(27))));

        // Nota se emite doar din decontul aprobat, o singura data: FS-RED de tip rabat, cu perioada decontului ca referinta.
        var reason = await Reason("PRETGRESIT");
        Assert.Equal("SALES_REBATE_ALREADY_SETTLED", await Error(() => Send(new CreateRebateCredit(settlement.Id, reason, null, s.RowVersion))));
        var approved = await Send(new ApproveRebateSettlement(settlement.Id, s.RowVersion));
        Assert.Equal("SALES_REBATE_ALREADY_SETTLED", await Error(() => Send(new ApproveRebateSettlement(settlement.Id, approved.RowVersion))));
        var written = await Send(new CreateRebateCredit(settlement.Id, reason, "Rabat de volum", approved.RowVersion));
        var credit = await Send(new GetInvoice(written.Id));
        Assert.Equal((SalesCreditKind.Rebate, -540.00m, -113.40m, (DateOnly?)from, (DateOnly?)to),
            (credit.Header.CreditKind, credit.Header.NetAmount, credit.Header.VatAmount, credit.Header.CreditPeriodFrom, credit.Header.CreditPeriodTo));
        var credited = await Send(new GetRebateSettlement(settlement.Id));
        Assert.Equal((RebateSettlementStatus.Credited, (long?)written.Id), (credited.Status, credited.CreditNoteId));
        Assert.Equal("SALES_REBATE_ALREADY_SETTLED", await Error(() => Send(new CreateRebateCredit(settlement.Id, reason, null, credited.RowVersion))));

        // Nota validata se conteaza ca reducere (709) si intra in rabaturile deja acordate ale perioadei.
        var state = await Send(new ValidateInvoice(written.Id, written.RowVersion));
        Assert.Contains("\"Discount\"", await Issued(state.Number!));
        RebateTurnover? turnover = null;
        await InTransaction(async services => turnover = await services.GetRequiredService<IRebateStore>().TurnoverAsync(Database.CompanyId, saved.Id, from, to, Ct));
        Assert.Equal((18000m, 540.00m), (turnover!.NetAmountRon, turnover.AlreadyGranted));
    }
}
