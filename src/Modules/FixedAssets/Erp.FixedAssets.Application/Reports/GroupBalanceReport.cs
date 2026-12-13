using Erp.Core.Contracts;
using Erp.Finance.Contracts.Periods;
using Erp.Finance.Contracts.Reporting;
using Erp.FixedAssets.Application.Depreciation;
using Erp.FixedAssets.Application.InUse;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Domain;
using Erp.Purchasing.Contracts;

namespace Erp.FixedAssets.Application.Reports;

// Balanta pe grupe (02.15 M7 3.5; pasul M7.4; macheta m7-05), mutata din RegisterReportHandlers la plan 5.1 (13.12.2026, sesiunea 6 E8): randurile si pe
// conturi, lunile de dupa ultima fisa AML validata estimate din plan (la cerere, numai pentru afisare) si, pe regimul contabil, pe langa concordanta C3 pe
// conturile grupelor, doua concordante informative: 231.PRL fata de coada „Imobilizari de preluat” si 8035 fata de obiectele in folosinta.

/// <summary>Felurile concordantei (AssetGroupBalanceCheckDto.Kind): 1-3 conturile grupelor (C3), 4 si 5 informative.</summary>
public static class GroupBalanceCheckKinds
{
    public const byte Gross = 1;
    public const byte Depreciation = 2;
    public const byte Impairment = 3;
    public const byte PendingIntake = 4;
    public const byte InUseObjects = 5;

    /// <summary>Rolul contabil al imobilizarilor de preluat din facturi (contul implicit 231.PRL, cheia AssetPendingIntake).</summary>
    public const string PendingIntakeRole = "AssetPendingIntake";

    /// <summary>Eticheta randului: contul implicit al rolului (seed-ul Finantelor); suma vine din conturile rolului, oricare ar fi.</summary>
    public const string PendingIntakeLabel = "231.PRL";

    public const string InUseObjectsLabel = "8035";
}

