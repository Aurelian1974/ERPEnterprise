using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Buyers;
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
        return endpoints;
    }

    // Configurare › Achizitii (02.04, A1 3.7; macheta a1-06).
    private static void MapSettings(RouteGroupBuilder purchasing)
    {
        purchasing.MapGet("/settings", (ISender sender, CancellationToken ct) => sender.Send(new GetPurchaseSettings(), ct))
            .WithName("GetPurchaseSettings").Produces<PurchaseSettingsDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        purchasing.MapPut("/settings", (SavePurchaseSettings body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SavePurchaseSettings").Saves();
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

    private static RouteHandlerBuilder Saves(this RouteHandlerBuilder builder) => builder
        .Produces<PurchasingSaved>()
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status409Conflict);
}
