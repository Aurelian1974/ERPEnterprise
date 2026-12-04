namespace Erp.Core.Contracts;

/// <summary>Raspunsul VIES: IsValid null = serviciul n-a raspuns.</summary>
public sealed record ViesResult(bool? IsValid, DateOnly RequestDate, string? TraderName, string? TraderAddress, string? ConsultationNumber, string? Error);

/// <summary>
/// Verificarea codului de TVA in VIES (Achizitii A6 4.1, Vanzari V5 3.4), folosita de Achizitii si de Vanzari; apelul il va face modulul Integrari (02.14),
/// pe acelasi port. Implementarea implicita a Nucleului apeleaza serviciul REST public al Comisiei Europene.
/// </summary>
public interface IViesClient
{
    Task<ViesResult> CheckAsync(string countryCode, string vatNumber, CancellationToken ct);
}

public static class ViesNumbers
{
    /// <summary>Codul de tara VIES (Grecia e „EL”) si numarul fara prefixul tarii, fara spatii si separatori.</summary>
    public static (string Country, string Number) Split(string countryCode, string fiscalCode)
    {
        ArgumentNullException.ThrowIfNull(countryCode);
        ArgumentNullException.ThrowIfNull(fiscalCode);
        var country = countryCode == "GR" ? "EL" : countryCode;
        var clean = new string([.. fiscalCode.Where(char.IsLetterOrDigit)]).ToUpperInvariant();
        if (clean.StartsWith(country, StringComparison.Ordinal) || clean.StartsWith(countryCode, StringComparison.Ordinal))
        {
            clean = clean[2..];
        }

        return (country, clean);
    }
}
