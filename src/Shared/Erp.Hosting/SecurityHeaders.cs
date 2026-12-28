using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Erp.Hosting;

/// <summary>Antetele de securitate ale fiecarui raspuns, inclusiv ale erorilor si ale paginii de mentenanta (R229).</summary>
public static class SecurityHeaders
{
    /// <summary>
    /// Ce are voie sa incarce o pagina: numai de pe serverul aplicatiei. Fara scripturi scrise in pagina si fara eval, deci un text care ajunge
    /// HTML nu se executa; de aceea si scripturile paginilor /account/* stau in fisiere. Stilurile din pagina raman permise: componentele
    /// Syncfusion si atributele style au nevoie de ele. data: = pictogramele si fonturile din foile de stil; blob: = imaginile citite din fisiere.
    /// </summary>
    public const string ContentSecurityPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; font-src 'self' data:; "
        + "connect-src 'self'; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'self'";

    /// <summary>
    /// X-Content-Type-Options: nosniff (browserul nu ghiceste tipul unui fisier, deci un atasament sau un export nu devine pagina ori script) si
    /// Content-Security-Policy. Se pun la plecarea raspunsului: tratarea exceptiilor goleste antetele scrise inainte.
    /// </summary>
    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) => app.Use((context, next) =>
    {
        context.Response.OnStarting(static response =>
        {
            var headers = ((HttpResponse)response).Headers;
            headers.XContentTypeOptions = "nosniff";
            headers.ContentSecurityPolicy = ContentSecurityPolicy;
            return Task.CompletedTask;
        }, context.Response);
        return next(context);
    });
}
