using System.Data;
using System.Globalization;
using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Periods;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Infrastructure.Depreciation;

/// <summary>Starea amortizarii lunii (fa.usp_DepreciationRun_MonthStatus), pentru C3 si ecranul m3-01.</summary>
public sealed class DepreciationStatusQuery(IDbSession session) : IDepreciationStatusQuery
{
    public async Task<DepreciationMonthStatusDto> GetMonthStatusAsync(int companyId, DateOnly periodMonth, CancellationToken ct) =>
        await session.Connection.QuerySingleAsync<DepreciationMonthStatusDto>(new CommandDefinition("fa.usp_DepreciationRun_MonthStatus",
            new { CompanyId = companyId, PeriodMonth = new DateOnly(periodMonth.Year, periodMonth.Month, 1).ToDateTime(TimeOnly.MinValue) }, session.Transaction,
            commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
}

/// <summary>
/// Pasul DEPRECIATION al listei de inchidere (02.02 C3 3.3; 02.15 M3 6; pasul M3.6): blocant, fara trecere. Indeplinit cand AML-ul lunii e validat si
/// nicio fisa eligibila nu a ramas fara amortizare; fara licenta Mijloacelor fixe nu se aplica.
/// </summary>
public sealed class DepreciationCloseCheck(IDepreciationStatusQuery status, ILicenseInfo license) : IPeriodCloseCheck
{
    public const string StepCode = "DEPRECIATION";

    public string Code => StepCode;

    public CloseCheckSeverity Severity => CloseCheckSeverity.Blocking;

    public bool AllowOverride => false;

    public async Task<CloseCheckResult> RunAsync(int companyId, DateOnly periodStart, DateOnly periodEnd, CancellationToken ct)
    {
        if (!license.IsModuleActive(FixedAssetsModule.Code))
        {
            return new CloseCheckResult(CloseCheckOutcome.NotApplicable, "Modulul Mijloace fixe nu este licențiat.", []);
        }

        var month = await status.GetMonthStatusAsync(companyId, periodStart, ct).ConfigureAwait(false);
        var label = periodStart.ToString("MM.yyyy", CultureInfo.InvariantCulture);
        if (!month.IsValidated)
        {
            return month.EligibleAssets == 0
                ? new CloseCheckResult(CloseCheckOutcome.Ok, "Nicio fișă de amortizat în lună.", [])
                : new CloseCheckResult(CloseCheckOutcome.Failed, $"Amortizarea lunii {label} nu este validată ({month.EligibleAssets} fișe de amortizat).",
                    [new CloseCheckIssue("Generați și validați fișa de amortizare a lunii (Mijloace fixe › Amortizare › Amortizarea lunii).", null, null)]);
        }

        return month.MissingAssets == 0
            ? new CloseCheckResult(CloseCheckOutcome.Ok, $"{month.RunNumber} validat: {month.EligibleAssets} fișe amortizate.", [])
            : new CloseCheckResult(CloseCheckOutcome.Failed, $"{month.MissingAssets} fișe eligibile nu sunt cuprinse în {month.RunNumber}.",
                [new CloseCheckIssue("Stornați fișa de amortizare a lunii și validați ciorna regenerată, care le cuprinde.", month.RunNumber, month.BookAmount)]);
    }
}
