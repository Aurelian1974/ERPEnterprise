using System.Reflection;

namespace Erp.Auth;

/// <summary>Resursele de text ale paginilor /account/* si ale mesajelor Identity (AccountText.resx, romana).</summary>
public sealed class AccountText
{
}

/// <summary>
/// Versiunea instalata, pentru subsolul paginilor (AssemblyMetadata ErpVersion a aplicatiei, 10.5). Binarele se inlocuiesc la
/// fiecare instalare si actualizare, iar Host-ul refuza sa porneasca pe o schema care nu le corespunde, deci versiunea kitului
/// din binare este ultima versiune instalata. Un build de dezvoltare (fara ErpKitBuild) nu are versiune de kit: null.
/// </summary>
public static class ProductInfo
{
    public static string? InstalledVersion { get; } = Resolve(Assembly.GetEntryAssembly());

    internal static string? Resolve(Assembly? assembly)
    {
        var metadata = assembly?.GetCustomAttributes<AssemblyMetadataAttribute>().ToArray() ?? [];
        string? Value(string key) => metadata.FirstOrDefault(a => a.Key == key)?.Value;
        return string.Equals(Value("ErpKitBuild"), "true", StringComparison.OrdinalIgnoreCase) && Value("ErpVersion") is { Length: > 0 } version
            ? version
            : null;
    }
}
