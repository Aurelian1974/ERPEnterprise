using Erp.Sales.Application;
using Erp.Sales.Application.Nomenclatures;
using Erp.Sales.Application.Settings;
using Erp.Sales.Contracts;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Erp.Sales.Api;

public static class SalesApiRegistration
{
    /// <summary>Endpoint-urile Vanzarilor, subtiri (NET-03): cererea merge direct in MediatR; firma e cea curenta (antetul cererii).</summary>
    public static IEndpointRouteBuilder MapSalesApi(this IEndpointRouteBuilder endpoints)
    {
        var sales = endpoints.MapGroup("/api/sales").WithTags("Sales");
        MapSettings(sales);
        MapNomenclatures(sales);
        return endpoints;
    }

    // Configurare › Vânzări (02.03, V1 3.9; macheta v1-06).
    private static void MapSettings(RouteGroupBuilder sales)
    {
        sales.MapGet("/settings", (ISender sender, CancellationToken ct) => sender.Send(new GetSalesSettings(), ct))
            .WithName("GetSalesSettings").Produces<SalesSettingsDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPut("/settings", (SaveSalesSettings body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveSalesSettings").Saves();
    }

    // Configurare › Nomenclatoare › Vânzări (V1 3.8; macheta v1-08).
    private static void MapNomenclatures(RouteGroupBuilder sales)
    {
        sales.MapGet("/nomenclatures/{kind}", (SalesNomenclatureKind kind, ISender sender, CancellationToken ct) => sender.Send(new GetSalesNomenclature(kind), ct))
            .WithName("GetSalesNomenclature").Produces<IReadOnlyList<SalesNomenclatureRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPost("/nomenclatures", (SaveSalesNomenclature body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateSalesNomenclature").Saves();
        sales.MapPut("/nomenclatures/{id:int}", (int id, SaveSalesNomenclature body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateSalesNomenclature").Saves();
    }

    private static RouteHandlerBuilder Saves(this RouteHandlerBuilder builder) => builder
        .Produces<SalesSaved>()
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status409Conflict);
}
