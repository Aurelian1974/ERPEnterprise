using System.Text.Json;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Infrastructure.Events;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Analysis;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Potrivirea comandă–NIR–factură, blocarea la plată, aprobarea și repartizarea pe SQL Server real, cu Stocurile și Finanțele (02.04, A5.2): FA 9921 (A5-A3) și
/// VE 2611-0457 (A5-A6).
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class InvoiceMatchingIntegrationTests : ReceiptTestBase, IClassFixture<PurchasingDatabase>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public InvoiceMatchingIntegrationTests(PurchasingDatabase database) : base(database) =>
        Permissions.UnionWith([PurchasingPermissions.InvoiceDecideDifferences, PurchasingPermissions.InvoiceValidateBeforeApproval]);

    private static async Task<ErpException> Refused(Func<Task> action) => await Assert.ThrowsAnyAsync<ErpException>(action);

    private static InvoiceHeaderInput Header(string number, int? costCenter = null) => new(number, Today, null, null, 4, null, null, null, costCenter, null, null);

    /// <summary>
    /// Perioada jurnalului e in zile ale Romaniei, iar OccurredAt e UTC: o exceptie de la 00:30 ora Romaniei (ziua anterioara in UTC) apartine zilei locale,
    /// nu celei dinainte; inainte de corectie testul FA 9921 pica intre 00:00 si 02:00/03:00.
    /// </summary>
    [Fact]
    public async Task The_exception_log_period_is_in_Romanian_days_not_UTC_days()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Bucharest");
        var day = new DateOnly(2026, 7, 15);
        var occurredUtc = TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(new TimeOnly(0, 30)), zone);
        Assert.Equal(day.AddDays(-1), DateOnly.FromDateTime(occurredUtc));
        var reason = Unique("TZ ");
        await Execute("""
            INSERT INTO purch.ExceptionLog (CompanyId, OccurredAt, ExceptionCode, DocType, DocId, RequestedBy, ApprovedBy, Reason)
            VALUES (@CompanyId, @OccurredUtc, 'TZ_TEST', 'Purchasing.GoodsReceipt', 0, @AdminId, @AdminId, @Reason);
            """, new { Database.CompanyId, OccurredUtc = occurredUtc, Database.AdminId, Reason = reason });

        Assert.Contains(await Send(new ListExceptionLog(day, day, "TZ_TEST")), e => e.Reason == reason);
        Assert.DoesNotContain(await Send(new ListExceptionLog(day.AddDays(-1), day.AddDays(-1), "TZ_TEST")), e => e.Reason == reason);
    }

    private async Task<GoodsReceiptDetail> ValidatedReceipt(int supplier, int warehouse, int variant, int uom, decimal qty, decimal price)
    {
        var order = await SentOrder(supplier, warehouse, OrderLine(variant, uom, qty, price));
        var generated = await Send(new GenerateGoodsReceipt(await PalletTransaction(), [OrderPick(order.Header.Id, order.Lines[0].Id, qty)], null, null));
        var draft = await Send(new GetGoodsReceipt(generated.Single().Id));
        var h = draft.Header;
        await Send(new SaveGoodsReceipt(h.Id, null, h.PartnerId, h.DepotId, h.WarehouseId, h.ReceiptDate, null, SupplierDocKind.DeliveryNote, Unique("AV "), Today, null,
            [CountedLine(draft.Lines[0], qty)], h.RowVersion));
        await Send(new ValidateGoodsReceipt(h.Id));
        return await Send(new GetGoodsReceipt(h.Id));
    }

    private async Task<int> CostCenter(string name, int? responsible) =>
        await Query<int>("""
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, ResponsibleUserId, IsActive, CreatedBy) VALUES (@CompanyId, 'COST_CENTER', @Code, @Name, @responsible, 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Database.CompanyId, Code = Unique("CC"), Name = name, responsible });

    private Task<string?> LastEvent(string eventType, long invoiceId) =>
        Query<string?>($"SELECT TOP (1) Payload FROM core.Outbox WHERE EventType LIKE N'%.{eventType}' AND JSON_VALUE(Payload, '$.invoiceId') = @invoiceId ORDER BY Id DESC",
            new { invoiceId = invoiceId.ToString(System.Globalization.CultureInfo.InvariantCulture) });

    [Fact]
    [Trait("Criteriu", "02.04-A5-A3")]
    [Trait("Criteriu", "02.04-A7-A6")]
    [Trait("Criteriu", "02.04-A7-A7")]
    public async Task FA_9921_differences_block_the_payment_and_accepting_the_price_creates_a_cost_adjustment()
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (folie, rolls) = await NewStockItem();
        var (banda, pieces) = await NewStockItem();
        var folieReceipt = await ValidatedReceipt(supplier, warehouse, folie, rolls, 196m, 38.5m);
        var bandaReceipt = await ValidatedReceipt(supplier, warehouse, banda, pieces, 948m, 4.10m);

        var generated = await Send(new GenerateSupplierInvoice(await TransactionId("FF-NIR"),
        [
            new GenerationPick(PurchaseDocumentTypes.GoodsReceipt, folieReceipt.Header.Id, folieReceipt.Lines[0].Id, 196m, null, null),
            new GenerationPick(PurchaseDocumentTypes.GoodsReceipt, bandaReceipt.Header.Id, bandaReceipt.Lines[0].Id, 948m, null, null),
        ], Header("FA 9921")));
        Assert.Empty(generated.Warnings);

        // Contabilul corectează la ce scrie pe factura furnizorului: 200 role, 4,15 la bandă.
        var draft = await Send(new GetSupplierInvoice(generated.Id));
        var saved = await Send(new SaveSupplierInvoice(draft.Header.Id, null, supplier, null, Header("FA 9921"),
        [
            new SupplierInvoiceLineInput(draft.Lines[0].Id, folie, null, 200m, 38.5m, null, null, null, null, null, null, null),
            new SupplierInvoiceLineInput(draft.Lines[1].Id, banda, null, 948m, 4.15m, null, null, null, null, null, null, null),
        ], null, draft.Header.RowVersion));
        Assert.Equal(2, saved.Warnings.Count);

        var matched = await Send(new GetSupplierInvoice(generated.Id));
        Assert.Equal((byte)InvoiceMatchStatus.Undecided, matched.Header.MatchStatus);
        var qty = matched.Matches!.Single(m => m.Result == InvoiceMatchResult.QuantityDifference);
        var price = matched.Matches!.Single(m => m.Result == InvoiceMatchResult.PriceDifference);
        Assert.Equal(4m, qty.QtyDiff);
        Assert.Equal(47.40m, price.PriceDiffAmountRon);

        // Validată și blocată la plată (diferențe nedecise); partida F3 se creează blocată.
        var validated = await Send(new ValidateSupplierInvoice(generated.Id));
        Assert.Equal((byte?)1, validated.PaymentBlockReason);
        var evt = JsonSerializer.Deserialize<FacturaFurnizorValidata>((await LastEvent(nameof(FacturaFurnizorValidata), generated.Id))!, Json)!;
        Assert.True(evt.IsBlockedForPayment);
        await InTransaction(sp => ActivatorUtilities.CreateInstance<RegisterInvoices>(sp).HandleAsync(evt, Ct));
        Assert.True(await Query<bool>("""
            SELECT IsBlockedForPayment FROM fin.OpenItem WHERE SourceDocumentType = @type AND SourceDocumentId = @Id
            """, new { type = FacturaFurnizorValidata.DocumentType, generated.Id }));

        // Prețul nou acceptat: documentul CA de 47,40 lei pe rândurile de urmărire ale NIR-ului.
        var current = await Send(new GetSupplierInvoice(generated.Id));
        var priceMatch = current.Matches!.Single(m => m.Result == InvoiceMatchResult.PriceDifference);
        Assert.Equal(InvoiceMatchStatus.Undecided, await Send(new DecideInvoiceDifference(generated.Id, priceMatch.Id, MatchDecision.Accepted, "Lista furnizorului din 25.11")));
        var landed = (await Send(new GetSupplierInvoice(generated.Id))).Matches!.Single(m => m.Id == priceMatch.Id).LandedCostId;
        Assert.NotNull(landed);
        Assert.Equal((47.40m, (byte)2, (byte)2), await Query<(decimal, byte, byte)>("SELECT Amount, SourceKind, Status FROM inv.LandedCost WHERE Id = @landed",
            new { landed }));

        // Deblocarea cu diferența de cantitate nedecisă e refuzată (53415).
        Assert.Equal(InvoiceErrorCodes.DifferenceUndecided, (await Refused(() => Send(new SetSupplierInvoicePaymentBlock(generated.Id, false)))).Code);

        // Nota de credit cerută pentru cele 4 role: diferențele sunt decise, dar plata rămâne blocată (nota de credit așteptată).
        var qtyMatch = current.Matches!.Single(m => m.Result == InvoiceMatchResult.QuantityDifference);
        Assert.Equal(InvoiceMatchStatus.Decided, await Send(new DecideInvoiceDifference(generated.Id, qtyMatch.Id, MatchDecision.CreditNoteRequested, "PVR 0017")));
        Assert.Equal((byte?)3, (await Send(new GetSupplierInvoice(generated.Id))).Header.PaymentBlockReason);
        Assert.Equal(InvoiceErrorCodes.DifferenceUndecided, (await Refused(() => Send(new SetSupplierInvoicePaymentBlock(generated.Id, false)))).Code);
        Assert.Equal("PURCH_INVOICE_NOT_EDITABLE", (await Refused(() => Send(new DecideInvoiceDifference(generated.Id, qtyMatch.Id, MatchDecision.Accepted, "x")))).Code);

        // A7-A7: acceptarea diferenței de 47,40 lei a intrat în jurnalul de excepții, în tranzacția deciziei; jurnalul nu se modifică și nu se șterge (53808).
        var logged = Assert.Single(await Send(new ListExceptionLog(Today, Today, PurchaseExceptionCodes.InvoiceDifferenceAccepted, null, supplier)));
        Assert.Equal((generated.Id, 47.40m, "Lista furnizorului din 25.11", Database.AdminId), (logged.DocId, logged.AmountRon!.Value, logged.Reason, logged.ApprovedBy));
        Assert.Equal(53808, Assert.IsType<Microsoft.Data.SqlClient.SqlException>(await Record.ExceptionAsync(() =>
            Execute("UPDATE purch.ExceptionLog SET Reason = N'altul' WHERE Id = @Id", new { logged.Id }))).Number);
        Assert.Equal(53808, Assert.IsType<Microsoft.Data.SqlClient.SqlException>(await Record.ExceptionAsync(() =>
            Execute("DELETE FROM purch.ExceptionLog WHERE Id = @Id", new { logged.Id }))).Number);

        // A7-A6: drumul NIR-ului de folie urcă la comandă și coboară la factură, cu nota de credit așteptată, plata 0 și documentul CA al diferenței de preț.
        var trace = await Send(new GetDocumentTrace(PurchaseDocumentTypes.GoodsReceipt, folieReceipt.Header.Id));
        var orderNode = Assert.Single(trace.Nodes, n => n.DocumentType == PurchaseDocumentTypes.PurchaseOrder);
        Assert.Equal(-1, orderNode.Depth);
        Assert.Equal(folieReceipt.Header.Number, Assert.Single(trace.Nodes, n => n.Depth == 0).Number);
        var invoiceNode = Assert.Single(trace.Nodes, n => n.DocumentType == PurchaseDocumentTypes.SupplierInvoice);
        Assert.Equal((1, "CREDIT_EXPECTED", 0m, "INVOICE"), (invoiceNode.Depth, invoiceNode.Pending, invoiceNode.PaidRon!.Value, invoiceNode.Links.Single().ConsumptionGroup));
        Assert.Contains(trace.Nodes, n => n.DocumentType == "Inventory.LandedCost" && n.ParentId == generated.Id && n.DocumentId == landed);

        // Drumul liniei de comandă: comandat, recepționat, acceptat, facturat 196, refuzat, returnat, creditat și plătit 0.
        var order = await Send(new GetPurchaseOrder(orderNode.DocumentId));
        var line = await Send(new GetOrderLineTrace(order.Lines.Single().Id));
        Assert.Equal((196m, 196m, 196m, 196m, 0m, 0m, 196m, 0m, 0m), (line.OrderedQty, line.ConfirmedQty, line.ReceivedQty, line.AcceptedQty, line.RefusedQty, line.ReturnedQty,
            line.InvoicedQty, line.CreditedQty, line.PaidRon));
    }

    [Fact]
    public async Task A_quantity_difference_accepted_with_a_reason_goes_to_expense_and_unblocks_the_payment()
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (item, uom) = await NewStockItem();
        var receipt = await ValidatedReceipt(supplier, warehouse, item, uom, 10m, 20m);
        var generated = await Send(new GenerateSupplierInvoice(await TransactionId("FF-NIR"),
            [new GenerationPick(PurchaseDocumentTypes.GoodsReceipt, receipt.Header.Id, receipt.Lines[0].Id, 10m, null, null)], Header(Unique("FQ "))));
        var draft = await Send(new GetSupplierInvoice(generated.Id));
        await Send(new SaveSupplierInvoice(draft.Header.Id, null, supplier, null, Header(draft.Header.SupplierDocNo),
            [new SupplierInvoiceLineInput(draft.Lines[0].Id, item, null, 12m, 20m, null, null, null, null, null, null, null)], null, draft.Header.RowVersion));
        await Send(new ValidateSupplierInvoice(generated.Id));
        var match = (await Send(new GetSupplierInvoice(generated.Id))).Matches!.Single();
        Assert.Equal(InvoiceMatchResult.QuantityDifference, match.Result);

        Assert.Equal("PURCH_INVALID_DATA", (await Refused(() => Send(new DecideInvoiceDifference(generated.Id, match.Id, MatchDecision.Accepted, null)))).Code);
        Assert.Equal(InvoiceMatchStatus.Decided, await Send(new DecideInvoiceDifference(generated.Id, match.Id, MatchDecision.Accepted, "Furnizorul nu mai livrează")));
        Assert.Null((await Send(new GetSupplierInvoice(generated.Id))).Header.PaymentBlockReason);
        var unblocked = JsonSerializer.Deserialize<PlataFacturiiFurnizorBlocata>((await LastEvent(nameof(PlataFacturiiFurnizorBlocata), generated.Id))!, Json)!;
        Assert.False(unblocked.IsBlocked);

        var difference = await LastEvent(nameof(DiferentaFacturaFurnizorAcceptata), generated.Id);
        var evt = JsonSerializer.Deserialize<DiferentaFacturaFurnizorAcceptata>(difference!, Json)!;
        var component = evt.Accounting!.Components.Single();
        Assert.Equal(("Expense", 40m), (component.Component, component.AmountRon));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-A6")]
    public async Task VE_2611_0457_needs_the_cost_center_owner_approval_and_splits_the_expense_70_30()
    {
        var (energy, uom) = await NewStockItem();
        await Execute("UPDATE i SET IsStockable = 0, ItemType = 6 FROM core.Item AS i JOIN core.ItemVariant AS v ON v.ItemId = i.Id WHERE v.Id = @energy", new { energy });
        var logistics = await CostCenter("Logistică Cluj", Database.BuyerId);
        var admin = await CostCenter("Administrativ Cluj", null);
        var supplier = await NewSupplier();
        SupplierInvoiceLineInput Line(params InvoiceSplitInput[] splits) => new(null, energy, uom, 1m, 6180m, null, null, null, null, null, null, null, splits);

        // O repartizare care nu dă 100% e refuzată (53408).
        Assert.Equal(InvoiceErrorCodes.SplitInvalid, (await Refused(() => Send(new SaveSupplierInvoice(null, null, supplier, "RON", Header(Unique("VE ")),
            [Line(new InvoiceSplitInput(logistics, null, 70m, null), new InvoiceSplitInput(admin, null, 20m, null))], null, null)))).Code);

        var saved = await Send(new SaveSupplierInvoice(null, null, supplier, "RON", Header(Unique("VE ")),
            [Line(new InvoiceSplitInput(logistics, null, 70m, null), new InvoiceSplitInput(admin, null, 30m, null))], null, null));
        var draft = await Send(new GetSupplierInvoice(saved.Id));
        Assert.Equal([4326m, 1854m], draft.Splits!.Select(s => s.AmountRon));

        // Fără comandă, peste 5.000 lei: validarea fără aprobare cere dreptul de urgență (53409).
        Permissions.Remove(PurchasingPermissions.InvoiceValidateBeforeApproval);
        Assert.Equal(InvoiceErrorCodes.ApprovalRequired, (await Refused(() => Send(new ValidateSupplierInvoice(saved.Id)))).Code);
        Assert.Equal((byte)1, await Send(new SubmitSupplierInvoice(saved.Id)));
        Assert.Equal(SupplierInvoiceStatus.InApproval, (await Send(new GetSupplierInvoice(saved.Id))).Header.Status);

        // Aprobă responsabilul centrului cu partea cea mai mare (Logistică, 70%), nu autorul.
        Assert.Equal(InvoiceErrorCodes.ApproverInvalid, (await Refused(() => Send(new DecideSupplierInvoiceApproval(saved.Id, 1, null))))
            .Code);
        Assert.Equal((byte)2, await Send(new DecideSupplierInvoiceApproval(saved.Id, 1, "De acord"), Database.BuyerId));
        var approved = await Send(new GetSupplierInvoice(saved.Id));
        Assert.Equal((SupplierInvoiceStatus.Draft, (byte)2), (approved.Header.Status, approved.Header.ApprovalStatus));

        var validated = await Send(new ValidateSupplierInvoice(saved.Id));
        Assert.Null(validated.PaymentBlockReason);
        Permissions.Add(PurchasingPermissions.InvoiceValidateBeforeApproval);

        // Nota: cheltuiala pe cele două centre de cost, 4.326,00 și 1.854,00.
        var evt = JsonSerializer.Deserialize<FacturaFurnizorValidata>((await LastEvent(nameof(FacturaFurnizorValidata), saved.Id))!, Json)!;
        var net = evt.Accounting!.Components.Where(c => c.Component == "Net").Select(c => (c.CostCenterId, c.AmountRon)).ToList();
        Assert.Equal([(logistics, 4326m), (admin, 1854m)], net.Select(n => (n.CostCenterId!.Value, n.AmountRon)));
        await InTransaction(sp => ActivatorUtilities.CreateInstance<PostEvents>(sp).HandleAsync(evt, Ct));
        var expense = await QueryList<(int CostCenterId, decimal Amount)>("""
            SELECT l.CostCenterId, SUM(l.DebitRon) FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId JOIN fin.GlAccount AS a ON a.Id = l.AccountId
            WHERE e.SourceDocumentType = @type AND e.SourceDocumentId = @Id AND a.Code LIKE N'6%' GROUP BY l.CostCenterId ORDER BY SUM(l.DebitRon) DESC
            """, new { type = FacturaFurnizorValidata.DocumentType, saved.Id });
        Assert.Equal([(logistics, 4326m), (admin, 1854m)], expense);
    }

    [Fact]
    public async Task An_urgent_validation_before_approval_stays_blocked_until_the_approval()
    {
        var (service, uom) = await NewStockItem();
        await Execute("UPDATE i SET IsStockable = 0, ItemType = 6 FROM core.Item AS i JOIN core.ItemVariant AS v ON v.ItemId = i.Id WHERE v.Id = @service", new { service });
        var center = await CostCenter("Producție", null);
        var saved = await Send(new SaveSupplierInvoice(null, null, await NewSupplier(), "RON", Header(Unique("UR "), center),
            [new SupplierInvoiceLineInput(null, service, uom, 1m, 8000m, null, null, null, null, null, null, null)], null, null));

        var validated = await Send(new ValidateSupplierInvoice(saved.Id));
        Assert.Equal((byte?)2, validated.PaymentBlockReason);
        Assert.Contains(validated.Warnings, w => w.Contains("aprobare", StringComparison.Ordinal));
        Assert.Equal(InvoiceErrorCodes.ApprovalRequired, (await Refused(() => Send(new SetSupplierInvoicePaymentBlock(saved.Id, false)))).Code);

        // Fără responsabil pe centru: aprobă cine are dreptul de decizie, altul decât autorul.
        Assert.Equal((byte)2, await Send(new DecideSupplierInvoiceApproval(saved.Id, 1, null), Database.ChiefBuyerId));
        Assert.Null((await Send(new GetSupplierInvoice(saved.Id))).Header.PaymentBlockReason);
    }
}
