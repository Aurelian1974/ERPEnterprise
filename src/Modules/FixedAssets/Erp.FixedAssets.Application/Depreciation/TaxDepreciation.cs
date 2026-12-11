using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Register;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Domain;

namespace Erp.FixedAssets.Application.Depreciation;

// Contabil vs fiscal (02.15 M3 3.6; pasul M3.7, ecranul m3-03): amortizarea contabila si cea fiscala pe fisa si luna de referinta, din jurnalul de valori,
// cu plafonul lunar pe bun si cota nedeductibila a grupei (FiscalRules.TaxDeduction). D101: contabilul integral la rd. 28, deductibilul la rd. 11.

/// <summary>O luna de referinta a unei fise (fa.usp_TaxDepreciation_Year).</summary>
public sealed record TaxDepreciationRow(long AssetId, string InventoryNumber, string Name, int AssetGroupId, string AssetGroupCode, string AssetGroupName,
    DateOnly PeriodMonth, decimal BookAmount, decimal TaxAmount, decimal? MonthlyCap, decimal? NonDeductibleShare);

public interface ITaxDepreciationStore
{
    Task<IReadOnlyList<TaxDepreciationRow>> YearAsync(int companyId, int year, int throughMonth, CancellationToken ct);

    /// <summary>Rezerva din reevaluare devenita impozabila (transferul de pe TAX, M4.4), cumulat pe an pana la luna data.</summary>
    Task<decimal> TaxableReserveAsync(int companyId, int year, int throughMonth, CancellationToken ct);

    /// <summary>Valorile fiscale la iesire de la inceputul anului (fa.usp_TaxDepreciation_Disposals, M5.7).</summary>
    Task<FiscalDisposalValues> DisposalsAsync(int companyId, int year, int throughMonth, CancellationToken ct);
}

/// <summary>O luna cu partea deductibila calculata.</summary>
public sealed record TaxDepreciationLine(TaxDepreciationRow Row, decimal Deductible, decimal NonDeductible);

public sealed record FiscalDisposalValues(decimal DisposedTaxNetValue, decimal ShortageNonDeductible, decimal SponsorshipValue);

/// <summary>Calculul partii deductibile, folosit de ecran si de Finante (IFiscalDepreciationQuery).</summary>
public sealed class TaxDepreciationService(ITaxDepreciationStore store, IPrecisionService precision, ILicenseInfo license) : IFiscalDepreciationQuery
{
    public async Task<IReadOnlyList<TaxDepreciationLine>> LinesAsync(int companyId, int year, int throughMonth, CancellationToken ct)
    {
        var rows = await store.YearAsync(companyId, year, throughMonth, ct).ConfigureAwait(false);
        if (rows.Count == 0)
        {
            return [];
        }

        var info = await precision.ResolveAsync(companyId, null, null, ct).ConfigureAwait(false);
        decimal Round(decimal value) => precision.RoundAmount(value, info);
        return [.. rows.Select(r =>
        {
            var (deductible, nonDeductible) = FiscalRules.TaxDeduction(r.TaxAmount, r.MonthlyCap, r.NonDeductibleShare, Round);
            return new TaxDepreciationLine(r, deductible, nonDeductible);
        })];
    }

    public async Task<FiscalDepreciationSummaryDto?> GetSummaryAsync(int companyId, int year, int throughMonth, CancellationToken ct)
    {
        if (!license.IsModuleActive(FixedAssetsModule.Code))
        {
            return null;
        }

        var month = Math.Clamp(throughMonth, 1, 12);
        var lines = await LinesAsync(companyId, year, month, ct).ConfigureAwait(false);
        var taxableReserve = await store.TaxableReserveAsync(companyId, year, month, ct).ConfigureAwait(false);
        var disposals = await store.DisposalsAsync(companyId, year, month, ct).ConfigureAwait(false);
        return new FiscalDepreciationSummaryDto(year, throughMonth, lines.Sum(l => l.Row.BookAmount), lines.Sum(l => l.Row.TaxAmount),
            lines.Sum(l => l.NonDeductible), lines.Sum(l => l.Deductible), taxableReserve)
        {
            DisposedTaxNetValue = disposals.DisposedTaxNetValue, ShortageNonDeductible = disposals.ShortageNonDeductible,
            SponsorshipValue = disposals.SponsorshipValue,
        };
    }
}

