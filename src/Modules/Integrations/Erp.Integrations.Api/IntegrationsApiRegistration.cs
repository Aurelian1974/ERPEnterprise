using Erp.Core.Contracts;
using Erp.Integrations.Application.Companies;
using Erp.Integrations.Application.Connections;
using Erp.Integrations.Application.Inbox;
using Erp.Integrations.Domain;
using Erp.Integrations.Application.Settings;
using Erp.Integrations.Application.Validators;
using Erp.Integrations.Contracts;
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

        // Mesajele SPV si cererile firmei curente (ecranul i2-01, I3).
        anaf.MapGet("/messages", (DateTime? from, DateTime? to, string? kind, byte? status, ISender sender, CancellationToken ct) =>
                sender.Send(new ListAnafMessages(from, to, kind, status), ct))
            .WithName("ListAnafMessages").Produces<IReadOnlyList<AnafMessageDto>>().ProducesValidationProblem();
        anaf.MapGet("/messages/{id:long}/zip", async (long id, ISender sender, CancellationToken ct) =>
            {
                var file = await sender.Send(new GetAnafMessageZip(id), ct);
                return Results.File(file.Content, file.ContentType, file.FileName);
            })
            .WithName("GetAnafMessageZip").Produces(StatusCodes.Status200OK, contentType: "application/zip").ProducesProblem(StatusCodes.Status404NotFound);
        anaf.MapGet("/requests", (DateTime? from, DateTime? to, AnafRequestStatus? status, ISender sender, CancellationToken ct) =>
                sender.Send(new ListAnafRequests(from, to, status), ct))
            .WithName("ListAnafRequests").Produces<IReadOnlyList<AnafRequestRowDto>>();
        anaf.MapPost("/requests/{id:long}/retry", (long id, ISender sender, CancellationToken ct) => sender.Send(new RetryAnafRequest(id), ct))
            .WithName("RetryAnafRequest").Produces<bool>().ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        anaf.MapPost("/inbox/sync", (ISender sender, CancellationToken ct) => sender.Send(new SyncAnafInboxNow(), ct))
            .WithName("SyncAnafInboxNow").Produces<AnafInboxSyncResult>().ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        // Validarea ANAF a unui XML e-Factura si PDF-ul lui (ecranul i4-01, I4).
        anaf.MapPost("/xml/validate", (ValidateEInvoiceXml body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("ValidateEInvoiceXml").Produces<EInvoiceValidation>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        anaf.MapPost("/xml/pdf", async (GetEInvoiceXmlPdf body, ISender sender, CancellationToken ct) =>
            {
                var file = await sender.Send(body, ct);
                return Results.File(file.Content, file.ContentType, file.FileName);
            })
            .WithName("GetEInvoiceXmlPdf").Produces(StatusCodes.Status200OK, contentType: "application/pdf").ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        return endpoints;
    }
}
