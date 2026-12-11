namespace Erp.FixedAssets.Contracts;

/// <summary>
/// Situatia activelor imobilizate din registrul mijloacelor fixe (02.15 M7 6, 4.2; pasul M7.5), pe regimul contabil, pe conturile grupelor (contul de
/// imobilizare, cu amortizarea si ajustarea lui): sold initial, cresteri, reduceri, din care dezmembrari si casari (iesirile prin casare) si sold final,
/// pentru brut, amortizare si ajustari. Formularul F40 il face Finantele (C5), care pune conturile pe randurile lui; de aici ia „din care dezmembrari si
/// casari”, pe care balanta nu le poate separa de celelalte iesiri.
/// </summary>
public sealed record FixedAssetStatementRowDto(string AccountCode, string? DepreciationAccountCode, string? ImpairmentAccountCode, decimal GrossOpening,
    decimal GrossIncreases, decimal GrossDecreases, decimal GrossScrapped, decimal GrossClosing, decimal DepreciationOpening, decimal DepreciationYear,
    decimal DepreciationDecreases, decimal DepreciationClosing, decimal ImpairmentOpening, decimal ImpairmentIncreases, decimal ImpairmentDecreases,
    decimal ImpairmentClosing);

public interface IFixedAssetStatementQuery
{
    /// <summary>Pentru C5: situatia pe lunile perioadei From..To (exercitiul financiar), din jurnalul de valori.</summary>
    Task<IReadOnlyList<FixedAssetStatementRowDto>> GetAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct);
}