/// <summary>Contabil vs fiscal pe an (ecranul m3-03): pe grupe, fisele cu plafon sau cota nedeductibila si randurile D101.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.DepreciationView)]
public sealed record GetTaxDepreciationDifferences(int Year, int ThroughMonth = 12) : IQuery<TaxDepreciationDifferencesDto>;

/// <summary>Sumele unui rand (grupa, fisa sau total), ca text invariant: Difference = fiscal deductibil − contabil (efectul in D101 cu semn schimbat).</summary>
public sealed record TaxDepreciationAmountsDto(string Book, string Tax, string NonDeductible, string Deductible, string Difference);

public sealed record TaxDepreciationGroupDto(int AssetGroupId, string Code, string Name, int Assets, TaxDepreciationAmountsDto Amounts);

/// <summary>O fisa cu plafon lunar sau cota nedeductibila (detaliul autoturismelor din m3-03): lunile plafonate si sumele anului.</summary>
public sealed record TaxDepreciationAssetDto(long AssetId, string InventoryNumber, string Name, string AssetGroupCode, string? MonthlyCap,
    string? NonDeductibleShare, int Months, int CappedMonths, TaxDepreciationAmountsDto Amounts);

public sealed record TaxDepreciationDifferencesDto(int Year, int ThroughMonth, IReadOnlyList<TaxDepreciationGroupDto> Groups,
    IReadOnlyList<TaxDepreciationAssetDto> LimitedAssets, TaxDepreciationAmountsDto Total, string D101Row28, string D101Row11);

internal sealed class TaxDepreciationHandlers(TaxDepreciationService service, ICurrentContext context)
    : IQueryHandler<GetTaxDepreciationDifferences, TaxDepreciationDifferencesDto>
{
    public async Task<TaxDepreciationDifferencesDto> Handle(GetTaxDepreciationDifferences request, CancellationToken cancellationToken)
    {
        if (request.Year is < 1990 or > 2999 || request.ThroughMonth is < 1 or > 12)
        {
            throw new ErpValidationException(new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                [request.ThroughMonth is < 1 or > 12 ? "throughMonth" : "year"] = ["Alegeți anul și luna (1–12)."],
            });
        }

        var lines = await service.LinesAsync(context.CompanyId, request.Year, request.ThroughMonth, cancellationToken).ConfigureAwait(false);
        static string Money(decimal v) => RegisterMoney.Text(v, true)!;
        static TaxDepreciationAmountsDto Amounts(IEnumerable<TaxDepreciationLine> rows)
        {
            var list = rows as IReadOnlyCollection<TaxDepreciationLine> ?? [.. rows];
            decimal book = list.Sum(l => l.Row.BookAmount), deductible = list.Sum(l => l.Deductible);
            return new TaxDepreciationAmountsDto(Money(book), Money(list.Sum(l => l.Row.TaxAmount)), Money(list.Sum(l => l.NonDeductible)), Money(deductible),
                Money(deductible - book));
        }

        var groups = lines.GroupBy(l => (l.Row.AssetGroupId, l.Row.AssetGroupCode, l.Row.AssetGroupName)).OrderBy(g => g.Key.AssetGroupCode, StringComparer.Ordinal)
            .Select(g => new TaxDepreciationGroupDto(g.Key.AssetGroupId, g.Key.AssetGroupCode, g.Key.AssetGroupName, g.Select(l => l.Row.AssetId).Distinct().Count(),
                Amounts([.. g])));
        var limited = lines.Where(l => l.Row.MonthlyCap is not null || l.Row.NonDeductibleShare is > 0m)
            .GroupBy(l => l.Row.AssetId).Select(g =>
            {
                var first = g.First().Row;
                return new TaxDepreciationAssetDto(first.AssetId, first.InventoryNumber, first.Name, first.AssetGroupCode,
                    first.MonthlyCap is { } cap ? Money(cap) : null, first.NonDeductibleShare is { } share ? Money(share) : null, g.Count(),
                    g.Count(l => l.Row.MonthlyCap is { } c && l.Row.TaxAmount > c), Amounts([.. g]));
            }).OrderBy(a => a.AssetGroupCode, StringComparer.Ordinal).ThenBy(a => a.InventoryNumber, StringComparer.Ordinal);
        return new TaxDepreciationDifferencesDto(request.Year, request.ThroughMonth, [.. groups], [.. limited], Amounts(lines),
            Money(lines.Sum(l => l.Row.BookAmount)), Money(lines.Sum(l => l.Deductible)));
    }
}
