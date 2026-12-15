using Erp.Core.Contracts;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Prices;
using Erp.Purchasing.Application.Settings;
using Erp.Purchasing.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Comanda la furnizor (02.04, A3.1) pe SQL Server real: salvarea cu valori calculate de server si livrari esalonate (A3-A8), pretul propus si cel manual,
/// aprobarea pe praguri (A3-A2), trimiterea cu emailul in outbox in aceeasi tranzactie (A3-A3), „de primit” pentru stocul proiectat (A3-A4, A1-A12).
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class PurchaseOrderIntegrationTests(PurchasingDatabase database) : PurchasingTestBase(database), IClassFixture<PurchasingDatabase>, IAsyncLifetime
{
    // Ziua din Romania, ca aplicatia (OrderDays): pe runner-ul CI (UTC), DateTime.Now ramane in urma intre 22:00 si 24:00 UTC.
    private static readonly DateOnly Today = OrderDays.Today(TimeProvider.System);

    public async ValueTask InitializeAsync()
    {
        // Seriile documentelor si regulile livrate ale firmei (activarea modulului), apoi regulile din ecranul a2-06: 0 / 50.000 / 250.000 lei.
        await InTransaction(services => services.GetRequiredService<IPurchaseSettingsStore>().EnsureAsync(Database.CompanyId, 1, Ct));
        await SetRules(Rule(1, 0, "SEF_ACHIZITII"), Rule(2, 50000, "DIRECTOR_FINANCIAR"), Rule(3, 250000, "DIRECTOR_GENERAL"));
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static string Unique(string prefix) => prefix + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

    private static async Task<ErpException> Refused(Func<Task> action) => await Assert.ThrowsAnyAsync<ErpException>(action);

    private async Task SetRules(params (byte Level, decimal Threshold, string Role)[] rules)
    {
        var roles = (await QueryList<(string Code, int Id)>("SELECT Code, Id FROM core.Role")).ToDictionary(r => r.Code, r => r.Id);
        await Send(new SavePurchaseApprovalRules(ApprovalDocumentTypes.PurchaseOrder,
            [.. rules.Select(r => new PurchaseApprovalRuleInput(r.Level, r.Threshold, 1, null, ApproverKind.Role, roles[r.Role], 1, null))]));
    }

    private static (byte Level, decimal Threshold, string Role) Rule(byte level, decimal threshold, string role) => (level, threshold, role);

    private async Task<(int VariantId, int BaseUom, int BoxUom)> NewVariant()
    {
        var code = Unique("CF");
        var item = await Query<(int ItemId, int Base, int Box)>("""
            DECLARE @Base int, @Set int;
            SELECT TOP (1) @Set = l.UomSetId, @Base = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
            DECLARE @Box int = (SELECT TOP (1) Id FROM core.UnitOfMeasure WHERE Id <> @Base AND IsActive = 1 ORDER BY Id);
            INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
            VALUES (@Code, N'Articol ' + @Code, 1, @Set, @Base, (SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] > 0 ORDER BY Id), 1, 1);
            DECLARE @ItemId int = SCOPE_IDENTITY();
            INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@ItemId, @Base, 1), (@ItemId, @Box, 12);
            SELECT @ItemId AS ItemId, @Base AS [Base], @Box AS Box;
            """, new { Code = code });
        var variant = await Query<int>("""
            INSERT INTO core.ItemVariant (ItemId, Code, Name, CreatedBy) VALUES (@ItemId, @Code, @Code, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { item.ItemId, Code = code });
        return (variant, item.Base, item.Box);
    }

    private async Task<int> NewSupplier(string? email = "comenzi@furnizor.test", bool confirmationRequired = false, string? partnerEmail = null)
    {
        var code = Unique("F");
        var id = await Query<int>("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy, Email)
            VALUES (@Code, @Code, 1, @Code, 0, 1, 1, N'Str. Test 1', N'Ploiești', N'PH', 'RO', 1, 1, @PartnerEmail);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Code = code, PartnerEmail = partnerEmail });
        await Query<int>("""
            INSERT INTO purch.SupplierTerms (CompanyId, PartnerId, CurrencyCode, LeadTimeDays, OrderEmail, ConfirmationRequired, CreatedBy)
            VALUES (@CompanyId, @Id, 'RON', 0, @Email, @ConfirmationRequired, 1);
            SELECT 1;
            """, new { Database.CompanyId, Id = id, Email = email, ConfirmationRequired = confirmationRequired ? 1 : (int?)null });
        return id;
    }

    private static OrderLineInput Line(int variant, int? uom, decimal qty, decimal? price, string? reason = null, IReadOnlyList<OrderScheduleInput>? schedules = null) =>
        new(variant, uom, qty, price, null, reason, null, null, null, schedules);

    private static SavePurchaseOrder Draft(int supplier, int? warehouse, params OrderLineInput[] lines) =>
        new(null, supplier, Today, null, warehouse, null, null, null, null, null, null, null, null, null, null, null, null, lines, null);

    private int Warehouse() => FakeWarehouseLookup.Add(Database.CompanyId);

    private async Task<long> ApprovedOrder(int supplier, int warehouse, params OrderLineInput[] lines)
    {
        var saved = await Send(Draft(supplier, warehouse, lines), Database.BuyerId);
        var submitted = await Send(new SubmitPurchaseOrder(saved.Id), Database.BuyerId);
        if (submitted.Status != PurchaseOrderStatus.Approved)
        {
            // Sub pragul nivelului 1 nu exista; cu regulile testului, nivelul 1 il aproba seful de achizitii.
            await Send(new DecidePurchaseApproval(ApprovalDocumentTypes.PurchaseOrder, saved.Id, ApprovalDecision.Approved, null), Database.ChiefBuyerId);
        }

        return saved.Id;
    }

    private async Task<PurchaseOrderDetail> Get(long id) => await Send(new GetPurchaseOrder(id));

    [Fact]
    [Trait("Criteriu", "02.04-A3-A8")]
    public async Task A_saved_order_has_server_computed_amounts_base_quantities_and_one_default_delivery_per_line()
    {
        var supplier = await NewSupplier();
        var (variant, baseUom, boxUom) = await NewVariant();

        var saved = await Send(Draft(supplier, Warehouse(), Line(variant, baseUom, 100m, 2.50m), Line(variant, boxUom, 10m, 30m)), Database.BuyerId);
        var order = await Get(saved.Id);

        Assert.Equal(PurchaseOrderStatus.Draft, order.Header.Status);
        Assert.Null(order.Header.Number);
        Assert.Equal(Database.BuyerId, order.Header.BuyerUserId);
        Assert.Equal(550m, order.Header.NetAmount);
        Assert.Equal(order.Header.NetAmount + order.Header.VatAmount, order.Header.TotalAmount);
        Assert.Equal(order.Header.NetAmount, order.Header.NetAmountRon);
        Assert.Equal(new[] { 100m, 120m }, order.Lines.Select(l => l.QtyBase));
        Assert.All(order.Lines, l => Assert.Single(l.Schedules));
        Assert.All(order.Lines, l => Assert.Equal(l.Qty, l.Schedules[0].Qty));
        Assert.Equal(new[] { OrderPriceSource.Manual, OrderPriceSource.Manual }, order.Lines.Select(l => l.PriceSource));
        Assert.DoesNotContain(saved.Warnings, w => w.Contains("preț propus", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A3-A8")]
    public async Task The_deliveries_of_a_line_must_add_up_to_its_quantity()
    {
        var supplier = await NewSupplier();
        var (variant, baseUom, _) = await NewVariant();
        var wh = Warehouse();

        var ok = await Send(Draft(supplier, wh, Line(variant, baseUom, 100m, 1m, schedules:
            [new OrderScheduleInput(1, Today.AddDays(5), 60m), new OrderScheduleInput(2, Today.AddDays(10), 40m)])), Database.BuyerId);
        Assert.Equal(2, (await Get(ok.Id)).Lines[0].Schedules.Count);

        var wrong = Draft(supplier, wh, Line(variant, baseUom, 100m, 1m, schedules:
            [new OrderScheduleInput(1, Today.AddDays(5), 60m), new OrderScheduleInput(2, Today.AddDays(10), 30m)]));
        Assert.Equal("PURCH_ORDER_SCHEDULE_MISMATCH", (await Refused(() => Send(wrong, Database.BuyerId))).Code);
    }

    [Fact]
    public async Task The_price_comes_from_the_supplier_list_and_a_manual_price_over_it_needs_a_reason()
    {
        var supplier = await NewSupplier();
        var (variant, baseUom, _) = await NewVariant();
        var list = await Send(new SaveSupplierPriceList(null, supplier, Unique("L"), "Lista", "RON", false, Today.AddDays(-30), null, null, null,
            [new PriceLineInput(variant, baseUom, 0, 10m, 0m, null, null)], null));
        await Send(new ActivateSupplierPriceList(list.Id));
        var wh = Warehouse();

        // Fara pret introdus, preluat din lista; acelasi pret ramane „Lista”.
        var proposed = await Get((await Send(Draft(supplier, wh, Line(variant, baseUom, 5m, null), Line(variant, baseUom, 5m, 10m)), Database.BuyerId)).Id);
        Assert.All(proposed.Lines, l => Assert.Equal((10m, OrderPriceSource.PriceList), (l.UnitPrice, l.PriceSource)));

        // Peste toleranta (0,5%) fara motiv: 53204; cu motiv, trece si ramane „Manual”, cu pretul propus pastrat pentru aprobator.
        Assert.Equal("PURCH_ORDER_PRICE_REASON_REQUIRED", (await Refused(() => Send(Draft(supplier, wh, Line(variant, baseUom, 5m, 11m)), Database.BuyerId))).Code);
        var manual = await Get((await Send(Draft(supplier, wh, Line(variant, baseUom, 5m, 11m, "Preț de piață la zi")), Database.BuyerId)).Id);
        Assert.Equal((OrderPriceSource.Manual, 10m, "Preț de piață la zi"), (manual.Lines[0].PriceSource, manual.Lines[0].ProposedUnitPrice, manual.Lines[0].PriceReason));

        // Mai mic decat propunerea nu cere motiv.
        await Send(Draft(supplier, wh, Line(variant, baseUom, 5m, 9m)), Database.BuyerId);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A3-3.1")]
    public async Task An_order_without_a_warehouse_gets_the_delivery_date_from_the_supplier_lead_time()
    {
        var supplier = await NewSupplier();
        await Query<int>("UPDATE purch.SupplierTerms SET LeadTimeDays = 12 WHERE PartnerId = @supplier; SELECT 1", new { supplier });
        var (variant, baseUom, _) = await NewVariant();

        var saved = await Send(Draft(supplier, null, Line(variant, baseUom, 5m, 1m)), Database.BuyerId);
        var header = (await Get(saved.Id)).Header;
        Assert.Equal(((int?)null, Today.AddDays(12), Today.AddDays(12)), (header.DeliveryWarehouseId, header.DeliveryDate, header.RequestedDate));

        // Data ceruta aleasa de utilizator nu schimba data de livrare a furnizorului.
        var withDate = await Send(Draft(supplier, null, Line(variant, baseUom, 5m, 1m)) with { RequestedDate = Today.AddDays(3) }, Database.BuyerId);
        var other = (await Get(withDate.Id)).Header;
        Assert.Equal((Today.AddDays(3), Today.AddDays(12)), (other.RequestedDate, other.DeliveryDate));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A3-4.3")]
    public async Task A_draft_order_can_be_printed_before_it_has_a_number()
    {
        var supplier = await NewSupplier();
        var (variant, baseUom, _) = await NewVariant();
        var saved = await Send(Draft(supplier, null, Line(variant, baseUom, 5m, 1m)), Database.BuyerId);

        var pdf = await Send(new GetPurchaseOrderPdf(saved.Id));
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(pdf.Content, 0, 4), StringComparison.Ordinal);
        Assert.Equal($"Comanda ciorna {saved.Id}.pdf", pdf.FileName);
        await Assert.ThrowsAnyAsync<ErpException>(() => Send(new GetPurchaseOrderPdf(long.MaxValue)));
    }

    [Fact]
    public async Task A_blocked_supplier_a_foreign_warehouse_and_a_changed_vat_rate_without_the_right_are_refused()
    {
        var supplier = await NewSupplier();
        var (variant, baseUom, _) = await NewVariant();

        Assert.Equal("PURCH_ORDER_WAREHOUSE_INVALID", (await Refused(() => Send(Draft(supplier, FakeWarehouseLookup.Add(Database.OtherCompanyId), Line(variant, baseUom, 1m, 1m))))).Code);
        Assert.Equal("PURCH_ORDER_WAREHOUSE_INVALID", (await Refused(() => Send(Draft(supplier, FakeWarehouseLookup.Add(Database.CompanyId, isBlocked: true), Line(variant, baseUom, 1m, 1m))))).Code);
        Assert.Equal("PURCH_ORDER_WAREHOUSE_INVALID", (await Refused(() => Send(Draft(supplier, 123456, Line(variant, baseUom, 1m, 1m))))).Code);

        var otherRate = await Query<int>("SELECT TOP (1) Id FROM core.VatRate WHERE Id <> (SELECT DefaultVatRateId FROM core.Item WHERE Id = (SELECT ItemId FROM core.ItemVariant WHERE Id = @variant)) ORDER BY Id",
            new { variant });
        var withVat = Draft(supplier, Warehouse(), Line(variant, baseUom, 1m, 1m) with { VatRateId = otherRate });
        Permissions.Remove(PurchasingPermissions.OrderEditVat);
        Assert.Equal("PURCH_ORDER_VAT_NOT_ALLOWED", (await Refused(() => Send(withVat))).Code);
        Permissions.Add(PurchasingPermissions.OrderEditVat);
        Assert.Equal(otherRate, (await Get((await Send(withVat)).Id)).Lines[0].VatRateId);

        await Query<int>("UPDATE purch.SupplierTerms SET IsBlocked = 1, BlockReason = N'Test' WHERE PartnerId = @supplier; SELECT 1", new { supplier });
        Assert.Equal("PURCH_SUPPLIER_BLOCKED", (await Refused(() => Send(Draft(supplier, Warehouse(), Line(variant, baseUom, 1m, 1m))))).Code);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A3-A2")]
    public async Task The_required_approval_level_follows_the_thresholds_and_the_author_never_approves()
    {
        var supplier = await NewSupplier();
        var (variant, baseUom, _) = await NewVariant();
        var wh = Warehouse();

        // 30.490,00 lei: doar nivelul 1 (seful de achizitii); numarul CF se aloca la trimiterea spre aprobare, nu la ciorna.
        var small = (await Send(Draft(supplier, wh, Line(variant, baseUom, 100m, 304.90m)), Database.BuyerId)).Id;
        Assert.Null((await Get(small)).Header.Number);
        var submitted = await Send(new SubmitPurchaseOrder(small), Database.BuyerId);
        Assert.Equal((PurchaseOrderStatus.PendingApproval, (byte)1, (byte)1), (submitted.Status, submitted.RequiredLevel, submitted.CurrentLevel));
        Assert.StartsWith("CF-", submitted.Number, StringComparison.Ordinal);
        var plan = await Send(new GetApprovalPlan(small));
        Assert.Equal((byte)1, plan.RequiredLevel);
        Assert.Equal(30490m, plan.BasisValueRon);

        // Autoarea (cea care a creat si trimis comanda) nu aproba; cine nu e aprobator al nivelului, nici el: 53103.
        Assert.Equal("PURCH_APPROVER_NOT_ALLOWED", (await Refused(() => Send(new DecidePurchaseApproval("PurchaseOrder", small, ApprovalDecision.Approved, null), Database.BuyerId))).Code);
        var accountant = await Database.CreateUser("cont", "CONTABIL_FURNIZORI");
        Assert.Equal("PURCH_APPROVER_NOT_ALLOWED", (await Refused(() => Send(new DecidePurchaseApproval("PurchaseOrder", small, ApprovalDecision.Approved, null), accountant))).Code);
        Assert.Contains(await Send(new GetPendingApprovals(), Database.ChiefBuyerId), p => p.DocumentId == small);
        Assert.DoesNotContain(await Send(new GetPendingApprovals(), Database.BuyerId), p => p.DocumentId == small);

        var approved = await Send(new DecidePurchaseApproval("PurchaseOrder", small, ApprovalDecision.Approved, "În regulă"), Database.ChiefBuyerId);
        Assert.Equal(PurchaseOrderStatus.Approved, approved.Status);
        var order = await Get(small);
        Assert.Equal(30490m, order.Header.ApprovedNetAmountRon);
        Assert.Equal((ApprovalDecision.Approved, (byte)1, "În regulă"), (order.Approvals.Single().Decision, order.Approvals.Single().Level, order.Approvals.Single().Comment));
        Assert.Equal("PURCH_APPROVAL_NOT_PENDING", (await Refused(() => Send(new DecidePurchaseApproval("PurchaseOrder", small, ApprovalDecision.Approved, null), Database.ChiefBuyerId))).Code);

        // 60.000,00 lei: nivelurile 1 si 2; nivelul 2 nu poate decide inaintea nivelului 1, iar acelasi om nu aproba doua niveluri.
        var large = (await Send(Draft(supplier, wh, Line(variant, baseUom, 100m, 600m)), Database.BuyerId)).Id;
        var largeSubmitted = await Send(new SubmitPurchaseOrder(large), Database.BuyerId);
        Assert.Equal((PurchaseOrderStatus.PendingApproval, (byte)2), (largeSubmitted.Status, largeSubmitted.RequiredLevel));
        var director = await Database.CreateUser("df", "DIRECTOR_FINANCIAR");
        var both = await Database.CreateUser("ambele", "SEF_ACHIZITII", "DIRECTOR_FINANCIAR");
        Assert.Equal("PURCH_APPROVER_NOT_ALLOWED", (await Refused(() => Send(new DecidePurchaseApproval("PurchaseOrder", large, ApprovalDecision.Approved, null), director))).Code);

        var level1 = await Send(new DecidePurchaseApproval("PurchaseOrder", large, ApprovalDecision.Approved, null), both);
        Assert.Equal((PurchaseOrderStatus.PendingApproval, (byte)2, true), (level1.Status, level1.CurrentLevel, level1.LevelDone));
        Assert.Equal("PURCH_APPROVER_NOT_ALLOWED", (await Refused(() => Send(new DecidePurchaseApproval("PurchaseOrder", large, ApprovalDecision.Approved, null), both))).Code);
        Assert.Equal(PurchaseOrderStatus.Approved, (await Send(new DecidePurchaseApproval("PurchaseOrder", large, ApprovalDecision.Approved, null), director)).Status);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A3-A2")]
    public async Task A_substitute_decides_for_the_approver_only_inside_the_period_and_the_decision_is_recorded_on_behalf()
    {
        var supplier = await NewSupplier();
        var (variant, baseUom, _) = await NewVariant();
        var wh = Warehouse();
        var substitute = await Database.CreateUser("inloc", "CONTABIL_FURNIZORI");
        var id = (await Send(Draft(supplier, wh, Line(variant, baseUom, 100m, 304.90m)), Database.BuyerId)).Id;
        await Send(new SubmitPurchaseOrder(id), Database.BuyerId);

        // Fara inlocuire, utilizatorul nu vede documentul si nu poate decide.
        Assert.DoesNotContain(await Send(new GetPendingApprovals(), substitute), p => p.DocumentId == id);
        Assert.Equal("PURCH_APPROVER_NOT_ALLOWED", (await Refused(() => Send(new DecidePurchaseApproval("PurchaseOrder", id, ApprovalDecision.Approved, null), substitute))).Code);

        // Perioada expirata: acelasi rezultat.
        const string insert = """
            INSERT INTO core.ApproverSubstitute (CompanyId, UserId, SubstituteUserId, ValidFrom, ValidTo, CreatedBy)
            VALUES (@CompanyId, @Principal, @Substitute, @From, @To, 1);
            """;
        var today = RomaniaTime.Today(TimeProvider.System);
        await QueryList<int>(insert + " SELECT 1;", new { Database.CompanyId, Principal = Database.ChiefBuyerId, Substitute = substitute, From = today.AddDays(-10).ToDateTime(TimeOnly.MinValue), To = today.AddDays(-5).ToDateTime(TimeOnly.MinValue) });
        Assert.DoesNotContain(await Send(new GetPendingApprovals(), substitute), p => p.DocumentId == id);

        // Perioada in curs: vede documentul ca inlocuitor, iar decizia ramane pe numele aprobatorului.
        await QueryList<int>(insert + " SELECT 1;", new { Database.CompanyId, Principal = Database.ChiefBuyerId, Substitute = substitute, From = today.ToDateTime(TimeOnly.MinValue), To = today.AddDays(3).ToDateTime(TimeOnly.MinValue) });
        var pending = (await Send(new GetPendingApprovals(), substitute)).Single(p => p.DocumentId == id);
        Assert.True(pending.IsSubstitute);
        Assert.False((await Send(new GetPendingApprovals(), Database.ChiefBuyerId)).Single(p => p.DocumentId == id).IsSubstitute);

        Assert.Equal(PurchaseOrderStatus.Approved, (await Send(new DecidePurchaseApproval("PurchaseOrder", id, ApprovalDecision.Approved, null), substitute)).Status);
        var recorded = await Query<(int UserId, int? OnBehalf)>("SELECT UserId, OnBehalfOfUserId FROM purch.PurchaseApproval WHERE DocumentId = @id",
            new { id });
        Assert.Equal((substitute, (int?)Database.ChiefBuyerId), (recorded.UserId, recorded.OnBehalf));
    }

    private Task<int> Notified(int userId, long orderId, string? keyPrefix = null) => Query<int>(
        "SELECT COUNT(*) FROM core.Notification WHERE UserId = @userId AND TypeCode = 'Purch.ApprovalPending' AND EntityId = @orderId AND (@keyPrefix IS NULL OR DedupKey LIKE @keyPrefix + '%')",
        new { userId, orderId, keyPrefix });

    [Fact]
    [Trait("Criteriu", "02.04-A3-A2")]
    public async Task Submitting_notifies_the_approvers_and_their_substitutes_but_not_the_author()
    {
        var supplier = await NewSupplier();
        var (variant, baseUom, _) = await NewVariant();
        var substitute = await Database.CreateUser("inloc2", "CONTABIL_FURNIZORI");
        var today = RomaniaTime.Today(TimeProvider.System);
        await QueryList<int>("""
            INSERT INTO core.ApproverSubstitute (CompanyId, UserId, SubstituteUserId, ValidFrom, ValidTo, CreatedBy) VALUES (@CompanyId, @Principal, @Substitute, @From, @To, 1);
            SELECT 1;
            """, new { Database.CompanyId, Principal = Database.ChiefBuyerId, Substitute = substitute, From = today.AddDays(-1).ToDateTime(TimeOnly.MinValue), To = today.AddDays(1).ToDateTime(TimeOnly.MinValue) });

        var id = (await Send(Draft(supplier, Warehouse(), Line(variant, baseUom, 100m, 304.90m)), Database.BuyerId)).Id;
        await Send(new SubmitPurchaseOrder(id), Database.BuyerId);

        Assert.Equal(1, await Notified(Database.ChiefBuyerId, id));
        Assert.Equal(1, await Notified(substitute, id));
        Assert.Equal(0, await Notified(Database.BuyerId, id));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A2-3.2")]
    public async Task An_undecided_document_reminds_its_approvers_after_the_reminder_hours_once_and_escalates_after_three_times_as_long()
    {
        var supplier = await NewSupplier();
        var (variant, baseUom, _) = await NewVariant();
        // Inlocuitorii lasati de alte teste ar opri escaladarea (are loc doar fara inlocuitor).
        await Query<int>("DELETE FROM core.ApproverSubstitute WHERE UserId = @user; SELECT 1;", new { user = Database.ChiefBuyerId });
        var id = (await Send(Draft(supplier, Warehouse(), Line(variant, baseUom, 100m, 304.90m)), Database.BuyerId)).Id;
        await Send(new SubmitPurchaseOrder(id), Database.BuyerId);
        Assert.Equal(1, await Notified(Database.ChiefBuyerId, id, "approval:"));

        // Inainte de termen nu se reaminteste nimic.
        await Send(new RemindPurchaseApprovals(), Database.BuyerId);
        Assert.Equal(1, await Notified(Database.ChiefBuyerId, id, "approval:"));

        // Dupa 25 de ore (implicit 24) aprobatorul primeste reamintirea, o singura data; fara escaladare.
        await Query<int>("UPDATE purch.PurchaseOrder SET SubmittedAt = DATEADD(HOUR, -25, SubmittedAt) WHERE Id = @id; SELECT 1;", new { id });
        Assert.True(await Send(new RemindPurchaseApprovals(), Database.BuyerId) >= 1);
        await Send(new RemindPurchaseApprovals(), Database.BuyerId);
        Assert.Equal(2, await Notified(Database.ChiefBuyerId, id, "approval:"));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Notification WHERE UserId = @user AND EntityId = @id AND DedupKey LIKE '%:reminder'", new { user = Database.ChiefBuyerId, id }));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM core.Notification WHERE EntityId = @id AND DedupKey LIKE '%:escalation%'", new { id }));

        // Dupa 73 de ore fara decizie si fara inlocuitor, o primeste si Seful achizitiilor (sau Administratorul).
        await Query<int>("UPDATE purch.PurchaseOrder SET SubmittedAt = DATEADD(HOUR, -48, SubmittedAt) WHERE Id = @id; SELECT 1;", new { id });
        await Send(new RemindPurchaseApprovals(), Database.BuyerId);
        Assert.True(await Query<int>("SELECT COUNT(*) FROM core.Notification WHERE EntityId = @id AND DedupKey LIKE '%:escalation'", new { id }) >= 1);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A3-A2")]
    public async Task A_deactivated_approver_hands_the_pending_documents_to_the_substitute_or_else_to_the_chief_buyer()
    {
        var supplier = await NewSupplier();
        var (variant, baseUom, _) = await NewVariant();
        var today = RomaniaTime.Today(TimeProvider.System);
        var withSubstitute = await Database.CreateUser("apr1", "CONTABIL_FURNIZORI");
        var alone = await Database.CreateUser("apr2", "CONTABIL_FURNIZORI");
        var substitute = await Database.CreateUser("inloc3", "CONTABIL_FURNIZORI");
        await QueryList<int>("""
            INSERT INTO core.ApproverSubstitute (CompanyId, UserId, SubstituteUserId, ValidFrom, ValidTo, CreatedBy) VALUES (@CompanyId, @Principal, @Substitute, @From, @To, 1);
            SELECT 1;
            """, new { Database.CompanyId, Principal = withSubstitute, Substitute = substitute, From = today.AddDays(-1).ToDateTime(TimeOnly.MinValue), To = today.AddDays(5).ToDateTime(TimeOnly.MinValue) });

        // Editorul regulilor (a2-06) alege aprobatorii din rolurile si utilizatorii activi ai firmei; contul dezactivat nu mai apare.
        var options = await Send(new GetPurchaseApproverOptions());
        Assert.Contains(options.Users, u => u.UserId == withSubstitute);
        Assert.Contains(options.Roles, r => r.Name.Length > 0);
        await QueryList<int>("UPDATE core.[User] SET IsActive = 0 WHERE Id = @Id; SELECT 1;", new { Id = substitute });
        Assert.DoesNotContain((await Send(new GetPurchaseApproverOptions())).Users, u => u.UserId == substitute);
        await QueryList<int>("UPDATE core.[User] SET IsActive = 1 WHERE Id = @Id; SELECT 1;", new { Id = substitute });

        await Send(new SavePurchaseApprovalRules(ApprovalDocumentTypes.PurchaseOrder, [new PurchaseApprovalRuleInput(1, 0, 1, null, ApproverKind.Users, null, 1, [withSubstitute, alone])]));
        async Task<long> Pending()
        {
            var order = (await Send(Draft(supplier, Warehouse(), Line(variant, baseUom, 100m, 304.90m)), Database.BuyerId)).Id;
            await Send(new SubmitPurchaseOrder(order), Database.BuyerId);
            return order;
        }

        var first = await Pending();
        var second = first;
        Assert.Equal(1, await Notified(withSubstitute, first, "approval:"));

        foreach (var user in new[] { withSubstitute, alone })
        {
            await Query<int>("UPDATE core.[User] SET IsActive = 0 WHERE Id = @user; SELECT 1;", new { user });
        }

        foreach (var user in new[] { withSubstitute, alone })
        {
            await InTransaction(sp => ActivatorUtilities.CreateInstance<Erp.Purchasing.Infrastructure.Events.ApprovalsOnUserDeactivated>(sp)
                .HandleAsync(new UtilizatorDezactivat(user, Guid.NewGuid()), Ct));
        }

        // Cu inlocuitor: documentul trece la el (il anunta si il poate decide); fara: il primeste Seful achizitiilor.
        Assert.Equal(1, await Notified(substitute, first, "approver-left:"));
        Assert.Contains(await Send(new GetPendingApprovals(), substitute), p => p.DocumentId == first && p.IsSubstitute);
        // Cand nu mai ramane niciun aprobator activ si nimeni nu inlocuieste (aici „alone”, tratat al doilea), Seful achizitiilor primeste documentul.
        Assert.Equal(1, await Notified(Database.ChiefBuyerId, second, "approver-left:"));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A3-A2")]
    public async Task Returning_sends_the_order_back_to_draft_rejecting_cancels_it_and_a_comment_is_required()
    {
        var supplier = await NewSupplier();
        var (variant, baseUom, _) = await NewVariant();
        var wh = Warehouse();

        var returned = (await Send(Draft(supplier, wh, Line(variant, baseUom, 1m, 10m)), Database.BuyerId)).Id;
        await Send(new SubmitPurchaseOrder(returned), Database.BuyerId);
        Assert.IsType<ErpValidationException>(await Refused(() => Send(new DecidePurchaseApproval("PurchaseOrder", returned, ApprovalDecision.Returned, null), Database.ChiefBuyerId)));
        await Send(new DecidePurchaseApproval("PurchaseOrder", returned, ApprovalDecision.Returned, "Verificați prețul"), Database.ChiefBuyerId);
        var back = await Get(returned);
        Assert.Equal(PurchaseOrderStatus.Draft, back.Header.Status);
        Assert.NotNull(back.Header.Number);

        // O ciorna deja numerotata nu se sterge fizic; se poate retrimite, cu acelasi numar, iar aprobarile de dinainte nu mai conteaza.
        Assert.Equal("PURCH_ORDER_NOT_EDITABLE", (await Refused(() => Send(new DeletePurchaseOrder(returned), Database.BuyerId))).Code);
        var again = await Send(new SubmitPurchaseOrder(returned), Database.BuyerId);
        Assert.Equal(back.Header.Number, again.Number);

        await Send(new DecidePurchaseApproval("PurchaseOrder", returned, ApprovalDecision.Rejected, "Nu mai e necesară"), Database.ChiefBuyerId);
        var rejected = await Get(returned);
        Assert.Equal((PurchaseOrderStatus.Cancelled, "Nu mai e necesară"), (rejected.Header.Status, rejected.Header.CancelReason));
        Assert.Equal(new[] { ApprovalDecision.Returned, ApprovalDecision.Rejected }, rejected.Approvals.Select(a => a.Decision));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A3-A2")]
    public async Task Without_an_active_rule_reached_the_order_is_approved_automatically_and_an_unnumbered_draft_can_be_deleted()
    {
        var supplier = await NewSupplier();
        var (variant, baseUom, _) = await NewVariant();
        var wh = Warehouse();
        try
        {
            await Send(new SavePurchaseApprovalRules(ApprovalDocumentTypes.PurchaseOrder, []));
            var id = (await Send(Draft(supplier, wh, Line(variant, baseUom, 1m, 10m)), Database.BuyerId)).Id;
            var submitted = await Send(new SubmitPurchaseOrder(id), Database.BuyerId);
            Assert.Equal((PurchaseOrderStatus.Approved, (byte)0), (submitted.Status, submitted.RequiredLevel));
            Assert.Equal("Aprobată automat, sub pragul nivelului 1", await Query<string>("SELECT Reason FROM core.DocumentStatusLog WHERE DocumentType = 'Purchasing.PurchaseOrder' AND DocumentId = @id AND ToStatus = 5",
                new { id }));

            var draft = (await Send(Draft(supplier, wh, Line(variant, baseUom, 1m, 10m)), Database.BuyerId)).Id;
            Assert.True(await Send(new DeletePurchaseOrder(draft), Database.BuyerId));
            Assert.Equal("PURCH_NOT_FOUND", (await Refused(() => Send(new GetPurchaseOrder(draft)))).Code);
        }
        finally
        {
            await SetRules(Rule(1, 0, "SEF_ACHIZITII"), Rule(2, 50000, "DIRECTOR_FINANCIAR"), Rule(3, 250000, "DIRECTOR_GENERAL"));
        }
    }

    [Fact]
    public async Task Approval_rules_must_have_consecutive_levels_increasing_thresholds_and_approvers()
    {
        var roles = (await QueryList<(string Code, int Id)>("SELECT Code, Id FROM core.Role")).ToDictionary(r => r.Code, r => r.Id);
        PurchaseApprovalRuleInput R(byte level, decimal threshold, byte min = 1, IReadOnlyList<int>? users = null, ApproverKind kind = ApproverKind.Role) =>
            new(level, threshold, 1, null, kind, kind == ApproverKind.Role ? roles["SEF_ACHIZITII"] : null, min, users);
        async Task<string> Code(params PurchaseApprovalRuleInput[] rules) => (await Refused(() => Send(new SavePurchaseApprovalRules(ApprovalDocumentTypes.PurchaseOrder, rules)))).Code;

        Assert.Equal("PURCH_APPROVAL_RULE_INVALID", await Code(R(1, 0), R(3, 100)));                     // nivel lipsa la mijloc
        Assert.Equal("PURCH_APPROVAL_RULE_INVALID", await Code(R(1, 100), R(2, 100)));                    // prag necrescator
        Assert.Equal("PURCH_APPROVAL_RULE_INVALID", await Code(R(1, 0), R(1, 10)));                       // doua reguli pe acelasi nivel
        Assert.Equal("PURCH_APPROVAL_RULE_INVALID", await Code(R(1, 0, 2, [Database.ChiefBuyerId], ApproverKind.Users))); // MinApprovers peste lista
        Assert.Equal("PURCH_APPROVAL_RULE_INVALID", await Code(new PurchaseApprovalRuleInput(1, 0, 1, null, ApproverKind.Role, null, 1, null)));      // rol lipsa

        // O regula cu doi utilizatori anume si MinApprovers = 2: comanda ramane la nivel pana decid amandoi.
        var second = await Database.CreateUser("sef2", "SEF_ACHIZITII");
        await Send(new SavePurchaseApprovalRules(ApprovalDocumentTypes.PurchaseOrder, [R(1, 0, 2, [Database.ChiefBuyerId, second], ApproverKind.Users)]));
        try
        {
            var supplier = await NewSupplier();
            var (variant, baseUom, _) = await NewVariant();
            var id = (await Send(Draft(supplier, Warehouse(), Line(variant, baseUom, 1m, 10m)), Database.BuyerId)).Id;
            await Send(new SubmitPurchaseOrder(id), Database.BuyerId);
            var first = await Send(new DecidePurchaseApproval("PurchaseOrder", id, ApprovalDecision.Approved, null), Database.ChiefBuyerId);
            Assert.Equal((PurchaseOrderStatus.PendingApproval, false), (first.Status, first.LevelDone));
            Assert.Equal("PURCH_APPROVAL_NOT_PENDING", (await Refused(() => Send(new DecidePurchaseApproval("PurchaseOrder", id, ApprovalDecision.Approved, null), Database.ChiefBuyerId))).Code);
            Assert.Equal(PurchaseOrderStatus.Approved, (await Send(new DecidePurchaseApproval("PurchaseOrder", id, ApprovalDecision.Approved, null), second)).Status);
        }
        finally
        {
            await SetRules(Rule(1, 0, "SEF_ACHIZITII"), Rule(2, 50000, "DIRECTOR_FINANCIAR"), Rule(3, 250000, "DIRECTOR_GENERAL"));
        }
    }

    [Fact]
    public async Task New_companies_get_the_shipped_rules_once_and_the_edited_ones_are_kept()
    {
        var company = await NewCompany();
        await InTransaction(services => services.GetRequiredService<IPurchaseSettingsStore>().EnsureAsync(company, 1, Ct), company);
        var rules = await Send(new GetApprovalRules(), companyId: company);
        Assert.Equal(new[] { (byte)1, (byte)2, (byte)3 }, rules.Select(r => r.Level));
        Assert.Equal(new[] { 0m, 50000m, 250000m }, rules.Select(r => r.ThresholdRon));
        Assert.Equal(new[] { "Șef achiziții", "Director financiar", "Director general" }, rules.Select(r => r.ApproverRoleName));

        await Send(new SavePurchaseApprovalRules(ApprovalDocumentTypes.PurchaseOrder, []), companyId: company);
        await InTransaction(services => services.GetRequiredService<IPurchaseSettingsStore>().EnsureAsync(company, 1, Ct), company);
        Assert.Empty(await Send(new GetApprovalRules(), companyId: company));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A3-A3")]
    public async Task Sending_writes_the_pdf_the_email_and_the_event_in_the_order_transaction_and_a_failure_leaves_nothing()
    {
        var (variant, baseUom, _) = await NewVariant();
        var supplier = await NewSupplier("comenzi@furnizor.test");
        var id = await ApprovedOrder(supplier, Warehouse(), Line(variant, baseUom, 10m, 5m));

        var sent = await Send(new SendPurchaseOrder(id), Database.BuyerId);
        Assert.Equal(PurchaseOrderStatus.Confirmed, sent.Status);   // fara confirmare ceruta, trimiterea tine loc de confirmare
        var number = (await Get(id)).Header.Number!;
        var mail = await Query<(string ToAddress, string Subject, int Attachments)>("""
            SELECT m.ToAddress, m.Subject, (SELECT COUNT(*) FROM core.EmailMessageAttachment AS a WHERE a.EmailMessageId = m.Id) AS Attachments
            FROM core.EmailMessage AS m WHERE m.EntityType = 'Purchasing.PurchaseOrder' AND m.EntityId = @id
            """, new { id });
        Assert.Equal("comenzi@furnizor.test", mail.ToAddress);
        Assert.StartsWith($"Comanda {number} · ", mail.Subject, StringComparison.Ordinal);
        Assert.Equal(1, mail.Attachments);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Attachment WHERE EntityType = 'Purchasing.PurchaseOrder' AND EntityId = @id AND ContentType = 'application/pdf'", new { id }));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%ComandaFurnizorEmisa' AND Payload LIKE @like", new { like = $"%\"orderId\":{id},%" }));

        // Fara adresa de email comanda se marcheaza trimisa (transmisa pe alt canal): fara email, dar cu PDF pe comanda si cu evenimentul.
        var noMail = await NewSupplier(email: null);
        var offline = await ApprovedOrder(noMail, Warehouse(), Line(variant, baseUom, 1m, 5m));
        Assert.Equal(PurchaseOrderStatus.Confirmed, (await Send(new SendPurchaseOrder(offline), Database.BuyerId)).Status);
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM core.EmailMessage WHERE EntityType = 'Purchasing.PurchaseOrder' AND EntityId = @offline", new { offline }));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%ComandaFurnizorEmisa' AND Payload LIKE @like", new { like = $"%\"orderId\":{offline},%" }));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Attachment WHERE EntityType = 'Purchasing.PurchaseOrder' AND EntityId = @offline", new { offline }));

        // Fara adresa de comenzi in conditii, emailul din fisa partenerului tine loc de adresa.
        var partnerOnly = await NewSupplier(email: null, partnerEmail: "fisa@furnizor.test");
        var viaPartner = await ApprovedOrder(partnerOnly, Warehouse(), Line(variant, baseUom, 1m, 5m));
        await Send(new SendPurchaseOrder(viaPartner), Database.BuyerId);
        Assert.Equal("fisa@furnizor.test", await Query<string>("SELECT ToAddress FROM core.EmailMessage WHERE EntityType = 'Purchasing.PurchaseOrder' AND EntityId = @viaPartner", new { viaPartner }));

        // O comanda neaprobata nu se trimite (53203); una trimisa nu se retrimite.
        var draft = (await Send(Draft(supplier, Warehouse(), Line(variant, baseUom, 1m, 5m)), Database.BuyerId)).Id;
        Assert.Equal("PURCH_ORDER_NOT_APPROVED", (await Refused(() => Send(new SendPurchaseOrder(draft), Database.BuyerId))).Code);
        Assert.Equal("PURCH_ORDER_NOT_APPROVED", (await Refused(() => Send(new SendPurchaseOrder(id), Database.BuyerId))).Code);
    }

    [Fact]
    public async Task With_the_automatic_send_mode_the_last_approval_sends_the_order()
    {
        var (variant, baseUom, _) = await NewVariant();
        var supplier = await NewSupplier("auto@furnizor.test");
        await Query<int>("UPDATE purch.PurchaseSettings SET OrderSendMode = 2 WHERE CompanyId = @CompanyId; SELECT 1", new { Database.CompanyId });
        try
        {
            var id = (await Send(Draft(supplier, Warehouse(), Line(variant, baseUom, 1m, 5m)), Database.BuyerId)).Id;
            await Send(new SubmitPurchaseOrder(id), Database.BuyerId);
            Assert.Equal(PurchaseOrderStatus.PendingApproval, (await Get(id)).Header.Status);
            await Send(new DecidePurchaseApproval("PurchaseOrder", id, ApprovalDecision.Approved, null), Database.ChiefBuyerId);
            Assert.Equal(PurchaseOrderStatus.Confirmed, (await Get(id)).Header.Status);
            Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.EmailMessage WHERE EntityType = 'Purchasing.PurchaseOrder' AND EntityId = @id", new { id }));
        }
        finally
        {
            await Query<int>("UPDATE purch.PurchaseSettings SET OrderSendMode = 1 WHERE CompanyId = @CompanyId; SELECT 1", new { Database.CompanyId });
        }
    }

    private async Task<IReadOnlyList<PurchaseSupplyRow>> Supply(int variant, int? warehouse = null)
    {
        IReadOnlyList<PurchaseSupplyRow> rows = [];
        await InTransaction(async services => rows = await services.GetRequiredService<IPurchaseOrderSupply>().GetOpenSupplyAsync(Database.CompanyId, [variant], warehouse, Ct));
        return rows;
    }

    private Task AddReceipt(long orderId, long lineId, decimal qtyBase, byte state = 2) =>
        Query<int>("""
            INSERT INTO core.DocumentLink (CompanyId, SourceModule, SourceDocumentType, SourceDocumentId, SourceLineId, DestModule, DestDocumentType, DestDocumentId, TransactionTypeId,
                ConsumptionGroup, Qty, State, CreatedBy)
            SELECT @CompanyId, 'purch', 'Purchasing.PurchaseOrder', @orderId, @lineId, 'purch', 'Purchasing.GoodsReceipt', 1, o.TransactionTypeId, 'RECEIVE', @qtyBase, @state, 1
            FROM purch.PurchaseOrder AS o WHERE o.Id = @orderId;
            SELECT 1;
            """, new { Database.CompanyId, orderId, lineId, qtyBase, state });

    [Fact]
    [Trait("Criteriu", "02.04-A3-A4")]
    [Trait("Criteriu", "02.04-A1-A12")]
    public async Task Open_supply_lists_sent_orders_by_delivery_and_shrinks_with_receipts_and_manual_closures()
    {
        var (variant, baseUom, _) = await NewVariant();
        var supplier = await NewSupplier();
        var wh = Warehouse();
        var schedules = new[] { new OrderScheduleInput(1, Today.AddDays(5), 60m), new OrderScheduleInput(2, Today.AddDays(10), 40m) };

        // O comanda aprobata, netrimisa, nu angajeaza furnizorul: nu apare in „de primit”.
        var id = await ApprovedOrder(supplier, wh, Line(variant, baseUom, 100m, 2m, schedules: schedules));
        Assert.Empty(await Supply(variant));

        // Fara confirmare ceruta, trimiterea o confirma la datele cerute: doua randuri confirmate, in UM de baza.
        await Send(new SendPurchaseOrder(id), Database.BuyerId);
        var rows = await Supply(variant, wh);
        Assert.Equal(new[] { (60m, Today.AddDays(5)), (40m, Today.AddDays(10)) }, rows.Select(r => (r.OpenQtyBase, r.ExpectedDate)));
        Assert.All(rows, r => Assert.True(r.IsConfirmed));
        Assert.Empty(await Supply(variant, wh + 1));

        // Primirea acopera intai livrarea cea mai apropiata; „de primit” scade, iar livrarile arata cat din ele e primit.
        var line = (await Get(id)).Lines[0];
        await AddReceipt(id, line.Id, 70m);
        Assert.Equal(new[] { (30m, Today.AddDays(10)) }, (await Supply(variant)).Select(r => (r.OpenQtyBase, r.ExpectedDate)));
        Assert.Equal(new[] { 60m, 10m }, (await Get(id)).Lines[0].Schedules.Select(s => s.ReceivedQty));

        // Restul inchis manual dispare din „de primit” (nici nu se mai asteapta).
        await Query<int>("""
            INSERT INTO core.DocumentLineClosure (CompanyId, SourceModule, SourceDocumentType, SourceDocumentId, SourceLineId, ConsumptionGroup, ClosedQty, Reason, ClosedBy)
            VALUES (@CompanyId, 'purch', 'Purchasing.PurchaseOrder', @id, @lineId, 'RECEIVE', 30, N'Furnizorul livrează doar paleți întregi', 1);
            SELECT 1;
            """, new { Database.CompanyId, id, lineId = line.Id });
        Assert.Empty(await Supply(variant));
        var afterClose = (await Get(id)).Lines[0];
        Assert.Equal((70m, 30m), (afterClose.ReceivedQty, afterClose.ClosedQty));

        // Un NIR care primeste totul odata marcheaza ambele livrari primite (A3-A8).
        var second = await ApprovedOrder(supplier, wh, Line(variant, baseUom, 100m, 2m, schedules: schedules));
        await Send(new SendPurchaseOrder(second), Database.BuyerId);
        await AddReceipt(second, (await Get(second)).Lines[0].Id, 100m);
        Assert.Equal(new[] { 60m, 40m }, (await Get(second)).Lines[0].Schedules.Select(s => s.ReceivedQty));
        Assert.Empty(await Supply(variant));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A3-A4")]
    public async Task With_confirmation_required_a_sent_order_is_only_unconfirmed_supply_until_confirmed()
    {
        var (variant, baseUom, _) = await NewVariant();
        var supplier = await NewSupplier(confirmationRequired: true);
        var id = await ApprovedOrder(supplier, Warehouse(), Line(variant, baseUom, 50m, 2m));

        var sent = await Send(new SendPurchaseOrder(id), Database.BuyerId);
        Assert.Equal(PurchaseOrderStatus.Sent, sent.Status);
        var order = await Get(id);
        Assert.True(order.Header.ConfirmationRequired);
        Assert.Null(order.Lines[0].Schedules[0].ConfirmedDate);

        var row = Assert.Single(await Supply(variant));
        Assert.Equal((50m, Today, false), (row.OpenQtyBase, row.ExpectedDate, row.IsConfirmed));
        Assert.Equal((id, order.Header.Number), (row.PurchaseOrderId, row.Number));

        var unconfirmed = await Send(new ListPurchaseOrders(OrderListView.Unconfirmed));
        Assert.Contains(unconfirmed, o => o.Id == id);
    }

    [Fact]
    public async Task The_list_views_and_the_modification_of_an_approved_order_follow_the_states()
    {
        var (variant, baseUom, _) = await NewVariant();
        var supplier = await NewSupplier();
        var wh = Warehouse();
        var toApprove = (await Send(Draft(supplier, wh, Line(variant, baseUom, 1m, 5m)), Database.BuyerId)).Id;
        await Send(new SubmitPurchaseOrder(toApprove), Database.BuyerId);
        var toSend = await ApprovedOrder(supplier, wh, Line(variant, baseUom, 1m, 5m));
        var late = await ApprovedOrder(supplier, wh, Line(variant, baseUom, 10m, 5m));
        await Send(new SendPurchaseOrder(late), Database.BuyerId);
        await AddReceipt(late, (await Get(late)).Lines[0].Id, 4m);

        Assert.Contains(await Send(new ListPurchaseOrders(OrderListView.ToApprove)), o => o.Id == toApprove);
        Assert.DoesNotContain(await Send(new ListPurchaseOrders(OrderListView.ToApprove)), o => o.Id == toSend);
        Assert.Contains(await Send(new ListPurchaseOrders(OrderListView.ToSend)), o => o.Id == toSend);
        var row = (await Send(new ListPurchaseOrders(OrderListView.DueThisWeek, supplier))).Single(o => o.Id == late);
        Assert.Equal((40m, 0m, false), (row.ReceivedPct, row.InvoicedPct, row.IsOverdue));
        Assert.Contains(await Send(new ListPurchaseOrders(OrderListView.All, supplier, Database.BuyerId)), o => o.Id == late);
        Assert.DoesNotContain(await Send(new ListPurchaseOrders(OrderListView.All, supplier, Database.ChiefBuyerId)), o => o.Id == late);

        // Date cerute in trecut fata de azi nu se pot salva; o livrare cu data trecuta a unei comenzi trimise se vede ca intarziata.
        await Query<int>("UPDATE purch.PurchaseOrderSchedule SET RequestedDate = DATEADD(DAY, -3, RequestedDate), ConfirmedDate = DATEADD(DAY, -3, ConfirmedDate) WHERE LineId IN (SELECT Id FROM purch.PurchaseOrderLine WHERE OrderId = @late); SELECT 1",
            new { late });
        Assert.True((await Send(new ListPurchaseOrders(OrderListView.Overdue))).Single(o => o.Id == late).IsOverdue);

        // O comanda aprobata si netrimisa revine in ciorna la modificare, cu aprobarile de refacut; furnizorul nu se mai schimba.
        var approved = await Get(toSend);
        var edit = Draft(supplier, wh, Line(variant, baseUom, 2m, 5m)) with { Id = toSend, RowVersion = approved.Header.RowVersion };
        var otherSupplier = await NewSupplier();
        Assert.Equal("PURCH_ORDER_HEADER_LOCKED", (await Refused(() => Send(edit with { PartnerId = otherSupplier }, Database.BuyerId))).Code);
        await Send(edit, Database.BuyerId);
        Assert.Equal(PurchaseOrderStatus.Draft, (await Get(toSend)).Header.Status);
        await Send(new SubmitPurchaseOrder(toSend), Database.BuyerId);
        await Send(new WithdrawPurchaseOrder(toSend, "Corectez"), Database.BuyerId);
        Assert.Equal(PurchaseOrderStatus.Draft, (await Get(toSend)).Header.Status);
        Assert.Equal("PURCH_ORDER_NOT_EDITABLE", (await Refused(() => Send(new WithdrawPurchaseOrder(toSend, null), Database.BuyerId))).Code);

        // Versiunea veche e refuzata (53014) si o comanda din alta firma nu se vede.
        Assert.Equal("PURCH_CONCURRENCY_CONFLICT", (await Refused(() => Send(edit with { RowVersion = approved.Header.RowVersion }, Database.BuyerId))).Code);
        Assert.Equal("PURCH_NOT_FOUND", (await Refused(() => Send(new GetPurchaseOrder(toSend), companyId: Database.OtherCompanyId))).Code);
    }

    [Fact]
    public async Task A_manual_order_takes_only_a_manual_order_transaction_and_the_supplier_defaults_keep_their_document_type()
    {
        // Salvarea directa: tranzactie manuala de comanda, permisa utilizatorului (Nucleu 3.6); CF-NC e din surse, NIR-MAN e a altui document.
        var supplier = await NewSupplier();
        var (variant, baseUom, _) = await NewVariant();
        var fromNeed = await Query<int>("SELECT Id FROM core.TransactionType WHERE CompanyId IS NULL AND Code = N'CF-NC'");
        var receiptTx = await Query<int>("SELECT Id FROM core.TransactionType WHERE CompanyId IS NULL AND Code = N'NIR-MAN'");
        var draft = Draft(supplier, Warehouse(), Line(variant, baseUom, 1m, 1m));
        Assert.Equal(DocumentLinkErrorCodes.SourceTypeNotAllowed, (await Refused(() => Send(draft with { TransactionTypeId = fromNeed }, Database.BuyerId))).Code);
        Assert.Equal(DocumentLinkErrorCodes.SourceTypeNotAllowed, (await Refused(() => Send(draft with { TransactionTypeId = receiptTx }, Database.BuyerId))).Code);
        var saved = await Send(draft, Database.BuyerId);
        Assert.Equal(await Query<int>("SELECT Id FROM core.TransactionType WHERE CompanyId IS NULL AND Code = N'CF-MAN'"),
            await Query<int>("SELECT TransactionTypeId FROM purch.PurchaseOrder WHERE Id = @Id", new { saved.Id }));

        // Tranzactia implicita de comanda a furnizorului trebuie sa fie una de comanda.
        Assert.Equal("PURCH_INVALID_REFERENCE", (await Refused(() => Send(new Erp.Purchasing.Application.Suppliers.SaveSupplierTerms(supplier, "RON", 30, null, 7, null, null, null, null, null, null, null,
            receiptTx, null, null, 1, null, null, null, null, false, null, false, null, null, null)))).Code);
    }
}
