using Erp.Core.Contracts;
using Erp.Finance.Application.Bank;
using Erp.Finance.Application.Treasury;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Domain;

namespace Erp.Finance.Application.Fx;

/// <summary>O diferenta de curs realizata (macheta f4-02). Source: 1 alocare, 2 schimb valutar, 3 iesire din cont, 4 indexare.</summary>
public sealed record FxDifferenceDto(long Id, DateOnly DifferenceDate, byte Source, int? PartnerId, string? PartnerName, PartnerRole? Role, long? OpenItemId,
    string? DocumentNo, long? AllocationId, string? CounterDocumentNo, string? AccountCode, string? CounterAccountCode, string CurrencyCode, string ForeignAmount,
    string CarryingAmountRon, string SettlementAmountRon, string DifferenceRon, string GlAccountCode, bool IsIndexed, bool IsReversal, bool IsCorrection);

/// <summary>Totalul pe cont de diferenta (765, 768, 665, 668) pe interval.</summary>
public sealed record FxAccountTotalDto(string GlAccountCode, string DifferenceRon);

/// <summary>Diferentele de pe interval; totalurile si <paramref name="Total"/> sunt pe toate randurile filtrului, chiar daca ecranul arata numai primele (Items).</summary>
public sealed record FxDifferencesDto(DateOnly From, DateOnly To, string GainRon, string LossRon, string NetRon, string CorrectionsRon,
    IReadOnlyList<FxAccountTotalDto> Accounts, IReadOnlyList<FxDifferenceDto> Items, int Total);

/// <summary>Totalul unui cont pe toate randurile filtrului: castigurile si pierderile pozitive, corectiile cu semn.</summary>
public sealed record FxAccountTotalRow(string GlAccountCode, int Lines, decimal GainRon, decimal LossRon, decimal CorrectionsRon);

/// <summary>Filtrul diferentelor de curs, acelasi pentru lista si pentru totaluri.</summary>
public sealed record FxDifferenceFilter(int CompanyId, DateOnly From, DateOnly To, byte? Source, string? CurrencyCode, int? PartnerId, string? Search);

public sealed record FxDifferenceRow(long Id, DateOnly DifferenceDate, byte Source, int? PartnerId, string? PartnerName, PartnerRole? Role, long? OpenItemId,
    string? DocumentNo, long? AllocationId, string? CounterDocumentNo, string? AccountCode, string? CounterAccountCode, string CurrencyCode, decimal ForeignAmount,
    decimal CarryingAmountRon, decimal SettlementAmountRon, decimal DifferenceRon, string GlAccountCode, bool IsIndexed, bool IsReversal, bool IsCorrection);

/// <summary>Un element al pozitiei valutare. Category: 1 conturi si case, 2 creante, 3 efecte, 4 datorii; suma cu semnul (active +, pasive −).</summary>
public sealed record FxExposureRow(byte Category, string CurrencyCode, string Name, string? Description, DateOnly? DueDate, decimal Amount, decimal CarryingAmountRon);

public sealed record FxExposureItemDto(byte Category, string Name, string? Description, DateOnly? DueDate, string Amount, string? ValueRon);

/// <summary>Pozitia pe o moneda (macheta f4-03): conturi, creante, efecte, datorii, pozitia neta, cursul zilei, valoarea in lei si impactul la +1%.</summary>
public sealed record FxExposureCurrencyDto(string CurrencyCode, string Treasury, string Receivables, string Papers, string Payables, string Net, string? Rate,
    string? NetRon, string? ImpactOnePercentRon, IReadOnlyList<FxExposureItemDto> Items);

public sealed record FxExposureDto(DateOnly AsOf, bool IncludesAdvances, string? TotalRon, string? TotalImpactRon, IReadOnlyList<FxExposureCurrencyDto> Currencies);

/// <summary>Rapoartele multivaluta (fin.usp_FxDifference_List, fin.usp_FxDifference_Totals, fin.usp_FxExposure_Report, NET-06).</summary>
public interface IFxReportStore
{
    /// <summary>Diferentele, cele mai noi intai: prima pagina (ecranul) sau toate (exportul, SP-10).</summary>
    Task<IReadOnlyList<FxDifferenceRow>> DifferencesAsync(FxDifferenceFilter filter, bool all, CancellationToken ct);

    Task<IReadOnlyList<FxAccountTotalRow>> DifferenceTotalsAsync(FxDifferenceFilter filter, CancellationToken ct);

    Task<IReadOnlyList<FxExposureRow>> ExposureAsync(int companyId, DateOnly asOf, bool includeAdvances, CancellationToken ct);
}

/// <summary>Diferentele de curs realizate pe interval (F4 10; macheta f4-02), cu totalurile pe cont, castiguri, pierderi si corectiile reevaluarii.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.FxView)]
public sealed record GetFxDifferences(DateOnly? From = null, DateOnly? To = null, byte? Source = null, string? CurrencyCode = null, int? PartnerId = null,
    string? Search = null, bool All = false) : IQuery<FxDifferencesDto>;

