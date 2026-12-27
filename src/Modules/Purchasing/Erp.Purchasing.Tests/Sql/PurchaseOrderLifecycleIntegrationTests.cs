using Erp.Core.Contracts;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Prices;
using Erp.Purchasing.Application.Settings;
using Erp.Purchasing.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Comanda dupa trimitere (02.04, A3.2) pe SQL Server real: confirmarea cu diferente (A3-A5), reviziile si reaprobarea (A3-A6), cantitatea sub cea preluata si
/// anularea (A3-A7), inchiderea restului, reamintirile zilnice idempotente (A3-A9).
/// </summary>
[Trait("Category", "Integration")]
public sealed class PurchaseOrderLifecycleIntegrationTests(PurchasingDatabase database) : PurchasingTestBase(database), IClassFixture<PurchasingDatabase>, IAsyncLifetime
{
    // Ziua din Romania, ca aplicatia (OrderDays): pe runner-ul CI (UTC), DateTime.Now ramane in urma intre 22:00 si 24:00 UTC.
    private static readonly DateOnly Today = OrderDays.Today(TimeProvider.System);

    public async ValueTask InitializeAsync()
    {
        await InTransaction(services => services.GetRequiredService<IPurchaseSettingsStore>().EnsureAsync(Database.CompanyId, 1, Ct));
        var roles = (await QueryList<(string Code, int Id)>("SELECT Code, Id FROM core.Role")).ToDictionary(r => r.Code, r => r.Id);
        await Send(new SavePurchaseApprovalRules(ApprovalDocumentTypes.PurchaseOrder, [new PurchaseApprovalRuleInput(1, 0, 1, null, ApproverKind.Role, roles["SEF_ACHIZITII"], 1, null)]));
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static string Unique(string prefix) => prefix + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

    private static async Task<ErpException> Refused(Func<Task> action) => await Assert.ThrowsAnyAsync<ErpException>(action);

    private async Task<(int VariantId, int BaseUom)> NewVariant()
    {
        var code = Unique("LC");
        var item = await Query<(int ItemId, int Base)>("""
            DECLARE @Base int, @Set int;
            SELECT TOP (1) @Set = l.UomSetId, @Base = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
            INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
            VALUES (@Code, N'Articol ' + @Code, 1, @Set, @Base, (SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] > 0 ORDER BY Id), 1, 1);
            DECLARE @ItemId int = SCOPE_IDENTITY();
            INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@ItemId, @Base, 1);
            SELECT @ItemId AS ItemId, @Base AS [Base];
            """, new { Code = code });
        var variant = await Query<int>("""
            INSERT INTO core.ItemVariant (ItemId, Code, Name, CreatedBy) VALUES (@ItemId, @Code, @Code, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { item.ItemId, Code = code });
        return (variant, item.Base);
    }

    private async Task<int> NewSupplier(bool confirmationRequired = false, bool autoEmail = true, string? email = "comenzi@furnizor.test")
    {
        var code = Unique("F");
        var id = await Query<int>("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
            VALUES (@Code, @Code, 1, @Code, 0, 1, 1, N'Str. Test 1', N'Ploiești', N'PH', 'RO', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Code = code });
        await Query<int>("""
            INSERT INTO purch.SupplierTerms (CompanyId, PartnerId, CurrencyCode, LeadTimeDays, OrderEmail, ConfirmationRequired, AutoEmailSupplier, CreatedBy)
            VALUES (@CompanyId, @Id, 'RON', 0, @Email, @Confirmation, @Auto, 1);
            SELECT 1;
            """, new { Database.CompanyId, Id = id, Email = email, Confirmation = confirmationRequired ? 1 : 0, Auto = autoEmail ? 1 : 0 });
        return id;
    }

    private static OrderLineInput Line(int variant, int uom, decimal qty, decimal price, IReadOnlyList<OrderScheduleInput>? schedules = null) =>
        new(variant, uom, qty, price, null, null, null, null, null, schedules);

    /// <summary>O comanda trimisa: ciorna, aprobata de seful de achizitii si trimisa (fara confirmare ceruta ajunge „Confirmata”, altfel „Trimisa”).</summary>
    private async Task<long> SentOrder(int supplier, params OrderLineInput[] lines)
    {
        var saved = await Send(new SavePurchaseOrder(null, supplier, Today, null, FakeWarehouseLookup.Add(Database.CompanyId), null, null, null, null, null, null, null, null, null, null,
            null, null, lines, null), Database.BuyerId);
        await Send(new SubmitPurchaseOrder(saved.Id), Database.BuyerId);
        await Send(new DecidePurchaseApproval("PurchaseOrder", saved.Id, ApprovalDecision.Approved, null), Database.ChiefBuyerId);
        await Send(new SendPurchaseOrder(saved.Id), Database.BuyerId);
        return saved.Id;
    }

    private async Task<PurchaseOrderDetail> Get(long id) => await Send(new GetPurchaseOrder(id));

    private async Task<int> Mails(long id, string? subjectLike = null) =>
        await Query<int>("SELECT COUNT(*) FROM core.EmailMessage WHERE EntityType = 'Purchasing.PurchaseOrder' AND EntityId = @id AND (@like IS NULL OR Subject LIKE @like)",
            new { id, like = subjectLike });

    private async Task<int> Events(string type, long id) =>
        await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE @type AND Payload LIKE @like", new { type = "%" + type, like = $"%\"orderId\":{id},%" });

    private async Task<IReadOnlyList<PurchaseSupplyRow>> Supply(int variant)
    {
        IReadOnlyList<PurchaseSupplyRow> rows = [];
        await InTransaction(async services => rows = await services.GetRequiredService<IPurchaseOrderSupply>().GetOpenSupplyAsync(Database.CompanyId, [variant], null, Ct));
        return rows;
    }

    private Task AddLink(long orderId, long lineId, string group, decimal qtyBase, byte state = 2) =>
        Query<int>("""
            INSERT INTO core.DocumentLink (CompanyId, SourceModule, SourceDocumentType, SourceDocumentId, SourceLineId, DestModule, DestDocumentType, DestDocumentId, TransactionTypeId,
                ConsumptionGroup, Qty, State, CreatedBy)
            SELECT @CompanyId, 'purch', 'Purchasing.PurchaseOrder', @orderId, @lineId, 'purch', 'Purchasing.GoodsReceipt', 1, o.TransactionTypeId, @group, @qtyBase, @state, 1
            FROM purch.PurchaseOrder AS o WHERE o.Id = @orderId;
            SELECT 1;
            """, new { Database.CompanyId, orderId, lineId, group, qtyBase, state });

    private static RevisePurchaseOrder Revision(PurchaseOrderDetail order, string reason, Func<PurchaseOrderLineDto, OrderLineInput, OrderLineInput>? change = null, DateOnly? requested = null) =>
        new(order.Header.Id, reason, requested, null, null, null, null, null, null, null, null,
            [.. order.Lines.Select(l =>
            {
                var input = new OrderLineInput(l.ItemVariantId, l.UomId, l.Qty, l.UnitPrice, l.DiscountPct, l.PriceReason, l.VatRateId, l.CostCenterId, l.ProjectId,
                    [.. l.Schedules.Select(s => new OrderScheduleInput(s.Seq, s.RequestedDate, s.Qty))], l.LineNumber);
                return change is null ? input : change(l, input);
            })], order.Header.RowVersion);

    [Fact]
    [Trait("Criteriu", "02.04-A3-A5")]
    public async Task A_confirmation_with_a_smaller_quantity_and_a_later_date_must_be_decided_and_the_closed_rest_leaves_the_projected_supply()
    {
        var (variant, uom) = await NewVariant();
        var (other, otherUom) = await NewVariant();
        var supplier = await NewSupplier(confirmationRequired: true);
        var id = await SentOrder(supplier, Line(variant, uom, 9852m, 1.16m), Line(other, otherUom, 2952m, 1.99m));
        var order = await Get(id);
        Assert.Equal(PurchaseOrderStatus.Sent, order.Header.Status);
        var first = order.Lines[0];
        var second = order.Lines[1];
        var later = Today.AddDays(2);

        ConfirmLineInput FirstLine(QuantityDecision? qty, DifferenceDecision? date) => new(first.Id, null, null,
            [new ConfirmScheduleInput(first.Schedules[0].Id, 9600m, later, qty, null, date)]);
        var plain = new ConfirmLineInput(second.Id, null, null, [new ConfirmScheduleInput(second.Schedules[0].Id, 2952m, Today, null, null, null)]);

        // Fara decizie pe diferenta (cantitate mai mica si data mai tarzie): 53211, si nu se scrie nimic.
        Assert.Equal("PURCH_ORDER_DIFFERENCES_PENDING", (await Refused(() => Send(new RecordOrderConfirmation(id, "CONF-1", 1, [FirstLine(null, null), plain]), Database.BuyerId))).Code);
        Assert.Equal("PURCH_ORDER_DIFFERENCES_PENDING", (await Refused(() => Send(new RecordOrderConfirmation(id, "CONF-1", 1, [FirstLine(QuantityDecision.CloseRest, null), plain]), Database.BuyerId))).Code);
        Assert.Equal(PurchaseOrderStatus.Sent, (await Get(id)).Header.Status);
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM purch.PurchaseOrderConfirmation WHERE OrderId = @id", new { id }));

        // Cu restul inchis si data acceptata: „Confirmata”, proiectatul vede 9.600 la data confirmata, iar cele 252 de bucati nu mai apar nicaieri.
        var confirmed = await Send(new RecordOrderConfirmation(id, "CONF-1", 1, [FirstLine(QuantityDecision.CloseRest, DifferenceDecision.Accept), plain]), Database.BuyerId);
        Assert.Equal(PurchaseOrderStatus.Confirmed, confirmed.Status);
        var rows = await Supply(variant);
        Assert.Equal((9600m, later, true), (Assert.Single(rows).OpenQtyBase, rows[0].ExpectedDate, rows[0].IsConfirmed));
        Assert.Equal(2952m, Assert.Single(await Supply(other)).OpenQtyBase);
        var after = await Get(id);
        Assert.Equal((OrderLineConfirmation.AcceptedWithDifferences, 252m), (after.Lines[0].ConfirmationState, after.Lines[0].ClosedQty));
        Assert.Equal(OrderLineConfirmation.AsOrdered, after.Lines[1].ConfirmationState);
        Assert.Equal("CONF-1", after.Header.SupplierConfirmationRef);
        Assert.Equal(2, await Query<int>("SELECT COUNT(*) FROM purch.PurchaseOrderConfirmation WHERE OrderId = @id", new { id }));
        Assert.Equal(1, await Events("ComandaFurnizorConfirmata", id));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.DocumentStatusLog WHERE DocumentType = 'Purchasing.PurchaseOrder' AND DocumentId = @id AND FromStatus = 6 AND ToStatus = 3", new { id }));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A3-A5")]
    public async Task A_smaller_quantity_can_stay_as_backlog_and_a_contested_date_leaves_the_delivery_unconfirmed()
    {
        var (variant, uom) = await NewVariant();
        var supplier = await NewSupplier(confirmationRequired: true);
        var id = await SentOrder(supplier, Line(variant, uom, 1000m, 2m));
        var line = (await Get(id)).Lines[0];

        var backlogDate = Today.AddDays(9);
        await Send(new RecordOrderConfirmation(id, null, 1, [new ConfirmLineInput(line.Id, null, null,
            [new ConfirmScheduleInput(line.Schedules[0].Id, 600m, null, QuantityDecision.KeepAsBacklog, backlogDate, null)])]), Database.BuyerId);
        var order = await Get(id);
        Assert.Equal(new[] { 600m, 400m }, order.Lines[0].Schedules.Select(s => s.Qty));
        Assert.Equal(new decimal?[] { 600m, 400m }, order.Lines[0].Schedules.Select(s => s.ConfirmedQty));
        Assert.Equal(new DateOnly?[] { Today, backlogDate }, order.Lines[0].Schedules.Select(s => s.ConfirmedDate));
        Assert.Equal(1000m, order.Lines[0].Schedules.Sum(s => s.Qty));
        Assert.Equal(new[] { 600m, 400m }, (await Supply(variant)).Select(r => r.OpenQtyBase));

        // Data contestata: livrarea ramane neconfirmata (apare ca „neconfirmat” la data ceruta) si linia ramane „cu diferente de decis”.
        var second = await SentOrder(supplier, Line(variant, uom, 50m, 2m));
        var l2 = (await Get(second)).Lines[0];
        await Send(new RecordOrderConfirmation(second, null, 1, [new ConfirmLineInput(l2.Id, null, null,
            [new ConfirmScheduleInput(l2.Schedules[0].Id, 50m, Today.AddDays(5), null, null, DifferenceDecision.Contest)])]), Database.BuyerId);
        var contested = (await Get(second)).Lines[0];
        Assert.Equal((OrderLineConfirmation.DifferencesPending, (decimal?)null, (DateOnly?)null), (contested.ConfirmationState, contested.Schedules[0].ConfirmedQty, contested.Schedules[0].ConfirmedDate));
        Assert.Contains(await Supply(variant), r => r.PurchaseOrderId == second && !r.IsConfirmed && r.OpenQtyBase == 50m && r.ExpectedDate == Today);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A3-A5")]
    public async Task A_price_within_tolerance_is_accepted_and_one_over_it_needs_a_decision_and_goes_through_a_revision()
    {
        var (variant, uom) = await NewVariant();
        var supplier = await NewSupplier(confirmationRequired: true);
        var id = await SentOrder(supplier, Line(variant, uom, 10m, 100m));
        var line = (await Get(id)).Lines[0];

        // 100,20 e in toleranta (0,2% din 100): acceptat direct, pretul comenzii nu se schimba.
        await Send(new RecordOrderConfirmation(id, null, 1, [new ConfirmLineInput(line.Id, 100.20m, null, [new ConfirmScheduleInput(line.Schedules[0].Id, 10m, null, null, null, null)])]), Database.BuyerId);
        var accepted = (await Get(id)).Lines[0];
        Assert.Equal((100m, 100.20m, OrderLineConfirmation.AcceptedWithDifferences), (accepted.UnitPrice, accepted.ConfirmedUnitPrice, accepted.ConfirmationState));

        // Verificarea din formular spune acelasi lucru ca procedura.
        var checks = await Send(new PreviewOrderConfirmation(id, [new ConfirmedPriceLine(line.Id, 100.20m)]), Database.BuyerId);
        Assert.Equal(new ConfirmedPriceCheck(line.Id, 100.20m, false), Assert.Single(checks));
        Assert.True(Assert.Single(await Send(new PreviewOrderConfirmation(id, [new ConfirmedPriceLine(line.Id, 110m)]), Database.BuyerId)).NeedsDecision);

        // 110 e peste toleranta: fara decizie 53211; contestat ramane pretul comenzii; acceptat creeaza o revizie cu pretul nou.
        var over = new ConfirmLineInput(line.Id, 110m, null, null);
        Assert.Equal("PURCH_ORDER_DIFFERENCES_PENDING", (await Refused(() => Send(new RecordOrderConfirmation(id, null, 1, [over]), Database.BuyerId))).Code);
        await Send(new RecordOrderConfirmation(id, null, 1, [over with { PriceDecision = DifferenceDecision.Contest }]), Database.BuyerId);
        var contested = await Get(id);
        Assert.Equal((100m, OrderLineConfirmation.DifferencesPending, (short)0), (contested.Lines[0].UnitPrice, contested.Lines[0].ConfirmationState, contested.Header.Revision));

        var revised = await Send(new RecordOrderConfirmation(id, null, 1, [over with { PriceDecision = DifferenceDecision.Accept }]), Database.BuyerId);
        Assert.True(revised.Revised);
        var order = await Get(id);
        Assert.Equal((110m, 110m, (short)1), (order.Lines[0].UnitPrice, order.Lines[0].ConfirmedUnitPrice, order.Header.Revision));
        Assert.Equal(1100m, order.Header.NetAmount);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A3-A6")]
    public async Task A_revision_without_a_value_increase_is_sent_at_once_and_one_over_the_approved_value_waits_for_reapproval()
    {
        var (variant, uom) = await NewVariant();
        var supplier = await NewSupplier();
        var id = await SentOrder(supplier, Line(variant, uom, 4800m, 1.18m));
        var order = await Get(id);
        Assert.Equal((PurchaseOrderStatus.Confirmed, 5664m, 5664m), (order.Header.Status, order.Header.NetAmountRon, order.Header.ApprovedNetAmountRon));

        // Revizia 1: data mutata, fara reaprobare; pleaca imediat, cu PDF-ul „Revizia 1”. Adresa goala inseamna lipsa: emailul merge la adresa din conditii.
        var moved = Today.AddDays(2);
        var first = await Send(Revision(order, "La cererea furnizorului", (l, i) => i with { Schedules = [new OrderScheduleInput(1, moved, 4800m)] }) with { SupplierEmail = " " }, Database.BuyerId);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM purch.PurchaseOrder WHERE Id = @id AND SupplierEmail IS NULL", new { id }));
        Assert.Equal((false, (short)1, PurchaseOrderStatus.Confirmed), (first.NeedsApproval, first.Revision, first.Status));
        Assert.Equal(1, await Mails(id, "%Revizia 1%"));
        Assert.Equal(1, await Events("ComandaFurnizorModificata", id));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM purch.PurchaseOrderRevision WHERE OrderId = @id AND Revision = 0 AND SentAt IS NOT NULL AND RequiredReapproval = 0", new { id }));
        var revised = await Get(id);
        Assert.Equal(moved, revised.Lines[0].Schedules[0].ConfirmedDate);   // fara confirmare ceruta, ramane confirmata la data noua

        // Revizia 2: cantitatea creste la 5.760 (6.796,80 lei, peste valoarea aprobata); comanda revine „De aprobat”, furnizorul nu primeste nimic.
        var second = await Send(Revision(revised, "Mai multă marfă", (l, i) => i with { Qty = 5760m, Schedules = [new OrderScheduleInput(1, moved, 5760m)] }), Database.BuyerId);
        Assert.Equal((true, (short)2, PurchaseOrderStatus.PendingApproval, 5664m, 6796.80m), (second.NeedsApproval, second.Revision, second.Status, second.NetAmountRonBefore, second.NetAmountRonAfter));
        Assert.Equal(0, await Mails(id, "%Revizia 2%"));
        Assert.Equal("PURCH_ORDER_REAPPROVAL_PENDING", (await Refused(() => Send(new SendPurchaseOrder(id), Database.BuyerId))).Code);
        var pending = await Get(id);
        Assert.Equal("PURCH_ORDER_REAPPROVAL_PENDING", (await Refused(() => Send(Revision(pending, "Din nou"), Database.BuyerId))).Code);
        Assert.Contains(await Send(new GetPendingApprovals(), Database.ChiefBuyerId), p => p.DocumentId == id);

        // Aprobarea o retrimite: starea de dinainte, valoarea aprobata noua, emailul „Revizia 2” si jurnalul cu data trimiterii.
        var approved = await Send(new DecidePurchaseApproval("PurchaseOrder", id, ApprovalDecision.Approved, null), Database.ChiefBuyerId);
        Assert.Equal((PurchaseOrderStatus.Confirmed, true), (approved.Status, approved.RevisionApproved));
        Assert.Equal(1, await Mails(id, "%Revizia 2%"));
        Assert.Equal(2, await Events("ComandaFurnizorModificata", id));
        var final = await Get(id);
        Assert.Equal((6796.80m, 5760m), (final.Header.ApprovedNetAmountRon, final.Lines[0].Qty));
        Assert.Equal(new bool[] { true, true }, (await Send(new GetPurchaseOrderRevisions(id))).Select(r => r.SentAt is not null));
        Assert.Contains("\"Qty\":4800", await Send(new GetPurchaseOrderRevisionSnapshot(id, 0)));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A7-A6")]
    public async Task The_manual_price_approved_and_a_revision_after_the_supplier_confirmation_are_written_in_the_exception_log()
    {
        const string log = "SELECT ExceptionCode, DocLineId, RequestedBy, ApprovedBy, AmountRon, Reason FROM purch.ExceptionLog WHERE DocType = 'Purchasing.PurchaseOrder' AND DocId = @id ORDER BY Id";
        var (variant, uom) = await NewVariant();

        // Fără confirmare cerută: prețul manual (fără listă) e aprobat de șeful achizițiilor; revizia după trimitere nu e o excepție.
        var plain = await SentOrder(await NewSupplier(), Line(variant, uom, 100m, 2m));
        var plainOrder = await Get(plain);
        var price = Assert.Single(await QueryList<(string Code, long? LineId, int RequestedBy, int ApprovedBy, decimal? AmountRon, string Reason)>(log, new { id = plain }));
        Assert.Equal((PurchaseExceptionCodes.OrderPriceOverride, (long?)plainOrder.Lines[0].Id, Database.BuyerId, Database.ChiefBuyerId, (decimal?)200m, "Preț introdus manual"),
            price);
        await Send(Revision(plainOrder, "Data mutată", (l, i) => i with { Schedules = [new OrderScheduleInput(1, Today.AddDays(3), 100m)] }), Database.BuyerId);
        Assert.Single(await QueryList<(string Code, long? LineId, int RequestedBy, int ApprovedBy, decimal? AmountRon, string Reason)>(log, new { id = plain }));

        // Cu confirmarea furnizorului înregistrată, revizia trimisă direct e o excepție aprobată de cel care revizuiește, cu motivul ei.
        var id = await SentOrder(await NewSupplier(confirmationRequired: true), Line(variant, uom, 100m, 2m));
        var line = (await Get(id)).Lines[0];
        await Send(new RecordOrderConfirmation(id, "CONF-9", 1, [new ConfirmLineInput(line.Id, null, null,
            [new ConfirmScheduleInput(line.Schedules[0].Id, 100m, Today, null, null, null)])]), Database.BuyerId);
        await Send(Revision(await Get(id), "Furnizorul cere altă dată", (l, i) => i with { Schedules = [new OrderScheduleInput(1, Today.AddDays(4), 100m)] }), Database.BuyerId);
        var rows = await QueryList<(string Code, long? LineId, int RequestedBy, int ApprovedBy, decimal? AmountRon, string Reason)>(log, new { id });
        Assert.Equal(2, rows.Count);
        Assert.Equal((PurchaseExceptionCodes.OrderRevisedAfterConfirmation, (long?)null, Database.BuyerId, Database.BuyerId, (decimal?)0m, "Furnizorul cere altă dată"), rows[1]);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A3-A6")]
    public async Task A_rejected_revision_restores_the_previous_version_and_a_tolerance_lets_small_increases_through()
    {
        var (variant, uom) = await NewVariant();
        var supplier = await NewSupplier();
        var id = await SentOrder(supplier, Line(variant, uom, 100m, 10m));
        var original = await Get(id);

        await Send(Revision(original, "Mai mult", (l, i) => i with { Qty = 150m, Schedules = null }), Database.BuyerId);
        Assert.Equal(PurchaseOrderStatus.PendingApproval, (await Get(id)).Header.Status);
        await Send(new DecidePurchaseApproval("PurchaseOrder", id, ApprovalDecision.Returned, "Nu e nevoie"), Database.ChiefBuyerId);
        var restored = await Get(id);
        Assert.Equal((PurchaseOrderStatus.Confirmed, 100m, 1000m, 1000m), (restored.Header.Status, restored.Lines[0].Qty, restored.Header.NetAmount, restored.Header.ApprovedNetAmountRon));
        Assert.Equal(100m, restored.Lines[0].Schedules.Sum(s => s.Qty));
        Assert.Equal(100m, Assert.Single(await Supply(variant)).OpenQtyBase);
        Assert.Equal(0, await Mails(id, "%Revizia%"));

        // Cu toleranta de 10% a firmei, o crestere de 5% nu cere reaprobare.
        await Query<int>("UPDATE purch.PurchaseSettings SET OrderReapprovalTolerancePct = 10 WHERE CompanyId = @CompanyId; SELECT 1", new { Database.CompanyId });
        try
        {
            var small = await Send(Revision(restored, "Puțin mai mult", (l, i) => i with { Qty = 105m, Schedules = null }), Database.BuyerId);
            Assert.False(small.NeedsApproval);
            Assert.Equal(1, await Mails(id, "%Revizia%"));
        }
        finally
        {
            await Query<int>("UPDATE purch.PurchaseSettings SET OrderReapprovalTolerancePct = 0 WHERE CompanyId = @CompanyId; SELECT 1", new { Database.CompanyId });
        }
    }

    [Fact]
    public async Task A_company_without_settings_uses_the_default_price_tolerances_everywhere()
    {
        // R103: fara rand in purch.PurchaseSettings, salvarea, revizia si confirmarea iau aceleasi tolerante implicite (0,5% si 10 lei) ca setarile si previzualizarea.
        var (variant, uom) = await NewVariant();
        var supplier = await NewSupplier();
        var list = await Send(new SaveSupplierPriceList(null, supplier, Unique("L"), "Lista", "RON", false, Today.AddDays(-30), null, null, null,
            [new PriceLineInput(variant, uom, 0, 100m, 0m, null, null)], null));
        await Send(new ActivateSupplierPriceList(list.Id));
        await Query<int>("DELETE FROM purch.PurchaseSettings WHERE CompanyId = @CompanyId; SELECT 1", new { Database.CompanyId });
        try
        {
            // Salvarea: 0,4% peste lista trece fara motiv, 0,6% nu (53204).
            var id = await SentOrder(supplier, Line(variant, uom, 1000m, 100.40m), Line(variant, uom, 5m, 100m));
            Assert.Equal("PURCH_ORDER_PRICE_REASON_REQUIRED", (await Refused(() => SentOrder(supplier, Line(variant, uom, 1m, 100.60m)))).Code);

            // Confirmarea: sub 0,5% la linia mare si sub 10 lei la linia mica nu cere decizie, ca in previzualizare; peste ambele, da (53211).
            var lines = (await Get(id)).Lines;
            Assert.All(await Send(new PreviewOrderConfirmation(id, [new ConfirmedPriceLine(lines[0].Id, 100.80m), new ConfirmedPriceLine(lines[1].Id, 101m)]), Database.BuyerId),
                c => Assert.False(c.NeedsDecision));
            await Send(new RecordOrderConfirmation(id, null, 1, [new ConfirmLineInput(lines[0].Id, 100.80m, null, null), new ConfirmLineInput(lines[1].Id, 101m, null, null)]),
                Database.BuyerId);
            Assert.Equal("PURCH_ORDER_DIFFERENCES_PENDING", (await Refused(() =>
                Send(new RecordOrderConfirmation(id, null, 1, [new ConfirmLineInput(lines[0].Id, 102m, null, null)]), Database.BuyerId))).Code);

            // Revizia: aceeasi toleranta ca la salvare.
            var order = await Get(id);
            Assert.Equal("PURCH_ORDER_PRICE_REASON_REQUIRED", (await Refused(() =>
                Send(Revision(order, "Preț nou", (l, i) => i with { UnitPrice = 100.60m }), Database.BuyerId))).Code);
            await Send(Revision(order, "Preț nou", (l, i) => i with { UnitPrice = 100.45m }), Database.BuyerId);
            Assert.All((await Get(id)).Lines, l => Assert.Equal(100.45m, l.UnitPrice));
        }
        finally
        {
            await Query<int>("INSERT INTO purch.PurchaseSettings (CompanyId, OrderApprovalRulesSeeded, RequestApprovalRulesSeeded, CreatedBy) VALUES (@CompanyId, 1, 1, 1); SELECT 1",
                new { Database.CompanyId });
        }
    }

    [Fact]
    [Trait("Criteriu", "02.04-A3-A7")]
    public async Task A_line_cannot_drop_below_what_was_taken_downstream_and_an_order_with_documents_cannot_be_cancelled()
    {
        var (variant, uom) = await NewVariant();
        var supplier = await NewSupplier();
        var id = await SentOrder(supplier, Line(variant, uom, 100m, 5m));
        var order = await Get(id);
        await AddLink(id, order.Lines[0].Id, "RECEIVE", 50m);

        Assert.Equal("PURCH_ORDER_QTY_BELOW_LINKED", (await Refused(() => Send(Revision(order, "Mai puțin", (l, i) => i with { Qty = 40m, Schedules = null }), Database.BuyerId))).Code);
        var (otherVariant, otherUom) = await NewVariant();
        Assert.Equal("PURCH_ORDER_QTY_BELOW_LINKED", (await Refused(() => Send(Revision(order, "Alt articol", (l, i) => i with { ItemVariantId = otherVariant, UomId = otherUom }),
            Database.BuyerId))).Code);
        Assert.Equal("PURCH_ORDER_CANCEL_NOT_ALLOWED", (await Refused(() => Send(new CancelPurchaseOrder(id, "Greșeală"), Database.BuyerId))).Code);
        Assert.Equal(PurchaseOrderStatus.Confirmed, (await Get(id)).Header.Status);

        // Fara nimic preluat, comanda trimisa se anuleaza: furnizorul primeste emailul, iar „de primit” si evenimentul reflecta anularea.
        var free = await SentOrder(supplier, Line(variant, uom, 10m, 5m));
        var cancelled = await Send(new CancelPurchaseOrder(free, "Nu mai e necesară"), Database.BuyerId);
        Assert.Equal((PurchaseOrderStatus.Cancelled, true), (cancelled.Status, cancelled.WasSent));
        Assert.Equal(1, await Mails(free, "%anulată%"));
        Assert.Equal(1, await Events("ComandaFurnizorInchisa", free));
        Assert.DoesNotContain(await Supply(variant), r => r.PurchaseOrderId == free);
        Assert.Equal("Nu mai e necesară", (await Get(free)).Header.CancelReason);
        Assert.Equal("PURCH_ORDER_NOT_EDITABLE", (await Refused(() => Send(new CancelPurchaseOrder(free, "Din nou"), Database.BuyerId))).Code);

        // Anularea unei ciorne e libera si nu scrie email.
        var draft = (await Send(new SavePurchaseOrder(null, supplier, Today, null, FakeWarehouseLookup.Add(Database.CompanyId), null, null, null, null, null, null, null, null, null, null,
            null, null, [Line(variant, uom, 1m, 5m)], null), Database.BuyerId)).Id;
        Assert.Equal(PurchaseOrderStatus.Cancelled, (await Send(new CancelPurchaseOrder(draft, "Renunț"), Database.BuyerId)).Status);
        Assert.Equal(0, await Mails(draft));
    }

    [Fact]
    public async Task Closing_the_rest_removes_it_from_the_supply_and_closes_the_order_and_reopening_brings_it_back()
    {
        var (variant, uom) = await NewVariant();
        var supplier = await NewSupplier();
        var id = await SentOrder(supplier, Line(variant, uom, 100m, 2m));
        var line = (await Get(id)).Lines[0];
        await AddLink(id, line.Id, "RECEIVE", 70m);

        var closed = await Send(new ClosePurchaseOrderLine(id, line.Id, "Furnizorul nu mai livrează"), Database.BuyerId);
        Assert.Equal((PurchaseOrderStatus.Confirmed, PurchaseOrderStatus.Closed), (closed.OldStatus, closed.NewStatus));
        var order = await Get(id);
        Assert.Equal((PurchaseOrderStatus.Closed, true, 30m, 70m), (order.Header.Status, order.Lines[0].IsClosed, order.Lines[0].ClosedQty, order.Lines[0].ReceivedQty));
        Assert.Empty(await Supply(variant));
        Assert.Equal(1, await Events("ComandaFurnizorInchisa", id));
        Assert.Equal("PURCH_ORDER_NOT_EDITABLE", (await Refused(() => Send(new ClosePurchaseOrderLine(id, line.Id, "Din nou"), Database.BuyerId))).Code);

        var reopened = await Send(new ReopenPurchaseOrderLine(id, line.Id), Database.BuyerId);
        Assert.Equal(PurchaseOrderStatus.Confirmed, reopened.NewStatus);
        Assert.Equal(30m, Assert.Single(await Supply(variant)).OpenQtyBase);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A3-A9")]
    public async Task The_daily_follow_up_sends_one_reminder_per_order_and_day_and_none_to_suppliers_that_opted_out()
    {
        var (variant, uom) = await NewVariant();
        var unconfirmed = await NewSupplier(confirmationRequired: true);
        var silent = await NewSupplier(confirmationRequired: true, autoEmail: false);
        var late = await NewSupplier();
        var waiting = await SentOrder(unconfirmed, Line(variant, uom, 10m, 5m));
        var muted = await SentOrder(silent, Line(variant, uom, 10m, 5m));
        var overdue = await SentOrder(late, Line(variant, uom, 10m, 5m));
        await Query<int>("UPDATE purch.PurchaseOrder SET SentAt = DATEADD(DAY, -7, SentAt) WHERE Id IN (@waiting, @muted); SELECT 1", new { waiting, muted });
        await Query<int>("""
            UPDATE s SET RequestedDate = DATEADD(DAY, -3, RequestedDate), ConfirmedDate = DATEADD(DAY, -3, ConfirmedDate)
            FROM purch.PurchaseOrderSchedule AS s JOIN purch.PurchaseOrderLine AS l ON l.Id = s.LineId WHERE l.OrderId = @overdue;
            SELECT 1;
            """, new { overdue });
        var mailsBefore = await Query<int>("SELECT COUNT(*) FROM core.EmailMessage");

        var first = await Send(new RunPurchaseOrderFollowUp(Today));
        Assert.Equal(3, first.Reminders);
        Assert.Equal(2, first.EmailsSent);   // fara cel catre furnizorul cu AutoEmailSupplier = 0
        Assert.Equal(1, await Mails(waiting, "Reamintire%"));
        Assert.Equal(0, await Mails(muted, "Reamintire%"));
        Assert.Equal(1, await Mails(overdue, "Livrare întârziată%"));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM purch.PurchaseOrderReminder WHERE OrderId = @muted AND Kind = 1 AND SentToSupplier = 0", new { muted }));
        Assert.Contains("așteptat la", await Query<string>("SELECT Body FROM core.EmailMessage WHERE EntityType = 'Purchasing.PurchaseOrder' AND EntityId = @overdue AND Subject LIKE N'Livrare%'", new { overdue }));

        // O a doua rulare in aceeasi zi (de exemplu dupa o repornire) nu mai trimite nimic.
        var second = await Send(new RunPurchaseOrderFollowUp(Today));
        Assert.Equal((0, 0), (second.Reminders, second.EmailsSent));
        Assert.Equal(mailsBefore + 2, await Query<int>("SELECT COUNT(*) FROM core.EmailMessage"));

        // O comanda confirmata nu mai primeste reamintire de confirmare.
        var line = (await Get(waiting)).Lines[0];
        await Send(new RecordOrderConfirmation(waiting, null, 1, [new ConfirmLineInput(line.Id, null, null, [new ConfirmScheduleInput(line.Schedules[0].Id, 10m, Today, null, null, null)])]), Database.BuyerId);
        await Send(new RunPurchaseOrderFollowUp(Today.AddDays(1)));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM purch.PurchaseOrderReminder WHERE OrderId = @waiting AND Kind = 1 AND ReminderDate = @day", new { waiting, day = Today.AddDays(1).ToDateTime(TimeOnly.MinValue) }));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM purch.PurchaseOrderReminder WHERE OrderId = @muted AND Kind = 1 AND ReminderDate = @day", new { muted, day = Today.AddDays(1).ToDateTime(TimeOnly.MinValue) }));
    }

    [Fact]
    public async Task Confirming_or_revising_in_the_wrong_state_is_refused_and_business_days_skip_weekends()
    {
        var (variant, uom) = await NewVariant();
        var supplier = await NewSupplier();
        var draft = (await Send(new SavePurchaseOrder(null, supplier, Today, null, FakeWarehouseLookup.Add(Database.CompanyId), null, null, null, null, null, null, null, null, null, null,
            null, null, [Line(variant, uom, 1m, 5m)], null), Database.BuyerId)).Id;
        var order = await Get(draft);
        Assert.Equal("PURCH_ORDER_NOT_EDITABLE", (await Refused(() => Send(Revision(order, "Test"), Database.BuyerId))).Code);
        Assert.Equal("PURCH_ORDER_NOT_EDITABLE", (await Refused(() => Send(new RecordOrderConfirmation(draft, null, 1,
            [new ConfirmLineInput(order.Lines[0].Id, 5m, null, null)]), Database.BuyerId))).Code);

        // Vineri 2026-12-04 → luni 2026-12-07 = 1 zi lucratoare; marti → vineri = 3; saptamana intreaga = 5.
        Assert.Equal(1, await Query<int>("SELECT purch.fn_BusinessDays('2026-12-04', '2026-12-07')"));
        Assert.Equal(3, await Query<int>("SELECT purch.fn_BusinessDays('2026-12-01', '2026-12-04')"));
        Assert.Equal(5, await Query<int>("SELECT purch.fn_BusinessDays('2026-12-07', '2026-12-14')"));
        Assert.Equal(0, await Query<int>("SELECT purch.fn_BusinessDays('2026-12-05', '2026-12-06')"));
    }

    private async Task<IReadOnlyList<PurchaseCommitmentRow>> Commitments(long orderId)
    {
        IReadOnlyList<PurchaseCommitmentRow> rows = [];
        await InTransaction(async services => rows = await services.GetRequiredService<IPurchaseCommitments>()
            .GetOpenAsync(Database.CompanyId, Today, Today.AddDays(400), Ct));
        return [.. rows.Where(r => r.OrderId == orderId)];
    }

    [Fact]
    [Trait("Criteriu", "02.04-A3-A11")]
    public async Task Commitments_return_the_uninvoiced_amount_with_vat_at_delivery_plus_payment_term_and_vanish_once_invoiced()
    {
        var (variant, uom) = await NewVariant();
        var schedules = new[] { new OrderScheduleInput(1, Today.AddDays(5), 60m), new OrderScheduleInput(2, Today.AddDays(10), 40m) };
        var id = await SentOrder(await NewSupplier(), Line(variant, uom, 100m, 2m, schedules: schedules));
        var order = await Get(id);
        var term = order.Header.PaymentTermDays;
        var total = order.Header.TotalAmount;
        Assert.True(total > order.Header.NetAmount);

        // Comanda confirmata si nefacturata: cate un rand pe livrare, cu TVA, la data livrarii + termenul de plata.
        var rows = await Commitments(id);
        Assert.Equal([Today.AddDays(5 + term), Today.AddDays(10 + term)], rows.Select(r => r.ExpectedPaymentDate));
        Assert.Equal([Math.Round(total * 0.6m, 2), Math.Round(total * 0.4m, 2)], rows.Select(r => r.AmountWithVat));
        Assert.All(rows, r => Assert.True(r.IsConfirmed && !r.IsAdvance && r.CurrencyCode == "RON" && r.AmountWithVatRon == r.AmountWithVat));

        // Factura acopera intai livrarea cea mai apropiata: ramane 30% din valoare.
        var line = order.Lines[0];
        await AddLink(id, line.Id, "INVOICE", 70m);
        Assert.Equal(Math.Round(total * 0.3m, 2), Assert.Single(await Commitments(id)).AmountWithVat);

        // O legatura in ciorna (stare 1) nu conteaza; restul facturat sau inchis face angajamentul sa dispara.
        await AddLink(id, line.Id, "INVOICE", 30m, state: 1);
        Assert.Single(await Commitments(id));
        await AddLink(id, line.Id, "INVOICE", 30m);
        Assert.Empty(await Commitments(id));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A3-A11")]
    public async Task Commitments_split_the_advance_at_the_order_date_and_flag_unconfirmed_orders()
    {
        var (variant, uom) = await NewVariant();
        var id = await SentOrder(await NewSupplier(confirmationRequired: true), Line(variant, uom, 10m, 10m));
        await Query<int>("UPDATE purch.PurchaseOrder SET AdvancePct = 25 WHERE Id = @id; SELECT 1", new { id });
        var total = (await Get(id)).Header.TotalAmount;

        var rows = await Commitments(id);
        Assert.Equal(2, rows.Count);
        var advance = Assert.Single(rows, r => r.IsAdvance);
        Assert.Equal((Today, Math.Round(total * 0.25m, 2)), (advance.ExpectedPaymentDate, advance.AmountWithVat));
        Assert.Equal(Math.Round(total * 0.75m, 2), Assert.Single(rows, r => !r.IsAdvance).AmountWithVat);
        Assert.All(rows, r => Assert.False(r.IsConfirmed));

        // Dupa anulare comanda nu mai angajeaza nimic.
        await Query<int>("UPDATE purch.PurchaseOrder SET [Status] = 9 WHERE Id = @id; SELECT 1", new { id });
        Assert.Empty(await Commitments(id));
    }

    [Fact]
    [Trait("Criteriu", "02.01-A10")]
    [Trait("Regula", "NET-14")]
    public async Task Commitments_round_the_amounts_with_the_rounding_mode_of_the_company()
    {
        // Avansul de 50% dintr-un total cu numar impar de bani cade la jumatatea unui ban; purch.usp_PurchaseCommitment_Open il rotunjeste cu
        // core.fn_RoundAmount si modul firmei (R112): pe modul 0 la banul par, pe cel implicit departe de zero.
        var (variant, uom) = await NewVariant();
        var id = await SentOrder(await NewSupplier(confirmationRequired: true), Line(variant, uom, 1m, 1m));
        await Query<int>("UPDATE purch.PurchaseOrder SET AdvancePct = 50 WHERE Id = @id; SELECT 1", new { id });
        var half = (await Get(id)).Header.TotalAmount / 2m;
        var (away, even) = (Math.Round(half, 2, MidpointRounding.AwayFromZero), Math.Round(half, 2, MidpointRounding.ToEven));
        Assert.NotEqual(away, even);
        var standard = await Commitments(id);
        Assert.Equal(2, standard.Count);
        Assert.All(standard, r => Assert.Equal((away, away), (r.AmountWithVat, r.AmountWithVatRon)));

        await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.ToEven);
        try
        {
            var rows = await Commitments(id);
            Assert.Equal(2, rows.Count);
            Assert.All(rows, r => Assert.Equal((even, even), (r.AmountWithVat, r.AmountWithVatRon)));
            Assert.Equal(even, PrecisionRounding.Amount(half, Erp.Testing.Sql.TestPrecision.ToEven));
        }
        finally
        {
            // Celelalte teste ale clasei lucreaza pe politica implicita.
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.AwayFromZero);
        }
    }
}
