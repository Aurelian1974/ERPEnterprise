using Erp.Inventory.Application;
using Erp.Inventory.Application.Costing;
using Erp.Inventory.Application.Counting;
using Erp.Inventory.Application.Documents;
using Erp.Inventory.Application.Movements;
using Erp.Inventory.Contracts;
using Erp.Inventory.Application.Items;
using Erp.Inventory.Application.Lots;
using Erp.Inventory.Application.Reservations;
using Erp.Inventory.Application.Reports;
using Erp.Inventory.Application.Settings;
using Erp.Inventory.Application.Warehouses;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Erp.Inventory.Api;

public static class InventoryApiRegistration
{
    /// <summary>Endpoint-urile Stocurilor, subtiri (NET-03): cererea merge direct in MediatR; firma e cea curenta (antetul cererii).</summary>
    public static IEndpointRouteBuilder MapInventoryApi(this IEndpointRouteBuilder endpoints)
    {
        var inventory = endpoints.MapGroup("/api/inventory").WithTags("Inventory");
        MapWarehouses(inventory);
        MapKeepers(inventory);
        MapDepots(inventory);
        MapDocuments(inventory);
        MapLandedCosts(inventory);
        MapRetail(inventory);
        MapValuation(inventory);
        MapLots(inventory);
        MapReservations(inventory);
        MapCounts(inventory);
        MapStockReports(inventory);
        MapItemSettings(inventory);
        MapSettings(inventory);
        return endpoints;
    }

