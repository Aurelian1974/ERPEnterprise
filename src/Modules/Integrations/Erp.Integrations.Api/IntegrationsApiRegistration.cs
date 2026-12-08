using Erp.Core.Contracts;
using Erp.Integrations.Application.Companies;
using Erp.Integrations.Application.Connections;
using Erp.Integrations.Application.Settings;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Erp.Integrations.Api;

public static class IntegrationsApiRegistration
{
    /// <summary>Pagina din interfata cu conexiunile ANAF (ecranul i1-01), destinatia callback-ului OAuth.</summary>
    public const string ConnectionsPage = "/admin/config/integrari-anaf";

    /// <summary>Endpoint-urile Integrarilor ANAF (02.14, 11), subtiri (NET-03): cererea merge direct in MediatR.</summary>
    public static IEndpointRouteBuilder MapIntegrationsApi(this IEndpointRouteBuilder endpoints)
    {
        var anaf = endpoints.MapGroup("/api/integrations/anaf").WithTags("Integrations");

        anaf.MapGet("/connections", (ISender sender, CancellationToken ct) => sender.Send(new ListAnafConnections(), ct))
            .WithName("ListAnafConnections").Produces<IReadOnlyList<AnafConnectionDto>>();
        anaf.MapPost("/connections", (SaveAnafConnection body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateAnafConnection").Produces<AnafConnectionDto>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status409Conflict);
        anaf.MapPut("/connections/{id:int}", (int id, SaveAnafConnection body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("SaveAnafConnection").Produces<AnafConnectionDto>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        anaf.MapPut("/connections/{id:int}/enabled", (int id, SetAnafConnectionEnabled body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("SetAnafConnectionEnabled").Produces<AnafConnectionDto>().ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);
        anaf.MapGet("/connections/{id:int}/authorize", (int id, ISender sender, CancellationToken ct) => sender.Send(new StartAnafAuthorization(id), ct))
            .WithName("StartAnafAuthorization").Produces<AnafAuthorizationStartDto>().ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        // Callback-ul OAuth (4.1 pasul 3): browserul revine de la logincert.anaf.ro; rezultatul se arata pe pagina conexiunilor, nu ca JSON.
        anaf.MapGet("/callback", async (string? code, string? state, ISender sender, CancellationToken ct) =>
        {
            try
            {
                var connection = await sender.Send(new CompleteAnafAuthorization(code, state), ct).ConfigureAwait(false);
                return Results.Redirect($"{ConnectionsPage}?anaf=ok&connection={connection.Id}");
            }
            catch (ErpException ex)
            {
                return Results.Redirect($"{ConnectionsPage}?anaf=error&code={Uri.EscapeDataString(ex.Code)}");
            }
        }).WithName("AnafOAuthCallback").ExcludeFromDescription();

        anaf.MapGet("/companies", (ISender sender, CancellationToken ct) => sender.Send(new ListAnafCompanies(), ct))
            .WithName("ListAnafCompanies").Produces<IReadOnlyList<AnafServedCompanyDto>>();
        anaf.MapPut("/companies/current", (SaveAnafCompany body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveAnafCompany").Produces<AnafServedCompanyDto>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        anaf.MapGet("/settings", (ISender sender, CancellationToken ct) => sender.Send(new GetIntegrationSettings(), ct))
            .WithName("GetIntegrationSettings").Produces<IntegrationSettingsDto>();
        anaf.MapPut("/settings", (SaveIntegrationSettings body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveIntegrationSettings").Produces<IntegrationSettingsDto>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status409Conflict);
        return endpoints;
    }
}
