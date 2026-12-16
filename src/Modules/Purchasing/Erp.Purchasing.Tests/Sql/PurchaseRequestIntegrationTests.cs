using Erp.Core.Contracts;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Requests;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Referatul de necesitate pe SQL Server real (02.04 A2.1): nivelurile cerute după valoare și aprobarea automată (A2-A1), aprobatorii permiși și ordinea nivelurilor
/// (A2-A2), micșorarea liniilor la aprobare (A2-A3), returnarea și retrimiterea (A2-A4), linia necodificată (A2-A5, partea referatului).
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class PurchaseRequestIntegrationTests(PurchasingDatabase database) : ReceiptTestBase(database), IClassFixture<PurchasingDatabase>
{
    private static readonly DateOnly Needed = Today.AddDays(10);

    /// <summary>Regulile livrate pentru referate (A2 3.2): 0 lei responsabilul centrului de cost, 5.000 Șef achiziții, 50.000 Director general.</summary>
    private async Task Rules(decimal level1 = 0m)
    {
        var roles = (await QueryList<(string Code, int Id)>("SELECT Code, Id FROM core.Role")).ToDictionary(r => r.Code, r => r.Id);
        await Send(new SavePurchaseApprovalRules(RequestDocumentTypes.Approval, [
            new PurchaseApprovalRuleInput(1, level1, 1, null, ApproverKind.CostCenterResponsible, null, 1, null),
            new PurchaseApprovalRuleInput(2, 5000m, 1, null, ApproverKind.Role, roles["SEF_ACHIZITII"], 1, null),
            new PurchaseApprovalRuleInput(3, 50000m, 1, null, ApproverKind.Role, roles["DIRECTOR_GENERAL"], 1, null)]));
    }

    /// <summary>Centrul de cost „Logistică Cluj” cu responsabilul dat.</summary>
    private Task<int> CostCenter(int responsible) => Query<int>("""
        INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, ResponsibleUserId, IsActive, CreatedBy) VALUES (@CompanyId, 'COST_CENTER', @Code, N'Logistică Cluj', @responsible, 1, 1);
        SELECT CAST(SCOPE_IDENTITY() AS int);
        """, new { Database.CompanyId, Code = Unique("LOG"), responsible });

    private async Task<long> Request(int costCenter, string? justification, params PurchaseRequestLineInput[] lines)
    {
        Permissions.Add(PurchasingPermissions.RequestCreate);
        var saved = await Send(new SavePurchaseRequest(null, null, costCenter, null, null, Needed, 1, justification, lines, null), Database.BuyerId);
        return saved.Id;
    }

    private static PurchaseRequestLineInput Coded(int variant, decimal qty, decimal price) => new(variant, null, null, null, qty, price, null, null, null, null, null, null);

    private static PurchaseRequestLineInput Uncoded(string description, int uom, decimal qty, decimal? price) =>
        new(null, description, 4, uom, qty, price, null, null, null, null, null, null);

    [Fact]
    [Trait("Criteriu", "02.04-A2-A1")]
    [Trait("Criteriu", "02.04-A2-A2")]
    [Trait("Criteriu", "02.04-A2-A3")]
    [Trait("Criteriu", "02.04-A2-A5")]
    public async Task Rf_0233_needs_two_levels_in_order_and_the_level_2_approver_can_reduce_a_line()
    {
        await Rules();
        var center = await CostCenter(Database.AdminId);
        var (gloves, uom) = await NewStockItem();
        var (cutter, _) = await NewStockItem();
        var (vest, _) = await NewStockItem();
        // Linia necodificată fără preț estimat e refuzată (53101, validarea câmpurilor).
        await Assert.ThrowsAsync<ErpValidationException>(() => Request(center, null, Uncoded("Transpalet manual 2,5 t", uom, 1m, null)));

        var id = await Request(center, null, Coded(gloves, 50m, 6.80m), Coded(cutter, 10m, 24.50m), Coded(vest, 15m, 12m),
            Uncoded("Transpalet manual 2,5 t, furci 1.150 mm", uom, 1m, 4800m));
        // Peste pragul nivelului 2 justificarea e obligatorie (53101).
        Assert.Equal(PurchaseRequestErrorCodes.FieldRequired, (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new SubmitPurchaseRequest(id), Database.BuyerId))).Code);
        var draft = await Send(new GetPurchaseRequest(id));
        await Send(new SavePurchaseRequest(id, null, center, null, null, Needed, 1, "Transpaletul vechi a fost casat (PV 14/2026)",
            [Coded(gloves, 50m, 6.80m), Coded(cutter, 10m, 24.50m), Coded(vest, 15m, 12m), Uncoded("Transpalet manual 2,5 t, furci 1.150 mm", uom, 1m, 4800m)],
            draft.Header.RowVersion), Database.BuyerId);
        var submitted = await Send(new SubmitPurchaseRequest(id), Database.BuyerId);
        Assert.Equal((PurchaseRequestStatus.PendingApproval, (byte)2, 5565m), (submitted.Status, submitted.RequiredLevel, submitted.EstimatedValueRon));
        Assert.StartsWith("RF", submitted.Number, StringComparison.Ordinal);

        // Solicitantul nu aprobă (53103); Șeful achizițiilor nu decide înaintea nivelului 1 (53104).
        Assert.Equal("PURCH_APPROVER_NOT_ALLOWED", (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new DecidePurchaseRequest(id, ApprovalDecision.Approved, null, null), Database.BuyerId))).Code);
        Assert.Equal("PURCH_APPROVAL_NOT_PENDING", (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new DecidePurchaseRequest(id, ApprovalDecision.Approved, null, null), Database.ChiefBuyerId))).Code);
        var level1 = await Send(new DecidePurchaseRequest(id, ApprovalDecision.Approved, null, null), Database.AdminId);
        Assert.Equal((byte)2, level1.CurrentLevel);
        // Aprobatorul nivelului 1 nu aprobă și nivelul 2.
        Assert.Equal("PURCH_APPROVER_NOT_ALLOWED", (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new DecidePurchaseRequest(id, ApprovalDecision.Approved, null, null), Database.AdminId))).Code);

        // Nivelul 2 micșorează mănușile la 30; mărirea la 60 e refuzată (53105).
        var lines = (await Send(new GetPurchaseRequest(id))).Lines;
        Assert.Equal("PURCH_APPROVED_QTY_INVALID", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new DecidePurchaseRequest(id, ApprovalDecision.Approved, null,
            [new ApprovalLineChange(lines[0].Id, 60m, false, "Mai mult")]), Database.ChiefBuyerId))).Code);
        var approved = await Send(new DecidePurchaseRequest(id, ApprovalDecision.Approved, null,
            [new ApprovalLineChange(lines[0].Id, 30m, false, "20 per. se transferă din DC-PL")]), Database.ChiefBuyerId);
        Assert.Equal((PurchaseRequestStatus.Approved, (byte)2, 5429m), (approved.Status, approved.RequiredLevel, approved.EstimatedValueRon));
        var detail = await Send(new GetPurchaseRequest(id));
        Assert.Equal(30m, detail.Lines[0].ApprovedQty);
        Assert.Null(detail.Lines[3].ItemVariantId);
        Assert.Equal(2, detail.Approvals.Count);
        Assert.Contains("20 per.", await Query<string>("SELECT ChangedLinesJson FROM purch.PurchaseApproval WHERE DocumentType = 'PurchaseRequest' AND DocumentId = @id AND [Level] = 2",
            new { id }), StringComparison.Ordinal);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%.ReferatAprobat' AND Payload LIKE @p", new { p = $"%\"requestId\":{id},%" }));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A2-A1")]
    [Trait("Criteriu", "02.04-A2-A4")]
    public async Task Levels_follow_the_value_a_small_request_is_approved_automatically_and_a_returned_one_starts_over()
    {
        await Rules();
        var center = await CostCenter(Database.AdminId);
        var (item, _) = await NewStockItem();
        var below = await Request(center, null, Coded(item, 1m, 4999.99m));
        Assert.Equal((byte)1, (await Send(new SubmitPurchaseRequest(below), Database.BuyerId)).RequiredLevel);

        // Returnarea readuce ciorna; la retrimitere aprobările vechi nu contează și nivelul se recalculează.
        var returned = await Send(new DecidePurchaseRequest(below, ApprovalDecision.Returned, "Completați specificația", null), Database.AdminId);
        Assert.Equal(PurchaseRequestStatus.Draft, returned.Status);
        var again = await Send(new SubmitPurchaseRequest(below), Database.BuyerId);
        Assert.Equal((PurchaseRequestStatus.PendingApproval, (byte)1, (byte)1), (again.Status, again.CurrentLevel, again.RequiredLevel));
        Assert.Equal(PurchaseRequestStatus.Approved, (await Send(new DecidePurchaseRequest(below, ApprovalDecision.Approved, null, null), Database.AdminId)).Status);

        // Cu nivelul 1 de la 500 lei, un referat de 300 lei e aprobat automat, cu mențiunea în istoric.
        await Rules(500m);
        var small = await Request(center, null, Coded(item, 1m, 300m));
        Assert.Equal((PurchaseRequestStatus.Approved, (byte)0), ((await Send(new SubmitPurchaseRequest(small), Database.BuyerId)).Status,
            (await Send(new GetPurchaseRequest(small))).Header.RequiredLevel));
        Assert.Contains("automat", await Query<string>("""
            SELECT TOP (1) Reason FROM core.DocumentStatusLog WHERE DocumentType = 'Purchasing.PurchaseRequest' AND DocumentId = @small ORDER BY Id DESC
            """, new { small }), StringComparison.Ordinal);

        // Respingerea e finală, cu motiv.
        await Rules();
        var rejected = await Request(center, null, Coded(item, 1m, 100m));
        await Send(new SubmitPurchaseRequest(rejected), Database.BuyerId);
        Assert.Equal(PurchaseRequestStatus.Rejected, (await Send(new DecidePurchaseRequest(rejected, ApprovalDecision.Rejected, "Nu e în buget", null), Database.AdminId)).Status);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A2-A1")]
    public async Task Without_written_list_or_last_price_the_estimate_is_the_average_stock_cost_from_inventory()
    {
        // A2 3.1: fără prețul scris, lista furnizorului preferat și ultimul preț de achiziție, estimarea este costul mediu din stoc (sursa 3), din toate gestiunile.
        var (variant, _) = await NewStockItem();
        var (empty, _) = await NewStockItem();
        foreach (var (qty, cost) in new[] { (10m, 100m), (30m, 500m) })
        {
            await Execute("INSERT INTO inv.Stock (CompanyId, WarehouseId, ItemVariantId, QtyOnHand, CostOnHand) VALUES (@CompanyId, @warehouse, @variant, @qty, @cost)",
                new { Database.CompanyId, warehouse = await NewWarehouse(), variant, qty, cost });
        }

        var id = await Request(await CostCenter(Database.BuyerId), null,
            new PurchaseRequestLineInput(variant, null, null, null, 2m, null, null, null, null, null, null, null),
            new PurchaseRequestLineInput(empty, null, null, null, 1m, null, null, null, null, null, null, null),
            Coded(variant, 1m, 20m));
        var lines = await QueryList<(decimal Price, byte Source)>(
            "SELECT EstimatedUnitPrice, EstimatedPriceSource FROM purch.PurchaseRequestLine WHERE RequestId = @id ORDER BY LineNumber", new { id });
        Assert.Equal([(15m, (byte)EstimatedPriceSource.AverageStockCost), (0m, (byte)EstimatedPriceSource.Requester), (20m, (byte)EstimatedPriceSource.Requester)], lines);
    }

    [Theory]
    [Trait("Criteriu", "02.04-A2-A1")]
    [InlineData(MidpointRounding.AwayFromZero, 0.26)]
    [InlineData(MidpointRounding.ToEven, 0.24)]
    public async Task The_value_rounds_each_line_the_same_way_at_save_submit_and_decision(MidpointRounding rounding, double expected)
    {
        // R102: suma liniilor rotunjite, după modul de rotunjire al firmei. Linia a treia (0,004999999999) e 0,00: produsul nu se scurtează înainte de rotunjire.
        await Rules();
        await Execute("UPDATE core.PrecisionPolicy SET RoundingMode = @rounding WHERE Code = N'STANDARD'", new { rounding = (byte)rounding });
        try
        {
            var (item, _) = await NewStockItem();
            var id = await Request(await CostCenter(Database.AdminId), null, Coded(item, 1m, 0.125m), Coded(item, 1m, 0.125m), Coded(item, 0.000001m, 4999.999999m));
            var saved = (await Send(new GetPurchaseRequest(id))).Header.EstimatedValueRon;
            var submitted = (await Send(new SubmitPurchaseRequest(id), Database.BuyerId)).EstimatedValueRon;
            var decided = await Send(new DecidePurchaseRequest(id, ApprovalDecision.Approved, null, null), Database.AdminId);
            Assert.Equal(PurchaseRequestStatus.Approved, decided.Status);
            Assert.Equal(Enumerable.Repeat((decimal)expected, 3), [saved, submitted, decided.EstimatedValueRon]);
            Assert.Equal(decided.RowVersion, (await Send(new GetPurchaseRequest(id))).Header.RowVersion);
        }
        finally
        {
            await Execute("UPDATE core.PrecisionPolicy SET RoundingMode = 1 WHERE Code = N'STANDARD'", new { });
        }
    }

    [Fact]
    [Trait("Criteriu", "02.04-A2-A4")]
    public async Task A_returned_or_withdrawn_request_gets_back_the_value_of_the_requested_quantities()
    {
        await Rules();
        var (item, _) = await NewStockItem();
        var id = await Request(await CostCenter(Database.AdminId), "Motiv", Coded(item, 10m, 600m), Coded(item, 1m, 50m));
        foreach (var withdraw in new[] { false, true })
        {
            await Send(new SubmitPurchaseRequest(id), Database.BuyerId);
            var lines = (await Send(new GetPurchaseRequest(id))).Lines;
            var reduced = await Send(new DecidePurchaseRequest(id, ApprovalDecision.Approved, null,
                [new ApprovalLineChange(lines[0].Id, 4m, false, "Stoc existent"), new ApprovalLineChange(lines[1].Id, null, true, "Nu e necesar")]), Database.AdminId);
            Assert.Equal((PurchaseRequestStatus.PendingApproval, 2400m), (reduced.Status, reduced.EstimatedValueRon));

            var draft = withdraw ? await Send(new WithdrawPurchaseRequest(id), Database.BuyerId)
                : await Send(new DecidePurchaseRequest(id, ApprovalDecision.Returned, "Completați", null), Database.ChiefBuyerId);
            Assert.Equal((PurchaseRequestStatus.Draft, 6050m), (draft.Status, draft.EstimatedValueRon));
            Assert.Equal(6050m, (await Send(new GetPurchaseRequest(id))).Header.EstimatedValueRon);
        }
    }

    [Fact]
    [Trait("Criteriu", "02.04-A2-A1")]
    public async Task A_threshold_on_the_line_looks_at_the_largest_line_not_at_the_total()
    {
        var roles = (await QueryList<(string Code, int Id)>("SELECT Code, Id FROM core.Role")).ToDictionary(r => r.Code, r => r.Id);
        await Send(new SavePurchaseApprovalRules(RequestDocumentTypes.Approval, [
            new PurchaseApprovalRuleInput(1, 0m, 1, null, ApproverKind.CostCenterResponsible, null, 1, null),
            new PurchaseApprovalRuleInput(2, 5000m, 2, null, ApproverKind.Role, roles["SEF_ACHIZITII"], 1, null)]));
        var center = await CostCenter(Database.AdminId);
        var (item, _) = await NewStockItem();
        var spread = await Request(center, "Motiv", Coded(item, 1m, 4999.99m), Coded(item, 1m, 4999.99m));
        Assert.Equal((byte)1, (await Send(new SubmitPurchaseRequest(spread), Database.BuyerId)).RequiredLevel);
        var single = await Request(center, "Motiv", Coded(item, 2m, 2500m), Coded(item, 1m, 10m));
        Assert.Equal((byte)2, (await Send(new SubmitPurchaseRequest(single), Database.BuyerId)).RequiredLevel);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A2-A1")]
    public async Task The_value_is_written_only_on_the_version_it_was_computed_from_and_only_in_its_company()
    {
        await Rules();
        var center = await CostCenter(Database.AdminId);
        var (item, _) = await NewStockItem();
        var id = await Request(center, null, Coded(item, 1m, 100m));
        var read = (await Send(new GetPurchaseRequest(id))).Header.RowVersion;
        await Send(new SavePurchaseRequest(id, null, center, null, null, Needed, 1, null, [Coded(item, 1m, 9000m)], read), Database.BuyerId);

        // Ciorna salvată între citire și trimitere: valoarea veche (100) ar ocoli pragul de 5.000, deci trimiterea e refuzată (53014).
        var stale = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => WithService<IPurchaseRequestStore, PurchaseRequestDecided>(
            s => s.SubmitAsync(Database.CompanyId, id, "RF-TEST", 100m, 100m, read, Database.BuyerId, Ct)));
        Assert.Equal(53014, stale.Number);

        // Valoarea nu se scrie din altă firmă (53017).
        var foreign = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => WithService<IPurchaseRequestStore, byte[]>(
            s => s.SetValueAsync(Database.CompanyId + 1000, id, 1m, Ct)));
        Assert.Equal(53017, foreign.Number);
        var header = (await Send(new GetPurchaseRequest(id))).Header;
        Assert.Equal((PurchaseRequestStatus.Draft, null, 9000m), (header.Status, header.Number, header.EstimatedValueRon));
    }
}
