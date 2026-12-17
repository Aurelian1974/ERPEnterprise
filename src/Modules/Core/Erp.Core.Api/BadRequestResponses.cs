using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ApiExplorer;

namespace Erp.Core.Api;

/// <summary>
/// Contractul OpenAPI spune 400 pentru orice operatie care primeste ceva de la client: o valoare care nu se poate citi sau nu trece validarea
/// raspunde 400 pe orice ruta (NET-10, ErpExceptionHandler), deci raspunsul se declara aici, o singura data, nu pe fiecare ruta. O declaratie
/// proprie a rutei ramane neatinsa; operatiile fara parametri si fara corp nu au ce refuza si nu primesc nimic.
/// </summary>
internal sealed class BadRequestResponses : IApiDescriptionProvider
{
    // OnProvidersExecuted ruleaza dupa ce toate sursele si-au descris rutele, oricare ar fi ordinea.
    public int Order => 0;

    public void OnProvidersExecuting(ApiDescriptionProviderContext context)
    {
    }

    public void OnProvidersExecuted(ApiDescriptionProviderContext context)
    {
        foreach (var operation in context.Results)
        {
            if (operation.ParameterDescriptions.Count == 0
                || operation.SupportedResponseTypes.Any(r => r.StatusCode == StatusCodes.Status400BadRequest))
            {
                continue;
            }

            operation.SupportedResponseTypes.Add(new ApiResponseType
            {
                StatusCode = StatusCodes.Status400BadRequest,
                Type = typeof(HttpValidationProblemDetails),
                ApiResponseFormats = { new ApiResponseFormat { MediaType = "application/problem+json" } },
            });
        }
    }
}
