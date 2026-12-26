using System.Reflection;
using MediatR;

namespace Erp.Architecture.Tests;

/// <summary>
/// Raspunsurile de tip text ale API-ului (NET-10, NET-25). O ruta care intoarce direct un <see cref="string"/> scrie textul brut, fara ghilimele, desi
/// contractul spune JSON: interfata citeste „5.00” ca numar, iar un numar de document ii da eroare de citire dupa ce serverul a salvat.
/// Textul se trimite cu <c>Results.Json</c> (sau cu <c>Results.Content</c>, daca este deja JSON).
/// </summary>
public sealed class TextResponseTests
{
    [Fact]
    [Trait("Regula", "NET-10")]
    public void No_route_returns_plain_text()
    {
        // Rutele sunt functii anonime din Erp.<Modul>.Api care primesc ISender sau, la rularile pornite direct (facturarea in masa, planurile de
        // facturare), numai CancellationToken; functiile ajutatoare care intorc text nu primesc niciunul.
        var routes = Directory.EnumerateFiles(AppContext.BaseDirectory, "Erp.*.Api.dll").Select(Assembly.LoadFrom)
            .SelectMany(a => a.GetTypes())
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(m => m.GetParameters().Any(p => p.ParameterType == typeof(ISender) || p.ParameterType == typeof(CancellationToken)))
            .ToList();
        Assert.True(routes.Count > 500, $"Prea putine rute gasite: {routes.Count}.");

        var plain = routes.Where(m => m.ReturnType == typeof(string) || m.ReturnType == typeof(Task<string>) || m.ReturnType == typeof(ValueTask<string>))
            .Select(m => $"{m.DeclaringType!.FullName}.{m.Name}({string.Join(", ", m.GetParameters().Select(p => p.ParameterType.Name + " " + p.Name))})")
            .ToList();
        Assert.True(plain.Count == 0, "NET-10: rute care intorc text brut in loc de JSON (folositi Results.Json): " + string.Join("; ", plain));
    }
}