internal sealed class GetFxDifferencesHandler(IFxReportStore store, ICurrentContext context, TimeProvider time) : IQueryHandler<GetFxDifferences, FxDifferencesDto>
{
    public async Task<FxDifferencesDto> Handle(GetFxDifferences request, CancellationToken cancellationToken)
    {
        var today = BusinessDay.Today(time);
        var to = request.To ?? today;
        var from = request.From ?? new DateOnly(to.Year, to.Month, 1);
        var filter = new FxDifferenceFilter(context.CompanyId, from, to, request.Source, string.IsNullOrWhiteSpace(request.CurrencyCode) ? null
            : request.CurrencyCode.Trim().ToUpperInvariant(), request.PartnerId, string.IsNullOrWhiteSpace(request.Search) ? null : request.Search.Trim());
        var rows = await store.DifferencesAsync(filter, request.All, cancellationToken).ConfigureAwait(false);
        // Totalurile vin din SQL, pe toate randurile filtrului: ecranul arata numai prima pagina.
        var totals = await store.DifferenceTotalsAsync(filter, cancellationToken).ConfigureAwait(false);
        var (gain, loss) = (totals.Sum(t => t.GainRon), totals.Sum(t => t.LossRon));
        var accounts = totals.OrderBy(t => t.GlAccountCode, StringComparer.Ordinal)
            .Select(t => new FxAccountTotalDto(t.GlAccountCode, Money.Format(t.GainRon - t.LossRon))).ToList();
        return new FxDifferencesDto(from, to, Money.Format(gain), Money.Format(loss), Money.Format(gain - loss),
            Money.Format(totals.Sum(t => t.CorrectionsRon)), accounts,
            rows.Select(r => new FxDifferenceDto(r.Id, r.DifferenceDate, r.Source, r.PartnerId, r.PartnerName, r.Role, r.OpenItemId, r.DocumentNo, r.AllocationId,
                r.CounterDocumentNo, r.AccountCode, r.CounterAccountCode, r.CurrencyCode, Money.Format(r.ForeignAmount), Money.Format(r.CarryingAmountRon),
                Money.Format(r.SettlementAmountRon), Money.Format(r.DifferenceRon), r.GlAccountCode, r.IsIndexed, r.IsReversal, r.IsCorrection)).ToList(),
            totals.Sum(t => t.Lines));
    }
}

/// <summary>
/// Pozitia valutara la o data (F4 10; macheta f4-03): pe moneda, conturile si casele, creantele, efectele si datoriile, pozitia neta, valoarea ei
/// in lei la cursul BNR al zilei si castigul nerealizat la o apreciere a valutei cu 1%. Avansurile doar la cerere (implicit setarea firmei).
/// </summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.FxView)]
public sealed record GetFxExposure(DateOnly? AsOf = null, bool? IncludeAdvances = null) : IQuery<FxExposureDto>;

internal sealed class GetFxExposureHandler(IFxReportStore store, IExchangeRateProvider rates, IFinanceSettings settings, IPrecisionService precision,
    ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetFxExposure, FxExposureDto>
{
    public async Task<FxExposureDto> Handle(GetFxExposure request, CancellationToken cancellationToken)
    {
        var asOf = request.AsOf ?? BusinessDay.Today(time);
        var includeAdvances = request.IncludeAdvances ?? await settings.RevalueAdvancesAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        var rows = await store.ExposureAsync(context.CompanyId, asOf, includeAdvances, cancellationToken).ConfigureAwait(false);
        var amounts = await precision.ResolveAsync(context.CompanyId, null, null, cancellationToken).ConfigureAwait(false);
        var currencies = new List<FxExposureCurrencyDto>();
        decimal? total = 0m;
        foreach (var group in rows.GroupBy(r => r.CurrencyCode).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            decimal? perUnit = null;
            try
            {
                perUnit = (await rates.GetClosingRateAsync(group.Key, asOf, cancellationToken).ConfigureAwait(false)).PerUnit;
            }
            catch (ErpException e) when (e.Kind == ErpErrorKind.NotFound)
            {
            }

            decimal Sum(byte category) => group.Where(r => r.Category == category).Sum(r => r.Amount);
            var net = group.Sum(r => r.Amount);
            // Marimea rotunjita, semnul dupa, ca reevaluarea (fin.usp_FxRevaluation_Generate, core.fn_RoundMagnitude): pasivele sunt negative (R112).
            decimal? netRon = perUnit is { } p ? PrecisionRounding.Magnitude(net * p, amounts) : null;
            total = total is null || netRon is null ? null : total + netRon;
            currencies.Add(new FxExposureCurrencyDto(group.Key, Money.Format(Sum(1)), Money.Format(Sum(2)), Money.Format(Sum(3)), Money.Format(Sum(4)),
                Money.Format(net), perUnit?.ToString(System.Globalization.CultureInfo.InvariantCulture), netRon is { } n ? Money.Format(n) : null,
                netRon is { } i ? Money.Format(PrecisionRounding.Magnitude(i / 100m, amounts)) : null,
                group.Select(r => new FxExposureItemDto(r.Category, r.Name, r.Description, r.DueDate, Money.Format(r.Amount),
                    perUnit is { } u ? Money.Format(PrecisionRounding.Magnitude(r.Amount * u, amounts)) : null)).ToList()));
        }

        return new FxExposureDto(asOf, includeAdvances, total is { } t ? Money.Format(t) : null,
            total is { } ti ? Money.Format(currencies.Sum(c => TextDecimal.Parse(c.ImpactOnePercentRon ?? "0"))) : null, currencies);
    }
}
