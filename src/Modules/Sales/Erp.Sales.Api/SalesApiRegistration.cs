using Erp.Sales.Application;
using Erp.Sales.Application.Agents;
using Erp.Sales.Application.Catalog;
using Erp.Sales.Application.Credit;
using Erp.Sales.Application.Customers;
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
        MapCustomers(sales);
        MapAgents(sales);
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

    // Fisa partenerului › tab-ul Vânzări: condițiile, punctele de livrare, catalogul clientului (V1 3.4–3.6; machetele v1-03, v1-04).
    private static void MapCustomers(RouteGroupBuilder sales)
    {
        sales.MapGet("/customers", (bool? onlyBlocked, int? agentId, ISender sender, CancellationToken ct) =>
                sender.Send(new GetCustomerTermsList(onlyBlocked ?? false, agentId), ct))
            .WithName("GetCustomerTermsList").Produces<IReadOnlyList<CustomerTermsListItem>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/customers/{partnerId:int}/terms", (int partnerId, ISender sender, CancellationToken ct) => sender.Send(new GetCustomerTerms(partnerId), ct))
            .WithName("GetCustomerTerms").Produces<CustomerTermsDetail>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPut("/customers/{partnerId:int}/terms", (int partnerId, SaveCustomerTerms body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { PartnerId = partnerId }, ct))
            .WithName("SaveCustomerTerms").Saves<SalesSavedWithWarnings>();
        sales.MapGet("/customers/{partnerId:int}/delivery-points", (int partnerId, ISender sender, CancellationToken ct) => sender.Send(new GetDeliveryPoints(partnerId), ct))
            .WithName("GetDeliveryPoints").Produces<IReadOnlyList<DeliveryPointDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPost("/customers/{partnerId:int}/delivery-points", (int partnerId, SaveDeliveryPoint body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = null, PartnerId = partnerId }, ct))
            .WithName("CreateDeliveryPoint").Saves();
        sales.MapPut("/customers/{partnerId:int}/delivery-points/{id:int}", (int partnerId, int id, SaveDeliveryPoint body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id, PartnerId = partnerId }, ct))
            .WithName("UpdateDeliveryPoint").Saves();
        sales.MapGet("/customers/{partnerId:int}/exposure", (int partnerId, ISender sender, CancellationToken ct) => sender.Send(new GetCustomerExposure(partnerId), ct))
            .WithName("GetCustomerExposure").Produces<CreditExposure>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/credit-releases", (int? partnerId, bool? onlyOpen, ISender sender, CancellationToken ct) =>
                sender.Send(new GetCreditReleases(partnerId, onlyOpen ?? false), ct))
            .WithName("GetCreditReleases").Produces<IReadOnlyList<CreditReleaseDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPost("/credit-releases", (GrantCreditRelease body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("GrantCreditRelease").Produces<long>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPost("/credit-releases/{id:long}/revoke", (long id, RevokeCreditRelease body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("RevokeCreditRelease").Produces<long>().ProducesProblem(StatusCodes.Status409Conflict);
        sales.MapGet("/customer-items", (int? partnerId, int? itemVariantId, bool? onlyListed, ISender sender, CancellationToken ct) =>
                sender.Send(new GetCustomerItems(partnerId, itemVariantId, onlyListed ?? false), ct))
            .WithName("GetCustomerItems").Produces<IReadOnlyList<CustomerItemDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPost("/customer-items", (SaveCustomerItem body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateCustomerItem").Saves();
        sales.MapPut("/customer-items/{id:int}", (int id, SaveCustomerItem body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateCustomerItem").Saves();
        sales.MapPost("/customer-items/learn", (LearnCustomerItem body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("LearnCustomerItem").Produces<CustomerItemLearned>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status409Conflict);
        sales.MapPost("/customer-items/match", (MatchCustomerLines body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("MatchCustomerLines").Produces<IReadOnlyList<CustomerMatchResult>>().ProducesValidationProblem();
    }

    // Vânzări › Agenți și zone (V1 3.7; macheta v1-05).
    private static void MapAgents(RouteGroupBuilder sales)
    {
        sales.MapGet("/zones", (ISender sender, CancellationToken ct) => sender.Send(new GetSalesZones(), ct))
            .WithName("GetSalesZones").Produces<IReadOnlyList<SalesZoneDto>>();
        sales.MapPost("/zones", (SaveSalesZone body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateSalesZone").Saves();
        sales.MapPut("/zones/{id:int}", (int id, SaveSalesZone body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateSalesZone").Saves();
        sales.MapGet("/agents", (ISender sender, CancellationToken ct) => sender.Send(new GetSalesAgents(), ct))
            .WithName("GetSalesAgents").Produces<IReadOnlyList<SalesAgentDto>>();
        sales.MapPost("/agents", (SaveSalesAgent body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateSalesAgent").Saves();
        sales.MapPut("/agents/{id:int}", (int id, SaveSalesAgent body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateSalesAgent").Saves();
        sales.MapGet("/portfolio", (int? agentId, int? partnerId, ISender sender, CancellationToken ct) => sender.Send(new GetAgentPortfolio(agentId, partnerId), ct))
            .WithName("GetAgentPortfolio").Produces<IReadOnlyList<AgentPortfolioDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPost("/portfolio", (SaveAgentPortfolio body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateAgentPortfolio").Saves();
        sales.MapPut("/portfolio/{id:int}", (int id, SaveAgentPortfolio body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateAgentPortfolio").Saves();
        sales.MapPost("/portfolio/reassign", (ReassignAgentPortfolio body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("ReassignAgentPortfolio").Produces<int>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status409Conflict);
        sales.MapGet("/agents/proposal", (int partnerId, int? deliveryPointId, DateOnly? onDate, ISender sender, CancellationToken ct) =>
                sender.Send(new GetAgentProposal(partnerId, deliveryPointId, onDate), ct))
            .WithName("GetAgentProposal").Produces<AgentProposal>();
    }

    private static RouteHandlerBuilder Saves(this RouteHandlerBuilder builder) => builder.Saves<SalesSaved>();

    private static RouteHandlerBuilder Saves<TResult>(this RouteHandlerBuilder builder) => builder
        .Produces<TResult>()
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status409Conflict);
}
