using Erp.Core.Contracts;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Buyers;
using Erp.Purchasing.Application.Catalog;
using Erp.Purchasing.Application.Import;
using Erp.Purchasing.Application.Analysis;
using Erp.Purchasing.Application.Needs;
using Erp.Purchasing.Application.Quotations;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Prices;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Application.Requests;
using Erp.Purchasing.Application.Returns;
using Erp.Purchasing.Application.Suppliers;
using Erp.Purchasing.Application.Settings;
using Erp.Purchasing.Contracts;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Erp.Purchasing.Api;

public static class PurchasingApiRegistration
{
    /// <summary>Endpoint-urile Achizitiilor, subtiri (NET-03): cererea merge direct in MediatR; firma e cea curenta (antetul cererii).</summary>
    public static IEndpointRouteBuilder MapPurchasingApi(this IEndpointRouteBuilder endpoints)
    {
        var purchasing = endpoints.MapGroup("/api/purchasing").WithTags("Purchasing");
        MapSettings(purchasing);
        MapBuyers(purchasing);
        MapSuppliers(purchasing);
        MapCatalog(purchasing);
        MapPrices(purchasing);
        MapOrders(purchasing);
        MapApprovals(purchasing);
        MapReceipts(purchasing);
        return endpoints;
    }

    // Configurare › Achizitii (02.04, A1 3.7; macheta a1-06).
    private static void MapSettings(RouteGroupBuilder purchasing)
    {
        purchasing.MapGet("/settings", (ISender sender, CancellationToken ct) => sender.Send(new GetPurchaseSettings(), ct))
            .WithName("GetPurchaseSettings").Produces<PurchaseSettingsDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapPut("/settings", (SavePurchaseSettings body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SavePurchaseSettings").Saves();
        // Marcajul de achizitie al articolului (A5 regula 3, A6 4.3), pe fisa articolului.
        purchasing.MapGet("/items/{itemId:int}/purchase-settings", (int itemId, ISender sender, CancellationToken ct) => sender.Send(new GetItemPurchaseSettings(itemId), ct))
            .WithName("GetItemPurchaseSettings").Produces<ItemPurchaseSettingsDto>().ProducesProblem(StatusCodes.Status404NotFound);
        purchasing.MapPut("/items/{itemId:int}/purchase-settings", (int itemId, SaveItemPurchaseSettings body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { ItemId = itemId }, ct)).WithName("SaveItemPurchaseSettings").Produces<ItemPurchaseSettingsDto>().ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    // Achizitorii responsabili (A1 3.8).
    private static void MapBuyers(RouteGroupBuilder purchasing)
    {
        purchasing.MapGet("/buyers", ([AsParameters] GetBuyerAssignments query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetBuyerAssignments").Produces<IReadOnlyList<BuyerAssignmentDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapPost("/buyers", (SaveBuyerAssignment body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateBuyerAssignment").Saves();
        purchasing.MapPut("/buyers/{id:int}", (int id, SaveBuyerAssignment body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateBuyerAssignment").Saves();
        purchasing.MapDelete("/buyers/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new DeleteBuyerAssignment(id), ct))
            .WithName("DeleteBuyerAssignment").Produces<bool>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
    }

    // Conditiile comerciale ale furnizorilor (A1 3.4; tab-ul Achizitii din fisa partenerului).
    private static void MapSuppliers(RouteGroupBuilder purchasing)
    {
        purchasing.MapGet("/supplier-terms", ([AsParameters] GetSupplierTermsList query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetSupplierTermsList").Produces<IReadOnlyList<SupplierTermsDetail>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/supplier-terms/{partnerId:int}", (int partnerId, ISender sender, CancellationToken ct) => sender.Send(new GetSupplierTerms(partnerId), ct))
            .WithName("GetSupplierTerms").Produces<SupplierTermsDetail>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status400BadRequest);
        purchasing.MapPut("/supplier-terms/{partnerId:int}", (int partnerId, SaveSupplierTerms body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { PartnerId = partnerId }, ct))
            .WithName("SaveSupplierTerms").Saves();
    }

    // Catalogul furnizorului, regulile de potrivire pe denumire si maparea UM (A1 3.5, 4.3).
    private static void MapCatalog(RouteGroupBuilder purchasing)
    {
        purchasing.MapGet("/supplier-items", ([AsParameters] GetSupplierItems query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetSupplierItems").Produces<IReadOnlyList<SupplierItemRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapPost("/supplier-items", (SaveSupplierItem body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateSupplierItem").Saves();
        purchasing.MapPut("/supplier-items/{id:int}", (int id, SaveSupplierItem body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateSupplierItem").Saves();
        purchasing.MapPost("/supplier-items/{id:int}/active", (int id, SetActiveBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new SetSupplierItemActive(id, body.IsActive), ct))
            .WithName("SetSupplierItemActive").Produces<bool>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/supplier-items/match", (MatchSupplierLines body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("MatchSupplierLines").Produces<IReadOnlyList<MatchResult>>().ProducesProblem(StatusCodes.Status403Forbidden);

        purchasing.MapGet("/supplier-match-rules", ([AsParameters] GetMatchRules query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetMatchRules").Produces<IReadOnlyList<MatchRuleDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapPost("/supplier-match-rules", (SaveMatchRule body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateMatchRule").Saves();
        purchasing.MapPut("/supplier-match-rules/{id:int}", (int id, SaveMatchRule body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateMatchRule").Saves();
        purchasing.MapDelete("/supplier-match-rules/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new DeleteMatchRule(id), ct))
            .WithName("DeleteMatchRule").Produces<bool>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);

        purchasing.MapGet("/cost-targets", (ISender sender, CancellationToken ct) => sender.Send(new GetCostTargets(), ct))
            .WithName("GetCostTargets").Produces<IReadOnlyList<CostTargetDto>>().ProducesProblem(StatusCodes.Status403Forbidden);

        purchasing.MapGet("/supplier-uom-maps", ([AsParameters] GetUomMaps query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetUomMaps").Produces<IReadOnlyList<UomMapDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapPost("/supplier-uom-maps", (SaveUomMap body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateUomMap").Saves();
        purchasing.MapPut("/supplier-uom-maps/{id:int}", (int id, SaveUomMap body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateUomMap").Saves();
        purchasing.MapDelete("/supplier-uom-maps/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new DeleteUomMap(id), ct))
            .WithName("DeleteUomMap").Produces<bool>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
    }

    // Preturile furnizorilor, importurile din Excel si propunerea de pret (A1 3.6, 4.4).
    private static void MapPrices(RouteGroupBuilder purchasing)
    {
        purchasing.MapGet("/price-lists", ([AsParameters] GetSupplierPriceLists query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetSupplierPriceLists").Produces<IReadOnlyList<PriceListRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/price-lists/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetSupplierPriceList(id), ct))
            .WithName("GetSupplierPriceList").Produces<PriceListDetail>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        purchasing.MapPost("/price-lists", (SaveSupplierPriceList body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateSupplierPriceList").Saves();
        purchasing.MapPut("/price-lists/{id:int}", (int id, SaveSupplierPriceList body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateSupplierPriceList").Saves();
        purchasing.MapPost("/price-lists/{id:int}/activate", (int id, ISender sender, CancellationToken ct) => sender.Send(new ActivateSupplierPriceList(id), ct))
            .WithName("ActivateSupplierPriceList").Produces<PriceListChange>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/price-lists/{id:int}/close", (int id, CloseBody body, ISender sender, CancellationToken ct) => sender.Send(new CloseSupplierPriceList(id, body.ClosedOn), ct))
            .WithName("CloseSupplierPriceList").Produces<PriceListChange>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        purchasing.MapDelete("/price-lists/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new DeleteSupplierPriceList(id), ct))
            .WithName("DeleteSupplierPriceList").Produces<bool>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        purchasing.MapPost("/price-lists/propose", (ProposeSupplierPrices body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("ProposeSupplierPrices").Produces<IReadOnlyList<ProposedPrice?>>().ProducesProblem(StatusCodes.Status403Forbidden);

        purchasing.MapGet("/supplier-items/import-template", (ISender sender, CancellationToken ct) => sender.Send(new GetSupplierCatalogImportTemplate(), ct))
            .WithName("GetSupplierCatalogImportTemplate").Produces<ImportFile>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapPost("/supplier-items/import", (ImportSupplierCatalog body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("ImportSupplierCatalog").Produces<SupplierImportDto>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/price-lists/import-template", (ISender sender, CancellationToken ct) => sender.Send(new GetSupplierPriceImportTemplate(), ct))
            .WithName("GetSupplierPriceImportTemplate").Produces<ImportFile>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapPost("/price-lists/import", (ImportSupplierPriceList body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("ImportSupplierPriceList").Produces<SupplierImportDto>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    /// <summary>Corpul cererii de inchidere a unei liste de preturi la o data.</summary>
    public sealed record CloseBody(DateOnly ClosedOn);

    /// <summary>Corpul cererii de activare/dezactivare a unui rand de catalog.</summary>
    // Comenzile la furnizor (A3 3–4): registrul cu vederile si contoarele lor, fisa, salvarea, trimiterea spre aprobare, retragerea, stergerea ciornei si trimiterea catre furnizor.
    private static void MapOrders(RouteGroupBuilder purchasing)
    {
        purchasing.MapGet("/orders", ([AsParameters] SearchPurchaseOrders query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("SearchPurchaseOrders").Produces<CostSourcePage<PurchaseOrderRow>>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/orders/counters", (ISender sender, CancellationToken ct) => sender.Send(new GetPurchaseOrderCounters(), ct))
            .WithName("GetPurchaseOrderCounters").Produces<IReadOnlyList<ListCounter>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/orders/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetPurchaseOrder(id), ct))
            .WithName("GetPurchaseOrder").Produces<PurchaseOrderDetail>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        purchasing.MapGet("/orders/{id:long}/pdf", async (long id, ISender sender, CancellationToken ct) =>
            {
                var file = await sender.Send(new GetPurchaseOrderPdf(id), ct);
                return Results.File(file.Content, "application/pdf", file.FileName);
            })
            .WithName("GetPurchaseOrderPdf").Produces(StatusCodes.Status200OK).ProducesProblem(StatusCodes.Status404NotFound);
        purchasing.MapPost("/orders/price-proposals", (ProposeOrderPrices body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("ProposeOrderPrices").Produces<IReadOnlyList<ProposedPrice?>>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapPost("/orders/amounts-preview", (PreviewOrderAmounts body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("PreviewOrderAmounts").Produces<OrderAmounts>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapPost("/orders/{id:long}/confirmation/preview", (long id, PreviewOrderConfirmation body, ISender sender, CancellationToken ct) => sender.Send(body with { OrderId = id }, ct))
            .WithName("PreviewOrderConfirmation").Produces<IReadOnlyList<ConfirmedPriceCheck>>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        purchasing.MapGet("/orders/{id:long}/award", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetPurchaseOrderAward(id), ct))
            .WithName("GetPurchaseOrderAward").Produces<IReadOnlyList<OrderAwardRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapPost("/orders", (SavePurchaseOrder body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null, RowVersion = null }, ct))
            .WithName("CreatePurchaseOrder").SavesOrder();
        purchasing.MapPut("/orders/{id:long}", (long id, SavePurchaseOrder body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdatePurchaseOrder").SavesOrder();
        purchasing.MapPost("/orders/{id:long}/submit", (long id, ISender sender, CancellationToken ct) => sender.Send(new SubmitPurchaseOrder(id), ct))
            .WithName("SubmitPurchaseOrder").Produces<PurchaseOrderSubmitted>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/orders/{id:long}/withdraw", (long id, ReasonBody body, ISender sender, CancellationToken ct) => sender.Send(new WithdrawPurchaseOrder(id, body.Reason), ct))
            .WithName("WithdrawPurchaseOrder").Produces<PurchaseOrderWithdrawn>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapDelete("/orders/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new DeletePurchaseOrder(id), ct))
            .WithName("DeletePurchaseOrder").Produces<bool>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/orders/{id:long}/send", (long id, ISender sender, CancellationToken ct) => sender.Send(new SendPurchaseOrder(id), ct))
            .WithName("SendPurchaseOrder").Produces<PurchaseOrderSent>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/orders/{id:long}/confirmation", (long id, ConfirmationBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new RecordOrderConfirmation(id, body.SupplierRef, body.Source ?? 1, body.Lines), ct))
            .WithName("RecordOrderConfirmation").Produces<OrderConfirmed>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/orders/{id:long}/revise", (long id, RevisePurchaseOrder body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("RevisePurchaseOrder").Produces<PurchaseOrderRevised>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapGet("/orders/{id:long}/revisions", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetPurchaseOrderRevisions(id), ct))
            .WithName("GetPurchaseOrderRevisions").Produces<IReadOnlyList<PurchaseOrderRevisionRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/orders/{id:long}/revisions/{revision:int}", async (long id, int revision, ISender sender, CancellationToken ct) =>
                Results.Json(await sender.Send(new GetPurchaseOrderRevisionSnapshot(id, (short)revision), ct).ConfigureAwait(false)))
            .WithName("GetPurchaseOrderRevisionSnapshot").Produces<string>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        purchasing.MapPost("/orders/{id:long}/close", (long id, CloseLineBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new ClosePurchaseOrderLine(id, body.LineId, body.Reason, body.SupplierFault ?? true), ct))
            .WithName("ClosePurchaseOrderLine").Produces<StateRefresh>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/orders/{id:long}/lines/{lineId:long}/reopen", (long id, long lineId, ISender sender, CancellationToken ct) =>
                sender.Send(new ReopenPurchaseOrderLine(id, lineId), ct))
            .WithName("ReopenPurchaseOrderLine").Produces<StateRefresh>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        purchasing.MapPost("/orders/{id:long}/cancel", (long id, ReasonBody body, ISender sender, CancellationToken ct) => sender.Send(new CancelPurchaseOrder(id, body.Reason ?? string.Empty), ct))
            .WithName("CancelPurchaseOrder").Produces<PurchaseOrderCancelled>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapGet("/orders/{id:long}/approval-plan", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetApprovalPlan(id), ct))
            .WithName("GetPurchaseOrderApprovalPlan").Produces<ApprovalPlan>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
    }

    // Aprobarile comune referatelor si comenzilor (A2 3.2): „De rezolvat”, decizia si regulile (ecranul a2-06).
    private static void MapApprovals(RouteGroupBuilder purchasing)
    {
        purchasing.MapGet("/approvals/pending", (ISender sender, CancellationToken ct) => sender.Send(new GetPendingApprovals(), ct))
            .WithName("GetPendingApprovals").Produces<IReadOnlyList<PendingApprovalDto>>();
        purchasing.MapPost("/approvals/decide", (DecidePurchaseApproval body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("DecidePurchaseApproval").Produces<ApprovalDecided>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapGet("/approval-rules", ([AsParameters] GetApprovalRules query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetApprovalRules").Produces<IReadOnlyList<PurchaseApprovalRuleDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/approval-rules/approvers", (ISender sender, CancellationToken ct) => sender.Send(new GetPurchaseApproverOptions(), ct))
            .WithName("GetPurchaseApproverOptions").Produces<PurchaseApproverOptionsDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapPut("/approval-rules", (SavePurchaseApprovalRules body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SavePurchaseApprovalRules").Produces<int>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
    }

    public sealed record ReasonBody(string? Reason);

    public sealed record CloseLineBody(long? LineId, string Reason, bool? SupplierFault = null);

    public sealed record CloseRequestLineBody(string Reason);

    public sealed record ConfirmationBody(string? SupplierRef, byte? Source, IReadOnlyList<ConfirmLineInput> Lines);

    public sealed record SetActiveBody(bool IsActive);

    // Recepția (02.04, A4 6): avizul furnizorului, NIR-ul și „recepționat și nefacturat” (408).
    private static void MapReceipts(RouteGroupBuilder purchasing)
    {
        purchasing.MapGet("/delivery-notes", ([AsParameters] ListSupplierDeliveryNotes query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("ListSupplierDeliveryNotes").Produces<IReadOnlyList<DeliveryNoteRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/delivery-notes/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetSupplierDeliveryNote(id), ct))
            .WithName("GetSupplierDeliveryNote").Produces<DeliveryNoteDetail>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        purchasing.MapPost("/delivery-notes", (SaveSupplierDeliveryNote body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null, RowVersion = null }, ct))
            .WithName("CreateSupplierDeliveryNote").Produces<DeliveryNoteSaved>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPut("/delivery-notes/{id:long}", (long id, SaveSupplierDeliveryNote body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateSupplierDeliveryNote").Produces<DeliveryNoteSaved>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/delivery-notes/generate", (GenerateSupplierDeliveryNote body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("GenerateSupplierDeliveryNote").Produces<DeliveryNoteSaved>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/delivery-notes/{id:long}/cancel", (long id, ISender sender, CancellationToken ct) => sender.Send(new CancelSupplierDeliveryNote(id), ct))
            .WithName("CancelSupplierDeliveryNote").Produces<bool>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        // „Recepții de azi” (a4-01): NIR-urile în lucru, cele validate azi pe monede și ultimele 10, din gestiunile utilizatorului.
        purchasing.MapGet("/receipts/today", (ISender sender, CancellationToken ct) => sender.Send(new GetGoodsReceiptsToday(), ct))
            .WithName("GetGoodsReceiptsToday").Produces<GoodsReceiptToday>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/receipts/not-invoiced", (DateOnly asOf, ISender sender, CancellationToken ct) => sender.Send(new GetReceivedNotInvoiced(asOf), ct))
            .WithName("GetReceivedNotInvoiced").Produces<IReadOnlyList<ReceivedNotInvoicedRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/receipts/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetGoodsReceipt(id), ct))
            .WithName("GetGoodsReceipt").Produces<GoodsReceiptDetail>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        purchasing.MapPost("/receipts/amounts-preview", (PreviewReceiptAmounts body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("PreviewReceiptAmounts").Produces<IReadOnlyList<ReceiptLineAmounts>>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapPost("/receipts", (SaveGoodsReceipt body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null, RowVersion = null }, ct))
            .WithName("CreateGoodsReceipt").Produces<GoodsReceiptSaved>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPut("/receipts/{id:long}", (long id, SaveGoodsReceipt body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateGoodsReceipt").Produces<GoodsReceiptSaved>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/receipts/generate", (GenerateGoodsReceipt body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("GenerateGoodsReceipt").Produces<IReadOnlyList<GoodsReceiptSaved>>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapGet("/receipts/{id:long}/retail", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetReceiptRetailView(id), ct))
            .WithName("GetReceiptRetailView").Produces<ReceiptRetailView>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        purchasing.MapPost("/receipts/{id:long}/validate", (long id, bool? confirmNegativeMarkup, ISender sender, CancellationToken ct) =>
                sender.Send(new ValidateGoodsReceipt(id, confirmNegativeMarkup ?? false), ct))
            .WithName("ValidateGoodsReceipt").Produces<GoodsReceiptValidated>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/receipts/{id:long}/cancel", (long id, ISender sender, CancellationToken ct) => sender.Send(new CancelGoodsReceipt(id), ct))
            .WithName("CancelGoodsReceipt").Produces<bool>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        // Facturile de furnizor (A5.1): din NIR-uri sau din comanda (asistentul de generare) ori fara sursa, validate cu partida in F3 si contarea.
        // Registrul de pe ecran (a5-05): pe pagini, cu căutare.
        purchasing.MapGet("/invoices/register", ([AsParameters] SearchSupplierInvoices query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("SearchSupplierInvoices").Produces<CostSourcePage<SupplierInvoiceRow>>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/invoices/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetSupplierInvoice(id), ct))
            .WithName("GetSupplierInvoice").Produces<SupplierInvoiceDetail>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        purchasing.MapPost("/invoices", (SaveSupplierInvoice body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null, RowVersion = null }, ct))
            .WithName("CreateSupplierInvoice").Produces<SupplierInvoiceSaved>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/invoices/preview", (PreviewSupplierInvoice body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("PreviewSupplierInvoice").Produces<InvoicePreview>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPut("/invoices/{id:long}", (long id, SaveSupplierInvoice body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateSupplierInvoice").Produces<SupplierInvoiceSaved>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/invoices/generate", (GenerateSupplierInvoice body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("GenerateSupplierInvoice").Produces<SupplierInvoiceSaved>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/invoices/{id:long}/validate", (long id, InvoiceReceiptInput? receipt, ISender sender, CancellationToken ct) =>
                sender.Send(new ValidateSupplierInvoice(id, receipt), ct))
            .WithName("ValidateSupplierInvoice").Produces<SupplierInvoiceValidated>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/invoices/{id:long}/cancel", (long id, ISender sender, CancellationToken ct) => sender.Send(new CancelSupplierInvoice(id), ct))
            .WithName("CancelSupplierInvoice").Produces<bool>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        // Inbox-ul e-Factura (A5.4, 4.1): incarcarea manuala a XML-ului sau a arhivei SPV, potrivirea, inregistrarea, legarea, ignorarea.
        purchasing.MapGet("/inbox", ([AsParameters] ListInboxItems query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("ListInboxItems").Produces<IReadOnlyList<InboxItemRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/inbox/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetInboxItem(id), ct))
            .WithName("GetInboxItem").Produces<InboxItemDetail>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        purchasing.MapPost("/inbox/import", (ImportEInvoices body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("ImportEInvoices").Produces<InboxImportResult>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/inbox/{id:long}/refresh", (long id, ISender sender, CancellationToken ct) => sender.Send(new RefreshInboxItem(id), ct))
            .WithName("RefreshInboxItem").Produces<InboxItemDetail>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/inbox/{id:long}/lines/match", (long id, MatchInboxLines body, ISender sender, CancellationToken ct) => sender.Send(body with { ItemId = id }, ct))
            .WithName("MatchInboxLines").Produces<InboxItemDetail>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/inbox/{id:long}/register", (long id, int? warehouseId, ISender sender, CancellationToken ct) => sender.Send(new RegisterInboxItem(id, warehouseId), ct))
            .WithName("RegisterInboxItem").Produces<SupplierInvoiceSaved>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/inbox/{id:long}/link", (long id, LinkInboxItem body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("LinkInboxItem").Produces<bool>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/inbox/{id:long}/ignore", (long id, IgnoreInboxItem body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("IgnoreInboxItem").Produces<bool>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

        // Avansurile, notele de credit si stornarea interna (A5.3, 4.9, 4.11).
        purchasing.MapPost("/invoices/credit-notes/generate", (GenerateSupplierCreditNote body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("GenerateSupplierCreditNote").Produces<SupplierInvoiceSaved>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/invoices/credit-notes/rebate", (GenerateSupplierRebateNote body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("GenerateSupplierRebateNote").Produces<SupplierInvoiceSaved>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/invoices/advance", (CreateAdvanceInvoice body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("CreateAdvanceInvoice").Produces<SupplierInvoiceSaved>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/invoices/{id:long}/reverse", (long id, ReverseSupplierInvoice body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("ReverseSupplierInvoice").Produces<SupplierInvoiceValidated>().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

        // Potrivirea, blocarea la plata si aprobarea facturii (A5.2, 4.4, 4.5).
        purchasing.MapPost("/invoices/{id:long}/matches/{matchId:long}/decide", (long id, long matchId, DecideInvoiceDifference body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { InvoiceId = id, MatchId = matchId }, ct))
            .WithName("DecideInvoiceDifference").Produces<InvoiceMatchStatus>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/invoices/{id:long}/lines/{lineId:long}/kind", (long id, long lineId, SetSupplierInvoiceLineKind body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { InvoiceId = id, LineId = lineId }, ct))
            .WithName("SetSupplierInvoiceLineKind").Produces<InvoiceLineKind>().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/invoices/{id:long}/payment-block", (long id, SetSupplierInvoicePaymentBlock body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("SetSupplierInvoicePaymentBlock").Produces<byte?>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        // Necesarul de aprovizionare (A2 3.3, 4.2, 4.3).
        purchasing.MapGet("/needs", (byte? status, ISender sender, CancellationToken ct) => sender.Send(new ListPurchaseNeeds(status), ct))
            .WithName("ListPurchaseNeeds").Produces<IReadOnlyList<PurchaseNeedRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/needs/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetPurchaseNeed(id), ct))
            .WithName("GetPurchaseNeed").Produces<PurchaseNeedDetail>().ProducesProblem(StatusCodes.Status404NotFound);
        purchasing.MapPost("/needs/calculate", (CalculatePurchaseNeed body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("CalculatePurchaseNeed").Produces<long>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPut("/needs/lines/{lineId:long}", (long lineId, SavePurchaseNeedLine body, ISender sender, CancellationToken ct) => sender.Send(body with { LineId = lineId }, ct))
            .WithName("SavePurchaseNeedLine").Produces<int>().ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/needs/lines/{lineId:long}/code", (long lineId, CodePurchaseNeedLine body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { LineId = lineId }, ct))
            .WithName("CodePurchaseNeedLine").Produces<long>().ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/needs/{id:long}/validate", async (long id, ISender sender, CancellationToken ct) =>
                Results.Json(await sender.Send(new ValidatePurchaseNeed(id), ct).ConfigureAwait(false)))
            .WithName("ValidatePurchaseNeed").Produces<string>().ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/needs/{id:long}/orders", (long id, ISender sender, CancellationToken ct) => sender.Send(new GenerateOrdersFromNeed(id), ct))
            .WithName("GenerateOrdersFromNeed").Produces<NeedGenerated>().ProducesProblem(StatusCodes.Status409Conflict);

        // Drumul documentului si al liniei, jurnalul de exceptii (A7 3.4, 3.5).
        purchasing.MapGet("/trace", ([AsParameters] GetDocumentTrace query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetDocumentTrace").Produces<DocumentTraceDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/order-lines/{id:long}/trace", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetOrderLineTrace(id), ct))
            .WithName("GetOrderLineTrace").Produces<OrderLineTraceDto>().ProducesProblem(StatusCodes.Status404NotFound);
        purchasing.MapGet("/exceptions", ([AsParameters] ListExceptionLog query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("ListExceptionLog").Produces<IReadOnlyList<ExceptionLogRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/exceptions/by-approver", ([AsParameters] GetExceptionsByApprover query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetExceptionsByApprover").Produces<IReadOnlyList<ApproverExceptionRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/exceptions/repeated", ([AsParameters] GetRepeatedExceptions query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetRepeatedExceptions").Produces<IReadOnlyList<RepeatedExceptionRow>>().ProducesProblem(StatusCodes.Status403Forbidden);

        // Performanta furnizorilor (A7 3.2, 4.1).
        purchasing.MapPost("/performance/build", (BuildSupplierPerformance body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("BuildSupplierPerformance").Produces<BuildPerformanceResult>().ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapGet("/performance", ([AsParameters] ListSupplierPerformance query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("ListSupplierPerformance").Produces<IReadOnlyList<SupplierRankingRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/performance/{partnerId:int}", (int partnerId, DateOnly? from, DateOnly? to, ISender sender, CancellationToken ct) =>
                sender.Send(new GetSupplierPerformance(partnerId, from, to), ct))
            .WithName("GetSupplierPerformance").Produces<SupplierPerformanceDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/performance-settings", (ISender sender, CancellationToken ct) => sender.Send(new GetPerformanceSettings(), ct))
            .WithName("GetPerformanceSettings").Produces<PerformanceSettingsDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapPut("/performance-settings", (SavePerformanceSettings body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SavePerformanceSettings").Produces<byte[]>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapGet("/evaluation-criteria", (ISender sender, CancellationToken ct) => sender.Send(new GetEvaluationCriteria(), ct))
            .WithName("GetEvaluationCriteria").Produces<IReadOnlyList<EvaluationCriterionDefDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapPut("/evaluation-criteria", (SaveEvaluationCriteria body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveEvaluationCriteria").Produces<int>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapGet("/lead-time-proposals", (byte? status, ISender sender, CancellationToken ct) => sender.Send(new ListLeadTimeProposals(status ?? 1), ct))
            .WithName("ListLeadTimeProposals").Produces<IReadOnlyList<LeadTimeProposalDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapPost("/lead-time-proposals/{id:long}/decide", (long id, DecideLeadTimeProposal body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("DecideLeadTimeProposal").Produces<int>().ProducesProblem(StatusCodes.Status409Conflict);

        // Analiza achizitiilor, tabloul de bord, catalogul rapoartelor (A7 3.7, 3.8, 10).
        purchasing.MapGet("/analysis/spend", ([AsParameters] GetSpendAnalysis query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetSpendAnalysis").Produces<IReadOnlyList<SpendRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/analysis/price-history", ([AsParameters] GetPriceHistory query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetPriceHistory").Produces<PriceHistoryDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/analysis/dependency", ([AsParameters] GetSupplierDependency query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetSupplierDependency").Produces<IReadOnlyList<DependencyRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/analysis/spend-comparison", ([AsParameters] GetSpendComparison query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetSpendComparison").Produces<SpendComparisonDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/analysis/payment-terms", ([AsParameters] GetPaymentTermAnalysis query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetPaymentTermAnalysis").Produces<IReadOnlyList<PaymentTermRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/dashboard", (ISender sender, CancellationToken ct) => sender.Send(new GetPurchasingDashboard(), ct))
            .WithName("GetPurchasingDashboard").Produces<PurchasingDashboard>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/reports", (ISender sender, CancellationToken ct) => sender.Send(new ListPurchaseReports(), ct))
            .WithName("ListPurchaseReports").Produces<IReadOnlyList<PurchaseReportDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/reports/{code}/export", async (string code, DateOnly? from, DateOnly? to, ReportFormat? format, ISender sender, CancellationToken ct) =>
            {
                var file = await sender.Send(new ExportPurchaseReport(code, from, to, format ?? ReportFormat.Excel), ct);
                return Results.File(file.Content, file.ContentType, file.FileName);
            })
            .WithName("ExportPurchaseReport").Produces(StatusCodes.Status200OK).ProducesValidationProblem();

        // Evaluarea furnizorilor (A7 3.3, 4.2).
        purchasing.MapGet("/evaluations", (byte? status, ISender sender, CancellationToken ct) => sender.Send(new ListSupplierEvaluations(status), ct))
            .WithName("ListSupplierEvaluations").Produces<IReadOnlyList<SupplierEvaluationRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/evaluations/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetSupplierEvaluation(id), ct))
            .WithName("GetSupplierEvaluation").Produces<SupplierEvaluationDetail>().ProducesProblem(StatusCodes.Status404NotFound);
        purchasing.MapPost("/evaluations", (CreateSupplierEvaluation body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("CreateSupplierEvaluation").Produces<long>().ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/evaluations/score-preview", (PreviewEvaluationScore body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("PreviewEvaluationScore").Produces<EvaluationScorePreview>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapPost("/evaluations/campaigns", (LaunchEvaluationCampaign body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("LaunchEvaluationCampaign").Produces<EvaluationCampaignLaunched>().ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPut("/evaluations/{id:long}", (long id, SaveSupplierEvaluation body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("SaveSupplierEvaluation").Produces<EvaluationHeaderDto>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/evaluations/{id:long}/refresh", (long id, ISender sender, CancellationToken ct) => sender.Send(new RefreshEvaluationIndicators(id), ct))
            .WithName("RefreshEvaluationIndicators").Produces<int>().ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/evaluations/{id:long}/submit", async (long id, ISender sender, CancellationToken ct) =>
                Results.Json(await sender.Send(new SubmitSupplierEvaluation(id), ct).ConfigureAwait(false)))
            .WithName("SubmitSupplierEvaluation").Produces<string>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/evaluations/{id:long}/approve", (long id, ISender sender, CancellationToken ct) => sender.Send(new ApproveSupplierEvaluation(id), ct))
            .WithName("ApproveSupplierEvaluation").Produces<DateOnly>().ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/evaluations/{id:long}/return", (long id, ReturnSupplierEvaluation body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("ReturnSupplierEvaluation").Produces<int>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/evaluations/{id:long}/send", (long id, ISender sender, CancellationToken ct) => sender.Send(new SendSupplierEvaluation(id), ct))
            .WithName("SendSupplierEvaluation").Produces<SupplierEvaluationSent>().ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        // Cererile de oferta, ofertele, compararea si atribuirea (A2 3.4–3.5.1, 4.4–4.6).
        purchasing.MapGet("/rfqs", (byte? status, ISender sender, CancellationToken ct) => sender.Send(new ListRfqs(status), ct))
            .WithName("ListRfqs").Produces<IReadOnlyList<RfqRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/rfqs/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetRfq(id), ct))
            .WithName("GetRfq").Produces<RfqDetail>().ProducesProblem(StatusCodes.Status404NotFound);
        purchasing.MapPost("/rfqs", (SaveRfq body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateRfq").Produces<long>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPut("/rfqs/{id:long}", (long id, SaveRfq body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateRfq").Produces<long>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/needs/{id:long}/rfqs", (long id, ISender sender, CancellationToken ct) => sender.Send(new GenerateRfqFromNeed(id), ct))
            .WithName("GenerateRfqFromNeed").Produces<IReadOnlyList<long>>().ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/rfqs/{id:long}/suppliers", (long id, InviteRfqSupplier body, ISender sender, CancellationToken ct) => sender.Send(body with { RfqId = id }, ct))
            .WithName("InviteRfqSupplier").Produces<int>().ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/rfqs/{id:long}/send", (long id, ISender sender, CancellationToken ct) => sender.Send(new SendRfq(id), ct))
            .WithName("SendRfq").Produces<RfqSent>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/rfqs/{id:long}/decline", (long id, DeclineRfq body, ISender sender, CancellationToken ct) => sender.Send(body with { RfqId = id }, ct))
            .WithName("DeclineRfq").Produces<int>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/rfqs/{id:long}/cancel", (long id, CancelRfq body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("CancelRfq").Produces<int>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapGet("/rfqs/{id:long}/response-file/{partnerId:int}", async (long id, int partnerId, ISender sender, CancellationToken ct) =>
            {
                var file = await sender.Send(new GetRfqResponseFile(id, partnerId), ct);
                return Results.File(file.Content, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", file.FileName);
            })
            .WithName("GetRfqResponseFile").Produces(StatusCodes.Status200OK).ProducesProblem(StatusCodes.Status404NotFound);
        purchasing.MapGet("/rfqs/{id:long}/pdf/{partnerId:int}", async (long id, int partnerId, ISender sender, CancellationToken ct) =>
            {
                var file = await sender.Send(new GetRfqPdf(id, partnerId), ct);
                return Results.File(file.Content, "application/pdf", file.FileName);
            })
            .WithName("GetRfqPdf").Produces(StatusCodes.Status200OK).ProducesProblem(StatusCodes.Status404NotFound);
        purchasing.MapPost("/rfqs/{id:long}/comparison", (long id, GetQuotationComparison body, ISender sender, CancellationToken ct) => sender.Send(body with { RfqId = id }, ct))
            .WithName("GetQuotationComparison").Produces<QuotationComparison>().ProducesProblem(StatusCodes.Status404NotFound);
        purchasing.MapPost("/rfqs/{id:long}/award", (long id, SaveRfqAward body, ISender sender, CancellationToken ct) => sender.Send(body with { RfqId = id }, ct))
            .WithName("SaveRfqAward").Produces<QuotationComparison>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/rfqs/{id:long}/orders", (long id, ISender sender, CancellationToken ct) => sender.Send(new GenerateOrdersFromAward(id), ct))
            .WithName("GenerateOrdersFromAward").Produces<AwardGenerated>().ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapGet("/quotations", (long? rfqId, int? partnerId, ISender sender, CancellationToken ct) => sender.Send(new ListSupplierQuotations(rfqId, partnerId), ct))
            .WithName("ListSupplierQuotations").Produces<IReadOnlyList<QuotationRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/quotations/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetSupplierQuotation(id), ct))
            .WithName("GetSupplierQuotation").Produces<QuotationDetail>().ProducesProblem(StatusCodes.Status404NotFound);
        purchasing.MapPost("/quotations", (SaveSupplierQuotation body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateSupplierQuotation").Produces<QuotationSaved>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPut("/quotations/{id:long}", (long id, SaveSupplierQuotation body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateSupplierQuotation").Produces<QuotationSaved>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/quotations/import", (ImportSupplierQuotation body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("ImportSupplierQuotation").Produces<QuotationSaved>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/quotations/{id:long}/extend", (long id, ExtendSupplierQuotation body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("ExtendSupplierQuotation").Produces<int>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/quotations/{id:long}/price-list", (long id, CreatePriceListFromQuotation body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { QuotationId = id }, ct))
            .WithName("CreatePriceListFromQuotation").Produces<PurchasingSaved>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status409Conflict);

        // Referatele de necesitate (A2 3.1, 3.2).
        purchasing.MapGet("/requests", (bool? onlyMine, PurchaseRequestStatus? status, ISender sender, CancellationToken ct) =>
                sender.Send(new ListPurchaseRequests(onlyMine ?? true, status), ct))
            .WithName("ListPurchaseRequests").Produces<IReadOnlyList<PurchaseRequestRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/requests/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetPurchaseRequest(id), ct))
            .WithName("GetPurchaseRequest").Produces<PurchaseRequestDetail>().ProducesProblem(StatusCodes.Status404NotFound);
        purchasing.MapPost("/requests/value-preview", (PreviewRequestValue body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("PreviewRequestValue").Produces<RequestValue>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapPost("/requests", (SavePurchaseRequest body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null, RowVersion = null }, ct))
            .WithName("CreatePurchaseRequest").Produces<PurchasingDocumentSaved>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapPut("/requests/{id:long}", (long id, SavePurchaseRequest body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdatePurchaseRequest").Produces<PurchasingDocumentSaved>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/requests/{id:long}/submit", (long id, ISender sender, CancellationToken ct) => sender.Send(new SubmitPurchaseRequest(id), ct))
            .WithName("SubmitPurchaseRequest").Produces<PurchaseRequestDecided>().ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/requests/{id:long}/withdraw", (long id, ISender sender, CancellationToken ct) => sender.Send(new WithdrawPurchaseRequest(id), ct))
            .WithName("WithdrawPurchaseRequest").Produces<PurchaseRequestDecided>().ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/requests/{id:long}/decide", (long id, DecidePurchaseRequest body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("DecidePurchaseRequest").Produces<PurchaseRequestDecided>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/requests/{id:long}/cancel", (long id, CancelPurchaseRequest body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("CancelPurchaseRequest").Produces<PurchaseRequestDecided>().ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/requests/{id:long}/lines/{lineId:long}/close", (long id, long lineId, CloseRequestLineBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new ClosePurchaseRequestLine(id, lineId, body.Reason), ct))
            .WithName("ClosePurchaseRequestLine").Produces<PurchaseRequestStatus>().ProducesProblem(StatusCodes.Status409Conflict);

        // Importul (A6 4.2–4.6): DVI-ul, ratele vamale, costurile NIR-ului de import, CA-NIR, dosarele.
        purchasing.MapGet("/customs-declarations/register", ([AsParameters] SearchCustomsDeclarations query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("SearchCustomsDeclarations").Produces<CostSourcePage<CustomsDeclarationRow>>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/customs-declarations/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetCustomsDeclaration(id), ct))
            .WithName("GetCustomsDeclaration").Produces<CustomsDeclarationDetail>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        purchasing.MapPost("/customs-declarations/generate", (GenerateCustomsDeclaration body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("GenerateCustomsDeclaration").Produces<CustomsSaved>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPut("/customs-declarations/{id:long}", (long id, SaveCustomsDeclaration body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("SaveCustomsDeclaration").Produces<CustomsSaved>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/customs-declarations/{id:long}/validate", (long id, ISender sender, CancellationToken ct) => sender.Send(new ValidateCustomsDeclaration(id), ct))
            .WithName("ValidateCustomsDeclaration").Produces<CustomsValidated>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/customs-declarations/{id:long}/reverse", (long id, ISender sender, CancellationToken ct) => sender.Send(new ReverseCustomsDeclaration(id), ct))
            .WithName("ReverseCustomsDeclaration").Produces<CustomsValidated>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapGet("/customs-duty-rates", (string? cnCode, ISender sender, CancellationToken ct) => sender.Send(new ListCustomsDutyRates(cnCode), ct))
            .WithName("ListCustomsDutyRates").Produces<IReadOnlyList<DutyRateDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapPost("/customs-duty-rates", (SaveCustomsDutyRate body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveCustomsDutyRate").Produces<int>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/customs-country-groups", (ISender sender, CancellationToken ct) => sender.Send(new ListCustomsCountryGroups(), ct))
            .WithName("ListCustomsCountryGroups").Produces<IReadOnlyList<CountryGroupDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapPost("/customs-country-groups", (SaveCustomsCountryGroup body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveCustomsCountryGroup").Produces<int>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapGet("/receipts/{id:long}/costs", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetReceiptLineCosts(id), ct))
            .WithName("GetReceiptLineCosts").Produces<IReadOnlyList<ReceiptLineCostDto>>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        purchasing.MapPost("/receipts/{id:long}/import-costs", (long id, ApplyImportCosts body, ISender sender, CancellationToken ct) => sender.Send(body with { ReceiptId = id }, ct))
            .WithName("ApplyImportCosts").Produces<IReadOnlyList<ReceiptLineCostDto>>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        // Documentele din care se aleg costurile (a6-02, a6-03): cautate pe server, pe pagini.
        purchasing.MapGet("/cost-sources/invoices", ([AsParameters] SearchCostInvoices query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("SearchCostInvoices").Produces<CostSourcePage<CostSourceInvoice>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/cost-sources/invoices/{id:long}/lines", (long id, ISender sender, CancellationToken ct) => sender.Send(new ListCostInvoiceLines(id), ct))
            .WithName("ListCostInvoiceLines").Produces<IReadOnlyList<CostInvoiceLine>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/cost-sources/customs-declarations", ([AsParameters] SearchCostDeclarations query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("SearchCostDeclarations").Produces<CostSourcePage<CostSourceDeclaration>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/cost-sources/receipts", ([AsParameters] SearchCostReceipts query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("SearchCostReceipts").Produces<CostSourcePage<CostSourceReceipt>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapPost("/landed-costs", (AllocateLandedCost body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("AllocateLandedCost").Produces<LandedCostAllocationDto>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapGet("/landed-costs/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetLandedCostAllocation(id), ct))
            .WithName("GetLandedCostAllocation").Produces<LandedCostAllocationDto>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        purchasing.MapGet("/import-shipments", (bool? openOnly, ISender sender, CancellationToken ct) => sender.Send(new ListImportShipments(openOnly ?? true), ct))
            .WithName("ListImportShipments").Produces<IReadOnlyList<ImportShipmentDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/import-shipments/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetImportShipment(id), ct))
            .WithName("GetImportShipment").Produces<ImportShipmentDto>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        purchasing.MapPost("/import-shipments", (SaveImportShipment body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveImportShipment").Produces<long>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        // Datele de comerț exterior și VIES (A6 4.1, 4.1.1).
        purchasing.MapGet("/invoices/{id:long}/trade", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetSupplierInvoiceTrade(id), ct))
            .WithName("GetSupplierInvoiceTrade").Produces<InvoiceTradeDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapPut("/invoices/{id:long}/trade", (long id, InvoiceTradeSave body, ISender sender, CancellationToken ct) =>
                sender.Send(new SaveSupplierInvoiceTrade(id, body), ct))
            .WithName("SaveSupplierInvoiceTrade").Produces<InvoiceTradeDto>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/invoices/{id:long}/vies", (long id, ISender sender, CancellationToken ct) => sender.Send(new CheckSupplierInvoiceVies(id), ct))
            .WithName("CheckSupplierInvoiceVies").Produces<ViesCheckDto>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapPost("/invoices/{id:long}/keep-reverse-charge", (long id, KeepInvoiceReverseCharge body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { InvoiceId = id }, ct))
            .WithName("KeepInvoiceReverseCharge").Produces<int>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapGet("/vies-checks", (int? partnerId, ISender sender, CancellationToken ct) => sender.Send(new ListViesChecks(partnerId), ct))
            .WithName("ListViesChecks").Produces<IReadOnlyList<ViesCheckDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapPost("/suppliers/{partnerId:int}/vies", (int partnerId, ISender sender, CancellationToken ct) => sender.Send(new CheckSupplierVies(partnerId), ct))
            .WithName("CheckSupplierVies").Produces<ViesCheckDto>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapPost("/invoices/{id:long}/submit", (long id, ISender sender, CancellationToken ct) => sender.Send(new SubmitSupplierInvoice(id), ct))
            .WithName("SubmitSupplierInvoice").Produces<byte>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/invoices/{id:long}/withdraw", (long id, ISender sender, CancellationToken ct) => sender.Send(new WithdrawSupplierInvoice(id), ct))
            .WithName("WithdrawSupplierInvoice").Produces<byte>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/invoices/{id:long}/approval", (long id, DecideSupplierInvoiceApproval body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("DecideSupplierInvoiceApproval").Produces<byte>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

        // Returul la furnizor (A4.3, 4.11): din NIR (asistentul de generare) sau manual, validat cu iesirea din stoc la costul NIR-ului.
        purchasing.MapGet("/returns", ([AsParameters] ListSupplierReturns query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("ListSupplierReturns").Produces<IReadOnlyList<SupplierReturnRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapGet("/returns/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetSupplierReturn(id), ct))
            .WithName("GetSupplierReturn").Produces<SupplierReturnDetail>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        purchasing.MapPost("/returns", (SaveSupplierReturn body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null, RowVersion = null }, ct))
            .WithName("CreateSupplierReturn").Produces<SupplierReturnSaved>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPut("/returns/{id:long}", (long id, SaveSupplierReturn body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateSupplierReturn").Produces<SupplierReturnSaved>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/returns/generate", (GenerateSupplierReturn body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("GenerateSupplierReturn").Produces<SupplierReturnSaved>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/returns/{id:long}/validate", (long id, ISender sender, CancellationToken ct) => sender.Send(new ValidateSupplierReturn(id), ct))
            .WithName("ValidateSupplierReturn").Produces<SupplierReturnValidated>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/returns/{id:long}/cancel", (long id, ISender sender, CancellationToken ct) => sender.Send(new CancelSupplierReturn(id), ct))
            .WithName("CancelSupplierReturn").Produces<bool>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/returns/{id:long}/reverse", (long id, ReverseReturnBody body, ISender sender, CancellationToken ct) => sender.Send(new ReverseSupplierReturn(id, body.ReversalDate, body.Reason), ct))
            .WithName("ReverseSupplierReturn").Produces<SupplierReturnReversed>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

        // Stornarea NIR-ului (A4.3, 4.10).
        purchasing.MapPost("/receipts/{id:long}/reverse", (long id, ReverseBody body, ISender sender, CancellationToken ct) => sender.Send(new ReverseGoodsReceipt(id, body.LineIds, body.ReversalDate, body.Reason), ct))
            .WithName("ReverseGoodsReceipt").Produces<GoodsReceiptReversed>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

        // Recepția oarbă, diferențele, comisia și PV-ul (A4.2).
        purchasing.MapPost("/receipts/{id:long}/finish-count", (long id, ISender sender, CancellationToken ct) => sender.Send(new FinishReceiptCount(id), ct))
            .WithName("FinishReceiptCount").Produces<GoodsReceiptSaved>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/receipts/{id:long}/recount", (long id, RecountBody body, ISender sender, CancellationToken ct) => sender.Send(new RequestReceiptRecount(id, body.LineIds), ct))
            .WithName("RequestReceiptRecount").Produces<GoodsReceiptSaved>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPut("/receipts/{id:long}/discrepancies", (long id, DiscrepanciesBody body, ISender sender, CancellationToken ct) => sender.Send(new DecideReceiptDiscrepancy(id, body.Items), ct))
            .WithName("DecideReceiptDiscrepancy").Produces<GoodsReceiptSaved>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapGet("/receipts/{id:long}/report", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetReceiptReport(id), ct))
            .WithName("GetReceiptReport").Produces<ReceiptReportDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapPut("/receipts/{id:long}/report", (long id, ReportBody body, ISender sender, CancellationToken ct) => sender.Send(new SaveReceiptReport(id, body.ReportDate, body.Conclusion, body.Members), ct))
            .WithName("SaveReceiptReport").Produces<byte[]>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapPost("/receipts/{id:long}/report/send", (long id, ISender sender, CancellationToken ct) => sender.Send(new SendReceiptReport(id), ct))
            .WithName("SendReceiptReport").Produces<bool>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapGet("/receipt-committee/{warehouseId:int}", (int warehouseId, ISender sender, CancellationToken ct) => sender.Send(new GetReceiptCommittee(warehouseId), ct))
            .WithName("GetReceiptCommittee").Produces<IReadOnlyList<ReceiptCommitteeMemberDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapPut("/receipt-committee/{warehouseId:int}", (int warehouseId, CommitteeBody body, ISender sender, CancellationToken ct) => sender.Send(new SaveReceiptCommittee(warehouseId, body.Members), ct))
            .WithName("SaveReceiptCommittee").Produces<bool>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status409Conflict);
        purchasing.MapGet("/receipt-settings", (ISender sender, CancellationToken ct) => sender.Send(new GetReceiptSettings(), ct))
            .WithName("GetReceiptSettings").Produces<ReceiptSettingsDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapPut("/receipt-settings", (SaveReceiptSettings body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveReceiptSettings").Produces<byte[]>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
    }

    public sealed record RecountBody(IReadOnlyList<long> LineIds);

    public sealed record ReverseBody(IReadOnlyList<long>? LineIds, DateOnly? ReversalDate, string? Reason);

    public sealed record ReverseReturnBody(DateOnly? ReversalDate, string? Reason);

    public sealed record DiscrepanciesBody(IReadOnlyList<DiscrepancyDecisionInput> Items);

    public sealed record ReportBody(DateOnly? ReportDate, string? Conclusion, IReadOnlyList<ReceiptReportMemberDto> Members);

    public sealed record CommitteeBody(IReadOnlyList<ReceiptCommitteeMemberDto> Members);

    private static RouteHandlerBuilder SavesOrder(this RouteHandlerBuilder builder) => builder
        .Produces<PurchaseOrderSaved>()
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status409Conflict);

    private static RouteHandlerBuilder Saves(this RouteHandlerBuilder builder) => builder
        .Produces<PurchasingSaved>()
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status409Conflict);
}
