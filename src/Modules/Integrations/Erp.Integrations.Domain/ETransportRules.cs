namespace Erp.Integrations.Domain;

/// <summary>
/// Regulile RO e-Transport (02.14, 4.7; ghidul RO e-Transport 2025 si „Serviciile Etransport”, 9.1): fereastra declararii (cel mult 3 zile calendaristice
/// inainte de transport), valabilitatea UIT-ului, calea de incarcare (schema v2) si codurile de judet ale schemei.
/// </summary>
public static class ETransportRules
{
    /// <summary>55501.</summary>
    public const string DateWindowCode = "INTG_ETRANSPORT_DATE_WINDOW";

    /// <summary>55502.</summary>
    public const string IncompleteCode = "INTG_ETRANSPORT_INCOMPLETE";

    /// <summary>Tipul operatiunii pentru achizitia intracomunitara (AIC), cu UIT valabil 15 zile.</summary>
    public const string IntraCommunityAcquisition = "10";

    public const int MaxDaysAhead = 3;

    /// <summary>Data transportului e cel mult 3 zile calendaristice dupa ziua curenta (ora Romaniei).</summary>
    public static bool IsWithinWindow(DateOnly transportDate, DateOnly today) => transportDate <= today.AddDays(MaxDaysAhead);

    /// <summary>
    /// Ultima zi in care UIT-ul se poate folosi: 5 zile calendaristice cu ziua transportului (15 la AIC). ANAF intoarce in <c>data_exp_uit</c> prima zi
    /// in care codul e expirat (data transportului plus 5, respectiv 15).
    /// </summary>
    public static DateOnly UitValidUntil(DateOnly transportDate, string operationTypeCode) =>
        transportDate.AddDays(operationTypeCode == IntraCommunityAcquisition ? 14 : 4);

    /// <summary>Calea relativa la adresa API a mediului: ETRANSPORT/ws/v1/upload/ETRANSP/{cif}/2 (schema v2).</summary>
    public static string Endpoint(string cif)
    {
        var digits = AnafEInvoiceRules.Digits(cif) ?? throw new ArgumentException("CIF-ul firmei lipsește.", nameof(cif));
        return $"ETRANSPORT/ws/v1/upload/ETRANSP/{digits}/2";
    }

    /// <summary>Tipul cererii pentru operatiile pe un UIT existent.</summary>
    public static bool IsETransport(AnafRequestKind kind) => kind >= AnafRequestKind.ETransportNotification;

    /// <summary>Codul de judet al schemei (codul SIRUTA al judetului) dupa indicativul din Nucleu (AB, ..., B); null daca nu exista.</summary>
    public static int? CountyCode(string? county) =>
        county is not null && Counties.TryGetValue(county.Trim().ToUpperInvariant(), out var code) ? code : null;

    private static readonly Dictionary<string, int> Counties = new(StringComparer.Ordinal)
    {
        ["AB"] = 1, ["AR"] = 2, ["AG"] = 3, ["BC"] = 4, ["BH"] = 5, ["BN"] = 6, ["BT"] = 7, ["BV"] = 8, ["BR"] = 9, ["BZ"] = 10, ["CS"] = 11, ["CL"] = 51,
        ["CJ"] = 12, ["CT"] = 13, ["CV"] = 14, ["DB"] = 15, ["DJ"] = 16, ["GL"] = 17, ["GR"] = 52, ["GJ"] = 18, ["HR"] = 19, ["HD"] = 20, ["IL"] = 21,
        ["IS"] = 22, ["IF"] = 23, ["MM"] = 24, ["MH"] = 25, ["MS"] = 26, ["NT"] = 27, ["OT"] = 28, ["PH"] = 29, ["SM"] = 30, ["SJ"] = 31, ["SB"] = 32,
        ["SV"] = 33, ["TR"] = 34, ["TM"] = 35, ["TL"] = 36, ["VS"] = 37, ["VL"] = 38, ["VN"] = 39, ["B"] = 40,
    };
}
