using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.Finance.Application.Periods;

namespace Erp.Finance.Infrastructure.Periods;

/// <summary>Datele pasilor inchiderii anului prin fin.usp_FiscalYear_StepDates (Fin 1.28).</summary>
public sealed class YearStepStore(IDbSession session) : IYearStepStore
{
    public Task<YearCloseStepsDto?> StepDatesAsync(int companyId, int year, CancellationToken ct) =>
        session.Connection.QuerySingleOrDefaultAsync<YearCloseStepsDto?>(session.Proc("fin.usp_FiscalYear_StepDates",
            new { CompanyId = companyId, Year = (short)year }, ct));
}