    // Stocuri › Gestiuni (02.05, S1 3.1 si 4.1–4.4; macheta s1-01).
    private static void MapWarehouses(RouteGroupBuilder inventory)
    {
        inventory.MapGet("/warehouses", ([AsParameters] GetWarehouses query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetWarehouses").Produces<WarehousePageDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        inventory.MapGet("/warehouses/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetWarehouse(id), ct))
            .WithName("GetWarehouse").Produces<WarehouseDetailDto>()
            .ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        inventory.MapGet("/warehouses/{id:int}/history", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetWarehouseHistory(id), ct))
            .WithName("GetWarehouseHistory").Produces<IReadOnlyList<InventoryHistoryEntryDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        inventory.MapPost("/warehouses", (SaveWarehouse body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateWarehouse").Saves();
        inventory.MapPut("/warehouses/{id:int}", (int id, SaveWarehouse body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateWarehouse").Saves();
        inventory.MapPost("/warehouses/{id:int}/block", (int id, BlockWarehouse body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("BlockWarehouse").Saves();
        inventory.MapPost("/warehouses/{id:int}/unblock", (int id, InventoryRowVersionBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new UnblockWarehouse(id, body.RowVersion), ct))
            .WithName("UnblockWarehouse").Saves();
        inventory.MapPost("/warehouses/{id:int}/deactivate", (int id, InventoryRowVersionBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new DeactivateWarehouse(id, body.RowVersion), ct))
            .WithName("DeactivateWarehouse").Saves();
        inventory.MapPost("/warehouses/{id:int}/reactivate", (int id, InventoryRowVersionBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new ReactivateWarehouse(id, body.RowVersion), ct))
            .WithName("ReactivateWarehouse").Saves();
    }

    // Stocuri › Gestiune › Gestionari si predarea-primirea (02.05, S1 3.2 si 4.2; macheta s1-02).
    private static void MapKeepers(RouteGroupBuilder inventory)
    {
        inventory.MapGet("/warehouses/{id:int}/keepers", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetWarehouseKeepers(id), ct))
            .WithName("GetWarehouseKeepers").Produces<WarehouseKeepersDto>()
            .ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        inventory.MapPost("/warehouses/{id:int}/keepers", (int id, SaveWarehouseKeeper body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = null, WarehouseId = id }, ct))
            .WithName("CreateWarehouseKeeper").Saves();
        inventory.MapPut("/warehouses/{id:int}/keepers/{keeperId:int}", (int id, int keeperId, SaveWarehouseKeeper body, ISender sender,
                CancellationToken ct) => sender.Send(body with { Id = keeperId, WarehouseId = id }, ct))
            .WithName("UpdateWarehouseKeeper").Saves();
        inventory.MapPost("/warehouses/{id:int}/handovers", (int id, StartHandover body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { WarehouseId = id }, ct))
            .WithName("StartHandover").Saves();
        inventory.MapPost("/handovers/{id:int}/complete", (int id, InventoryRowVersionBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new CompleteHandover(id, body.RowVersion), ct))
            .WithName("CompleteHandover").Saves();
        inventory.MapPost("/handovers/{id:int}/cancel", (int id, InventoryRowVersionBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new CancelHandover(id, body.RowVersion), ct))
            .WithName("CancelHandover").Saves();
    }

    // Stocuri › Depozite si nivelul de evidenta (02.05, S1 3.8; macheta s1-05).
    private static void MapDepots(RouteGroupBuilder inventory)
    {
        inventory.MapGet("/depots", (ISender sender, CancellationToken ct) => sender.Send(new GetDepots(), ct))
            .WithName("GetDepots").Produces<DepotPageDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        inventory.MapPost("/depots", (SaveDepot body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateDepot").Saves();
        inventory.MapPut("/depots/{id:int}", (int id, SaveDepot body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateDepot").Saves();
        inventory.MapPost("/depots/{id:int}/blocked", (int id, SetDepotBlocked body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("SetDepotBlocked").Saves();
        inventory.MapPost("/depots/{id:int}/warehouses", (int id, SetDepotWarehouse body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { DepotId = id }, ct))
            .WithName("SetDepotWarehouse").Produces<bool>().ProducesProblem(StatusCodes.Status409Conflict);
        inventory.MapPost("/depots/{id:int}/rules", (int id, SaveDepotRule body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { DepotId = id }, ct))
            .WithName("SaveDepotRule").Produces<bool>().ProducesProblem(StatusCodes.Status409Conflict);
        inventory.MapPut("/stock-level", (SetStockLevel body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SetStockLevel").Produces<bool>().ProducesProblem(StatusCodes.Status409Conflict);
    }

    // Stocuri › Documente: incarcari, descarcari, bonuri de consum, custodie, note de predare produse (02.05, S2 3.3–3.9; s2-03, s2-04).
    private static void MapDocuments(RouteGroupBuilder inventory)
    {
        inventory.MapGet("/documents", ([AsParameters] GetStockDocuments query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetStockDocuments").Produces<IReadOnlyList<StockDocumentItemDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        inventory.MapGet("/documents/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetStockDocument(id), ct))
            .WithName("GetStockDocument").Produces<StockDocumentDto>().ProducesProblem(StatusCodes.Status404NotFound);
        inventory.MapGet("/movement-reasons", (ISender sender, CancellationToken ct) => sender.Send(new GetMovementReasons(), ct))
            .WithName("GetMovementReasons").Produces<IReadOnlyList<MovementReasonDto>>();
        inventory.MapGet("/receivers", (string? search, ISender sender, CancellationToken ct) => sender.Send(new GetReceiverChoices(search), ct))
            .WithName("GetReceiverChoices").Produces<ReceiverChoicesDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        inventory.MapPost("/documents", (SaveStockDocument body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateStockDocument").Saves();
        inventory.MapPut("/documents/{id:int}", (int id, SaveStockDocument body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateStockDocument").Saves();
        inventory.MapPost("/documents/{id:int}/validate", (int id, InventoryRowVersionBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new ValidateStockDocument(id, body.RowVersion), ct))
            .WithName("ValidateStockDocument").Saves();
        inventory.MapPost("/documents/{id:int}/reverse", (int id, ReverseStockDocument body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("ReverseStockDocument").Saves();
        inventory.MapPost("/documents/{id:int}/cancel", (int id, InventoryRowVersionBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new CancelStockDocument(id, body.RowVersion), ct))
            .WithName("CancelStockDocument").Saves();
        inventory.MapGet("/movements", ([AsParameters] GetStockMovements query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetStockMovements").Produces<IReadOnlyList<StockMovementDto>>();
        inventory.MapGet("/variants", ([AsParameters] SearchStockVariants query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("SearchStockVariants").Produces<IReadOnlyList<StockVariantOptionDto>>();
        inventory.MapGet("/transit-shipments", ([AsParameters] GetTransitShipments query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetTransitShipments").Produces<IReadOnlyList<TransitShipmentDto>>();
        inventory.MapGet("/transfer-destinations", (ISender sender, CancellationToken ct) => sender.Send(new GetTransferDestinations(), ct))
            .WithName("GetTransferDestinations").Produces<IReadOnlyList<WarehouseOptionDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        inventory.MapPost("/transit-shipments/{id:int}/receipt", (int id, CreateReceiptFromShipment body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { ShipmentId = id }, ct))
            .WithName("CreateReceiptFromShipment").Saves();
        inventory.MapPut("/documents/{id:int}/receipt", (int id, SaveReceipt body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("SaveReceipt").Saves();
        inventory.MapPost("/documents/{id:int}/approve", (int id, ApproveStockDocument body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("ApproveStockDocument").Saves();
    }

    // Stocuri › Costuri adaugate: documentul CA (02.05, S3 3.3; macheta s3-01).
    private static void MapLandedCosts(RouteGroupBuilder inventory)
    {
        inventory.MapGet("/landed-costs", ([AsParameters] GetLandedCosts query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetLandedCosts").Produces<IReadOnlyList<LandedCostItemDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        inventory.MapGet("/landed-costs/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetLandedCost(id), ct))
            .WithName("GetLandedCost").Produces<LandedCostDto>().ProducesProblem(StatusCodes.Status404NotFound);
        inventory.MapPost("/landed-costs", (SaveLandedCost body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateLandedCost").Saves();
        inventory.MapPut("/landed-costs/{id:int}", (int id, SaveLandedCost body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateLandedCost").Saves();
        inventory.MapPost("/landed-costs/{id:int}/validate", (int id, InventoryRowVersionBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new ValidateLandedCost(id, body.RowVersion), ct))
            .WithName("ValidateLandedCost").Saves();
        inventory.MapPost("/landed-costs/{id:int}/cancel", (int id, InventoryRowVersionBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new CancelLandedCost(id, body.RowVersion), ct))
            .WithName("CancelLandedCost").Saves();
    }

    // Stocuri › Pret cu amanuntul: modificarile de pret (MP), descarcarea lunara (DA), metoda de descarcare (02.05, S3 3.7; s3-03, s3-04).
    private static void MapRetail(RouteGroupBuilder inventory)
    {
        inventory.MapGet("/retail-price-changes", ([AsParameters] GetRetailPriceChanges query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetRetailPriceChanges").Produces<IReadOnlyList<RetailPriceChangeItemDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        inventory.MapGet("/retail-price-changes/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetRetailPriceChange(id), ct))
            .WithName("GetRetailPriceChange").Produces<RetailPriceChangeDto>().ProducesProblem(StatusCodes.Status404NotFound);
        inventory.MapPost("/retail-price-changes", (SaveRetailPriceChange body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateRetailPriceChange").Saves();
        inventory.MapPut("/retail-price-changes/{id:int}", (int id, SaveRetailPriceChange body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("UpdateRetailPriceChange").Saves();
        inventory.MapPost("/retail-price-changes/{id:int}/validate", (int id, InventoryRowVersionBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new ValidateRetailPriceChange(id, body.RowVersion), ct))
            .WithName("ValidateRetailPriceChange").Saves();
        inventory.MapPost("/retail-price-changes/{id:int}/cancel", (int id, InventoryRowVersionBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new CancelRetailPriceChange(id, body.RowVersion), ct))
            .WithName("CancelRetailPriceChange").Saves();
        inventory.MapGet("/retail-discharges", ([AsParameters] GetRetailDischarges query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetRetailDischarges").Produces<IReadOnlyList<RetailDischargeDto>>();
        inventory.MapGet("/retail-discharges/simulate", ([AsParameters] SimulateRetailDischarge query, ISender sender, CancellationToken ct) =>
                sender.Send(query, ct))
            .WithName("SimulateRetailDischarge").Produces<RetailDischargeDto>().ProducesProblem(StatusCodes.Status409Conflict);
        inventory.MapPost("/retail-discharges", (ValidateRetailDischarge body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("ValidateRetailDischarge").Produces<RetailDischargeDto>().ProducesProblem(StatusCodes.Status409Conflict);
        inventory.MapPut("/retail-discharge-method", (SetRetailDischargeMethod body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SetRetailDischargeMethod").Produces<bool>().ProducesProblem(StatusCodes.Status409Conflict);
    }

    // Stocuri › Evaluare: schimbarea metodei (s1-04), straturile (s3-05), coada de recalculare si ajustarile (s3-02).
    private static void MapValuation(RouteGroupBuilder inventory)
    {
        inventory.MapGet("/valuation-changes", ([AsParameters] GetValuationChanges query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetValuationChanges").Produces<IReadOnlyList<ValuationChangeListItemDto>>();
        inventory.MapGet("/valuation-changes/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetValuationChange(id), ct))
            .WithName("GetValuationChange").Produces<ValuationChangeDto>().ProducesProblem(StatusCodes.Status404NotFound);
        inventory.MapPost("/valuation-changes", (SaveValuationChange body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateValuationChange").Saves();
        inventory.MapPut("/valuation-changes/{id:int}", (int id, SaveValuationChange body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("UpdateValuationChange").Saves();
        inventory.MapPost("/valuation-changes/{id:int}/validate", (int id, InventoryRowVersionBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new ValidateValuationChange(id, body.RowVersion), ct))
            .WithName("ValidateValuationChange").Saves();
        inventory.MapPost("/valuation-changes/{id:int}/cancel", (int id, InventoryRowVersionBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new CancelValuationChange(id, body.RowVersion), ct))
            .WithName("CancelValuationChange").Saves();
        inventory.MapGet("/cost-layers", ([AsParameters] GetCostLayers query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetCostLayers").Produces<CostLayersDto>();
        inventory.MapGet("/cost-adjustments", ([AsParameters] GetCostAdjustments query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetCostAdjustments").Produces<IReadOnlyList<CostAdjustmentDto>>();
        inventory.MapGet("/cost-recalc-queue", (ISender sender, CancellationToken ct) => sender.Send(new GetCostRecalcQueue(), ct))
            .WithName("GetCostRecalcQueue").Produces<IReadOnlyList<CostRecalcQueueItemDto>>();
        inventory.MapPost("/cost-recalc", (RecalculateCost body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("RecalculateCost").Produces<int>().ProducesProblem(StatusCodes.Status403Forbidden);
    }

    // Stocuri › Stoc: disponibilul pe gestiuni, rezervarile si cererile in asteptare, comenzile interne (02.05, S5; s5-01…s5-05).
    private static void MapReservations(RouteGroupBuilder inventory)
    {
        inventory.MapGet("/availability", ([AsParameters] GetAvailability query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetAvailability").Produces<IReadOnlyList<AvailabilityRowDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        inventory.MapGet("/availability/projected", ([AsParameters] GetProjectedAvailability query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetProjectedAvailability").Produces<ProjectedAvailabilityViewDto>().ProducesProblem(StatusCodes.Status404NotFound);
        inventory.MapPost("/warehouses/{id:int}/publishes-availability", (int id, SetWarehousePublishesAvailability body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("SetWarehousePublishesAvailability").Saves();
        inventory.MapGet("/reservations", ([AsParameters] GetReservations query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetReservations").Produces<IReadOnlyList<ReservationItemDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        inventory.MapGet("/reservations/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetReservation(id), ct))
            .WithName("GetReservation").Produces<ReservationDetailDto>().ProducesProblem(StatusCodes.Status404NotFound);
        inventory.MapPost("/reservations", (CreateManualReservation body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("CreateManualReservation").Reservation();
        inventory.MapPost("/reservations/{id:long}/extend", (long id, ExtendReservation body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("ExtendReservation").Reservation();
        inventory.MapPost("/reservations/{id:long}/priority", (long id, ChangeReservationPriority body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("ChangeReservationPriority").Reservation();
        inventory.MapPost("/reservations/{id:long}/cancel", (long id, CancelReservation body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("CancelReservation").Reservation();
        inventory.MapPost("/reservations/{id:long}/allocate", (long id, ISender sender, CancellationToken ct) =>
                sender.Send(new AllocateWaitingReservation(id), ct))
            .WithName("AllocateWaitingReservation").Reservation();
        inventory.MapPost("/reservations/{id:long}/take-over", (long id, TakeOverReservation body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { TargetId = id }, ct))
            .WithName("TakeOverReservation").Reservation();
    }

    private static RouteHandlerBuilder Reservation(this RouteHandlerBuilder builder) =>
        builder.Produces<ReservationDetailDto>().ProducesProblem(StatusCodes.Status400BadRequest).ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

    // Stocuri › Inventariere: ciorna, comisia, pornirea, listele de numarare, renumararea, inchiderea numararii (02.05, S6; s6-01…s6-03).
    private static void MapCounts(RouteGroupBuilder inventory)
    {
        inventory.MapGet("/counts", ([AsParameters] GetInventoryCounts query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetInventoryCounts").Produces<IReadOnlyList<InventoryCountItemDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        inventory.MapGet("/counts/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetInventoryCount(id), ct))
            .WithName("GetInventoryCount").Produces<InventoryCountDto>().ProducesProblem(StatusCodes.Status404NotFound);
        inventory.MapGet("/counts/{id:long}/lists/{listNo:int}/lines", (long id, int listNo, ISender sender, CancellationToken ct) =>
                sender.Send(new GetInventoryListLines(id, listNo), ct))
            .WithName("GetInventoryListLines").Produces<IReadOnlyList<InventoryListLineDto>>().ProducesProblem(StatusCodes.Status404NotFound);
        inventory.MapGet("/counts/{id:long}/differences", (long id, bool? nonZeroOnly, ISender sender, CancellationToken ct) =>
                sender.Send(new GetInventoryDifferences(id, nonZeroOnly ?? true), ct))
            .WithName("GetInventoryDifferences").Produces<IReadOnlyList<InventoryDifferenceDto>>().ProducesProblem(StatusCodes.Status404NotFound);
        inventory.MapPost("/counts", (SaveInventoryCount body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveInventoryCount").Count<InventoryCountSaved>();
        inventory.MapPut("/counts/{id:long}/commission", (long id, SaveInventoryCommission body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("SaveInventoryCommission").Count<InventoryCountSaved>();
        inventory.MapPost("/counts/{id:long}/start", (long id, StartInventoryCount body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("StartInventoryCount").Count<CountStarted>();
        inventory.MapPost("/counts/{id:long}/lines", (long id, RecordCountLine body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { InventoryCountId = id }, ct))
            .WithName("RecordCountLine").Count<CountLineRecorded>();
        inventory.MapPost("/counts/{id:long}/recount", (long id, RequestRecount body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { InventoryCountId = id }, ct))
            .WithName("RequestRecount").Count<int>();
        inventory.MapPost("/counts/{id:long}/lists/{listNo:int}/close", (long id, int listNo, bool? reopen, ISender sender, CancellationToken ct) =>
                sender.Send(new CloseInventoryList(id, listNo, reopen ?? false), ct))
            .WithName("CloseInventoryList").Count<bool>();
        inventory.MapPost("/counts/{id:long}/close-counting", (long id, CloseCounting body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("CloseCounting").Count<CountingClosed>();
        inventory.MapPost("/counts/{id:long}/cancel", (long id, CancelInventoryCount body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("CancelInventoryCount").Count<InventoryCountSaved>();

        // Stabilirea cauzelor (02.05, S6 3.5–3.7; s6-03, s6-04) si nomenclatoarele ei.
        inventory.MapGet("/counts/{id:long}/settlement", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetInventorySettlement(id), ct))
            .WithName("GetInventorySettlement").Produces<InventorySettlementDto>().ProducesProblem(StatusCodes.Status404NotFound);
        inventory.MapPost("/counts/{id:long}/settlement/propose", (long id, ISender sender, CancellationToken ct) => sender.Send(new ProposeSettlement(id), ct))
            .WithName("ProposeSettlement").Count<SettlementProposed>();
        inventory.MapPut("/counts/{id:long}/differences/{differenceId:long}", (long id, long differenceId, SettleDifference body, ISender sender,
                CancellationToken ct) => sender.Send(body with { InventoryCountId = id, Id = differenceId }, ct))
            .WithName("SettleDifference").Count<DifferenceSettled>();
        inventory.MapPost("/counts/{id:long}/settlement/pairs", (long id, SaveSettlementPair body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { InventoryCountId = id }, ct))
            .WithName("SaveSettlementPair").Count<int>();
        inventory.MapDelete("/counts/{id:long}/settlement/pairs/{pairId:int}", (long id, int pairId, ISender sender, CancellationToken ct) =>
                sender.Send(new DeleteSettlementPair(id, pairId), ct))
            .WithName("DeleteSettlementPair").Count<bool>();
        inventory.MapPost("/counts/{id:long}/settlement/complete", (long id, CompleteSettlement body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("CompleteSettlement").Count<SettlementChanged>();
        inventory.MapPost("/counts/{id:long}/settlement/reopen", (long id, ReopenSettlement body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("ReopenSettlement").Count<SettlementChanged>();
        inventory.MapPost("/counts/{id:long}/approve", (long id, ApproveInventoryCount body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("ApproveInventoryCount").Count<SettlementChanged>();
        inventory.MapGet("/shrinkage-norms", (ISender sender, CancellationToken ct) => sender.Send(new GetShrinkageNorms(), ct))
            .WithName("GetShrinkageNorms").Produces<IReadOnlyList<ShrinkageNormDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        inventory.MapPost("/shrinkage-norms", (SaveShrinkageNorm body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveShrinkageNorm").Saves();
        inventory.MapGet("/confusable-groups", (ISender sender, CancellationToken ct) => sender.Send(new GetConfusableGroups(), ct))
            .WithName("GetConfusableGroups").Produces<IReadOnlyList<ConfusableGroupDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        inventory.MapPost("/confusable-groups", (SaveConfusableGroup body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveConfusableGroup").Saves();

        // Finalizarea (02.05, S6 3.8, 3.9; s6-05): documentele atasate, propunerile de depreciere, finalizarea.
        inventory.MapPost("/counts/{id:long}/documents", (long id, AttachInventoryDocument body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("AttachInventoryDocument").Count<InventoryCountSaved>();
        inventory.MapPut("/counts/{id:long}/differences/{differenceId:long}/depreciation", (long id, long differenceId, SetDepreciationProposal body,
                ISender sender, CancellationToken ct) => sender.Send(body with { InventoryCountId = id, Id = differenceId }, ct))
            .WithName("SetDepreciationProposal").Count<DifferenceSettled>();
        inventory.MapPost("/counts/{id:long}/finalize", (long id, FinalizeInventoryCount body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("FinalizeInventoryCount").Count<CountFinalized>();

        // Terminalele si WMS (S6 6): inventarul dupa Uid, numararile in loturi (idempotente pe ClientLineId), inchiderea listei.
        inventory.MapGet("/terminal/counts/{uid:guid}/lists/{listNo:int}", (Guid uid, int listNo, ISender sender, CancellationToken ct) =>
                sender.Send(new GetTerminalList(uid, listNo), ct))
            .WithName("GetTerminalList").Produces<TerminalListDto>().ProducesProblem(StatusCodes.Status404NotFound);
        inventory.MapPost("/terminal/counts/{uid:guid}/lists/{listNo:int}/lines", (Guid uid, int listNo, RecordTerminalLines body, ISender sender,
                CancellationToken ct) => sender.Send(body with { Uid = uid, ListNo = listNo }, ct))
            .WithName("RecordTerminalLines").Count<TerminalLinesRecorded>();
        inventory.MapPost("/terminal/counts/{uid:guid}/lists/{listNo:int}/close", (Guid uid, int listNo, ISender sender, CancellationToken ct) =>
                sender.Send(new CloseTerminalList(uid, listNo), ct))
            .WithName("CloseTerminalList").Count<bool>();

        // Rapoartele si tipariturile (S6 10, 3.9).
        inventory.MapGet("/reports/inventory-status", (int year, ISender sender, CancellationToken ct) => sender.Send(new GetInventoryStatusReport(year), ct))
            .WithName("GetInventoryStatusReport").Produces<IReadOnlyList<InventoryStatusRowDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        inventory.MapGet("/reports/stock-accuracy", ([AsParameters] GetStockAccuracy query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetStockAccuracy").Produces<IReadOnlyList<StockAccuracyRowDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        inventory.MapGet("/counts/{id:long}/lists/{listNo:int}/pdf", (long id, int listNo, ISender sender, CancellationToken ct) =>
                sender.Send(new PrintInventoryList(id, listNo), ct))
            .WithName("PrintInventoryList").Produces<InventoryFile>().ProducesProblem(StatusCodes.Status404NotFound);
        inventory.MapGet("/counts/{id:long}/minutes/pdf", (long id, ISender sender, CancellationToken ct) => sender.Send(new PrintInventoryMinutes(id), ct))
            .WithName("PrintInventoryMinutes").Produces<InventoryFile>().ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static RouteHandlerBuilder Count<T>(this RouteHandlerBuilder builder) =>
        builder.Produces<T>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

    // Stocuri › Rapoarte: stocul la o data, stocul pe interval si balanta de stocuri, fisa de magazie, soldurile lunare (02.05, S7 3.1, 3.2).
    private static void MapStockReports(RouteGroupBuilder inventory)
    {
        inventory.MapGet("/reports/stock-at-date", ([AsParameters] GetStockAtDate query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetStockAtDate").Produces<IReadOnlyList<StockAtDateRowDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        inventory.MapGet("/reports/stock-interval", ([AsParameters] GetStockInterval query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetStockInterval").Produces<IReadOnlyList<StockIntervalRowDto>>().ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden);
        inventory.MapGet("/reports/stock-card", ([AsParameters] GetStockCard query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetStockCard").Produces<StockCardDto>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status404NotFound);
        inventory.MapPost("/monthly-balances/build", (BuildMonthlyBalances body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("BuildMonthlyBalances").Count<IReadOnlyList<MonthlyBalanceBuiltDto>>();
        // Concordanta stoc–contabilitate (S7 3.3; macheta s7-02).
        inventory.MapGet("/reconciliation", ([AsParameters] GetStockReconciliation query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetStockReconciliation").Produces<StockReconciliationDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        inventory.MapPost("/reconciliation/run", (RunStockReconciliation body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("RunStockReconciliation").Count<StockReconciliationDto>();
        inventory.MapPost("/reconciliation/lines/{id:long}/explain", (long id, ExplainReconciliationDifference body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { LineId = id }, ct))
            .WithName("ExplainReconciliationDifference").Count<StockReconciliationDto>().ProducesProblem(StatusCodes.Status409Conflict);
        // Vechimea stocului, deprecierea, stocul sub minim, rotatia (S7 3.4, 3.5; macheta s7-02).
        inventory.MapGet("/reports/stock-aging", ([AsParameters] GetStockAging query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetStockAging").Produces<StockAgingDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        inventory.MapGet("/aging-buckets", (ISender sender, CancellationToken ct) => sender.Send(new GetAgingBuckets(), ct))
            .WithName("GetAgingBuckets").Produces<IReadOnlyList<AgingBucketDto>>();
        inventory.MapPut("/aging-buckets", (SaveAgingBuckets body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveAgingBuckets").Count<IReadOnlyList<AgingBucketDto>>();
        inventory.MapGet("/depreciation-proposals", ([AsParameters] GetDepreciationProposals query, ISender sender, CancellationToken ct) =>
                sender.Send(query, ct))
            .WithName("GetDepreciationProposals").Produces<IReadOnlyList<DepreciationProposalDto>>();
        inventory.MapGet("/depreciation-proposals/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetDepreciationProposal(id), ct))
            .WithName("GetDepreciationProposal").Produces<DepreciationProposalDto>().ProducesProblem(StatusCodes.Status404NotFound);
        inventory.MapPost("/depreciation-proposals", (CreateDepreciationProposal body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("CreateDepreciationProposal").Count<DepreciationProposalDto>();
        inventory.MapPost("/depreciation-proposals/{id:int}/approve", (int id, ApproveDepreciationProposal body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("ApproveDepreciationProposal").Count<DepreciationProposalDto>().ProducesProblem(StatusCodes.Status409Conflict);
        inventory.MapPost("/depreciation-proposals/{id:int}/cancel", (int id, CancelDepreciationProposal body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("CancelDepreciationProposal").Count<DepreciationProposalDto>().ProducesProblem(StatusCodes.Status409Conflict);
        inventory.MapGet("/reports/stock-below-min", ([AsParameters] GetStockBelowMin query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetStockBelowMin").Produces<IReadOnlyList<StockBelowMinRowDto>>().ProducesValidationProblem();
        inventory.MapPost("/replenishment-proposals", (SendReplenishmentProposal body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SendReplenishmentProposal").Count<int>();
        inventory.MapGet("/reports/stock-rotation", ([AsParameters] GetStockRotation query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetStockRotation").Produces<IReadOnlyList<StockRotationRowDto>>().ProducesValidationProblem();
    }

    // Stocuri › Loturi: lista, fisa, starea, atributele, propunerea FEFO, durata minima pe client (02.05, S4; s4-01…s4-03).
    private static void MapLots(RouteGroupBuilder inventory)
    {
        inventory.MapGet("/lots", ([AsParameters] GetLots query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetLots").Produces<IReadOnlyList<LotItemDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        inventory.MapGet("/lots/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetLot(id), ct))
            .WithName("GetLot").Produces<LotDto>().ProducesProblem(StatusCodes.Status404NotFound);
        inventory.MapGet("/lots/propose", ([AsParameters] ProposeLots query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("ProposeLots").Produces<IReadOnlyList<Erp.Core.Contracts.LotAllocationDto>>();
        inventory.MapPost("/lots/{id:int}/status", (int id, ChangeLotStatus body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("ChangeLotStatus").Saves();
        inventory.MapPut("/lots/{id:int}", (int id, UpdateLot body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateLot").Saves();
        inventory.MapGet("/serials", ([AsParameters] GetSerials query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetSerials").Produces<IReadOnlyList<SerialItemDto>>();
        inventory.MapGet("/serials/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetSerial(id), ct))
            .WithName("GetSerial").Produces<SerialDto>().ProducesProblem(StatusCodes.Status404NotFound);
        inventory.MapPost("/serials/{id:int}/identifiers", (int id, EditSerialIdentifier body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { SerialId = id }, ct))
            .WithName("EditSerialIdentifier").Produces<bool>().ProducesProblem(StatusCodes.Status409Conflict);
        inventory.MapPut("/serial-identifier-rules", (SaveSerialIdentifierRule body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveSerialIdentifierRule").Produces<IReadOnlyList<SerialIdentifierRuleDto>>();
        inventory.MapPut("/partner-shelf-life-rules", (SavePartnerShelfLifeRule body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SavePartnerShelfLifeRule").Produces<IReadOnlyList<PartnerShelfLifeRuleDto>>();
        inventory.MapPut("/partner-reservation-rules", (Application.Reservations.SavePartnerReservationRule body, ISender sender, CancellationToken ct) =>
                sender.Send(body, ct))
            .WithName("SavePartnerReservationRule").Produces<IReadOnlyList<Application.Reservations.PartnerReservationRuleDto>>();
        inventory.MapGet("/lots/{id:int}/trace", (int id, int? maxDepth, ISender sender, CancellationToken ct) =>
                sender.Send(new TraceLot(id, maxDepth ?? 10), ct))
            .WithName("TraceLot").Produces<LotTraceDto>().ProducesProblem(StatusCodes.Status404NotFound);
        inventory.MapGet("/gs1/parse", (string raw, ISender sender, CancellationToken ct) => sender.Send(new ParseGs1(raw), ct))
            .WithName("ParseGs1").Produces<Erp.Inventory.Contracts.Gs1ParseResult>();

        // Schimbarea lotului (SL, S4 3.7).
        inventory.MapGet("/lot-changes", (ISender sender, CancellationToken ct) => sender.Send(new GetLotChanges(), ct))
            .WithName("GetLotChanges").Produces<IReadOnlyList<LotChangeItemDto>>();
        inventory.MapGet("/lot-changes/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetLotChange(id), ct))
            .WithName("GetLotChange").Produces<LotChangeDto>().ProducesProblem(StatusCodes.Status404NotFound);
        inventory.MapPost("/lot-changes", (SaveLotChange body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateLotChange").Saves();
        inventory.MapPut("/lot-changes/{id:int}", (int id, SaveLotChange body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateLotChange").Saves();
        inventory.MapPost("/lot-changes/{id:int}/validate", (int id, InventoryRowVersionBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new ValidateLotChange(id, body.RowVersion), ct))
            .WithName("ValidateLotChange").Saves();
        inventory.MapPost("/lot-changes/{id:int}/cancel", (int id, InventoryRowVersionBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new CancelLotChange(id, body.RowVersion), ct))
            .WithName("CancelLotChange").Saves();

        // Retragerea (RL, S4 3.6; s4-05).
        inventory.MapGet("/recalls", (ISender sender, CancellationToken ct) => sender.Send(new GetRecalls(), ct))
            .WithName("GetRecalls").Produces<IReadOnlyList<RecallItemDto>>();
        inventory.MapGet("/recalls/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetRecall(id), ct))
            .WithName("GetRecall").Produces<RecallDto>().ProducesProblem(StatusCodes.Status404NotFound);
        inventory.MapPost("/recalls", (SaveRecall body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateRecall").Saves();
        inventory.MapPut("/recalls/{id:int}", (int id, SaveRecall body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateRecall").Saves();
        inventory.MapPost("/recalls/{id:int}/validate", (int id, InventoryRowVersionBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new ValidateRecall(id, body.RowVersion), ct))
            .WithName("ValidateRecall").Saves();
        inventory.MapPost("/recalls/{id:int}/close", (int id, InventoryRowVersionBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new CloseRecall(id, body.RowVersion), ct))
            .WithName("CloseRecall").Saves();
        inventory.MapPut("/recall-customers/{id:long}/outcome", (long id, SetRecallOutcome body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { CustomerLineId = id }, ct))
            .WithName("SetRecallOutcome").Produces<bool>().ProducesProblem(StatusCodes.Status404NotFound);
    }

    // Nucleu › Articol › tab Stoc (02.05, S1 3.4; macheta s1-03).
    private static void MapItemSettings(RouteGroupBuilder inventory)
    {
        inventory.MapGet("/items/{itemId:int}/stock-settings", (int itemId, ISender sender, CancellationToken ct) =>
                sender.Send(new GetItemStockSettings(itemId), ct))
            .WithName("GetItemStockSettings").Produces<ItemStockTabDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        inventory.MapPut("/items/{itemId:int}/stock-settings", (int itemId, SaveItemStockSettings body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { ItemId = itemId }, ct))
            .WithName("SaveItemStockSettings").Saves();
        inventory.MapPost("/items/{itemId:int}/warehouse-settings", (int itemId, SaveItemWarehouseSettings body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = null, ItemId = itemId }, ct))
            .WithName("CreateItemWarehouseSettings").Saves();
        inventory.MapPut("/items/{itemId:int}/warehouse-settings/{id:int}", (int itemId, int id, SaveItemWarehouseSettings body, ISender sender,
                CancellationToken ct) => sender.Send(body with { Id = id, ItemId = itemId }, ct))
            .WithName("UpdateItemWarehouseSettings").Saves();
        inventory.MapPost("/item-warehouse-settings/{id:int}/delete", (int id, InventoryRowVersionBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new DeleteItemWarehouseSettings(id, body.RowVersion), ct))
            .WithName("DeleteItemWarehouseSettings").Produces<bool>().ProducesProblem(StatusCodes.Status409Conflict);
    }

    // Configurare › Stocuri › Generale (02.05, S1 3.3; ecranul in S7).
    private static void MapSettings(RouteGroupBuilder inventory)
    {
        inventory.MapGet("/settings", (ISender sender, CancellationToken ct) => sender.Send(new GetStockSettings(), ct))
            .WithName("GetStockSettings").Produces<StockSettingsDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        inventory.MapPut("/settings", (SaveStockSettings body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveStockSettings").Saves();
        inventory.MapGet("/configuration", (ISender sender, CancellationToken ct) => sender.Send(new GetStockConfiguration(), ct))
            .WithName("GetStockConfiguration").Produces<StockConfigurationDto>().ProducesProblem(StatusCodes.Status403Forbidden);
    }

    private static RouteHandlerBuilder Saves(this RouteHandlerBuilder builder) => builder
        .Produces<InventorySaved>()
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status409Conflict);
}

/// <summary>Corpul unei actiuni pe gestiune: versiunea vazuta de utilizator.</summary>
public sealed record InventoryRowVersionBody(byte[] RowVersion);
