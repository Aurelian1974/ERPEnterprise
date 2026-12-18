using System.Text.Encodings.Web;
using System.Text.Unicode;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Localization;

namespace Erp.Auth.Web;

/// <summary>
/// Paginile /account/* deschise printr-un link de pe alt site (webmail; R134). Navigarea vine fara cookie-urile SameSite=Strict (08, 8.7):
/// pagina ar cere autentificarea desi sesiunea e activa, iar tokenul antiforgery nou ar inlocui cookie-ul sesiunii (POST-ul formularului
/// ar da 400, scrierile din fila aplicatiei 403). Raspunsul e o pagina minima, fara cookie-uri, care se reincarca o data de pe acelasi site
/// (adresa intreaga, cu partea de dupa #). O adresa care difera numai prin partea de dupa # nu s-ar reincarca, deci atunci se adauga open=1
/// (marcajul paginii /account/reset). Cererile fara Sec-Fetch-Site (health-check-ul installer-ului, browsere vechi) trec neschimbate.
/// </summary>
public sealed class CrossSiteNavigationMiddleware(RequestDelegate next)
{
    // Diacriticele direct in HTML, ca in paginile Razor (WebEncoderOptions); caracterele speciale HTML raman codificate.
    private static readonly HtmlEncoder Html = HtmlEncoder.Create(UnicodeRanges.All);

    public Task InvokeAsync(HttpContext http, IStringLocalizer<AccountText> text)
    {
        var request = http.Request;
        if (!(HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method))
            || !request.Path.StartsWithSegments("/account")
            || !string.Equals(request.Headers["Sec-Fetch-Site"], "cross-site", StringComparison.Ordinal)
            || !string.Equals(request.Headers["Sec-Fetch-Mode"], "navigate", StringComparison.Ordinal))
        {
            return next(http);
        }

        var self = Html.Encode(request.PathBase.Add(request.Path).ToUriComponent() + request.QueryString.ToUriComponent());
        var label = Html.Encode(text["CrossSite.Continue"]);
        http.Response.StatusCode = StatusCodes.Status200OK;
        http.Response.ContentType = "text/html; charset=utf-8";
        http.Response.Headers.CacheControl = "no-store";
        return http.Response.WriteAsync(
            $"""
            <!DOCTYPE html>
            <html lang="ro"><head><meta charset="utf-8"><meta name="robots" content="noindex"><title>ERP</title>
            <script>var h = location.hash; location.replace(h ? location.pathname + location.search + (location.search ? "&" : "?") + "open=1" + h : location.href);</script></head>
            <body><noscript><a href="{self}">{label}</a></noscript></body></html>
            """,
            http.RequestAborted);
    }
}
