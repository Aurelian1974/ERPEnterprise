using Erp.Core.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Core.Tests.Api;

/// <summary>Raspunsul 400 declarat central in contractul API (NET-10): ce descrie API Explorer pentru rutele modulelor.</summary>
public sealed class BadRequestResponsesTests
{
    private sealed record Body(string Name);

    [Fact]
    [Trait("Regula", "NET-10")]
    public async Task Operations_that_receive_something_declare_400_and_the_others_do_not()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddErpApi();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddEndpointsApiExplorer();
        await using var app = builder.Build();
        app.MapGet("/ruta/{id:int}", (int id) => id);
        app.MapGet("/interogare", (string? text) => text ?? "");
        app.MapPost("/corp", (Body body) => body.Name);
        app.MapGet("/nimic", (HttpContext http, TimeProvider time, CancellationToken ct) => "ok");
        app.MapPost("/declarat", (Body body) => body.Name).ProducesProblem(StatusCodes.Status400BadRequest);
        await app.StartAsync(TestContext.Current.CancellationToken);

        var described = app.Services.GetRequiredService<IApiDescriptionGroupCollectionProvider>().ApiDescriptionGroups.Items
            .SelectMany(g => g.Items)
            .ToDictionary(d => d.RelativePath!, d => d.SupportedResponseTypes.Where(r => r.StatusCode == 400).ToList());

        foreach (var path in new[] { "ruta/{id:int}", "interogare", "corp" })
        {
            var declared = Assert.Single(described[path]);
            Assert.Equal(typeof(HttpValidationProblemDetails), declared.Type);
            Assert.Equal("application/problem+json", Assert.Single(declared.ApiResponseFormats).MediaType);
        }

        Assert.Empty(described["nimic"]);
        // Declaratia proprie a rutei ramane singura, cu tipul ei.
        Assert.Equal(typeof(Microsoft.AspNetCore.Mvc.ProblemDetails), Assert.Single(described["declarat"]).Type);
    }
}
