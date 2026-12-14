using Erp.Core.Contracts;
using Erp.Licensing;

namespace Erp.Core.Infrastructure.Licensing;

/// <summary>
/// Modulul de licenta al codului care ruleaza in fundal (02.01, 4.4 pasul 3): consumatorii outbox-ului si joburile Worker-ului ale modulelor
/// nelicentiate nu ruleaza. Modulul vine din numele ansamblului (<c>Erp.Sales.Infrastructure</c> → <c>Sales</c>); ansamblurile care nu numesc
/// un modul cunoscut (Nucleul, Worker-ul, bibliotecile comune) tin de Core, mereu activ.
/// </summary>
public static class LicensedModule
{
    public static string Of(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        var parts = (type.Assembly.GetName().Name ?? string.Empty).Split('.');
        return parts.Length >= 2 && string.Equals(parts[0], "Erp", StringComparison.Ordinal) && LicenseModules.Known.Contains(parts[1])
            ? parts[1]
            : LicenseModules.Core;
    }

    /// <summary>Codul tipului dat poate rula cu licenta curenta.</summary>
    public static bool IsActive(ILicenseInfo license, Type type)
    {
        ArgumentNullException.ThrowIfNull(license);
        return license.IsModuleActive(Of(type));
    }
}
