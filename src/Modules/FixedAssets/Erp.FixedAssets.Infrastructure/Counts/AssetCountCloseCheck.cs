using Erp.Core.Contracts;
using Erp.Finance.Contracts.Periods;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Counts;

namespace Erp.FixedAssets.Infrastructure.Counts;

/// <summary>
/// Pasul de inchidere „inventarierea mijloacelor fixe inchisa” (C3 6, inchiderea anului; 02.15 M7 5; pasul M7.3): la luna decembrie, firma cu
/// mijloace fixe in evidenta trebuie sa aiba un inventar cu mijloace fixe inchis (starea 4) cu data in an. Avertisment blocant, confirmabil cu motiv.
/// </summary>
public sealed class AssetCountCloseCheck(IAssetCountResolutionStore store, ILicenseInfo license) : IPeriodCloseCheck
{
    public const string StepCode = "FA_ANNUAL_COUNT";

    public string Code => StepCode;

    public CloseCheckSeverity Severity => CloseCheckSeverity.Blocking;

    public bool AllowOverride => true;

    public async Task<CloseCheckResult> RunAsync(int companyId, DateOnly periodStart, DateOnly periodEnd, CancellationToken ct)
    {
        if (!license.IsModuleActive(FixedAssetsModule.Code))
        {
            return new CloseCheckResult(CloseCheckOutcome.NotApplicable, "Modulul Mijloace fixe nu este licențiat.", []);
        }

        if (periodEnd.Month != 12)
        {
            return new CloseCheckResult(CloseCheckOutcome.NotApplicable, "Inventarierea anuală se verifică la închiderea lunii decembrie.", []);
        }

        var status = await store.YearStatusAsync(companyId, periodEnd.Year, ct).ConfigureAwait(false);
        if (!status.HasAssets)
        {
            return new CloseCheckResult(CloseCheckOutcome.NotApplicable, "Firma nu are mijloace fixe în evidență.", []);
        }

        if (status.Closed > 0)
        {
            return new CloseCheckResult(CloseCheckOutcome.Ok, $"Inventarierea mijloacelor fixe a anului {periodEnd.Year} este închisă ({status.LastClosedNumber}).", []);
        }

        var issue = status.Open > 0
            ? "Validați inventarul, apoi documentele generate, și închideți-l (Mijloace fixe › Inventariere › Inventarieri)."
            : "Faceți inventarierea anuală a mijloacelor fixe (Mijloace fixe › Inventariere › Inventarieri).";
        return new CloseCheckResult(CloseCheckOutcome.Failed, $"Inventarierea mijloacelor fixe a anului {periodEnd.Year} nu este închisă.",
            [new CloseCheckIssue(issue, null, null)]);
    }
}
