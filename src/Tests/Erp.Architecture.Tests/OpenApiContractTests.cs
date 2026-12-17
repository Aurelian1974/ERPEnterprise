using System.Text.Json;

namespace Erp.Architecture.Tests;

/// <summary>Contractul OpenAPI din depozit (openapi/erp-api.json), tinut la zi de „npm run api” si comparat cu Host-ul de check:api (UI-03b).</summary>
public sealed class OpenApiContractTests
{
    [Fact]
    [Trait("Regula", "NET-10")]
    public void Every_operation_that_receives_something_declares_400()
    {
        using var contract = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "Web", "erp-web", "openapi", "erp-api.json")));
        var operations = contract.RootElement.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject().Select(o => (Name: o.Name.ToUpperInvariant() + " " + path.Name, Operation: o.Value)))
            .ToList();
        var receiving = operations.Where(o => o.Operation.TryGetProperty("requestBody", out _)
            || (o.Operation.TryGetProperty("parameters", out var parameters) && parameters.GetArrayLength() > 0)).ToList();

        Assert.NotEmpty(receiving);
        var missing = receiving.Where(o => !o.Operation.GetProperty("responses").TryGetProperty("400", out _)).Select(o => o.Name).ToList();
        Assert.True(missing.Count == 0, $"NET-10: {missing.Count} operatii cu parametri sau corp nu declara 400 in contract (rulati „npm run api”): "
            + string.Join(", ", missing.Take(10)));
    }

    private static string RepositoryRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "Erp.slnx")))
            {
                return folder.FullName;
            }
        }

        throw new InvalidOperationException("Radacina depozitului (Erp.slnx) nu a fost gasita.");
    }
}
