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
        var rows = await session.Connection.QueryAsync<RegisterRow>(session.Proc("fa.usp_DisposalReport_Register",
            new { CompanyId = companyId, From = from, To = to, TransactionTypeId = transactionTypeId, AssetGroupId = assetGroupId }, ct))
            .ConfigureAwait(false);
        return [.. rows.Select(r => new DisposalRegisterRow(r.DisposalId, r.Number, r.DocumentDate, r.TransactionCode, r.DisposalKind,
            r.AssetId, r.InventoryNumber, r.Name, r.AssetGroupCode, r.IsComponent, r.PartnerName, r.GrossValue, r.AccumulatedDepreciation, r.Impairment,
            r.NetValue, r.TaxNetValue, r.IncomeAmount))];
    }

    public async Task<IReadOnlyList<DisposalChargeReportRow>> ChargesAsync(int companyId, DateOnly from, DateOnly to, int? employeeId, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<ChargeRow>(session.Proc("fa.usp_DisposalReport_Charges",
            new { CompanyId = companyId, From = from, To = to, EmployeeId = employeeId }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new DisposalChargeReportRow(r.DisposalId, r.Number, r.DocumentDate, r.AssetId, r.InventoryNumber,
            r.Name, r.EmployeeId, r.PersonName, r.IsEmployee, r.Amount, r.DueDate, r.DecisionRef))];
    }

    public async Task<IReadOnlyList<RecoveredMaterialReportRow>> RecoveriesAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<RecoveryRow>(session.Proc("fa.usp_DisposalReport_Recoveries",
            new { CompanyId = companyId, From = from, To = to }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new RecoveredMaterialReportRow(r.DisposalId, r.Number, r.DocumentDate, r.VariantCode, r.VariantName,
            r.UomCode, r.Qty, r.UnitPrice, r.Amount, r.RecoveryStockNumber))];
    }

    private sealed record RegisterRow(long DisposalId, string? Number, DateOnly DocumentDate, string TransactionCode, string DisposalKind, long AssetId,
        string InventoryNumber, string Name, string AssetGroupCode, bool IsComponent, string? PartnerName, decimal GrossValue, decimal AccumulatedDepreciation,
        decimal Impairment, decimal NetValue, decimal TaxNetValue, decimal? IncomeAmount);

    private sealed record ChargeRow(long DisposalId, string? Number, DateOnly DocumentDate, long AssetId, string InventoryNumber, string Name, int? EmployeeId,
        string? PersonName, bool IsEmployee, decimal Amount, DateOnly? DueDate, string? DecisionRef);

    private sealed record RecoveryRow(long DisposalId, string? Number, DateOnly DocumentDate, string VariantCode, string VariantName, string UomCode, decimal Qty,
        decimal UnitPrice, decimal Amount, string? RecoveryStockNumber);
}
