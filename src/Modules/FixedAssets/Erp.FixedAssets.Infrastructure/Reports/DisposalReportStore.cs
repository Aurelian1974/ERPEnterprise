using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.FixedAssets.Application.Reports;

namespace Erp.FixedAssets.Infrastructure.Reports;

/// <summary>Rapoartele M5 (fa.usp_DisposalReport_Register, _Charges, _Recoveries).</summary>
public sealed class DisposalReportStore(IDbSession session) : IDisposalReportStore
{
    public async Task<IReadOnlyList<DisposalRegisterRow>> RegisterAsync(int companyId, DateOnly from, DateOnly to, int? transactionTypeId, int? assetGroupId,
        CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<DisposalRegisterRow>(session.Proc("fa.usp_DisposalReport_Register",
            new { CompanyId = companyId, From = from, To = to, TransactionTypeId = transactionTypeId, AssetGroupId = assetGroupId }, ct))
            .ConfigureAwait(false);
        return [.. rows];
    }

    public async Task<IReadOnlyList<DisposalChargeReportRow>> ChargesAsync(int companyId, DateOnly from, DateOnly to, int? employeeId, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<DisposalChargeReportRow>(session.Proc("fa.usp_DisposalReport_Charges",
            new { CompanyId = companyId, From = from, To = to, EmployeeId = employeeId }, ct)).ConfigureAwait(false);
        return [.. rows];
    }

    public async Task<IReadOnlyList<RecoveredMaterialReportRow>> RecoveriesAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<RecoveredMaterialReportRow>(session.Proc("fa.usp_DisposalReport_Recoveries",
            new { CompanyId = companyId, From = from, To = to }, ct)).ConfigureAwait(false);
        return [.. rows];
    }
}
