using Erp.Core.Contracts;

namespace Erp.Purchasing.Application.Import;

/// <summary>O rata de taxa vamala, antidumping sau compensatorie (A6 3.1.1); GroupCountries = tarile grupului, cand rata e pe un grup.</summary>
public sealed record DutyRate(int Id, string CnCode, string? CountryCode, int? CountryGroupId, IReadOnlyCollection<string> GroupCountries, string PreferenceCode,
    byte MeasureType, decimal RatePct, string? ProofOfOriginType, DateOnly ValidFrom, DateOnly? ValidTo);

/// <summary>Propunerea pe o linie de DVI: rata taxei vamale (null = nicio rata gasita), rata antidumping sau compensatorie adunata si de unde vine rata.</summary>
public sealed record DutyProposal(decimal? DutyRatePct, decimal AdditionalRatePct, string? Source);

/// <summary>Regulile A6 ca logica pura: taxele propuse dupa cod, origine si preferinta (3.1.1) si repartizarea unui cost pe linii dupa o baza (3.4).</summary>
public static class ImportCostRules
{
    /// <summary>
    /// Rata taxei vamale, in ordine: codul + tara de origine + preferinta liniei; codul + grupul tarii + preferinta; rata erga omnes a codului. O rata preferentiala
    /// (alta decat 100) se aplica doar cu dovada de origine; fara ea se propune rata erga omnes. Antidumpingul si compensatoria (MeasureType 2, 3) pentru cod si
    /// origine se aduna. Un cod TARIC de 10 cifre ia intai ratele lui, apoi pe ale codului NC8.
    /// </summary>
    public static DutyProposal Propose(IReadOnlyList<DutyRate> rates, string ncCode, string? origin, string preference, bool hasProof, DateOnly date)
    {
        var nc8 = ncCode.Length > 8 ? ncCode[..8] : ncCode;
        var valid = rates.Where(r => r.ValidFrom <= date && (r.ValidTo is null || r.ValidTo >= date) && (r.CnCode == ncCode || r.CnCode == nc8))
            .OrderByDescending(r => r.CnCode.Length).ToList();
        bool Matches(DutyRate r, string? country) => country is not null && (r.CountryCode == country || r.GroupCountries.Contains(country));

        DutyRate? duty = null;
        var effectivePreference = preference != "100" && !hasProof ? "100" : preference;
        var duties = valid.Where(r => r.MeasureType == 1).ToList();
        duty = duties.FirstOrDefault(r => r.CountryCode is not null && r.CountryCode == origin && r.PreferenceCode == effectivePreference)
            ?? duties.FirstOrDefault(r => r.CountryGroupId is not null && Matches(r, origin) && r.PreferenceCode == effectivePreference)
            ?? duties.FirstOrDefault(r => r.CountryCode is null && r.CountryGroupId is null && r.PreferenceCode == "100");
        var additional = valid.Where(r => r.MeasureType is 2 or 3 && Matches(r, origin)).GroupBy(r => r.MeasureType).Sum(g => g.First().RatePct);
        var source = duty is null ? null
            : duty.CountryCode is not null ? $"rata pentru {duty.CountryCode}, preferința {duty.PreferenceCode}"
            : duty.CountryGroupId is not null ? $"rata grupului de țări, preferința {duty.PreferenceCode}"
            : "rata erga omnes";
        return new DutyProposal(duty?.RatePct, additional, source);
    }

    /// <summary>
    /// Imparte suma pe linii proportional cu baza lor (valoare, cantitate, greutate, volum), rotunjind cu precizia firmei; ultima linie ia restul, ca suma sa se pastreze.
    /// Baze toate zero: 53657 la greutate si volum, altfel impartire egala.
    /// </summary>
    public static IReadOnlyList<decimal> Split(decimal amount, IReadOnlyList<decimal> basis, PrecisionInfo amounts)
    {
        ArgumentNullException.ThrowIfNull(basis);
        if (basis.Count == 0)
        {
            return [];
        }

        var total = basis.Sum();
        var result = new decimal[basis.Count];
        var left = amount;
        for (var i = 0; i < basis.Count; i++)
        {
            result[i] = i == basis.Count - 1
                ? left
                : PrecisionRounding.Amount(total == 0m ? amount / basis.Count : amount * basis[i] / total, amounts);
            left -= result[i];
        }

        return result;
    }

    /// <summary>Baza propusa (3.4): transportul dupa greutate daca toate liniile au greutate, altfel dupa valoare; comisionul si asigurarea dupa valoare; manipularea dupa cantitate.</summary>
    public static AllocationBasis ProposedBasis(byte component, bool allLinesHaveWeight) => component switch
    {
        4 or 5 => allLinesHaveWeight ? AllocationBasis.Weight : AllocationBasis.Value,
        8 => AllocationBasis.Quantity,
        _ => AllocationBasis.Value,
    };

    /// <summary>MRN-ul: 18 caractere alfanumerice (53652).</summary>
    public static bool IsMrn(string? mrn) => mrn is { Length: 18 } && mrn.All(char.IsAsciiLetterOrDigit);
}