internal sealed class AssetGroupBalanceHandler(IRegisterReportStore store, IBalanceQuery balances, IDepreciationRunStore runs, IDepreciationForecast forecast,
    IAssetPurchaseLineReader purchases, IDocumentLinkService links, IInUseIssueStore inUse, ISubledgerLedgerQuery ledgerRoles, IPrecisionService precision,
    ICurrentContext context, TimeProvider time) : IQueryHandler<GetAssetGroupBalance, AssetGroupBalanceDto>
{
    public async Task<AssetGroupBalanceDto> Handle(GetAssetGroupBalance request, CancellationToken cancellationToken)
    {
        var today = BusinessDay.Today(time);
        var to = request.ToMonth ?? new DateOnly(today.Year, today.Month, 1);
        var from = request.FromMonth ?? new DateOnly(to.Year, 1, 1);
        ReportChecks.Require(from.Day == 1 && to.Day == 1, "fromMonth", "Lunile se dau prin prima zi a lunii.");
        ReportChecks.Require(from <= to, "toMonth", "Sfârșitul perioadei este înaintea începutului.");
        ReportChecks.Require(from.Year == to.Year, "toMonth", "Perioada este într-un singur an.");
        DepreciationReportChecks.Book(request.BookCode);
        var rows = await store.GroupBalanceAsync(context.CompanyId, request.BookCode, from, to, cancellationToken).ConfigureAwait(false);
        var end = to.AddMonths(1).AddDays(-1);

        var checks = new List<AssetGroupBalanceCheckDto>();
        if (request.BookCode == AssetBooks.Book)
        {
            // Concordanta C3 (M7-A5): soldul final al fiecarui cont al grupelor fata de balanta contabila la sfarsitul lunii ToMonth (21x debitor,
            // 28xx si 29xx creditoare). Balanta are perioada in anul raportului. Se face pe valorile inregistrate, nu pe cele estimate.
            var ledger = await balances.GetBalanceAsync(new BalanceRequest(context.CompanyId, null, from, end, 3, false, null, false, false, false),
                cancellationToken).ConfigureAwait(false);
            var parts = rows.SelectMany(r => new (string? Account, byte Kind, decimal Amount)[]
            {
                (r.AssetAccountCode, GroupBalanceCheckKinds.Gross, r.GrossClosing), (r.DepreciationAccountCode, GroupBalanceCheckKinds.Depreciation, r.DepreciationClosing),
                (r.ImpairmentAccountCode, GroupBalanceCheckKinds.Impairment, r.ImpairmentClosing),
            }).Where(p => p.Account is not null && (p.Amount != 0m || p.Kind == GroupBalanceCheckKinds.Gross));
            foreach (var account in parts.GroupBy(p => (p.Account!, p.Kind)).OrderBy(g => g.Key.Kind).ThenBy(g => g.Key.Item1, StringComparer.Ordinal))
            {
                var register = account.Sum(p => p.Amount);
                var amount = RegisterReportRules.Closing(ledger, account.Key.Item1, account.Key.Kind == GroupBalanceCheckKinds.Gross);
                checks.Add(Check(account.Key.Item1, account.Key.Kind, register, amount));
            }

            // 8035 = obiectele in folosinta la sfarsitul lunii (evidenta fa.vw_InUseBalance fata de soldul rolului InventoryObjectInUse, toate liniile).
            var objects = (await inUse.SubledgerByEmployeeAsync(context.CompanyId, end, cancellationToken).ConfigureAwait(false)).Sum(r => r.Amount);
            var objectsLedger = (await ledgerRoles.GetEmployeeBalancesAsync(context.CompanyId, end, [InUseOpeningImport.LedgerRole], cancellationToken)
                .ConfigureAwait(false)).Sum(b => b.Amount);
            checks.Add(Check(GroupBalanceCheckKinds.InUseObjectsLabel, GroupBalanceCheckKinds.InUseObjects, objects, objectsLedger));

            // 231.PRL = ramasul de preluat al cozii (mijloacele fixe din facturi si NIR-uri contate pana la sfarsitul lunii). Coada e starea de azi, deci
            // concordanta apare numai cand perioada se termina in luna curenta sau dupa ea; ciornele MFI-FF nevalidate au rezervat deja bucatile si apar ca
            // diferenta pana la validare.
            if (to >= new DateOnly(today.Year, today.Month, 1))
            {
                var pending = await PendingValueAsync(end, cancellationToken).ConfigureAwait(false);
                var pendingLedger = (await ledgerRoles.GetEmployeeBalancesAsync(context.CompanyId, end, [GroupBalanceCheckKinds.PendingIntakeRole], cancellationToken)
                    .ConfigureAwait(false)).Sum(b => b.Amount);
                checks.Add(Check(GroupBalanceCheckKinds.PendingIntakeLabel, GroupBalanceCheckKinds.PendingIntake, pending, pendingLedger));
            }
        }

        DateOnly? estimatedFrom = null;
        if (request.EstimateFromPlan)
        {
            // „Decembrie estimat din plan” (m7-05): lunile perioadei de dupa ultima fisa AML validata a anului primesc amortizarea planurilor curente.
            var lastValidated = (await runs.ListAsync(context.CompanyId, to.Year, cancellationToken).ConfigureAwait(false))
                .Where(r => r.Status == (byte)DepreciationRunStatus.Validated).Select(r => (DateOnly?)r.PeriodMonth).Max();
            var first = lastValidated is { } last && last.AddMonths(1) > from ? last.AddMonths(1) : from;
            if (first <= to)
            {
                var months = ((to.Year - first.Year) * 12) + to.Month - first.Month + 1;
                var plan = await forecast.ForecastAsync(new DepreciationForecastRequestDto(context.CompanyId, first, months, request.BookCode, false, false),
                    cancellationToken).ConfigureAwait(false);
                var byGroup = plan.GroupBy(p => p.AssetGroupId).ToDictionary(g => g.Key, g => g.Sum(p => p.Amount));
                rows = [.. rows.Select(r => byGroup.TryGetValue(r.AssetGroupId, out var amount)
                    ? r with { DepreciationIncrease = r.DepreciationIncrease + amount, DepreciationClosing = r.DepreciationClosing + amount }
                    : r)];
                estimatedFrom = first;
            }
        }

        return new AssetGroupBalanceDto(from, to, request.BookCode,
            [.. rows.Select(r => RegisterReportRules.Dto(r.AssetGroupId, r.AssetGroupCode, r.AssetGroupName, r.AssetAccountCode, r.DepreciationAccountCode,
                r.ImpairmentAccountCode, r.Assets, [r]))],
            RegisterReportRules.Dto(0, "Total", "Total", string.Empty, null, null, rows.Sum(r => r.Assets), rows),
            checks, checks.Where(c => c.Kind <= GroupBalanceCheckKinds.Impairment).All(c => c.Difference == "0.00"),
            [.. rows.GroupBy(r => (r.AssetAccountCode, r.DepreciationAccountCode, r.ImpairmentAccountCode))
                .OrderBy(g => g.Key.AssetAccountCode, StringComparer.Ordinal).ThenBy(g => g.Key.DepreciationAccountCode, StringComparer.Ordinal)
                .Select(g => RegisterReportRules.Dto(0, g.Key.AssetAccountCode,
                    string.Join(", ", g.Select(r => r.AssetGroupCode).Order(StringComparer.Ordinal)), g.Key.AssetAccountCode, g.Key.DepreciationAccountCode,
                    g.Key.ImpairmentAccountCode, g.Sum(r => r.Assets), [.. g]))],
            estimatedFrom);
    }

    private static AssetGroupBalanceCheckDto Check(string account, byte kind, decimal register, decimal ledger) =>
        new(account, kind, RegisterReportRules.Money(register), RegisterReportRules.Money(ledger), RegisterReportRules.Money(register - ledger));

    /// <summary>Valoarea ramasa de preluat a liniilor de mijloc fix din coada (felul 1), contate pana la data: linia intreaga sau partea ei pe bucati.</summary>
    private async Task<decimal> PendingValueAsync(DateOnly end, CancellationToken ct)
    {
        var lines = (await purchases.ListAsync(context.CompanyId, null, ct).ConfigureAwait(false))
            .Concat(await purchases.ListReceiptLinesAsync(context.CompanyId, null, ct).ConfigureAwait(false))
            .Where(l => l.NonStockAssetKind == 1 && l.AccountingDate <= end).ToList();
        var remaining = await PendingLines.RemainingAsync(links, lines, ct).ConfigureAwait(false);
        var info = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        return lines.Sum(l =>
        {
            var qty = remaining[PendingLines.Id(l)];
            return qty <= 0m ? 0m
                : qty >= l.QtyBase || l.QtyBase == 0m ? l.ValueRon
                : precision.RoundAmount(l.ValueRon * qty / l.QtyBase, info);
        });
    }
}
