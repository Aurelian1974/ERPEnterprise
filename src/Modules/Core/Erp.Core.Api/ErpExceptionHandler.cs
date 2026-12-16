using Erp.Core.Application.Abstractions;
using Erp.Core.Contracts;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.Core.Api;

/// <summary>
/// Erorile API ca ProblemDetails (RFC 9457, NET-10): mesajul erorii in „detail”; „type” e „about:blank”, deci „title” e numele
/// statusului HTTP (RFC 9457, 4.2.1); codul stabil in extensia „code”, corelarea in „correlationId”,
/// erorile pe camp in „errors”. Erorile neprevazute devin 500 fara detalii tehnice; detaliile raman in jurnal.
/// </summary>
public sealed class ErpExceptionHandler(
    IProblemDetailsService problems,
    ISqlErrorTranslator sqlErrors,
    ILogger<ErpExceptionHandler> log) : IExceptionHandler
{
    public const string UnexpectedCode = "CORE_UNEXPECTED_ERROR";

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        // Clientul a renuntat (navigare, reincarcare): nu e o eroare a aplicatiei si nu mai are cine primi raspunsul.
        if (httpContext.RequestAborted.IsCancellationRequested)
        {
            log.LogInformation("Cerere anulată de client: {Method} {Path}", httpContext.Request.Method, httpContext.Request.Path);
            httpContext.Response.StatusCode = StatusCodes.Status499ClientClosedRequest;
            return true;
        }

        // Handler-ul e singleton (ASP.NET Core); contextul cererii e scoped.
        var context = httpContext.RequestServices.GetRequiredService<ICurrentContext>();
        var error = exception as ErpException ?? (exception is BadHttpRequestException bad ? Unreadable(bad) : sqlErrors.Translate(exception));
        var status = error is null ? StatusCodes.Status500InternalServerError
            : exception is BadHttpRequestException { StatusCode: not StatusCodes.Status400BadRequest } other ? other.StatusCode
            : StatusFor(error.Kind);
        if (error is null)
        {
            log.LogError(exception, "Eroare neprevăzută la {Method} {Path}", httpContext.Request.Method, httpContext.Request.Path);
        }

        var details = new ProblemDetails
        {
            Status = status,
            Type = "about:blank",
            Title = ReasonPhrases.GetReasonPhrase(status),
            Detail = error?.Message ?? "A apărut o eroare neprevăzută. Reîncercați sau contactați administratorul.",
        };
        details.Extensions["code"] = error?.Code ?? UnexpectedCode;
        details.Extensions["correlationId"] = context.CorrelationId;
        if (error is ErpValidationException validation)
        {
            details.Extensions["errors"] = validation.Errors;
        }

        httpContext.Response.StatusCode = status;
        return await problems.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = details,
            Exception = exception,
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Corpul sau parametrii cererii nu se pot citi (JSON invalid, tip gresit, parametru lipsa): 400, nu 500. Cand serializatorul
    /// arata campul („$.lines[0].intakeValue”), eroarea se leaga de camp ca la validare (UI-11); textul tehnic ramane in afara raspunsului.
    /// </summary>
    internal static ErpException Unreadable(BadHttpRequestException bad)
    {
        if (bad.InnerException is NullElementException empty)
        {
            return new ErpValidationException(new Dictionary<string, string[]>(StringComparer.Ordinal) { [empty.Field] = ["Lista are un element gol."] });
        }

        if (bad.InnerException is System.Text.Json.JsonException { Path: { Length: > 2 } path } && path.StartsWith("$.", StringComparison.Ordinal))
        {
            return new ErpValidationException(new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                [path[2..]] = ["Valoarea nu are tipul sau formatul așteptat."],
            });
        }

        return new ErpException(ErpErrorKind.Validation, CoreErrorCodes.BadRequest,
            "Cererea nu poate fi citită: corpul sau parametrii nu au formatul așteptat.");
    }

    public static int StatusFor(ErpErrorKind kind) => kind switch
    {
        ErpErrorKind.Validation => StatusCodes.Status400BadRequest,
        ErpErrorKind.Unauthenticated => StatusCodes.Status401Unauthorized,
        ErpErrorKind.Forbidden => StatusCodes.Status403Forbidden,
        ErpErrorKind.NotFound => StatusCodes.Status404NotFound,
        ErpErrorKind.Unavailable => StatusCodes.Status503ServiceUnavailable,
        _ => StatusCodes.Status409Conflict,
    };
}
