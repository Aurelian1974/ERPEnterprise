using System.Globalization;

namespace Erp.Core.Contracts;

public enum ErpErrorKind
{
    Validation,
    Unauthenticated,
    Forbidden,
    NotFound,
    Conflict,

    /// <summary>Un serviciu extern (de exemplu ANAF) nu raspunde sau raspunde cu eroare: 503, se poate reincerca.</summary>
    Unavailable,
}

/// <summary>
/// Eroare de business cu cod stabil MODUL_EROARE si mesaj in romana (NET-09). API-ul o intoarce ca ProblemDetails (NET-10):
/// 400 validare, 401 neautentificat, 403 drepturi sau licenta, 404 inexistent, 409 conflict, 503 serviciu extern indisponibil.
/// </summary>
public class ErpException(ErpErrorKind kind, string code, string message, Exception? inner = null) : Exception(message, inner)
{
    public ErpErrorKind Kind { get; } = kind;

    public string Code { get; } = code;

    public static ErpException NotFound(string code, string message) => new(ErpErrorKind.NotFound, code, message);

    public static ErpException Conflict(string code, string message) => new(ErpErrorKind.Conflict, code, message);
}

/// <summary>400 cu erorile pe camp (4.1 pasul 4); mesajul unui camp dintr-o lista a cererii spune si randul (<see cref="RowPosition"/>).</summary>
public sealed class ErpValidationException(IReadOnlyDictionary<string, string[]> errors)
    : ErpException(ErpErrorKind.Validation, CoreErrorCodes.Validation, "Datele trimise nu sunt valide.")
{
    public IReadOnlyDictionary<string, string[]> Errors { get; } =
        errors.ToDictionary(e => e.Key, e => Array.ConvertAll(e.Value, m => RowPosition.Before(e.Key, m)), StringComparer.Ordinal);
}

/// <summary>
/// Pozitia randului in fata mesajului („Linia 3: …”, „Linia 3, rândul 1: …”), luata din calea campului (<c>lines[2].qty</c>), oriunde s-a refuzat cererea: la citire,
/// la validare sau in handler (R260). Fara ea, un document cu multe linii nu spune unde e greseala. Interfata recunoaste forma ei (<c>api/problem.ts</c>).
/// </summary>
internal static class RowPosition
{
    /// <summary>Liniile alese dintr-un document sursa: randurile bifate, nu cele de pe ecran, deci numarul lor nu ar spune nimic.</summary>
    private const string Picks = "picks";

    public static string Before(string field, string message)
    {
        var rows = new List<string>();
        foreach (var part in field.Split('.'))
        {
            var open = part.IndexOf('[', StringComparison.Ordinal);
            if (open <= 0 || !int.TryParse(part.AsSpan(open + 1).TrimEnd(']'), NumberStyles.None, CultureInfo.InvariantCulture, out var index)
                || part.AsSpan(0, open).Equals(Picks, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var isLine = part.AsSpan(0, open).Equals("lines", StringComparison.OrdinalIgnoreCase);
            var name = (isLine, rows.Count) switch { (true, 0) => "Linia", (false, 0) => "Rândul", (true, _) => "linia", _ => "rândul" };
            rows.Add(string.Create(CultureInfo.InvariantCulture, $"{name} {index + 1}"));
        }

        return rows.Count == 0 ? message : $"{string.Join(", ", rows)}: {message}";
    }
}

/// <summary>
/// Maparea codurilor THROW ale unui modul la erori API (NET-09): un singur tabel per modul, inregistrat de infrastructura modulului
/// (plajele din Bune practici 8.3). Aici, in contracte, ca modulele sa nu depinda de infrastructura Nucleului (P1).
/// </summary>
public interface ISqlErrorMap
{
    IReadOnlyDictionary<int, (ErpErrorKind Kind, string Code)> Errors { get; }
}

/// <summary>Codurile API ale Nucleului folosite de pipeline (02.01, 4.1 si 7).</summary>
public static class CoreErrorCodes
{
    public const string Unauthenticated = "CORE_UNAUTHENTICATED";
    public const string Forbidden = "CORE_FORBIDDEN";
    public const string ModuleNotLicensed = "CORE_MODULE_NOT_LICENSED";
    public const string LicenseReadOnly = "CORE_LICENSE_READ_ONLY";
    public const string FiscalCodeNotLicensed = "CORE_FISCAL_CODE_NOT_LICENSED";
    public const string CompanyNotLicensed = "CORE_COMPANY_NOT_LICENSED";
    public const string LicenseInvalid = "CORE_LICENSE_INVALID";
    public const string LicenseOlder = "CORE_LICENSE_OLDER";
    public const string Validation = "CORE_VALIDATION";
    public const string BadRequest = "CORE_BAD_REQUEST";
    public const string ValueTooLarge = "CORE_VALUE_TOO_LARGE";
    public const string PeriodClosed = "CORE_PERIOD_CLOSED";
    public const string ResourceBusy = "CORE_RESOURCE_BUSY";
    public const string IdempotencyKeyReused = "CORE_IDEMPOTENCY_KEY_REUSED";
    public const string ConcurrencyConflict = "CORE_CONCURRENCY_CONFLICT";
}
