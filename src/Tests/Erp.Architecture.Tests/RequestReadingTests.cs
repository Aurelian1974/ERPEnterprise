using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Erp.Core.Api;

namespace Erp.Architecture.Tests;

/// <summary>Citirea cererilor (NET-10, R104, R110): o lista lipsa sau un element null da o eroare de citire (400), nu una neprevazuta (500).</summary>
public sealed class RequestReadingTests
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver().WithAddedModifier(DecimalText.Apply).WithAddedModifier(RequiredValues.Apply),
    };

    /// <summary>
    /// O comanda care isi calculeaza baza din liste (alegerile unei generari) le citeste in constructor, inaintea verificarii comune: acolo trebuie
    /// sa sara peste lista lipsa si peste elementele null.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "NET-10")]
    public void No_request_throws_an_unexpected_error_while_it_is_read()
    {
        var requests = Directory.EnumerateFiles(AppContext.BaseDirectory, "Erp.*.Application.dll").Select(Assembly.LoadFrom)
            .SelectMany(a => a.GetTypes())
            .Where(t => t is { IsAbstract: false, IsGenericTypeDefinition: false } && typeof(MediatR.IBaseRequest).IsAssignableFrom(t))
            .ToList();
        Assert.True(requests.Count > 500, $"Prea putine cereri gasite: {requests.Count}.");

        var checkedLists = 0;
        var problems = new List<string>();
        foreach (var request in requests)
        {
            var lists = request.GetProperties().Where(p => p.PropertyType != typeof(string) && p.PropertyType != typeof(byte[])
                && typeof(IEnumerable).IsAssignableFrom(p.PropertyType)).Select(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name)).ToList();
            checkedLists += lists.Count;
            foreach (var json in lists.SelectMany(l => new[] { $$"""{"{{l}}":[null]}""", $$"""{"{{l}}":null}""" }))
            {
                try
                {
                    JsonSerializer.Deserialize(json, request, Options);
                }
                catch (Exception error) when (error is JsonException or NotSupportedException)
                {
                    // Refuzul asteptat, respectiv un tip care nu se citeste din JSON (fisierele incarcate).
                }
                catch (Exception error)
                {
                    problems.Add($"{request.FullName} {json}: {error.GetType().Name}");
                }
            }
        }

        Assert.True(checkedLists > 150, $"Prea putine liste verificate: {checkedLists}.");
        Assert.Empty(problems);
    }
}
